// COPYRIGHT 2009, 2010, 2011, 2012, 2013, 2014 by the Open Rails project.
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
// along with Open Rails.  If not, see <http://www.gnu.org/licenses/>.

// This file is the responsibility of the 3D & Environment Team. 

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orts.Viewer3D.Common;
using Orts.Viewer3D.Popups;
using ORTS.Common;
using Color = Microsoft.Xna.Framework.Color;
using Point = Microsoft.Xna.Framework.Point;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace Orts.Viewer3D
{
    [CallOnThread("Loader")]
    public class SharedTextureManager
    {
        const int SelectorDirectoryMaxDepth = 5;
        readonly HashSet<string> SelectorDirectoryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Autumn",
            "AutumnSnow",
            "Snow",
            "Spring",
            "SpringSnow",
            "Winter",
            "WinterSnow",
        };

        public static long AndroidTextureBudgetBytes { get; set; } = 500L * 1024 * 1024;
        public static long CurrentAndroidTextureBytes { get; private set; }
        long _nextVramDiagMb = 200;
        readonly Viewer Viewer;
        readonly GraphicsDevice GraphicsDevice;
        Dictionary<string, Texture2D> Textures = new Dictionary<string, Texture2D>();
        Dictionary<string, bool> TextureMarks = new Dictionary<string, bool>();
        Dictionary<string, long> TextureBytes = new Dictionary<string, long>();
        Dictionary<string, long> TextureLastUsed = new Dictionary<string, long>();
        Dictionary<Texture2D, string> TextureKeys = new Dictionary<Texture2D, string>();
        readonly List<string> SweepKeysScratch = new List<string>();
        readonly List<Texture2D> SweepDisposeScratch = new List<Texture2D>();
        readonly List<KeyValuePair<string, long>> EvictSortScratch = new List<KeyValuePair<string, long>>();
        long TotalTextureBytes;
        long LruClock;

        internal static bool HighlightMissingTextures = false;

        [CallOnThread("Render")]
        internal SharedTextureManager(Viewer viewer, GraphicsDevice graphicsDevice)
        {
            Viewer = viewer;
            GraphicsDevice = graphicsDevice;
            if (Viewer.Settings?.SuppressShapeWarnings == false) HighlightMissingTextures = true;
        }

        /// <summary>
        /// Loads a game texture file; DO NOT use with internal data, use <see cref="LoadInternal(GraphicsDevice, string)"/> instead.
        /// </summary>
        /// <returns>The <see cref="Texture2D"/> created from the given <paramref name="path"/> or a missing placeholder.</returns>
        public Texture2D Get(string path, bool required = false)
        {
            return Get(path, SharedMaterialManager.MissingTexture, required);
        }

        /// <summary>
        /// Loads a game texture file; DO NOT use with internal data, use <see cref="LoadInternal(GraphicsDevice, string)"/> instead.
        /// </summary>
        /// <returns>The <see cref="Texture2D"/> created from the given <paramref name="path"/> or a missing placeholder.</returns>
        public Texture2D Get(string path, Texture2D defaultTexture, bool required = false)
        {
            if (Thread.CurrentThread.Name != "Loader Process")
                Trace.TraceError("SharedTextureManager.Get incorrectly called by {0}; must be Loader Process or crashes will occur.", Thread.CurrentThread.Name);

            if (string.IsNullOrEmpty(path)) return defaultTexture;

            var textureKey = path.ToLowerInvariant();
            if (Textures.TryGetValue(textureKey, out var cachedTex))
            {
                if (cachedTex != null && !cachedTex.IsDisposed)
                {
                    TextureLastUsed[textureKey] = ++LruClock;
                    return cachedTex;
                }
                RemoveTrackedTexture(textureKey, dispose: false);
            }

            // DO NOT add additional formats here without explicit approval
            // - DDS is used for newer, Open Rails-specific content
            // - ACE is used for older, MSTS-specific content
            switch (Path.GetExtension(textureKey))
            {
                case ".dds":
                case ".ace":
                    try
                    {
                        var alreadyKnownMissing = false;

                        var depthPath = path;
                        for (var depth = 0; depth < SelectorDirectoryMaxDepth; depth++)
                        {
                            var dds = FileSystemCompat.ResolvePath(Path.ChangeExtension(depthPath, ".dds"));
                            var ace = FileSystemCompat.ResolvePath(Path.ChangeExtension(depthPath, ".ace"));
                            if (FileSystemCompat.FileExists(dds, out var ddsWasKnownMissing))
                            {
#if ANDROID
                                if (!Formats.Msts.MobileTextureCache.TryLoadCachedTexture(GraphicsDevice, dds, out Texture2D texture))
                                    DDSLib.DDSFromFile(dds, GraphicsDevice, true, out texture);
#else
                                DDSLib.DDSFromFile(dds, GraphicsDevice, true, out Texture2D texture);
#endif
                                return TrackTexture(textureKey, texture);
                            }
                            if (FileSystemCompat.FileExists(ace, out var aceWasKnownMissing))
                            {
#if ANDROID
                                if (!Formats.Msts.MobileTextureCache.TryLoadCachedTexture(GraphicsDevice, ace, out Texture2D aceTexture))
                                    aceTexture = Formats.Msts.AceFile.Texture2DFromFile(GraphicsDevice, ace);
                                return TrackTexture(textureKey, aceTexture);
#else
                                return TrackTexture(textureKey, Formats.Msts.AceFile.Texture2DFromFile(GraphicsDevice, ace));
#endif
                            }
                            alreadyKnownMissing |= ddsWasKnownMissing || aceWasKnownMissing;
                            if (defaultTexture != SharedMaterialManager.MissingTexture)
                            {
                                // This texture has been set to use a non-standard default texture,
                                // use this default texture instead of searching other folders
                                return defaultTexture;
                            }
                            // When a texture is not found, there is no special missing texture defined,
                            // and it is in a selector directory (e.g. "Snow"), we go up a level and
                            // try again. This repeats a fixed number of times, or until we run
                            // out of known selector directories.
                            var directory = Path.GetDirectoryName(depthPath);
                            if (string.IsNullOrEmpty(directory) || !SelectorDirectoryNames.Contains(Path.GetFileName(directory))) break;
                            depthPath = Path.Combine(Path.GetDirectoryName(directory), Path.GetFileName(depthPath));
                        }
                        if (required && !alreadyKnownMissing) Trace.TraceWarning("Ignored missing texture file: {0}", path);
                    }
                    catch (Exception error)
                    {
                        // Decode and I/O failures are not missing-asset results. Do not cache them:
                        // a transient read failure must remain retryable.
                        Trace.WriteLine(new FileLoadException(path, error));
                    }
                    return defaultTexture;
                default:
                    Trace.TraceWarning("Ignored unsupported texture file: {0}", path);
                    return defaultTexture;
            }
        }

        // Internal callers expect a new `Texture2D` for every load so we must also provide a new missing texture for each.
        internal static Texture2D GetInternalMissingTexture(GraphicsDevice graphicsDevice)
        {
            return GraphicsMarshal.Run(() =>
            {
                var texture = new Texture2D(graphicsDevice, 1, 1);
                if (HighlightMissingTextures) texture.SetData(new[] { Color.Magenta });
                else texture.SetData(new[] { Color.Gray });
                return texture;
            });
        }

        /// <summary>
        /// Loads an internal texture file; DO NOT use with game data, use <see cref="Get(string, bool)"/> instead.
        /// </summary>
        /// <returns>The <see cref="Texture2D"/> created from the given <paramref name="path"/> or a missing placeholder.</returns>
        public static Texture2D LoadInternal(GraphicsDevice graphicsDevice, string path)
        {
            path = FileSystemCompat.ResolvePath(path);
            if (!File.Exists(path))
            {
                Trace.TraceError("Missing internal file: {0}", path);
                return GetInternalMissingTexture(graphicsDevice);
            }

            // DO NOT add additional formats here without explicit approval
            // - BMP is used for ETCS/DMI
            // - PNG is used for everything else
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".bmp":
                case ".png":
                    return GraphicsMarshal.Run(() => Texture2D.FromFile(graphicsDevice, path));
                default:
                    Trace.TraceError("Unsupported internal file: {0}", path);
                    return GetInternalMissingTexture(graphicsDevice);
            }
        }

        /// <summary>
        /// Loads an internal texture file; DO NOT use with game data, use <see cref="Get(string, bool)"/> instead.
        /// </summary>
        /// <returns>The <see cref="Texture2D"/> created from the given <paramref name="path"/> or a missing placeholder.</returns>
        public static Texture2D LoadInternal(GraphicsDevice graphicsDevice, string path, Microsoft.Xna.Framework.Rectangle MapRectangle)
        {
            if (string.IsNullOrEmpty(path)) return SharedMaterialManager.MissingTexture;

            path = FileSystemCompat.ResolvePath(path);
            var ext = Path.GetExtension(path).ToLowerInvariant();

            if (ext == ".bmp" || ext == ".png")
            {
#if WINDOWS
                using (var stream = File.OpenRead(path))
                using (var image = System.Drawing.Image.FromStream(stream))
                using (var memoryStream = new MemoryStream())
                {
                    var mapRectangle = new System.Drawing.Rectangle
                    {
                        Height = MapRectangle.Height,
                        Width = MapRectangle.Width,
                        X = MapRectangle.X,
                        Y = MapRectangle.Y
                    };
                    var imageRect = new Bitmap(image).Clone(mapRectangle, image.PixelFormat);
                    imageRect.Save(memoryStream, System.Drawing.Imaging.ImageFormat.Png);
                    memoryStream.Seek(0, SeekOrigin.Begin);
                    return Texture2D.FromStream(graphicsDevice, memoryStream);
                }
#else
                // Cross-platform: decode the PNG/BMP on the CPU with SkiaSharp and copy out the requested
                // sub-rectangle, then upload via SetData. (System.Drawing is unavailable on macOS/Linux, and
                // Texture2D.GetData may only run on the UI thread whereas texture loading runs on the Loader thread.)
                using (var bmp = SkiaSharp.SKBitmap.Decode(path))
                {
                    var w = MapRectangle.Width;
                    var h = MapRectangle.Height;
                    var region = new Microsoft.Xna.Framework.Color[w * h];
                    for (var y = 0; y < h; y++)
                    {
                        for (var x = 0; x < w; x++)
                        {
                            var c = bmp.GetPixel(MapRectangle.X + x, MapRectangle.Y + y);
                            region[y * w + x] = new Microsoft.Xna.Framework.Color(c.Red, c.Green, c.Blue, c.Alpha);
                        }
                    }
                    return GraphicsMarshal.Run(() =>
                    {
                        var cropped = new Texture2D(graphicsDevice, w, h);
                        cropped.SetData(region);
                        return cropped;
                    });
                }
#endif
            }
            else
            {
                Trace.TraceWarning("Unsupported texture format: {0}", path);
                return SharedMaterialManager.MissingTexture;
            }
        }

        public void Mark()
        {
            TextureMarks.Clear();
            foreach (var path in Textures.Keys)
                TextureMarks.Add(path, false);
        }

        public void Mark(Texture2D texture)
        {
            if (texture != null && TextureKeys.TryGetValue(texture, out var key))
            {
                TextureMarks[key] = true;
                TextureLastUsed[key] = ++LruClock;
            }
        }

        public void Sweep()
        {
            SweepKeysScratch.Clear();
            SweepDisposeScratch.Clear();
            foreach (var kvp in TextureMarks)
            {
                if (!kvp.Value)
                {
#if ANDROID
                    // Cab textures are few and small: never sweep them mid-session — a disposed
                    // cab texture handle renders the cab interior black.
                    if (kvp.Key.IndexOf("cabview", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;
#endif
                    SweepKeysScratch.Add(kvp.Key);
                }
            }
            for (int i = 0; i < SweepKeysScratch.Count; i++)
            {
                var tex = RemoveTrackedTexture(SweepKeysScratch[i], dispose: false);
                if (tex != null) SweepDisposeScratch.Add(tex);
            }

            if (TotalTextureBytes > AndroidTextureBudgetBytes)
                CollectEvictLruTextures((long)(AndroidTextureBudgetBytes * 0.85), SweepDisposeScratch);

            if (SweepDisposeScratch.Count > 0)
            {
                var toDispose = SweepDisposeScratch.ToArray();
                GraphicsMarshal.Run(() =>
                {
                    for (int i = 0; i < toDispose.Length; i++)
                        try { if (!toDispose[i].IsDisposed) toDispose[i].Dispose(); } catch { }
                });
            }
        }

        Texture2D TrackTexture(string key, Texture2D texture)
        {
            if (texture == null)
                return SharedMaterialManager.MissingTexture;

            long bytes = EstimateTextureBytes(texture);
            if (Textures.TryGetValue(key, out var oldTex) && oldTex != null && !ReferenceEquals(oldTex, texture))
                TextureKeys.Remove(oldTex);
            if (TextureBytes.TryGetValue(key, out var oldBytes))
                TotalTextureBytes = Math.Max(0, TotalTextureBytes - oldBytes);
            Textures[key] = texture;
            TextureKeys[texture] = key;
            TextureBytes[key] = bytes;
            TextureLastUsed[key] = ++LruClock;
            TotalTextureBytes += bytes;
            CurrentAndroidTextureBytes = TotalTextureBytes;
#if ANDROID
            long curMb = TotalTextureBytes / (1024 * 1024);
            if (curMb >= _nextVramDiagMb)
            {
                _nextVramDiagMb = curMb + 200;
                long astcB = 0, etcB = 0, colorB = 0, compactB = 0;
                int astcN = 0, etcN = 0, colorN = 0, compactN = 0;
                foreach (var kv in Textures)
                {
                    var t = kv.Value;
                    if (t == null) continue;
                    long tb = TextureBytes.TryGetValue(kv.Key, out var bVal) ? bVal : 0;
                    if (t.Tag is Formats.Msts.AceInfo ai && ai.AstcBlockSize > 0) { astcB += tb; astcN++; }
                    else if (t.Format == SurfaceFormat.Rgb8Etc2 || t.Format == SurfaceFormat.Rgba8Etc2) { etcB += tb; etcN++; }
                    else if (t.Format == SurfaceFormat.Bgr565 || t.Format == SurfaceFormat.Bgra4444 || t.Format == SurfaceFormat.Bgra5551) { compactB += tb; compactN++; }
                    else { colorB += tb; colorN++; }
                }
                Console.WriteLine($"VramDiag: total={curMb}MB ASTC={astcB / 1048576}MB({astcN}) ETC2={etcB / 1048576}MB({etcN}) Color32={colorB / 1048576}MB({colorN}) 16bit={compactB / 1048576}MB({compactN})");
            }
#endif

#if ANDROID
            // Safety valve: during initial World.Load() all textures are marked so Sweep()
            // cannot evict them. If VRAM approaches the user's budget (e.g. 384MB -> 857MB
            // on heavy routes like INDRAILV2), step down newly loaded world textures so the
            // process does not hit a Gen2 GC death spiral and get OOM-killed by Android.
            if (TotalTextureBytes > (long)(AndroidTextureBudgetBytes * 0.85)
                && Formats.Msts.MobileTextureCache.TextureMode == Formats.Msts.MobileTextureMode.FullRgba)
            {
                var nextMode = Formats.Msts.MobileTextureCache.Etc2Supported
                    ? Formats.Msts.MobileTextureMode.Etc2Hardware
                    : Formats.Msts.MobileTextureMode.Compact16Bit;
                Formats.Msts.MobileTextureCache.TextureMode = nextMode;
                Trace.TraceWarning("VRAM {0}MB reached 85% of budget {1}MB — switching remaining non-cab textures to {2}.",
                    TotalTextureBytes / (1024 * 1024), AndroidTextureBudgetBytes / (1024 * 1024), nextMode);
            }
            bool isCompressedMode = Formats.Msts.MobileTextureCache.TextureMode == Formats.Msts.MobileTextureMode.Etc2Hardware
                || Formats.Msts.MobileTextureCache.TextureMode == Formats.Msts.MobileTextureMode.Astc4x4
                || Formats.Msts.MobileTextureCache.TextureMode == Formats.Msts.MobileTextureMode.Astc6x6;
            if (!isCompressedMode && TotalTextureBytes > AndroidTextureBudgetBytes && Formats.Msts.MobileTextureCache.MaxTextureSize > 512)
            {
                Formats.Msts.MobileTextureCache.MaxTextureSize = 512;
                Trace.TraceWarning("VRAM {0}MB exceeded budget {1}MB — lowering MaxTextureSize to 512 for remaining textures.",
                    TotalTextureBytes / (1024 * 1024), AndroidTextureBudgetBytes / (1024 * 1024));
            }
#endif

            // Only evict off-tile (unmarked) textures during Sweep() after Mark() completes.
            // Never forcefully dispose actively referenced textures while World.Load() is loading,
            // as Materials retain direct Texture2D references and disposed handles turn tracks grey and terrain black.
            return texture;
        }

        Texture2D RemoveTrackedTexture(string key, bool dispose)
        {
            Texture2D removable = null;
            if (Textures.TryGetValue(key, out var tex))
            {
                if (tex != null)
                    TextureKeys.Remove(tex);
                if (tex != null && !tex.IsDisposed
                    && tex != SharedMaterialManager.MissingTexture
                    && tex != SharedMaterialManager.DefaultSnowTexture
                    && tex != SharedMaterialManager.DefaultDMSnowTexture)
                {
                    if (dispose)
                        GraphicsMarshal.Run(() => { try { tex.Dispose(); } catch { } });
                    else
                        removable = tex;
                }
                Textures.Remove(key);
            }
            if (TextureBytes.TryGetValue(key, out var bytes))
            {
                TotalTextureBytes = Math.Max(0, TotalTextureBytes - bytes);
                CurrentAndroidTextureBytes = TotalTextureBytes;
                TextureBytes.Remove(key);
            }
            TextureLastUsed.Remove(key);
            return removable;
        }

        void CollectEvictLruTextures(long targetBytes, List<Texture2D> toDispose)
        {
            if (TextureMarks.Count == 0)
                return;

            EvictSortScratch.Clear();
            foreach (var kvp in TextureLastUsed)
                EvictSortScratch.Add(kvp);
            EvictSortScratch.Sort(static (a, b) => a.Value.CompareTo(b.Value));

            for (int i = 0; i < EvictSortScratch.Count; i++)
            {
                if (TotalTextureBytes <= targetBytes)
                    break;
                var key = EvictSortScratch[i].Key;
                if (TextureMarks.TryGetValue(key, out var marked) && marked)
                    continue;
#if ANDROID
                // Never evict cab textures under VRAM pressure — they are small and their
                // disposal black-outs the whole cab interior.
                if (key.IndexOf("cabview", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
#endif
                var tex = RemoveTrackedTexture(key, dispose: false);
                if (tex != null) toDispose.Add(tex);
            }
        }

        static long EstimateTextureBytes(Texture2D tex)
        {
            float bpp;
            if (tex.Tag is Formats.Msts.AceInfo ai && ai.AstcBlockSize > 0)
            {
                bpp = 16.0f / (ai.AstcBlockSize * ai.AstcBlockSize);
            }
            else
            {
                bpp = tex.Format switch
                {
                    SurfaceFormat.Rgb8Etc2 => 0.5f,
                    SurfaceFormat.Dxt1 => 0.5f,
                    SurfaceFormat.Rgba8Etc2 => 1.0f,
                    SurfaceFormat.Dxt3 => 1.0f,
                    SurfaceFormat.Dxt5 => 1.0f,
                    SurfaceFormat.Bgr565 => 2.0f,
                    SurfaceFormat.Bgra4444 => 2.0f,
                    SurfaceFormat.Bgra5551 => 2.0f,
                    _ => 4.0f
                };
            }
            double baseBytes = (double)tex.Width * tex.Height * bpp;
            if (tex.LevelCount > 1)
                baseBytes *= 1.334;
            return Math.Max(4, (long)baseBytes);
        }

        [CallOnThread("Updater")]
        public string GetStatus()
        {
            return Viewer.Catalog.GetPluralStringFmt("{0:F0} texture", "{0:F0} textures", Textures.Keys.Count);
        }
    }

    [CallOnThread("Loader")]
    public class SharedMaterialManager
    {
        readonly Viewer Viewer;
        IDictionary<(string, string, int, float, Effect), Material> Materials = new Dictionary<(string, string, int, float, Effect), Material>();
        IDictionary<(string, string, int, float, Effect), bool> MaterialMarks = new Dictionary<(string, string, int, float, Effect), bool>();

        public readonly LightConeShader LightConeShader;
        public readonly LightGlowShader LightGlowShader;
        public readonly ParticleEmitterShader ParticleEmitterShader;
        public readonly PopupWindowShader PopupWindowShader;
        public readonly PrecipitationShader PrecipitationShader;
        public readonly SceneryShader SceneryShader;
        public readonly ShadowMapShader ShadowMapShader;
        public readonly SkyShader SkyShader;
        public readonly DebugShader DebugShader;
        public readonly CabShader CabShader;
        public readonly FsrShader FsrShader;

        public static Texture2D MissingTexture;
        public static Texture2D DefaultSnowTexture;
        public static Texture2D DefaultDMSnowTexture;

        [CallOnThread("Render")]
        public SharedMaterialManager(Viewer viewer)
        {
            Viewer = viewer;
#if ANDROID
            RollingStock.CABTextureManager.Reset();
            SceneryMaterial.ClearSamplerStates();
            ForestPrimitive.ResetSectionMap();
#endif
            // TODO: Move to Loader process.
            LightConeShader = new LightConeShader(viewer.RenderProcess.GraphicsDevice);
            LightGlowShader = new LightGlowShader(viewer.RenderProcess.GraphicsDevice);
            ParticleEmitterShader = new ParticleEmitterShader(viewer.RenderProcess.GraphicsDevice);
            PopupWindowShader = new PopupWindowShader(viewer, viewer.RenderProcess.GraphicsDevice);
            PrecipitationShader = new PrecipitationShader(viewer.RenderProcess.GraphicsDevice);
            SceneryShader = new SceneryShader(viewer.RenderProcess.GraphicsDevice);
            var microtexPath = viewer.Simulator.RoutePath + @"/TERRTEX/microtex";
            try
            {
                if (File.Exists(microtexPath + ".dds"))
                {
                    DDSLib.DDSFromFile(microtexPath + ".dds", viewer.GraphicsDevice, true, out Texture2D microtex);
                    SceneryShader.OverlayTexture = microtex;
                }
                else if (File.Exists(microtexPath + ".ace"))
                {
                    SceneryShader.OverlayTexture = Formats.Msts.AceFile.Texture2DFromFile(viewer.GraphicsDevice, microtexPath + ".ace");
                }
            }
            catch (InvalidDataException error)
            {
                Trace.TraceWarning("Skipped texture with error: {1} in {0}", microtexPath, error.Message);
            }
            catch (Exception error)
            {
                Trace.WriteLine(new FileLoadException(microtexPath, error));
            }
            ShadowMapShader = new ShadowMapShader(viewer.RenderProcess.GraphicsDevice);
            SkyShader = new SkyShader(viewer.RenderProcess.GraphicsDevice);
            DebugShader = new DebugShader(viewer.RenderProcess.GraphicsDevice);
            CabShader = new CabShader(viewer.RenderProcess.GraphicsDevice, Vector4.One, Vector4.One, Vector3.One, Vector3.One);
#if ANDROID
            try
            {
                FsrShader = new FsrShader(viewer.RenderProcess.GraphicsDevice);
            }
            catch { }
#endif

            MissingTexture = SharedTextureManager.GetInternalMissingTexture(viewer.RenderProcess.GraphicsDevice);

            // Managing default snow textures
            var defaultSnowTexturePath = viewer.Simulator.RoutePath + @"/TERRTEX/SNOW/ORTSDefaultSnow.ace";
            DefaultSnowTexture = Viewer.TextureManager.Get(defaultSnowTexturePath);
            var defaultDMSnowTexturePath = viewer.Simulator.RoutePath + @"/TERRTEX/SNOW/ORTSDefaultDMSnow.ace";
            DefaultDMSnowTexture = Viewer.TextureManager.Get(defaultDMSnowTexturePath);
        }

#if ANDROID
        static MethodInfo _activateShaderProgramMethod;
        static bool _activateShaderProgramLookupDone;

        /// <summary>
        /// Compiles and links every GL shader program the active settings can use, on the render
        /// thread, while the loading screen is still up. MonoGame links (compiles+links GLSL) a
        /// vertex/pixel shader pair lazily on the first draw that uses it (ShaderProgramCache.Link
        /// via GraphicsDevice.ActivateShaderProgram); EffectPass.Apply() alone does NOT link.
        /// On Mali each link can take 100s of ms, so linking during the first cab frames caused a
        /// multi-second ~3 FPS stall right after loading finished. Must be called on the render
        /// thread (via GraphicsMarshal.Run).
        /// </summary>
        public void WarmupShaderPrograms()
        {
            var gd = Viewer?.RenderProcess?.GraphicsDevice;
            if (gd == null || gd.IsDisposed) return;

            if (!_activateShaderProgramLookupDone)
            {
                _activateShaderProgramLookupDone = true;
                try
                {
                    _activateShaderProgramMethod = typeof(GraphicsDevice).GetMethod(
                        "ActivateShaderProgram",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                        null, Type.EmptyTypes, null);
                }
                catch { }
            }

            bool level9_3 = Viewer.Settings.IsDirectXFeatureLevelIncluded(ORTS.Settings.UserSettings.DirectXFeature.Level9_3);
            bool simplifyVariants = SceneryMaterial.AndroidSimplifyVariants || !level9_3;
            string skipSuffix = simplifyVariants ? "Level9_3" : "Level9_1";

            var sw = Stopwatch.StartNew();
            int techniquesWarmed = 0, passesWarmed = 0, failed = 0;

            void WarmEffect(Effect fx, string onlyTechnique = null)
            {
                if (fx == null) return;
                int effPasses = 0, effFailed = 0;
                var effSw = Stopwatch.StartNew();
                try
                {
                    foreach (var tech in fx.Techniques)
                    {
                        if (tech == null) continue;
                        if (onlyTechnique != null && tech.Name != onlyTechnique) continue;
                        // SceneryShader has Level9_1 and Level9_3 twins; only one set is ever used.
                        if (ReferenceEquals(fx, SceneryShader) && !string.IsNullOrEmpty(skipSuffix) && tech.Name.Contains(skipSuffix)) continue;
                        fx.CurrentTechnique = tech;
                        foreach (var pass in tech.Passes)
                        {
                            try
                            {
                                pass.Apply();
                                if (_activateShaderProgramMethod != null)
                                    _activateShaderProgramMethod.Invoke(gd, null);
                                passesWarmed++;
                                effPasses++;
                            }
                            catch (Exception ex)
                            {
                                failed++;
                                effFailed++;
                                var inner = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
                                Console.WriteLine($"ShaderWarmup: {fx.GetType().Name}/{tech.Name} failed: {inner.Message}");
                            }
                        }
                        techniquesWarmed++;
                    }
                    if (fx.Techniques.Count > 0)
                        fx.CurrentTechnique = fx.Techniques[0];
                }
                catch (Exception ex)
                {
                    failed++;
                    effFailed++;
                    Console.WriteLine($"ShaderWarmup: {fx.GetType().Name} failed: {ex.GetBaseException().Message}");
                }
                Console.WriteLine($"ShaderWarmup: {fx.GetType().Name} passes={effPasses} failed={effFailed} in {effSw.ElapsedMilliseconds}ms");
            }

            WarmEffect(SceneryShader);
            WarmEffect(SkyShader);
            WarmEffect(PrecipitationShader);
            WarmEffect(ParticleEmitterShader);
            WarmEffect(PopupWindowShader);
            WarmEffect(LightConeShader);
            WarmEffect(LightGlowShader);
            WarmEffect(DebugShader);
            WarmEffect(CabShader);
            if (Viewer.Settings.DynamicShadows && Orts.Viewer3D.Processes.RenderProcess.ShadowMapCount > 0)
                WarmEffect(ShadowMapShader);
            if (FsrShader != null)
            {
                if (Orts.Viewer3D.Processes.RenderProcess.AndroidUpscaleMode == 3 && FsrShader.Techniques["Sgsr1"] != null)
                    WarmEffect(FsrShader, "Sgsr1");
                else if (FsrShader.Techniques["FsrEasuRcasCombined"] != null)
                    WarmEffect(FsrShader, "FsrEasuRcasCombined");
                else
                {
                    WarmEffect(FsrShader, "FsrEasu");
                    WarmEffect(FsrShader, "FsrRcas");
                }
            }

            Console.WriteLine($"ShaderWarmup: technique={techniquesWarmed} pass={passesWarmed} failed={failed} linkHook={_activateShaderProgramMethod != null} in {sw.ElapsedMilliseconds}ms");
        }
#endif

        public Material Load(string materialName, string textureName = null, int options = 0, float mipMapBias = 0f, Effect effect = null)
        {
            var materialKey = (materialName, textureName?.ToLowerInvariant(), options, mipMapBias, effect);
            if (!Materials.ContainsKey(materialKey))
            {
                switch (materialName)
                {
                    case "Debug":
                        Materials[materialKey] = new HUDGraphMaterial(Viewer);
                        break;
                    case "DebugNormals":
                        Materials[materialKey] = new DebugNormalMaterial(Viewer);
                        break;
                    case "Forest":
                        Materials[materialKey] = new ForestMaterial(Viewer, textureName);
                        break;
                    case "Label3D":
                        Materials[materialKey] = new Label3DMaterial(Viewer);
                        break;
                    case "LightCone":
                        Materials[materialKey] = new LightConeMaterial(Viewer);
                        break;
                    case "LightGlow":
                        Materials[materialKey] = new LightGlowMaterial(Viewer, textureName);
                        break;
                    case "PopupWindow":
                        Materials[materialKey] = new PopupWindowMaterial(Viewer);
                        break;
                    case "ParticleEmitter":
                        Materials[materialKey] = new ParticleEmitterMaterial(Viewer, textureName);
                        break;
                    case "Precipitation":
                        Materials[materialKey] = new PrecipitationMaterial(Viewer);
                        break;
                    case "Scenery":
                        Materials[materialKey] = new SceneryMaterial(Viewer, textureName, (SceneryMaterialOptions)options, mipMapBias);
                        break;
                    case "ShadowMap":
                        Materials[materialKey] = new ShadowMapMaterial(Viewer);
                        break;
                    case "SignalLight":
                        Materials[materialKey] = new SignalLightMaterial(Viewer, textureName);
                        break;
                    case "SignalLightGlow":
                        Materials[materialKey] = new SignalLightGlowMaterial(Viewer);
                        break;
                    case "Sky":
                        Materials[materialKey] = new SkyMaterial(Viewer);
                        break;
                    case "MSTSSky":
                        Materials[materialKey] = new MSTSSkyMaterial(Viewer);
                        break;
                    case "SpriteBatch":
                        Materials[materialKey] = new SpriteBatchMaterial(Viewer, effect: effect);
                        break;
                    case "Terrain":
                        Materials[materialKey] = new TerrainMaterial(Viewer, textureName, SharedMaterialManager.MissingTexture);
                        break;
                    case "TerrainShared":
                        Materials[materialKey] = new TerrainSharedMaterial(Viewer, textureName);
                        break;
                    case "TerrainSharedDistantMountain":
                        Materials[materialKey] = new TerrainSharedDistantMountain(Viewer, textureName);
                        break;
                    case "Transfer":
                        Materials[materialKey] = new TransferMaterial(Viewer, textureName);
                        break;
                    case "Water":
                        Materials[materialKey] = new WaterMaterial(Viewer, textureName);
                        break;
                    case "Screen":
                        Materials[materialKey] = new ScreenMaterial(Viewer, textureName, options);
                        break;
                    default:
                        Trace.TraceInformation("Skipped unknown material type {0}", materialName);
                        Materials[materialKey] = new YellowMaterial(Viewer);
                        break;
                }
            }
            return Materials[materialKey];
        }

        public bool LoadNightTextures()
        {
            int count = 0;
            foreach (SceneryMaterial material in from material in Materials.Values
                                                 where material is SceneryMaterial
                                                 select material)
            {
                if (material.LoadNightTexture())
                    count++;
                if (count >= 20)
                {
                    count = 0;
                    // retest if there is enough free memory left;
                    var remainingMemorySpace = Viewer.LoadMemoryThreshold - Viewer.Game.HostProcess.CPUMemoryWorkingSet;
                    if (remainingMemorySpace < 0)
                    {
                        return false; // too bad, no more space, other night textures won't be loaded
                    }
                }
            }
            return true;
        }

        public bool LoadDayTextures()
        {
            int count = 0;
            foreach (SceneryMaterial material in from material in Materials.Values
                                                 where material is SceneryMaterial
                                                 select material)
            {
                if (material.LoadDayTexture())
                    count++;
                if (count >= 20)
                {
                    count = 0;
                    // retest if there is enough free memory left;
                    var remainingMemorySpace = Viewer.LoadMemoryThreshold - Viewer.Game.HostProcess.CPUMemoryWorkingSet;
                    if (remainingMemorySpace < 0)
                    {
                        return false; // too bad, no more space, other night textures won't be loaded
                    }
                }
            }
            return true;
        }

        public void Mark()
        {
            MaterialMarks.Clear();
            foreach (var kvp in Materials)
            {
                kvp.Value.MarkKey = kvp.Key;
                MaterialMarks.Add(kvp.Key, false);
            }
        }

        public void Mark(Material material)
        {
            MaterialMarks[material.MarkKey] = true;
        }

        public void Sweep()
        {
            foreach (var path in MaterialMarks.Where(kvp => !kvp.Value).Select(kvp => kvp.Key))
                Materials.Remove(path);
        }

        public void LoadPrep()
        {
            if (Viewer.Settings.UseMSTSEnv == false)
            {
                Viewer.World.Sky.LoadPrep();
                sunDirection = Viewer.World.Sky.SolarDirection;
            }
            else
            {
                Viewer.World.MSTSSky.LoadPrep();
                sunDirection = Viewer.World.MSTSSky.mstsskysolarDirection;
            }
        }


        [CallOnThread("Updater")]
        public string GetStatus()
        {
            return Viewer.Catalog.GetPluralStringFmt("{0:F0} material", "{0:F0} materials", Materials.Keys.Count);
        }

        public static Color FogColor = new Color(110, 110, 110, 255);

        internal Vector3 sunDirection;
        bool lastLightState;
        double fadeStartTimer;
        float fadeDuration = -1;
        float clampValue = 1;
        float distance = 1000;
        internal void UpdateShaders()
        {
            if (Viewer.Settings.UseMSTSEnv == false)
                sunDirection = Viewer.World.Sky.SolarDirection;
            else
                sunDirection = Viewer.World.MSTSSky.mstsskysolarDirection;

            SceneryShader.SetLightVector_ZFar(sunDirection, Viewer.Settings.ViewingDistance);

            // Headlight illumination
            if (Viewer.PlayerLocomotiveViewer != null
                && Viewer.PlayerLocomotiveViewer.lightDrawer != null
                && Viewer.PlayerLocomotiveViewer.lightDrawer.HasLightCone)
            {
                var lightDrawer = Viewer.PlayerLocomotiveViewer.lightDrawer;
                var lightState = lightDrawer.IsLightConeActive;
                if (lightState != lastLightState)
                {
                    if (lightDrawer.LightConeFadeIn > 0)
                    {
                        fadeStartTimer = Viewer.Simulator.GameTime;
                        fadeDuration = lightDrawer.LightConeFadeIn;
                    }
                    else if (lightDrawer.LightConeFadeOut > 0)
                    {
                        fadeStartTimer = Viewer.Simulator.GameTime;
                        fadeDuration = -lightDrawer.LightConeFadeOut;
                    }
                    lastLightState = lightState;
                }
                else if (!lastLightState && fadeDuration < 0 && Viewer.Simulator.GameTime > fadeStartTimer - fadeDuration)
                {
                    fadeDuration = 0;
                }
                if (!lightState && fadeDuration == 0)
                    // This occurs when switching locos and needs to be handled or we get lingering light.
                    SceneryShader.SetHeadlightOff();
                else
                {
                    if (sunDirection.Y <= -0.05)
                    {
                        clampValue = 1; // at nighttime max headlight
                        distance = lightDrawer.LightConeDistance; // and max distance
                    }
                    else if (sunDirection.Y >= 0.15)
                    {
                        clampValue = 0.5f; // at daytime min headlight
                        distance = lightDrawer.LightConeDistance * 0.1f; // and min distance

                    }
                    else
                    {
                        clampValue = 1 - 2.5f * (sunDirection.Y + 0.05f); // in the meantime interpolate
                        distance = lightDrawer.LightConeDistance * (1 - 4.5f * (sunDirection.Y + 0.05f)); //ditto
                    }
                    SceneryShader.SetHeadlight(ref lightDrawer.LightConePosition, ref lightDrawer.LightConeDirection, distance, lightDrawer.LightConeMinDotProduct, (float)(Viewer.Simulator.GameTime - fadeStartTimer), fadeDuration, clampValue, ref lightDrawer.LightConeColor);
                }
            }
            else
            {
                SceneryShader.SetHeadlightOff();
            }
            // End headlight illumination
            if (Viewer.Settings.UseMSTSEnv == false)
            {
                SceneryShader.Overcast = Viewer.Simulator.Weather.CloudCoverFactor;
                SceneryShader.SetFog(Viewer.Simulator.Weather.VisibilityM, ref SharedMaterialManager.FogColor);
                ParticleEmitterShader.SetFog(Viewer.Simulator.Weather.VisibilityM, ref SharedMaterialManager.FogColor);
                SceneryShader.ViewerPos = Viewer.Camera.XnaLocation(Viewer.Camera.CameraWorldLocation);
            }
            else
            {
                SceneryShader.Overcast = Viewer.World.MSTSSky.mstsskyovercastFactor;
                SceneryShader.SetFog(Viewer.World.MSTSSky.mstsskyfogDistance, ref SharedMaterialManager.FogColor);
                ParticleEmitterShader.SetFog(Viewer.Simulator.Weather.VisibilityM, ref SharedMaterialManager.FogColor);
                SceneryShader.ViewerPos = Viewer.Camera.XnaLocation(Viewer.Camera.CameraWorldLocation);
            }
        }
    }

    public abstract class Material
    {
        public readonly Viewer Viewer;
        public readonly string Key;
        internal (string, string, int, float, Effect) MarkKey;

        protected Material(Viewer viewer, string key)
        {
            Viewer = viewer;
            Key = key;
        }

        public override string ToString()
        {
            if (String.IsNullOrEmpty(Key))
                return GetType().Name;
            return String.Format("{0}({1})", GetType().Name, Key);
        }

        public virtual void SetState(GraphicsDevice graphicsDevice, Material previousMaterial) { }
        public virtual void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix) { }
        public virtual void ResetState(GraphicsDevice graphicsDevice) { }

        public virtual bool GetBlending() { return false; }
        public virtual Texture2D GetShadowTexture() { return null; }
        public virtual SamplerState GetShadowTextureAddressMode() { return SamplerState.LinearWrap; }
        public int KeyLengthRemainder() //used as a "pseudorandom" number
        {
            if (String.IsNullOrEmpty(Key))
                return 0;
            return Key.Length % 10;
        }

        [CallOnThread("Loader")]
        public virtual void Mark()
        {
            Viewer.MaterialManager.Mark(this);
        }
    }

    public class EmptyMaterial : Material
    {
        public EmptyMaterial(Viewer viewer)
            : base(viewer, null)
        {
        }
    }

    public class BasicMaterial : Material
    {
        public BasicMaterial(Viewer viewer, string key)
            : base(viewer, key)
        {
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {
            foreach (var item in renderItems)
                item.RenderPrimitive.Draw(graphicsDevice);
        }
    }

    public class BasicBlendedMaterial : BasicMaterial
    {
        public BasicBlendedMaterial(Viewer viewer, string key)
            : base(viewer, key)
        {
        }

        public override bool GetBlending()
        {
            return true;
        }
    }

    public class SpriteBatchMaterial : BasicBlendedMaterial
    {
        public readonly SpriteBatch SpriteBatch;

        readonly BlendState BlendState = BlendState.NonPremultiplied;
        readonly Effect Effect;

        public SpriteBatchMaterial(Viewer viewer, Effect effect = null)
            : base(viewer, null)
        {
            SpriteBatch = new SpriteBatch(Viewer.RenderProcess.GraphicsDevice);
            Effect = effect;
        }

        public SpriteBatchMaterial(Viewer viewer, BlendState blendState, Effect effect = null)
            : this(viewer, effect: effect)
        {
            BlendState = blendState;
        }

        public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
        {
            SpriteBatch.Begin(SpriteSortMode.Deferred, BlendState, effect: Effect);
        }

        public override void ResetState(GraphicsDevice graphicsDevice)
        {
            SpriteBatch.End();

            graphicsDevice.BlendState = BlendState.Opaque;
            graphicsDevice.DepthStencilState = DepthStencilState.Default;
        }
    }

    [Flags]
    public enum SceneryMaterialOptions
    {
        None = 0,
        // Diffuse
        Diffuse = 0x1,
        // Alpha test
        AlphaTest = 0x2,
        // Blending
        AlphaBlendingNone = 0x0,
        AlphaBlendingBlend = 0x4,
        AlphaBlendingAdd = 0x8,
        AlphaBlendingMask = 0xC,
        // Shader
        ShaderImage = 0x00,
        ShaderDarkShade = 0x10,
        ShaderHalfBright = 0x20,
        ShaderFullBright = 0x30,
        ShaderVegetation = 0x40,
        ShaderMask = 0x70,
        // Lighting
        Specular0 = 0x000,
        Specular25 = 0x080,
        Specular750 = 0x100,
        SpecularMask = 0x180,
        // Texture address mode
        TextureAddressModeWrap = 0x000,
        TextureAddressModeMirror = 0x200,
        TextureAddressModeClamp = 0x400,
        TextureAddressModeBorder = 0x600,
        TextureAddressModeMask = 0x600,
        // Night texture
        NightTexture = 0x800,
        // Texture to be shown in tunnels and underground (used for 3D cab night textures)
        UndergroundTexture = 0x40000000,
    }

    public class SceneryMaterial : Material
    {
        readonly SceneryMaterialOptions Options;
        readonly float MipMapBias;
        protected Texture2D Texture;
        private readonly string TexturePath;
        protected Texture2D NightTexture;
        byte AceAlphaBits;   // the number of bits in the ace file's alpha channel 
        IEnumerator<EffectPass> ShaderPassesDarkShade;
        IEnumerator<EffectPass> ShaderPassesDarkShadeOpaque;
        IEnumerator<EffectPass> ShaderPassesFullBright;
        IEnumerator<EffectPass> ShaderPassesFullBrightOpaque;
        IEnumerator<EffectPass> ShaderPassesHalfBright;
        IEnumerator<EffectPass> ShaderPassesHalfBrightOpaque;
        IEnumerator<EffectPass> ShaderPassesImage;
        IEnumerator<EffectPass> ShaderPassesImageOpaque;
        IEnumerator<EffectPass> ShaderPassesVegetation;
        IEnumerator<EffectPass> ShaderPasses;
        public static readonly DepthStencilState DepthReadCompareLess = new DepthStencilState
        {
            DepthBufferWriteEnable = false,
            DepthBufferFunction = CompareFunction.Less,
        };
        private static readonly Dictionary<TextureAddressMode, Dictionary<float, SamplerState>> SamplerStates = new Dictionary<TextureAddressMode, Dictionary<float, SamplerState>>();
        public static int AndroidMaxAnisotropy { get; set; } = 2;
        public static float AndroidMipBias { get; set; } = 0.5f;
        public static bool AndroidSimplifyVariants { get; set; } = false;

        internal static void ClearSamplerStates()
        {
            if (SamplerStates.Count == 0) return;
            var states = new List<SamplerState>();
            foreach (var dict in SamplerStates.Values)
                states.AddRange(dict.Values);
            SamplerStates.Clear();
            if (states.Count > 0)
            {
                GraphicsMarshal.Run(() =>
                {
                    foreach (var s in states)
                        try { s.Dispose(); } catch { }
                });
            }
        }

        public SceneryMaterial(Viewer viewer, string texturePath, SceneryMaterialOptions options, float mipMapBias)
            : base(viewer, String.Format("{0}:{1:X}:{2}", texturePath, options, mipMapBias))
        {
            Options = options;
            MipMapBias = mipMapBias;
            TexturePath = texturePath;
            Texture = SharedMaterialManager.MissingTexture;
            NightTexture = SharedMaterialManager.MissingTexture;
            // <CSComment> if "trainset" is in the path (true for night textures for 3DCabs) deferred load of night textures is disabled 
            if (!String.IsNullOrEmpty(texturePath) && (Options & SceneryMaterialOptions.NightTexture) != 0 && ((!viewer.IsDaytime && !viewer.IsNighttime)
                || TexturePath.Contains(@"/trainset/")))
            {
                var nightTexturePath = Helpers.GetNightTextureFile(Viewer.Simulator, texturePath);
                if (!String.IsNullOrEmpty(nightTexturePath))
                    NightTexture = Viewer.TextureManager.Get(nightTexturePath);
                Texture = Viewer.TextureManager.Get(texturePath, true);
            }
            else if ((Options & SceneryMaterialOptions.NightTexture) != 0 && viewer.IsDaytime)
            {
                viewer.NightTexturesNotLoaded = true;
                Texture = Viewer.TextureManager.Get(texturePath, true);
            }

            else if ((Options & SceneryMaterialOptions.NightTexture) != 0 && viewer.IsNighttime)
            {
                var nightTexturePath = Helpers.GetNightTextureFile(Viewer.Simulator, texturePath);
                if (!String.IsNullOrEmpty(nightTexturePath))
                    NightTexture = Viewer.TextureManager.Get(nightTexturePath);
                if (NightTexture != SharedMaterialManager.MissingTexture)
                {
                    viewer.DayTexturesNotLoaded = true;
                }
            }
            else Texture = Viewer.TextureManager.Get(texturePath, true);

            // Record the number of bits in the alpha channel of the original ace file
            var texture = SharedMaterialManager.MissingTexture;
            if (Texture != SharedMaterialManager.MissingTexture && Texture != null) texture = Texture;
            else if (NightTexture != SharedMaterialManager.MissingTexture && NightTexture != null) texture = NightTexture;
            if (texture.Tag != null && texture.Tag.GetType() == typeof(Orts.Formats.Msts.AceInfo))
                AceAlphaBits = ((Orts.Formats.Msts.AceInfo)texture.Tag).AlphaBits;
            else
                AceAlphaBits = 0;

        }

        public bool LoadNightTexture()
        {
            bool oneMore = false;
            if (((Options & SceneryMaterialOptions.NightTexture) != 0) && (NightTexture == SharedMaterialManager.MissingTexture))
            {
                var nightTexturePath = Helpers.GetNightTextureFile(Viewer.Simulator, TexturePath);
                if (!String.IsNullOrEmpty(nightTexturePath))
                {
                    NightTexture = Viewer.TextureManager.Get(nightTexturePath);
                    oneMore = true;
                }
            }
            return oneMore;
        }

        public bool LoadDayTexture()
        {
            bool oneMore = false;
            if (Texture == SharedMaterialManager.MissingTexture && !String.IsNullOrEmpty(TexturePath))
            {
                Texture = Viewer.TextureManager.Get(TexturePath);
                oneMore = true;
            }
            return oneMore;
        }

        public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
        {
            graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;

            var shader = Viewer.MaterialManager.SceneryShader;
            var level9_3 = Viewer.Settings.IsDirectXFeatureLevelIncluded(ORTS.Settings.UserSettings.DirectXFeature.Level9_3);
            bool simplifyVariants = AndroidSimplifyVariants || !level9_3;
            bool useLevel9_3 = !simplifyVariants;
            if (ShaderPassesDarkShade == null) ShaderPassesDarkShade = shader.Techniques[useLevel9_3 ? "DarkShadeLevel9_3" : "DarkShadeLevel9_1"].Passes.GetEnumerator();
            if (ShaderPassesDarkShadeOpaque == null) ShaderPassesDarkShadeOpaque = shader.Techniques[useLevel9_3 ? "DarkShadeLevel9_3Opaque" : "DarkShadeLevel9_1Opaque"].Passes.GetEnumerator();
            if (ShaderPassesFullBright == null) ShaderPassesFullBright = shader.Techniques[useLevel9_3 ? "FullBrightLevel9_3" : "FullBrightLevel9_1"].Passes.GetEnumerator();
            if (ShaderPassesFullBrightOpaque == null) ShaderPassesFullBrightOpaque = shader.Techniques[useLevel9_3 ? "FullBrightLevel9_3Opaque" : "FullBrightLevel9_1Opaque"].Passes.GetEnumerator();
            if (ShaderPassesHalfBright == null) ShaderPassesHalfBright = shader.Techniques[useLevel9_3 ? "HalfBrightLevel9_3" : "HalfBrightLevel9_1"].Passes.GetEnumerator();
            if (ShaderPassesHalfBrightOpaque == null) ShaderPassesHalfBrightOpaque = shader.Techniques[useLevel9_3 ? "HalfBrightLevel9_3Opaque" : "HalfBrightLevel9_1Opaque"].Passes.GetEnumerator();
            if (ShaderPassesImage == null) ShaderPassesImage = shader.Techniques[useLevel9_3 ? "ImageLevel9_3" : "ImageLevel9_1"].Passes.GetEnumerator();
            if (ShaderPassesImageOpaque == null) ShaderPassesImageOpaque = shader.Techniques[useLevel9_3 ? "ImageLevel9_3Opaque" : "ImageLevel9_1Opaque"].Passes.GetEnumerator();
            if (ShaderPassesVegetation == null) ShaderPassesVegetation = shader.Techniques[useLevel9_3 ? "VegetationLevel9_3" : "VegetationLevel9_1"].Passes.GetEnumerator();

            shader.LightingDiffuse = (Options & SceneryMaterialOptions.Diffuse) != 0 ? 1 : 0;

            // Set up for alpha blending and alpha test 
            bool isOpaque = false;
            if (GetBlending())
            {
                // Skip blend for near transparent alpha's (eliminates sorting issues for many simple alpha'd textures )
                if (previousMaterial == null  // Search for opaque pixels in alpha blended polygons
                    && (Options & SceneryMaterialOptions.AlphaBlendingMask) != SceneryMaterialOptions.AlphaBlendingAdd)
                {
                    // Enable alpha blending for everything: this allows distance scenery to appear smoothly.
                    graphicsDevice.BlendState = BlendState.NonPremultiplied;
                    graphicsDevice.DepthStencilState = DepthStencilState.Default;
                    shader.ReferenceAlpha = 250;
                }
                else // Alpha blended pixels only
                {
                    shader.ReferenceAlpha = 10;  // ie default lightcone's are 9 in full transparent areas

                    // Set up for blending
                    if ((Options & SceneryMaterialOptions.AlphaBlendingMask) == SceneryMaterialOptions.AlphaBlendingBlend)
                    {
                        graphicsDevice.BlendState = BlendState.NonPremultiplied;
                        graphicsDevice.DepthStencilState = DepthReadCompareLess; // To avoid processing already drawn opaque pixels
                    }
                    else
                    {
                        graphicsDevice.BlendState = BlendState.Additive;
                        graphicsDevice.DepthStencilState = DepthStencilState.DepthRead;
                    }
                }
            }
            else
            {
                graphicsDevice.BlendState = BlendState.Opaque;
                if ((Options & SceneryMaterialOptions.AlphaTest) != 0)
                {
                    // Transparency testing is enabled
                    shader.ReferenceAlpha = 200;  // setting this to 128, chain link fences become solid at distance, at 200, they become
                }
                else
                {
                    // Solid rendering — NO blending and NO alpha test requested, so the clip
                    // test in PSImage can never fire (ReferenceAlpha=-1 => clip(a+eps) always
                    // passes) and the no-clip *Opaque technique is PIXEL-IDENTICAL for every
                    // solid material, even ones whose texture carries an unused alpha channel
                    // (track ballast/sleepers!). Routing them through *Opaque keeps Mali
                    // Early-ZS/FPK and Adreno LRZ active: hidden fragments (layered track,
                    // cab dash stack, overlapping scenery) are rejected before pixel shading.
                    // This is the forward-view fill-rate win in cab AND outside views.
                    shader.ReferenceAlpha = -1;
                    isOpaque = true;
                }
            }


            switch (Options & SceneryMaterialOptions.ShaderMask)
            {
                case SceneryMaterialOptions.ShaderImage:
                    shader.CurrentTechnique = shader.Techniques[isOpaque
                        ? (simplifyVariants ? "ImageLevel9_1Opaque" : "ImageLevel9_3Opaque")
                        : (simplifyVariants ? "ImageLevel9_1" : "ImageLevel9_3")];
                    ShaderPasses = isOpaque ? ShaderPassesImageOpaque : ShaderPassesImage;
                    break;
                case SceneryMaterialOptions.ShaderDarkShade:
                    shader.CurrentTechnique = shader.Techniques[isOpaque
                        ? (simplifyVariants ? "DarkShadeLevel9_1Opaque" : "DarkShadeLevel9_3Opaque")
                        : (simplifyVariants ? "DarkShadeLevel9_1" : "DarkShadeLevel9_3")];
                    ShaderPasses = isOpaque ? ShaderPassesDarkShadeOpaque : ShaderPassesDarkShade;
                    break;
                case SceneryMaterialOptions.ShaderHalfBright:
                    shader.CurrentTechnique = shader.Techniques[isOpaque
                        ? (simplifyVariants ? "HalfBrightLevel9_1Opaque" : "HalfBrightLevel9_3Opaque")
                        : (simplifyVariants ? "HalfBrightLevel9_1" : "HalfBrightLevel9_3")];
                    ShaderPasses = isOpaque ? ShaderPassesHalfBrightOpaque : ShaderPassesHalfBright;
                    break;
                case SceneryMaterialOptions.ShaderFullBright:
                    shader.CurrentTechnique = shader.Techniques[isOpaque
                        ? (simplifyVariants ? "FullBrightLevel9_1Opaque" : "FullBrightLevel9_3Opaque")
                        : (simplifyVariants ? "FullBrightLevel9_1" : "FullBrightLevel9_3")];
                    ShaderPasses = isOpaque ? ShaderPassesFullBrightOpaque : ShaderPassesFullBright;
                    break;
                case SceneryMaterialOptions.ShaderVegetation:
                case SceneryMaterialOptions.ShaderVegetation | SceneryMaterialOptions.ShaderFullBright:
                    shader.CurrentTechnique = shader.Techniques[simplifyVariants ? "VegetationLevel9_1" : "VegetationLevel9_3"];
                    ShaderPasses = ShaderPassesVegetation;
                    break;
                default:
                    throw new InvalidDataException("Options has unexpected SceneryMaterialOptions.ShaderMask value.");
            }

            switch (Options & SceneryMaterialOptions.SpecularMask)
            {
                case SceneryMaterialOptions.Specular0:
                    shader.LightingSpecular = 0;
                    break;
                case SceneryMaterialOptions.Specular25:
                    shader.LightingSpecular = 25;
                    break;
                case SceneryMaterialOptions.Specular750:
                    shader.LightingSpecular = 750;
                    break;
                default:
                    throw new InvalidDataException("Options has unexpected SceneryMaterialOptions.SpecularMask value.");
            }

            if (NightTexture != null && !NightTexture.IsDisposed && NightTexture != SharedMaterialManager.MissingTexture && (((Options & SceneryMaterialOptions.UndergroundTexture) != 0 &&
                (Viewer.MaterialManager.sunDirection.Y < -0.085f || Viewer.Camera.IsUnderground)) || Viewer.MaterialManager.sunDirection.Y < 0.0f - ((float)KeyLengthRemainder()) / 5000f))
            {
                shader.ImageTexture = NightTexture;
                shader.ImageTextureIsNight = true;
            }
            else
            {
                shader.ImageTexture = (Texture != null && !Texture.IsDisposed) ? Texture : SharedMaterialManager.MissingTexture;
                shader.ImageTextureIsNight = false;
            }
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {
            var shader = Viewer.MaterialManager.SceneryShader;

            ShaderPasses.Reset();
            while (ShaderPasses.MoveNext())
            {
                foreach (var item in renderItems)
                {
                    shader.SetMatrix(item.XNAMatrix, ref XNAViewMatrix, ref XNAProjectionMatrix);
                    shader.ZBias = item.RenderPrimitive.ZBias;
#if ANDROID
                    // Apply the per-instance matrix stream ONLY for genuine instanced draws.
                    // Non-instanced shapes (the 3D cab among them) bind the 1-vertex dummy
                    // buffer to that stream; when the driver hands back stale garbage
                    // instead of the dummy identity, whole shapes get warped — the
                    // black-cab report of 2026-12-28. Skipping the transform for those
                    // draws equals applying a correct identity matrix.
                    shader.ApplyInstance = item.RenderPrimitive is ShapePrimitiveInstances;
#endif
                    ShaderPasses.Current.Apply();

                    // SamplerStates can only be set after the ShaderPasses.Current.Apply().
                    graphicsDevice.SamplerStates[0] = GetShadowTextureAddressMode();

                    item.RenderPrimitive.Draw(graphicsDevice);
                }
            }
        }

        public override void ResetState(GraphicsDevice graphicsDevice)
        {
            var shader = Viewer.MaterialManager.SceneryShader;
            shader.ImageTextureIsNight = false;
            shader.LightingDiffuse = 1;
            shader.LightingSpecular = 0;
            shader.ReferenceAlpha = 0;

            graphicsDevice.BlendState = BlendState.Opaque;
            graphicsDevice.DepthStencilState = DepthStencilState.Default;
        }

        /// <summary>
        /// Return true if this material requires alpha blending
        /// </summary>
        /// <returns></returns>
        public override bool GetBlending()
        {
            bool alphaTestRequested = (Options & SceneryMaterialOptions.AlphaTest) != 0;            // the artist requested alpha testing for this material
            bool alphaBlendRequested = (Options & SceneryMaterialOptions.AlphaBlendingMask) != 0;   // the artist specified a blend capable shader

            return alphaBlendRequested                                   // the material is using a blend capable shader   
                    && (AceAlphaBits > 1                                    // and the original ace has more than 1 bit of alpha
                          || (AceAlphaBits == 1 && !alphaTestRequested));    //  or its just 1 bit, but with no alphatesting, we must blend it anyway

            // To summarize, assuming we are using a blend capable shader ..
            //     0 bits of alpha - never blend
            //     1 bit of alpha - only blend if the alpha test wasn't requested
            //     >1 bit of alpha - always blend
        }

        public override Texture2D GetShadowTexture()
        {
            var timeOffset = ((float)KeyLengthRemainder()) / 5000f; // TODO for later use for pseudorandom texture switch time
            if (NightTexture != null && NightTexture != SharedMaterialManager.MissingTexture && (((Options & SceneryMaterialOptions.UndergroundTexture) != 0 &&
                (Viewer.MaterialManager.sunDirection.Y < -0.085f || Viewer.Camera.IsUnderground)) || Viewer.MaterialManager.sunDirection.Y < 0.0f - ((float)KeyLengthRemainder()) / 5000f))
                return NightTexture;

            return Texture;
        }

        public override SamplerState GetShadowTextureAddressMode()
        {
            var mipMapBias = MipMapBias < -1 ? -1 : MipMapBias;
            TextureAddressMode textureAddressMode;
            switch (Options & SceneryMaterialOptions.TextureAddressModeMask)
            {
                case SceneryMaterialOptions.TextureAddressModeWrap:
                    textureAddressMode = TextureAddressMode.Wrap; break;
                case SceneryMaterialOptions.TextureAddressModeMirror:
                    textureAddressMode = TextureAddressMode.Mirror; break;
                case SceneryMaterialOptions.TextureAddressModeClamp:
                    textureAddressMode = TextureAddressMode.Clamp; break;
                case SceneryMaterialOptions.TextureAddressModeBorder:
                    textureAddressMode = TextureAddressMode.Border; break;
                default:
                    throw new InvalidDataException("Options has unexpected SceneryMaterialOptions.TextureAddressModeMask value.");
            }

            if (!SamplerStates.ContainsKey(textureAddressMode))
                SamplerStates.Add(textureAddressMode, new Dictionary<float, SamplerState>());

#if ANDROID
            bool isVeg = (Options & SceneryMaterialOptions.ShaderMask) == SceneryMaterialOptions.ShaderVegetation;
            float effectiveBias = mipMapBias + AndroidMipBias;
            float cacheKey = isVeg ? effectiveBias + 1000f : effectiveBias;
            if (!SamplerStates[textureAddressMode].ContainsKey(cacheKey))
                SamplerStates[textureAddressMode].Add(cacheKey, new SamplerState
                {
                    AddressU = textureAddressMode,
                    AddressV = textureAddressMode,
                    Filter = (isVeg || AndroidMaxAnisotropy <= 1) ? TextureFilter.Linear : TextureFilter.Anisotropic,
                    MaxAnisotropy = isVeg ? 1 : Math.Clamp(AndroidMaxAnisotropy, 1, 16),
                    MipMapLevelOfDetailBias = effectiveBias
                });

            return SamplerStates[textureAddressMode][cacheKey];
#else
            if (!SamplerStates[textureAddressMode].ContainsKey(mipMapBias))
                SamplerStates[textureAddressMode].Add(mipMapBias, new SamplerState
                {
                    AddressU = textureAddressMode,
                    AddressV = textureAddressMode,
                    Filter = TextureFilter.Anisotropic,
                    MaxAnisotropy = 16,
                    MipMapLevelOfDetailBias = mipMapBias
                });

            return SamplerStates[textureAddressMode][mipMapBias];
#endif

        }

        public override void Mark()
        {
            Viewer.TextureManager.Mark(Texture);
            Viewer.TextureManager.Mark(NightTexture);
            base.Mark();
        }
    }

    public class ShadowMapMaterial : Material
    {
        IEnumerator<EffectPass> ShaderPassesShadowMap;
        IEnumerator<EffectPass> ShaderPassesShadowMapForest;
        IEnumerator<EffectPass> ShaderPassesShadowMapBlocker;
        IEnumerator<EffectPass> ShaderPasses;
        IEnumerator<EffectPass> ShaderPassesBlur;
        VertexBuffer BlurVertexBuffer;

        public enum Mode
        {
            Normal,
            Forest,
            Blocker,
        }

        public ShadowMapMaterial(Viewer viewer)
            : base(viewer, null)
        {
            var shadowMapResolution = Viewer.Settings.ShadowMapResolution;
            BlurVertexBuffer = new VertexBuffer(Viewer.RenderProcess.GraphicsDevice, typeof(VertexPositionTexture), 4, BufferUsage.WriteOnly);
            BlurVertexBuffer.SetData(new[] {
                new VertexPositionTexture(new Vector3(-1, +1, 0), new Vector2(0, 0)),
                new VertexPositionTexture(new Vector3(-1, -1, 0), new Vector2(0, shadowMapResolution)),
                new VertexPositionTexture(new Vector3(+1, +1, 0), new Vector2(shadowMapResolution, 0)),
                new VertexPositionTexture(new Vector3(+1, -1, 0), new Vector2(shadowMapResolution, shadowMapResolution)),
            });
        }

        public void SetState(GraphicsDevice graphicsDevice, Mode mode)
        {
            var shader = Viewer.MaterialManager.ShadowMapShader;
            shader.CurrentTechnique = shader.Techniques[mode == Mode.Forest ? "ShadowMapForest" : mode == Mode.Blocker ? "ShadowMapBlocker" : "ShadowMap"];
            if (ShaderPassesShadowMap == null) ShaderPassesShadowMap = shader.Techniques["ShadowMap"].Passes.GetEnumerator();
            if (ShaderPassesShadowMapForest == null) ShaderPassesShadowMapForest = shader.Techniques["ShadowMapForest"].Passes.GetEnumerator();
            if (ShaderPassesShadowMapBlocker == null) ShaderPassesShadowMapBlocker = shader.Techniques["ShadowMapBlocker"].Passes.GetEnumerator();
            ShaderPasses = mode == Mode.Forest ? ShaderPassesShadowMapForest : mode == Mode.Blocker ? ShaderPassesShadowMapBlocker : ShaderPassesShadowMap;

            graphicsDevice.RasterizerState = mode == Mode.Blocker ? RasterizerState.CullClockwise : RasterizerState.CullCounterClockwise;
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {
            var shader = Viewer.MaterialManager.ShadowMapShader;
            var viewproj = XNAViewMatrix * XNAProjectionMatrix;

            shader.SetData(ref XNAViewMatrix);
            ShaderPasses.Reset();
            while (ShaderPasses.MoveNext())
            {
                foreach (var item in renderItems)
                {
                    var wvp = item.XNAMatrix * viewproj;
                    shader.SetData(ref wvp, item.Material.GetShadowTexture());
                    ShaderPasses.Current.Apply();
                    // SamplerStates can only be set after the ShaderPasses.Current.Apply().
                    graphicsDevice.SamplerStates[0] = item.Material.GetShadowTextureAddressMode();
                    item.RenderPrimitive.Draw(graphicsDevice);
                }
            }
        }

        public RenderTarget2D ApplyBlur(GraphicsDevice graphicsDevice, RenderTarget2D shadowMap, RenderTarget2D renderTarget)
        {
            var wvp = Matrix.Identity;

            var shader = Viewer.MaterialManager.ShadowMapShader;
            shader.CurrentTechnique = shader.Techniques["ShadowMapBlur"];
            shader.SetBlurData(ref wvp);
            if (ShaderPassesBlur == null) ShaderPassesBlur = shader.CurrentTechnique.Passes.GetEnumerator();

            graphicsDevice.RasterizerState = RasterizerState.CullNone;
            graphicsDevice.DepthStencilState = DepthStencilState.None;
            graphicsDevice.SetVertexBuffer(BlurVertexBuffer);

            ShaderPassesBlur.Reset();
            while (ShaderPassesBlur.MoveNext())
            {
                shader.SetBlurData(renderTarget);
                ShaderPassesBlur.Current.Apply();
                graphicsDevice.SetRenderTarget(shadowMap);
                graphicsDevice.DrawPrimitives(PrimitiveType.TriangleStrip, 0, 2);

                graphicsDevice.SetRenderTarget(null);
            }

            graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
            graphicsDevice.DepthStencilState = DepthStencilState.Default;

            return shadowMap;
        }

        public override void ResetState(GraphicsDevice graphicsDevice)
        {
            graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
        }
    }

    public class PopupWindowMaterial : Material
    {
        IEnumerator<EffectPass> ShaderPassesPopupWindow;
        IEnumerator<EffectPass> ShaderPassesPopupWindowGlass;
        IEnumerator<EffectPass> ShaderPasses;

        public PopupWindowMaterial(Viewer viewer)
            : base(viewer, null)
        {
        }

        public void SetState(GraphicsDevice graphicsDevice, Texture2D screen)
        {
            var shader = Viewer.MaterialManager.PopupWindowShader;
            shader.CurrentTechnique = screen == null ? shader.Techniques["PopupWindow"] : shader.Techniques["PopupWindowGlass"];
            if (ShaderPassesPopupWindow == null) ShaderPassesPopupWindow = shader.Techniques["PopupWindow"].Passes.GetEnumerator();
            if (ShaderPassesPopupWindowGlass == null) ShaderPassesPopupWindowGlass = shader.Techniques["PopupWindowGlass"].Passes.GetEnumerator();
            ShaderPasses = screen == null ? ShaderPassesPopupWindow : ShaderPassesPopupWindowGlass;
            shader.Screen = screen;
            shader.GlassColor = Color.Black;

            graphicsDevice.BlendState = BlendState.NonPremultiplied;
            graphicsDevice.RasterizerState = RasterizerState.CullNone;
            graphicsDevice.DepthStencilState = DepthStencilState.None;
        }

        public void Render(GraphicsDevice graphicsDevice, RenderPrimitive renderPrimitive, ref Matrix XNAWorldMatrix, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {
            var shader = Viewer.MaterialManager.PopupWindowShader;

            Matrix wvp = XNAWorldMatrix * XNAViewMatrix * XNAProjectionMatrix;
            shader.SetMatrix(XNAWorldMatrix, ref wvp);

            ShaderPasses.Reset();
            while (ShaderPasses.MoveNext())
            {
                ShaderPasses.Current.Apply();
                renderPrimitive.Draw(graphicsDevice);
            }
        }

        public override void ResetState(GraphicsDevice graphicsDevice)
        {
            graphicsDevice.BlendState = BlendState.Opaque;
            graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
            graphicsDevice.DepthStencilState = DepthStencilState.Default;
        }

        public override bool GetBlending()
        {
            return true;
        }
    }

    public class ScreenMaterial : SceneryMaterial
    {
        RollingStock.CabViewControlRenderer ScreenRenderer;
        public readonly int HierarchyIndex;

        public ScreenMaterial(Viewer viewer, string key, int hierarchyIndex)
            : base(viewer, key, SceneryMaterialOptions.ShaderFullBright, 0)
        {
            HierarchyIndex = hierarchyIndex;
        }

        public void Set2DRenderer(RollingStock.CabViewControlRenderer cabViewControlRenderer)
        {
            ScreenRenderer = cabViewControlRenderer;
            int msaa =
#if ANDROID
                0;
#else
                8;
#endif
#if ANDROID
            const int MaxScreenDimension = 512;
            int rawW = Math.Max(1, (int)ScreenRenderer.Control.Width);
            int rawH = Math.Max(1, (int)ScreenRenderer.Control.Height);
            float aspectRatio = (float)rawW / rawH;
            int targetW, targetH;
            if (rawW > rawH)
            {
                targetW = Math.Min(rawW, MaxScreenDimension);
                targetH = Math.Max(1, (int)(targetW / aspectRatio));
            }
            else
            {
                targetH = Math.Min(rawH, MaxScreenDimension);
                targetW = Math.Max(1, (int)(targetH * aspectRatio));
            }
            Texture = GraphicsMarshal.Run(() => new RenderTarget2D(Viewer.GraphicsDevice,
                targetW, targetH, false, SurfaceFormat.Color, DepthFormat.None, msaa, RenderTargetUsage.PreserveContents));
#else
            Texture = GraphicsMarshal.Run(() => new RenderTarget2D(Viewer.GraphicsDevice,
                Math.Max(1, (int)ScreenRenderer.Control.Width), Math.Max(1, (int)ScreenRenderer.Control.Height), false, SurfaceFormat.Color, DepthFormat.None, msaa, RenderTargetUsage.DiscardContents));
#endif
        }

        // fix/13: DMI screen textures are only re-rendered when their content changes (Android).
        public bool ForceScreenRefresh = true;

        public void UpdateScreenTexture(GraphicsDevice graphicsDevice)
        {
            if (ScreenRenderer == null || Texture is not RenderTarget2D rt)
                return;

#if ANDROID
            // fix/13 (Android): the DMI screen is animated logic drawn into a texture.
            // Re-rendering it every frame costs a full RT clear + sprite pass per screen even
            // when nothing changed (typical DMI updates land a few times per second) - a
            // significant cost inside the 3D cab on TBDR GPUs (Mali/Adreno). Refresh only when
            // the underlying DMI state changed, the player touched the screen, or on first use.
            // The render target uses PreserveContents so skipped frames keep showing the last
            // rendered pixels. Desktop keeps the original every-frame behaviour.
            Orts.Viewer3D.RollingStock.Subsystems.ETCS.DriverMachineInterface dmi = null;
            if (ScreenRenderer is Orts.Viewer3D.RollingStock.Subsystems.ETCS.CircularSpeedGaugeRenderer csg)
                dmi = csg.DMI;
            else if (ScreenRenderer is Orts.Viewer3D.RollingStock.Subsystems.ETCS.DriverMachineInterfaceRenderer dmir)
                dmi = dmir.DMI;
            if (dmi != null)
            {
                if (!dmi.ContentDirty && !ForceScreenRefresh)
                    return;
                ForceScreenRefresh = false;
            }
#endif

            graphicsDevice.SetRenderTarget(rt);
            graphicsDevice.Clear(ClearOptions.Target, Color.Black, 1, 0);
            ScreenRenderer.ControlView.SpriteBatch.Begin();
            ScreenRenderer.Draw(graphicsDevice);
            ScreenRenderer.ControlView.SpriteBatch.End();

#if ANDROID
            if (dmi != null)
                dmi.ContentDirty = false;
#endif
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {
            // ScreenTexture is updated in a pre-pass before RenderSurface is bound (see RenderFrame.DrawSimple)
            // so TBDR GPUs (Mali/Adreno) never discard the main DiscardContents scene buffer mid-pass.
            Viewer.MaterialManager.SceneryShader.ImageTexture = Texture;

            base.Render(graphicsDevice, renderItems, ref XNAViewMatrix, ref XNAProjectionMatrix);
        }
    }

    public class YellowMaterial : Material
    {
        BasicEffect basicEffect;

        public YellowMaterial(Viewer viewer)
            : base(viewer, null)
        {
            if (basicEffect == null)
            {
                basicEffect = new BasicEffect(Viewer.RenderProcess.GraphicsDevice);
                basicEffect.Alpha = 1.0f;
                basicEffect.DiffuseColor = new Vector3(197.0f / 255.0f, 203.0f / 255.0f, 37.0f / 255.0f);
                basicEffect.SpecularColor = new Vector3(0.25f, 0.25f, 0.25f);
                basicEffect.SpecularPower = 5.0f;
                basicEffect.AmbientLightColor = new Vector3(0.2f, 0.2f, 0.2f);

                basicEffect.DirectionalLight0.Enabled = true;
                basicEffect.DirectionalLight0.DiffuseColor = Vector3.One * 0.8f;
                basicEffect.DirectionalLight0.Direction = Vector3.Normalize(new Vector3(1.0f, -1.0f, -1.0f));
                basicEffect.DirectionalLight0.SpecularColor = Vector3.One;

                basicEffect.DirectionalLight1.Enabled = true;
                basicEffect.DirectionalLight1.DiffuseColor = new Vector3(0.5f, 0.5f, 0.5f);
                basicEffect.DirectionalLight1.Direction = Vector3.Normalize(new Vector3(-1.0f, -1.0f, 1.0f));
                basicEffect.DirectionalLight1.SpecularColor = new Vector3(0.5f, 0.5f, 0.5f);

                basicEffect.LightingEnabled = true;
            }
        }

        public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
        {
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {

            basicEffect.View = XNAViewMatrix;
            basicEffect.Projection = XNAProjectionMatrix;

            foreach (EffectPass pass in basicEffect.CurrentTechnique.Passes)
            {
                foreach (var item in renderItems)
                {
                    basicEffect.World = item.XNAMatrix;
                    pass.Apply();
                    item.RenderPrimitive.Draw(graphicsDevice);
                }
            }
        }
    }

    public class SolidColorMaterial : Material
    {
        BasicEffect basicEffect;

        public SolidColorMaterial(Viewer viewer, float a, float r, float g, float b)
            : base(viewer, null)
        {
            if (basicEffect == null)
            {
                basicEffect = new BasicEffect(Viewer.RenderProcess.GraphicsDevice);
                basicEffect.Alpha = a;
                basicEffect.DiffuseColor = new Vector3(r, g, b);
                basicEffect.SpecularColor = new Vector3(0.25f, 0.25f, 0.25f);
                basicEffect.SpecularPower = 5.0f;
                basicEffect.AmbientLightColor = new Vector3(0.2f, 0.2f, 0.2f);

                basicEffect.DirectionalLight0.Enabled = true;
                basicEffect.DirectionalLight0.DiffuseColor = Vector3.One * 0.8f;
                basicEffect.DirectionalLight0.Direction = Vector3.Normalize(new Vector3(1.0f, -1.0f, -1.0f));
                basicEffect.DirectionalLight0.SpecularColor = Vector3.One;

                basicEffect.DirectionalLight1.Enabled = true;
                basicEffect.DirectionalLight1.DiffuseColor = new Vector3(0.5f, 0.5f, 0.5f);
                basicEffect.DirectionalLight1.Direction = Vector3.Normalize(new Vector3(-1.0f, -1.0f, 1.0f));
                basicEffect.DirectionalLight1.SpecularColor = new Vector3(0.5f, 0.5f, 0.5f);

                basicEffect.LightingEnabled = true;
            }
        }

        public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
        {
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {

            basicEffect.View = XNAViewMatrix;
            basicEffect.Projection = XNAProjectionMatrix;

            foreach (EffectPass pass in basicEffect.CurrentTechnique.Passes)
            {
                foreach (var item in renderItems)
                {
                    basicEffect.World = item.XNAMatrix;
                    pass.Apply();
                    item.RenderPrimitive.Draw(graphicsDevice);
                }
            }
        }
    }

    public class Label3DMaterial : SpriteBatchMaterial
    {
        public readonly Texture2D Texture;
        public readonly WindowTextFont Font;
        public readonly WindowTextFont BigFont;

        readonly List<Rectangle> TextBoxes = new List<Rectangle>();

        public Label3DMaterial(Viewer viewer)
            : base(viewer)
        {
            var gd = SpriteBatch?.GraphicsDevice;
            Texture = ORTS.Common.GraphicsMarshal.Run(() =>
            {
                if (gd == null || gd.IsDisposed) return null;
                var t = new Texture2D(gd, 1, 1, false, SurfaceFormat.Color);
                t.SetData(new[] { Color.White });
                return t;
            });
            Font = Viewer.WindowManager.TextManager.GetScaled("Arial", 12, System.Drawing.FontStyle.Bold, 1);
            BigFont = Viewer.WindowManager.TextManager.GetScaled("Arial", 24, System.Drawing.FontStyle.Bold, 2);
        }

        public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
        {
            SpriteBatch.Begin(SpriteSortMode.Immediate, BlendState.NonPremultiplied);
            SpriteBatch.GraphicsDevice.DepthStencilState = DepthStencilState.Default;
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {
            TextBoxes.Clear();
            base.Render(graphicsDevice, renderItems, ref XNAViewMatrix, ref XNAProjectionMatrix);
        }

        public override bool GetBlending()
        {
            return true;
        }

        public Point GetTextLocation(int x, int y, string text)
        {
            // Start with a box in the location specified.
            var textBox = new Rectangle(x, y, Font.MeasureString(text), Font.Height);
            textBox.X -= textBox.Width / 2;
            textBox.Inflate(5, 2);
            // Find all the existing boxes which overlap with the new box, as if its top was extended upwards to infinity.
            var boxes = TextBoxes.Where(box => box.Top <= textBox.Bottom && box.Right >= textBox.Left && box.Left <= textBox.Right).OrderBy(box => -box.Top);
            // For each possible colliding box, if it does collide, shift the new box above it.
            foreach (var box in boxes)
                if (box.Top <= textBox.Bottom && box.Bottom >= textBox.Top)
                    textBox.Y = box.Top - textBox.Height;
            // And we're done.
            TextBoxes.Add(textBox);
            return new Point(textBox.X + 5, textBox.Y + 2);
        }
    }

    public class DebugNormalMaterial : Material
    {
        IEnumerator<EffectPass> ShaderPassesGraph;

        public DebugNormalMaterial(Viewer viewer)
            : base(viewer, null)
        {
        }

        public override void SetState(GraphicsDevice graphicsDevice, Material previousMaterial)
        {
            var shader = Viewer.MaterialManager.DebugShader;
            shader.CurrentTechnique = shader.Techniques["Normal"];
            if (ShaderPassesGraph == null) ShaderPassesGraph = shader.Techniques["Normal"].Passes.GetEnumerator();
        }

        public override void Render(GraphicsDevice graphicsDevice, IEnumerable<RenderItem> renderItems, ref Matrix XNAViewMatrix, ref Matrix XNAProjectionMatrix)
        {
            var shader = Viewer.MaterialManager.DebugShader;
            var viewproj = XNAViewMatrix * XNAProjectionMatrix;

            ShaderPassesGraph.Reset();
            while (ShaderPassesGraph.MoveNext())
            {
                foreach (var item in renderItems)
                {
                    shader.SetMatrix(item.XNAMatrix, ref viewproj);
                    ShaderPassesGraph.Current.Apply();
                    item.RenderPrimitive.Draw(graphicsDevice);
                }
            }
        }
    }
}
