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
using System.IO;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ORTS.Common;
using Orts.Formats.Msts;
using Orts.Viewer3D;

namespace Orts.Android.ConsistPreview
{
    /// <summary>
    /// Bounded LRU texture cache for the consist preview.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Textures are resolved <c>.dds</c> first (pre-compressed, no CPU decompression),
    /// then <c>.ace</c> as a fallback. When neither is found, a small solid-gray
    /// <see cref="Texture2D"/> is returned so rendering never stalls on a missing asset.
    /// </para>
    /// <para>
    /// All GPU resources are created on the render thread (the thread that owns the
    /// <see cref="GraphicsDevice"/>) and disposed when <see cref="DisposeAsync"/> is called.
    /// </para>
    /// </remarks>
    internal sealed class PreviewTextureCache : IDisposable
    {
        private const int MaxCachedTextures = 64;
        private const int MissingTextureSize = 32;
        private static readonly Color MissingTextureColor = new Color(128, 128, 128);

        private readonly GraphicsDevice _device;
        private readonly Dictionary<string, CachedTexture> _byName;
        private readonly LinkedList<string> _lru;
        private Texture2D? _missingTexture;
        private int _missingTextureRefCount = 0;
        private readonly object _missingTextureLock = new();
        private bool _disposed;

        internal PreviewTextureCache(GraphicsDevice device)
        {
            _device = device ?? throw new ArgumentNullException(nameof(device));
            _byName = new Dictionary<string, CachedTexture>(StringComparer.OrdinalIgnoreCase);
            _lru = new LinkedList<string>();
        }

        /// <summary>True when the cache has been disposed.</summary>
        public bool IsDisposed => _disposed;

        /// <summary>
        /// Returns a cached texture for the given image name, loading it on first use.
        /// </summary>
        /// <param name="textureImageName">MSTS shape texture image name (may contain backslashes).</param>
        /// <param name="shapeDirectory">Directory containing the shape file, for bounded texture search.</param>
        /// <returns>A <see cref="Texture2D"/>, never null; returns the gray missing texture on failure.</returns>
        internal Texture2D GetOrLoad(string? textureImageName, string? shapeDirectory = null)
        {
            if (_disposed) return GetMissingTexture();
            if (string.IsNullOrWhiteSpace(textureImageName)) return GetMissingTexture();

            var normalized = FileSystemCompat.NormalizePath(textureImageName);
            var baseName = Path.GetFileNameWithoutExtension(normalized);
            if (string.IsNullOrEmpty(baseName)) return GetMissingTexture();

            // Cache key includes shape directory for bounded texture lookup
            var cacheKey = shapeDirectory != null ? Path.Combine(shapeDirectory, normalized) : normalized;

            lock (_lru)
            {
                if (_byName.TryGetValue(cacheKey, out var cached))
                {
                    Touch(cacheKey);
                    return cached.Texture;
                }
            }

            var texture = LoadTexture(normalized, shapeDirectory);
            if (texture == null) texture = GetMissingTexture();

            lock (_lru)
            {
                if (_disposed)
                {
                    texture?.Dispose();
                    return GetMissingTexture();
                }

                if (_byName.Count >= MaxCachedTextures && _lru.First != null)
                {
                    var evict = _lru.First.Value;
                    _lru.RemoveFirst();
                    if (_byName.TryGetValue(evict, out var old))
                    {
                        _byName.Remove(evict);
                        if (old.IsMissingTexture)
                        {
                            ReleaseMissingTexture();
                        }
                        else
                        {
                            old.Texture.Dispose();
                        }
                    }
                }

                _byName[cacheKey] = new CachedTexture(texture, texture == _missingTexture);
                _lru.AddLast(cacheKey);
            }

            return texture;
        }

