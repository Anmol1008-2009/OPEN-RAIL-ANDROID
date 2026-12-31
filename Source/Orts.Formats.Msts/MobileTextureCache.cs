using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Xna.Framework.Graphics;
using ORTS.Common;

namespace Orts.Formats.Msts
{
    public enum MobileTextureMode
    {
        FullRgba = 0,
        Compact16Bit = 1,
        Etc2Hardware = 2,
        Astc4x4 = 3,
        Astc6x6 = 4
    }

    /// <summary>
    /// Mobile GPU texture optimizer & disk cache:
    /// - Caps oversized textures cleanly via mip-level skipping (zero CPU resize cost)
    /// - Transcodes decompressed RGBA textures to Mali/Adreno native ETC2 (4x-8x less VRAM) or 16-bit (2x less VRAM)
    /// - Caches transcoded mipmaps to app cache directory so 2nd+ route loads skip DXT decoding & compression
    /// </summary>
    public static class MobileTextureCache
    {
        public static MobileTextureMode TextureMode { get; set; } = MobileTextureMode.FullRgba;
        public static int MaxTextureSize { get; set; } = 1024;
        public static string CacheDirectory { get; set; } = string.Empty;
        public static bool Etc2Supported { get; set; } = true;
        public static bool Etc2Verified { get; set; }

        public static bool IsAstcMode => TextureMode == MobileTextureMode.Astc4x4 || TextureMode == MobileTextureMode.Astc6x6;
        public static int AstcBlockSize => TextureMode == MobileTextureMode.Astc4x4 ? 4 : (TextureMode == MobileTextureMode.Astc6x6 ? 6 : 0);

        const uint CacheMagicOtc1 = 0x3143544Fu; // "OTC1"
        const uint CacheMagicAst1 = 0x31545341u; // "AST1"
#if ANDROID
        /// <summary>
        /// opt/15 driver probe: when true, the first cached-texture load runs a one-shot
        /// GlImmutableTexture.Probe (create + immediately delete, zero rendering impact)
        /// and logs whether the driver accepts glTexStorage2D immutable storage and how
        /// fast. Set via the immutableTexProbe intent extra (off by default).
        /// </summary>
        public static bool ImmutableStorageProbeEnabled { get; set; }
        static bool _immutableProbeDone;
#endif

        static readonly int[][] EtcModifierTable =
        {
            new[] {  2,   8,  -2,   -8 },
            new[] {  5,  17,  -5,  -17 },
            new[] {  9,  29,  -9,  -29 },
            new[] { 13,  42, -13,  -42 },
            new[] { 18,  60, -18,  -60 },
            new[] { 24,  80, -24,  -80 },
            new[] { 33, 106, -33, -106 },
            new[] { 47, 183, -47, -183 }
        };

        // Khronos EAC alpha modifier table #14 (symmetric -11..+10 range)
        static readonly int[] EacTable14 = { -2, -4, -6, -11, 1, 3, 5, 10 };

        public static SurfaceFormat ChooseTargetFormat(bool hasAlpha)
        {
            return TextureMode switch
            {
                MobileTextureMode.Astc4x4 when Etc2Supported => hasAlpha ? SurfaceFormat.Rgba8Etc2 : SurfaceFormat.Rgb8Etc2,
                MobileTextureMode.Astc6x6 when Etc2Supported => hasAlpha ? SurfaceFormat.Rgba8Etc2 : SurfaceFormat.Rgb8Etc2,
                MobileTextureMode.Etc2Hardware when Etc2Supported => hasAlpha ? SurfaceFormat.Rgba8Etc2 : SurfaceFormat.Rgb8Etc2,
                MobileTextureMode.Etc2Hardware => hasAlpha ? SurfaceFormat.Color : SurfaceFormat.Bgr565,
                MobileTextureMode.Compact16Bit => hasAlpha ? SurfaceFormat.Color : SurfaceFormat.Bgr565,
                _ => SurfaceFormat.Color
            };
        }

