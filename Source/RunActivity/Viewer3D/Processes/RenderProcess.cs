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

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Orts.Processes;
using ORTS.Common;
using System;
using System.Diagnostics;
using static ORTS.Settings.UserSettings;

namespace Orts.Viewer3D.Processes
{
    [CallOnThread("Render")]
    public class RenderProcess
    {
        public const int ShadowMapCountMaximum = 4;

        public static float AndroidRenderScale { get; set; } = 0.75f;
        public static int AndroidUpscaleMode { get; set; } = 2;
        public static float AndroidFsrSharpness { get; set; } = 0.75f;
        public static Action<long, long, float, float> AndroidFrameHook;
        public static Func<int> AndroidGetNativeTid;
        public static int AndroidLoaderUploadBudgetMs { get; set; } = 3;
        public static bool AndroidThrottleFarShadows { get; set; }
        public static bool ExperimentalGlOptimizations { get; set; }
        public static Action<bool> AndroidGameLoadingHook;
        public static float AndroidLastUpdateWaitMs { get; private set; }
        // Split of AndroidLastUpdateWaitMs: time blocked waiting for the Updater thread vs time
        // spent pumping LoaderProcess GL uploads. Lets the log tell a slow-updater stall from a
        // loader-upload bottleneck (they need opposite fixes).
        public static float AndroidUpdaterWaitMs { get; private set; }
        public static float AndroidLoaderPumpMs { get; private set; }
        bool _lastAndroidLoadingState = true;
        const long MaximumAndroidFrameCadenceNs = 250_000_000;
        long _androidDrawStartTicks;
        long _lastRenderFrameTicks;
        long _lastSlowFrameLogTicks;

        public Point DisplaySize { get; private set; }
        public GraphicsDevice GraphicsDevice { get { return Game.GraphicsDevice; } }
        public bool IsActive { get { return Game.IsActive; } }
        public Viewer Viewer { get { return Game.State is GameStateViewer3D ? (Game.State as GameStateViewer3D).Viewer : null; } }

        public Profiler Profiler { get; private set; }

        readonly Game Game;
        readonly Point GameWindowSize;
        readonly WatchdogToken WatchdogToken;

        public GraphicsDeviceManager GraphicsDeviceManager { get; private set; }

        RenderFrame CurrentFrame;   // a frame contains a list of primitives to draw at a specified time
        RenderFrame NextFrame;      // we prepare the next frame in the background while the current one is rendering,

        public bool IsMouseVisible { get; set; }  // handles cross thread issues by signalling RenderProcess of a change
        public MouseCursor ActualCursor = MouseCursor.Arrow;

        // Diagnostic information
        public SmoothedData FrameRate { get; private set; }
        public SmoothedDataWithPercentiles FrameTime { get; private set; }
        public int[] PrimitiveCount { get; private set; }
        public int[] PrimitivePerFrame { get; private set; }
        public int[] ShadowPrimitiveCount { get; private set; }
        public int[] ShadowPrimitivePerFrame { get; private set; }
        // Number of submitted render items, not GPU draw calls or triangle count.
        public int SubmittedPrimitiveCount { get; private set; }

        // Dynamic shadow map setup.
        public static int ShadowMapCount = -1; // number of shadow maps
        public static int[] ShadowMapDistance; // distance of shadow map center from camera
        public static int[] ShadowMapDiameter; // diameter of shadow map
        public static float[] ShadowMapLimit; // diameter of shadow map far edge from camera
        public bool isFullScreen { get; set; }

