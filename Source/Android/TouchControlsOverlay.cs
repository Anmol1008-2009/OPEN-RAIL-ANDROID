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
using Orts.Simulation.RollingStocks;
using Orts.Viewer3D;
using ORTS.Common.Input;
using ORTS.Scripting.Api;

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
    private readonly TextView? _sysHeaderMeta;
    private readonly TextView? _thrBarLabel;
    private readonly TextView? _revStateBadge;
    private readonly Button? _revFwdBtn;
    private readonly Button? _revRevBtn;
    private readonly Button? _pauseBtn;
    private readonly Button? _lightBtn;
    private readonly Button? _sandBtn;
    private readonly Button? _bellBtn;
    private readonly Button? _wiperBtn;
    private readonly Button? _pantoHeroBtn;
    private readonly Button? _battHeroBtn;
    private readonly Handler? _uiTickHandler;

    public TouchControlsOverlay(Context context, float uiScale = 1.0f, int opacityPercent = 80, AndroidPerformanceManager? perfManager = null, Orts.Viewer3D.Processes.Game? orGame = null) : base(context)
    {
        _uiScale = Math.Clamp(uiScale, 0.7f, 1.45f);
        int op = Math.Clamp(opacityPercent, 35, 100);
        _btnAlpha = (int)Math.Round(op * 2.25);
        _panelAlpha = (int)Math.Round(op * 2.05);
        _perfManager = perfManager;
        _orGame = orGame;
        _hudLayer = new FrameLayout(context)
        {
            LayoutParameters = new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
        };
        AddView(_hudLayer);

        int m = Dp(8);

        // 1. Top-left: Compact Frosted HUD Pill
        var hudBar = CreateGlassPanel(context, Orientation.Horizontal, cornerDp: 13);
        AddHoldButton(context, hudBar, "F1", UserCommand.DisplayHelpWindow, "#1E2433", 32, 27);
        AddHoldButton(context, hudBar, "F4", UserCommand.DisplayTrackMonitorWindow, "#1E2433", 32, 27);
        AddHoldButton(context, hudBar, "F5", UserCommand.DisplayTrainDrivingWindow, "#1E2433", 32, 27);
        AddHoldButton(context, hudBar, "F8", UserCommand.DisplaySwitchWindow, "#1E2433", 32, 27);
        AddHoldButton(context, hudBar, "F9", UserCommand.DisplayTrainOperationsWindow, "#1E2433", 32, 27);
        AddHoldButton(context, hudBar, "F10", UserCommand.DisplayNextStationWindow, "#1E2433", 36, 27);
        var tlLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.Left);
        tlLp.SetMargins(m, m, m, m);
        _hudLayer.AddView(hudBar, tlLp);

        // 2. Top-center: Dynamic-Island Pause / Esc / Enter Pill
        var navBar = CreateGlassPanel(context, Orientation.Horizontal, cornerDp: 14);
        _pauseBtn = AddHoldButton(context, navBar, "PAUSE", UserCommand.GamePause, "#0F766E", 48, 27);
        AddHoldButton(context, navBar, "ESC", UserCommand.GamePauseMenu, "#9A3412", 38, 27);
        AddKeyHoldButton(context, navBar, "ENTER", Keys.Enter, "#0A84FF", 46, 27, _btnAlpha);
        var tcLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.CenterHorizontal);
        tcLp.SetMargins(m, m, Dp(86), m);
        _hudLayer.AddView(navBar, tcLp);

        // 3. Top-right: Camera Pills + Systems Control Center Toggle
        var camBar = CreateGlassPanel(context, Orientation.Horizontal, cornerDp: 13);
        AddHoldButton(context, camBar, "CAB", UserCommand.CameraCab, "#1E2433", 36, 27);
        AddHoldButton(context, camBar, "EXT", UserCommand.CameraOutsideFront, "#1E2433", 36, 27);
        AddHoldButton(context, camBar, "REAR", UserCommand.CameraOutsideRear, "#1E2433", 40, 27);
        AddHoldButton(context, camBar, "TRK", UserCommand.CameraTrackside, "#1E2433", 34, 27);
        AddHoldButton(context, camBar, "PASS", UserCommand.CameraPassenger, "#1E2433", 40, 27);

        var sysBtn = CreateGlassButton(context, "SYS ▾", "#0A84FF", 46, 27);
        sysBtn.Click += (_, _) =>
        {
            _systemsOpen = !_systemsOpen;
            _systemsDrawer.Visibility = _systemsOpen ? ViewStates.Visible : ViewStates.Gone;
            sysBtn.Text = _systemsOpen ? "SYS ▴" : "SYS ▾";
            UpdateTileGlow(sysBtn, _systemsOpen, "#38BDF8", "#0A84FF");
        };
        camBar.AddView(sysBtn);

        var trLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.Right);
        trLp.SetMargins(m, m, Dp(92), m);
        _hudLayer.AddView(camBar, trLp);

        // Always-visible top-rightmost KB & HUD toggle pill
        var topRightFixed = CreateGlassPanel(context, Orientation.Horizontal, cornerDp: 13);
        _kbToggleBtn = CreateGlassButton(context, "KB", "#FA2D48", 36, 27);
        _kbToggleBtn.Click += (_, _) => ToggleKeyboard();
        topRightFixed.AddView(_kbToggleBtn);

        var hudToggle = CreateGlassButton(context, "HUD", "#1E2433", 38, 27);
        hudToggle.Click += (_, _) =>
        {
            _hudVisible = !_hudVisible;
            _hudLayer.Visibility = _hudVisible ? ViewStates.Visible : ViewStates.Gone;
            UpdateTileGlow(hudToggle, !_hudVisible, "#38BDF8", "#1E2433");
        };
        topRightFixed.AddView(hudToggle);

        var toggleLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.Right);
        toggleLp.SetMargins(m, m, m, m);
        AddView(topRightFixed, toggleLp);

        // 4. Control-Center Systems Drawer (frosted card with hero Panto/Battery tiles + grouped subsystems)
        _systemsDrawer = CreateGlassPanel(context, Orientation.Vertical, cornerDp: 18);
        _systemsDrawer.SetPadding(Dp(10), Dp(8), Dp(10), Dp(8));
        _systemsDrawer.Visibility = ViewStates.Gone;

        var sysHeader = CreateRow(context);
        sysHeader.SetGravity(GravityFlags.CenterVertical);
        sysHeader.SetPadding(Dp(4), 0, Dp(4), Dp(6));
        var sysTitle = new TextView(context) { Text = "OPEN RAILS  •  CAB SYSTEMS", TextSize = 10.5f * _uiScale };
        sysTitle.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        sysTitle.SetTextColor(Color.ParseColor("#E2E8F0"));
        sysTitle.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(12) };
        sysHeader.AddView(sysTitle);

        _sysHeaderMeta = new TextView(context) { Text = "0 km/h • IDLE", TextSize = 10f * _uiScale };
        _sysHeaderMeta.SetTypeface(Typeface.Monospace, TypefaceStyle.Bold);
        _sysHeaderMeta.SetTextColor(Color.ParseColor("#38BDF8"));
        sysHeader.AddView(_sysHeaderMeta);
        _systemsDrawer.AddView(sysHeader);

        // Hero Control-Center Tiles (like PANTO & BATTERY in Apple-style Control Center)
        var heroRow = CreateRow(context);
        heroRow.SetGravity(GravityFlags.CenterVertical);
        _pantoHeroBtn = AddHoldButton(context, heroRow, "⇅\nPANTO 1", UserCommand.ControlPantograph1, "#1C2434", 82, 54);
        _pantoHeroBtn.TextSize = 10.5f * _uiScale;
        _battHeroBtn = AddHoldButton(context, heroRow, "±\nBATT +", UserCommand.ControlBatterySwitchClose, "#1C2434", 82, 54);
        _battHeroBtn.TextSize = 10.5f * _uiScale;
        var elecCol1 = CreateCol(context);
        AddHoldButton(context, elecCol1, "PANTO 2", UserCommand.ControlPantograph2, "#1E293B", 60, 26);
        AddHoldButton(context, elecCol1, "BATT -", UserCommand.ControlBatterySwitchOpen, "#1E293B", 60, 26);
        heroRow.AddView(elecCol1);

        var elecCol2 = CreateCol(context);
        AddHoldButton(context, elecCol2, "⚡ BLDJ", UserCommand.ControlCircuitBreakerClosingAuthorization, "#4C1D95", 58, 26);
        AddHoldButton(context, elecCol2, "⚙ DIESEL", UserCommand.ControlDieselPlayer, "#0F766E", 58, 26);
        heroRow.AddView(elecCol2);

        var elecCol3 = CreateCol(context);
        AddHoldButton(context, elecCol3, "CB CLS", UserCommand.ControlCircuitBreakerClosingOrder, "#166534", 54, 26);
        AddHoldButton(context, elecCol3, "CB OPN", UserCommand.ControlCircuitBreakerOpeningOrder, "#991B1B", 54, 26);
        heroRow.AddView(elecCol3);

        var elecCol4 = CreateCol(context);
        AddHoldButton(context, elecCol4, "CAB SW", UserCommand.GameChangeCab, "#3730A3", 56, 26);
        AddHoldButton(context, elecCol4, "3D CAB", UserCommand.CameraToggleThreeDimensionalCab, "#1D4ED8", 56, 26);
        heroRow.AddView(elecCol4);
        _systemsDrawer.AddView(heroRow);

        var drawerScroll = new HorizontalScrollView(context)
        {
            HorizontalScrollBarEnabled = false
        };
        var drawerStack = CreateCol(context);

        var locoRow = CreateRow(context);
        AddHoldButton(context, locoRow, "GEAR +", UserCommand.ControlGearUp, "#1E3A5F", 50, 28);
        AddHoldButton(context, locoRow, "GEAR -", UserCommand.ControlGearDown, "#1E293B", 50, 28);
        AddHoldButton(context, locoRow, "INIT BRK", UserCommand.ControlInitializeBrakes, "#9A3412", 58, 28);
        AddHoldButton(context, locoRow, "Q-REL", UserCommand.ControlBrakeQuickRelease, "#334155", 48, 28);
        AddHoldButton(context, locoRow, "OVRCHG", UserCommand.ControlBrakeOvercharge, "#334155", 54, 28);
        AddHoldButton(context, locoRow, "DOOR L", UserCommand.ControlDoorLeft, "#1E3A5F", 52, 28);
        AddHoldButton(context, locoRow, "DOOR R", UserCommand.ControlDoorRight, "#1E3A5F", 52, 28);
        AddHoldButton(context, locoRow, "ALERT", UserCommand.ControlAlerter, "#9A3412", 48, 28);
        AddHoldButton(context, locoRow, "COCKS", UserCommand.ControlCylinderCocks, "#78350F", 48, 28);
        AddHoldButton(context, locoRow, "BLOW +", UserCommand.ControlBlowerIncrease, "#78350F", 50, 28);
        AddHoldButton(context, locoRow, "INJ 1", UserCommand.ControlInjector1, "#78350F", 44, 28);
        AddHoldButton(context, locoRow, "FIRE", UserCommand.ControlFiring, "#9A3412", 42, 28);
        drawerStack.AddView(locoRow);

        var navExtraRow = CreateRow(context);
        AddHoldButton(context, navExtraRow, "SW FWD", UserCommand.GameSwitchAhead, "#0F4C81", 52, 28);
        AddHoldButton(context, navExtraRow, "SW REV", UserCommand.GameSwitchBehind, "#0F4C81", 52, 28);
        AddHoldButton(context, navExtraRow, "SIG TAB", UserCommand.GameClearSignalForward, "#B45309", 54, 28);
        AddHoldButton(context, navExtraRow, "MANUAL", UserCommand.GameSwitchManualMode, "#9A3412", 54, 28);
        AddHoldButton(context, navExtraRow, "SAVE F2", UserCommand.GameSave, "#166534", 54, 28);
        AddHoldButton(context, navExtraRow, "AUTO AI", UserCommand.GameAutopilotMode, "#6A1B9A", 54, 28);
        AddHoldButton(context, navExtraRow, "STN F6", UserCommand.DisplayStationLabels, "#272732", 48, 28);
        AddHoldButton(context, navExtraRow, "CAR F7", UserCommand.DisplayCarLabels, "#272732", 48, 28);
        AddHoldButton(context, navExtraRow, "DPU", UserCommand.DisplayTrainDpuWindow, "#272732", 40, 28);
        AddHoldButton(context, navExtraRow, "TRNS", UserCommand.DisplayTrainListWindow, "#272732", 44, 28);
        AddHoldButton(context, navExtraRow, "FORCES", UserCommand.DisplayTrainForcesWindow, "#272732", 52, 28);
        AddHoldButton(context, navExtraRow, "COMPASS", UserCommand.DisplayCompassWindow, "#272732", 58, 28);
        AddHoldButton(context, navExtraRow, "WX CHG", UserCommand.DebugWeatherChange, "#1E3A5F", 50, 28);
        AddHoldButton(context, navExtraRow, "TIME +", UserCommand.DebugClockForwards, "#1E3A5F", 48, 28);
        AddHoldButton(context, navExtraRow, "TIME -", UserCommand.DebugClockBackwards, "#1E293B", 48, 28);
        drawerStack.AddView(navExtraRow);

        var dpuCamRow = CreateRow(context);
        AddHoldButton(context, dpuCamRow, "CAR -", UserCommand.CameraCarPrevious, "#1E293B", 44, 28);
        AddHoldButton(context, dpuCamRow, "CAR +", UserCommand.CameraCarNext, "#1E293B", 44, 28);
        AddHoldButton(context, dpuCamRow, "HEADOUT", UserCommand.CameraHeadOutForward, "#0F4C81", 58, 28);
        AddHoldButton(context, dpuCamRow, "CAB FIT", UserCommand.CameraToggleLetterboxCab, "#0F4C81", 52, 28);
        AddHoldButton(context, dpuCamRow, "AI CAM", UserCommand.CameraJumpingTrains, "#1E3A5F", 50, 28);
        AddHoldButton(context, dpuCamRow, "FREE", UserCommand.CameraFree, "#1E293B", 42, 28);
        AddHoldButton(context, dpuCamRow, "CAM RST", UserCommand.CameraReset, "#0F4C81", 54, 28);
        AddHoldButton(context, dpuCamRow, "DP +", UserCommand.ControlDPMoveToFront, "#1E3A5F", 44, 28);
        AddHoldButton(context, dpuCamRow, "DP -", UserCommand.ControlDPMoveToBack, "#1E293B", 44, 28);
        AddHoldButton(context, dpuCamRow, "DP PWR+", UserCommand.ControlDPMore, "#166534", 54, 28);
        AddHoldButton(context, dpuCamRow, "DP PWR-", UserCommand.ControlDPLess, "#14532D", 54, 28);
        AddHoldButton(context, dpuCamRow, "DP TRN", UserCommand.ControlDPTraction, "#0F4C81", 50, 28);
        AddHoldButton(context, dpuCamRow, "DP BRK", UserCommand.ControlDPBrake, "#991B1B", 50, 28);
        AddHoldButton(context, dpuCamRow, "CC +", UserCommand.ControlSpeedRegulatorSelectedSpeedIncrease, "#1D4ED8", 44, 28);
        AddHoldButton(context, dpuCamRow, "CC -", UserCommand.ControlSpeedRegulatorSelectedSpeedDecrease, "#1E293B", 44, 28);
        AddHoldButton(context, dpuCamRow, "REFILL", UserCommand.ControlRefill, "#0F766E", 50, 28);
        AddHoldButton(context, dpuCamRow, "ODO", UserCommand.ControlOdoMeterShowHide, "#272732", 42, 28);
        AddHoldButton(context, dpuCamRow, "TT CW", UserCommand.ControlTurntableClockwise, "#334155", 46, 28);
        AddHoldButton(context, dpuCamRow, "3D CAM+", UserCommand.CameraChange3DCabViewPoint, "#1E3A5F", 54, 28);
        drawerStack.AddView(dpuCamRow);

        drawerScroll.AddView(drawerStack);
        _systemsDrawer.AddView(drawerScroll);

        var drawerLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.CenterHorizontal);
        drawerLp.SetMargins(m, Dp(44), m, m);
        _hudLayer.AddView(_systemsDrawer, drawerLp);

        // 5. Bottom-left: Frosted Power Desk (Compact Reverser + Live Throttle Bar + Tall Ergonomic Lever)
        var leftDesk = CreateGlassPanel(context, Orientation.Vertical, cornerDp: 16);
        leftDesk.SetPadding(Dp(6), Dp(6), Dp(6), Dp(6));

        var revRow = CreateRow(context);
        revRow.SetGravity(GravityFlags.CenterVertical);
        _revFwdBtn = AddHoldButton(context, revRow, "F", UserCommand.ControlForwards, "#1D4ED8", 30, 26);
        _revStateBadge = new TextView(context)
        {
            Text = "N",
            TextSize = 10.5f * _uiScale,
            Gravity = GravityFlags.Center
        };
        _revStateBadge.SetTypeface(Typeface.Monospace, TypefaceStyle.Bold);
        _revStateBadge.SetTextColor(Color.ParseColor("#E2E8F0"));
        _revStateBadge.LayoutParameters = new LinearLayout.LayoutParams(Dp((int)Math.Round(24 * _uiScale)), Dp((int)Math.Round(26 * _uiScale)));
        revRow.AddView(_revStateBadge);
        _revRevBtn = AddHoldButton(context, revRow, "R", UserCommand.ControlBackwards, "#1E293B", 30, 26);
        leftDesk.AddView(revRow);

        // Digital Throttle / Dynamic Brake Readout Badge (not a slider)
        var thrReadoutBox = new FrameLayout(context);
        var trackBg = new GradientDrawable();
        trackBg.SetColor(Color.Argb(170, 12, 16, 28));
        trackBg.SetCornerRadius(Dp(8));
        trackBg.SetStroke(Dp(1), Color.Argb(75, 245, 158, 11));
        thrReadoutBox.Background = trackBg;
        int barW = Dp((int)Math.Round(86 * _uiScale));
        int barH = Dp((int)Math.Round(22 * _uiScale));
        var barLp = new LinearLayout.LayoutParams(barW, barH);
        barLp.SetMargins(Dp(2), Dp(3), Dp(2), Dp(3));
        thrReadoutBox.LayoutParameters = barLp;

        _thrBarLabel = new TextView(context)
        {
            Text = "IDLE",
            TextSize = 10f * _uiScale,
            Gravity = GravityFlags.Center
        };
        _thrBarLabel.SetTypeface(Typeface.Monospace, TypefaceStyle.Bold);
        _thrBarLabel.SetTextColor(Color.ParseColor("#FBBF24"));
        _thrBarLabel.LayoutParameters = new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
        thrReadoutBox.AddView(_thrBarLabel);
        leftDesk.AddView(thrReadoutBox);

        var thrCol = CreateCol(context);
        AddStepRepeatButton(context, thrCol, "THR +", UserCommand.ControlThrottleIncrease, "#15803D", 86, 52, 500);
        AddHoldButton(context, thrCol, "IDLE", UserCommand.ControlThrottleZero, "#1E293B", 86, 24);
        AddStepRepeatButton(context, thrCol, "THR -", UserCommand.ControlThrottleDecrease, "#14532D", 86, 48, 500);
        leftDesk.AddView(thrCol);

        var blLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom | GravityFlags.Left);
        blLp.SetMargins(m, m, m, m);
        _hudLayer.AddView(leftDesk, blLp);

        // 6. Bottom-right: Proportional Brake Stand + Primary Horn/Emergency + Live Quick Aux Row
        var rightDesk = CreateGlassPanel(context, Orientation.Vertical, cornerDp: 16);
        rightDesk.SetPadding(Dp(6), Dp(6), Dp(6), Dp(6));

        var rightTopRow = CreateRow(context);
        rightTopRow.SetGravity(GravityFlags.Bottom);

        var hornEmerCol = CreateCol(context);
        AddHoldButton(context, hornEmerCol, "HORN", UserCommand.ControlHorn, "#D97706", 54, 48);
        AddHoldButton(context, hornEmerCol, "EMER", UserCommand.ControlEmergencyPushButton, "#B91C1C", 54, 34);
        rightTopRow.AddView(hornEmerCol);

        var dynCol = CreateCol(context);
        AddHoldButton(context, dynCol, "DYN +", UserCommand.ControlDynamicBrakeIncrease, "#1D4ED8", 46, 41);
        AddHoldButton(context, dynCol, "DYN -", UserCommand.ControlDynamicBrakeDecrease, "#1E293B", 46, 41);
        rightTopRow.AddView(dynCol);

        var engCol = CreateCol(context);
        AddHoldButton(context, engCol, "ENG +", UserCommand.ControlEngineBrakeIncrease, "#991B1B", 46, 32);
        AddHoldButton(context, engCol, "BAIL", UserCommand.ControlBailOff, "#1E293B", 46, 22);
        AddHoldButton(context, engCol, "ENG -", UserCommand.ControlEngineBrakeDecrease, "#334155", 46, 32);
        rightTopRow.AddView(engCol);

        var trnCol = CreateCol(context);
        AddHoldButton(context, trnCol, "TRN +", UserCommand.ControlTrainBrakeIncrease, "#DC2626", 72, 48);
        AddHoldButton(context, trnCol, "REL", UserCommand.ControlTrainBrakeZero, "#1E293B", 72, 24);
        AddHoldButton(context, trnCol, "TRN -", UserCommand.ControlTrainBrakeDecrease, "#334155", 72, 48);
        rightTopRow.AddView(trnCol);

        rightDesk.AddView(rightTopRow);

        // Quick-access Cab Aux Strip at bottom of right desk (Lights, Sand, Bell, Wiper — glow when active)
        var quickAuxRow = CreateRow(context);
        quickAuxRow.SetPadding(0, Dp(2), 0, 0);
        _lightBtn = AddHoldButton(context, quickAuxRow, "☀ LGT", UserCommand.ControlHeadlightIncrease, "#1E2433", 54, 26);
        _sandBtn = AddHoldButton(context, quickAuxRow, "❄ SND", UserCommand.ControlSanderToggle, "#1E2433", 54, 26);
        _bellBtn = AddHoldButton(context, quickAuxRow, "🔔 BEL", UserCommand.ControlBellToggle, "#1E2433", 54, 26);
        _wiperBtn = AddHoldButton(context, quickAuxRow, "▤ WPR", UserCommand.ControlWiper, "#1E2433", 54, 26);
        rightDesk.AddView(quickAuxRow);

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

    private bool _lastPausedState;
    private int _lastRevDir = -99;
    private bool _lastLightState;
    private bool _lastSandState;
    private bool _lastBellState;
    private bool _lastWiperState;
    private bool _lastPantoState;
    private bool _lastBattState;
    private float _lastPowerVal = -1f;
    private bool _lastPowerIsDyn;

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

                            if (_sysHeaderMeta != null)
                                _sysHeaderMeta.Text = $"{spd:F0} {unit} • {powerStr}";

                            bool isDyn = dyn > 0.5f;
                            float pct = isDyn ? dyn : thr;
                            if (_thrBarLabel != null &&
                                (Math.Abs(pct - _lastPowerVal) >= 0.5f || isDyn != _lastPowerIsDyn))
                            {
                                _lastPowerVal = pct;
                                _lastPowerIsDyn = isDyn;
                                _thrBarLabel.Text = pct < 0.5f ? "IDLE" : (isDyn ? $"DYN {pct:F0}%" : $"THR {pct:F0}%");
                                _thrBarLabel.SetTextColor(Color.ParseColor(pct < 0.5f ? "#94A3B8" : (isDyn ? "#38BDF8" : "#FBBF24")));
                            }

                            int dir = (int)loco.Direction;
                            if (dir != _lastRevDir)
                            {
                                _lastRevDir = dir;
                                if (_revStateBadge != null)
                                {
                                    _revStateBadge.Text = loco.Direction == ORTS.Common.Direction.Forward ? "F"
                                        : loco.Direction == ORTS.Common.Direction.Reverse ? "R" : "N";
                                    _revStateBadge.SetTextColor(Color.ParseColor(
                                        loco.Direction == ORTS.Common.Direction.Forward ? "#60A5FA"
                                        : loco.Direction == ORTS.Common.Direction.Reverse ? "#FBBF24" : "#E2E8F0"));
                                }
                                UpdateTileGlow(_revFwdBtn, loco.Direction == ORTS.Common.Direction.Forward, "#60A5FA", "#1E2433");
                                UpdateTileGlow(_revRevBtn, loco.Direction == ORTS.Common.Direction.Reverse, "#FBBF24", "#1E2433");
                            }

                            bool paused = viewer.Simulator.Paused;
                            if (paused != _lastPausedState)
                            {
                                _lastPausedState = paused;
                                UpdateTileGlow(_pauseBtn, paused, "#FBBF24", "#0F766E");
                            }

                            bool lgt = loco.Headlight > 0;
                            if (lgt != _lastLightState) { _lastLightState = lgt; UpdateTileGlow(_lightBtn, lgt, "#FBBF24", "#1E2433"); }

                            if (loco is MSTSLocomotive mstsLoco)
                            {
                                bool snd = mstsLoco.Sander;
                                if (snd != _lastSandState) { _lastSandState = snd; UpdateTileGlow(_sandBtn, snd, "#38BDF8", "#1E2433"); }

                                bool bel = mstsLoco.Bell;
                                if (bel != _lastBellState) { _lastBellState = bel; UpdateTileGlow(_bellBtn, bel, "#F59E0B", "#1E2433"); }

                                bool wpr = mstsLoco.Wiper;
                                if (wpr != _lastWiperState) { _lastWiperState = wpr; UpdateTileGlow(_wiperBtn, wpr, "#38BDF8", "#1E2433"); }

                                bool pantoUp = mstsLoco.Pantographs != null &&
                                    (mstsLoco.Pantographs.State == PantographState.Up || mstsLoco.Pantographs.State == PantographState.Raising);
                                if (pantoUp != _lastPantoState) { _lastPantoState = pantoUp; UpdateTileGlow(_pantoHeroBtn, pantoUp, "#38BDF8", "#1C2434"); }

                                bool battOn = mstsLoco.LocomotivePowerSupply?.BatterySwitch?.On ?? false;
                                if (battOn != _lastBattState) { _lastBattState = battOn; UpdateTileGlow(_battHeroBtn, battOn, "#34D399", "#1C2434"); }
                            }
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
        btn.SetMinWidth(0);
        btn.SetMinHeight(0);
        btn.SetMinimumWidth(0);
        btn.SetMinimumHeight(0);
        btn.SetPadding(Dp(2), Dp(1), Dp(2), Dp(1));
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
        bg.SetCornerRadius(Dp(12));
        bg.SetStroke(Dp(1), Color.Argb(54, 255, 255, 255));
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

    private void UpdateTileGlow(Button? btn, bool active, string glowHex, string baseHex)
    {
        if (btn == null) return;
        if (!active)
        {
            UpdateButtonBg(btn, baseHex, _btnAlpha);
            return;
        }
        var glow = Color.ParseColor(glowHex);
        var bg = new GradientDrawable(
            GradientDrawable.Orientation.TlBr,
            new[] { Color.Argb(175, glow.R, glow.G, glow.B).ToArgb(), Color.Argb(115, glow.R / 2, glow.G / 2, glow.B / 2).ToArgb() });
        bg.SetCornerRadius(Dp(12));
        bg.SetStroke(Dp(2), Color.Argb(245, glow.R, glow.G, glow.B));
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
            btn.Background = new RippleDrawable(ColorStateList.ValueOf(Color.Argb(100, 255, 255, 255)), bg, null);
        else
            btn.Background = bg;
    }

    private Button AddHoldButton(Context ctx, LinearLayout parent, string label, UserCommand command, string hexColor, int widthDp, int heightDp)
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
        return btn;
    }

    private Button AddStepRepeatButton(Context ctx, LinearLayout parent, string label, UserCommand command, string hexColor, int widthDp, int heightDp, int intervalMs)
    {
        var btn = CreateGlassButton(ctx, label, hexColor, widthDp, heightDp);
        var repeatHandler = Looper.MainLooper != null ? new Handler(Looper.MainLooper) : null;
        bool holding = false;
        Action? tickAction = null;
        tickAction = () =>
        {
            if (!holding || !IsAttachedToWindow) return;
            UserInput.PulseTouchCommand(command);
            try { btn.PerformHapticFeedback(FeedbackConstants.KeyboardTap); } catch { }
            repeatHandler?.PostDelayed(() => tickAction?.Invoke(), intervalMs);
        };

        btn.Touch += (_, e) =>
        {
            var action = e.Event?.ActionMasked;
            if (action == MotionEventActions.Down || action == MotionEventActions.PointerDown)
            {
                if (!holding)
                {
                    holding = true;
                    UserInput.PulseTouchCommand(command);
                    try { btn.PerformHapticFeedback(FeedbackConstants.KeyboardTap); } catch { }
                    btn.Alpha = 0.6f;
                    repeatHandler?.RemoveCallbacksAndMessages(null);
                    repeatHandler?.PostDelayed(() => tickAction?.Invoke(), intervalMs);
                }
            }
            else if (action == MotionEventActions.Up || action == MotionEventActions.PointerUp || action == MotionEventActions.Cancel)
            {
                holding = false;
                repeatHandler?.RemoveCallbacksAndMessages(null);
                btn.Alpha = 1.0f;
            }
            e.Handled = true;
        };

        parent.AddView(btn);
        return btn;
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
