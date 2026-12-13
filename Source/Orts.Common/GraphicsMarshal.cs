using System;
using System.Reflection;

namespace ORTS.Common
{
    /// <summary>
    /// Marshals GPU resource creation and disposal onto MonoGame's render (UI) thread.
    /// MonoGame Android/DesktopGL tracks active resources in a non-thread-safe HashSet&lt;WeakReference&gt;
    /// inside GraphicsDevice; creating or disposing textures/buffers directly from LoaderThread or
    /// the GC finalizer corrupts that HashSet and throws IndexOutOfRangeException.
    /// </summary>
    public static class GraphicsMarshal
    {
#if !WINDOWS
        static readonly Action<Action> BlockOnUIThreadDelegate;
        static readonly Action RunDelegate;
        static volatile int _renderThreadId = -1;

        static GraphicsMarshal()
        {
            try
            {
                var monoGameAssembly = typeof(Microsoft.Xna.Framework.Game).Assembly;
                var threadingType = monoGameAssembly.GetType("Microsoft.Xna.Framework.Threading");
                var method = threadingType?.GetMethod("BlockOnUIThread",
                    BindingFlags.NonPublic | BindingFlags.Static, null, new[] { typeof(Action) }, null);
                if (method != null)
                    BlockOnUIThreadDelegate = (Action<Action>)Delegate.CreateDelegate(typeof(Action<Action>), method);

                var runMethod = threadingType?.GetMethod("Run",
                    BindingFlags.NonPublic | BindingFlags.Static, null, Type.EmptyTypes, null);
                if (runMethod != null)
                    RunDelegate = (Action)Delegate.CreateDelegate(typeof(Action), runMethod);
            }
            catch
            {
                BlockOnUIThreadDelegate = null;
                RunDelegate = null;
            }
        }
#endif

        public static void MarkRenderThread()
        {
#if !WINDOWS
            _renderThreadId = Environment.CurrentManagedThreadId;
#endif
        }

        public static bool IsRenderThread
        {
            get
            {
#if WINDOWS
                return true;
#else
                int id = _renderThreadId;
                return id != -1 && Environment.CurrentManagedThreadId == id;
#endif
            }
        }

        public static void PumpUIThread()
        {
#if !WINDOWS
            RunDelegate?.Invoke();
#endif
        }

        public static void Run(Action action)
        {
            if (action == null) return;
#if WINDOWS
            action();
#else
            if (IsRenderThread || BlockOnUIThreadDelegate == null)
                action();
            else
                BlockOnUIThreadDelegate(action);
#endif
        }

        public static T Run<T>(Func<T> func)
        {
#if WINDOWS
            return func();
#else
            if (IsRenderThread || BlockOnUIThreadDelegate == null)
                return func();

            T result = default;
            BlockOnUIThreadDelegate(() => result = func());
            return result;
#endif
        }
    }
}
