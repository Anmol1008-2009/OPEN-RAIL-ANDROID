using System;
using System.Collections.Generic;
using Android.Content;
using ColorStateList = Android.Content.Res.ColorStateList;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Widget;
using Microsoft.Xna.Framework.Input;
using Orts.Viewer3D;
using ORTS.Common.Input;

namespace Orts.Android;

/// <summary>
/// Authentic Open Rails mobile cab console overlay (glassmorphic dark HUD) + translucent full PC keyboard:
/// - Top-left: Open Rails Simulator HUDs (F1 Help, F4 Track Monitor, F5 Driving, F8 Switch, F9 Ops, F10 Station)
/// - Top-center: Pause / Esc / Enter controls (exit pause, toggle pause menu, confirm dialogs)
/// - Top-right: Cameras (CAB, EXT, REAR, TRK, PASS), Cab Systems drawer (SYS), Keyboard toggle (KB), HUD toggle
/// - Bottom-left: Throttle (+ / IDLE / -) & Reverser (REV F / REV B)
/// - Bottom-right: Horn, Emergency Brake, Train Brake (+ / REL / -)
/// - Translucent Keyboard Overlay: Full PC QWERTY + F1-F12 + sticky Shift/Ctrl/Alt + Numpad + Arrows
/// </summary>
public sealed class TouchControlsOverlay : FrameLayout
{
    private readonly FrameLayout _hudLayer;
    private readonly LinearLayout _systemsDrawer;
    private readonly LinearLayout _keyboardOverlay;
    private readonly Button _kbToggleBtn;
    private bool _hudVisible = true;
    private bool _systemsOpen = false;
    private bool _keyboardVisible = false;

    private bool _shiftLatched = false;
    private bool _ctrlLatched = false;
    private bool _altLatched = false;
    private readonly List<Button> _shiftButtons = new();
    private readonly List<Button> _ctrlButtons = new();
    private readonly List<Button> _altButtons = new();
    private readonly float _uiScale;
    private readonly int _btnAlpha;
    private readonly int _panelAlpha;
    private readonly AndroidPerformanceManager? _perfManager;
    private readonly Orts.Viewer3D.Processes.Game? _orGame;
    private readonly TextView? _telemetryPill;
    private readonly TextView? _driverPill;
    private readonly Handler? _uiTickHandler;

    public TouchControlsOverlay(Context context, float uiScale = 1.0f, int opacityPercent = 80, AndroidPerformanceManager? perfManager = null, Orts.Viewer3D.Processes.Game? orGame = null) : base(context)
    {
        _uiScale = Math.Clamp(uiScale, 0.7f, 1.45f);
        int op = Math.Clamp(opacityPercent, 35, 100);
        _btnAlpha = (int)Math.Round(op * 2.35);
        _panelAlpha = (int)Math.Round(op * 2.0);
        _perfManager = perfManager;
        _orGame = orGame;
        _hudLayer = new FrameLayout(context)
        {
            LayoutParameters = new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
        };
        AddView(_hudLayer);

        int m = Dp(8);

        // 1. Top-left: Apple-glass HUD Pill
        var hudBar = CreateGlassPanel(context, Orientation.Horizontal, cornerDp: 14);
        AddHoldButton(context, hudBar, "F1", UserCommand.DisplayHelpWindow, "#272732", 34, 30);
        AddHoldButton(context, hudBar, "F4", UserCommand.DisplayTrackMonitorWindow, "#272732", 34, 30);
        AddHoldButton(context, hudBar, "F5", UserCommand.DisplayTrainDrivingWindow, "#272732", 34, 30);
        AddHoldButton(context, hudBar, "F8", UserCommand.DisplaySwitchWindow, "#272732", 34, 30);
        AddHoldButton(context, hudBar, "F9", UserCommand.DisplayTrainOperationsWindow, "#272732", 34, 30);
        AddHoldButton(context, hudBar, "F10", UserCommand.DisplayNextStationWindow, "#272732", 38, 30);
        var tlLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.Left);
        tlLp.SetMargins(m, m, m, m);
        _hudLayer.AddView(hudBar, tlLp);