        public static void ReportFormatFailure(SurfaceFormat failedFormat)
        {
            if (failedFormat == SurfaceFormat.Rgb8Etc2 || failedFormat == SurfaceFormat.Rgba8Etc2)
            {
                Etc2Supported = false;
                if (TextureMode == MobileTextureMode.Etc2Hardware)
                    TextureMode = MobileTextureMode.Compact16Bit;
                Console.WriteLine($"MobileTextureCache: driver rejected {failedFormat}; disabling ETC2 and falling back to Compact16Bit.");
            }
            else if (failedFormat != SurfaceFormat.Color)
            {
                TextureMode = MobileTextureMode.FullRgba;
                Console.WriteLine($"MobileTextureCache: driver rejected {failedFormat}; falling back to FullRgba.");
            }
        }

        public static bool IsPowerOfTwo(int v) => v > 0 && (v & (v - 1)) == 0;

        /// <summary>
        /// Generates a full RGBA8888 box-filtered mipmap chain for non-mipmapped 3D world/stock textures.
        /// </summary>
        public static byte[][] GenerateBoxMipChainRgba(byte[] level0, int width, int height)
        {
            int levels = 1 + (int)Math.Floor(Math.Log(Math.Max(width, height), 2));
            var chain = new byte[levels][];
            chain[0] = level0;
            int prevW = width;
            int prevH = height;
            for (int lvl = 1; lvl < levels; lvl++)
            {
                int curW = Math.Max(1, prevW / 2);
                int curH = Math.Max(1, prevH / 2);
                var prev = chain[lvl - 1];
                var cur = new byte[curW * curH * 4];
#if ANDROID
                if (NativeTexDec.TryBoxDownsample(prev, prevW, prevH, cur, curW, curH))
                {
                    chain[lvl] = cur;
                    prevW = curW;
                    prevH = curH;
                    continue;
                }
#endif
                for (int y = 0; y < curH; y++)
                {
                    int sy0 = Math.Min(y * 2, prevH - 1);
                    int sy1 = Math.Min(sy0 + 1, prevH - 1);
                    for (int x = 0; x < curW; x++)
                    {
                        int sx0 = Math.Min(x * 2, prevW - 1);
                        int sx1 = Math.Min(sx0 + 1, prevW - 1);
                        int i00 = (sy0 * prevW + sx0) * 4;
                        int i10 = (sy0 * prevW + sx1) * 4;
                        int i01 = (sy1 * prevW + sx0) * 4;
                        int i11 = (sy1 * prevW + sx1) * 4;
                        int o = (y * curW + x) * 4;
                        cur[o] = (byte)((prev[i00] + prev[i10] + prev[i01] + prev[i11] + 2) >> 2);
                        cur[o + 1] = (byte)((prev[i00 + 1] + prev[i10 + 1] + prev[i01 + 1] + prev[i11 + 1] + 2) >> 2);
                        cur[o + 2] = (byte)((prev[i00 + 2] + prev[i10 + 2] + prev[i01 + 2] + prev[i11 + 2] + 2) >> 2);
                        cur[o + 3] = (byte)((prev[i00 + 3] + prev[i10 + 3] + prev[i01 + 3] + prev[i11 + 3] + 2) >> 2);
                    }
                }
                chain[lvl] = cur;
                prevW = curW;
                prevH = curH;
            }
            return chain;
        }

        public static byte[] TranscodeRgbaLevel(byte[] rgba, int width, int height, SurfaceFormat targetFormat)
        {
            return targetFormat switch
            {
                SurfaceFormat.Rgb8Etc2 => EncodeEtc2Rgb(rgba, width, height),
                SurfaceFormat.Rgba8Etc2 => EncodeEtc2Rgba(rgba, width, height),
                SurfaceFormat.Bgr565 => EncodeBgr565(rgba, width, height),
                SurfaceFormat.Bgra4444 => EncodeBgra4444(rgba, width, height),
                _ => rgba
            };
        }

        public static string BuildCacheKey(string sourcePath)
        {
            if (string.IsNullOrEmpty(CacheDirectory) || string.IsNullOrEmpty(sourcePath))
                return null;
            long len = 0;
            long ticks = 0;
            try
            {
                var fi = new FileInfo(sourcePath);
                if (fi.Exists)
                {
                    len = fi.Length;
                    ticks = fi.LastWriteTimeUtc.Ticks;
                }
            }
            catch { }
            var raw = Encoding.UTF8.GetBytes($"{sourcePath.ToLowerInvariant()}|{len}|{ticks}|{(int)TextureMode}|{MaxTextureSize}|v6");
            var hash = SHA256.HashData(raw);
            return Path.Combine(CacheDirectory, Convert.ToHexString(hash.AsSpan(0, 12)) + ".otc");
        }