        internal RenderProcess(Game game)
        {
            Game = game;

            WatchdogToken = new WatchdogToken(System.Threading.Thread.CurrentThread);
            GraphicsMarshal.MarkRenderThread();

            Profiler = new Profiler("Render");
            Profiler.SetThread();
            Game.SetThreadLanguage();

            Game.Window.Title = "Open Rails";
            GraphicsDeviceManager = new GraphicsDeviceManager(game);

            var windowSizeParts = Game.Settings.WindowSize.Split(new[] { 'x' }, 2);
            GameWindowSize = new Point(Convert.ToInt32(windowSizeParts[0]), Convert.ToInt32(windowSizeParts[1]));

            FrameRate = new SmoothedData();
            FrameTime = new SmoothedDataWithPercentiles();
            PrimitiveCount = new int[(int)RenderPrimitiveSequence.Sentinel];
            PrimitivePerFrame = new int[(int)RenderPrimitiveSequence.Sentinel];

#if MAC || ANDROID
            // is marshalled onto the render thread via Threading.BlockOnUIThread and only serviced once per
            // frame by SdlGamePlatform's Threading.Run(). Throttling the render loop to 10FPS during loading
            // (as the Windows build does) therefore throttles world loading to ~10 GPU ops/sec, making it take
            // many minutes. Run uncapped so the loader's GPU work is serviced as fast as possible.
            Game.IsFixedTimeStep = false;
            Game.InactiveSleepTime = TimeSpan.Zero;
#else
            // Run the game initially at 10FPS fixed-time-step. Do not change this! It affects the loading performance.
            Game.IsFixedTimeStep = true;
            Game.TargetElapsedTime = TimeSpan.FromMilliseconds(100);
            Game.InactiveSleepTime = TimeSpan.FromMilliseconds(100);
#endif

            // Set up the rest of the graphics according to the settings.
            GraphicsDeviceManager.SynchronizeWithVerticalRetrace = Game.Settings.VerticalSync;
            GraphicsDeviceManager.PreferredBackBufferFormat = SurfaceFormat.Color;
            GraphicsDeviceManager.PreferredDepthStencilFormat = DepthFormat.Depth24Stencil8;
            GraphicsDeviceManager.IsFullScreen = Game.Settings.FullScreen;
            GraphicsDeviceManager.PreferMultiSampling = (AntiAliasingMethod)Game.Settings.AntiAliasing != AntiAliasingMethod.None;
            GraphicsDeviceManager.HardwareModeSwitch = false; // for fast full-screen Alt-Tab switching
            GraphicsDeviceManager.PreparingDeviceSettings += new EventHandler<PreparingDeviceSettingsEventArgs>(GDM_PreparingDeviceSettings);

            UserInput.Initialize(game);
        }

        void GDM_PreparingDeviceSettings(object sender, PreparingDeviceSettingsEventArgs e)
        {
            // This enables NVIDIA PerfHud to be run on Open Rails.
            foreach (var adapter in GraphicsAdapter.Adapters)
            {
                if (adapter.Description.Contains("PerfHUD"))
                {
                    e.GraphicsDeviceInformation.Adapter = adapter;
                    GraphicsAdapter.UseReferenceDevice = true;
                    break;
                }
            }

            e.GraphicsDeviceInformation.GraphicsProfile = e.GraphicsDeviceInformation.Adapter.IsProfileSupported(GraphicsProfile.HiDef) ? GraphicsProfile.HiDef : GraphicsProfile.Reach;

            var pp = e.GraphicsDeviceInformation.PresentationParameters;
            switch ((AntiAliasingMethod)Game.Settings.AntiAliasing)
            {
                case AntiAliasingMethod.None:
                default:
                    break;
                case AntiAliasingMethod.MSAA2x:
                    pp.MultiSampleCount = 2;
                    break;
                case AntiAliasingMethod.MSAA4x:
                    pp.MultiSampleCount = 4;
                    break;
                case AntiAliasingMethod.MSAA8x:
                    pp.MultiSampleCount = 8;
                    break;
                case AntiAliasingMethod.MSAA16x:
                    pp.MultiSampleCount = 16;
                    break;
                case AntiAliasingMethod.MSAA32x:
                    pp.MultiSampleCount = 32;
                    break;
            }

            isFullScreen = pp.IsFullScreen;
            if (pp.IsFullScreen)
            {
                var displayMode = e.GraphicsDeviceInformation.Adapter.CurrentDisplayMode;
#if ANDROID

                if (AndroidUpscaleMode > 0)
                {
                    pp.BackBufferWidth = displayMode.Width;
                    pp.BackBufferHeight = displayMode.Height;
                }
                else
                {
                    pp.BackBufferWidth = Math.Max(640, (int)Math.Round(displayMode.Width * Math.Clamp(AndroidRenderScale, 0.4f, 1.0f)));
                    pp.BackBufferHeight = Math.Max(360, (int)Math.Round(displayMode.Height * Math.Clamp(AndroidRenderScale, 0.4f, 1.0f)));
                }
#else
                pp.BackBufferWidth = displayMode.Width;
                pp.BackBufferHeight = displayMode.Height;
#endif
            }
            else
            {
                pp.BackBufferWidth = GameWindowSize.X;
                pp.BackBufferHeight = GameWindowSize.Y;
            }
        }

