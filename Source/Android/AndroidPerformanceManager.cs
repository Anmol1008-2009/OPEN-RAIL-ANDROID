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

    // DRS (Dynamic Resolution Scaling) - frame-time based
    private int _consecutiveFastFrames = 0;
    private int _consecutiveSlowFrames = 0;
    private const int FastFrameThreshold = 30;  // 30 frames (~1.0s at default 30 FPS) under target before scaling up
    private const int SlowFrameThreshold = 5;   // 5 frames over target before scaling down
    private const float ScaleStep = 0.05f;      // 5% per adjustment
    private const float MinRenderScale = 0.4f;
    private const float MaxRenderScale = 1.0f;
    private float _lastAppliedScale = -1f;      // Track last applied scale to avoid thrashing
    private const float ScaleApplyThreshold = 0.1f; // Only apply if change > 10%

    public float LatestFps { get; private set; }
    public float LatestFrameMs { get; private set; }

    public AndroidPerformanceManager(
        Context context,
        float baseRenderScale = 0.75f,
        int targetFps = 30)
    {
        _targetFrameNs = 1_000_000_000L / Math.Clamp(targetFps, 15, 60);
        _baseRenderScale = Math.Clamp(baseRenderScale, MinRenderScale, MaxRenderScale);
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

    public void OnRenderFrame(long frameDurationNs, float smoothedFps, float smoothedFrameMs)
    {
        LatestFps = smoothedFps;
        LatestFrameMs = smoothedFrameMs;

        // === DRS: Frame-time based dynamic resolution scaling ===
        if (Orts.Viewer3D.Processes.RenderProcess.AndroidUpscaleMode > 0)
        {
            float currentScale = Orts.Viewer3D.Processes.RenderProcess.AndroidRenderScale;
            long targetNs = _targetFrameNs;
            float targetScale = currentScale;
            bool scaleChanged = false;

            if (frameDurationNs > targetNs)
            {
                // Frame too slow - scale down
                _consecutiveSlowFrames++;
                _consecutiveFastFrames = 0;
                if (_consecutiveSlowFrames >= SlowFrameThreshold)
                {
                    targetScale = Math.Max(MinRenderScale, currentScale - ScaleStep);
                    _consecutiveSlowFrames = 0;
                    scaleChanged = true;
                }
            }
            else if (frameDurationNs < targetNs * 0.85f)
            {
                // Frame fast with headroom - scale up
                _consecutiveFastFrames++;
                _consecutiveSlowFrames = 0;
                if (_consecutiveFastFrames >= FastFrameThreshold)
                {
                    targetScale = Math.Min(MaxRenderScale, currentScale + ScaleStep);
                    _consecutiveFastFrames = 0;
                    scaleChanged = true;
                }
            }
            else
            {
                _consecutiveFastFrames = 0;
                _consecutiveSlowFrames = 0;
            }

            // Only apply scale change if it exceeds threshold (prevents render target thrashing)
            if (scaleChanged && Math.Abs(targetScale - _lastAppliedScale) >= ScaleApplyThreshold)
            {
                Orts.Viewer3D.Processes.RenderProcess.AndroidRenderScale = targetScale;
                _lastAppliedScale = targetScale;
                Log.Info(LogTag, $"DRS: {currentScale:P0} -> {targetScale:P0} (frame {frameDurationNs/1e6:F1}ms)");
            }
        }

        // === Thermal scaling (overrides DRS if more aggressive) ===
        long nowTicks = global::System.Environment.TickCount64;
        if (nowTicks - _lastThermalCheckTick >= 2000 && OperatingSystem.IsAndroidVersionAtLeast(29) && _powerManager != null && Orts.Viewer3D.Processes.RenderProcess.AndroidUpscaleMode > 0)
        {
            _lastThermalCheckTick = nowTicks;
            try
            {
                float thermalTarget = _powerManager.CurrentThermalStatus switch
                {
                    ThermalStatus.Moderate => Math.Min(_baseRenderScale, 0.65f),
                    ThermalStatus.Severe or ThermalStatus.Critical or ThermalStatus.Emergency => Math.Min(_baseRenderScale, 0.50f),
                    _ => _baseRenderScale
                };
                // Take the more aggressive (lower) of thermal vs DRS
                float currentScale = Orts.Viewer3D.Processes.RenderProcess.AndroidRenderScale;
                if (thermalTarget < currentScale)
                {
                    Orts.Viewer3D.Processes.RenderProcess.AndroidRenderScale = thermalTarget;
                    Log.Info(LogTag, $"Thermal override: {currentScale:P0} -> {thermalTarget:P0}");
                }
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

            if (_hintSession != null && frameDurationNs > 0)
            {
                _hintSession.ReportActualWorkDuration(Math.Clamp(frameDurationNs, 100_000L, 500_000_000L));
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
    }
}