        public static bool TryLoadCachedTexture(GraphicsDevice device, string sourcePath, out Texture2D texture)
        {
            texture = null;
            if (string.IsNullOrEmpty(sourcePath) || sourcePath.IndexOf("cabview", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            if (TextureMode == MobileTextureMode.FullRgba && MaxTextureSize >= 4096)
                return false;
            var cacheFile = BuildCacheKey(sourcePath);
            if (string.IsNullOrEmpty(cacheFile) || !File.Exists(cacheFile))
                return false;

            try
            {
                using var fs = File.OpenRead(cacheFile);
                using var br = new BinaryReader(fs);
                uint magic = br.ReadUInt32();
                if (magic == CacheMagicAst1)
                {
#if ANDROID
                    int aw = br.ReadInt32();
                    int ah = br.ReadInt32();
                    int blockSize = br.ReadInt32();
                    byte aBits = br.ReadByte();
                    int aLevels = br.ReadInt32();
                    if (aw <= 0 || ah <= 0 || (blockSize != 4 && blockSize != 6) || aLevels <= 0 || aLevels > 16)
                        return false;
                    var aMips = new byte[aLevels][];
                    for (int i = 0; i < aLevels; i++)
                    {
                        int len = br.ReadInt32();
                        aMips[i] = br.ReadBytes(len);
                    }
                    if (device == null || device.IsDisposed || GlAstcTexture.IsDisabled)
                        return false;
                    Texture2D astcTex = null;
                    GraphicsMarshal.Run(() =>
                    {
                        if (device == null || device.IsDisposed) return;
                        if (GlAstcTexture.TryCreateFromMipChain(device, aw, ah, blockSize, aMips, out var t))
                        {
                            t.Tag = new AceInfo { AlphaBits = aBits };
                            astcTex = t;
                        }
                    });
                    if (astcTex != null)
                    {
                        texture = astcTex;
                        return true;
                    }
#endif
                    return false;
                }
                if (magic != CacheMagicOtc1)
                    return false;

                int w = br.ReadInt32();
                int h = br.ReadInt32();
                var fmt = (SurfaceFormat)br.ReadInt32();
                byte alphaBits = br.ReadByte();
                int levels = br.ReadInt32();
                if (w <= 0 || h <= 0 || levels <= 0 || levels > 16)
                    return false;

                var mipData = new byte[levels][];
                for (int i = 0; i < levels; i++)
                {
                    int len = br.ReadInt32();
                    mipData[i] = br.ReadBytes(len);
                }
                if (device == null || device.IsDisposed)
                    return false;
                texture = GraphicsMarshal.Run(() =>
                {
                    if (device == null || device.IsDisposed)
                        return null;
#if ANDROID
                    // One-shot driver probe (opt/15): measures immutable-storage acceptance
                    // on this GPU without changing any rendered output. Runs before the
                    // normal MonoGame upload so the probe result reflects the same context.
                    if (ImmutableStorageProbeEnabled && !_immutableProbeDone)
                    {
                        _immutableProbeDone = true;
                        var (accepted, ms) = GlImmutableTexture.Probe(w, h, fmt, mipData);
                        Console.WriteLine(accepted
                            ? $"GlImmutableTexture probe: ACCEPTED ({w}x{h} {fmt}, {levels} mips) in {ms:F2}ms — immutable storage viable for opt/16."
                            : $"GlImmutableTexture probe: REJECTED ({w}x{h} {fmt}, {levels} mips) after {ms:F2}ms — keep MonoGame texture path.");
                    }
#endif
                    var tex = new Texture2D(device, w, h, levels > 1, fmt);
                    tex.Tag = new AceInfo { AlphaBits = alphaBits };
                    for (int i = 0; i < levels; i++)
                        tex.SetData(i, null, mipData[i], 0, mipData[i].Length);
                    return tex;
                });
                return true;
            }
            catch
            {
                try { File.Delete(cacheFile); } catch { }
                return false;
            }
        }

        public static void SaveCachedTexture(string sourcePath, int width, int height, SurfaceFormat fmt, byte alphaBits, byte[][] mips)
        {
            if (string.IsNullOrEmpty(sourcePath) || sourcePath.IndexOf("cabview", StringComparison.OrdinalIgnoreCase) >= 0)
                return;
            var cacheFile = BuildCacheKey(sourcePath);
            if (string.IsNullOrEmpty(cacheFile) || mips == null || mips.Length == 0)
                return;

            try
            {
                Directory.CreateDirectory(CacheDirectory);
                string tmp = cacheFile + ".tmp";
                using (var fs = File.Create(tmp))
                using (var bw = new BinaryWriter(fs))
                {
                    bw.Write(CacheMagicOtc1);
                    bw.Write(width);
                    bw.Write(height);
                    bw.Write((int)fmt);
                    bw.Write(alphaBits);
                    bw.Write(mips.Length);
                    for (int i = 0; i < mips.Length; i++)
                    {
                        bw.Write(mips[i].Length);
                        bw.Write(mips[i]);
                    }
                }
                File.Move(tmp, cacheFile, true);
            }
            catch
            {
            }
        }

        public static void SaveCachedAstcTexture(string sourcePath, int width, int height, int blockSize, byte alphaBits, byte[][] mips)
        {
            if (string.IsNullOrEmpty(sourcePath) || sourcePath.IndexOf("cabview", StringComparison.OrdinalIgnoreCase) >= 0)
                return;
            var cacheFile = BuildCacheKey(sourcePath);
            if (string.IsNullOrEmpty(cacheFile) || mips == null || mips.Length == 0)
                return;

            try
            {
                Directory.CreateDirectory(CacheDirectory);
                string tmp = cacheFile + ".tmp";
                using (var fs = File.Create(tmp))
                using (var bw = new BinaryWriter(fs))
                {
                    bw.Write(CacheMagicAst1);
                    bw.Write(width);
                    bw.Write(height);
                    bw.Write(blockSize);
                    bw.Write(alphaBits);
                    bw.Write(mips.Length);
                    for (int i = 0; i < mips.Length; i++)
                    {
                        bw.Write(mips[i].Length);
                        bw.Write(mips[i]);
                    }
                }
                File.Move(tmp, cacheFile, true);
            }
            catch
            {
            }
        }

        /// <summary>
        /// Encodes an RGBA8 mip chain to ASTC 4x4 or 6x6 via libor_astc.so, saves it to disk cache,
        /// and uploads directly to GLES 3.0. Returns false to let caller fall back to ETC2.
        /// </summary>
        public static bool TryCreateAstcTexture(
            GraphicsDevice device,
            string sourcePath,
            int width,
            int height,
            byte alphaBits,
            byte[][] rgbaMips,
            out Texture2D texture)
        {
            texture = null;
#if ANDROID
            if (!IsAstcMode || device == null || device.IsDisposed || rgbaMips == null || rgbaMips.Length == 0)
                return false;
            if (GlAstcTexture.IsDisabled || !NativeAstc.IsAvailable)
                return false;

            int blockSize = AstcBlockSize;
            var encodedMips = new byte[rgbaMips.Length][];
            int lw = width, lh = height;
            for (int i = 0; i < rgbaMips.Length; i++)
            {
                if (rgbaMips[i] == null || !NativeAstc.TryEncodeRgba(rgbaMips[i], lw, lh, blockSize, out encodedMips[i]))
                    return false;
                lw = Math.Max(1, lw / 2);
                lh = Math.Max(1, lh / 2);
            }

            Texture2D astcTex = null;
            GraphicsMarshal.Run(() =>
            {
                if (device == null || device.IsDisposed) return;
                if (GlAstcTexture.TryCreateFromMipChain(device, width, height, blockSize, encodedMips, out var t))
                {
                    t.Tag = new AceInfo { AlphaBits = alphaBits };
                    astcTex = t;
                }
            });

            if (astcTex == null)
                return false;

            SaveCachedAstcTexture(sourcePath, width, height, blockSize, alphaBits, encodedMips);
            texture = astcTex;
            return true;
#else
            return false;
#endif
        }
                // Ignore disk cache write errors cleanly
            }
        }

