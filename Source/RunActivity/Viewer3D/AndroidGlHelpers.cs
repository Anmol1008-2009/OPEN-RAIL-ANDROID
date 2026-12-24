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
        const int GL_DRAW_FRAMEBUFFER = 0x8CA9;
        const int GL_DRAW_FRAMEBUFFER_BINDING = 0x8CA6;
        const int GL_DEPTH = 0x1801;
        const int GL_STENCIL = 0x1802;
        const int GL_DEPTH_ATTACHMENT = 0x8D00;
        const int GL_STENCIL_ATTACHMENT = 0x8D20;

        const int GL_RENDERER = 0x1F01;
        const int GL_VERSION = 0x1F02;
        const int GL_EXTENSIONS = 0x1F03;
        const int GL_NUM_EXTENSIONS = 0x821D;

        static readonly int[] DefaultDepthStencil = { GL_DEPTH, GL_STENCIL };
        static readonly int[] DefaultDepthOnly = { GL_DEPTH };
        static readonly int[] FboDepthStencil = { GL_DEPTH_ATTACHMENT, GL_STENCIL_ATTACHMENT };
        static readonly int[] FboDepthOnly = { GL_DEPTH_ATTACHMENT };

        static bool _disabled;
        static bool _loggedFboZero;
        static bool _loggedOffscreen;
        static bool _probedCapabilities;

        [DllImport("libGLESv3.so", EntryPoint = "glGetIntegerv")]
        static extern void glGetIntegerv(int pname, out int data);

        [DllImport("libGLESv3.so", EntryPoint = "glInvalidateFramebuffer")]
        static extern void glInvalidateFramebuffer(int target, int numAttachments, int[] attachments);

        [DllImport("libGLESv3.so", EntryPoint = "glGetError")]
        static extern int glGetError();

        [DllImport("libGLESv3.so", EntryPoint = "glGetString")]
        static extern IntPtr glGetString(int name);

        [DllImport("libGLESv3.so", EntryPoint = "glGetStringi")]
        static extern IntPtr glGetStringi(int name, uint index);

        public static void InvalidateCurrentDepthStencil(bool depthOnly = false)
        {
            if (_disabled) return;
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
                    Trace.TraceInformation(msg);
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

        public static void ProbeAndLogGlCapabilities()
        {
            if (_probedCapabilities) return;
            _probedCapabilities = true;
            try
            {
                var renderer = MarshalPtrToString(glGetString(GL_RENDERER));
                var version = MarshalPtrToString(glGetString(GL_VERSION));

                bool hasAstc = false;
                bool hasFbFetch = false;
                bool hasPartialUpdate = false;

                glGetIntegerv(GL_NUM_EXTENSIONS, out int numExtensions);
                for (var i = 0u; i < (uint)numExtensions; i++)
                {
                    var ext = MarshalPtrToString(glGetStringi(GL_EXTENSIONS, i));
                    if (ext == null) continue;
                    switch (ext)
                    {
                        case "GL_EXT_texture_compression_astc":
                        case "GL_KHR_texture_compression_astc_hdr":
                        case "GL_KHR_texture_compression_astc_ldr":
                            hasAstc = true;
                            break;
                        case "GL_EXT_shader_framebuffer_fetch":
                        case "GL_EXT_shader_framebuffer_fetch_non_coherent":
                        case "GL_ARM_shader_framebuffer_fetch_depth_stencil":
                            hasFbFetch = true;
                            break;
                        case "GL_EXT_partial_update":
                        case "GL_EXT_partial_update_control":
                            hasPartialUpdate = true;
                            break;
                    }
                }

                AndroidTelemetry.SetGlInfo(renderer, version, hasAstc, hasFbFetch, hasPartialUpdate);

                var msg = string.Format("Android GLES3 probe: renderer={0} version={1} ASTC={2} FBFetch={3} PartialUpdate={4}", renderer, version, hasAstc, hasFbFetch, hasPartialUpdate);
                Trace.TraceInformation(msg);
                Console.WriteLine(msg);
            }
            catch (Exception ex)
            {
                var msg = string.Format("Android GLES3 probe failed: {0}", ex.Message);
                Trace.TraceWarning(msg);
                Console.WriteLine(msg);
            }
        }

        private static string MarshalPtrToString(IntPtr ptr)
        {
            if (ptr == IntPtr.Zero) return null;
            return Marshal.PtrToStringAnsi(ptr);
        }
    }
}
#endif
