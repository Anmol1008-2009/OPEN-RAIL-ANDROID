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
    private readonly long _targetFrameNs;

    private readonly PowerManager? _powerManager;
    private readonly PerformanceHintManager? _perfHintManager;
    private PerformanceHintManager.Session? _hintSession;
    private int _renderTid = -1;
    private readonly float _baseRenderScale;
    private long _lastThermalCheckTick;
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
        }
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
        if (cadenceMs > 0f && cadenceMs <= 250f)
        {
            if (cadenceMs > _maxCadenceMs) _maxCadenceMs = cadenceMs;
            if (drawMs > _maxDrawMs) _maxDrawMs = drawMs;
            int dg0 = g0 - _prevG0;
            int dg1 = g1 - _prevG1;
            int dg2 = g2 - _prevG2;
            if (!float.IsNaN(smoothedFps) && cadenceMs >= 45f && nowTicks - _lastStutterLogTick >= 750)
            {
                _lastStutterLogTick = nowTicks;
                Console.WriteLine($"Stutter: frame={cadenceMs:F1}ms draw={drawMs:F1}ms dGC=+{dg0}/+{dg1}/+{dg2}");
            }
        }
        _prevG0 = g0;
        _prevG1 = g1;
        _prevG2 = g2;

        if (nowTicks - _lastPerfLogTick >= 5000)
        {
            _lastPerfLogTick = nowTicks;
            try
            {
                long ramMb = GetProcessRamMb();
                long vramMb = GetTextureVramMb();
                string thermal = GetThermalLabel();
                int dg0 = g0 - _perfG0;
                int dg1 = g1 - _perfG1;
                int dg2 = g2 - _perfG2;
                _perfG0 = g0;
                _perfG1 = g1;
                _perfG2 = g2;
                Console.WriteLine($"PerfDiag: FPS={smoothedFps:F1} ms={smoothedFrameMs:F1} max={_maxCadenceMs:F1} drawMax={_maxDrawMs:F1} RAM={ramMb}MB VRAM={vramMb}MB GC={g0}/{g1}/{g2}(+{dg0}/+{dg1}/+{dg2}) Thermal={thermal} Scale={_lastAppliedScale:P0}");
                _maxCadenceMs = 0f;
                _maxDrawMs = 0f;
            }
            catch { }
        }

        if (!OperatingSystem.IsAndroidVersionAtLeast(31) || _perfHintManager == null)
            return;


        try
        {
            int tid = global::Android.OS.Process.MyTid();
            if (_hintSession == null || _renderTid != tid)
            {
                _hintSession?.Close();
                _renderTid = tid;
                _hintSession = _perfHintManager.CreateHintSession(new[] { tid }, _targetFrameNs);
                Log.Info(LogTag, $"Created ADPF PerformanceHintSession on tid={tid}");
            }

            if (_hintSession != null && drawWorkDurationNs > 0)
            {
                // Report real frame duration (including GPU/present wait) so ADPF doesn't
                // think a 16ms GPU-bound frame only took 3ms and downclock the SoC.
                long reportedNs = renderCadenceNs > 0
                    ? Math.Max(drawWorkDurationNs, Math.Min(renderCadenceNs, 100_000_000L))
                    : drawWorkDurationNs;
                _hintSession.ReportActualWorkDuration(Math.Clamp(reportedNs, 100_000L, 500_000_000L));
            }
        }
        catch (Exception ex)
        {
            Log.Warn(LogTag, $"ADPF ReportActualWorkDuration failed: {ex.Message}");
            _hintSession = null;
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
        try
        {
            _hintSession?.Close();
            _hintSession = null;
        }
        catch { }
        // Detach the static frame hook on teardown. The render process holds this
        // static delegate, and MainActivity.OnDestroy disposes this manager without
        // clearing it, so a relaunch in the same process would keep calling into
        // this disposed manager. Clearing it here keeps the delegate from outliving
        // the manager it belongs to. The render process samples the hook into a
        // local variable and null-checks it, so a racing frame at worst reports one
        // fewer sample; it can never dereference this object after disposal.
        Orts.Viewer3D.Processes.RenderProcess.AndroidFrameHook = null;
    }
}
