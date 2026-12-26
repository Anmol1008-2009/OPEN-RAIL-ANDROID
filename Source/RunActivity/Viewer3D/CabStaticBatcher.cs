// opt/06 Task 1: Static 3D cab mesh merging.
//
// At 3D cab load time, group all non-animated cab sub-meshes (walls, ceiling,
// floor, desk frame, seats) that share the same Material and vertex declaration
// (VertexPositionNormalTexture via SharedShape), bake their static hierarchy
// transforms into vertex positions/normals, and merge them into unified static
// VertexBuffer/IndexBuffer pairs - cutting dozens of per-frame draw calls to a
// handful.
//
// Safety rules (zero visual change):
//  - Animated parts stay separate: any primitive whose hierarchy chain touches a
//    keyframed matrix (SharedShape.Animations controllers), an AnimatedPart
//    matrix (visibility-toggled levers/doors/wipers via MatrixVisible), or any
//    child of those (AnimateMatrix recurses into children) is never merged.
//  - Blended materials are never merged (preserves blend sorting exactly).
//  - Night sub-object semantics are preserved (sub-object 1 of HasNightSubObj
//    shapes renders only at night, replicating SharedShape.PrepareFrame).
//  - StoredResultMatrixes updates are replicated per frame for absorbed
//    primitives (3D cab widgets / mouse picking read them).
//  - The LOD baked is the one the live 3D-cab view uses (incl. the Android
//    interior +1 step-down), so cab-view fidelity is unchanged.
//  - Any mismatch/failure aborts merging for that cab and the generic loop
//    renders everything as before (full fallback).
//
// GPU buffer creation is queued through GpuBufferQueue (opt/06 Task 3: 2.5 ms
// per-frame render-thread budget). Disposal (Task 4) releases the merged
// buffers when the locomotive unloads.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ORTS.Common;
using Orts.Formats.Msts;

namespace Orts.Viewer3D
{
    /// <summary>
    /// Renderable merged batch: ONE draw call covering all absorbed static cab
    /// primitives. Buffers are attached asynchronously via <see cref="GpuBufferQueue"/>;
    /// the batch is only added to frames after <see cref="CabStaticBatch.IsReady"/>.
    /// </summary>
    public class MergedBatchPrimitive : RenderPrimitive, IDisposable
    {
        VertexBuffer _vertexBuffer;
        IndexBuffer _indexBuffer;
        VertexBufferBinding[] _bindings;
        int _primitiveCount;

        public void Attach(Material material, VertexBuffer vertexBuffer, IndexBuffer indexBuffer, int primitiveCount, GraphicsDevice graphicsDevice)
        {
            _vertexBuffer = vertexBuffer;
            _indexBuffer = indexBuffer;
            _primitiveCount = primitiveCount;
            // Same two-slot binding layout as ShapePrimitive (instance-data slot uses the shared dummy VB).
            _bindings = new[] { new VertexBufferBinding(vertexBuffer), new VertexBufferBinding(GetDummyVertexBuffer(graphicsDevice)) };
        }

        public override void Draw(GraphicsDevice graphicsDevice)
        {
            if (_primitiveCount > 0)
            {
                graphicsDevice.SetVertexBuffers(_bindings);
                graphicsDevice.Indices = _indexBuffer;
                graphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, baseVertex: 0, startIndex: 0, primitiveCount: _primitiveCount);
            }
        }

