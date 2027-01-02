using System;
using System.Collections.Generic;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Util;
using Android.Views;
using Microsoft.Xna.Framework;
using Orts.Formats.Msts;
using Orts.Viewer3D;
using Orts.Viewer3D.Popups;
using Orts.Viewer3D.Processes;
using ORTS.Common.Input;
using ORTS.Settings;

namespace Orts.Android;

[Activity(
    Name = "org.openrails.android.MainActivity",
    Label = "@string/app_name",
    MainLauncher = false,
    AlwaysRetainTaskState = false,
    LaunchMode = LaunchMode.Multiple,
    ScreenOrientation = ScreenOrientation.SensorLandscape,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.ScreenSize | ConfigChanges.UiMode
)]
public class MainActivity : AndroidGameActivity
{
    public static event Action<string>? ContentFolderPicked;
    public static event Action<bool>? AllFilesAccessResult;

    private Microsoft.Xna.Framework.Game? _game;
    private View? _view;
    private AndroidPerformanceManager? _perfManager;

    protected override void OnCreate(Bundle? bundle)
    {
        base.OnCreate(bundle);

        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
        RedirectConsoleToLogcat();
        Console.WriteLine("BuildStamp: v0.6.19-local (OPTIMIZE_SHAPES_ON_LOAD + DynTrack batching + 40fps helper + telemetry consent) 2027-01-02");
        Console.WriteLine($"FastHash: Crc32.Arm64 hardware={ORTS.Common.FastHash.IsHardwareAccelerated}");
        ORTS.Common.CrashLogger.Install();
        CrashlyticsHelper.Initialize(this, "v0.6.19-local");
        CrashlyticsHelper.Log($"MainActivity mode={Intent?.GetStringExtra("mode") ?? "phase1"}");
        try
        {
            string rName = Path.GetFileName(Intent?.GetStringExtra("routeDir") ?? "") ?? "";
            string cName = Path.GetFileName(Intent?.GetStringExtra("consistFile") ?? "") ?? "";
            int tMode = Intent?.GetIntExtra("textureMode", 2) ?? 2;
            int mTex = Intent?.GetIntExtra("maxTextureSize", 2048) ?? 2048;
            int uMode = Intent?.GetIntExtra("upscaleMode", 0) ?? 0;
            CrashlyticsHelper.SetGameTelemetry(rName, cName, tMode, mTex, uMode);
        }
        catch { }
        UserInput.ClearTouchCommands();
        AndroidContentExtractor.EnsureContentExtracted(this);

        // TS-02: load deduplication manifest for every saved content folder so shared
        // canonical files resolve cleanly even after an app restart.
        foreach (var folder in AndroidStorageHelper.GetSavedContentFolders(this))
        {
            string trainsDir = Path.Combine(folder, "TRAINS");
            if (Directory.Exists(trainsDir))
            {
                ORTS.Common.TrainsetDedupCache.LoadManifest(trainsDir);
                break;
            }
        }

        string mode = Intent?.GetStringExtra("mode") ?? "phase1";
        try
        {
            if (mode == "runactivity")
            {
                string launchAction = Intent?.GetStringExtra("launchAction") ?? "explorer";
                string activityPath = Intent?.GetStringExtra("activityPath") ?? string.Empty;
                string timetableFile = Intent?.GetStringExtra("timetableFile") ?? string.Empty;
                string timetableTrain = Intent?.GetStringExtra("timetableTrain") ?? string.Empty;
                string day = Intent?.GetStringExtra("day") ?? "0";
                string weatherFile = Intent?.GetStringExtra("weatherFile") ?? string.Empty;
                string savePath = Intent?.GetStringExtra("savePath") ?? string.Empty;
                string path = Intent?.GetStringExtra("path") ?? string.Empty;
                string consist = Intent?.GetStringExtra("consist") ?? string.Empty;
                string timeOfDay = Intent?.GetStringExtra("timeOfDay") ?? "12:00";
                string season = Intent?.GetStringExtra("season") ?? "1";
                string weather = Intent?.GetStringExtra("weather") ?? "0";
                int viewingDistance = Intent?.GetIntExtra("viewingDistance", 2000) ?? 2000;
                int viewingFov = Intent?.GetIntExtra("viewingFov", 45) ?? 45;
                int dayAmbientLight = Intent?.GetIntExtra("dayAmbientLight", 20) ?? 20;
                bool shadows = Intent?.GetBooleanExtra("shadows", false) ?? false;
                bool shadowAllShapes = Intent?.GetBooleanExtra("shadowAllShapes", false) ?? false;
                int shadowResolution = Intent?.GetIntExtra("shadowResolution", 1024) ?? 1024;
                bool distantMountains = Intent?.GetBooleanExtra("distantMountains", false) ?? false;
                bool particles = Intent?.GetBooleanExtra("particles", false) ?? false;
                int worldObjectDensity = Intent?.GetIntExtra("worldObjectDensity", 100) ?? 100;
                bool wireEnabled = Intent?.GetBooleanExtra("wireEnabled", true) ?? true;
                bool doubleWire = Intent?.GetBooleanExtra("doubleWire", false) ?? false;
                bool useMstsEnv = Intent?.GetBooleanExtra("useMstsEnv", false) ?? false;
                bool signalLightGlow = Intent?.GetBooleanExtra("signalLightGlow", false) ?? false;
                bool lodViewingExtension = Intent?.GetBooleanExtra("lodViewingExtension", true) ?? true;
                int soundVolume = Intent?.GetIntExtra("soundVolume", 100) ?? 100;
                int soundDetailLevel = Intent?.GetIntExtra("soundDetailLevel", 5) ?? 5;
                int extSoundPassThru = Intent?.GetIntExtra("extSoundPassThru", 30) ?? 30;
                bool advancedAdhesion = Intent?.GetBooleanExtra("advancedAdhesion", true) ?? true;
                int adhesionFactor = Intent?.GetIntExtra("adhesionFactor", 100) ?? 100;
                bool adhesionProportional = Intent?.GetBooleanExtra("adhesionProportional", false) ?? false;
                bool alerter = Intent?.GetBooleanExtra("alerter", false) ?? false;
                bool speedControl = Intent?.GetBooleanExtra("speedControl", true) ?? true;
                bool graduatedRelease = Intent?.GetBooleanExtra("graduatedRelease", false) ?? false;
                bool breakCouplers = Intent?.GetBooleanExtra("breakCouplers", false) ?? false;
                bool curveSpeedDependent = Intent?.GetBooleanExtra("curveSpeedDependent", false) ?? false;
                bool tunnelResistance = Intent?.GetBooleanExtra("tunnelResistance", false) ?? false;
                bool windResistance = Intent?.GetBooleanExtra("windResistance", false) ?? false;
                bool hotStart = Intent?.GetBooleanExtra("hotStart", true) ?? true;
                bool electricHotStart = Intent?.GetBooleanExtra("electricHotStart", true) ?? true;
                bool noDieselStart = Intent?.GetBooleanExtra("noDieselStart", false) ?? false;
                int carVibratingLevel = Intent?.GetIntExtra("carVibratingLevel", 0) ?? 0;
                int brakeChargingRate = Intent?.GetIntExtra("brakeChargingRate", 21) ?? 21;
                string pressureUnit = Intent?.GetStringExtra("pressureUnit") ?? "Automatic";
                bool autoSaveActive = Intent?.GetBooleanExtra("autoSaveActive", false) ?? false;
                bool suppressShapeWarnings = Intent?.GetBooleanExtra("suppressShapeWarnings", true) ?? true;
                bool dataLogger = Intent?.GetBooleanExtra("dataLogger", false) ?? false;
                bool simpleControls = Intent?.GetBooleanExtra("simpleControls", false) ?? false;
                int suppressConfirmations = Intent?.GetIntExtra("suppressConfirmations", 0) ?? 0;
                bool windowGlass = Intent?.GetBooleanExtra("windowGlass", true) ?? true;
                string units = Intent?.GetStringExtra("units") ?? "Player";
                float guiScale = Intent?.GetFloatExtra("guiScale", 1.6f) ?? 1.6f;
                float renderScale = Intent?.GetFloatExtra("renderScale", 0.75f) ?? 0.75f;
                int upscaleMode = Intent?.GetIntExtra("upscaleMode", 2) ?? 2;
                float fsrSharpness = Intent?.GetFloatExtra("fsrSharpness", 0.75f) ?? 0.75f;
                int maxAniso = Intent?.GetIntExtra("maxAnisotropy", 2) ?? 2;
                float mipBias = Intent?.GetFloatExtra("mipBias", 0.0f) ?? 0.0f;
                bool modelInstancing = Intent?.GetBooleanExtra("modelInstancing", true) ?? true;
                bool perfTuner = Intent?.GetBooleanExtra("performanceTuner", true) ?? true;
                int perfTarget = Intent?.GetIntExtra("performanceTarget", 30) ?? 30;
                int lodBias = Intent?.GetIntExtra("lodBias", -35) ?? -35;
                bool cullTrainDetails = Intent?.GetBooleanExtra("cullTrainDetails", true) ?? true;
                bool cullBogieDetails = Intent?.GetBooleanExtra("cullBogieDetails", false) ?? false;
                int texMode = Intent?.GetIntExtra("textureMode", (int)MobileTextureMode.Etc2Hardware) ?? (int)MobileTextureMode.Etc2Hardware;
                int maxTexSize = Intent?.GetIntExtra("maxTextureSize", 2048) ?? 2048;
                int texBudgetMb = Intent?.GetIntExtra("textureBudgetMb", 500) ?? 500;
                float forestDensity = Intent?.GetFloatExtra("forestDensity", 0.75f) ?? 0.75f;
                bool lock60Hz = Intent?.GetBooleanExtra("lock60Hz", true) ?? true;
                int shadowMapCount = Intent?.GetIntExtra("shadowMapCount", 2) ?? 2;
                int shadowMapDistance = Intent?.GetIntExtra("shadowMapDistance", 1500) ?? 1500;
                int particleLimit = Intent?.GetIntExtra("particleLimit", 60) ?? 60;
                bool aggressiveTrainCulling = Intent?.GetBooleanExtra("aggressiveTrainCulling", false) ?? false;
                bool expGlOpts = Intent?.GetBooleanExtra("experimentalGlOptimizations", false) ?? false;
                RenderProcess.ExperimentalGlOptimizations = expGlOpts;
                int trainCullDistance = Intent?.GetIntExtra("trainCullDistance", 75) ?? 75;
                bool disableWaterReflections = Intent?.GetBooleanExtra("disableWaterReflections", false) ?? false;
                bool simplifyShaderVariants = Intent?.GetBooleanExtra("simplifyShaderVariants", false) ?? false;
                int maxTrackLODs = Intent?.GetIntExtra("maxTrackLODs", 0) ?? 0;
                bool tightTrackCulling = Intent?.GetBooleanExtra("tightTrackCulling", false) ?? false;

                WindowTextManager.AndroidGuiScale = Math.Clamp(guiScale, 0.7f, 3.0f);
                RenderProcess.AndroidRenderScale = Math.Clamp(renderScale, 0.4f, 1.0f);
                RenderProcess.AndroidUpscaleMode = Math.Clamp(upscaleMode, 0, 3);
                RenderProcess.AndroidFsrSharpness = Math.Clamp(fsrSharpness, 0.0f, 1.0f);
                SceneryMaterial.AndroidMaxAnisotropy = Math.Clamp(maxAniso, 1, 16);
                SceneryMaterial.AndroidMipBias = Math.Clamp(mipBias, -1.0f, 2.0f);
                TrainDrawer.AndroidCullDistantTrainDetails = cullTrainDetails;
                TrainDrawer.AndroidCullDistantBogieDetails = cullBogieDetails;
                ForestPrimitive.AndroidForestDensity = Math.Clamp(forestDensity, 0.25f, 1.0f);
                ParticleEmitterViewer.AndroidParticlesEnabled = particles;
                long effectiveBudgetMb = Math.Clamp(texBudgetMb, 128, 2048);
                try
                {
                    if (GetSystemService(ActivityService) is global::Android.App.ActivityManager am)
                    {
                        var mi = new global::Android.App.ActivityManager.MemoryInfo();
                        am.GetMemoryInfo(mi);
                        long totalMb = mi.TotalMem / (1024L * 1024L);
                        long availMb = mi.AvailMem / (1024L * 1024L);
                        // Scale soft budget up to ~18% of device RAM (capped at 1536 MB) while preserving safe OS headroom.
                        long autoBudgetMb = Math.Clamp((long)(totalMb * 0.18), 512L, 1536L);
                        if (availMb > 1800 && autoBudgetMb > effectiveBudgetMb)
                            effectiveBudgetMb = autoBudgetMb;
                        Console.WriteLine($"MemoryBudget: total={totalMb}MB avail={availMb}MB user={texBudgetMb}MB effective={effectiveBudgetMb}MB lowMem={mi.LowMemory}");
                    }
                }
                catch (Exception mbEx)
                {
                    Console.WriteLine($"MemoryBudget probe failed: {mbEx.Message}");
                }
                SharedTextureManager.AndroidTextureBudgetBytes = effectiveBudgetMb * 1024L * 1024L;

                MobileTextureCache.TextureMode = Enum.IsDefined(typeof(MobileTextureMode), texMode)
                    ? (MobileTextureMode)texMode
                    : MobileTextureMode.FullRgba;
                MobileTextureCache.MaxTextureSize = Math.Clamp(maxTexSize, 256, 4096);
                MobileTextureCache.CacheDirectory = System.IO.Path.Combine(CacheDir?.AbsolutePath ?? ApplicationContext?.FilesDir?.AbsolutePath ?? "/data/local/tmp", "tex_cache");
                MobileTextureCache.ImmutableStorageProbeEnabled = Intent?.GetBooleanExtra("immutableTexProbe", false) ?? false;

                ParticleEmitterViewer.AndroidParticleLimit = Math.Clamp(particleLimit, 10, 500);
                TrainDrawer.AndroidAggressiveTrainCulling = aggressiveTrainCulling;
                TrainDrawer.AndroidTrainCullDistance = Math.Clamp(trainCullDistance, 25, 200);
                WaterPrimitive.AndroidDisableReflections = disableWaterReflections;
                SceneryMaterial.AndroidSimplifyVariants = simplifyShaderVariants;
                DynamicTrackViewer.AndroidMaxTrackLODs = maxTrackLODs > 0 ? maxTrackLODs : int.MaxValue;
                DynamicTrackViewer.AndroidTightTrackCulling = tightTrackCulling;

                if (lock60Hz)
                    AndroidPerformanceManager.TryLock60HzDisplay(this);

                _perfManager = new AndroidPerformanceManager(this, RenderProcess.AndroidRenderScale, lock60Hz ? 60 : Math.Max(30, perfTarget));
                RenderProcess.AndroidGetNativeTid = () => global::Android.OS.Process.MyTid();
                RenderProcess.AndroidGameLoadingHook = _perfManager.SetLoadingState;
                RenderProcess.AndroidFrameHook = _perfManager.OnRenderFrame;
                _perfManager.SetLoadingState(true);

                string[] args = launchAction switch
                {
                    "activity" when !string.IsNullOrEmpty(activityPath) => new[] { "-start", "-activity", activityPath },
                    "timetable" when !string.IsNullOrEmpty(timetableFile) && !string.IsNullOrEmpty(weatherFile) =>
                        new[] { "-start", "-timetable", timetableFile, timetableTrain, day, season, weather, weatherFile },
                    "timetable" when !string.IsNullOrEmpty(timetableFile) =>
                        new[] { "-start", "-timetable", timetableFile, timetableTrain, day, season, weather },
                    "exploreactivity" => new[] { "-start", "-exploreactivity", path, consist, timeOfDay, season, weather },
                    "resume" when !string.IsNullOrEmpty(savePath) => new[] { "-resume", savePath },
                    _ => new[] { "-start", "-explorer", path, consist, timeOfDay, season, weather }
                };

                var settings = new UserSettings(Array.Empty<string>())
                {
                    ViewingDistance = viewingDistance,
                    ViewingFOV = Math.Clamp(viewingFov, 20, 90),
                    DayAmbientLight = Math.Clamp(dayAmbientLight, 0, 40),
                    DynamicShadows = shadows,
                    ShadowAllShapes = shadowAllShapes,
                    ShadowMapCount = Math.Clamp(shadowMapCount, 0, 4),
                    ShadowMapDistance = Math.Clamp(shadowMapDistance, 200, 5000),
                    ShadowMapResolution = shadowResolution,
                    DistantMountains = distantMountains,
                    WorldObjectDensity = worldObjectDensity,
                    Wire = wireEnabled,
                    DoubleWire = doubleWire,
                    UseMSTSEnv = useMstsEnv,
                    SignalLightGlow = signalLightGlow,
                    LODViewingExtension = lodViewingExtension,
                    SoundVolumePercent = soundVolume,
                    SoundDetailLevel = Math.Clamp(soundDetailLevel, 0, 5),
                    ExternalSoundPassThruPercent = Math.Clamp(extSoundPassThru, 0, 100),
                    UseAdvancedAdhesion = advancedAdhesion,
                    AdhesionFactor = Math.Clamp(adhesionFactor, 10, 200),
                    AdhesionProportionalToWeather = adhesionProportional,
                    Alerter = alerter,
                    SpeedControl = speedControl,
                    GraduatedRelease = graduatedRelease,
                    BreakCouplers = breakCouplers,
                    CurveSpeedDependent = curveSpeedDependent,
                    TunnelResistanceDependent = tunnelResistance,
                    WindResistanceDependent = windResistance,
                    HotStart = hotStart,
                    ElectricHotStart = electricHotStart,
                    NoDieselEngineStart = noDieselStart,
                    CarVibratingLevel = Math.Clamp(carVibratingLevel, 0, 3),
                    BrakePipeChargingRate = Math.Clamp(brakeChargingRate, 1, 1000),
                    PressureUnit = pressureUnit,
                    AutoSaveActive = autoSaveActive,
                    SuppressShapeWarnings = suppressShapeWarnings,
                    DataLogger = dataLogger,
                    SimpleControlPhysics = simpleControls,
                    SuppressConfirmations = suppressConfirmations,
                    WindowGlass = windowGlass,
                    Units = units,
                    ModelInstancing = modelInstancing,
                    PerformanceTuner = perfTuner,
                    PerformanceTunerTarget = perfTarget,
                    LODBias = lodBias,
                    FullScreen = true
                };

                var orGame = new Orts.Viewer3D.Processes.Game(settings);
                orGame.AndroidGameExiting += () => RunOnUiThread(() => Finish());
                orGame.PushState(new GameStateRunActivity(args));
                _game = orGame;
                Log.Info("OpenRails", $"Launching RunActivity ({launchAction}): dist={viewingDistance}, fov={viewingFov}, fsr={upscaleMode}@{renderScale}, aniso={maxAniso}");
            }
            else
            {
                _game = new Phase1Game();
            }
        }
        catch (Exception ex)
        {
            Log.Error("OpenRails", $"Startup exception: {ex}");
            throw;
        }

        _view = _game.Services.GetService(typeof(View)) as View;
        if (_view != null)
        {
            if (mode == "runactivity")
            {
                Orts.Android.Ui.MpvThemeEngine.Init(this);
                Orts.Android.Ui.ControlLayoutPreferences.Load(this);
                float overlayScale = Intent?.GetFloatExtra("overlayScale", 1.0f) ?? 1.0f;
                int overlayOpacity = Intent?.GetIntExtra("overlayOpacity", 80) ?? 80;
                bool showTelemetry = Intent?.GetBooleanExtra("showTelemetry", true) ?? true;
                var container = new global::Android.Widget.FrameLayout(this);
                container.AddView(_view);
                container.AddView(new TouchControlsOverlay(this, overlayScale, overlayOpacity, showTelemetry ? _perfManager : null, _game as Orts.Viewer3D.Processes.Game));
                SetContentView(container);
            }
            else
            {
                SetContentView(_view);
            }
        }

        HideSystemUi();
        _game.Run();
    }

