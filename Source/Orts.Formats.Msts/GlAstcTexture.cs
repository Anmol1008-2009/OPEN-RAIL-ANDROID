#if ANDROID
// COPYRIGHT 2026 Open Rails Android Port contributors.
// Licensed under GPL-3.0-or-later.
//
// GLES 3.0 hardware ASTC 4x4 / 6x6 texture uploader.
// MonoGame's SurfaceFormat enum has no ASTC entries, so we allocate an immutable
// ASTC texture directly via libGLESv3.so (glTexStorage2D + glCompressedTexSubImage2D)
// and attach its GL handle to a 1x1 Texture2D shell via reflection.
// Any driver rejection or reflection mismatch trips a permanent disable latch and
// cleanly falls back to ETC2 without crashing.

using System;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Xna.Framework.Graphics;

namespace Orts.Formats.Msts
{
    public static class GlAstcTexture
    {
        const int GL_TEXTURE_2D = 0x0DE1;
        const int GL_TEXTURE_BINDING_2D = 0x8069;
        const int GL_EXTENSIONS = 0x1F03;
        const int GL_NUM_EXTENSIONS = 0x821D;
        const int GL_NO_ERROR = 0;

        const int GL_COMPRESSED_RGBA_ASTC_4x4_KHR = 0x93B0;
        const int GL_COMPRESSED_RGBA_ASTC_6x6_KHR = 0x93B4;

        const int GL_TEXTURE_MIN_FILTER = 0x2801;
        const int GL_TEXTURE_MAG_FILTER = 0x2800;
        const int GL_TEXTURE_WRAP_S = 0x2802;
        const int GL_TEXTURE_WRAP_T = 0x2803;
        const int GL_LINEAR = 0x2601;
        const int GL_LINEAR_MIPMAP_LINEAR = 0x2703;
        const int GL_REPEAT = 0x2901;

        [DllImport("libGLESv3.so", EntryPoint = "glGetString")]
        static extern IntPtr glGetString(int name);

        [DllImport("libGLESv3.so", EntryPoint = "glGetStringi")]
        static extern IntPtr glGetStringi(int name, int index);

        [DllImport("libGLESv3.so", EntryPoint = "glGetIntegerv")]
        static extern void glGetIntegerv(int pname, out int data);

        [DllImport("libGLESv3.so", EntryPoint = "glGenTextures")]
        static extern void glGenTextures(int n, int[] ids);

        [DllImport("libGLESv3.so", EntryPoint = "glBindTexture")]
        static extern void glBindTexture(int target, int texture);

        [DllImport("libGLESv3.so", EntryPoint = "glDeleteTextures")]
        static extern void glDeleteTextures(int n, int[] ids);

        [DllImport("libGLESv3.so", EntryPoint = "glTexStorage2D")]
        static extern void glTexStorage2D(int target, int levels, int internalFormat, int width, int height);

        [DllImport("libGLESv3.so", EntryPoint = "glCompressedTexSubImage2D")]
        static extern void glCompressedTexSubImage2D(int target, int level, int xoffset, int yoffset, int width, int height, int format, int imageSize, byte[] bits);

        [DllImport("libGLESv3.so", EntryPoint = "glTexParameteri")]
        static extern void glTexParameteri(int target, int pname, int param);

        [DllImport("libGLESv3.so", EntryPoint = "glGetError")]
        static extern int glGetError();

        static bool _probed;
        static bool _supported;
        static bool _disabled;
        static bool _fieldsReady;
        static int _uploadCount;

        static FieldInfo _fGlTexture;
        static FieldInfo _fWidth;
        static FieldInfo _fHeight;
        static FieldInfo _fLevelCount;
        static FieldInfo _fGlInternalFormat;

        public static bool IsDisabled => _disabled;

        public static bool ProbeSupported()
        {
            if (_disabled) return false;
            if (_probed) return _supported;
            _probed = true;
            try
            {
                bool hasExt = false;
                glGetIntegerv(GL_NUM_EXTENSIONS, out int count);
                if (count > 0 && glGetError() == GL_NO_ERROR)
                {
                    for (int i = 0; i < count; i++)
                    {
                        var p = glGetStringi(GL_EXTENSIONS, i);
                        if (p == IntPtr.Zero) continue;
                        string ext = Marshal.PtrToStringAnsi(p);
                        if (string.Equals(ext, "GL_KHR_texture_compression_astc_ldr", StringComparison.Ordinal))
                        {
                            hasExt = true;
                            break;
                        }
                    }
                }
                else
                {
                    var p = glGetString(GL_EXTENSIONS);
                    if (p != IntPtr.Zero)
                    {
                        string exts = Marshal.PtrToStringAnsi(p) ?? "";
                        hasExt = exts.Contains("GL_KHR_texture_compression_astc_ldr", StringComparison.Ordinal);
                    }
                }

                _supported = hasExt && EnsureReflectionFields();
                Console.WriteLine($"GlAstcTexture: GL_KHR_texture_compression_astc_ldr={hasExt} fieldsReady={_fieldsReady} active={_supported}");
                if (!_supported)
                    _disabled = true;
            }
            catch (Exception ex)
            {
                _disabled = true;
                _supported = false;
                Console.WriteLine($"GlAstcTexture: probe failed: {ex.Message}");
            }
            return _supported;
        }

