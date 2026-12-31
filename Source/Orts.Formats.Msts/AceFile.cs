// COPYRIGHT 2013 by the Open Rails project.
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

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Microsoft.Xna.Framework.Graphics;
using ORTS.Common;
using ORTS.IO;

namespace Orts.Formats.Msts
{
    public class AceInfo
    {
        public byte AlphaBits;
        public int AstcBlockSize;
    }
    public class AceFile
    {
#if ANDROID
        [ThreadStatic]
        static byte[] SkipScratchTls;
#endif
        public static Texture2D Texture2DFromFile(GraphicsDevice graphicsDevice, string fileName)
        {
            fileName = ORTS.Common.FileSystemCompat.ResolvePath(fileName);
#if ANDROID
            if (MobileTextureCache.TryLoadCachedTexture(graphicsDevice, fileName, out var cached))
                return cached;
#endif
            using (var stream = File.OpenRead(fileName))
                return Texture2DFromStream(graphicsDevice, stream, fileName);
        }

        static Texture2D Texture2DFromStream(GraphicsDevice graphicsDevice, Stream stream, string sourcePath = null)
        {
            using (var reader = new BinaryReader(stream, ByteEncoding.Encoding))
            {
                var signature = new String(reader.ReadChars(8));
                if (signature == "SIMISA@F")
                {
                    // Compressed header has the uncompressed size embedded in the @-padding.
                    reader.ReadUInt32();
                    signature = new String(reader.ReadChars(4));
                    if (signature != "@@@@") throw new InvalidDataException(String.Format("Incorrect signature; expected '@@@@', got '{0}'", signature));

                    // The stream is technically ZLIB, but we assume the selected ZLIB compression is DEFLATE (though we verify that here just in case). The ZLIB
                    // header for DEFLATE is 0x78 0x9C.
                    var zlib = reader.ReadUInt16();
                    if ((zlib & 0x20FF) != 0x0078) throw new InvalidDataException(String.Format("Incorrect signature; expected 'xx78', got '{0:X4}'", zlib));

                    // The BufferedInMemoryStream is needed because DeflateStream only supports reading forwards - no seeking.
                    return Texture2DFromReader(graphicsDevice, new BinaryReader(new BufferedInMemoryStream(new DeflateStream(stream, CompressionMode.Decompress))), sourcePath);
                }
                if (signature == "SIMISA@@")
                {
                    // Uncompressed header is all @-padding.
                    signature = new String(reader.ReadChars(8));
                    if (signature != "@@@@@@@@") throw new InvalidDataException(String.Format("Incorrect signature; expected '@@@@@@@@', got '{0}'", signature));

                    // Start reading the texture from the same reader.
                    return Texture2DFromReader(graphicsDevice, reader, sourcePath);
                }
                throw new InvalidDataException(String.Format("Incorrect signature; expected 'SIMISA@F' or 'SIMISA@@', got '{0}'", signature));
            }
        }