        internal void Start()
        {
            Game.WatchdogProcess.Register(WatchdogToken);

            DisplaySize = new Point(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);

            // Validate that the DirectX feature level is one we understand
            if (!Enum.IsDefined(typeof(DirectXFeature), "Level" + Game.Settings.DirectXFeatureLevel))
                Game.Settings.DirectXFeatureLevel = "";

            if (Game.Settings.DirectXFeatureLevel == "")
            {
                // Choose default feature level based on profile
                if (GraphicsDevice.GraphicsProfile == GraphicsProfile.HiDef)
                    Game.Settings.DirectXFeatureLevel = "10_0";
                else
                    Game.Settings.DirectXFeatureLevel = "9_1";
            }

            if (Game.Settings.ShadowMapDistance == 0)
                Game.Settings.ShadowMapDistance = Game.Settings.ViewingDistance / 2;

            ShadowMapCount = Game.Settings.ShadowMapCount;
            if (!Game.Settings.DynamicShadows)
                ShadowMapCount = 0;
            else if ((ShadowMapCount > 1) && !Game.Settings.IsDirectXFeatureLevelIncluded(DirectXFeature.Level9_3))
                ShadowMapCount = 1;
            else if (ShadowMapCount < 0)
                ShadowMapCount = 0;
            else if (ShadowMapCount > ShadowMapCountMaximum)
                ShadowMapCount = ShadowMapCountMaximum;
            if (ShadowMapCount < 1)
                Game.Settings.DynamicShadows = false;

            ShadowMapDistance = new int[ShadowMapCount];
            ShadowMapDiameter = new int[ShadowMapCount];
            ShadowMapLimit = new float[ShadowMapCount];

            ShadowPrimitiveCount = new int[ShadowMapCount];
            ShadowPrimitivePerFrame = new int[ShadowMapCount];

            InitializeShadowMapLocations();

            CurrentFrame = new RenderFrame(Game);
            NextFrame = new RenderFrame(Game);
            // Leave at 0 so the first rendered EndDraw only reports work duration;
            // cadence sampling starts from the second rendered frame.
            _lastRenderFrameTicks = 0;
        }