        static bool EnsureReflectionFields()
        {
            if (_fieldsReady) return true;
            var tTex = typeof(Texture);
            var tTex2D = typeof(Texture2D);
            var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

            _fGlTexture = tTex.GetField("glTexture", flags) ?? tTex2D.GetField("glTexture", flags);
            _fWidth = tTex2D.GetField("width", flags) ?? tTex2D.GetField("_width", flags);
            _fHeight = tTex2D.GetField("height", flags) ?? tTex2D.GetField("_height", flags);
            _fLevelCount = tTex.GetField("_levelCount", flags) ?? tTex2D.GetField("_levelCount", flags);
            _fGlInternalFormat = tTex.GetField("glInternalFormat", flags) ?? tTex2D.GetField("glInternalFormat", flags);

            _fieldsReady = _fGlTexture != null && _fWidth != null && _fHeight != null;
            if (!_fieldsReady)
            {
                Console.WriteLine($"GlAstcTexture: missing MonoGame fields (glTexture={_fGlTexture != null} width={_fWidth != null} height={_fHeight != null}); falling back to ETC2.");
            }
            return _fieldsReady;
        }

        /// <summary>
        /// Uploads a pre-encoded ASTC mip chain (4x4 or 6x6) onto a MonoGame Texture2D.
        /// MUST be called on MonoGame's render thread (inside GraphicsMarshal.Run).
        /// </summary>
        public static bool TryCreateFromMipChain(
            GraphicsDevice gd,
            int width,
            int height,
            int blockSize,
            byte[][] mipData,
            out Texture2D texture)
        {
            texture = null;
            if (gd == null || gd.IsDisposed || mipData == null || mipData.Length == 0)
                return false;
            if (blockSize != 4 && blockSize != 6)
                return false;
            if (!ProbeSupported())
                return false;

            int internalFmt = blockSize == 4 ? GL_COMPRESSED_RGBA_ASTC_4x4_KHR : GL_COMPRESSED_RGBA_ASTC_6x6_KHR;
            int levels = mipData.Length;
            int[] ids = new int[1];

            int prevTex = 0;
            bool restorePrev = false;
            try
            {
                while (glGetError() != GL_NO_ERROR) { }
                glGetIntegerv(GL_TEXTURE_BINDING_2D, out prevTex);
                restorePrev = true;
                glGenTextures(1, ids);
                int texId = ids[0];
                if (texId <= 0)
                    return false;

                glBindTexture(GL_TEXTURE_2D, texId);
                glTexStorage2D(GL_TEXTURE_2D, levels, internalFmt, width, height);
                int err = glGetError();
                if (err != GL_NO_ERROR)
                {
                    glDeleteTextures(1, ids);
                    _disabled = true;
                    Console.WriteLine($"GlAstcTexture: glTexStorage2D rejected (err=0x{err:X}, {width}x{height} {blockSize}x{blockSize}); falling back to ETC2.");
                    return false;
                }

                int lw = width, lh = height;
                for (int lvl = 0; lvl < levels; lvl++)
                {
                    byte[] data = mipData[lvl];
                    if (data == null || data.Length == 0)
                    {
                        glDeleteTextures(1, ids);
                        return false;
                    }
                    glCompressedTexSubImage2D(GL_TEXTURE_2D, lvl, 0, 0, lw, lh, internalFmt, data.Length, data);
                    err = glGetError();
                    if (err != GL_NO_ERROR)
                    {
                        glDeleteTextures(1, ids);
                        _disabled = true;
                        Console.WriteLine($"GlAstcTexture: mip {lvl} upload rejected (err=0x{err:X}); falling back to ETC2.");
                        return false;
                    }
                    lw = Math.Max(1, lw / 2);
                    lh = Math.Max(1, lh / 2);
                }

                glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, levels > 1 ? GL_LINEAR_MIPMAP_LINEAR : GL_LINEAR);
                glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
                glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_REPEAT);
                glTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_REPEAT);

                // Attach handle to a tiny 1x1 shell (zero full-size RGBA VRAM waste).
                var shell = new Texture2D(gd, 1, 1, false, SurfaceFormat.Color);
                int oldId = (int)_fGlTexture.GetValue(shell);
                if (oldId > 0)
                    glDeleteTextures(1, new[] { oldId });

                _fGlTexture.SetValue(shell, texId);
                _fWidth.SetValue(shell, width);
                _fHeight.SetValue(shell, height);
                _fLevelCount?.SetValue(shell, levels);
                _fGlInternalFormat?.SetValue(shell, internalFmt);

                texture = shell;
                int cnt = System.Threading.Interlocked.Increment(ref _uploadCount);
                if (cnt == 1 || cnt == 10 || cnt == 50 || cnt % 100 == 0)
                    Console.WriteLine($"GlAstcTexture: uploaded #{cnt} ({width}x{height} ASTC {blockSize}x{blockSize}, {levels} mips)");
                return true;
            }
            catch (Exception ex)
            {
                if (ids[0] > 0)
                {
                    try { glDeleteTextures(1, ids); } catch { }
                }
                _disabled = true;
                Console.WriteLine($"GlAstcTexture: disabled after exception: {ex.Message}");
                return false;
            }
            finally
            {
                if (restorePrev)
                {
                    try { glBindTexture(GL_TEXTURE_2D, prevTex); } catch { }
                }
            }
        }
    }
}
#endif
