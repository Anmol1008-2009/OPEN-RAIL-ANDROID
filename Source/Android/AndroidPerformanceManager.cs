using System;
using System.Linq;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Util;
using Android.Views;

namespace Orts.Android;

/// <summary>
/// Manages Android-specific performance optimizations:
/// - ADPF PerformanceHintManager session (API 31+) targeting 30 FPS (33.3ms)
/// - Thermal status monitoring (API 29+)
/// - 60Hz display mode lock (API 30+) to avoid 120Hz SurfaceFlinger overhead
/// - Live telemetry snapshot (FPS, frame time ms, RAM MB, thermal state)
/// - Detaches the render frame hook on disposal so relaunches cannot call a disposed manager
/// </summary>
public sealed class AndroidPerformanceManager : IDisposable
{
    private const string LogTag = "OpenRailsPerf";
    private long _targetFrameNs;

    private readonly PowerManager? _powerManager;
    private readonly PerformanceHintManager? _perfHintManager;
    private readonly GameManager? _gameManager;
    private PerformanceHintManager.Session? _hintSession;
    private PerformanceHintManager.Session? _loaderHintSession;
    private int _renderTid = -1;
    private int _updaterTid = -1;
    private int _loaderTid = -1;
    private readonly float _baseRenderScale;
    private long _lastThermalCheckTick;
    private long _lastHeadroomCheckTick;
    private long _lastPerfLogTick;
    private long _lastStutterLogTick;
    private float _maxCadenceMs;
    private float _maxDrawMs;
    private int _prevG0;
    private int _prevG1;
    private int _prevG2;
    private int _perfG0;
    private int _perfG1;
    private int _perfG2;
    private bool _loaderThrottled;
    private float _maxUpdWaitMs;
    private long _prevAllocBytes;
    private long _prevAllocTicks;

    // DRS (Dynamic Resolution Scaling) - frame-time based
    private int _consecutiveFastFrames = 0;
    private int _consecutiveSlowFrames = 0;
    private const int FastFrameThreshold = 30;  // 30 frames (~1.0s at default 30 FPS) under target before scaling up
    private const int SlowFrameThreshold = 5;   // 5 frames over target before scaling down
    private const float ScaleStep = 0.05f;      // 5% per adjustment
    private const float MinRenderScale = 0.4f;
    private const float MaxRenderScale = 1.0f;
    private const float ScaleEpsilon = 0.001f;  // float tolerance, well below ScaleStep
    private const int CoolPollsToRecover = 3;   // consecutive cool thermal polls before restoring resolution
    private const int ScaleChangeDwellMs = 500; // minimum interval between applied scale changes
    private float _drsScale;                    // DRS-only scale, driven by render cadence
    private float _thermalCap;                  // independent thermal ceiling (>= DRS scale)
    private float _lastAppliedScale = -1f;      // last value written to RenderProcess.AndroidRenderScale
    private long _lastScaleChangeTick;          // last time a scale change was applied to RenderProcess
    private int _coolPolls;

    public float LatestFps { get; private set; }
    public float LatestFrameMs { get; private set; }
    public float LatestThermalHeadroom { get; private set; } = float.NaN;
    public int ActiveGameMode { get; private set; }

    public AndroidPerformanceManager(
        Context context,
        float baseRenderScale = 0.75f, // baseline tuning knob, matches the launcher's AndroidRenderScale default
        int targetFps = 60)
    {
        _targetFrameNs = 1_000_000_000L / Math.Clamp(targetFps, 30, 60);
        _baseRenderScale = Math.Clamp(baseRenderScale, MinRenderScale, MaxRenderScale);
        _drsScale = _baseRenderScale;
        _thermalCap = _baseRenderScale;
        _lastAppliedScale = _baseRenderScale; // base scale is already applied by the launcher
        _lastScaleChangeTick = global::System.Environment.TickCount64;
        _powerManager = context.GetSystemService(Context.PowerService) as PowerManager;
        if (OperatingSystem.IsAndroidVersionAtLeast(31))
        {
            _perfHintManager = context.GetSystemService("performance_hint") as PerformanceHintManager;
            try
            {
                _gameManager = context.GetSystemService(Context.GameService) as GameManager;
                if (_gameManager != null)
                {
                    ActiveGameMode = (int)_gameManager.GameMode;
                    Log.Info(LogTag, $"Android GameMode={_gameManager.GameMode}");
                }
            }
            catch (Exception ex)
            {
                Log.Warn(LogTag, $"GameManager init failed: {ex.Message}");
            }
        }
        try
        {
            string gcParams = global::System.Environment.GetEnvironmentVariable("MONO_GC_PARAMS") ?? "(default)";
            var gcInfo = GC.GetGCMemoryInfo();
            Console.WriteLine($"GCConfig: MONO_GC_PARAMS={gcParams} Concurrent={gcInfo.Concurrent} Pinned={gcInfo.PinnedObjectsCount} Committed={gcInfo.TotalCommittedBytes / (1024 * 1024)}MB Pause%={gcInfo.PauseTimePercentage:F2}");
        }
        catch { }
    }

