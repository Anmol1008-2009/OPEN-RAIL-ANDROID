#if ANDROID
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

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;

namespace Orts.Formats.Msts
{
    /// <summary>
    /// GLES 3.0 immutable texture storage helper (opt/15-gl-driver-cache).
    ///
    /// Allocates fixed-size textures with glTexStorage2D (all mipmap levels
    /// reserved up front, immutable) and fills them with glTexSubImage2D /
    /// glCompressedTexSubImage2D instead of the mutable glTexImage2D path.
    /// This avoids per-draw completeness re-validation on Mali (AFBC tile
    /// bookkeeping) and Adreno (UBWC header rebuilds), which shows up as
    /// driver-validation stutter when streaming new tiles.
    ///
    /// Safety: everything is best-effort. Any driver rejection, GL error, or
    /// exception returns -1 and the caller keeps the standard MonoGame
    /// Texture2D path. A permanent disable latch trips on the first failure so
    /// a bad driver is never retried.
    ///
    /// All calls MUST run on MonoGame's render thread (wrap with
    /// GraphicsMarshal.Run) with MonoGame's current GL context bound.
    /// </summary>
    public static class GlImmutableTexture
    {
        // GLES 3.0 constants (subset used here).
        const int GL_TEXTURE_2D = 0x0DE1;
        const int GL_RGBA8 = 0x8058;
        const int GL_RGB565 = 0x8D62;
        const int GL_RGBA4 = 0x8056;
        const int GL_UNSIGNED_BYTE = 0x1401;
        const int GL_UNSIGNED_SHORT_5_6_5 = 0x8363;
        const int GL_UNSIGNED_SHORT_4_4_4_4 = 0x8033;
        const int GL_UNSIGNED_SHORT_5_5_5_1 = 0x8034;
        const int GL_NO_ERROR = 0;
        const int GL_COMPRESSED_RGB8_ETC2 = 0x9274;
        const int GL_COMPRESSED_RGBA8_ETC2_EAC = 0x9278;

        [DllImport("libGLESv3.so", EntryPoint = "glGenTextures")]
        static extern void glGenTextures(int n, int[] ids);

        [DllImport("libGLESv3.so", EntryPoint = "glBindTexture")]
        static extern void glBindTexture(int target, int texture);

        [DllImport("libGLESv3.so", EntryPoint = "glDeleteTextures")]
        static extern void glDeleteTextures(int n, int[] ids);

        [DllImport("libGLESv3.so", EntryPoint = "glTexStorage2D")]
        static extern void glTexStorage2D(int target, int levels, int internalFormat, int width, int height);

        [DllImport("libGLESv3.so", EntryPoint = "glTexSubImage2D")]
        static extern void glTexSubImage2D(int target, int level, int xoffset, int yoffset, int width, int height, int format, int type, byte[] pixels);

        [DllImport("libGLESv3.so", EntryPoint = "glCompressedTexSubImage2D")]
        static extern void glCompressedTexSubImage2D(int target, int level, int xoffset, int yoffset, int width, int height, int format, int imageSize, byte[] bits);

        [DllImport("libGLESv3.so", EntryPoint = "glGetError")]
        static extern int glGetError();

        static bool _disabled;
        static bool _logged;

        /// <summary>True once the immutable-storage path has been permanently disabled.</summary>
        public static bool IsDisabled => _disabled;

        /// <summary>
        /// Maps a MonoGame SurfaceFormat to GLES (internalFormat, uploadFormat, type)
        /// for uncompressed formats, or the compressed GLES format for ETC2.
        /// Returns false for unsupported formats.
        /// </summary>
        static bool TryMapFormat(SurfaceFormat fmt, out int internalFormat, out int uploadFormat, out int pixelType, out bool compressed)
        {
            switch (fmt)
            {
                case SurfaceFormat.Color:
                case SurfaceFormat.Bgra32:
                    internalFormat = GL_RGBA8;
                    uploadFormat = GL_RGBA8;
                    pixelType = GL_UNSIGNED_BYTE;
                    compressed = false;
                    return true;
                case SurfaceFormat.Bgr565:
                    internalFormat = GL_RGB565;
                    uploadFormat = GL_RGB565;
                    pixelType = GL_UNSIGNED_SHORT_5_6_5;
                    compressed = false;
                    return true;
                case SurfaceFormat.Bgra4444:
                    internalFormat = GL_RGBA4;
                    uploadFormat = GL_RGBA4;
                    pixelType = GL_UNSIGNED_SHORT_4_4_4_4;
                    compressed = false;
                    return true;
                case SurfaceFormat.Bgra5551:
                    internalFormat = GL_RGBA4;
                    uploadFormat = GL_RGBA4;
                    pixelType = GL_UNSIGNED_SHORT_5_5_5_1;
                    compressed = false;
                    return true;
                case SurfaceFormat.Rgb8Etc2:
                    internalFormat = GL_COMPRESSED_RGB8_ETC2;
                    uploadFormat = GL_COMPRESSED_RGB8_ETC2;
                    pixelType = 0;
                    compressed = true;
                    return true;
                case SurfaceFormat.Rgba8Etc2:
                    internalFormat = GL_COMPRESSED_RGBA8_ETC2_EAC;
                    uploadFormat = GL_COMPRESSED_RGBA8_ETC2_EAC;
                    pixelType = 0;
                    compressed = true;
                    return true;
                default:
                    internalFormat = 0;
                    uploadFormat = 0;
                    pixelType = 0;
                    compressed = false;
                    return false;
            }
        }