    protected override void OnPause()
    {
        _perfManager?.PauseSessions();
        base.OnPause();
    }

    public override void OnTrimMemory(global::Android.Content.TrimMemory level)
    {
        base.OnTrimMemory(level);
        if (level >= global::Android.Content.TrimMemory.RunningModerate)
        {
            long currentBytes = Orts.Viewer3D.SharedTextureManager.CurrentAndroidTextureBytes;
            long targetBytes = Math.Max(384L * 1024 * 1024, (long)(currentBytes * 0.75));
            if (targetBytes < Orts.Viewer3D.SharedTextureManager.AndroidTextureBudgetBytes)
            {
                Orts.Viewer3D.SharedTextureManager.AndroidTextureBudgetBytes = targetBytes;
                Console.WriteLine($"MemoryTrim: level={level} — soft texture budget tightened to {targetBytes / (1024 * 1024)}MB.");
            }
        }
        if (level >= global::Android.Content.TrimMemory.RunningLow)
        {
            Console.WriteLine($"MemoryTrim: level={level} — running optimized GC to avoid LMK kill.");
            GC.Collect(1, GCCollectionMode.Optimized, blocking: false);
        }
    }

    public override void OnLowMemory()
    {
        base.OnLowMemory();
        Orts.Viewer3D.SharedTextureManager.AndroidTextureBudgetBytes = 384L * 1024 * 1024;
        Console.WriteLine("MemoryTrim: OnLowMemory — tightened texture budget to 384MB and compacting managed heap.");
        GC.Collect(2, GCCollectionMode.Optimized, blocking: false);
    }

