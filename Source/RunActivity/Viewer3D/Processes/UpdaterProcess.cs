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

using Orts.Processes;
using ORTS.Common;
using System;
using System.Diagnostics;
using System.Threading;

namespace Orts.Viewer3D.Processes
{
    public class UpdaterProcess
    {
        public readonly Profiler Profiler = new Profiler("Updater");
        readonly ProcessState State = new ProcessState("Updater");
        readonly Game Game;
        readonly Thread Thread;
        readonly WatchdogToken WatchdogToken;

        public UpdaterProcess(Game game)
        {
            Game = game;
            Thread = new Thread(UpdaterThread);
            WatchdogToken = new WatchdogToken(Thread);
        }

        public void Start()
        {
            Game.WatchdogProcess.Register(WatchdogToken);
            Thread.Start();
        }

        public void Stop()
        {
            Game.WatchdogProcess.Unregister(WatchdogToken);
            State.SignalTerminate();
        }

        public void WaitTillFinished()
        {
            State.WaitTillFinished();
        }

        /// <summary>Waits up to the given timeout for the current update to complete; true if it did.</summary>
        public bool WaitTillFinished(int millisecondsTimeout)
        {
            return State.WaitTillFinished(millisecondsTimeout);
        }

        [ThreadName("Updater")]
        void UpdaterThread()
        {
            Profiler.SetThread();
            Game.SetThreadLanguage();

            while (true)
            {
                // Wait for a new Update() command
                State.WaitTillStarted();
                if (State.Terminated)
                    break;
                try
                {
                    if (!DoUpdate())
                        return;
                }
                finally
                {
                    // Signal finished so RenderProcess can start drawing
                    State.SignalFinish();
                }
            }
        }

        RenderFrame CurrentFrame;
        double TotalRealSeconds;

#if ANDROID
        // Cap Android gameplay simulation updates to 30 Hz to reduce per-frame CPU work
        // on mid/low-end Mali GPUs (e.g. Dimensity 7300). Non-gameplay states (menus,
        // loading) keep running full-rate. Elapsed sim time is never dropped: skipped
        // intervals accumulate into the next due update's elapsed time.
        const double UpdateIntervalSeconds = 1.0 / 30.0;
        double nextUpdateRealSeconds;

        // True when the most recent DoUpdate actually ran simulation work. RenderProcess
        // uses this to decide whether to swap frames (and thus re-draw) or reuse the last
        // frame. Set on the updater thread, read on the render thread after WaitTillFinished.
        public bool LastUpdateRan { get; private set; }

        // Decided in StartUpdate (render thread), consumed in DoUpdate (updater thread).
        // Synchronized via ProcessState start/finish events, so no volatile needed.
        bool updateDue;
#endif

        [CallOnThread("Render")]
        internal void StartUpdate(RenderFrame frame, double totalRealSeconds)
        {
            Debug.Assert(State.Finished);
            CurrentFrame = frame;
            TotalRealSeconds = totalRealSeconds;
#if ANDROID
            // Gameplay states are gated to 30 Hz; menus/loading stay full-rate.
            updateDue = !(Game.State is GameStateViewer3D) || totalRealSeconds >= nextUpdateRealSeconds;
            if (updateDue && Game.State is GameStateViewer3D)
                nextUpdateRealSeconds = totalRealSeconds + UpdateIntervalSeconds;
#endif
            State.SignalStart();
        }

        [ThreadName("Updater")]
        bool DoUpdate()
        {
#if ANDROID
            LastUpdateRan = updateDue;
            if (!updateDue)
            {
                // Skip sim work this frame but still unblock the render thread so it can
                // re-draw the last frame. Elapsed time accumulates into the next due update.
                return true;
            }
#endif
            if (Debugger.IsAttached)
            {
                Update();
            }
            else
            {
                try
                {
                    Update();
                }
                catch (Exception error)
                {
                    // Unblock anyone waiting for us, report error and die.
                    State.SignalTerminate();
                    Game.ProcessReportError(error);
                    return false;
                }
            }
            return true;
        }

        [CallOnThread("Updater")]
        public void Update()
        {
            Profiler.Start();
            try
            {
                WatchdogToken.Ping();
                CurrentFrame.Clear();
                if (Game.State != null)
                {
#if ANDROID
                    var updStart = Stopwatch.GetTimestamp();
#endif
                    Game.State.Update(CurrentFrame, TotalRealSeconds);
                    CurrentFrame.Sort();
#if ANDROID
                    AndroidTelemetry.SetUpdaterTicks(Stopwatch.GetTimestamp() - updStart);
#endif
                }
            }
            finally
            {
                Profiler.Stop();
            }
        }
    }
}
