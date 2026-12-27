#if ANDROID
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Orts.Viewer3D
{
    /// <summary>
    /// Native OpenGL ES 3.0 framebuffer invalidation for Mali TBDR GPUs.
    /// Discards depth/stencil tile memory before FBO switches or eglSwapBuffers so the driver
    /// does not flush unused depth/stencil buffers back to DRAM.
    /// </summary>
    internal static class AndroidGlHelpers
    {
        const int GL_VERSION = 0x1F02;
        const int GL_DRAW_FRAMEBUFFER = 0x8CA9;
        const int GL_DRAW_FRAMEBUFFER_BINDING = 0x8CA6;
        const int GL_DEPTH = 0x1801;
        const int GL_STENCIL = 0x1802;
        const int GL_DEPTH_ATTACHMENT = 0x8D00;
        const int GL_STENCIL_ATTACHMENT = 0x8D20;

        static readonly int[] DefaultDepthStencil = { GL_DEPTH, GL_STENCIL };
        static readonly int[] DefaultDepthOnly = { GL_DEPTH };
        static readonly int[] FboDepthStencil = { GL_DEPTH_ATTACHMENT, GL_STENCIL_ATTACHMENT };
        static readonly int[] FboDepthOnly = { GL_DEPTH_ATTACHMENT };

        static bool _checkedGles3;
        static bool _disabled;
        static bool _loggedFboZero;
        static bool _loggedOffscreen;

        [DllImport("libGLESv3.so", EntryPoint = "glGetString")]
        static extern IntPtr glGetString(int name);

        [DllImport("libGLESv3.so", EntryPoint = "glGetIntegerv")]
        static extern void glGetIntegerv(int pname, out int data);

        [DllImport("libGLESv3.so", EntryPoint = "glInvalidateFramebuffer")]
        static extern void glInvalidateFramebuffer(int target, int numAttachments, int[] attachments);

        [DllImport("libGLESv3.so", EntryPoint = "glGetError")]
        static extern int glGetError();

        [DllImport("libGLESv3.so", EntryPoint = "glReadPixels")]
        static extern void glReadPixels(int x, int y, int width, int height, int format, int type, IntPtr pixels);

        const int GL_RGBA = 0x1908;
        const int GL_UNSIGNED_BYTE = 0x1401;

        /// <summary>
        /// Reads a small strip from the CURRENTLY BOUND framebuffer (the back buffer at the
        /// end of the frame) and returns its average luma (0-255). out luma is -1 when the
        /// read could not be performed.
        /// SAFETY: this deliberately does NOT call glBindFramebuffer — binding an FBO behind
        /// MonoGame's state cache desynced it and corrupted subsequent frames (the Dec 28
        /// "quarter display" regression). glReadPixels itself changes no state.
        /// Diagnostics only: keep strips tiny and calls rare (each read forces a pipeline flush).
        /// NOTE: GL origin is bottom-left, so callers pass y measured from the bottom.
        /// </summary>
        public static bool TryReadBackbufferStripLuma(int x, int y, int width, int height, out int luma)
        {
            luma = -1;
            if (_disabled || width <= 0 || height <= 0) return false;
            if (!EnsureGles3Supported()) return false;
            IntPtr buf = IntPtr.Zero;
            try
            {
                buf = Marshal.AllocHGlobal(width * height * 4);
                glReadPixels(x, y, width, height, GL_RGBA, GL_UNSIGNED_BYTE, buf);
                var bytes = new byte[width * height * 4];
                Marshal.Copy(buf, bytes, 0, bytes.Length);
                long sum = 0;
                for (int i = 0; i + 2 < bytes.Length; i += 4) sum += bytes[i] + bytes[i + 1] + bytes[i + 2];
                luma = (int)(sum / (width * height * 3L));
                return true;
            }
            catch
            {
                luma = -1;
                return false;
            }
            finally
            {
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
            }
        }

        static bool EnsureGles3Supported()
        {
            if (_checkedGles3) return !_disabled;
            _checkedGles3 = true;

            try
            {
                IntPtr ptr = glGetString(GL_VERSION);
                string version = ptr != IntPtr.Zero ? (Marshal.PtrToStringAnsi(ptr) ?? string.Empty) : string.Empty;
                // GLES version string is e.g. "OpenGL ES 3.2 v1.r32p1..."
                bool isGles3 = version.Contains("OpenGL ES 3.", StringComparison.OrdinalIgnoreCase)
                    || version.Contains("OpenGL ES 4.", StringComparison.OrdinalIgnoreCase);
                if (!isGles3)
                {
                    _disabled = true;
                    var msg = string.Format("Android glInvalidateFramebuffer disabled: unsupported GL version '{0}'", version);
                    Trace.TraceInformation(msg);
                    Console.WriteLine(msg);
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                _disabled = true;
                var msg = string.Format("Android glInvalidateFramebuffer disabled during GLES3 check: {0}", ex.Message);
                Trace.TraceWarning(msg);
                Console.WriteLine(msg);
                return false;
            }
        }

        public static void InvalidateCurrentDepthStencil(bool depthOnly = false)
        {
            if (_disabled || !EnsureGles3Supported()) return;
            try
            {
                glGetIntegerv(GL_DRAW_FRAMEBUFFER_BINDING, out int fbo);
                int[] attachments = fbo == 0
                    ? (depthOnly ? DefaultDepthOnly : DefaultDepthStencil)
                    : (depthOnly ? FboDepthOnly : FboDepthStencil);

                bool shouldLog = (fbo == 0 && !_loggedFboZero) || (fbo != 0 && !_loggedOffscreen);
                if (shouldLog)
                    while (glGetError() != 0) { }

                glInvalidateFramebuffer(GL_DRAW_FRAMEBUFFER, attachments.Length, attachments);

                if (shouldLog)
                {
                    int err = glGetError();
                    if (fbo == 0) _loggedFboZero = true;
                    else _loggedOffscreen = true;
                    var msg = string.Format("Android GLES3 glInvalidateFramebuffer(fbo={0}, depthOnly={1}) err=0x{2:X}", fbo, depthOnly, err);
                    if (err != 0)
                    {
                        _disabled = true;
                        msg += " — auto-disabled";
                        Trace.TraceWarning(msg);
                    }
                    else
                    {
                        Trace.TraceInformation(msg);
                    }
                    Console.WriteLine(msg);
                }
            }
            catch (Exception ex)
            {
                _disabled = true;
                var msg = string.Format("Android glInvalidateFramebuffer disabled: {0}", ex.Message);
                Trace.TraceWarning(msg);
                Console.WriteLine(msg);
            }
        }
    }
}
#endif