    protected override void OnDestroy()
    {
        try
        {
            UserInput.ClearTouchCommands();
            if (_game is Orts.Viewer3D.Processes.Game orGame)
            {
                try { orGame.Settings?.Save(); } catch { }
                orGame.Exit();
            }
            _game?.Dispose();
        }
        catch { }
        _game = null;
        RenderProcess.AndroidGameLoadingHook = null;
        RenderProcess.AndroidGetNativeTid = null;
        _perfManager?.Dispose();
        _perfManager = null;
        base.OnDestroy();
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);

        if (requestCode == AndroidStorageHelper.RequestManageAllFiles)
        {
            bool granted = AndroidStorageHelper.HasAllFilesAccess();
            Log.Info("OpenRailsStorage", $"MANAGE_EXTERNAL_STORAGE granted: {granted}");
            AllFilesAccessResult?.Invoke(granted);
        }
        else if (requestCode == AndroidStorageHelper.RequestPickContentFolder && resultCode == Result.Ok)
        {
            var treeUri = data?.Data;
            var path = AndroidStorageHelper.ResolveTreeUriToPath(treeUri);
            if (!string.IsNullOrEmpty(path))
            {
                AndroidStorageHelper.AddContentFolder(this, path);
                Log.Info("OpenRailsStorage", $"Added content folder: {path}");
                ContentFolderPicked?.Invoke(path);
            }
        }
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus)
        {
            HideSystemUi();
        }
    }

