// COPYRIGHT 2026 by the Open Rails project.
//
// This file is part of Open Rails.
//
// Open Rails is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// Open Rails is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with Open Rails.  If not, see <https://www.gnu.org/licenses/>.

#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orts.Formats.Msts;
using ORTS.Common;

namespace Orts.Android.ConsistPreview
{
    /// <summary>
    /// CPU-only representation of the first MSTS shape LOD used by the consist preview.
    /// </summary>
    /// <remarks>
    /// The full simulator shape loader is deliberately not used here: <c>SharedShape</c>
    /// requires a live <c>Viewer</c> and creates graphics resources. This adapter reuses the
    /// repository's <see cref="ShapeFile"/> parser and mirrors the low-level vertex and matrix
    /// conversion in <c>RunActivity/Viewer3D/Shapes.cs</c>, but creates no graphics resources.
    /// </remarks>
    internal sealed class PreviewCpuShape
    {
        private const int MaximumStoredWarnings = 32;

        private PreviewCpuShape(
            string shapeFilePath,
            string shapeDirectory,
            IReadOnlyList<PreviewCpuSubObject> subObjects,
            PreviewCpuBounds bounds,
            bool hasBounds,
            IReadOnlyList<string> warnings,
            int warningCount)
        {
            ShapeFilePath = shapeFilePath;
            ShapeDirectory = shapeDirectory;
            SubObjects = subObjects;
            Bounds = bounds;
            HasBounds = hasBounds;
            Warnings = warnings;
            WarningCount = warningCount;
        }

        internal string ShapeFilePath { get; }

        /// <summary>Directory containing the shape; useful as a deterministic texture search root.</summary>
        internal string ShapeDirectory { get; }

        internal IReadOnlyList<PreviewCpuSubObject> SubObjects { get; }

        /// <summary>Bounds in the shape's local coordinate space, including primitive hierarchy transforms.</summary>
        internal PreviewCpuBounds Bounds { get; }

        internal bool HasBounds { get; }

        internal IReadOnlyList<string> Warnings { get; }

        /// <summary>Total warnings observed, including warnings omitted after the bounded list filled.</summary>
        internal int WarningCount { get; }

        internal static PreviewCpuShape Load(string shapeFilePath, System.Threading.CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(shapeFilePath))
                throw new ArgumentException("A shape file path is required.", nameof(shapeFilePath));

            cancellationToken.ThrowIfCancellationRequested();

            var resolvedPath = FileSystemCompat.ResolvePath(shapeFilePath);
            var shapeDirectory = Path.GetDirectoryName(FileSystemCompat.NormalizePath(resolvedPath)) ?? string.Empty;
            var warnings = new List<string>();
            var warningCount = 0;

            void AddWarning(string message)
            {
                warningCount++;
                if (warnings.Count < MaximumStoredWarnings - 1)
                    warnings.Add(message);
                else if (warnings.Count == MaximumStoredWarnings - 1)
                    warnings.Add("Additional shape warnings were omitted.");
            }

            // Suppressing parser warnings avoids unbounded console output for content that the
            // bounded preview summary reports separately.
            var shapeFile = new ShapeFile(resolvedPath, true);
            cancellationToken.ThrowIfCancellationRequested();

            var shape = shapeFile.shape;
            if (shape.lod_controls.Count == 0)
                throw new InvalidDataException("Shape file missing lod_control section.");
            if (shape.lod_controls[0].distance_levels.Count == 0)
                throw new InvalidDataException("Shape file missing distance_level section.");

            var distanceLevel = shape.lod_controls[0].distance_levels[0];
            var hierarchy = distanceLevel.distance_level_header.hierarchy ?? Array.Empty<int>();
            var matrices = CreateMatrices(shape.matrices);

            // Match SharedShape.LoadContent: the MSTS root matrix carries a positional offset in
            // some shapes. It is zeroed for compatibility only when the first shape primitive's
            // hierarchy starts at -1.
            if (hierarchy.Length > 0 && hierarchy[0] == -1 && matrices.Length > 0 &&
                HasRenderablePrimitive(distanceLevel.sub_objects.Count > 0 ? distanceLevel.sub_objects[0] : null))
            {
                matrices[0].M41 = 0;
                matrices[0].M42 = 0;
                matrices[0].M43 = 0;
            }

