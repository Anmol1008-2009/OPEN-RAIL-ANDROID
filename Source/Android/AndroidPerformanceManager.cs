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
/// - ADPF PerformanceHintManager session (API 31+) targeting 60 FPS (16.6ms)
/// - Thermal status monitoring (API 29+)
/// - 60Hz display mode lock (API 30+) to avoid 120Hz SurfaceFlinger overhead
/// - Live telemetry snapshot (FPS, frame time ms, RAM MB, thermal state)
/// </summary>
public sealed class AndroidPerformanceManager : IDisposable
{
    private const string LogTag = "OpenRailsPerf";
    private const long TargetFrameNs60 = 16_666_667L;

    private readonly PowerManager? _powerManager;
    private readonly PerformanceHintManager? _perfHintManager;
    private PerformanceHintManager.Session? _hintSession;
    private int _renderTid = -1;
    private readonly float _baseRenderScale;
    private long _lastThermalCheckTick;

    public float LatestFps { get; private set; }
    public float LatestFrameMs { get; private set; }

    public AndroidPerformanceManager(Context context, float baseRenderScale = 0.75f)
    {
        _baseRenderScale = Math.Clamp(baseRenderScale, 0.4f, 1.0f);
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

        // ADPF dynamic thermal render scaling (when FSR keeps native backbuffer decoupled from RenderSurface)
        long nowTicks = global::System.Environment.TickCount64;
        if (nowTicks - _lastThermalCheckTick >= 2000 && OperatingSystem.IsAndroidVersionAtLeast(29) && _powerManager != null && Orts.Viewer3D.Processes.RenderProcess.AndroidUpscaleMode > 0)
        {
            _lastThermalCheckTick = nowTicks;
            try
            {
                float target = _powerManager.CurrentThermalStatus switch
                {
                    ThermalStatus.Moderate => Math.Min(_baseRenderScale, 0.65f),
                    ThermalStatus.Severe or ThermalStatus.Critical or ThermalStatus.Emergency => Math.Min(_baseRenderScale, 0.50f),
                    _ => _baseRenderScale
                };
                Orts.Viewer3D.Processes.RenderProcess.AndroidRenderScale = target;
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
                _hintSession = _perfHintManager.CreateHintSession(new[] { tid }, TargetFrameNs60);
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