#pragma warning disable CA1422
    public override void OnBackPressed()
    {
        if (_game is Orts.Viewer3D.Processes.Game)
        {
            // Open/close the in-game Pause Menu on edge swipe instead of killing an unsaved session.
            UserInput.PulseTouchCommand(UserCommand.GamePauseMenu);
            return;
        }
        base.OnBackPressed();
    }
#pragma warning restore CA1422

    private void HideSystemUi()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30) && Window?.DecorView != null)
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(35))
            {
#pragma warning disable CA1422
                Window.SetDecorFitsSystemWindows(false);
#pragma warning restore CA1422
            }
            var controller = Window.InsetsController;
            if (controller != null)
            {
                controller.Hide(WindowInsets.Type.StatusBars() | WindowInsets.Type.NavigationBars());
                controller.SystemBarsBehavior = (int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
            }
        }
    }

    private static bool _consoleRedirected;
    private static void RedirectConsoleToLogcat()
    {
        if (_consoleRedirected) return;
        _consoleRedirected = true;
        var writer = new LogcatTextWriter("OpenRails");
        Console.SetOut(writer);
        Console.SetError(writer);
    }

    private sealed class LogcatTextWriter : System.IO.TextWriter
    {
        private readonly string _tag;
        private readonly System.Text.StringBuilder _buffer = new();
        private readonly object _lock = new();
        private static readonly string DebugLogPath = "/storage/emulated/0/OpenRails/android_debug.log";
        private static readonly System.Collections.Concurrent.ConcurrentQueue<string> _writeQueue = new();
        private static readonly System.Threading.AutoResetEvent _writeSignal = new(false);
        private static int _writerStarted;

        public LogcatTextWriter(string tag)
        {
            _tag = tag;
            try
            {
                System.IO.Directory.CreateDirectory("/storage/emulated/0/OpenRails");
                System.IO.File.WriteAllText(DebugLogPath, $"=== Open Rails Android Log {DateTime.Now:O} ===\n");
            }
            catch { }

            if (System.Threading.Interlocked.CompareExchange(ref _writerStarted, 1, 0) == 0)
            {
                var t = new System.Threading.Thread(BackgroundWriteLoop)
                {
                    IsBackground = true,
                    Name = "OR-AsyncLog",
                    Priority = System.Threading.ThreadPriority.BelowNormal
                };
                t.Start();
            }
        }

        private static void BackgroundWriteLoop()
        {
            while (true)
            {
                _writeSignal.WaitOne(1000);
                if (_writeQueue.IsEmpty) continue;
                try
                {
                    using var sw = new System.IO.StreamWriter(DebugLogPath, append: true, System.Text.Encoding.UTF8);
                    while (_writeQueue.TryDequeue(out var line))
                    {
                        sw.WriteLine(line);
                    }
                    sw.Flush();
                }
                catch { }
            }
        }

        public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;

        public override void Write(char value)
        {
            lock (_lock)
            {
                if (value == '\n') FlushLine();
                else if (value != '\r') _buffer.Append(value);
            }
        }

        public override void Write(string? value)
        {
            if (string.IsNullOrEmpty(value)) return;
            lock (_lock)
            {
                foreach (char c in value)
                {
                    if (c == '\n') FlushLine();
                    else if (c != '\r') _buffer.Append(c);
                }
            }
        }

        public override void WriteLine(string? value)
        {
            lock (_lock)
            {
                if (value != null) _buffer.Append(value);
                FlushLine();
            }
        }

        public override void Flush()
        {
            lock (_lock) FlushLine();
        }

        private void FlushLine()
        {
            if (_buffer.Length == 0) return;
            string line = _buffer.ToString();
            _buffer.Clear();
            Log.Info(_tag, line);
            // Bound queue size so runaway warnings can never balloon managed heap.
            if (_writeQueue.Count < 2048)
            {
                _writeQueue.Enqueue(line);
                _writeSignal.Set();
            }
        }
    }
}