        static byte[] EncodeBgr565(byte[] rgba, int width, int height)
        {
            int count = width * height;
            var dst = new byte[count * 2];
            for (int i = 0; i < count; i++)
            {
                int s = i * 4;
                int r = rgba[s] >> 3;
                int g = rgba[s + 1] >> 2;
                int b = rgba[s + 2] >> 3;
                ushort val = (ushort)((r << 11) | (g << 5) | b);
                dst[i * 2] = (byte)(val & 0xFF);
                dst[i * 2 + 1] = (byte)(val >> 8);
            }
            return dst;
        }

        static byte[] EncodeBgra4444(byte[] rgba, int width, int height)
        {
            int count = width * height;
            var dst = new byte[count * 2];
            for (int i = 0; i < count; i++)
            {
                int s = i * 4;
                int r = rgba[s] >> 4;
                int g = rgba[s + 1] >> 4;
                int b = rgba[s + 2] >> 4;
                int a = rgba[s + 3] >> 4;
                ushort val = (ushort)((a << 12) | (r << 8) | (g << 4) | b);
                dst[i * 2] = (byte)(val & 0xFF);
                dst[i * 2 + 1] = (byte)(val >> 8);
            }
            return dst;
        }

        static byte[] EncodeEtc2Rgb(byte[] rgba, int width, int height)
        {
            int bw = Math.Max(1, (width + 3) / 4);
            int bh = Math.Max(1, (height + 3) / 4);
            var dst = new byte[bw * bh * 8];
#if ANDROID
            if (NativeTexDec.TryEncodeEtc2Rgb(rgba, width, height, dst))
                return dst;
#endif
            int outOffset = 0;
            for (int by = 0; by < bh; by++)
            {
                for (int bx = 0; bx < bw; bx++)
                {
                    EncodeEtc1IndividualBlock(rgba, width, height, bx * 4, by * 4, dst, outOffset);
                    outOffset += 8;
                }
            }
            return dst;
        }