        // 2. Top-center: Dynamic-Island style Pause / Esc / Enter Pill
        var navBar = CreateGlassPanel(context, Orientation.Horizontal, cornerDp: 16);
        AddHoldButton(context, navBar, "PAUSE", UserCommand.GamePause, "#0F766E", 48, 30);
        AddHoldButton(context, navBar, "ESC", UserCommand.GamePauseMenu, "#B45309", 40, 30);
        AddKeyHoldButton(context, navBar, "ENTER", Keys.Enter, "#0A84FF", 48, 30, _btnAlpha);
        var tcLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.CenterHorizontal);
        tcLp.SetMargins(m, m, Dp(90), m);
        _hudLayer.AddView(navBar, tcLp);

        // 3. Top-right: Camera views + SYS drawer toggle
        var camBar = CreateGlassPanel(context, Orientation.Horizontal, cornerDp: 14);
        AddHoldButton(context, camBar, "CAB", UserCommand.CameraCab, "#272732", 38, 30);
        AddHoldButton(context, camBar, "EXT", UserCommand.CameraOutsideFront, "#272732", 38, 30);
        AddHoldButton(context, camBar, "REAR", UserCommand.CameraOutsideRear, "#272732", 42, 30);
        AddHoldButton(context, camBar, "TRK", UserCommand.CameraTrackside, "#272732", 36, 30);
        AddHoldButton(context, camBar, "PASS", UserCommand.CameraPassenger, "#272732", 42, 30);

        var sysBtn = CreateGlassButton(context, "SYS ▾", "#0A84FF", 48, 30);
        sysBtn.Click += (_, _) =>
        {
            _systemsOpen = !_systemsOpen;
            _systemsDrawer.Visibility = _systemsOpen ? ViewStates.Visible : ViewStates.Gone;
            sysBtn.Text = _systemsOpen ? "SYS ▴" : "SYS ▾";
        };
        camBar.AddView(sysBtn);

        var trLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.Right);
        trLp.SetMargins(m, m, Dp(96), m);
        _hudLayer.AddView(camBar, trLp);

        // Always-visible top-rightmost KB (translucent keyboard) & HUD hide/show pill
        var topRightFixed = CreateGlassPanel(context, Orientation.Horizontal, cornerDp: 14);
        _kbToggleBtn = CreateGlassButton(context, "KB", "#FA2D48", 38, 30);
        _kbToggleBtn.Click += (_, _) => ToggleKeyboard();
        topRightFixed.AddView(_kbToggleBtn);

        var hudToggle = CreateGlassButton(context, "HUD", "#272732", 40, 30);
        hudToggle.Click += (_, _) =>
        {
            _hudVisible = !_hudVisible;
            _hudLayer.Visibility = _hudVisible ? ViewStates.Visible : ViewStates.Gone;
        };
        topRightFixed.AddView(hudToggle);

        var toggleLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.Right);
        toggleLp.SetMargins(m, m, m, m);
        AddView(topRightFixed, toggleLp);

        // 4. Expandable Cab Systems / Steam / Diesel / Switches / Save Drawer (top-center)
        _systemsDrawer = CreateGlassPanel(context, Orientation.Vertical);
        _systemsDrawer.Visibility = ViewStates.Gone;

        var drawerScroll = new HorizontalScrollView(context)
        {
            HorizontalScrollBarEnabled = false
        };
        var drawerStack = CreateCol(context);

        var elecRow = CreateRow(context);
        AddHoldButton(context, elecRow, "BATT +", UserCommand.ControlBatterySwitchClose, "#1E3A5F", 56, 32);
        AddHoldButton(context, elecRow, "BATT -", UserCommand.ControlBatterySwitchOpen, "#1E293B", 56, 32);
        AddHoldButton(context, elecRow, "PANTO 1", UserCommand.ControlPantograph1, "#0F4C81", 62, 32);
        AddHoldButton(context, elecRow, "PANTO 2", UserCommand.ControlPantograph2, "#0F4C81", 62, 32);
        AddHoldButton(context, elecRow, "BLDJ", UserCommand.ControlCircuitBreakerClosingAuthorization, "#6A1B9A", 50, 32);
        AddHoldButton(context, elecRow, "CB CLS", UserCommand.ControlCircuitBreakerClosingOrder, "#2E7D32", 56, 32);
        AddHoldButton(context, elecRow, "CB OPN", UserCommand.ControlCircuitBreakerOpeningOrder, "#B71C1C", 56, 32);
        AddHoldButton(context, elecRow, "CAB SW", UserCommand.GameChangeCab, "#4338CA", 56, 32);
        AddHoldButton(context, elecRow, "3D CAB", UserCommand.CameraToggleThreeDimensionalCab, "#1D4ED8", 56, 32);
        drawerStack.AddView(elecRow);

        var locoRow = CreateRow(context);
        AddHoldButton(context, locoRow, "DIESEL", UserCommand.ControlDieselPlayer, "#0F766E", 56, 32);
        AddHoldButton(context, locoRow, "GEAR +", UserCommand.ControlGearUp, "#1E3A5F", 52, 32);
        AddHoldButton(context, locoRow, "GEAR -", UserCommand.ControlGearDown, "#1E293B", 52, 32);
        AddHoldButton(context, locoRow, "INIT BRK", UserCommand.ControlInitializeBrakes, "#9A3412", 64, 32);
        AddHoldButton(context, locoRow, "Q-REL", UserCommand.ControlBrakeQuickRelease, "#334155", 50, 32);
        AddHoldButton(context, locoRow, "OVRCHG", UserCommand.ControlBrakeOvercharge, "#334155", 58, 32);
        AddHoldButton(context, locoRow, "COCKS", UserCommand.ControlCylinderCocks, "#78350F", 52, 32);
        AddHoldButton(context, locoRow, "BLOW +", UserCommand.ControlBlowerIncrease, "#78350F", 54, 32);
        AddHoldButton(context, locoRow, "INJ 1", UserCommand.ControlInjector1, "#78350F", 48, 32);
        AddHoldButton(context, locoRow, "FIRE", UserCommand.ControlFiring, "#9A3412", 46, 32);
        drawerStack.AddView(locoRow);

        var auxRow = CreateRow(context);
        AddHoldButton(context, auxRow, "HEAD +", UserCommand.ControlHeadlightIncrease, "#B45309", 54, 32);
        AddHoldButton(context, auxRow, "HEAD -", UserCommand.ControlHeadlightDecrease, "#334155", 54, 32);
        AddHoldButton(context, auxRow, "WIPER", UserCommand.ControlWiper, "#334155", 50, 32);
        AddHoldButton(context, auxRow, "SAND", UserCommand.ControlSanderToggle, "#334155", 48, 32);
        AddHoldButton(context, auxRow, "BELL", UserCommand.ControlBellToggle, "#334155", 48, 32);
        AddHoldButton(context, auxRow, "ALERT", UserCommand.ControlAlerter, "#9A3412", 52, 32);
        AddHoldButton(context, auxRow, "DOOR L", UserCommand.ControlDoorLeft, "#1E3A5F", 54, 32);
        AddHoldButton(context, auxRow, "DOOR R", UserCommand.ControlDoorRight, "#1E3A5F", 54, 32);
        AddHoldButton(context, auxRow, "SW FWD", UserCommand.GameSwitchAhead, "#0F4C81", 56, 32);
        AddHoldButton(context, auxRow, "SW REV", UserCommand.GameSwitchBehind, "#0F4C81", 56, 32);
        drawerStack.AddView(auxRow);

        var navExtraRow = CreateRow(context);
        AddHoldButton(context, navExtraRow, "STN F6", UserCommand.DisplayStationLabels, "#272732", 52, 32);
        AddHoldButton(context, navExtraRow, "CAR F7", UserCommand.DisplayCarLabels, "#272732", 52, 32);
        AddHoldButton(context, navExtraRow, "DPU", UserCommand.DisplayTrainDpuWindow, "#272732", 44, 32);
        AddHoldButton(context, navExtraRow, "TRNS", UserCommand.DisplayTrainListWindow, "#272732", 48, 32);
        AddHoldButton(context, navExtraRow, "COMPASS", UserCommand.DisplayCompassWindow, "#272732", 62, 32);
        AddHoldButton(context, navExtraRow, "FORCES", UserCommand.DisplayTrainForcesWindow, "#272732", 56, 32);
        AddHoldButton(context, navExtraRow, "SIG TAB", UserCommand.GameClearSignalForward, "#B45309", 56, 32);
        AddHoldButton(context, navExtraRow, "MANUAL", UserCommand.GameSwitchManualMode, "#9A3412", 56, 32);
        AddHoldButton(context, navExtraRow, "WX CHG", UserCommand.DebugWeatherChange, "#1E3A5F", 52, 32);
        AddHoldButton(context, navExtraRow, "TIME +", UserCommand.DebugClockForwards, "#1E3A5F", 52, 32);
        AddHoldButton(context, navExtraRow, "TIME -", UserCommand.DebugClockBackwards, "#1E293B", 52, 32);
        AddHoldButton(context, navExtraRow, "AUTO AI", UserCommand.GameAutopilotMode, "#6A1B9A", 58, 32);
        AddHoldButton(context, navExtraRow, "SAVE F2", UserCommand.GameSave, "#166534", 58, 32);
        AddHoldButton(context, navExtraRow, "CAR -", UserCommand.CameraCarPrevious, "#1E293B", 48, 32);
        AddHoldButton(context, navExtraRow, "CAR +", UserCommand.CameraCarNext, "#1E293B", 48, 32);
        AddHoldButton(context, navExtraRow, "HEADOUT", UserCommand.CameraHeadOutForward, "#0F4C81", 62, 32);
        AddHoldButton(context, navExtraRow, "CAB FIT", UserCommand.CameraToggleLetterboxCab, "#0F4C81", 56, 32);
        AddHoldButton(context, navExtraRow, "AI CAM", UserCommand.CameraJumpingTrains, "#1E3A5F", 54, 32);
        AddHoldButton(context, navExtraRow, "FREE", UserCommand.CameraFree, "#1E293B", 46, 32);
        AddHoldButton(context, navExtraRow, "CAM RST", UserCommand.CameraReset, "#0F4C81", 58, 32);
        drawerStack.AddView(navExtraRow);

        var dpuCruiseRow = CreateRow(context);
        AddHoldButton(context, dpuCruiseRow, "DP +", UserCommand.ControlDPMoveToFront, "#1E3A5F", 48, 32);
        AddHoldButton(context, dpuCruiseRow, "DP -", UserCommand.ControlDPMoveToBack, "#1E293B", 48, 32);
        AddHoldButton(context, dpuCruiseRow, "DP PWR+", UserCommand.ControlDPMore, "#166534", 58, 32);
        AddHoldButton(context, dpuCruiseRow, "DP PWR-", UserCommand.ControlDPLess, "#14532D", 58, 32);
        AddHoldButton(context, dpuCruiseRow, "DP TRN", UserCommand.ControlDPTraction, "#0F4C81", 54, 32);
        AddHoldButton(context, dpuCruiseRow, "DP IDL", UserCommand.ControlDPIdle, "#334155", 52, 32);
        AddHoldButton(context, dpuCruiseRow, "DP BRK", UserCommand.ControlDPBrake, "#991B1B", 54, 32);
        AddHoldButton(context, dpuCruiseRow, "CC +", UserCommand.ControlSpeedRegulatorSelectedSpeedIncrease, "#1D4ED8", 48, 32);
        AddHoldButton(context, dpuCruiseRow, "CC -", UserCommand.ControlSpeedRegulatorSelectedSpeedDecrease, "#1E293B", 48, 32);
        AddHoldButton(context, dpuCruiseRow, "REFILL", UserCommand.ControlRefill, "#0F766E", 54, 32);
        AddHoldButton(context, dpuCruiseRow, "ODO", UserCommand.ControlOdoMeterShowHide, "#272732", 46, 32);
        AddHoldButton(context, dpuCruiseRow, "ODO RST", UserCommand.ControlOdoMeterReset, "#272732", 58, 32);
        AddHoldButton(context, dpuCruiseRow, "TT CW", UserCommand.ControlTurntableClockwise, "#334155", 50, 32);
        AddHoldButton(context, dpuCruiseRow, "TT CCW", UserCommand.ControlTurntableCounterclockwise, "#334155", 54, 32);
        AddHoldButton(context, dpuCruiseRow, "3D CAM+", UserCommand.CameraChange3DCabViewPoint, "#1E3A5F", 58, 32);
        drawerStack.AddView(dpuCruiseRow);

        drawerScroll.AddView(drawerStack);
        _systemsDrawer.AddView(drawerScroll);

        var drawerLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.CenterHorizontal);
        drawerLp.SetMargins(m, Dp(48), m, m);
        _hudLayer.AddView(_systemsDrawer, drawerLp);

        // 5. Bottom-left: Train-sim ergonomic layout (Compact Reverser pill + Large Throttle stand)
        var leftDesk = CreateGlassPanel(context, Orientation.Vertical);
        var revRow = CreateRow(context);
        AddHoldButton(context, revRow, "REV F", UserCommand.ControlForwards, "#1D4ED8", 38, 26);
        AddHoldButton(context, revRow, "REV B", UserCommand.ControlBackwards, "#1E3A8A", 38, 26);
        leftDesk.AddView(revRow);

        var thrCol = CreateCol(context);
        AddHoldButton(context, thrCol, "THR +", UserCommand.ControlThrottleIncrease, "#166534", 78, 50);
        AddHoldButton(context, thrCol, "IDLE", UserCommand.ControlThrottleZero, "#1E293B", 78, 26);
        AddHoldButton(context, thrCol, "THR -", UserCommand.ControlThrottleDecrease, "#14532D", 78, 50);
        leftDesk.AddView(thrCol);

        var blLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom | GravityFlags.Left);
        blLp.SetMargins(m, m, m, m);
        _hudLayer.AddView(leftDesk, blLp);

        // 6. Bottom-right: Secondary controls (Horn/Emer, Dyn, Eng) + Large Primary Train Brake stand
        var rightDesk = CreateGlassPanel(context, Orientation.Horizontal);
        var hornCol = CreateCol(context);
        AddHoldButton(context, hornCol, "HORN", UserCommand.ControlHorn, "#D97706", 50, 52);
        AddHoldButton(context, hornCol, "EMER", UserCommand.ControlEmergencyPushButton, "#B91C1C", 50, 32);
        rightDesk.AddView(hornCol);

        var dynCol = CreateCol(context);
        AddHoldButton(context, dynCol, "DYN +", UserCommand.ControlDynamicBrakeIncrease, "#1D4ED8", 46, 42);
        AddHoldButton(context, dynCol, "DYN -", UserCommand.ControlDynamicBrakeDecrease, "#1E293B", 46, 42);
        rightDesk.AddView(dynCol);

        var engCol = CreateCol(context);
        AddHoldButton(context, engCol, "ENG +", UserCommand.ControlEngineBrakeIncrease, "#991B1B", 48, 36);
        AddHoldButton(context, engCol, "BAIL", UserCommand.ControlBailOff, "#1E293B", 48, 26);
        AddHoldButton(context, engCol, "ENG -", UserCommand.ControlEngineBrakeDecrease, "#334155", 48, 36);
        rightDesk.AddView(engCol);

        var trnCol = CreateCol(context);
        AddHoldButton(context, trnCol, "TRN +", UserCommand.ControlTrainBrakeIncrease, "#B91C1C", 70, 50);
        AddHoldButton(context, trnCol, "REL", UserCommand.ControlTrainBrakeZero, "#1E293B", 70, 26);
        AddHoldButton(context, trnCol, "TRN -", UserCommand.ControlTrainBrakeDecrease, "#334155", 70, 50);
        rightDesk.AddView(trnCol);

        var brLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom | GravityFlags.Right);
        brLp.SetMargins(m, m, m, m);
        _hudLayer.AddView(rightDesk, brLp);

        // 7. Translucent Full PC Keyboard Overlay (toggled by KB button)
        _keyboardOverlay = BuildTranslucentKeyboard(context);
        _keyboardOverlay.Visibility = ViewStates.Gone;
        var kbLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom | GravityFlags.CenterHorizontal);
        kbLp.SetMargins(m, m, m, m);
        AddView(_keyboardOverlay, kbLp);

        // 8. Live Telemetry + Live Train Driver Readout Pills below top-left HUD bar
        if (Looper.MainLooper != null)
        {
            int topOffsetDp = 46;
            if (_perfManager != null)
            {
                _telemetryPill = new TextView(context)
                {
                    Text = "-- FPS",
                    TextSize = 10f
                };
                _telemetryPill.SetTypeface(Typeface.Monospace, TypefaceStyle.Bold);
                _telemetryPill.SetTextColor(Color.ParseColor("#86EFAC"));
                _telemetryPill.SetPadding(Dp(7), Dp(3), Dp(7), Dp(3));
                var tBg = new GradientDrawable();
                tBg.SetColor(Color.Argb(165, 9, 14, 23));
                tBg.SetCornerRadius(Dp(7));
                tBg.SetStroke(Dp(1), Color.Argb(75, 56, 189, 248));
                _telemetryPill.Background = tBg;
                _telemetryPill.Click += (_, _) => UserInput.PulseTouchCommand(UserCommand.DisplayHUD);

                var telLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.Left);
                telLp.SetMargins(m, Dp(topOffsetDp), m, m);
                _hudLayer.AddView(_telemetryPill, telLp);
                topOffsetDp += 24;
            }

            if (_orGame != null)
            {
                _driverPill = new TextView(context)
                {
                    Text = "Loading route...",
                    TextSize = 10.5f
                };
                _driverPill.SetTypeface(Typeface.Monospace, TypefaceStyle.Bold);
                _driverPill.SetTextColor(Color.ParseColor("#E2E8F0"));
                _driverPill.SetPadding(Dp(8), Dp(3), Dp(8), Dp(3));
                var dBg = new GradientDrawable();
                dBg.SetColor(Color.Argb(175, 15, 23, 42));
                dBg.SetCornerRadius(Dp(7));
                dBg.SetStroke(Dp(1), Color.Argb(80, 250, 45, 72));
                _driverPill.Background = dBg;
                _driverPill.Click += (_, _) => UserInput.PulseTouchCommand(UserCommand.DisplayTrainDrivingWindow);

                var drvLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.Left);
                drvLp.SetMargins(m, Dp(topOffsetDp), m, m);
                _hudLayer.AddView(_driverPill, drvLp);
            }

            if (_telemetryPill != null || _driverPill != null)
            {
                _uiTickHandler = new Handler(Looper.MainLooper);
                ScheduleTelemetryTick();
            }
        }
    }

    private void ScheduleTelemetryTick()
    {
        if (_uiTickHandler == null)
            return;

        _uiTickHandler.PostDelayed(() =>
        {
            if (IsAttachedToWindow)
            {
                if (_perfManager != null && _telemetryPill != null)
                {
                    float fps = _perfManager.LatestFps;
                    float ms = _perfManager.LatestFrameMs;
                    long ramMb = AndroidPerformanceManager.GetProcessRamMb();
                    string thermal = _perfManager.GetThermalLabel();
                    _telemetryPill.Text = $"{fps:F0} FPS • {ms:F1}ms • {ramMb}MB • {thermal}";
                    _telemetryPill.SetTextColor(Color.ParseColor(fps >= 28f ? "#86EFAC" : (fps >= 18f ? "#FCD34D" : "#FCA5A5")));
                }

                if (_orGame != null && _driverPill != null)
                {
                    try
                    {
                        var viewer = _orGame.RenderProcess?.Viewer;
                        var loco = viewer?.PlayerLocomotive;
                        if (loco != null)
                        {
                            bool metric = viewer!.MilepostUnitsMetric;
                            float factor = metric ? 3.6f : 2.236936f;
                            string unit = metric ? "km/h" : "mph";
                            float spd = Math.Abs(loco.SpeedMpS) * factor;
                            var train = viewer.PlayerTrain;
                            float lim = train != null && train.AllowedMaxSpeedMpS > 0 && train.AllowedMaxSpeedMpS < 200f
                                ? train.AllowedMaxSpeedMpS * factor
                                : 0f;
                            string rev = loco.Direction == ORTS.Common.Direction.Forward ? "FWD"
                                : loco.Direction == ORTS.Common.Direction.Reverse ? "REV" : "N";
                            float thr = Math.Clamp(loco.ThrottlePercent, 0f, 100f);
                            float dyn = Math.Clamp(loco.DynamicBrakePercent, 0f, 100f);
                            string powerStr = dyn > 0.5f ? $"DYN {dyn:F0}%" : $"THR {thr:F0}%";
                            string limStr = lim > 0f ? $"/{lim:F0}" : "";
                            string brkStr = loco.BrakeSystem != null
                                ? $" • BP {loco.BrakeSystem.BrakeLine1PressurePSI:F0} BC {loco.BrakeSystem.GetCylPressurePSI():F0}"
                                : "";
                            float grad = -loco.CurrentElevationPercent;
                            string gradStr = Math.Abs(grad) >= 0.1f ? $" • {grad:+0.0;-0.0}%" : "";
                            string alert = viewer.Simulator.Paused ? " • PAUSED" : (loco.WheelSlip ? " • SLIP!" : (loco.WheelSlipWarning ? " • SLIP?" : ""));
                            _driverPill.Text = $"{spd:F1}{limStr} {unit} • {rev} • {powerStr}{brkStr}{gradStr}{alert}";
                            _driverPill.SetTextColor(Color.ParseColor(
                                (loco.WheelSlip || loco.WheelSlipWarning) ? "#FCD34D" : (lim > 0f && spd > lim + 2f ? "#FCA5A5" : "#E2E8F0")));
                        }
                    }
                    catch { }
                }
                ScheduleTelemetryTick();
            }
        }, 300);
    }

    private void ToggleKeyboard()
    {
        _keyboardVisible = !_keyboardVisible;
        _keyboardOverlay.Visibility = _keyboardVisible ? ViewStates.Visible : ViewStates.Gone;
        UpdateButtonBg(_kbToggleBtn, _keyboardVisible ? "#0A84FF" : "#FA2D48", _btnAlpha);
        if (!_keyboardVisible)
            ReleaseAllStickyModifiers();
    }

    private LinearLayout BuildTranslucentKeyboard(Context ctx)
    {
        var kb = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        int p = Dp(5);
        kb.SetPadding(p, p, p, p);
        var bg = new GradientDrawable();
        bg.SetColor(Color.Argb(120, 8, 12, 22));
        bg.SetCornerRadius(Dp(12));
        bg.SetStroke(Dp(1), Color.Argb(90, 148, 163, 184));
        kb.Background = bg;

        const int alpha = 150;
        const int h = 32;

        // Row 1: Function & System keys
        var r1 = CreateRow(ctx);
        AddKeyHoldButton(ctx, r1, "ESC", Keys.Escape, "#B45309", 36, h, alpha);
        AddKeyHoldButton(ctx, r1, "F1", Keys.F1, "#1E293B", 32, h, alpha);
        AddKeyHoldButton(ctx, r1, "F2", Keys.F2, "#1E293B", 32, h, alpha);
        AddKeyHoldButton(ctx, r1, "F3", Keys.F3, "#1E293B", 32, h, alpha);
        AddKeyHoldButton(ctx, r1, "F4", Keys.F4, "#1E293B", 32, h, alpha);
        AddKeyHoldButton(ctx, r1, "F5", Keys.F5, "#1E293B", 32, h, alpha);
        AddKeyHoldButton(ctx, r1, "F6", Keys.F6, "#1E293B", 32, h, alpha);
        AddKeyHoldButton(ctx, r1, "F7", Keys.F7, "#1E293B", 32, h, alpha);
        AddKeyHoldButton(ctx, r1, "F8", Keys.F8, "#1E293B", 32, h, alpha);
        AddKeyHoldButton(ctx, r1, "F9", Keys.F9, "#1E293B", 32, h, alpha);
        AddKeyHoldButton(ctx, r1, "F10", Keys.F10, "#1E293B", 34, h, alpha);
        AddKeyHoldButton(ctx, r1, "F11", Keys.F11, "#1E293B", 34, h, alpha);
        AddKeyHoldButton(ctx, r1, "F12", Keys.F12, "#1E293B", 34, h, alpha);
        AddKeyHoldButton(ctx, r1, "PRT", Keys.PrintScreen, "#334155", 34, h, alpha);
        AddKeyHoldButton(ctx, r1, "PAUSE", Keys.Pause, "#0F766E", 46, h, alpha);
        AddKeyHoldButton(ctx, r1, "DEL", Keys.Delete, "#7F1D1D", 36, h, alpha);
        kb.AddView(r1);

        // Row 2: Numbers & Symbols
        var r2 = CreateRow(ctx);
        AddKeyHoldButton(ctx, r2, "`", Keys.OemTilde, "#1E293B", 32, h, alpha);
        AddKeyHoldButton(ctx, r2, "1", Keys.D1, "#1E293B", 34, h, alpha);
        AddKeyHoldButton(ctx, r2, "2", Keys.D2, "#1E293B", 34, h, alpha);
        AddKeyHoldButton(ctx, r2, "3", Keys.D3, "#1E293B", 34, h, alpha);
        AddKeyHoldButton(ctx, r2, "4", Keys.D4, "#1E293B", 34, h, alpha);
        AddKeyHoldButton(ctx, r2, "5", Keys.D5, "#1E293B", 34, h, alpha);
        AddKeyHoldButton(ctx, r2, "6", Keys.D6, "#1E293B", 34, h, alpha);
        AddKeyHoldButton(ctx, r2, "7", Keys.D7, "#1E293B", 34, h, alpha);
        AddKeyHoldButton(ctx, r2, "8", Keys.D8, "#1E293B", 34, h, alpha);
        AddKeyHoldButton(ctx, r2, "9", Keys.D9, "#1E293B", 34, h, alpha);
        AddKeyHoldButton(ctx, r2, "0", Keys.D0, "#1E293B", 34, h, alpha);
        AddKeyHoldButton(ctx, r2, "-", Keys.OemMinus, "#1E293B", 32, h, alpha);
        AddKeyHoldButton(ctx, r2, "=", Keys.OemPlus, "#1E293B", 32, h, alpha);
        AddKeyHoldButton(ctx, r2, "BKSP", Keys.Back, "#334155", 48, h, alpha);
        AddKeyHoldButton(ctx, r2, "HOME", Keys.Home, "#334155", 40, h, alpha);
        AddKeyHoldButton(ctx, r2, "PGUP", Keys.PageUp, "#334155", 40, h, alpha);
        kb.AddView(r2);

        // Row 3: QWERTY
        var r3 = CreateRow(ctx);
        AddKeyHoldButton(ctx, r3, "TAB", Keys.Tab, "#334155", 42, h, alpha);
        foreach (var (lbl, key) in new[] {
            ("Q", Keys.Q), ("W", Keys.W), ("E", Keys.E), ("R", Keys.R), ("T", Keys.T),
            ("Y", Keys.Y), ("U", Keys.U), ("I", Keys.I), ("O", Keys.O), ("P", Keys.P) })
            AddKeyHoldButton(ctx, r3, lbl, key, "#1E293B", 34, h, alpha);
        AddKeyHoldButton(ctx, r3, "[", Keys.OemOpenBrackets, "#1E293B", 32, h, alpha);
        AddKeyHoldButton(ctx, r3, "]", Keys.OemCloseBrackets, "#1E293B", 32, h, alpha);
        AddKeyHoldButton(ctx, r3, "\\", Keys.OemBackslash, "#1E293B", 34, h, alpha);
        AddKeyHoldButton(ctx, r3, "END", Keys.End, "#334155", 40, h, alpha);
        AddKeyHoldButton(ctx, r3, "PGDN", Keys.PageDown, "#334155", 40, h, alpha);
        kb.AddView(r3);

        // Row 4: ASDF
        var r4 = CreateRow(ctx);
        AddKeyHoldButton(ctx, r4, "CAPS", Keys.CapsLock, "#334155", 44, h, alpha);
        foreach (var (lbl, key) in new[] {
            ("A", Keys.A), ("S", Keys.S), ("D", Keys.D), ("F", Keys.F), ("G", Keys.G),
            ("H", Keys.H), ("J", Keys.J), ("K", Keys.K), ("L", Keys.L) })
            AddKeyHoldButton(ctx, r4, lbl, key, "#1E293B", 35, h, alpha);
        AddKeyHoldButton(ctx, r4, ";", Keys.OemSemicolon, "#1E293B", 32, h, alpha);
        AddKeyHoldButton(ctx, r4, "'", Keys.OemQuotes, "#1E293B", 32, h, alpha);
        AddKeyHoldButton(ctx, r4, "ENTER", Keys.Enter, "#1D4ED8", 54, h, alpha);
        AddKeyHoldButton(ctx, r4, "INS", Keys.Insert, "#334155", 34, h, alpha);
        AddKeyHoldButton(ctx, r4, "↑", Keys.Up, "#0F4C81", 36, h, alpha);
        kb.AddView(r4);

        // Row 5: ZXCV + Sticky Shift + Arrows
        var r5 = CreateRow(ctx);
        AddModifierButton(ctx, r5, "SHIFT", ModifierKind.Shift, 54, h, alpha);
        foreach (var (lbl, key) in new[] {
            ("Z", Keys.Z), ("X", Keys.X), ("C", Keys.C), ("V", Keys.V),
            ("B", Keys.B), ("N", Keys.N), ("M", Keys.M) })
            AddKeyHoldButton(ctx, r5, lbl, key, "#1E293B", 35, h, alpha);
        AddKeyHoldButton(ctx, r5, ",", Keys.OemComma, "#1E293B", 34, h, alpha);
        AddKeyHoldButton(ctx, r5, ".", Keys.OemPeriod, "#1E293B", 34, h, alpha);
        AddKeyHoldButton(ctx, r5, "/", Keys.OemQuestion, "#1E293B", 34, h, alpha);
        AddModifierButton(ctx, r5, "SHIFT", ModifierKind.Shift, 52, h, alpha);
        AddKeyHoldButton(ctx, r5, "←", Keys.Left, "#0F4C81", 36, h, alpha);
        AddKeyHoldButton(ctx, r5, "↓", Keys.Down, "#0F4C81", 36, h, alpha);
        AddKeyHoldButton(ctx, r5, "→", Keys.Right, "#0F4C81", 36, h, alpha);
        kb.AddView(r5);

        // Row 6: Modifiers + Space + Numpad + Hide
        var r6 = CreateRow(ctx);
        AddModifierButton(ctx, r6, "CTRL", ModifierKind.Ctrl, 48, h, alpha);
        AddModifierButton(ctx, r6, "ALT", ModifierKind.Alt, 44, h, alpha);
        AddKeyHoldButton(ctx, r6, "SPACE", Keys.Space, "#1E293B", 136, h, alpha);
        AddModifierButton(ctx, r6, "ALT", ModifierKind.Alt, 44, h, alpha);
        AddModifierButton(ctx, r6, "CTRL", ModifierKind.Ctrl, 48, h, alpha);
        AddKeyHoldButton(ctx, r6, "NP0", Keys.NumPad0, "#334155", 34, h, alpha);
        AddKeyHoldButton(ctx, r6, "NP2", Keys.NumPad2, "#334155", 34, h, alpha);
        AddKeyHoldButton(ctx, r6, "NP4", Keys.NumPad4, "#334155", 34, h, alpha);
        AddKeyHoldButton(ctx, r6, "NP6", Keys.NumPad6, "#334155", 34, h, alpha);
        AddKeyHoldButton(ctx, r6, "NP8", Keys.NumPad8, "#334155", 34, h, alpha);
        AddKeyHoldButton(ctx, r6, "NP+", Keys.Add, "#334155", 34, h, alpha);
        AddKeyHoldButton(ctx, r6, "NP-", Keys.Subtract, "#334155", 34, h, alpha);
        var hideBtn = CreateGlassButton(ctx, "HIDE", "#7F1D1D", 44, h, alpha);
        hideBtn.Click += (_, _) => ToggleKeyboard();
        r6.AddView(hideBtn);
        kb.AddView(r6);

        return kb;
    }

    private enum ModifierKind { Shift, Ctrl, Alt }

    private void AddModifierButton(Context ctx, LinearLayout parent, string label, ModifierKind kind, int widthDp, int heightDp, int alpha)
    {
        var btn = CreateGlassButton(ctx, label, "#334155", widthDp, heightDp, alpha);
        switch (kind)
        {
            case ModifierKind.Shift: _shiftButtons.Add(btn); break;
            case ModifierKind.Ctrl: _ctrlButtons.Add(btn); break;
            case ModifierKind.Alt: _altButtons.Add(btn); break;
        }
        btn.Click += (_, _) =>
        {
            switch (kind)
            {
                case ModifierKind.Shift:
                    _shiftLatched = !_shiftLatched;
                    UserInput.SetVirtualKey(Keys.LeftShift, _shiftLatched);
                    foreach (var b in _shiftButtons) UpdateButtonBg(b, _shiftLatched ? "#0EA5E9" : "#334155", alpha);
                    break;
                case ModifierKind.Ctrl:
                    _ctrlLatched = !_ctrlLatched;
                    UserInput.SetVirtualKey(Keys.LeftControl, _ctrlLatched);
                    foreach (var b in _ctrlButtons) UpdateButtonBg(b, _ctrlLatched ? "#0EA5E9" : "#334155", alpha);
                    break;
                case ModifierKind.Alt:
                    _altLatched = !_altLatched;
                    UserInput.SetVirtualKey(Keys.LeftAlt, _altLatched);
                    foreach (var b in _altButtons) UpdateButtonBg(b, _altLatched ? "#0EA5E9" : "#334155", alpha);
                    break;
            }
        };
        parent.AddView(btn);
    }

    private void ReleaseAllStickyModifiers()
    {
        if (_shiftLatched)
        {
            _shiftLatched = false;
            UserInput.SetVirtualKey(Keys.LeftShift, false);
            foreach (var b in _shiftButtons) UpdateButtonBg(b, "#334155", 150);
        }
        if (_ctrlLatched)
        {
            _ctrlLatched = false;
            UserInput.SetVirtualKey(Keys.LeftControl, false);
            foreach (var b in _ctrlButtons) UpdateButtonBg(b, "#334155", 150);
        }
        if (_altLatched)
        {
            _altLatched = false;
            UserInput.SetVirtualKey(Keys.LeftAlt, false);
            foreach (var b in _altButtons) UpdateButtonBg(b, "#334155", 150);
        }
    }

    private LinearLayout CreateGlassPanel(Context ctx, Orientation orientation, int cornerDp = 16)
    {
        var panel = new LinearLayout(ctx) { Orientation = orientation };
        int p = Dp(4);
        panel.SetPadding(p, p, p, p);
        var bg = new GradientDrawable();
        bg.SetColor(Color.Argb(_panelAlpha, 18, 19, 25));
        bg.SetCornerRadius(Dp(cornerDp));
        bg.SetStroke(Dp(1), Color.Argb(34, 255, 255, 255));
        panel.Background = bg;
        return panel;
    }

    private LinearLayout CreateRow(Context ctx) => new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
    private LinearLayout CreateCol(Context ctx) => new LinearLayout(ctx) { Orientation = Orientation.Vertical };

    private Button CreateGlassButton(Context ctx, string label, string hexColor, int widthDp, int heightDp, int alpha = -1)
    {
        int effectiveAlpha = alpha >= 0 ? alpha : _btnAlpha;
        var btn = new Button(ctx)
        {
            Text = label,
            TextSize = 10f * _uiScale
        };
        btn.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        btn.SetTextColor(Color.White);
        btn.SetAllCaps(false);
        btn.SetPadding(Dp(1), Dp(1), Dp(1), Dp(1));
        UpdateButtonBg(btn, hexColor, effectiveAlpha);

        var lp = new LinearLayout.LayoutParams(Dp((int)Math.Round(widthDp * _uiScale)), Dp((int)Math.Round(heightDp * _uiScale)));
        int gap = Dp(2);
        lp.SetMargins(gap, gap, gap, gap);
        btn.LayoutParameters = lp;
        return btn;
    }

    private void UpdateButtonBg(Button btn, string hexColor, int alpha)
    {
        var baseColor = Color.ParseColor(hexColor);
        var bg = new GradientDrawable();
        bg.SetColor(Color.Argb(alpha, baseColor.R, baseColor.G, baseColor.B));
        bg.SetCornerRadius(Dp(11));
        bg.SetStroke(Dp(1), Color.Argb(45, 255, 255, 255));
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
        {
            var ripple = new RippleDrawable(ColorStateList.ValueOf(Color.Argb(90, 255, 255, 255)), bg, null);
            btn.Background = ripple;
        }
        else
        {
            btn.Background = bg;
        }
    }

    private void AddHoldButton(Context ctx, LinearLayout parent, string label, UserCommand command, string hexColor, int widthDp, int heightDp)
    {
        var btn = CreateGlassButton(ctx, label, hexColor, widthDp, heightDp);
        btn.Touch += (_, e) =>
        {
            var action = e.Event?.ActionMasked;
            if (action == MotionEventActions.Down || action == MotionEventActions.PointerDown)
            {
                UserInput.SetTouchCommand(command, true);
                UserInput.PulseTouchCommand(command);
                try { btn.PerformHapticFeedback(FeedbackConstants.KeyboardTap); } catch { }
                btn.Alpha = 0.6f;
            }
            else if (action == MotionEventActions.Up || action == MotionEventActions.PointerUp || action == MotionEventActions.Cancel)
            {
                UserInput.SetTouchCommand(command, false);
                btn.Alpha = 1.0f;
            }
            e.Handled = true;
        };

        parent.AddView(btn);
    }

    private void AddKeyHoldButton(Context ctx, LinearLayout parent, string label, Keys key, string hexColor, int widthDp, int heightDp, int alpha)
    {
        var btn = CreateGlassButton(ctx, label, hexColor, widthDp, heightDp, alpha);
        btn.Touch += (_, e) =>
        {
            var action = e.Event?.ActionMasked;
            if (action == MotionEventActions.Down || action == MotionEventActions.PointerDown)
            {
                UserInput.SetVirtualKey(key, true);
                UserInput.PulseVirtualKey(key);
                btn.Alpha = 0.55f;
            }
            else if (action == MotionEventActions.Up || action == MotionEventActions.PointerUp || action == MotionEventActions.Cancel)
            {
                UserInput.SetVirtualKey(key, false);
                btn.Alpha = 1.0f;
                ReleaseAllStickyModifiers();
            }
            e.Handled = true;
        };

        parent.AddView(btn);
    }

    private int Dp(int dp) => (int)(dp * (Resources?.DisplayMetrics?.Density ?? 2f));
}