    public void UpdateTargetFps(int targetFps)
    {
        long newTargetNs = 1_000_000_000L / Math.Clamp(targetFps, 30, 60);
        if (newTargetNs == _targetFrameNs) return;
        _targetFrameNs = newTargetNs;
        if (OperatingSystem.IsAndroidVersionAtLeast(31) && _hintSession != null)
        {
            try { _hintSession.UpdateTargetWorkDuration(_targetFrameNs); }
            catch (Exception ex) { Log.Warn(LogTag, $"UpdateTargetWorkDuration failed: {ex.Message}"); }
        }
    }

    public void SetLoadingState(bool isLoading)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33) || _gameManager == null)
            return;
        try
        {
            var mode = isLoading ? GameStateMode.None : GameStateMode.Content;
            _gameManager.SetGameState(new GameState(isLoading, (int)mode));
            Log.Info(LogTag, $"GameManager.SetGameState(isLoading={isLoading}, mode={mode})");
        }
        catch (Exception ex)
        {
            Log.Warn(LogTag, $"GameManager.SetGameState failed: {ex.Message}");
        }
    }

    public void PauseSessions()
    {
        try { _hintSession?.Close(); } catch { }
        try { _loaderHintSession?.Close(); } catch { }
        _hintSession = null;
        _loaderHintSession = null;
        _renderTid = -1;
        _updaterTid = -1;
        _loaderTid = -1;
    }

    public static void TryLock60HzDisplay(Activity activity)
    {
        try
        {
            if (!OperatingSystem.IsAndroidVersionAtLeast(30) || activity.Window == null)
                return;

            var display = activity.Display;
            var currentMode = display?.GetMode();
            var modes = display?.GetSupportedModes();
            if (currentMode == null || modes == null)
                return;

            var mode60 = modes.FirstOrDefault(m =>
                m.PhysicalWidth == currentMode.PhysicalWidth &&
                m.PhysicalHeight == currentMode.PhysicalHeight &&
                m.RefreshRate >= 58.5f && m.RefreshRate <= 62.0f);

            if (mode60 != null && mode60.ModeId != currentMode.ModeId)
            {
                var lp = activity.Window.Attributes;
                if (lp != null)
                {
                    lp.PreferredDisplayModeId = mode60.ModeId;
                    activity.Window.Attributes = lp;
                    Log.Info(LogTag, $"Locked display refresh rate to {mode60.RefreshRate:F1} Hz (modeId={mode60.ModeId})");
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn(LogTag, $"Could not lock 60Hz display mode: {ex.Message}");
        }
    }

    /// <summary>
    /// On 120 Hz Android 11+ displays, sets a frame-rate pacing hint (e.g. 40 FPS = 120/3)
    /// so borderline 17-24 ms routes hold steady 40 FPS instead of dropping to the 30 FPS VSync cliff.
    /// </summary>
    public static void TrySetSurfaceFrameRate(global::Android.Views.Surface? surface, float targetFps)
    {
        try
        {
            if (surface == null || !surface.IsValid || !OperatingSystem.IsAndroidVersionAtLeast(30) || targetFps <= 0f)
                return;
            surface.SetFrameRate(targetFps, (int)global::Android.Views.FrameRateCompatibility.Default);
            Log.Info(LogTag, $"Set surface frame-rate hint to {targetFps:F0} FPS");
        }
        catch (Exception ex)
        {
            Log.Warn(LogTag, $"Could not set surface frame-rate hint: {ex.Message}");
        }
    }

    /// <param name="renderCadenceNs">EndDraw-to-EndDraw interval; 0 on the first rendered frame or after a sampling reset.</param>
    /// <param name="drawWorkDurationNs">BeginDraw-to-EndDraw CPU work; the only value ADPF should see.</param>
    public void OnRenderFrame(long renderCadenceNs, long drawWorkDurationNs, float smoothedFps, float smoothedFrameMs)
    {
        LatestFps = smoothedFps;
        LatestFrameMs = smoothedFrameMs;

        // Keep render resolution steady at the user's chosen scale during gameplay.
        // Cadence-driven DRS was previously reallocating RenderSurface + FsrIntermediateSurface
        // every 0.5-1.5s, causing constant GPU pipeline stalls and visible stutters.
        long nowTicks = global::System.Environment.TickCount64;
        if (nowTicks - _lastThermalCheckTick >= 3000 && OperatingSystem.IsAndroidVersionAtLeast(29) && _powerManager != null && Orts.Viewer3D.Processes.RenderProcess.AndroidUpscaleMode > 0)
        {
            _lastThermalCheckTick = nowTicks;
            try
            {
                var thermalStatus = _powerManager.CurrentThermalStatus;
                if (thermalStatus >= ThermalStatus.Severe)
                {
                    // Step down only under genuine severe thermal throttling.
                    _coolPolls = 0;
                    float thermalTarget = Math.Min(_baseRenderScale, 0.60f);
                    _thermalCap = Math.Min(_thermalCap, thermalTarget);
                }
                else if (thermalStatus <= ThermalStatus.Light)
                {
                    if (++_coolPolls >= CoolPollsToRecover)
                        _thermalCap = _baseRenderScale;
                }
                else
                {
                    _coolPolls = 0;
                }

                if (nowTicks - _lastScaleChangeTick >= 5000
                    && Math.Abs(_thermalCap - _lastAppliedScale) > ScaleEpsilon)
                {
                    float previousScale = _lastAppliedScale;
                    Orts.Viewer3D.Processes.RenderProcess.AndroidRenderScale = _thermalCap;
                    _lastAppliedScale = _thermalCap;
                    _lastScaleChangeTick = nowTicks;
                    Log.Info(LogTag, $"Thermal render scale: {previousScale:P0} -> {_thermalCap:P0}");
                }
            }
            catch { }
        }

        int g0 = GC.CollectionCount(0);
        int g1 = GC.CollectionCount(1);
        int g2 = GC.CollectionCount(2);
        float cadenceMs = renderCadenceNs > 0 ? renderCadenceNs / 1_000_000f : 0f;
        float drawMs = drawWorkDurationNs > 0 ? drawWorkDurationNs / 1_000_000f : 0f;
        float updWaitMs = Orts.Viewer3D.Processes.RenderProcess.AndroidLastUpdateWaitMs;
        if (cadenceMs > 0f && cadenceMs <= 250f)
        {
            if (cadenceMs > _maxCadenceMs) _maxCadenceMs = cadenceMs;
            if (drawMs > _maxDrawMs) _maxDrawMs = drawMs;
            if (updWaitMs > _maxUpdWaitMs) _maxUpdWaitMs = updWaitMs;
            int dg0 = g0 - _prevG0;
            int dg1 = g1 - _prevG1;
            int dg2 = g2 - _prevG2;
            if (!float.IsNaN(smoothedFps) && cadenceMs >= 45f && nowTicks - _lastStutterLogTick >= 750)
            {
                _lastStutterLogTick = nowTicks;
                Console.WriteLine($"Stutter: frame={cadenceMs:F1}ms draw={drawMs:F1}ms wait={updWaitMs:F1}ms dGC=+{dg0}/+{dg1}/+{dg2}");
            }
        }
        _prevG0 = g0;
        _prevG1 = g1;
        _prevG2 = g2;

        if (nowTicks - _lastHeadroomCheckTick >= 12000 && OperatingSystem.IsAndroidVersionAtLeast(30) && _powerManager != null)
        {
            _lastHeadroomCheckTick = nowTicks;
            try
            {
                float headroom = _powerManager.GetThermalHeadroom(10);
                if (float.IsFinite(headroom))
                {
                    LatestThermalHeadroom = headroom;
                    if (headroom > 0.95f && !_loaderThrottled)
                    {
                        _loaderThrottled = true;
                        Orts.Viewer3D.Processes.RenderProcess.AndroidLoaderUploadBudgetMs = 1;
                        Orts.Viewer3D.Processes.RenderProcess.AndroidThrottleFarShadows = true;
                        Log.Info(LogTag, $"Thermal headroom {headroom:F2} > 0.95 — capping loader upload to 1ms and throttling far shadows");
                    }
                    else if (headroom < 0.85f && _loaderThrottled)
                    {
                        _loaderThrottled = false;
                        Orts.Viewer3D.Processes.RenderProcess.AndroidLoaderUploadBudgetMs = 3;
                        Orts.Viewer3D.Processes.RenderProcess.AndroidThrottleFarShadows = false;
                        Log.Info(LogTag, $"Thermal headroom {headroom:F2} < 0.85 — restoring loader upload budget and far shadows");
                    }
                }
            }
            catch { }
        }

        if (nowTicks - _lastPerfLogTick >= 5000)
        {
            _lastPerfLogTick = nowTicks;
            try
            {
                long ramMb = GetProcessRamMb();
                long vramMb = GetTextureVramMb();
                long heapMb = GC.GetTotalMemory(false) / (1024 * 1024);
                long allocBytes = GC.GetTotalAllocatedBytes(false);
                double allocKbPerSec = 0;
                if (_prevAllocTicks != 0 && nowTicks > _prevAllocTicks)
                    allocKbPerSec = (allocBytes - _prevAllocBytes) / 1024.0 / ((nowTicks - _prevAllocTicks) / 1000.0);
                _prevAllocBytes = allocBytes;
                _prevAllocTicks = nowTicks;
                string thermal = GetThermalLabel();
                string hrLabel = float.IsFinite(LatestThermalHeadroom) ? $"{LatestThermalHeadroom:F2}" : "n/a";
                int dg0 = g0 - _perfG0;
                int dg1 = g1 - _perfG1;
                int dg2 = g2 - _perfG2;
                _perfG0 = g0;
                _perfG1 = g1;
                _perfG2 = g2;
                var gcInfo = GC.GetGCMemoryInfo();
                Console.WriteLine($"PerfDiag: FPS={smoothedFps:F1} ms={smoothedFrameMs:F1} max={_maxCadenceMs:F1} drawMax={_maxDrawMs:F1} waitMax={_maxUpdWaitMs:F1} RAM={ramMb}MB Heap={heapMb}MB VRAM={vramMb}MB Pin={gcInfo.PinnedObjectsCount} Pause={gcInfo.PauseTimePercentage:F1}% Alloc={allocKbPerSec:F0}KB/s GC={g0}/{g1}/{g2}(+{dg0}/+{dg1}/+{dg2}) Thermal={thermal} HR={hrLabel} Scale={_lastAppliedScale:P0}");
                _maxCadenceMs = 0f;
                _maxDrawMs = 0f;
                _maxUpdWaitMs = 0f;
            }
            catch { }
        }

        if (!OperatingSystem.IsAndroidVersionAtLeast(31) || _perfHintManager == null)
            return;

        try
        {
            int tid = global::Android.OS.Process.MyTid();
            int updTid = Orts.Viewer3D.Processes.UpdaterProcess.AndroidNativeTid;

            if (_hintSession == null || _renderTid != tid)
            {
                _hintSession?.Close();
                _renderTid = tid;
                _updaterTid = updTid;
                int[] tids = updTid > 0 && updTid != tid ? new[] { tid, updTid } : new[] { tid };
                _hintSession = _perfHintManager.CreateHintSession(tids, _targetFrameNs);
                Log.Info(LogTag, $"Created ADPF PerformanceHintSession tids=[{string.Join(',', tids)}] targetNs={_targetFrameNs}");
            }
            else if (updTid > 0 && updTid != _updaterTid && updTid != _renderTid)
            {
                _updaterTid = updTid;
                int[] tids = { _renderTid, _updaterTid };
                if (OperatingSystem.IsAndroidVersionAtLeast(34))
                {
                    _hintSession.SetThreads(tids);
                    Log.Info(LogTag, $"Updated ADPF session via SetThreads tids=[{string.Join(',', tids)}]");
                }
                else
                {
                    _hintSession.Close();
                    _hintSession = _perfHintManager.CreateHintSession(tids, _targetFrameNs);
                    Log.Info(LogTag, $"Recreated ADPF session tids=[{string.Join(',', tids)}]");
                }
            }

            if (_hintSession != null && drawWorkDurationNs > 0)
            {
                _hintSession.ReportActualWorkDuration(Math.Clamp(drawWorkDurationNs, 100_000L, 500_000_000L));
            }
        }
        catch (Exception ex)
        {
            Log.Warn(LogTag, $"ADPF Render/Updater session error: {ex.Message}");
            try { _hintSession?.Close(); } catch { }
            _hintSession = null;
        }

        // Power-efficiency ADPF session for background LoaderProcess (API 35+ schedules onto A55 cores).
        if (OperatingSystem.IsAndroidVersionAtLeast(35))
        {
            try
            {
                int loaderTid = Orts.Viewer3D.Processes.LoaderProcess.AndroidNativeTid;
                if (loaderTid > 0 && (_loaderHintSession == null || _loaderTid != loaderTid))
                {
                    _loaderHintSession?.Close();
                    _loaderTid = loaderTid;
                    _loaderHintSession = _perfHintManager.CreateHintSession(new[] { loaderTid }, 50_000_000L);
                    if (_loaderHintSession != null)
                    {
                        _loaderHintSession.SetPreferPowerEfficiency(true);
                        Log.Info(LogTag, $"Created API 35+ Loader efficiency ADPF session tid={loaderTid}");
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn(LogTag, $"ADPF Loader efficiency session error: {ex.Message}");
                try { _loaderHintSession?.Close(); } catch { }
                _loaderHintSession = null;
            }
        }
    }

    public string GetThermalLabel()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(29) || _powerManager == null)
            return "OK";

        return _powerManager.CurrentThermalStatus switch
        {
            ThermalStatus.None => "COOL",
            ThermalStatus.Light => "WARM",
            ThermalStatus.Moderate => "MOD",
            ThermalStatus.Severe => "HOT",
            ThermalStatus.Critical => "CRIT",
            ThermalStatus.Emergency => "EMRG",
            ThermalStatus.Shutdown => "SHUT",
            _ => "OK"
        };
    }

    public static long GetProcessRamMb()
    {
        try
        {
            // /proc/self/statm: size resident shared text lib data dt (in pages)
            string statm = global::System.IO.File.ReadAllText("/proc/self/statm");
            int spaceIdx = statm.IndexOf(' ');
            if (spaceIdx > 0)
            {
                int secondSpace = statm.IndexOf(' ', spaceIdx + 1);
                string resStr = secondSpace > spaceIdx
                    ? statm.Substring(spaceIdx + 1, secondSpace - spaceIdx - 1)
                    : statm.Substring(spaceIdx + 1).Trim();
                if (long.TryParse(resStr, out long residentPages) && residentPages > 0)
                {
                    return (residentPages * global::System.Environment.SystemPageSize) / (1024 * 1024);
                }
            }
        }
        catch { }

        try
        {
            long ws = global::System.Diagnostics.Process.GetCurrentProcess().WorkingSet64;
            if (ws > 0) return ws / (1024 * 1024);
        }
        catch { }

        return GC.GetTotalMemory(false) / (1024 * 1024);
    }

    public static long GetTextureVramMb()
    {
        return Math.Max(0, Orts.Viewer3D.SharedTextureManager.CurrentAndroidTextureBytes) / (1024 * 1024);
    }

    public void Dispose()
    {
        PauseSessions();
        // Detach the static frame hook on teardown. The render process holds this
        // static delegate, and MainActivity.OnDestroy disposes this manager without
        // clearing it, so a relaunch in the same process would keep calling into
        // this disposed manager. Clearing it here keeps the delegate from outliving
        // the manager it belongs to. The render process samples the hook into a
        // local variable and null-checks it, so a racing frame at worst reports one
        // fewer sample; it can never dereference this object after disposal.
        Orts.Viewer3D.Processes.RenderProcess.AndroidFrameHook = null;
        Orts.Viewer3D.Processes.RenderProcess.AndroidGameLoadingHook = null;
        Orts.Viewer3D.Processes.RenderProcess.AndroidGetNativeTid = null;
        Orts.Viewer3D.Processes.RenderProcess.AndroidLoaderUploadBudgetMs = 3;
        Orts.Viewer3D.Processes.RenderProcess.AndroidThrottleFarShadows = false;
    }
}