            var subObjects = new List<PreviewCpuSubObject>(distanceLevel.sub_objects.Count);
            var shapeHasBounds = false;
            var minimum = new Vector3(float.MaxValue);
            var maximum = new Vector3(float.MinValue);

            for (var subObjectIndex = 0; subObjectIndex < distanceLevel.sub_objects.Count; subObjectIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var subObject = distanceLevel.sub_objects[subObjectIndex];
                var vertices = CreateVertices(subObject, shape, cancellationToken);
                var primitives = CreatePrimitives(
                    subObject,
                    shape,
                    vertices,
                    hierarchy,
                    matrices,
                    subObjectIndex,
                    AddWarning,
                    cancellationToken);

                foreach (var primitive in primitives)
                {
                    if (!primitive.HasBounds)
                        continue;

                    shapeHasBounds = true;
                    minimum = Vector3.Min(minimum, primitive.Bounds.Min);
                    maximum = Vector3.Max(maximum, primitive.Bounds.Max);
                }

                subObjects.Add(new PreviewCpuSubObject(subObjectIndex, vertices, primitives));
            }

            var bounds = shapeHasBounds
                ? new PreviewCpuBounds(minimum, maximum)
                : default;

            return new PreviewCpuShape(
                resolvedPath,
                shapeDirectory,
                subObjects,
                bounds,
                shapeHasBounds,
                warnings,
                warningCount);
        }

        /// <summary>
        /// Mirrors the engine's requirement that the first sub-object exposes at least one shape
        /// primitive with indices (the engine drops empty primitives and truncates the array, so
        /// its first entry is the first primitive that actually has triangles).
        /// </summary>
        private static bool HasRenderablePrimitive(Orts.Formats.Msts.sub_object? subObject)
        {
            if (subObject == null)
                return false;

            foreach (var primitive in subObject.primitives)
            {
                if (primitive.indexed_trilist.vertex_idxs.Count > 0)
                    return true;
            }

            return false;
        }

        private static Matrix[] CreateMatrices(IReadOnlyList<Orts.Formats.Msts.matrix> source)
        {
            var result = new Matrix[source.Count];
            for (var index = 0; index < source.Count; index++)
            {
                var mstsMatrix = source[index];
                var matrix = Matrix.Identity;
                matrix.M11 = mstsMatrix.AX;
                matrix.M12 = mstsMatrix.AY;
                matrix.M13 = -mstsMatrix.AZ;
                matrix.M21 = mstsMatrix.BX;
                matrix.M22 = mstsMatrix.BY;
                matrix.M23 = -mstsMatrix.BZ;
                matrix.M31 = -mstsMatrix.CX;
                matrix.M32 = -mstsMatrix.CY;
                matrix.M33 = mstsMatrix.CZ;
                matrix.M41 = mstsMatrix.DX;
                matrix.M42 = mstsMatrix.DY;
                matrix.M43 = -mstsMatrix.DZ;
                result[index] = matrix;
            }

            return result;
        }

        private static VertexPositionNormalTexture[] CreateVertices(
            Orts.Formats.Msts.sub_object subObject,
            Orts.Formats.Msts.shape shape,
            System.Threading.CancellationToken cancellationToken)
        {
            var vertices = new VertexPositionNormalTexture[subObject.vertices.Count];
            for (var index = 0; index < subObject.vertices.Count; index++)
            {
                if ((index & 0x3ff) == 0)
                    cancellationToken.ThrowIfCancellationRequested();

                var source = subObject.vertices[index];
                if (source.ipoint < 0 || source.ipoint >= shape.points.Count ||
                    source.inormal < 0 || source.inormal >= shape.normals.Count)
                {
                    throw new InvalidDataException("Shape vertex references an invalid point or normal index.");
                }

                var position = shape.points[source.ipoint];
                var normal = shape.normals[source.inormal];
                var textureCoordinate = new Vector2(0, 0);
                if (source.vertex_uvs != null && source.vertex_uvs.Length > 0)
                {
                    var textureCoordinateIndex = source.vertex_uvs[0];
                    if (textureCoordinateIndex < 0 || textureCoordinateIndex >= shape.uv_points.Count)
                        throw new InvalidDataException("Shape vertex references an invalid texture coordinate index.");
                    var uv = shape.uv_points[textureCoordinateIndex];
                    textureCoordinate = new Vector2(uv.U, uv.V);
                }

                vertices[index] = new VertexPositionNormalTexture
                {
                    Position = new Vector3(position.X, position.Y, -position.Z),
                    Normal = new Vector3(normal.X, normal.Y, -normal.Z),
                    TextureCoordinate = textureCoordinate,
                };
            }

            return vertices;
        }