        void InitializeShadowMapLocations()
        {
            var ratio = (float)DisplaySize.X / DisplaySize.Y;
            var fov = MathHelper.ToRadians(Game.Settings.ViewingFOV);
            var n = (float)0.5;
            var f = (float)Game.Settings.ShadowMapDistance;
            if (f == 0)
                f = Game.Settings.ViewingDistance / 2;

            var m = (float)ShadowMapCount;
            var LastC = n;
            for (var shadowMapIndex = 0; shadowMapIndex < ShadowMapCount; shadowMapIndex++)
            {
                //     Clog  = split distance i using logarithmic splitting
                //         i
                // Cuniform  = split distance i using uniform splitting
                //         i
                //         n = near view plane
                //         f = far view plane
                //         m = number of splits
                //
                //                   i/m
                //     Clog  = n(f/n)
                //         i
                // Cuniform  = n+(f-n)i/m
                //         i

                // Calculate the two Cs and average them to get a good balance.
                var i = (float)(shadowMapIndex + 1);
                var Clog = n * (float)Math.Pow(f / n, i / m);
                var Cuniform = n + (f - n) * i / m;
                var C = (3 * Clog + Cuniform) / 4;

                // This shadow map goes from LastC to C; calculate the correct center and diameter for the sphere from the view frustum.
                var height1 = (float)Math.Tan(fov / 2) * LastC;
                var height2 = (float)Math.Tan(fov / 2) * C;
                var width1 = height1 * ratio;
                var width2 = height2 * ratio;
                var corner1 = new Vector3(height1, width1, LastC);
                var corner2 = new Vector3(height2, width2, C);
                var cornerCenter = (corner1 + corner2) / 2;
                var length = cornerCenter.Length();
                cornerCenter.Normalize();
                var center = length / Vector3.Dot(cornerCenter, Vector3.UnitZ);
                var diameter = 2 * (float)Math.Sqrt(height2 * height2 + width2 * width2 + (C - center) * (C - center));

                ShadowMapDistance[shadowMapIndex] = (int)center;
                ShadowMapDiameter[shadowMapIndex] = (int)diameter;
                ShadowMapLimit[shadowMapIndex] = C;
                LastC = C;
            }
        }

        internal void Update(GameTime gameTime)
        {
            GraphicsMarshal.MarkRenderThread();
            if (IsMouseVisible != Game.IsMouseVisible)
                Game.IsMouseVisible = IsMouseVisible;

            // Restrict `ActualCursor` to the main window so that it won't affect other popup
            // windows, such as the Dispatch window. This prevents cursor flickering.
            if (Game.IsActive)
            {
                Mouse.SetCursor(ActualCursor);
            }

            if (ToggleFullScreenRequested)
            {
                GraphicsDeviceManager.ToggleFullScreen();
                ToggleFullScreenRequested = false;
                Viewer.DefaultViewport = GraphicsDevice.Viewport;
            }

            if (gameTime.TotalGameTime.TotalSeconds > 0.001)
            {
#if MAC || ANDROID
                // On DesktopGL the Updater thread creates GPU resources (materials, shadow map, etc.) via
                // MonoGame's BlockOnUIThread, which blocks until the render (UI) thread services the queued
                // GL work. If we simply blocked in WaitTillFinished the render thread would never service it,
                // deadlocking. Instead, wait for the Updater in short slices, servicing the UI-thread action
                // queue between waits. (Must wait on the finish event, not poll the Finished flag: the flag is
                // set before the start event is reset in SignalFinish, so polling races with our SignalStart
                // and can wipe the start signal, leaving the updater asleep and this loop spinning forever.)
#if ANDROID
                long updWaitStart = Stopwatch.GetTimestamp();
#endif
                while (!Game.UpdaterProcess.WaitTillFinished(4))
                    Orts.Viewer3D.UIThreadMarshal.PumpUIThread();
                Orts.Viewer3D.UIThreadMarshal.PumpUIThread();
#if ANDROID
                long updWaitEnd = Stopwatch.GetTimestamp();
#endif

                // While LoaderProcess is active (especially during initial route load or tile streaming),
                // pump queued GL resource creations multiple times per frame so LoaderProcess isn't bottlenecked
                // to 1 GPU object per 24ms frame.
                if (!Game.LoaderProcess.Finished)
                {
                    int budgetMs = Game.State is GameStateViewer3D ? Math.Clamp(AndroidLoaderUploadBudgetMs, 1, 6) : 12;
                    long deadline = Stopwatch.GetTimestamp() + (Stopwatch.Frequency * budgetMs / 1000);
                    while (!Game.LoaderProcess.Finished && Stopwatch.GetTimestamp() < deadline)
                    {
                        Orts.Viewer3D.UIThreadMarshal.PumpUIThread();
                        System.Threading.Thread.Sleep(0);
                    }
                }
#if ANDROID
                long updWaitTotalEnd = Stopwatch.GetTimestamp();
                AndroidUpdaterWaitMs = (updWaitEnd - updWaitStart) * (1000f / Stopwatch.Frequency);
                AndroidLoaderPumpMs = (updWaitTotalEnd - updWaitEnd) * (1000f / Stopwatch.Frequency);
                AndroidLastUpdateWaitMs = (updWaitTotalEnd - updWaitStart) * (1000f / Stopwatch.Frequency);
#endif
#else
                Game.UpdaterProcess.WaitTillFinished();
#endif

                // Must be done in XNA Game thread.
                UserInput.Update(Game);

                // Swap frames and start the next update (non-threaded updater does the whole update).
#if ANDROID

                // Only swap frames when the updater actually ran sim work. On skipped 30 Hz
                // frames, re-draw the last valid frame; either way, hand NextFrame to the
                // updater so it becomes the next scratch frame.
                if (Game.UpdaterProcess.LastUpdateRan)
                    SwapFrames(ref CurrentFrame, ref NextFrame);
                Game.UpdaterProcess.StartUpdate(NextFrame, gameTime.TotalGameTime.TotalSeconds);
#else
                SwapFrames(ref CurrentFrame, ref NextFrame);
                Game.UpdaterProcess.StartUpdate(NextFrame, gameTime.TotalGameTime.TotalSeconds);
#endif
            }
        }

