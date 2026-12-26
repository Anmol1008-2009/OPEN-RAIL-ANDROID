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

        static readonly int[] DefaultDepthStencil = { GL_DEPTH, GL_STENCIL };
        static readonly int[] DefaultDepthOnly = { GL_DEPTH };
        static readonly int[] FboDepthStencil = { GL_DEPTH_ATTACHMENT, GL_STENCIL_ATTACHMENT };
        static readonly int[] FboDepthOnly = { GL_DEPTH_ATTACHMENT };

        static bool _disabled;
        static bool _loggedFboZero;
        static bool _loggedOffscreen;

        [DllImport("libGLESv3.so", EntryPoint = "glGetIntegerv")]
        static extern void glGetIntegerv(int pname, out int data);

        [DllImport("libGLESv3.so", EntryPoint = "glInvalidateFramebuffer")]
        static extern void glInvalidateFramebuffer(int target, int numAttachments, int[] attachments);

        [DllImport("libGLESv3.so", EntryPoint = "glGetError")]
        static extern int glGetError();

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

        static bool _divisorDisabled;
        static bool _loggedDivisorReset;

        [DllImport("libGLESv3.so", EntryPoint = "glVertexAttribDivisor")]
        static extern void glVertexAttribDivisor(int index, int divisor);

        /// <summary>
        /// opt/07 Task 3: GLES3 instancing state guard. After DrawInstancedPrimitives the
        /// per-instance attribute divisors (divisor=1) can persist in GL state; the instance
        /// declaration maps onto attribute slots 0-3, and a driver that keeps them would make
        /// subsequent non-instanced draws (3D scenery or 2D HUD SpriteBatch) reading those slots
        /// interpret per-vertex data as per-instance - collapsed/stretched geometry on Mali-G615
        /// or Adreno. Resets divisors on slots 0-7. MonoGame re-applies vertex bindings (and
        /// their divisors) on every SetVertexBuffers, so later instanced draws are unaffected.
        /// </summary>
        public static void ResetInstancedAttribDivisors()
        {
            if (_divisorDisabled) return;
            try
            {
                for (var slot = 0; slot <= 7; slot++)
                    glVertexAttribDivisor(slot, 0);

                if (!_loggedDivisorReset)
                {
                    _loggedDivisorReset = true;
                    var msg = "Android GLES3 glVertexAttribDivisor(0-7, 0) instancing guard active";
                    Trace.TraceInformation(msg);
                    Console.WriteLine(msg);
                }
            }
            catch (Exception ex)
            {
                _divisorDisabled = true;
                var msg = string.Format("Android instancing divisor guard disabled: {0}", ex.Message);
                Trace.TraceWarning(msg);
                Console.WriteLine(msg);
            }
        }
    }
}
#endif