        private static IReadOnlyList<PreviewCpuPrimitive> CreatePrimitives(
            Orts.Formats.Msts.sub_object subObject,
            Orts.Formats.Msts.shape shape,
            VertexPositionNormalTexture[] vertices,
            int[] hierarchy,
            Matrix[] matrices,
            int subObjectIndex,
            Action<string> addWarning,
            System.Threading.CancellationToken cancellationToken)
        {
            var groups = new List<PrimitiveGroup>();
            var groupIndexes = new Dictionary<string, int>(StringComparer.Ordinal);

            foreach (var source in subObject.primitives)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (source.prim_state_idx < 0 || source.prim_state_idx >= shape.prim_states.Count)
                {
                    addWarning($"Ignored primitive with invalid state index {source.prim_state_idx}.");
                    continue;
                }

                var primitiveState = shape.prim_states[source.prim_state_idx];
                if (primitiveState.ivtx_state < 0 || primitiveState.ivtx_state >= shape.vtx_states.Count)
                {
                    addWarning($"Ignored primitive with invalid vertex state index {primitiveState.ivtx_state}.");
                    continue;
                }

                var vertexState = shape.vtx_states[primitiveState.ivtx_state];
                var hierarchyIndex = vertexState.imatrix;
                var textureIndex = primitiveState.tex_idxs != null && primitiveState.tex_idxs.Length > 0
                    ? primitiveState.tex_idxs[0]
                    : -1;
                var textureImageName = string.Empty;
                if (textureIndex >= 0 && textureIndex < shape.textures.Count)
                {
                    var texture = shape.textures[textureIndex];
                    if (texture.iImage >= 0 && texture.iImage < shape.images.Count)
                        textureImageName = shape.images[texture.iImage];
                }

                var shaderName = string.Empty;
                if (primitiveState.ishader >= 0 && primitiveState.ishader < shape.shader_names.Count)
                    shaderName = shape.shader_names[primitiveState.ishader];

                var key = string.Join(
                    "\u001f",
                    textureImageName,
                    shaderName,
                    primitiveState.alphatestmode.ToString(CultureInfo.InvariantCulture),
                    hierarchyIndex.ToString(CultureInfo.InvariantCulture));

                if (!groupIndexes.TryGetValue(key, out var groupIndex))
                {
                    groupIndex = groups.Count;
                    groupIndexes.Add(key, groupIndex);
                    groups.Add(new PrimitiveGroup(
                        key,
                        hierarchyIndex,
                        textureIndex,
                        textureImageName,
                        shaderName,
                        primitiveState.alphatestmode,
                        CreateHierarchyMatrix(hierarchyIndex, hierarchy, matrices, addWarning)));
                }

                var group = groups[groupIndex];
                foreach (var triangle in source.indexed_trilist.vertex_idxs)
                {
                    if (triangle.a < 0 || triangle.b < 0 || triangle.c < 0 ||
                        triangle.a >= subObject.vertices.Count || triangle.b >= subObject.vertices.Count ||
                        triangle.c >= subObject.vertices.Count ||
                        triangle.a > ushort.MaxValue || triangle.b > ushort.MaxValue || triangle.c > ushort.MaxValue)
                    {
                        addWarning("Ignored a triangle with an out-of-range vertex index.");
                        continue;
                    }

                    group.Indices.Add((ushort)triangle.a);
                    group.Indices.Add((ushort)triangle.b);
                    group.Indices.Add((ushort)triangle.c);
                }
            }

            var result = new List<PreviewCpuPrimitive>(groups.Count);
            foreach (var group in groups)
            {
                if (group.Indices.Count == 0)
                    continue;

                var bounds = CalculateBounds(group.Matrix, vertices, group.Indices);
                result.Add(new PreviewCpuPrimitive(
                    group.Key,
                    subObjectIndex,
                    group.HierarchyIndex,
                    group.TextureIndex,
                    group.TextureImageName,
                    group.ShaderName,
                    group.AlphaTest,
                    group.Matrix,
                    group.Indices.ToArray(),
                    bounds.Bounds,
                    bounds.HasValue));
            }