        static int MipLevels(int width, int height)
        {
            int levels = 1;
            int max = Math.Max(width, height);
            while (max > 1 && levels < 15)
            {
                max /= 2;
                levels++;
            }
            return levels;
        }

        static void DrainErrors()
        {
            while (glGetError() != GL_NO_ERROR) { }
        }

        static void LogOnce(string msg)
        {
            if (_logged) return;
            _logged = true;
            Console.WriteLine(msg);
        }

        /// <summary>
        /// Creates a texture with immutable storage and uploads the full mip chain.
        /// Returns the GLES texture name (&gt; 0) on success, or -1 on any failure
        /// (the caller must then keep the standard MonoGame texture path).
        /// Never throws.
        /// </summary>
        public static int CreateImmutableTexture(int width, int height, SurfaceFormat format, byte[][] mips)
        {
            if (_disabled) return -1;
            if (width <= 0 || height <= 0 || mips == null || mips.Length == 0) return -1;

            try
            {
                if (!TryMapFormat(format, out int internalFormat, out int uploadFormat, out int pixelType, out bool compressed))
                    return -1;

                // Immutable storage requires a COMPLETE mip chain up front.
                int levels = MipLevels(width, height);
                if (mips.Length != levels) return -1;

                // Validate every level's byte size BEFORE touching GL.
                int mw = width, mh = height;
                for (int i = 0; i < levels; i++)
                {
                    if (mips[i] == null || mips[i].Length == 0) return -1;
                    if (compressed)
                    {
                        int blockBytes = format == SurfaceFormat.Rgba8Etc2 ? 16 : 8;
                        int expected = ((mw + 3) / 4) * ((mh + 3) / 4) * blockBytes;
                        if (mips[i].Length != expected) return -1;
                    }
                    else
                    {
                        int bpp = format == SurfaceFormat.Color || format == SurfaceFormat.Bgra32 ? 4 : 2;
                        if (mips[i].Length != mw * mh * bpp) return -1;
                    }
                    mw = Math.Max(1, mw / 2);
                    mh = Math.Max(1, mh / 2);
                }

                var ids = new int[1];
                glGenTextures(1, ids);
                int tex = ids[0];
                if (tex == 0) return -1;

                glBindTexture(GL_TEXTURE_2D, tex);
                DrainErrors();

                glTexStorage2D(GL_TEXTURE_2D, levels, internalFormat, width, height);
                int err = glGetError();
                if (err != GL_NO_ERROR)
                {
                    glDeleteTextures(1, ids);
                    glBindTexture(GL_TEXTURE_2D, 0);
                    _disabled = true;
                    LogOnce($"GlImmutableTexture: glTexStorage2D rejected (err=0x{err:X}); immutable storage permanently disabled, MonoGame texture path retained.");
                    return -1;
                }

                mw = width; mh = height;
                for (int i = 0; i < levels; i++)
                {
                    if (compressed)
                        glCompressedTexSubImage2D(GL_TEXTURE_2D, i, 0, 0, mw, mh, uploadFormat, mips[i].Length, mips[i]);
                    else
                        glTexSubImage2D(GL_TEXTURE_2D, i, 0, 0, mw, mh, uploadFormat, pixelType, mips[i]);
                    mw = Math.Max(1, mw / 2);
                    mh = Math.Max(1, mh / 2);
                }

                err = glGetError();
                glBindTexture(GL_TEXTURE_2D, 0);
                if (err != GL_NO_ERROR)
                {
                    glDeleteTextures(1, ids);
                    _disabled = true;
                    LogOnce($"GlImmutableTexture: mip upload rejected (err=0x{err:X}); immutable storage permanently disabled, MonoGame texture path retained.");
                    return -1;
                }

                return tex;
            }
            catch (Exception ex)
            {
                _disabled = true;
                LogOnce($"GlImmutableTexture: disabled after exception: {ex.Message}; MonoGame texture path retained.");
                return -1;
            }
        }

        /// <summary>
        /// Deletes a texture created by <see cref="CreateImmutableTexture"/>
        /// (probe cleanup). Never throws.
        /// </summary>
        public static void DeleteImmutableTexture(int tex)
        {
            if (_disabled || tex <= 0) return;
            try
            {
                var ids = new int[] { tex };
                glDeleteTextures(1, ids);
            }
            catch
            {
                // Best-effort cleanup only.
            }
        }

        /// <summary>
        /// Times a single immutable-texture creation round-trip and immediately
        /// deletes the result. Used by the opt-in driver probe to measure whether
        /// Mali/Adreno accept glTexStorage2D and how fast, with zero rendering
        /// impact. Must run on the render thread.
        /// </summary>
        public static (bool accepted, double ms) Probe(int width, int height, SurfaceFormat format, byte[][] mips)
        {
            if (_disabled) return (false, 0);
            var sw = Stopwatch.StartNew();
            int tex = CreateImmutableTexture(width, height, format, mips);
            sw.Stop();
            bool accepted = tex > 0;
            if (accepted) DeleteImmutableTexture(tex);
            return (accepted, sw.Elapsed.TotalMilliseconds);
        }
    }
}
#endif