        internal Task DisposeAsync()
        {
            if (_disposed) return Task.CompletedTask;
            _disposed = true;

            lock (_lru)
            {
                foreach (var cached in _byName.Values)
                {
                    cached.Texture.Dispose();
                }
                _byName.Clear();
                _lru.Clear();
            }

            lock (_missingTextureLock)
            {
                if (_missingTextureRefCount > 0)
                {
                    // Missing texture is still in use; it will be disposed when ref count reaches 0
                    // via ReleaseMissingTexture
                }
                else if (_missingTexture != null)
                {
                    _missingTexture.Dispose();
                    _missingTexture = null;
                }
            }

            return Task.CompletedTask;
        }

        public void Dispose()
        {
            DisposeAsync().GetAwaiter().GetResult();
        }

        private void Touch(string key)
        {
            var node = _lru.Find(key);
            if (node != null && node != _lru.Last)
            {
                _lru.Remove(node);
                _lru.AddLast(node);
            }
        }

        private Texture2D? LoadTexture(string textureImageName, string? shapeDirectory)
        {
            // Candidate extensions, .dds first for pre-compressed upload.
            // For .ace files, we need the full path since they may be in subdirectories.
            var baseName = Path.GetFileNameWithoutExtension(textureImageName);
            var candidates = new List<string>();

            // Add shape directory if provided
            if (!string.IsNullOrEmpty(shapeDirectory))
            {
                candidates.Add(Path.Combine(shapeDirectory, baseName + ".dds"));
                candidates.Add(Path.Combine(shapeDirectory, baseName + ".ace"));
            }

            // Fallback to original paths
            candidates.Add($"{baseName}.dds");
            candidates.Add(textureImageName); // full path for .ace

            foreach (var candidate in candidates)
            {
                try
                {
                    var resolved = FileSystemCompat.ResolvePath(candidate);
                    if (!File.Exists(resolved)) continue;

                    if (candidate.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
                    {
                        DDSLib.DDSFromFile(resolved, _device, true, out Microsoft.Xna.Framework.Graphics.Texture2D? texture);
                        if (texture != null) return texture;
                    }
                    else if (candidate.EndsWith(".ace", StringComparison.OrdinalIgnoreCase))
                    {
                        var texture = AceFile.Texture2DFromFile(_device, resolved);DDSLib.DDSFromFile(resolved, _device, true, out Microsoft.Xna.Framework.Graphics.Texture2D? texture);
                        if (texture != null) return texture;
                    }
                }
                catch
                {
                    // Fall through to the next candidate or missing texture.
                }
            }

            return null;
        }

        private Texture2D GetMissingTexture()
        {
            lock (_missingTextureLock)
            {
                if (_missingTexture != null)
                {
                    _missingTextureRefCount++;
                    return _missingTexture;
                }

                _missingTexture = new Texture2D(_device, MissingTextureSize, MissingTextureSize, false, SurfaceFormat.Color);
                var data = new byte[MissingTextureSize * MissingTextureSize * 4];
                for (var i = 0; i < data.Length; i += 4)
                {
                    data[i] = MissingTextureColor.R;
                    data[i + 1] = MissingTextureColor.G;
                    data[i + 2] = MissingTextureColor.B;
                    data[i + 3] = MissingTextureColor.A;
                }
                _missingTexture.SetData(data);
                _missingTextureRefCount = 1;
                return _missingTexture;
            }
        }

        internal void ReleaseMissingTexture()
        {
            lock (_missingTextureLock)
            {
                _missingTextureRefCount--;
                if (_missingTextureRefCount <= 0 && _missingTexture != null && _disposed)
                {
                    _missingTexture.Dispose();
                    _missingTexture = null;
                    _missingTextureRefCount = 0;
                }
            }
        }

        private sealed class CachedTexture
        {
            internal CachedTexture(Texture2D texture, bool isMissingTexture = false)
            {
                Texture = texture;
                IsMissingTexture = isMissingTexture;
            }
            internal Texture2D Texture { get; }
            internal bool IsMissingTexture { get; }
        }
    }
}