        static Texture2D Texture2DFromReader(GraphicsDevice graphicsDevice, BinaryReader reader, string sourcePath = null)
        {
            var signature = new String(reader.ReadChars(4));
            if (signature != "\x01\x00\x00\x00") throw new InvalidDataException(String.Format("Incorrect signature; expected '01 00 00 00', got '{0}'", StringToHex(signature)));
            var options = (SimisAceFormatOptions)reader.ReadInt32();
            var width = reader.ReadInt32();
            var height = reader.ReadInt32();
            var surfaceFormat = reader.ReadInt32();
            var channelCount = reader.ReadInt32();
            reader.ReadBytes(128); // Miscellaneous other data we don't care about.

            // If there are mipmaps, we must validate that the image is square and dimensions are an integral power-of-two.
            if ((options & SimisAceFormatOptions.MipMaps) != 0)
            {
                if (width != height) throw new InvalidDataException(String.Format("Dimensions must match when mipmaps are used; got {0}x{1}", width, height));
                if (width == 0 || (width & (width - 1)) != 0) throw new InvalidDataException(String.Format("Width must be an integral power of 2 when mipmaps are used; got {0}", width));
                if (height == 0 || (height & (height - 1)) != 0) throw new InvalidDataException(String.Format("Height must be an integral power of 2 when mipmaps are used; got {0}", height));
            }

            // If the data is raw data, we must be able to convert the Ace format in to an XNA format or we'll blow up.
            var textureFormat = SurfaceFormat.Color;
            var decompressDxt = false;
            if ((options & SimisAceFormatOptions.RawData) != 0)
            {
                if (!SimisAceSurfaceFormats.ContainsKey(surfaceFormat)) throw new InvalidDataException(String.Format("Unsupported surface format {0:X8}", surfaceFormat));
                textureFormat = SimisAceSurfaceFormats[surfaceFormat];
#if !WINDOWS
                // DesktopGL on macOS does not render S3TC/DXT textures correctly, so decompress them to RGBA
                // on the CPU and upload as plain Color instead.
                if (DxtDecompress.IsDxt(surfaceFormat))
                {
                    decompressDxt = true;
                    textureFormat = SurfaceFormat.Color;
                }
#endif
            }

            // Calculate how many images we're going to load; 1 for non-mipmapped, 1+log(width)/log(2) for mipmapped.
            var imageCount = 1 + (int)((options & SimisAceFormatOptions.MipMaps) != 0 ? Math.Log(width) / Math.Log(2) : 0);

            // Read in the color channels; each one defines a size (in bits) and type (reg, green, blue, mask, alpha).
            var channels = new List<SimisAceChannel>();
            for (var channel = 0; channel < channelCount; channel++)
            {
                var size = (byte)reader.ReadUInt64();
                if ((size != 1) && (size != 8)) throw new InvalidDataException(String.Format("Unsupported color channel size {0}", size));
                var type = reader.ReadUInt64();
                if ((type < 2) || (type > 6)) throw new InvalidDataException(String.Format("Unknown color channel type {0}", type));
                channels.Add(new SimisAceChannel(size, (SimisAceChannelId)type));
            }

            // Construct some info about this texture for the game to use in optimisations.
            var aceInfo = new AceInfo();
            if (channels.Any(c => c.Type == SimisAceChannelId.Alpha))
                aceInfo.AlphaBits = 8;
            else if (channels.Any(c => c.Type == SimisAceChannelId.Mask))
                aceInfo.AlphaBits = 1;

#if ANDROID
            // Keep tiny 2D CABVIEW gauges uncompressed; allow 3D CABVIEW3D textures to use native ASTC
            // (full RGBA alpha support -> crisp glass/dials while cutting 256MB+ Color32 bloat to ~12-18MB).
            bool isCabTexture = !string.IsNullOrEmpty(sourcePath)
                && sourcePath.IndexOf("cabview", StringComparison.OrdinalIgnoreCase) >= 0;
            bool is3DCabTexture = isCabTexture
                && sourcePath.IndexOf("cabview3d", StringComparison.OrdinalIgnoreCase) >= 0;
            bool is2DCabTexture = isCabTexture && !is3DCabTexture;
            // Keep rolling-stock (TRAINSET) textures crisp and free from the 4-bit ETC1
            // pink/green blotching on white/smooth liveries and the 512px VRAM emergency drop.
            bool isTrainsetTexture = !string.IsNullOrEmpty(sourcePath)
                && (sourcePath.IndexOf("trainset", StringComparison.OrdinalIgnoreCase) >= 0
                    || sourcePath.IndexOf("_shared_cache", StringComparison.OrdinalIgnoreCase) >= 0);
            int skipMips = 0;
            int effWidth = width;
            int effHeight = height;
            if ((options & SimisAceFormatOptions.MipMaps) != 0)
            {
                int sizeCap = (isCabTexture || isTrainsetTexture)
                    ? Math.Max(1024, MobileTextureCache.MaxTextureSize)
                    : MobileTextureCache.MaxTextureSize;
                while ((effWidth > sizeCap || effHeight > sizeCap)
                       && (skipMips + 1 < imageCount) && effWidth >= 8 && effHeight >= 8)
                {
                    skipMips++;
                    effWidth /= 2;
                    effHeight /= 2;
                }
            }
            // Also cap single-mip huge textures (e.g. 4096x4096 uncompressed .ace) via Rust 2x2 box downsample
            // so 3 single textures cannot eat 180MB+ of Color32 RAM/VRAM.
            int aceSizeCap = (isCabTexture || isTrainsetTexture)
                ? Math.Max(1024, MobileTextureCache.MaxTextureSize)
                : MobileTextureCache.MaxTextureSize;
            int manualTargetW = effWidth;
            int manualTargetH = effHeight;
            while ((manualTargetW > aceSizeCap || manualTargetH > aceSizeCap) && manualTargetW >= 8 && manualTargetH >= 8)
            {
                manualTargetW = Math.Max(4, manualTargetW / 2);
                manualTargetH = Math.Max(4, manualTargetH / 2);
            }
            // Downscale ANY texture still larger than aceSizeCap after skipMips (even if MipMaps flag is set
            // with imageCount==1, which previously bypassed downscaling and uploaded 4096x4096 = 85MB Color32 each!).
            bool manualAceDownscale = (manualTargetW != effWidth || manualTargetH != effHeight);
            if (manualAceDownscale)
            {
                effWidth = manualTargetW;
                effHeight = manualTargetH;
            }
            if (!is2DCabTexture && decompressDxt && MobileTextureCache.TextureMode != MobileTextureMode.FullRgba
                && (!is3DCabTexture || MobileTextureCache.IsAstcMode))
                textureFormat = MobileTextureCache.ChooseTargetFormat(aceInfo.AlphaBits > 0);
#endif

            Texture2D texture = null;
#if !ANDROID
            if ((options & SimisAceFormatOptions.MipMaps) == 0)
                texture = new Texture2D(graphicsDevice, width, height, false, textureFormat);
            else
                texture = new Texture2D(graphicsDevice, width, height, true, textureFormat);
            texture.Tag = aceInfo;
#endif

            if ((options & SimisAceFormatOptions.RawData) != 0)
            {
                // Raw data is stored as a table of 32bit int offsets to each mipmap level.
                reader.ReadBytes(imageCount * 4);

                var buffer = new byte[0];
#if ANDROID
                int keptCount = imageCount - skipMips;
                var keptMips = new byte[keptCount][];
                bool wantAstc = decompressDxt && !is2DCabTexture && MobileTextureCache.IsAstcMode
                    && NativeAstc.IsAvailable && !GlAstcTexture.IsDisabled;
                bool keepFallback = wantAstc || (decompressDxt && textureFormat != SurfaceFormat.Color && !MobileTextureCache.Etc2Verified);
                byte[][] fallbackRgba = keepFallback ? new byte[keptCount][] : null;
                bool willGenerateMips = !is2DCabTexture && keptCount == 1 && decompressDxt
                    && effWidth >= 64 && effHeight >= 64
                    && MobileTextureCache.IsPowerOfTwo(effWidth)
                    && MobileTextureCache.IsPowerOfTwo(effHeight);
                for (var imageIndex = 0; imageIndex < imageCount; imageIndex++)
                {
                    var imageWidth = width / (int)Math.Pow(2, imageIndex);
                    var imageHeight = height / (int)Math.Pow(2, imageIndex);

                    if (imageWidth >= 4 && imageHeight >= 4)
                    {
                        int mipLen = reader.ReadInt32();
                        if (imageIndex < skipMips)
                        {
                            // Skip discarded high-res mips safely on both FileStream and
                            // BufferedInMemoryStream (DeflateStream) without LOH allocations.
                            if (mipLen > 0)
                            {
                                var stream = reader.BaseStream;
                                if (stream is FileStream || stream is MemoryStream)
                                {
                                    stream.Seek(mipLen, SeekOrigin.Current);
                                }
                                else
                                {
                                    var skipScratch = SkipScratchTls ??= new byte[16384];
                                    int remaining = mipLen;
                                    while (remaining > 0)
                                    {
                                        int chunk = remaining > skipScratch.Length ? skipScratch.Length : remaining;
                                        int read = stream.Read(skipScratch, 0, chunk);
                                        if (read <= 0) break;
                                        remaining -= read;
                                    }
                                }
                            }
                            continue;
                        }
                        buffer = reader.ReadBytes(mipLen);
                    }
                    else if (imageIndex < skipMips)
                    {
                        continue;
                    }

                    int dstIdx = imageIndex - skipMips;
                    if (decompressDxt)
                    {
                        var w = Math.Max(1, imageWidth);
                        var h = Math.Max(1, imageHeight);
                        if (textureFormat != SurfaceFormat.Color && !keepFallback && !willGenerateMips && !manualAceDownscale)
                        {
                            var rented = ArrayPool<byte>.Shared.Rent(w * h * 4);
                            try
                            {
                                DxtDecompress.DecodeInto(buffer, rented, w, h, surfaceFormat);
                                keptMips[dstIdx] = MobileTextureCache.TranscodeRgbaLevel(rented, w, h, textureFormat);
                            }
                            finally
                            {
                                ArrayPool<byte>.Shared.Return(rented);
                            }
                        }
                        else
                        {
                            var rgba = DxtDecompress.Decode(buffer, w, h, surfaceFormat);
                            if (manualAceDownscale)
                            {
                                var cur = rgba;
                                int cw = w, ch = h;
                                while (cw > effWidth || ch > effHeight)
                                {
                                    int nw = Math.Max(4, cw / 2);
                                    int nh = Math.Max(4, ch / 2);
                                    var next = new byte[nw * nh * 4];
                                    if (!NativeTexDec.TryBoxDownsample(cur, cw, ch, next, nw, nh))
                                    {
                                        for (int y = 0; y < nh; y++)
                                        {
                                            int sy = Math.Min(y * 2, ch - 1);
                                            for (int x = 0; x < nw; x++)
                                            {
                                                int sx = Math.Min(x * 2, cw - 1);
                                                int si = (sy * cw + sx) * 4;
                                                int di = (y * nw + x) * 4;
                                                next[di] = cur[si];
                                                next[di + 1] = cur[si + 1];
                                                next[di + 2] = cur[si + 2];
                                                next[di + 3] = cur[si + 3];
                                            }
                                        }
                                    }
                                    cur = next;
                                    cw = nw;
                                    ch = nh;
                                }
                                rgba = cur;
                                w = cw;
                                h = ch;
                            }
                            if (fallbackRgba != null) fallbackRgba[dstIdx] = rgba;
                            keptMips[dstIdx] = (textureFormat == SurfaceFormat.Color || (willGenerateMips && !keepFallback))
                                ? rgba
                                : MobileTextureCache.TranscodeRgbaLevel(rgba, w, h, textureFormat);
                        }
                    }
                    else
                    {
                        var w = Math.Max(1, imageWidth);
                        var h = Math.Max(1, imageHeight);
                        int bpp = textureFormat == SurfaceFormat.Bgr565 || textureFormat == SurfaceFormat.Bgra5551 || textureFormat == SurfaceFormat.Bgra4444 ? 2 : 4;
                        int expectedLen = w * h * bpp;
                        byte[] rawLevel;
                        if (buffer.Length > expectedLen)
                        {
                            rawLevel = new byte[expectedLen];
                            Buffer.BlockCopy(buffer, 0, rawLevel, 0, expectedLen);
                        }
                        else
                        {
                            rawLevel = (imageWidth >= 4 && imageHeight >= 4)
                                ? buffer
                                : (byte[])buffer.Clone();
                        }
                        if (manualAceDownscale && bpp == 4 && rawLevel.Length == w * h * 4)
                        {
                            var cur = rawLevel;
                            while (w > effWidth || h > effHeight)
                            {
                                int nw = Math.Max(4, w / 2);
                                int nh = Math.Max(4, h / 2);
                                var next = new byte[nw * nh * 4];
                                if (!NativeTexDec.TryBoxDownsample(cur, w, h, next, nw, nh))
                                {
                                    for (int y = 0; y < nh; y++)
                                    {
                                        int sy = Math.Min(y * 2, h - 1);
                                        for (int x = 0; x < nw; x++)
                                        {
                                            int sx = Math.Min(x * 2, w - 1);
                                            int si = (sy * w + sx) * 4;
                                            int di = (y * nw + x) * 4;
                                            next[di] = cur[si];
                                            next[di + 1] = cur[si + 1];
                                            next[di + 2] = cur[si + 2];
                                            next[di + 3] = cur[si + 3];
                                        }
                                    }
                                }
                                cur = next;
                                w = nw;
                                h = nh;
                            }
                            rawLevel = cur;
                        }
                        keptMips[dstIdx] = rawLevel;
                    }
                }
                bool createMipMaps = (options & SimisAceFormatOptions.MipMaps) != 0;
                // Generate full mipmap chain for non-cab power-of-two textures missing mipmaps
                // (reduces shimmering on distant track/wires/coaches and saves GPU bandwidth).
                if (willGenerateMips)
                {
                    var level0Rgba = fallbackRgba != null ? fallbackRgba[0] : keptMips[0];
                    var rgbaChain = MobileTextureCache.GenerateBoxMipChainRgba(level0Rgba, effWidth, effHeight);
                    if (textureFormat != SurfaceFormat.Color)
                    {
                        if (keepFallback) fallbackRgba = rgbaChain;
                        keptMips = new byte[rgbaChain.Length][];
                        int mw = effWidth, mh = effHeight;
                        for (int i = 0; i < rgbaChain.Length; i++)
                        {
                            keptMips[i] = MobileTextureCache.TranscodeRgbaLevel(rgbaChain[i], mw, mh, textureFormat);
                            mw = Math.Max(1, mw / 2);
                            mh = Math.Max(1, mh / 2);
                        }
                    }
                    else
                    {
                        keptMips = rgbaChain;
                    }
                    keptCount = keptMips.Length;
                    createMipMaps = keptCount > 1;
                }

                if (wantAstc && fallbackRgba != null &&
                    MobileTextureCache.TryCreateAstcTexture(graphicsDevice, sourcePath, effWidth, effHeight, aceInfo.AlphaBits, fallbackRgba, out var astcTexture))
                {
                    return astcTexture;
                }

                var finalFormat = textureFormat;
                GraphicsMarshal.Run(() =>
                {
                    try
                    {
                        texture = new Texture2D(graphicsDevice, effWidth, effHeight, createMipMaps, finalFormat);
                        texture.Tag = aceInfo;
                        for (int i = 0; i < keptCount; i++)
                            texture.SetData(i, null, keptMips[i], 0, keptMips[i].Length);
                        if (finalFormat == SurfaceFormat.Rgb8Etc2 || finalFormat == SurfaceFormat.Rgba8Etc2)
                            MobileTextureCache.Etc2Verified = true;
                    }
                    catch when (fallbackRgba != null)
                    {
                        try { texture?.Dispose(); } catch { }
                        MobileTextureCache.ReportFormatFailure(finalFormat);
                        finalFormat = SurfaceFormat.Color;
                        keptMips = fallbackRgba;
                        texture = new Texture2D(graphicsDevice, effWidth, effHeight, createMipMaps, finalFormat);
                        texture.Tag = aceInfo;
                        for (int i = 0; i < keptCount; i++)
                            texture.SetData(i, null, keptMips[i], 0, keptMips[i].Length);
                    }
                });
                MobileTextureCache.SaveCachedTexture(sourcePath, effWidth, effHeight, finalFormat, aceInfo.AlphaBits, keptMips);
#else
                for (var imageIndex = 0; imageIndex < imageCount; imageIndex++)
                {
                    var imageWidth = width / (int)Math.Pow(2, imageIndex);
                    var imageHeight = height / (int)Math.Pow(2, imageIndex);

                    // If the mipmap level is width>=4, it is stored as raw data with a 32bit int length header.
                    // Otherwise, it is stored as a 32bit ARGB block.
                    if (imageWidth >= 4 && imageHeight >= 4)
                        buffer = reader.ReadBytes(reader.ReadInt32());

                    // For <4 pixels the images are in RGB format. There's no point reading them though, as the
                    // API accepts the 4x4 image's data for the 2x2 and 1x1 case. They do need to be set though!

                    if (decompressDxt)
                    {
                        // Decompress the DXT block buffer to RGBA and upload as Color (see DxtDecompress).
                        var w = Math.Max(1, imageWidth);
                        var h = Math.Max(1, imageHeight);
                        var rgba = DxtDecompress.Decode(buffer, w, h, surfaceFormat);
                        texture.SetData(imageIndex, null, rgba, 0, rgba.Length);
                    }
                    else
                    {
                        texture.SetData(imageIndex, null, buffer, 0, buffer.Length);
                    }
                }
#endif
            }
            else
            {
#if ANDROID
                // Structured scanline ACE (opts=0x00/0x05, fmt=0x0e/0x11 — used by WDP-4D exterior & ALL CABVIEW3D textures!).
                // Skip discarded high-res mips without allocating pixel arrays, downsample single-mip huge textures via Rust,
                // compress via native ASTC / ETC2 / 16-bit, and persist to MobileTextureCache.
                var stream = reader.BaseStream;
                int offsetBytes = 0;
                for (var imageIndex = 0; imageIndex < imageCount; imageIndex++)
                    offsetBytes += 4 * (height / (int)Math.Pow(2, imageIndex));
                SkipStreamBytes(stream, offsetBytes);

                int keptCount = imageCount - skipMips;
                var rgbaMips = new byte[keptCount][];
                bool wantAstcStruct = !is2DCabTexture && MobileTextureCache.IsAstcMode
                    && NativeAstc.IsAvailable && !GlAstcTexture.IsDisabled;
                SurfaceFormat structFormat = (!is2DCabTexture && MobileTextureCache.TextureMode != MobileTextureMode.FullRgba
                    && (!is3DCabTexture || MobileTextureCache.IsAstcMode))
                    ? MobileTextureCache.ChooseTargetFormat(aceInfo.AlphaBits > 0)
                    : SurfaceFormat.Color;

                // Reusable per-channel scanline buffers (eliminates 16,000+ ReadBytes allocations per 4K texture).
                var chScratch = new byte[8][];
                byte[] maskLineBuf = null;
                byte[] readBuf = null;
                for (var imageIndex = 0; imageIndex < imageCount; imageIndex++)
                {
                    var imageWidth = Math.Max(1, width >> imageIndex);
                    var imageHeight = Math.Max(1, height >> imageIndex);
                    if (imageIndex < skipMips)
                    {
                        long rowBytes = 0;
                        foreach (var channel in channels)
                            rowBytes += channel.Size == 1 ? (imageWidth + 7) / 8 : imageWidth;
                        SkipStreamBytes(stream, rowBytes * imageHeight);
                        continue;
                    }

                    int dstIdx = imageIndex - skipMips;
                    int dstPixels = imageWidth * imageHeight;
                    var rgba = new byte[dstPixels * 4];

                    foreach (var channel in channels)
                    {
                        if (chScratch[(int)channel.Type] == null || chScratch[(int)channel.Type].Length < imageWidth)
                            chScratch[(int)channel.Type] = new byte[imageWidth];
                    }
                    int maxMaskBytes = (imageWidth + 7) / 8;
                    if (maskLineBuf == null || maskLineBuf.Length < maxMaskBytes)
                        maskLineBuf = new byte[maxMaskBytes];
                    if (readBuf == null || readBuf.Length < imageWidth)
                        readBuf = new byte[imageWidth];

                    var redBuf = chScratch[(int)SimisAceChannelId.Red];
                    var greenBuf = chScratch[(int)SimisAceChannelId.Green];
                    var blueBuf = chScratch[(int)SimisAceChannelId.Blue];
                    var alphaBuf = chScratch[(int)SimisAceChannelId.Alpha];
                    var maskBuf = chScratch[(int)SimisAceChannelId.Mask];

                    for (var y = 0; y < imageHeight; y++)
                    {
                        foreach (var channel in channels)
                        {
                            if (channel.Size == 1)
                            {
                                int mBytes = (imageWidth + 7) / 8;
                                ReadExactBytes(stream, maskLineBuf, mBytes);
                                var dstCh = chScratch[(int)channel.Type];
                                for (var x = 0; x < imageWidth; x++)
                                    dstCh[x] = (byte)(((maskLineBuf[x >> 3] >> (7 - (x & 7))) & 1) * 0xFF);
                            }
                            else
                            {
                                ReadExactBytes(stream, chScratch[(int)channel.Type], imageWidth);
                            }
                        }
                        int rowOff = y * imageWidth * 4;
                        for (var x = 0; x < imageWidth; x++)
                        {
                            int di = rowOff + x * 4;
                            rgba[di] = redBuf != null ? redBuf[x] : (byte)0;
                            rgba[di + 1] = greenBuf != null ? greenBuf[x] : (byte)0;
                            rgba[di + 2] = blueBuf != null ? blueBuf[x] : (byte)0;
                            rgba[di + 3] = alphaBuf != null ? alphaBuf[x] : (maskBuf != null ? maskBuf[x] : (byte)0xFF);
                        }
                    }

                    if (manualAceDownscale && (imageWidth > effWidth || imageHeight > effHeight))
                    {
                        var cur = rgba;
                        int cw = imageWidth, ch = imageHeight;
                        while (cw > effWidth || ch > effHeight)
                        {
                            int nw = Math.Max(4, cw / 2);
                            int nh = Math.Max(4, ch / 2);
                            var next = new byte[nw * nh * 4];
                            if (!NativeTexDec.TryBoxDownsample(cur, cw, ch, next, nw, nh))
                            {
                                for (int y = 0; y < nh; y++)
                                {
                                    int sy = Math.Min(y * 2, ch - 1);
                                    for (int x = 0; x < nw; x++)
                                    {
                                        int sx = Math.Min(x * 2, cw - 1);
                                        int si = (sy * cw + sx) * 4;
                                        int di = (y * nw + x) * 4;
                                        next[di] = cur[si];
                                        next[di + 1] = cur[si + 1];
                                        next[di + 2] = cur[si + 2];
                                        next[di + 3] = cur[si + 3];
                                    }
                                }
                            }
                            cur = next;
                            cw = nw;
                            ch = nh;
                        }
                        rgba = cur;
                    }
                    rgbaMips[dstIdx] = rgba;
                }

                bool createMipMaps = (options & SimisAceFormatOptions.MipMaps) != 0;
                if (!is2DCabTexture && keptCount == 1 && effWidth >= 64 && effHeight >= 64
                    && MobileTextureCache.IsPowerOfTwo(effWidth) && MobileTextureCache.IsPowerOfTwo(effHeight))
                {
                    rgbaMips = MobileTextureCache.GenerateBoxMipChainRgba(rgbaMips[0], effWidth, effHeight);
                    keptCount = rgbaMips.Length;
                    createMipMaps = keptCount > 1;
                }

                if (wantAstcStruct &&
                    MobileTextureCache.TryCreateAstcTexture(graphicsDevice, sourcePath, effWidth, effHeight, aceInfo.AlphaBits, rgbaMips, out var astcStructTex))
                {
                    return astcStructTex;
                }

                byte[][] uploadMips = rgbaMips;
                SurfaceFormat finalStructFmt = structFormat;
                if (finalStructFmt != SurfaceFormat.Color)
                {
                    uploadMips = new byte[keptCount][];
                    int mw = effWidth, mh = effHeight;
                    for (int i = 0; i < keptCount; i++)
                    {
                        uploadMips[i] = MobileTextureCache.TranscodeRgbaLevel(rgbaMips[i], mw, mh, finalStructFmt);
                        mw = Math.Max(1, mw / 2);
                        mh = Math.Max(1, mh / 2);
                    }
                }

                GraphicsMarshal.Run(() =>
                {
                    try
                    {
                        texture = new Texture2D(graphicsDevice, effWidth, effHeight, createMipMaps, finalStructFmt);
                        texture.Tag = aceInfo;
                        for (int i = 0; i < keptCount; i++)
                            texture.SetData(i, null, uploadMips[i], 0, uploadMips[i].Length);
                        if (finalStructFmt == SurfaceFormat.Rgb8Etc2 || finalStructFmt == SurfaceFormat.Rgba8Etc2)
                            MobileTextureCache.Etc2Verified = true;
                    }
                    catch when (finalStructFmt != SurfaceFormat.Color)
                    {
                        try { texture?.Dispose(); } catch { }
                        MobileTextureCache.ReportFormatFailure(finalStructFmt);
                        finalStructFmt = SurfaceFormat.Color;
                        uploadMips = rgbaMips;
                        texture = new Texture2D(graphicsDevice, effWidth, effHeight, createMipMaps, finalStructFmt);
                        texture.Tag = aceInfo;
                        for (int i = 0; i < keptCount; i++)
                            texture.SetData(i, null, uploadMips[i], 0, uploadMips[i].Length);
                    }
                });
                MobileTextureCache.SaveCachedTexture(sourcePath, effWidth, effHeight, finalStructFmt, aceInfo.AlphaBits, uploadMips);
#else
                // Structured data is stored as a table of 32bit offsets to each scanline of each image.
                for (var imageIndex = 0; imageIndex < imageCount; imageIndex++)
                    reader.ReadBytes(4 * height / (int)Math.Pow(2, imageIndex));

                var buffer = new int[width * height];
                var channelBuffers = new byte[8][];
                for (var imageIndex = 0; imageIndex < imageCount; imageIndex++)
                {
                    var imageWidth = width / (int)Math.Pow(2, imageIndex);
                    var imageHeight = height / (int)Math.Pow(2, imageIndex);
                    for (var y = 0; y < imageHeight; y++)
                    {
                        foreach (var channel in channels)
                        {
                            if (channel.Size == 1)
                            {
                                // 1bpp channels start with the MSB and work down to LSB and then the next byte.
                                var bytes = reader.ReadBytes((int)Math.Ceiling((double)channel.Size * imageWidth / 8));
                                channelBuffers[(int)channel.Type] = new byte[imageWidth];
                                for (var x = 0; x < imageWidth; x++)
                                    channelBuffers[(int)channel.Type][x] = (byte)(((bytes[x / 8] >> (7 - (x % 8))) & 1) * 0xFF);
                            }
                            else
                            {
                                // 8bpp are simple.
                                channelBuffers[(int)channel.Type] = reader.ReadBytes(imageWidth);
                            }
                        }
                        for (var x = 0; x < imageWidth; x++)
                        {
                            buffer[imageWidth * y + x] = channelBuffers[(int)SimisAceChannelId.Red][x] + (channelBuffers[(int)SimisAceChannelId.Green][x] << 8) + (channelBuffers[(int)SimisAceChannelId.Blue][x] << 16);
                            if (channelBuffers[(int)SimisAceChannelId.Alpha] != null)
                                buffer[imageWidth * y + x] += channelBuffers[(int)SimisAceChannelId.Alpha][x] << 24;
                            else if (channelBuffers[(int)SimisAceChannelId.Mask] != null)
                                buffer[imageWidth * y + x] += channelBuffers[(int)SimisAceChannelId.Mask][x] << 24;
                            else
                                buffer[imageWidth * y + x] += (0xFF << 24);
                        }
                    }
                    texture.SetData(imageIndex, null, buffer, 0, imageWidth * imageHeight);
                }
#endif
            }

            return texture;
        }

#if ANDROID
        static void SkipStreamBytes(Stream stream, long count)
        {
            if (count <= 0) return;
            if (stream.CanSeek)
            {
                stream.Seek(count, SeekOrigin.Current);
                return;
            }
            var scratch = SkipScratchTls ??= new byte[16384];
            long remaining = count;
            while (remaining > 0)
            {
                int chunk = remaining > scratch.Length ? scratch.Length : (int)remaining;
                int read = stream.Read(scratch, 0, chunk);
                if (read <= 0) break;
                remaining -= read;
            }
        }