        static byte[] EncodeEtc2Rgba(byte[] rgba, int width, int height)
        {
            int bw = Math.Max(1, (width + 3) / 4);
            int bh = Math.Max(1, (height + 3) / 4);
            var dst = new byte[bw * bh * 16];
#if ANDROID
            if (NativeTexDec.TryEncodeEtc2Rgba(rgba, width, height, dst))
                return dst;
#endif
            int outOffset = 0;
            for (int by = 0; by < bh; by++)
            {
                for (int bx = 0; bx < bw; bx++)
                {
                    EncodeEacAlphaBlock(rgba, width, height, bx * 4, by * 4, dst, outOffset);
                    EncodeEtc1IndividualBlock(rgba, width, height, bx * 4, by * 4, dst, outOffset + 8);
                    outOffset += 16;
                }
            }
            return dst;
        }

        // Encodes 4x4 block using Khronos ETC1/ETC2 Individual mode (diff=0, flip=1: top 4x2 + bottom 4x2)
        static void EncodeEtc1IndividualBlock(byte[] rgba, int w, int h, int sx, int sy, byte[] dst, int off)
        {
            int r0Sum = 0, g0Sum = 0, b0Sum = 0;
            int r1Sum = 0, g1Sum = 0, b1Sum = 0;

            for (int y = 0; y < 4; y++)
            {
                int py = Math.Min(sy + y, h - 1);
                for (int x = 0; x < 4; x++)
                {
                    int px = Math.Min(sx + x, w - 1);
                    int idx = (py * w + px) * 4;
                    if (y < 2)
                    {
                        r0Sum += rgba[idx];
                        g0Sum += rgba[idx + 1];
                        b0Sum += rgba[idx + 2];
                    }
                    else
                    {
                        r1Sum += rgba[idx];
                        g1Sum += rgba[idx + 1];
                        b1Sum += rgba[idx + 2];
                    }
                }
            }

            // Try ETC1/ETC2 Differential mode (diff=1, flip=1) first: 5-bit base colors (RGB555)
            // + 3-bit signed delta (-4..+3) = 2x finer color precision than Individual mode with
            // ZERO extra RAM (same 8 bytes per 4x4 block = 0.5 bpp). Eliminates pink/green rainbow
            // blotches on smooth white/grey locomotive paint, skies, and concrete.
            int r5_0 = Math.Clamp(((r0Sum / 8) * 31 + 127) / 255, 0, 31);
            int g5_0 = Math.Clamp(((g0Sum / 8) * 31 + 127) / 255, 0, 31);
            int b5_0 = Math.Clamp(((b0Sum / 8) * 31 + 127) / 255, 0, 31);

            int r5_1 = Math.Clamp(((r1Sum / 8) * 31 + 127) / 255, 0, 31);
            int g5_1 = Math.Clamp(((g1Sum / 8) * 31 + 127) / 255, 0, 31);
            int b5_1 = Math.Clamp(((b1Sum / 8) * 31 + 127) / 255, 0, 31);

            int dR = r5_1 - r5_0;
            int dG = g5_1 - g5_0;
            int dB = b5_1 - b5_0;
            bool useDiff = dR >= -4 && dR <= 3 && dG >= -4 && dG <= 3 && dB >= -4 && dB <= 3;

            int r4_0 = 0, g4_0 = 0, b4_0 = 0, r4_1 = 0, g4_1 = 0, b4_1 = 0;
            int baseR0, baseG0, baseB0, baseR1, baseG1, baseB1;

            if (useDiff)
            {
                baseR0 = (r5_0 << 3) | (r5_0 >> 2);
                baseG0 = (g5_0 << 3) | (g5_0 >> 2);
                baseB0 = (b5_0 << 3) | (b5_0 >> 2);

                baseR1 = (r5_1 << 3) | (r5_1 >> 2);
                baseG1 = (g5_1 << 3) | (g5_1 >> 2);
                baseB1 = (b5_1 << 3) | (b5_1 >> 2);
            }
            else
            {
                r4_0 = Math.Clamp((r0Sum / 8 + 8) >> 4, 0, 15);
                g4_0 = Math.Clamp((g0Sum / 8 + 8) >> 4, 0, 15);
                b4_0 = Math.Clamp((b0Sum / 8 + 8) >> 4, 0, 15);

                r4_1 = Math.Clamp((r1Sum / 8 + 8) >> 4, 0, 15);
                g4_1 = Math.Clamp((g1Sum / 8 + 8) >> 4, 0, 15);
                b4_1 = Math.Clamp((b1Sum / 8 + 8) >> 4, 0, 15);

                baseR0 = (r4_0 << 4) | r4_0;
                baseG0 = (g4_0 << 4) | g4_0;
                baseB0 = (b4_0 << 4) | b4_0;

                baseR1 = (r4_1 << 4) | r4_1;
                baseG1 = (g4_1 << 4) | g4_1;
                baseB1 = (b4_1 << 4) | b4_1;
            }

            int bestT0 = 0, bestErr0 = int.MaxValue;
            int bestT1 = 0, bestErr1 = int.MaxValue;
            Span<int> idxPerPixel = stackalloc int[16];
            Span<int> candIdx = stackalloc int[8];

            // Subblock 0 (y = 0..1)
            for (int t = 0; t < 8; t++)
            {
                var tab = EtcModifierTable[t];
                int err = 0;
                for (int i = 0; i < 8; i++)
                {
                    int x = i & 3;
                    int y = i >> 2;
                    int px = Math.Min(sx + x, w - 1);
                    int py = Math.Min(sy + y, h - 1);
                    int s = (py * w + px) * 4;
                    int pr = rgba[s], pg = rgba[s + 1], pb = rgba[s + 2];

                    int bestC = 0, bestPixErr = int.MaxValue;
                    for (int c = 0; c < 4; c++)
                    {
                        int delta = tab[c];
                        int dr = pr - Math.Clamp(baseR0 + delta, 0, 255);
                        int dg = pg - Math.Clamp(baseG0 + delta, 0, 255);
                        int db = pb - Math.Clamp(baseB0 + delta, 0, 255);
                        int pe = dr * dr + dg * dg + db * db;
                        if (pe < bestPixErr)
                        {
                            bestPixErr = pe;
                            bestC = c;
                        }
                    }
                    err += bestPixErr;
                    candIdx[i] = bestC;
                }
                if (err < bestErr0)
                {
                    bestErr0 = err;
                    bestT0 = t;
                    for (int i = 0; i < 8; i++) idxPerPixel[i] = candIdx[i];
                }
            }

            // Subblock 1 (y = 2..3)
            for (int t = 0; t < 8; t++)
            {
                var tab = EtcModifierTable[t];
                int err = 0;
                for (int i = 0; i < 8; i++)
                {
                    int x = i & 3;
                    int y = 2 + (i >> 2);
                    int px = Math.Min(sx + x, w - 1);
                    int py = Math.Min(sy + y, h - 1);
                    int s = (py * w + px) * 4;
                    int pr = rgba[s], pg = rgba[s + 1], pb = rgba[s + 2];

                    int bestC = 0, bestPixErr = int.MaxValue;
                    for (int c = 0; c < 4; c++)
                    {
                        int delta = tab[c];
                        int dr = pr - Math.Clamp(baseR1 + delta, 0, 255);
                        int dg = pg - Math.Clamp(baseG1 + delta, 0, 255);
                        int db = pb - Math.Clamp(baseB1 + delta, 0, 255);
                        int pe = dr * dr + dg * dg + db * db;
                        if (pe < bestPixErr)
                        {
                            bestPixErr = pe;
                            bestC = c;
                        }
                    }
                    err += bestPixErr;
                    candIdx[i] = bestC;
                }
                if (err < bestErr1)
                {
                    bestErr1 = err;
                    bestT1 = t;
                    for (int i = 0; i < 8; i++) idxPerPixel[8 + i] = candIdx[i];
                }
            }

            if (useDiff)
            {
                dst[off] = (byte)((r5_0 << 3) | (dR & 7));
                dst[off + 1] = (byte)((g5_0 << 3) | (dG & 7));
                dst[off + 2] = (byte)((b5_0 << 3) | (dB & 7));
                dst[off + 3] = (byte)((bestT0 << 5) | (bestT1 << 2) | 3); // diff=1, flip=1
            }
            else
            {
                dst[off] = (byte)((r4_0 << 4) | r4_1);
                dst[off + 1] = (byte)((g4_0 << 4) | g4_1);
                dst[off + 2] = (byte)((b4_0 << 4) | b4_1);
                dst[off + 3] = (byte)((bestT0 << 5) | (bestT1 << 2) | 1); // diff=0, flip=1
            }

            int msb = 0, lsb = 0;
            for (int y = 0; y < 4; y++)
            {
                for (int x = 0; x < 4; x++)
                {
                    int c = idxPerPixel[y * 4 + x];
                    int p = x * 4 + y; // column-major bit position in ETC
                    if ((c & 2) != 0) msb |= (1 << p);
                    if ((c & 1) != 0) lsb |= (1 << p);
                }
            }
            dst[off + 4] = (byte)(msb >> 8);
            dst[off + 5] = (byte)(msb & 0xFF);
            dst[off + 6] = (byte)(lsb >> 8);
            dst[off + 7] = (byte)(lsb & 0xFF);
        }