        public void Dispose()
        {
            _primitiveCount = 0;
            GraphicsMarshal.Run(() =>
            {
                _vertexBuffer?.Dispose();
                _indexBuffer?.Dispose();
            });
            _vertexBuffer = null;
            _indexBuffer = null;
        }
    }

    /// <summary>One merged batch: material + buffers + absorbed source-primitive bookkeeping.</summary>
    public class CabStaticBatch : IDisposable
    {
        public readonly Material Material;
        public readonly bool NightOnly;       // sub-object 1 of a HasNightSubObj shape: render only when sun is below horizon
        public readonly float Radius;         // bounding radius (m) around the cab origin, for FOV/range culling
        public readonly float ViewingDistance;
        public readonly MergedBatchPrimitive Primitive = new MergedBatchPrimitive();

        /// <summary>Buffers attached (written on the render thread by GpuBufferQueue, read on the Updater thread).</summary>
        public volatile bool IsReady;

        public volatile bool Disposed;

        readonly List<(int hierarchyIndex, Matrix chain)> _sources = new List<(int, Matrix)>();

        internal CabStaticBatch(Material material, bool nightOnly, float radius, float viewingDistance)
        {
            Material = material;
            NightOnly = nightOnly;
            Radius = radius;
            ViewingDistance = viewingDistance;
        }

        internal void AddSource(int hierarchyIndex, Matrix chain)
        {
            _sources.Add((hierarchyIndex, chain));
        }

        /// <summary>
        /// Replicates the StoredResultMatrixes update that SharedShape.PrepareFrame performs
        /// (chain x tileTranslation) for every absorbed primitive whose hierarchy index is
        /// tracked, so 3D-cab widgets and mouse picking see identical values.
        /// </summary>
        public void UpdateStoredResultMatrixes(Dictionary<int, Matrix> stored, Matrix tileMatrix)
        {
            foreach (var source in _sources)
            {
                if (stored.ContainsKey(source.hierarchyIndex))
                {
                    var m = source.chain;
                    Matrix.Multiply(ref m, ref tileMatrix, out m);
                    stored[source.hierarchyIndex] = m;
                }
            }
        }

        public void Dispose()
        {
            Disposed = true;
            IsReady = false;
            Primitive.Dispose();
            _sources.Clear();
        }
    }

    public class CabStaticBatchResult
    {
        public readonly List<CabStaticBatch> Batches;
        public readonly HashSet<ShapePrimitive> SkipSet;

        public CabStaticBatchResult(List<CabStaticBatch> batches, HashSet<ShapePrimitive> skipSet)
        {
            Batches = batches;
            SkipSet = skipSet;
        }
    }

    public static class CabStaticBatcher
    {
        const int MaxVerticesPerBatch = 65535; // 16-bit index limit; batches split automatically

        sealed class MergeCandidate
        {
            public ShapePrimitive Primitive;
            public primitive MstsPrimitive;
            public VertexPositionNormalTexture[] VertexData;
            public Matrix Chain;
            public bool NightOnly;
        }

        /// <summary>
        /// Build merged static batches for a 3D cab mesh. Never throws: any problem
        /// returns null and the caller falls back to the unmerged generic loop.
        /// </summary>
        /// <param name="viewer">Viewer (graphics device, settings, camera).</param>
        /// <param name="trainCarShape">The cab's PoseableShape (TrainCarShape).</param>
        /// <param name="dynamicMatrixSeeds">Matrix indices known to be control-driven (AnimateParts.MatrixIndexes).</param>
        public static CabStaticBatchResult BuildTrainCarBatches(Viewer viewer, PoseableShape trainCarShape, HashSet<int> dynamicMatrixSeeds)
        {
            try
            {
                return Build(viewer, trainCarShape, dynamicMatrixSeeds);
            }
            catch (Exception error)
            {
                Trace.TraceWarning("Cab static batching disabled (merge failed): {0}", error.Message);
                return null;
            }
        }

        static CabStaticBatchResult Build(Viewer viewer, PoseableShape trainCarShape, HashSet<int> dynamicMatrixSeeds)
        {
            var sharedShape = trainCarShape?.SharedShape;
            if (sharedShape == null || sharedShape.LodControls == null || sharedShape.LodControls.Length == 0)
                return null;

            var filePath = sharedShape.FilePath;
            if (string.IsNullOrEmpty(filePath) || filePath == "Empty")
                return null;

            // CPU-side vertex/index data is not retained after SharedShape load (WriteOnly GPU buffers),
            // so re-parse the .s file once at cab load time (Loader thread; negligible cost, no lasting RAM).
            var sFile = new ShapeFile(filePath, true);
            if (sFile?.shape == null || sFile.shape.lod_controls.Count == 0)
                return null;

            // Dynamic matrix set: control-driven seeds + keyframed matrices, closed under
            // AnimateMatrix child recursion (a child of an animated matrix moves too).
            var dynamicMatrices = new HashSet<int>(dynamicMatrixSeeds);
            if (sharedShape.Animations != null && sharedShape.Animations.Count > 0)
            {
                var animNodes = sharedShape.Animations[0].anim_nodes;
                for (var i = 0; i < animNodes.Count; i++)
                    if (animNodes[i].controllers.Count > 0)
                        dynamicMatrices.Add(i);
            }

            var batches = new List<CabStaticBatch>();
            var skipSet = new HashSet<ShapePrimitive>();
            var lodBias = (float)viewer.Settings.LODBias / 100 + 1;
            var graphicsDevice = viewer.GraphicsDevice;

            for (var lodIndex = 0; lodIndex < sharedShape.LodControls.Length && lodIndex < sFile.shape.lod_controls.Count; lodIndex++)
            {
                var levels = sharedShape.LodControls[lodIndex].DistanceLevels;
                var mstsLevels = sFile.shape.lod_controls[lodIndex].distance_levels;
                if (levels == null || levels.Length == 0 || mstsLevels.Count == 0)
                    continue;

                // Replicate the LOD selection the live loop performs for this shape when viewed
                // from inside the 3D cab: distance ~0 always selects the highest detail level,
                // plus the Android interior +1 step-down SharedShape.PrepareFrame applies under
                // ThreeDimCabCamera. The merged batch therefore shows exactly what the cab view
                // shows today.
                int level;
                if (viewer.Settings.LODBias == 100 || viewer.Settings.LODBias > -100)
                    level = 0;
                else
                    level = levels.Length - 1;
#if ANDROID
                level = Math.Min(level + 1, levels.Length - 1);
#endif
                if (level >= mstsLevels.Count)
                    continue;

                var displayDetail = levels[level];

                // effectiveViewingDistance replication (SharedShape.PrepareFrame).
                var distanceDetail = viewer.Settings.LODBias == 100 ? levels[levels.Length - 1] : displayDetail;
                var viewingDistance = viewer.Settings.LODViewingExtension && level == levels.Length - 1
                    ? float.MaxValue
                    : distanceDetail.ViewingDistance * lodBias;

                // Child closure for THIS level's hierarchy (hierarchy arrays are per distance level).
                var hierarchy = displayDetail.SubObjects.Length > 0
                    ? displayDetail.SubObjects[0].ShapePrimitives.FirstOrDefault(p => p != null)?.Hierarchy
                    : null;
                hierarchy ??= trainCarShape.Hierarchy;
                if (hierarchy != null && hierarchy.Length > 0)
                {
                    var changed = true;
                    while (changed)
                    {
                        changed = false;
                        for (var j = 0; j < hierarchy.Length; j++)
                        {
                            var parent = hierarchy[j];
                            if (parent >= 0 && parent < hierarchy.Length && dynamicMatrices.Contains(parent) && !dynamicMatrices.Contains(j))
                            {
                                dynamicMatrices.Add(j);
                                changed = true;
                            }
                        }
                    }
                }

                for (var subIndex = 0; subIndex < displayDetail.SubObjects.Length && subIndex < mstsLevels[level].sub_objects.Count; subIndex++)
                {
                    var orsSubObject = displayDetail.SubObjects[subIndex];
                    var mstsSubObject = mstsLevels[level].sub_objects[subIndex];
                    if (orsSubObject?.ShapePrimitives == null)
                        continue;

                    var vertexData = SharedShape.VertexBufferSet.CreateVertexData(mstsSubObject, sFile.shape);

                    // Same compaction rule as the shape loader: zero-index primitives are skipped,
                    // so ORS ShapePrimitives (non-null) map 1:1 onto the filtered MSTS primitives.
                    var mstsPrimitives = mstsSubObject.primitives.Where(p => p.indexed_trilist != null && p.indexed_trilist.vertex_idxs.Count > 0).ToList();
                    var orsPrimitives = orsSubObject.ShapePrimitives.Where(p => p != null).ToList();
                    if (mstsPrimitives.Count != orsPrimitives.Count)
                    {
                        Trace.TraceWarning("Cab static batching: primitive count mismatch in {0} sub-object {1} - batching disabled for this cab.", Path.GetFileName(filePath), subIndex);
                        return null;
                    }

                    var nightOnly = subIndex == 1 && sharedShape.HasNightSubObj;

                    var candidates = new List<MergeCandidate>();
                    for (var pi = 0; pi < mstsPrimitives.Count; pi++)
                    {
                        var orsPrimitive = orsPrimitives[pi];
                        var mstsPrimitive = mstsPrimitives[pi];

                        // Blended materials are never merged (preserves blend sorting = zero visual change).
                        if (orsPrimitive.Material == null || orsPrimitive.Material.GetBlending())
                            continue;

                        // Chain product - exact replication of SharedShape.PrepareFrame's hierarchy walk.
                        var chain = Matrix.Identity;
                        var hi = orsPrimitive.HierarchyIndex;
                        var chainDynamic = false;
                        while (hi >= 0 && hi < orsPrimitive.Hierarchy.Length)
                        {
                            if (hi >= trainCarShape.XNAMatrices.Length)
                            {
                                Trace.TraceWarning("Cab static batching: hierarchy out of bounds in {0} - batching disabled for this cab.", Path.GetFileName(filePath));
                                return null;
                            }
                            Matrix.Multiply(ref chain, ref trainCarShape.XNAMatrices[hi], out chain);
                            if (dynamicMatrices.Contains(hi))
                                chainDynamic = true;
                            hi = orsPrimitive.Hierarchy[hi];
                        }
                        if (chainDynamic)
                            continue; // animated or visibility-toggled part - leave it separate

                        candidates.Add(new MergeCandidate
                        {
                            Primitive = orsPrimitive,
                            MstsPrimitive = mstsPrimitive,
                            VertexData = vertexData,
                            Chain = chain,
                            NightOnly = nightOnly,
                        });
                    }

                    // Group by (Material, NightOnly); split batches at the 16-bit index limit.
                    foreach (var group in candidates.GroupBy(c => (c.Primitive.Material, c.NightOnly)))
                    {
                        var vertexList = new List<VertexPositionNormalTexture>(MaxVerticesPerBatch);
                        var indexList = new List<ushort>();
                        var sourceList = new List<(int hierarchyIndex, Matrix chain)>();
                        var maxRadiusSq = 0f;

                        void Flush()
                        {
                            if (vertexList.Count == 0)
                                return;
                            var radius = (float)Math.Sqrt(maxRadiusSq) + 0.5f; // margin for safety
                            var batch = new CabStaticBatch(group.Key.Material, group.Key.NightOnly, radius, viewingDistance);
                            foreach (var source in sourceList)
                                batch.AddSource(source.hierarchyIndex, source.chain);
                            var vertexArray = vertexList.ToArray();
                            var indexArray = indexList.ToArray();
                            var primitiveCount = indexArray.Length / 3;
                            var batchMaterial = group.Key.Material;
                            GpuBufferQueue.Enqueue(() =>
                            {
                                var vb = new VertexBuffer(graphicsDevice, typeof(VertexPositionNormalTexture), vertexArray.Length, BufferUsage.WriteOnly);
                                vb.SetData(vertexArray);
                                var ib = new IndexBuffer(graphicsDevice, typeof(short), indexArray.Length, BufferUsage.WriteOnly);
                                ib.SetData(indexArray);
                                batch.Primitive.Attach(batchMaterial, vb, ib, primitiveCount, graphicsDevice);
                                batch.IsReady = true;
                            });
                            batches.Add(batch);
                            vertexList.Clear();
                            indexList.Clear();
                            sourceList.Clear();
                            maxRadiusSq = 0f;
                        }

                        foreach (var candidate in group)
                        {
                            // A single primitive bigger than the 16-bit index limit stays individual.
                            if (candidate.VertexData.Length > MaxVerticesPerBatch)
                                continue;
                            // Split before exceeding the 16-bit vertex limit.
                            if (vertexList.Count > 0 && vertexList.Count + candidate.VertexData.Length > MaxVerticesPerBatch)
                                Flush();

                            var bakedBase = vertexList.Count;
                            var normalMatrix = InverseTranspose(candidate.Chain);
                            foreach (var v in candidate.VertexData)
                            {
                                var pos = Vector3.Transform(v.Position, candidate.Chain);
                                var nrm = Vector3.Transform(v.Normal, normalMatrix);
                                if (nrm.LengthSquared() > 0)
                                    nrm.Normalize();
                                vertexList.Add(new VertexPositionNormalTexture { Position = pos, Normal = nrm, TextureCoordinate = v.TextureCoordinate });
                                var distSq = pos.LengthSquared();
                                if (distSq > maxRadiusSq)
                                    maxRadiusSq = distSq;
                            }
                            foreach (vertex_idx vi in candidate.MstsPrimitive.indexed_trilist.vertex_idxs)
                            {
                                indexList.Add((ushort)(vi.a + bakedBase));
                                indexList.Add((ushort)(vi.b + bakedBase));
                                indexList.Add((ushort)(vi.c + bakedBase));
                            }
                            sourceList.Add((candidate.Primitive.HierarchyIndex, candidate.Chain));
                            skipSet.Add(candidate.Primitive);
                        }
                        Flush();
                    }
                }
            }

            if (batches.Count == 0)
                return null;

            return new CabStaticBatchResult(batches, skipSet);
        }

        /// <summary>Normal matrix = transpose(inverse(M)) for row-vector vertex normals.</summary>
        static Matrix InverseTranspose(Matrix m)
        {
            Matrix.Invert(ref m, out var inv);
            // transpose the upper-left 3x3 (translation row/col irrelevant for normals)
            (inv.M21, inv.M12) = (inv.M12, inv.M21);
            (inv.M31, inv.M13) = (inv.M13, inv.M31);
            (inv.M32, inv.M23) = (inv.M23, inv.M32);
            return inv;
        }
    }
}