        internal void BeginDraw()
        {
            GraphicsMarshal.MarkRenderThread();
            if (Game.State == null)
                return;

            _androidDrawStartTicks = Stopwatch.GetTimestamp();
            Profiler.Start();
            WatchdogToken.Ping();

            // Sort-of hack to allow the NVIDIA PerfHud to display correctly.
            GraphicsDevice.DepthStencilState = DepthStencilState.Default;

            CurrentFrame.IsScreenChanged = (DisplaySize.X != GraphicsDevice.Viewport.Width) || (DisplaySize.Y != GraphicsDevice.Viewport.Height);
            if (CurrentFrame.IsScreenChanged)
            {
                DisplaySize = new Point(GraphicsDevice.Viewport.Width, GraphicsDevice.Viewport.Height);
                InitializeShadowMapLocations();
            }

            Game.State.BeginRender(CurrentFrame);
        }

        [ThreadName("Render")]
        internal void Draw()
        {
            if (Debugger.IsAttached)
            {
                CurrentFrame.Draw(Game.GraphicsDevice);
            }
            else
            {
                try
                {
                    CurrentFrame.Draw(Game.GraphicsDevice);
                }
                catch (Exception error)
                {
                    Game.ProcessReportError(error);
                }
            }
        }

        internal void EndDraw()
        {
            if (Game.State == null)
                return;

            Game.State.EndRender(CurrentFrame);

            int submittedPrimitiveCount = 0;
            for (var i = 0; i < (int)RenderPrimitiveSequence.Sentinel; i++)
            {
                PrimitivePerFrame[i] = PrimitiveCount[i];
                submittedPrimitiveCount += PrimitivePerFrame[i];
                PrimitiveCount[i] = 0;
            }
            SubmittedPrimitiveCount = submittedPrimitiveCount;
            for (var shadowMapIndex = 0; shadowMapIndex < ShadowMapCount; shadowMapIndex++)
            {
                ShadowPrimitivePerFrame[shadowMapIndex] = ShadowPrimitiveCount[shadowMapIndex];
                ShadowPrimitiveCount[shadowMapIndex] = 0;
            }

            // Sort-of hack to allow the NVIDIA PerfHud to display correctly.
            GraphicsDevice.DepthStencilState = DepthStencilState.None;

            Profiler.Stop();


#if ANDROID
            AndroidGlHelpers.InvalidateCurrentDepthStencil(depthOnly: false);
            Orts.Viewer3D.UIThreadMarshal.PumpUIThread();
            var hook = AndroidFrameHook;
            long nowTicks = Stopwatch.GetTimestamp();
            long drawWorkNs = 0;
            if (_androidDrawStartTicks != 0)
            {
                // CPU work spent between BeginDraw and EndDraw. This is what ADPF
                // should see; present wait and updater idling are excluded.
                long workTicks = nowTicks - _androidDrawStartTicks;
                drawWorkNs = (long)(workTicks * (1_000_000_000.0 / Stopwatch.Frequency));
            }

            // Cadence between successive rendered EndDraw calls. When the updater
            // skips a 30 Hz frame the previous frame is re-drawn, so every rendered
            // frame gets a timestamp and skipped updates still keep the cadence real.
            long renderCadenceNs = 0;
            if (_lastRenderFrameTicks != 0)
            {
                long cadenceTicks = nowTicks - _lastRenderFrameTicks;
                renderCadenceNs = (long)(cadenceTicks * (1_000_000_000.0 / Stopwatch.Frequency));
            }
            _lastRenderFrameTicks = nowTicks;

            // Diagnostic: surface every >150ms frame (the old Stutter line only knows cadences
            // <=250ms and is throttled to 750ms, while the PerfDiag max filter hides >250ms).
            if (Game.State is GameStateViewer3D gsvSlow && renderCadenceNs > 150_000_000L
                && nowTicks - _lastSlowFrameLogTicks >= Stopwatch.Frequency)
            {
                _lastSlowFrameLogTicks = nowTicks;
                Console.WriteLine($"SlowFrame: cadence={renderCadenceNs / 1_000_000.0:F1}ms draw={drawWorkNs / 1_000_000.0:F1}ms wait={AndroidLastUpdateWaitMs:F1}ms (upd={AndroidUpdaterWaitMs:F1} ldr={AndroidLoaderPumpMs:F1}) loaderActive={!Game.LoaderProcess.Finished} paused={gsvSlow.Viewer.Simulator.Paused}");
            }

            if (hook != null)
            {
                bool isLoading = Game.State is not GameStateViewer3D || !Game.LoaderProcess.Finished;
                if (isLoading != _lastAndroidLoadingState)
                {
                    _lastAndroidLoadingState = isLoading;
                    AndroidGameLoadingHook?.Invoke(isLoading);
                }

                // Keep the FPS / ms telemetry pill live even during tile streaming or >250ms spikes
                // (clamped to 1s so pauses/app-switches never corrupt the average).
                bool validSample = Game.State is GameStateViewer3D
                    && Game.IsActive
                    && !(Game.State as GameStateViewer3D).Viewer.Simulator.Paused
                    && renderCadenceNs > 0
                    && renderCadenceNs <= 1_000_000_000L;
                if (validSample)
                {
                    float frameTimeS = renderCadenceNs / 1_000_000_000f;
                    FrameRate.Update(frameTimeS, 1f / frameTimeS);
                    FrameTime.Update(frameTimeS, frameTimeS);
                }
                hook(renderCadenceNs, drawWorkNs, FrameRate.SmoothedValue, FrameTime.SmoothedValue * 1000f);
            }
#endif
        }

        internal void Stop()
        {
            Game.WatchdogProcess.Unregister(WatchdogToken);

#if WINDOWS
            // these run in the Renderer thread, and thus cannot be disposed in GameStateViewer3D
            if (Program.MapForm != null)
                Program.MapForm.Dispose();
            if (Program.SoundDebugForm != null)
                Program.SoundDebugForm.Dispose();
#endif
        }

        static void SwapFrames(ref RenderFrame frame1, ref RenderFrame frame2)
        {
            RenderFrame temp = frame1;
            frame1 = frame2;
            frame2 = temp;
        }

        bool ToggleFullScreenRequested;
        [CallOnThread("Updater")]
        public void ToggleFullScreen()
        {
            ToggleFullScreenRequested = true;
        }

        [CallOnThread("Render")]
        [CallOnThread("Updater")]
        public void ComputeFPS(float elapsedRealTime)
        {
            if (elapsedRealTime < 0.001)
                return;

            FrameRate.Update(elapsedRealTime, 1f / elapsedRealTime);
            FrameTime.Update(elapsedRealTime, elapsedRealTime);
        }
    }
}