        static void ReadExactBytes(Stream stream, byte[] dst, int count)
        {
            int offset = 0;
            while (offset < count)
            {
                int read = stream.Read(dst, offset, count - offset);
                if (read <= 0) break;
                offset += read;
            }
        }
#endif

        static string StringToHex(string signature)
        {
            return String.Join(" ", signature.ToCharArray().Select(c => ((byte)c).ToString("X2")).ToArray());
        }

        // This is a mapping between the 'surface format' found in ACE files and XNA's enum.
        static readonly Dictionary<int, SurfaceFormat> SimisAceSurfaceFormats = new Dictionary<int, SurfaceFormat>()
        {
            { 0x0E, SurfaceFormat.Bgr565 },
            { 0x10, SurfaceFormat.Bgra5551 },
            { 0x11, SurfaceFormat.Bgra4444 },
            { 0x12, SurfaceFormat.Dxt1 },
            { 0x14, SurfaceFormat.Dxt3 },
            { 0x16, SurfaceFormat.Dxt5 },
        };
    }

    [Flags]
    public enum SimisAceFormatOptions
    {
        Default = 0,
        MipMaps = 0x01,
        RawData = 0x10,
    }

    public enum SimisAceChannelId
    {
        Mask = 2,
        Red = 3,
        Green = 4,
        Blue = 5,
        Alpha = 6,
    }

    public class SimisAceChannel
    {
        public readonly int Size;
        public readonly SimisAceChannelId Type;

        public SimisAceChannel(int size, SimisAceChannelId type)
        {
            Size = size;
            Type = type;
        }
    }

    public class SimisAceImage
    {
        public readonly int[] Color;
        public readonly int[] Mask;

        public SimisAceImage(int[] color, int[] mask)
        {
            Color = color;
            Mask = mask;
        }
    }
}