        static void EncodeEacAlphaBlock(byte[] rgba, int w, int h, int sx, int sy, byte[] dst, int off)
        {
            int minA = 255, maxA = 0;
            Span<byte> aGrid = stackalloc byte[16];
            for (int x = 0; x < 4; x++)
            {
                int px = Math.Min(sx + x, w - 1);
                for (int y = 0; y < 4; y++)
                {
                    int py = Math.Min(sy + y, h - 1);
                    byte a = rgba[(py * w + px) * 4 + 3];
                    aGrid[x * 4 + y] = a; // column-major p = x*4 + y
                    if (a < minA) minA = a;
                    if (a > maxA) maxA = a;
                }
            }

            if (minA == maxA)
            {
                dst[off] = (byte)minA;
                for (int i = 1; i < 8; i++) dst[off + i] = 0;
                return;
            }

            int baseVal = Math.Clamp((minA + maxA) / 2, 0, 255);
            int mult = Math.Clamp((maxA - minA + 10) / 21, 1, 15);
            dst[off] = (byte)baseVal;
            dst[off + 1] = (byte)((mult << 4) | 14);

            ulong bits = 0;
            for (int p = 0; p < 16; p++)
            {
                byte target = aGrid[p];
                int bestIdx = 4, bestErr = int.MaxValue;
                for (int k = 0; k < 8; k++)
                {
                    int decoded = Math.Clamp(baseVal + EacTable14[k] * mult, 0, 255);
                    int err = Math.Abs(target - decoded);
                    if (err < bestErr)
                    {
                        bestErr = err;
                        bestIdx = k;
                    }
                }
                bits = (bits << 3) | (uint)bestIdx;
            }

            for (int b = 0; b < 6; b++)
                dst[off + 2 + b] = (byte)((bits >> (40 - b * 8)) & 0xFF);
        }
    }
}
