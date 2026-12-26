// opt/06 Task 3: Time-sliced GPU buffer creation.
//
// Merged batches (static 3D cab meshes now; per-tile scenery batches later) are
// CPU-merged on the Loader thread. Their VertexBuffer/IndexBuffer creation is
// queued here and drained by the render thread with a strict per-frame
// millisecond budget, so heavy buffer uploads never stall a frame - crossing
// tile boundaries (or loading a new loco cab) cannot hitch rendering.

using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace ORTS.Common
{
    public static class GpuBufferQueue
    {
        static readonly Queue<Action> Queue = new Queue<Action>();
        static readonly object Sync = new object();

        /// <summary>Strict per-frame budget (ms) for draining queued GPU buffer work.</summary>
        public const double FrameBudgetMs = 2.5;

        /// <summary>
        /// Queue GPU buffer creation/upload work to be run on the render thread.
        /// Thread-safe; call from the Loader/Updater threads.
        /// </summary>
        public static void Enqueue(Action work)
        {
            if (work == null)
                return;
            lock (Sync)
                Queue.Enqueue(work);
        }

        /// <summary>
        /// Drain queued GPU work, spending at most <see cref="FrameBudgetMs"/>.
        /// Must be called once per frame on the render thread.
        /// </summary>
        public static void Pump()
        {
            var stopwatch = Stopwatch.StartNew();
            while (stopwatch.Elapsed.TotalMilliseconds < FrameBudgetMs)
            {
                Action work = null;
                lock (Sync)
                {
                    if (Queue.Count > 0)
                        work = Queue.Dequeue();
                }
                if (work == null)
                    break;
                try
                {
                    work();
                }
                catch (Exception error)
                {
                    Trace.TraceError("GpuBufferQueue: queued GPU work failed: {0}", error.Message);
                }
            }
        }
    }
}