            return result;
        }

        private static Matrix CreateHierarchyMatrix(
            int hierarchyIndex,
            int[] hierarchy,
            Matrix[] matrices,
            Action<string> addWarning)
        {
            var result = Matrix.Identity;
            var node = hierarchyIndex;
            var visited = 0;
            while (node != -1)
            {
                if (node < 0 || node >= hierarchy.Length || node >= matrices.Length)
                {
                    addWarning($"Ignored invalid primitive hierarchy index {node}.");
                    break;
                }

                if (visited++ > matrices.Length + 1)
                {
                    addWarning("Ignored a cyclic primitive hierarchy.");
                    break;
                }

                Matrix.Multiply(ref result, ref matrices[node], out result);
                node = hierarchy[node];
            }

            return result;
        }

        private static (PreviewCpuBounds Bounds, bool HasValue) CalculateBounds(
            Matrix transform,
            IReadOnlyList<VertexPositionNormalTexture> vertices,
            IReadOnlyList<ushort> indices)
        {
            var referenced = new HashSet<int>();
            for (var index = 0; index < indices.Count; index++)
                referenced.Add(indices[index]);

            var minimum = new Vector3(float.MaxValue);
            var maximum = new Vector3(float.MinValue);
            var found = false;
            foreach (var sourceIndex in referenced)
            {
                if (sourceIndex < 0 || sourceIndex >= vertices.Count)
                    continue;

                var transformed = Vector3.Transform(vertices[sourceIndex].Position, transform);
                minimum = Vector3.Min(minimum, transformed);
                maximum = Vector3.Max(maximum, transformed);
                found = true;
            }

            if (!found)
                return (default, false);

            return (new PreviewCpuBounds(minimum, maximum), true);
        }

        private sealed class PrimitiveGroup
        {
            internal PrimitiveGroup(
                string key,
                int hierarchyIndex,
                int textureIndex,
                string textureImageName,
                string shaderName,
                int alphaTest,
                Matrix matrix)
            {
                Key = key;
                HierarchyIndex = hierarchyIndex;
                TextureIndex = textureIndex;
                TextureImageName = textureImageName;
                ShaderName = shaderName;
                AlphaTest = alphaTest;
                Matrix = matrix;
            }

            internal string Key { get; }
            internal int HierarchyIndex { get; }
            internal int TextureIndex { get; }
            internal string TextureImageName { get; }
            internal string ShaderName { get; }
            internal int AlphaTest { get; }
            internal Matrix Matrix { get; }
            internal List<ushort> Indices { get; } = new List<ushort>();
        }
    }

    internal sealed class PreviewCpuSubObject
    {
        internal PreviewCpuSubObject(
            int index,
            VertexPositionNormalTexture[] vertices,
            IReadOnlyList<PreviewCpuPrimitive> primitives)
        {
            Index = index;
            Vertices = vertices;
            Primitives = primitives;
        }

        internal int Index { get; }
        internal VertexPositionNormalTexture[] Vertices { get; }
        internal IReadOnlyList<PreviewCpuPrimitive> Primitives { get; }

        private VertexBuffer? _vertexBuffer;
        private readonly Dictionary<int, IndexBuffer> _indexBuffers = new();

        internal VertexBuffer? VertexBuffer => _vertexBuffer;
        internal IReadOnlyDictionary<int, IndexBuffer> IndexBuffers => _indexBuffers;

        internal void SetGpuBuffers(VertexBuffer vertexBuffer, GraphicsDevice device)
        {
            _vertexBuffer = vertexBuffer;

            // Create per-primitive index buffers (32-bit where needed)
            foreach (var primitive in Primitives)
            {
                if (primitive.Indices.Length > ushort.MaxValue)
                {
                    // Need 32-bit indices
                    var indexBuffer = new IndexBuffer(device, IndexElementSize.ThirtyTwoBits, primitive.Indices.Length, BufferUsage.WriteOnly);
                    var indices32 = new int[primitive.Indices.Length];
                    for (int i = 0; i < primitive.Indices.Length; i++)
                    {
                        indices32[i] = primitive.Indices[i];
                    }
                    indexBuffer.SetData(indices32);
                    _indexBuffers[primitive.GetHashCode()] = indexBuffer;
                }
                else
                {
                    // 16-bit is fine
                    var indexBuffer = new IndexBuffer(device, IndexElementSize.SixteenBits, primitive.Indices.Length, BufferUsage.WriteOnly);
                    indexBuffer.SetData(primitive.Indices);
                    _indexBuffers[primitive.GetHashCode()] = indexBuffer;
                }
            }
        }

        internal void DisposeGpuBuffers()
        {
            _vertexBuffer?.Dispose();
            _vertexBuffer = null;

            foreach (var indexBuffer in _indexBuffers.Values)
            {
                indexBuffer?.Dispose();
            }
            _indexBuffers.Clear();
        }
    }

    internal sealed class PreviewCpuPrimitive
    {
        internal PreviewCpuPrimitive(
            string key,
            int subObjectIndex,
            int hierarchyIndex,
            int textureIndex,
            string textureImageName,
            string shaderName,
            int alphaTest,
            Matrix matrix,
            ushort[] indices,
            PreviewCpuBounds bounds,
            bool hasBounds)
        {
            Key = key;
            SubObjectIndex = subObjectIndex;
            HierarchyIndex = hierarchyIndex;
            TextureIndex = textureIndex;
            TextureImageName = textureImageName;
            ShaderName = shaderName;
            AlphaTest = alphaTest;
            Matrix = matrix;
            Indices = indices;
            Bounds = bounds;
            HasBounds = hasBounds;
        }

        internal string Key { get; }
        internal int SubObjectIndex { get; }
        internal int HierarchyIndex { get; }
        internal int TextureIndex { get; }

        /// <summary>Texture image name exactly as stored in the MSTS shape.</summary>
        internal string TextureImageName { get; }

        /// <summary>
        /// Texture base name without directory or extension. MSTS image names may use backslash
        /// separators, so the name is normalized first; the resulting base name may therefore
        /// differ from <c>SharedShape.ImageNames</c> on case-sensitive platforms.
        /// </summary>
        /// <remarks>
        /// Use <see cref="TextureImageName"/> when the original (possibly relative and
        /// separator-bearing) name is required to locate the texture file on disk.
        /// </remarks>
        internal string TextureBaseName
        {
            get
            {
                if (string.IsNullOrEmpty(TextureImageName))
                    return string.Empty;

                return Path.GetFileNameWithoutExtension(
                    FileSystemCompat.NormalizePath(TextureImageName));
            }
        }

        internal string ShaderName { get; }
        internal int AlphaTest { get; }

        /// <summary>Hierarchy transform in local shape space.</summary>
        internal Matrix Matrix { get; }

        internal ushort[] Indices { get; }

        /// <summary>Number of triangles represented by <see cref="Indices"/>.</summary>
        internal int TriangleCount => Indices.Length / 3;

        internal PreviewCpuBounds Bounds { get; }
        internal bool HasBounds { get; }
    }

    /// <summary>
    /// Axis-aligned local-space bounds for a preview shape or primitive.
    /// </summary>
    /// <remarks>
    /// This is intentionally preview-local rather than <c>Microsoft.Xna.Framework.BoundingBox</c>:
    /// the simulator also declares an <c>Orts.Viewer3D.BoundingBox</c>, so preview files that
    /// import both namespaces (the renderer needs <c>Orts.Viewer3D</c> for the DDS decoder)
    /// would otherwise see an ambiguous <c>BoundingBox</c> type.
    /// </remarks>
    internal readonly struct PreviewCpuBounds
    {
        internal PreviewCpuBounds(Vector3 min, Vector3 max)
        {
            Min = min;
            Max = max;
        }

        internal Vector3 Min { get; }

        internal Vector3 Max { get; }

        internal Vector3 Center => (Min + Max) * 0.5f;

        internal Vector3 Extents => Max - Min;

        internal bool Contains(Vector3 point) =>
            point.X >= Min.X && point.X <= Max.X &&
            point.Y >= Min.Y && point.Y <= Max.Y &&
            point.Z >= Min.Z && point.Z <= Max.Z;
    }
}
