#nullable enable

using System;
using System.Collections.Generic;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Widget;
using Microsoft.Xna.Framework.Input;
using Orts.Android.Ui;
using Orts.Simulation.RollingStocks;
using Orts.Viewer3D;
using ORTS.Common.Input;
using ORTS.Scripting.Api;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace Orts.Android;

/// <summary>
/// Complete from-scratch mpvRx-styled in-game touch HUD with mobile train simulator ergonomics:
/// - Top-left: Circular back/pause menu, optional Pause morph button, live tabular PlayerTitlePill telemetry, FPS sub-pill
/// - Top-center: Clean unobstructed windshield (transient spring-animated alert pill only)
/// - Top-right: Circular 42dp glass icon cluster (Camera, HUD, Systems, Keyboard, always-visible Eye toggle)
/// - Bottom-left (or swapped): Reverser F/N/R pill, read-only Power readout bar, BUTTON-based THR+/IDLE/THR- (no slider!), optional DYN±
/// - Bottom-right (or swapped): Symmetric BRK+/REL/BRK-, large circular HORN, EMER (optional hold guard), optional ENG±/BAIL, 4 morphing aux icons (LGT/SND/BEL/WPR)
/// - Floating glass sheets for Camera, HUD Windows, and Cab Systems Control Center + translucent capsule PC Keyboard
/// </summary>
public sealed class TouchControlsOverlay : FrameLayout
{
    private readonly FrameLayout _hudLayer;
    private readonly LinearLayout _cameraSheet;
    private readonly LinearLayout _hudSheet;
    private readonly LinearLayout _systemsSheet;
    private readonly LinearLayout _keyboardOverlay;
    private readonly FrameLayout _eyeToggleBtn;
    private readonly FrameLayout _camToggleBtn;
    private readonly FrameLayout _hudToggleBtn;
    private readonly FrameLayout _sysToggleBtn;
    private readonly FrameLayout _kbToggleBtn;
    private readonly FrameLayout? _pauseToggleBtn;
    private readonly TextView? _alertPill;

    private bool _hudVisible = true;
    private bool _camOpen;
    private bool _hudSheetOpen;
    private bool _systemsOpen;
    private bool _keyboardVisible;

    private bool _shiftLatched;
    private bool _ctrlLatched;
    private bool _altLatched;
    private readonly List<Button> _shiftButtons = new();
    private readonly List<Button> _ctrlButtons = new();
    private readonly List<Button> _altButtons = new();

    private readonly float _uiScale;
    private readonly float _opacityLevel;
    private readonly AndroidPerformanceManager? _perfManager;
    private readonly Orts.Viewer3D.Processes.Game? _orGame;
    private readonly MpvThemeEngine.Palette _pal;

    private readonly TextView? _telemetryPill;
    private readonly TextView? _driverPill;
    private readonly TextView? _sysHeaderMeta;
    private readonly TextView _powerReadoutText;
    private readonly View _powerFillBar;
    private readonly Button _revFwdBtn;
    private readonly Button _revNeutBtn;
    private readonly Button _revRevBtn;
    private readonly FrameLayout? _lightBtn;
    private readonly FrameLayout? _sandBtn;
    private readonly FrameLayout? _bellBtn;
    private readonly FrameLayout? _wiperBtn;
    private readonly Button _pantoHeroBtn;
    private readonly Button _battHeroBtn;
    private readonly Handler? _uiTickHandler;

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
    private string _lastAlertText = string.Empty;

    private readonly int _emerHoldMs = 350;
    private bool _emerHoldActive;
    private Handler? _emerHandler;
    private Java.Lang.Runnable? _emerRunnable;

    public TouchControlsOverlay(
        Context context,
        float uiScale = 1.0f,
        int opacityPercent = 80,
        AndroidPerformanceManager? perfManager = null,
        Orts.Viewer3D.Processes.Game? orGame = null) : base(context)
    {
        MpvThemeEngine.EnsureFonts(context);
        _pal = MpvThemeEngine.Current;
        _uiScale = Math.Clamp(uiScale, 0.72f, 1.38f);
        _opacityLevel = Math.Clamp(opacityPercent / 100f, 0.30f, 1.0f);
        _perfManager = perfManager;
        _orGame = orGame;

        _hudLayer = new FrameLayout(context)
        {
            LayoutParameters = new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
        };
        AddView(_hudLayer);

        int m = Dp(10);

        // ===================================================================
        // 1. TOP-LEFT: mpvRx PlayerControlsLandscape Cluster
        // ===================================================================
        var topLeftCol = CreateCol(context);
        var topLeftRow = CreateRow(context);
        topLeftRow.SetGravity(GravityFlags.CenterVertical);

        var backMenuBtn = CreateGlassCircleIcon(context, Resource.Drawable.ic_mpvrx_back, 42, 20, _pal.OnSurface);
        AttachHoldCommand(backMenuBtn, UserCommand.GamePauseMenu);
        AddGapRight(backMenuBtn, 6);
        topLeftRow.AddView(backMenuBtn);

        if (ControlLayoutPreferences.ShowPausePill)
        {
            _pauseToggleBtn = CreateGlassCircleIcon(context, Resource.Drawable.ic_mpvrx_pause, 42, 20, _pal.OnSurface);
            AttachHoldCommand(_pauseToggleBtn, UserCommand.GamePause);
            AddGapRight(_pauseToggleBtn, 6);
            topLeftRow.AddView(_pauseToggleBtn);
        }

        // PlayerTitlePill equivalent showing live speed / limit / reverser / brake pipe
        if (_orGame != null)
        {
            var titlePill = new LinearLayout(context)
            {
                Orientation = Orientation.Horizontal,
                Clickable = true,
                Focusable = true
            };
            titlePill.SetGravity(GravityFlags.CenterVertical);
            titlePill.SetMinimumHeight(DpS(40));
            titlePill.SetPadding(Dp(14), Dp(4), Dp(14), Dp(4));
            titlePill.Background = MakeGlassPillBg(context, null, 999f);

            var trainIcon = MpvComponents.MakeIcon(context, Resource.Drawable.ic_mpvrx_train, 16, _pal.Primary);
            if (trainIcon.LayoutParameters is LinearLayout.LayoutParams tilp) tilp.RightMargin = Dp(7);
            titlePill.AddView(trainIcon);

            _driverPill = MpvComponents.MakeText(context, "Loading route…", 11.5f * _uiScale, _pal.OnSurface, MpvThemeEngine.BodyBold, tabular: true);
            _driverPill.SetSingleLine(true);
            _driverPill.Ellipsize = TextUtils.TruncateAt.End;
            titlePill.AddView(_driverPill);
            MpvMotion.AttachPressFeedback(titlePill, 0.96f, haptics: true);
            titlePill.Click += (_, _) => UserInput.PulseTouchCommand(UserCommand.DisplayTrainDrivingWindow);
            topLeftRow.AddView(titlePill);
        }
        topLeftCol.AddView(topLeftRow);

        if (_perfManager != null)
        {
            _telemetryPill = MpvComponents.MakeText(context, "-- FPS", 9.8f * _uiScale, _pal.Success, MpvThemeEngine.BodyBold, tabular: true);
            _telemetryPill.SetPadding(Dp(10), Dp(3), Dp(10), Dp(3));
            _telemetryPill.Background = MakeGlassPillBg(context, MpvThemeEngine.WithAlpha(_pal.SurfaceContainerLowest, 0.62f * _opacityLevel), 999f);
            _telemetryPill.Clickable = true;
            _telemetryPill.Click += (_, _) => UserInput.PulseTouchCommand(UserCommand.DisplayHUD);
            var telLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(5) };
            _telemetryPill.LayoutParameters = telLp;
            topLeftCol.AddView(_telemetryPill);
        }

        var tlLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.Left);
        tlLp.SetMargins(m, m, m, m);
        _hudLayer.AddView(topLeftCol, tlLp);

        // ===================================================================
        // 2. TOP-CENTER: Transient Alert Pill ONLY (unobstructed windshield)
        // ===================================================================
        _alertPill = MpvComponents.MakeText(context, "", 11.5f * _uiScale, _pal.OnPrimary, MpvThemeEngine.DisplayBold, tabular: true);
        _alertPill.SetPadding(Dp(16), Dp(6), Dp(16), Dp(6));
        _alertPill.Background = MpvShapes.Rounded(context, _pal.Warning, MpvShapes.PillDp);
        _alertPill.Visibility = ViewStates.Gone;
        var alertLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.CenterHorizontal);
        alertLp.SetMargins(m, Dp(12), m, m);
        _hudLayer.AddView(_alertPill, alertLp);

        // ===================================================================
        // 3. TOP-RIGHT: Circular Glass Icon Cluster (Camera, HUD, Systems, KB) + Fixed Eye Toggle
        // ===================================================================
        var trRow = CreateRow(context);
        trRow.SetGravity(GravityFlags.CenterVertical);

        _camToggleBtn = CreateGlassCircleIcon(context, Resource.Drawable.ic_mpvrx_camera, 42, 20, _pal.OnSurface);
        _camToggleBtn.Click += (_, _) => ToggleExclusiveSheet(SheetKind.Camera);
        AddGapRight(_camToggleBtn, 6);
        trRow.AddView(_camToggleBtn);

        _hudToggleBtn = CreateGlassCircleIcon(context, Resource.Drawable.ic_mpvrx_hud, 42, 19, _pal.OnSurface);
        _hudToggleBtn.Click += (_, _) => ToggleExclusiveSheet(SheetKind.Hud);
        AddGapRight(_hudToggleBtn, 6);
        trRow.AddView(_hudToggleBtn);

        _sysToggleBtn = CreateGlassCircleIcon(context, Resource.Drawable.ic_mpvrx_tune, 42, 20, _pal.OnSurface);
        _sysToggleBtn.Click += (_, _) => ToggleExclusiveSheet(SheetKind.Systems);
        AddGapRight(_sysToggleBtn, 6);
        trRow.AddView(_sysToggleBtn);

        _kbToggleBtn = CreateGlassCircleIcon(context, Resource.Drawable.ic_mpvrx_keyboard, 42, 20, _pal.OnSurface);
        _kbToggleBtn.Click += (_, _) => ToggleKeyboard();
        trRow.AddView(_kbToggleBtn);

        var trLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.Right);
        trLp.SetMargins(m, m, m + DpS(48), m);
        _hudLayer.AddView(trRow, trLp);

        // Always-visible Eye Hide/Show HUD button
        _eyeToggleBtn = CreateGlassCircleIcon(context, Resource.Drawable.ic_mpvrx_eye, 42, 20, _pal.OnSurface);
        _eyeToggleBtn.Click += (_, _) =>
        {
            _hudVisible = !_hudVisible;
            MpvMotion.AnimateVisibility(_hudLayer, _hudVisible, offsetDpY: 10f, durationMs: 260);
            if (_eyeToggleBtn.GetChildAt(0) is ImageView iv)
                iv.SetImageResource(_hudVisible ? Resource.Drawable.ic_mpvrx_eye : Resource.Drawable.ic_mpvrx_eye_off);
            UpdateMorphCircle(_eyeToggleBtn, !_hudVisible, _pal.Primary);
        };
        var eyeLp = new LayoutParams(DpS(42), DpS(42), GravityFlags.Top | GravityFlags.Right);
        eyeLp.SetMargins(m, m, m, m);
        AddView(_eyeToggleBtn, eyeLp);

        // ===================================================================
        // 4. FLOATING SHEETS (Camera, HUD Windows, Cab Systems Control Center)
        // ===================================================================
        _cameraSheet = BuildCameraSheet(context);
        _cameraSheet.Visibility = ViewStates.Gone;
        var camSheetLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.Right);
        camSheetLp.SetMargins(m, DpS(58), m, m);
        _hudLayer.AddView(_cameraSheet, camSheetLp);

        _hudSheet = BuildHudSheet(context);
        _hudSheet.Visibility = ViewStates.Gone;
        var hudSheetLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.Right);
        hudSheetLp.SetMargins(m, DpS(58), m, m);
        _hudLayer.AddView(_hudSheet, hudSheetLp);

        _systemsSheet = BuildSystemsSheet(context, out _sysHeaderMeta, out _pantoHeroBtn, out _battHeroBtn);
        _systemsSheet.Visibility = ViewStates.Gone;
        var sysSheetLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.CenterHorizontal);
        sysSheetLp.SetMargins(m, DpS(58), m, m);
        _hudLayer.AddView(_systemsSheet, sysSheetLp);

        // ===================================================================
        // 5. POWER DESK (BUTTONS ONLY — NO THROTTLE SLIDER!)
        // ===================================================================
        var powerDesk = CreateGlassContainer(context, Orientation.Horizontal, 24f);
        powerDesk.SetPadding(Dp(7), Dp(7), Dp(7), Dp(7));
        powerDesk.SetGravity(GravityFlags.Bottom);

        if (ControlLayoutPreferences.ShowDynamicBrake)
        {
            var dynCol = CreateCol(context);
            dynCol.SetGravity(GravityFlags.CenterHorizontal);
            dynCol.SetPadding(0, 0, Dp(5), 0);
            AddColLabel(context, dynCol, "DYN BRAKE");
            var dynUp = AddHoldIconButton(context, dynCol, Resource.Drawable.ic_mpvrx_arrow_up, "Dynamic brake increase", UserCommand.ControlDynamicBrakeIncrease, _pal.Info, 50, 56, 20, isTinted: true);
            AddGapBottom(dynUp, 4);
            AddHoldIconButton(context, dynCol, Resource.Drawable.ic_mpvrx_arrow_down, "Dynamic brake decrease", UserCommand.ControlDynamicBrakeDecrease, _pal.Info, 50, 56, 20, isTinted: false);
            powerDesk.AddView(dynCol);
        }

        var mainPowerCol = CreateCol(context);
        mainPowerCol.SetGravity(GravityFlags.CenterHorizontal);
        AddColLabel(context, mainPowerCol, "THROTTLE");

        // Segmented Reverser F / N / R Pill
        var revPill = new LinearLayout(context) { Orientation = Orientation.Horizontal };
        revPill.SetGravity(GravityFlags.CenterVertical);
        revPill.SetPadding(Dp(2), Dp(2), Dp(2), Dp(2));
        revPill.Background = MakeGlassPillBg(context, MpvThemeEngine.WithAlpha(_pal.SurfaceContainerLowest, 0.65f * _opacityLevel), 999f);
        AddGapBottom(revPill, 5);
        _revFwdBtn = CreateHoldPill(context, "F", UserCommand.ControlForwards, _pal.Info, 28, 28, 11f, false);
        _revNeutBtn = CreateHoldPill(context, "N", UserCommand.ControlThrottleZero, _pal.SurfaceContainerHighest, 24, 28, 11f, false);
        _revRevBtn = CreateHoldPill(context, "R", UserCommand.ControlBackwards, _pal.Warning, 28, 28, 11f, false);
        revPill.AddView(_revFwdBtn);
        revPill.AddView(_revNeutBtn);
        revPill.AddView(_revRevBtn);
        mainPowerCol.AddView(revPill);

        // Read-only digital Power level display (NOT a slider!)
        var readoutHost = new FrameLayout(context)
        {
            LayoutParameters = new LinearLayout.LayoutParams(DpS(84), DpS(24)) { BottomMargin = Dp(5) }
        };
        readoutHost.Background = MpvShapes.Rounded(context, MpvThemeEngine.WithAlpha(_pal.SurfaceContainerLowest, 0.72f), MpvShapes.PillDp, MpvThemeEngine.WithAlpha(_pal.Warning, 0.40f), 1f);
        _powerFillBar = new View(context)
        {
            LayoutParameters = new LayoutParams(0, ViewGroup.LayoutParams.MatchParent, GravityFlags.Left)
        };
        _powerFillBar.Background = MpvShapes.Rounded(context, MpvThemeEngine.WithAlpha(_pal.Success, 0.42f), MpvShapes.PillDp);
        readoutHost.AddView(_powerFillBar);

        _powerReadoutText = MpvComponents.MakeText(context, "IDLE", 10f * _uiScale, _pal.Warning, MpvThemeEngine.DisplayBold, tabular: true);
        _powerReadoutText.Gravity = GravityFlags.Center;
        _powerReadoutText.LayoutParameters = new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
        readoutHost.AddView(_powerReadoutText);
        mainPowerCol.AddView(readoutHost);

        // Big ergonomic Throttle buttons (button-based, no slider)
        var thrUp = AddHoldIconButton(context, mainPowerCol, Resource.Drawable.ic_mpvrx_arrow_up, "Throttle increase", UserCommand.ControlThrottleIncrease, _pal.Success, 84, 52, 26, isTinted: true);
        AddGapBottom(thrUp, 4);
        var thrIdle = AddHoldPill(context, mainPowerCol, "IDLE", UserCommand.ControlThrottleZero, _pal.SurfaceContainerHighest, 84, 28, 10.5f);
        AddGapBottom(thrIdle, 4);
        AddHoldIconButton(context, mainPowerCol, Resource.Drawable.ic_mpvrx_arrow_down, "Throttle decrease", UserCommand.ControlThrottleDecrease, MpvThemeEngine.Darken(_pal.Success, 0.25f), 84, 48, 24, isTinted: true);
        powerDesk.AddView(mainPowerCol);

        // ===================================================================
        // 6. BRAKE, HORN & AUX DESK (symmetric mirror of Power Desk)
        // ===================================================================
        var rightCluster = CreateCol(context);
        rightCluster.SetGravity(GravityFlags.Right | GravityFlags.Bottom);

        // Floating 4-icon Aux Strip above brake desk (morphing circle↔squircle buttons)
        if (ControlLayoutPreferences.ShowAuxStrip)
        {
            var auxBar = CreateGlassContainer(context, Orientation.Horizontal, 999f);
            auxBar.SetPadding(Dp(5), Dp(5), Dp(5), Dp(5));
            var auxLp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(7) };
            auxBar.LayoutParameters = auxLp;

            _lightBtn = CreateGlassCircleIcon(context, Resource.Drawable.ic_mpvrx_light, 38, 19, _pal.OnSurface);
            AttachHoldCommand(_lightBtn, UserCommand.ControlHeadlightIncrease);
            AddGapRight(_lightBtn, 4);
            auxBar.AddView(_lightBtn);

            // Headlight OFF — the light button only increases (off→dim→bright, clamped), so there was
            // no way back down. This paired button holds ControlHeadlightDecrease (bright→dim→off).
            var lightOffBtn = CreateGlassCircleIcon(context, Resource.Drawable.ic_mpvrx_light, 38, 19, MpvThemeEngine.Darken(_pal.OnSurface, 0.5f));
            lightOffBtn.ContentDescription = "Headlight off / dim";
            AttachHoldCommand(lightOffBtn, UserCommand.ControlHeadlightDecrease);
            AddGapRight(lightOffBtn, 4);
            auxBar.AddView(lightOffBtn);

            _sandBtn = CreateGlassCircleIcon(context, Resource.Drawable.ic_mpvrx_sand, 38, 19, _pal.OnSurface);
            AttachHoldCommand(_sandBtn, UserCommand.ControlSanderToggle);
            AddGapRight(_sandBtn, 4);
            auxBar.AddView(_sandBtn);

            _bellBtn = CreateGlassCircleIcon(context, Resource.Drawable.ic_mpvrx_bell, 38, 19, _pal.OnSurface);
            AttachHoldCommand(_bellBtn, UserCommand.ControlBellToggle);
            AddGapRight(_bellBtn, 4);
            auxBar.AddView(_bellBtn);

            _wiperBtn = CreateGlassCircleIcon(context, Resource.Drawable.ic_mpvrx_wiper, 38, 19, _pal.OnSurface);
            AttachHoldCommand(_wiperBtn, UserCommand.ControlWiper);
            auxBar.AddView(_wiperBtn);
            rightCluster.AddView(auxBar);
        }

        var brakeDesk = CreateGlassContainer(context, Orientation.Horizontal, 24f);
        brakeDesk.SetPadding(Dp(7), Dp(7), Dp(7), Dp(7));
        brakeDesk.SetGravity(GravityFlags.Bottom);

        // Horn (big unmistakable amber circle) + Emergency Brake (optional hold guard)
        var actionCol = CreateCol(context);
        actionCol.SetGravity(GravityFlags.CenterHorizontal);
        actionCol.SetPadding(0, 0, Dp(5), 0);

        var hornBtn = CreateGlassCircleIcon(context, Resource.Drawable.ic_mpvrx_horn, 58, 26, _pal.OnPrimary, MpvThemeEngine.WithAlpha(_pal.Warning, 0.85f * _opacityLevel));
        AttachHoldCommand(hornBtn, UserCommand.ControlHorn);
        AddGapBottom(hornBtn, 6);
        actionCol.AddView(hornBtn);

        var emerBtn = CreateEmerButton(context);
        actionCol.AddView(emerBtn);
        brakeDesk.AddView(actionCol);

        // Optional independent Engine Brake column
        if (ControlLayoutPreferences.ShowEngineBrake)
        {
            var engCol = CreateCol(context);
            engCol.SetGravity(GravityFlags.CenterHorizontal);
            engCol.SetPadding(0, 0, Dp(5), 0);
            AddColLabel(context, engCol, "ENG BRAKE");
            var engUp = AddHoldIconButton(context, engCol, Resource.Drawable.ic_mpvrx_arrow_up, "Engine brake increase", UserCommand.ControlEngineBrakeIncrease, _pal.Danger, 52, 42, 20, isTinted: true);
            AddGapBottom(engUp, 4);
            var bail = AddHoldPill(context, engCol, "BAIL", UserCommand.ControlBailOff, _pal.SurfaceContainerHighest, 52, 28, 9.5f);
            AddGapBottom(bail, 4);
            AddHoldIconButton(context, engCol, Resource.Drawable.ic_mpvrx_arrow_down, "Engine brake decrease", UserCommand.ControlEngineBrakeDecrease, _pal.Danger, 52, 42, 20, isTinted: false);
            brakeDesk.AddView(engCol);
        }

        // Primary Train Brake column (mirrors Throttle on left)
        var trnCol = CreateCol(context);
        trnCol.SetGravity(GravityFlags.CenterHorizontal);
        AddColLabel(context, trnCol, "TRAIN BRAKE");
        var trnUp = AddHoldIconButton(context, trnCol, Resource.Drawable.ic_mpvrx_arrow_up, "Train brake increase", UserCommand.ControlTrainBrakeIncrease, _pal.Danger, 84, 52, 26, isTinted: true);
        AddGapBottom(trnUp, 4);
        var trnRel = AddHoldPill(context, trnCol, "REL", UserCommand.ControlTrainBrakeZero, _pal.SurfaceContainerHighest, 84, 28, 10.5f);
        AddGapBottom(trnRel, 4);
        AddHoldIconButton(context, trnCol, Resource.Drawable.ic_mpvrx_arrow_down, "Train brake decrease", UserCommand.ControlTrainBrakeDecrease, MpvThemeEngine.Darken(_pal.Danger, 0.25f), 84, 48, 24, isTinted: true);
        brakeDesk.AddView(trnCol);

        rightCluster.AddView(brakeDesk);

        // Respect SwapPowerBrakeSides preference
        bool swap = ControlLayoutPreferences.SwapPowerBrakeSides;
        var powerLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent,
            GravityFlags.Bottom | (swap ? GravityFlags.Right : GravityFlags.Left));
        powerLp.SetMargins(m, m, m, m);
        _hudLayer.AddView(powerDesk, powerLp);

        var brakeLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent,
            GravityFlags.Bottom | (swap ? GravityFlags.Left : GravityFlags.Right));
        brakeLp.SetMargins(m, m, m, m);
        _hudLayer.AddView(rightCluster, brakeLp);

        // ===================================================================
        // 7. TRANSLUCENT CAPSULE FULL PC KEYBOARD OVERLAY
        // ===================================================================
        _keyboardOverlay = BuildTranslucentKeyboard(context);
        _keyboardOverlay.Visibility = ViewStates.Gone;
        var kbLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom | GravityFlags.CenterHorizontal);
        kbLp.SetMargins(m, m, m, m);
        AddView(_keyboardOverlay, kbLp);

        // Live telemetry tick
        if (Looper.MainLooper != null && (_telemetryPill != null || _driverPill != null))
        {
            _uiTickHandler = new Handler(Looper.MainLooper);
            ScheduleTelemetryTick();
        }
    }

    private enum SheetKind { Camera, Hud, Systems }

    private void ToggleExclusiveSheet(SheetKind kind)
    {
        bool nextCam = kind == SheetKind.Camera && !_camOpen;
        bool nextHud = kind == SheetKind.Hud && !_hudSheetOpen;
        bool nextSys = kind == SheetKind.Systems && !_systemsOpen;

        _camOpen = nextCam;
        _hudSheetOpen = nextHud;
        _systemsOpen = nextSys;

        MpvMotion.AnimateVisibility(_cameraSheet, _camOpen, offsetDpY: -10f);
        MpvMotion.AnimateVisibility(_hudSheet, _hudSheetOpen, offsetDpY: -10f);
        MpvMotion.AnimateVisibility(_systemsSheet, _systemsOpen, offsetDpY: -12f);

        UpdateMorphCircle(_camToggleBtn, _camOpen, _pal.Primary);
        UpdateMorphCircle(_hudToggleBtn, _hudSheetOpen, _pal.Primary);
        UpdateMorphCircle(_sysToggleBtn, _systemsOpen, _pal.Primary);
    }

    private void ToggleKeyboard()
    {
        _keyboardVisible = !_keyboardVisible;
        MpvMotion.AnimateVisibility(_keyboardOverlay, _keyboardVisible, offsetDpY: 22f, durationMs: 260);
        UpdateMorphCircle(_kbToggleBtn, _keyboardVisible, _pal.Primary);
        if (!_keyboardVisible)
            ReleaseAllStickyModifiers();
    }

    private LinearLayout BuildCameraSheet(Context ctx)
    {
        var sheet = CreateGlassContainer(ctx, Orientation.Vertical, 22f);
        sheet.SetPadding(Dp(12), Dp(10), Dp(12), Dp(10));
        sheet.AddView(MpvComponents.MakeText(ctx, "CAMERAS", 10.5f, _pal.Primary, MpvThemeEngine.DisplayBold));

        var r1 = CreateRow(ctx);
        r1.SetPadding(0, Dp(6), 0, Dp(4));
        AddHoldPill(ctx, r1, "CAB", UserCommand.CameraCab, _pal.SurfaceContainerHigh, 56, 36, 11f); AddGapRight(r1.GetChildAt(r1.ChildCount - 1)!, 4);
        AddHoldPill(ctx, r1, "3D CAB", UserCommand.CameraToggleThreeDimensionalCab, _pal.Primary, 66, 36, 10.5f, true); AddGapRight(r1.GetChildAt(r1.ChildCount - 1)!, 4);
        AddHoldPill(ctx, r1, "EXT", UserCommand.CameraOutsideFront, _pal.SurfaceContainerHigh, 56, 36, 11f); AddGapRight(r1.GetChildAt(r1.ChildCount - 1)!, 4);
        AddHoldPill(ctx, r1, "REAR", UserCommand.CameraOutsideRear, _pal.SurfaceContainerHigh, 58, 36, 11f);
        sheet.AddView(r1);

        var r2 = CreateRow(ctx);
        r2.SetPadding(0, 0, 0, Dp(4));
        AddHoldPill(ctx, r2, "TRACK", UserCommand.CameraTrackside, _pal.SurfaceContainerHigh, 60, 34, 10.5f); AddGapRight(r2.GetChildAt(r2.ChildCount - 1)!, 4);
        AddHoldPill(ctx, r2, "PASS", UserCommand.CameraPassenger, _pal.SurfaceContainerHigh, 56, 34, 10.5f); AddGapRight(r2.GetChildAt(r2.ChildCount - 1)!, 4);
        AddHoldPill(ctx, r2, "HEAD", UserCommand.CameraHeadOutForward, _pal.SurfaceContainerHigh, 58, 34, 10.5f); AddGapRight(r2.GetChildAt(r2.ChildCount - 1)!, 4);
        AddHoldPill(ctx, r2, "FREE", UserCommand.CameraFree, _pal.SurfaceContainerHigh, 54, 34, 10.5f);
        sheet.AddView(r2);

        var r3 = CreateRow(ctx);
        AddHoldPill(ctx, r3, "CAR −", UserCommand.CameraCarPrevious, _pal.SurfaceContainerHigh, 58, 32, 10.5f); AddGapRight(r3.GetChildAt(r3.ChildCount - 1)!, 4);
        AddHoldPill(ctx, r3, "CAR +", UserCommand.CameraCarNext, _pal.SurfaceContainerHigh, 58, 32, 10.5f); AddGapRight(r3.GetChildAt(r3.ChildCount - 1)!, 4);
        AddHoldPill(ctx, r3, "AI", UserCommand.CameraJumpingTrains, _pal.SurfaceContainerHigh, 42, 32, 10.5f); AddGapRight(r3.GetChildAt(r3.ChildCount - 1)!, 4);
        AddHoldPill(ctx, r3, "FIT", UserCommand.CameraToggleLetterboxCab, _pal.SurfaceContainerHigh, 42, 32, 10.5f); AddGapRight(r3.GetChildAt(r3.ChildCount - 1)!, 4);
        AddHoldPill(ctx, r3, "RST", UserCommand.CameraReset, _pal.SurfaceContainerHigh, 44, 32, 10.5f);
        sheet.AddView(r3);

        // Camera POSITION movement (3D cab + coach views): hold to glide along the
        // viewpoint axes. Same commands the desktop numpad/mouse-wheel use.
        var r4 = CreateRow(ctx);
        AddHoldPill(ctx, r4, "BACK", UserCommand.CameraZoomOut, _pal.SurfaceContainerHigh, 56, 32, 10.5f); AddGapRight(r4.GetChildAt(r4.ChildCount - 1)!, 4);
        AddHoldPill(ctx, r4, "FWD", UserCommand.CameraZoomIn, _pal.SurfaceContainerHigh, 52, 32, 10.5f); AddGapRight(r4.GetChildAt(r4.ChildCount - 1)!, 4);
        AddHoldPill(ctx, r4, "UP", UserCommand.CameraRotateUp, _pal.SurfaceContainerHigh, 46, 32, 10.5f); AddGapRight(r4.GetChildAt(r4.ChildCount - 1)!, 4);
        AddHoldPill(ctx, r4, "DOWN", UserCommand.CameraRotateDown, _pal.SurfaceContainerHigh, 58, 32, 10.5f);
        sheet.AddView(r4);
        return sheet;
    }

    private LinearLayout BuildHudSheet(Context ctx)
    {
        var sheet = CreateGlassContainer(ctx, Orientation.Vertical, 22f);
        sheet.SetPadding(Dp(12), Dp(10), Dp(12), Dp(10));
        sheet.AddView(MpvComponents.MakeText(ctx, "SIMULATOR WINDOWS", 10.5f, _pal.Primary, MpvThemeEngine.DisplayBold));

        var r1 = CreateRow(ctx);
        r1.SetPadding(0, Dp(6), 0, Dp(4));
        AddHoldPill(ctx, r1, "F1 Help", UserCommand.DisplayHelpWindow, _pal.SurfaceContainerHigh, 72, 36, 11f); AddGapRight(r1.GetChildAt(r1.ChildCount - 1)!, 4);
        AddHoldPill(ctx, r1, "F4 Track", UserCommand.DisplayTrackMonitorWindow, _pal.Primary, 76, 36, 11f, true); AddGapRight(r1.GetChildAt(r1.ChildCount - 1)!, 4);
        AddHoldPill(ctx, r1, "F5 Drive", UserCommand.DisplayTrainDrivingWindow, _pal.Primary, 74, 36, 11f, true);
        sheet.AddView(r1);

        var r2 = CreateRow(ctx);
        r2.SetPadding(0, 0, 0, Dp(4));
        AddHoldPill(ctx, r2, "F8 Switch", UserCommand.DisplaySwitchWindow, _pal.SurfaceContainerHigh, 78, 34, 10.5f); AddGapRight(r2.GetChildAt(r2.ChildCount - 1)!, 4);
        AddHoldPill(ctx, r2, "F9 Ops", UserCommand.DisplayTrainOperationsWindow, _pal.SurfaceContainerHigh, 68, 34, 10.5f); AddGapRight(r2.GetChildAt(r2.ChildCount - 1)!, 4);
        AddHoldPill(ctx, r2, "F10 Next", UserCommand.DisplayNextStationWindow, _pal.SurfaceContainerHigh, 76, 34, 10.5f);
        sheet.AddView(r2);

        var r3 = CreateRow(ctx);
        AddHoldPill(ctx, r3, "STN F6", UserCommand.DisplayStationLabels, _pal.SurfaceContainerHigh, 64, 32, 10f); AddGapRight(r3.GetChildAt(r3.ChildCount - 1)!, 4);
        AddHoldPill(ctx, r3, "CAR F7", UserCommand.DisplayCarLabels, _pal.SurfaceContainerHigh, 64, 32, 10f); AddGapRight(r3.GetChildAt(r3.ChildCount - 1)!, 4);
        AddHoldPill(ctx, r3, "FORCES", UserCommand.DisplayTrainForcesWindow, _pal.SurfaceContainerHigh, 64, 32, 10f); AddGapRight(r3.GetChildAt(r3.ChildCount - 1)!, 4);
        AddHoldPill(ctx, r3, "ENTER", Keys.Enter, _pal.Info, 60, 32, 10f);
        sheet.AddView(r3);
        return sheet;
    }

    private LinearLayout BuildSystemsSheet(Context ctx, out TextView headerMeta, out Button pantoHero, out Button battHero)
    {
        var drawer = CreateGlassContainer(ctx, Orientation.Vertical, 24f);
        drawer.SetPadding(Dp(14), Dp(10), Dp(14), Dp(12));

        var hdr = CreateRow(ctx);
        hdr.SetGravity(GravityFlags.CenterVertical);
        hdr.SetPadding(0, 0, 0, Dp(8));
        var title = MpvComponents.MakeText(ctx, "CAB SYSTEMS", 11.5f * _uiScale, _pal.OnSurface, MpvThemeEngine.DisplayBold);
        title.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(16) };
        hdr.AddView(title);
        headerMeta = MpvComponents.MakeText(ctx, "0 km/h · IDLE", 10.5f * _uiScale, _pal.Primary, MpvThemeEngine.BodyBold, tabular: true);
        hdr.AddView(headerMeta);
        drawer.AddView(hdr);

        // Hero Control-Center Tiles
        var heroRow = CreateRow(ctx);
        heroRow.SetGravity(GravityFlags.CenterVertical);
        pantoHero = AddHoldPill(ctx, heroRow, "PANTO 1", UserCommand.ControlPantograph1, _pal.SurfaceContainerHigh, 84, 54, 11f);
        AddGapRight(pantoHero, 5);
        battHero = AddHoldPill(ctx, heroRow, "BATT +", UserCommand.ControlBatterySwitchClose, _pal.SurfaceContainerHigh, 84, 54, 11f);
        AddGapRight(battHero, 6);

        var c1 = CreateCol(ctx);
        var p2 = AddHoldPill(ctx, c1, "PANTO 2", UserCommand.ControlPantograph2, _pal.SurfaceContainerHigh, 66, 26, 9.5f); AddGapBottom(p2, 3);
        AddHoldPill(ctx, c1, "BATT −", UserCommand.ControlBatterySwitchOpen, _pal.SurfaceContainerHigh, 66, 26, 9.5f);
        AddGapRight(c1, 4);
        heroRow.AddView(c1);

        var c2 = CreateCol(ctx);
        var bldj = AddHoldPill(ctx, c2, "BLDJ", UserCommand.ControlCircuitBreakerClosingAuthorization, _pal.Secondary, 60, 26, 9.5f, true); AddGapBottom(bldj, 3);
        AddHoldPill(ctx, c2, "DIESEL", UserCommand.ControlDieselPlayer, _pal.Success, 60, 26, 9.5f, true);
        AddGapRight(c2, 4);
        heroRow.AddView(c2);

        var c3 = CreateCol(ctx);
        var cbC = AddHoldPill(ctx, c3, "CB CLS", UserCommand.ControlCircuitBreakerClosingOrder, _pal.Success, 60, 26, 9.5f, true); AddGapBottom(cbC, 3);
        AddHoldPill(ctx, c3, "CB OPN", UserCommand.ControlCircuitBreakerOpeningOrder, _pal.Danger, 60, 26, 9.5f, true);
        AddGapRight(c3, 4);
        heroRow.AddView(c3);

        var c4 = CreateCol(ctx);
        var cabSw = AddHoldPill(ctx, c4, "CAB SW", UserCommand.GameChangeCab, _pal.Info, 62, 26, 9.5f, true); AddGapBottom(cabSw, 3);
        AddHoldPill(ctx, c4, "3D CAM+", UserCommand.CameraChange3DCabViewPoint, _pal.SurfaceContainerHigh, 62, 26, 9.5f);
        heroRow.AddView(c4);
        drawer.AddView(heroRow);

        var scroll = new HorizontalScrollView(ctx) { HorizontalScrollBarEnabled = false };
        scroll.SetPadding(0, Dp(6), 0, 0);
        var stack = CreateCol(ctx);

        void AddCmdPair(LinearLayout row, string lbl, UserCommand cmd, Color tint, int w = 56)
        {
            var b = AddHoldPill(ctx, row, lbl, cmd, tint, w, 30, 9.8f);
            AddGapRight(b, 4);
        }

        var locoRow = CreateRow(ctx);
        locoRow.SetPadding(0, 0, 0, Dp(4));
        AddCmdPair(locoRow, "GEAR +", UserCommand.ControlGearUp, _pal.Info, 56);
        AddCmdPair(locoRow, "GEAR −", UserCommand.ControlGearDown, _pal.SurfaceContainerHigh, 56);
        AddCmdPair(locoRow, "INIT BRK", UserCommand.ControlInitializeBrakes, _pal.Warning, 66);
        AddCmdPair(locoRow, "Q-REL", UserCommand.ControlBrakeQuickRelease, _pal.SurfaceContainerHigh, 54);
        AddCmdPair(locoRow, "OVRCHG", UserCommand.ControlBrakeOvercharge, _pal.SurfaceContainerHigh, 60);
        AddCmdPair(locoRow, "DOOR L", UserCommand.ControlDoorLeft, _pal.Info, 58);
        AddCmdPair(locoRow, "DOOR R", UserCommand.ControlDoorRight, _pal.Info, 58);
        AddCmdPair(locoRow, "ALERT", UserCommand.ControlAlerter, _pal.Warning, 52);
        AddCmdPair(locoRow, "COCKS", UserCommand.ControlCylinderCocks, _pal.SurfaceContainerHigh, 54);
        AddCmdPair(locoRow, "BLOW +", UserCommand.ControlBlowerIncrease, _pal.SurfaceContainerHigh, 56);
        AddCmdPair(locoRow, "INJ 1", UserCommand.ControlInjector1, _pal.SurfaceContainerHigh, 50);
        AddCmdPair(locoRow, "FIRE", UserCommand.ControlFiring, _pal.Danger, 46);
        stack.AddView(locoRow);

        var navRow = CreateRow(ctx);
        AddCmdPair(navRow, "SW FWD", UserCommand.GameSwitchAhead, _pal.Info, 58);
        AddCmdPair(navRow, "SW REV", UserCommand.GameSwitchBehind, _pal.Info, 58);
        AddCmdPair(navRow, "SIG TAB", UserCommand.GameClearSignalForward, _pal.Warning, 60);
        AddCmdPair(navRow, "MANUAL", UserCommand.GameSwitchManualMode, _pal.Warning, 60);
        AddCmdPair(navRow, "SAVE F2", UserCommand.GameSave, _pal.Success, 60);
        AddCmdPair(navRow, "AUTO AI", UserCommand.GameAutopilotMode, _pal.Secondary, 60);
        AddCmdPair(navRow, "WX CHG", UserCommand.DebugWeatherChange, _pal.SurfaceContainerHigh, 56);
        AddCmdPair(navRow, "TIME +", UserCommand.DebugClockForwards, _pal.SurfaceContainerHigh, 54);
        AddCmdPair(navRow, "TIME −", UserCommand.DebugClockBackwards, _pal.SurfaceContainerHigh, 54);
        AddCmdPair(navRow, "DPU", UserCommand.DisplayTrainDpuWindow, _pal.SurfaceContainerHigh, 44);
        AddCmdPair(navRow, "TRNS", UserCommand.DisplayTrainListWindow, _pal.SurfaceContainerHigh, 48);
        AddCmdPair(navRow, "CMPS", UserCommand.DisplayCompassWindow, _pal.SurfaceContainerHigh, 48);
        AddCmdPair(navRow, "CC +", UserCommand.ControlSpeedRegulatorSelectedSpeedIncrease, _pal.Info, 48);
        AddCmdPair(navRow, "CC −", UserCommand.ControlSpeedRegulatorSelectedSpeedDecrease, _pal.SurfaceContainerHigh, 48);
        AddCmdPair(navRow, "REFILL", UserCommand.ControlRefill, _pal.Success, 54);
        AddCmdPair(navRow, "ODO", UserCommand.ControlOdoMeterShowHide, _pal.SurfaceContainerHigh, 46);
        AddCmdPair(navRow, "TT CW", UserCommand.ControlTurntableClockwise, _pal.SurfaceContainerHigh, 50);
        stack.AddView(navRow);

        scroll.AddView(stack);
        drawer.AddView(scroll);
        return drawer;
    }

    private Button CreateEmerButton(Context ctx)
    {
        var btn = CreateStyledButton(ctx, "EMER", _pal.Danger, 58, 36, 10.5f, isTinted: true);
        btn.Touch += (_, e) =>
        {
            var action = e.Event?.ActionMasked;
            if (action == MotionEventActions.Down || action == MotionEventActions.PointerDown)
            {
                MpvMotion.AnimatePressDown(btn, 0.91f);
                try { btn.PerformHapticFeedback(FeedbackConstants.LongPress); } catch { }
                if (!ControlLayoutPreferences.EmerHoldToTrigger)
                {
                    UserInput.SetTouchCommand(UserCommand.ControlEmergencyPushButton, true);
                    UserInput.PulseTouchCommand(UserCommand.ControlEmergencyPushButton);
                }
                else
                {
                    _emerHoldActive = true;
                    ShowAlert("HOLD EMER…", _pal.Danger, Color.White);
                    _emerHandler ??= Looper.MainLooper != null ? new Handler(Looper.MainLooper) : null;
                    _emerRunnable = new Java.Lang.Runnable(() =>
                    {
                        if (_emerHoldActive)
                        {
                            UserInput.SetTouchCommand(UserCommand.ControlEmergencyPushButton, true);
                            UserInput.PulseTouchCommand(UserCommand.ControlEmergencyPushButton);
                            ShowAlert("EMERGENCY BRAKE", _pal.Danger, Color.White);
                        }
                    });
                    _emerHandler?.PostDelayed(_emerRunnable, _emerHoldMs);
                }
            }
            else if (action == MotionEventActions.Up || action == MotionEventActions.PointerUp || action == MotionEventActions.Cancel)
            {
                _emerHoldActive = false;
                if (_emerRunnable != null) _emerHandler?.RemoveCallbacks(_emerRunnable);
                UserInput.SetTouchCommand(UserCommand.ControlEmergencyPushButton, false);
                MpvMotion.AnimatePressRelease(btn);
            }
            e.Handled = true;
        };
        return btn;
    }

    private long _lastSysStatTick;
    private long _cachedRamMb;
    private long _cachedVramMb;
    private string _cachedThermal = "OK";
    private bool _lastFillIsDyn;

    private void ScheduleTelemetryTick()
    {
        if (_uiTickHandler == null) return;
        _uiTickHandler.PostDelayed(() =>
        {
            if (IsAttachedToWindow)
            {
                if (_perfManager != null && _telemetryPill != null)
                {
                    long now = global::System.Environment.TickCount64;
                    if (now - _lastSysStatTick >= 2000)
                    {
                        _lastSysStatTick = now;
                        _cachedRamMb = AndroidPerformanceManager.GetProcessRamMb();
                        _cachedVramMb = AndroidPerformanceManager.GetTextureVramMb();
                        string tLabel = _perfManager.GetThermalLabel();
                        float headroom = _perfManager.LatestThermalHeadroom;
                        _cachedThermal = float.IsFinite(headroom) ? $"{tLabel} {headroom:F2}" : tLabel;
                    }
                    float fps = _perfManager.LatestFps;
                    float ms = _perfManager.LatestFrameMs;
                    string memLabel = _cachedVramMb > 0 ? $"{_cachedRamMb}MB · {_cachedVramMb}MB" : $"{_cachedRamMb}MB";
                    _telemetryPill.Text = $"{fps:F0} FPS · {ms:F1}ms · {memLabel} · {_cachedThermal}";
                    _telemetryPill.SetTextColor(fps >= 28f ? _pal.Success : (fps >= 18f ? _pal.Warning : _pal.Danger));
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
                                ? train.AllowedMaxSpeedMpS * factor : 0f;
                            string rev = loco.Direction == ORTS.Common.Direction.Forward ? "FWD"
                                : loco.Direction == ORTS.Common.Direction.Reverse ? "REV" : "N";
                            float thr = Math.Clamp(loco.ThrottlePercent, 0f, 100f);
                            float dyn = Math.Clamp(loco.DynamicBrakePercent, 0f, 100f);
                            string powerStr = dyn > 0.5f ? $"DYN {dyn:F0}%" : (thr > 0.5f ? $"THR {thr:F0}%" : "IDLE");
                            string limStr = lim > 0f ? $"/{lim:F0}" : "";
                            string brkStr = loco.BrakeSystem != null
                                ? $" · BP {loco.BrakeSystem.BrakeLine1PressurePSI:F0} BC {loco.BrakeSystem.GetCylPressurePSI():F0}"
                                : "";
                            float grad = -loco.CurrentElevationPercent;
                            string gradStr = Math.Abs(grad) >= 0.1f ? $" · {grad:+0.0;-0.0}%" : "";

                            _driverPill.Text = $"{spd:F1}{limStr} {unit} · {rev}{brkStr}{gradStr}";
                            bool speeding = lim > 0f && spd > lim + 2f;
                            _driverPill.SetTextColor((loco.WheelSlip || loco.WheelSlipWarning) ? _pal.Warning : (speeding ? _pal.Danger : _pal.OnSurface));

                            if (_sysHeaderMeta != null)
                                _sysHeaderMeta.Text = $"{spd:F0} {unit} · {powerStr}";

                            // Transient alert pill in open windshield
                            if (!_emerHoldActive)
                            {
                                string nextAlert = viewer.Simulator.Paused ? "PAUSED"
                                    : loco.WheelSlip ? "WHEEL SLIP!"
                                    : loco.WheelSlipWarning ? "SLIP WARNING"
                                    : speeding ? $"OVER LIMIT ({lim:F0})"
                                    : string.Empty;
                                if (nextAlert != _lastAlertText)
                                {
                                    _lastAlertText = nextAlert;
                                    if (string.IsNullOrEmpty(nextAlert))
                                        HideAlert();
                                    else
                                        ShowAlert(nextAlert, speeding || loco.WheelSlip ? _pal.Danger : _pal.Warning, Color.ParseColor("#161217"));
                                }
                            }

                            // Update read-only Power display bar via GPU ScaleX (zero layout passes)
                            bool isDyn = dyn > 0.5f;
                            float pct = isDyn ? dyn : thr;
                            if (Math.Abs(pct - _lastPowerVal) >= 0.5f || isDyn != _lastPowerIsDyn)
                            {
                                _lastPowerVal = pct;
                                _lastPowerIsDyn = isDyn;
                                _powerReadoutText.Text = pct < 0.5f ? "IDLE" : (isDyn ? $"DYN {pct:F0}%" : $"THR {pct:F0}%");
                                _powerReadoutText.SetTextColor(pct < 0.5f ? _pal.OnSurfaceVariant : (isDyn ? _pal.Info : _pal.Warning));
                                _powerFillBar.PivotX = 0f;
                                _powerFillBar.ScaleX = pct / 100f;
                                if (isDyn != _lastFillIsDyn)
                                {
                                    _lastFillIsDyn = isDyn;
                                    _powerFillBar.Background = MpvShapes.Rounded(Context!, MpvThemeEngine.WithAlpha(isDyn ? _pal.Info : _pal.Success, 0.45f), MpvShapes.PillDp);
                                }
                            }

                            int dir = (int)loco.Direction;
                            if (dir != _lastRevDir)
                            {
                                _lastRevDir = dir;
                                StyleButton(_revFwdBtn, _pal.Info, loco.Direction == ORTS.Common.Direction.Forward);
                                StyleButton(_revNeutBtn, _pal.SurfaceContainerHighest, loco.Direction == ORTS.Common.Direction.N);
                                StyleButton(_revRevBtn, _pal.Warning, loco.Direction == ORTS.Common.Direction.Reverse);
                            }

                            bool paused = viewer.Simulator.Paused;
                            if (paused != _lastPausedState)
                            {
                                _lastPausedState = paused;
                                if (_pauseToggleBtn != null)
                                {
                                    if (_pauseToggleBtn.GetChildAt(0) is ImageView piv)
                                        piv.SetImageResource(paused ? Resource.Drawable.ic_mpvrx_play : Resource.Drawable.ic_mpvrx_pause);
                                    UpdateMorphCircle(_pauseToggleBtn, paused, _pal.Warning);
                                }
                            }

                            bool lgt = loco.Headlight > 0;
                            if (lgt != _lastLightState) { _lastLightState = lgt; if (_lightBtn != null) UpdateMorphCircle(_lightBtn, lgt, _pal.Warning); }

                            if (loco is MSTSLocomotive mstsLoco)
                            {
                                bool snd = mstsLoco.Sander;
                                if (snd != _lastSandState) { _lastSandState = snd; if (_sandBtn != null) UpdateMorphCircle(_sandBtn, snd, _pal.Info); }

                                bool bel = mstsLoco.Bell;
                                if (bel != _lastBellState) { _lastBellState = bel; if (_bellBtn != null) UpdateMorphCircle(_bellBtn, bel, _pal.Warning); }

                                bool wpr = mstsLoco.Wiper;
                                if (wpr != _lastWiperState) { _lastWiperState = wpr; if (_wiperBtn != null) UpdateMorphCircle(_wiperBtn, wpr, _pal.Info); }

                                bool pantoUp = mstsLoco.Pantographs != null &&
                                    (mstsLoco.Pantographs.State == PantographState.Up || mstsLoco.Pantographs.State == PantographState.Raising);
                                if (pantoUp != _lastPantoState) { _lastPantoState = pantoUp; StyleButton(_pantoHeroBtn, _pal.Info, pantoUp); }

                                bool battOn = mstsLoco.LocomotivePowerSupply?.BatterySwitch?.On ?? false;
                                if (battOn != _lastBattState) { _lastBattState = battOn; StyleButton(_battHeroBtn, _pal.Success, battOn); }
                            }
                        }
                    }
                    catch { }
                }
                ScheduleTelemetryTick();
            }
        }, 250);
    }

    private void ShowAlert(string text, Color bg, Color fg)
    {
        if (_alertPill == null) return;
        _alertPill.Text = text;
        _alertPill.SetTextColor(fg);
        _alertPill.Background = MpvShapes.Rounded(Context!, bg, MpvShapes.PillDp);
        MpvMotion.AnimateVisibility(_alertPill, true, offsetDpY: -8f, durationMs: 220);
    }

    private void HideAlert()
    {
        if (_alertPill == null) return;
        MpvMotion.AnimateVisibility(_alertPill, false, offsetDpY: -8f);
    }

    // =======================================================================
    // TRANSLUCENT CAPSULE FULL PC KEYBOARD (mpvRx styling)
    // =======================================================================

    private LinearLayout BuildTranslucentKeyboard(Context ctx)
    {
        var kb = CreateGlassContainer(ctx, Orientation.Vertical, 20f);
        int p = Dp(7);
        kb.SetPadding(p, p, p, p);
        const int h = 32;

        void AddKey(LinearLayout row, string lbl, Keys key, Color? tint = null, int w = 34)
        {
            var btn = CreateStyledButton(ctx, lbl, tint ?? _pal.SurfaceContainerHigh, w, h, 9.5f, false);
            btn.Touch += (_, e) =>
            {
                var act = e.Event?.ActionMasked;
                if (act == MotionEventActions.Down || act == MotionEventActions.PointerDown)
                {
                    UserInput.SetVirtualKey(key, true);
                    UserInput.PulseVirtualKey(key);
                    MpvMotion.AnimatePressDown(btn, 0.90f);
                }
                else if (act == MotionEventActions.Up || act == MotionEventActions.PointerUp || act == MotionEventActions.Cancel)
                {
                    UserInput.SetVirtualKey(key, false);
                    MpvMotion.AnimatePressRelease(btn);
                    ReleaseAllStickyModifiers();
                }
                e.Handled = true;
            };
            AddGapRight(btn, 3);
            row.AddView(btn);
        }

        void AddMod(LinearLayout row, string lbl, ModifierKind kind, int w)
        {
            var btn = CreateStyledButton(ctx, lbl, _pal.SurfaceContainerHighest, w, h, 9.2f, false);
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
                        foreach (var b in _shiftButtons) StyleButton(b, _pal.Primary, _shiftLatched);
                        break;
                    case ModifierKind.Ctrl:
                        _ctrlLatched = !_ctrlLatched;
                        UserInput.SetVirtualKey(Keys.LeftControl, _ctrlLatched);
                        foreach (var b in _ctrlButtons) StyleButton(b, _pal.Primary, _ctrlLatched);
                        break;
                    case ModifierKind.Alt:
                        _altLatched = !_altLatched;
                        UserInput.SetVirtualKey(Keys.LeftAlt, _altLatched);
                        foreach (var b in _altButtons) StyleButton(b, _pal.Primary, _altLatched);
                        break;
                }
            };
            AddGapRight(btn, 3);
            row.AddView(btn);
        }

        var r1 = CreateRow(ctx); AddGapBottom(r1, 3);
        AddKey(r1, "ESC", Keys.Escape, _pal.Warning, 36);
        foreach (var (l, k) in new[] { ("F1", Keys.F1), ("F2", Keys.F2), ("F3", Keys.F3), ("F4", Keys.F4), ("F5", Keys.F5), ("F6", Keys.F6), ("F7", Keys.F7), ("F8", Keys.F8), ("F9", Keys.F9), ("F10", Keys.F10), ("F11", Keys.F11), ("F12", Keys.F12) })
            AddKey(r1, l, k, null, 33);
        AddKey(r1, "PAUSE", Keys.Pause, _pal.Success, 46);
        AddKey(r1, "DEL", Keys.Delete, _pal.Danger, 36);
        kb.AddView(r1);

        var r2 = CreateRow(ctx); AddGapBottom(r2, 3);
        AddKey(r2, "`", Keys.OemTilde, null, 30);
        foreach (var (l, k) in new[] { ("1", Keys.D1), ("2", Keys.D2), ("3", Keys.D3), ("4", Keys.D4), ("5", Keys.D5), ("6", Keys.D6), ("7", Keys.D7), ("8", Keys.D8), ("9", Keys.D9), ("0", Keys.D0), ("-", Keys.OemMinus), ("=", Keys.OemPlus) })
            AddKey(r2, l, k, null, 34);
        AddKey(r2, "BKSP", Keys.Back, _pal.SurfaceContainerHighest, 48);
        AddKey(r2, "HOME", Keys.Home, _pal.SurfaceContainerHighest, 42);
        AddKey(r2, "PGUP", Keys.PageUp, _pal.SurfaceContainerHighest, 42);
        kb.AddView(r2);

        var r3 = CreateRow(ctx); AddGapBottom(r3, 3);
        AddKey(r3, "TAB", Keys.Tab, _pal.SurfaceContainerHighest, 42);
        foreach (var (l, k) in new[] { ("Q", Keys.Q), ("W", Keys.W), ("E", Keys.E), ("R", Keys.R), ("T", Keys.T), ("Y", Keys.Y), ("U", Keys.U), ("I", Keys.I), ("O", Keys.O), ("P", Keys.P), ("[", Keys.OemOpenBrackets), ("]", Keys.OemCloseBrackets), ("\\", Keys.OemBackslash) })
            AddKey(r3, l, k, null, 33);
        AddKey(r3, "END", Keys.End, _pal.SurfaceContainerHighest, 40);
        AddKey(r3, "PGDN", Keys.PageDown, _pal.SurfaceContainerHighest, 40);
        kb.AddView(r3);

        var r4 = CreateRow(ctx); AddGapBottom(r4, 3);
        AddKey(r4, "CAPS", Keys.CapsLock, _pal.SurfaceContainerHighest, 44);
        foreach (var (l, k) in new[] { ("A", Keys.A), ("S", Keys.S), ("D", Keys.D), ("F", Keys.F), ("G", Keys.G), ("H", Keys.H), ("J", Keys.J), ("K", Keys.K), ("L", Keys.L), (";", Keys.OemSemicolon), ("'", Keys.OemQuotes) })
            AddKey(r4, l, k, null, 34);
        AddKey(r4, "ENTER", Keys.Enter, _pal.Info, 56);
        AddKey(r4, "↑", Keys.Up, _pal.Primary, 36);
        kb.AddView(r4);

        var r5 = CreateRow(ctx); AddGapBottom(r5, 3);
        AddMod(r5, "SHIFT", ModifierKind.Shift, 54);
        foreach (var (l, k) in new[] { ("Z", Keys.Z), ("X", Keys.X), ("C", Keys.C), ("V", Keys.V), ("B", Keys.B), ("N", Keys.N), ("M", Keys.M), (",", Keys.OemComma), (".", Keys.OemPeriod), ("/", Keys.OemQuestion) })
            AddKey(r5, l, k, null, 34);
        AddMod(r5, "SHIFT", ModifierKind.Shift, 50);
        AddKey(r5, "←", Keys.Left, _pal.Primary, 36);
        AddKey(r5, "↓", Keys.Down, _pal.Primary, 36);
        AddKey(r5, "→", Keys.Right, _pal.Primary, 36);
        kb.AddView(r5);

        var r6 = CreateRow(ctx);
        AddMod(r6, "CTRL", ModifierKind.Ctrl, 48);
        AddMod(r6, "ALT", ModifierKind.Alt, 42);
        AddKey(r6, "SPACE", Keys.Space, null, 138);
        AddMod(r6, "ALT", ModifierKind.Alt, 42);
        AddMod(r6, "CTRL", ModifierKind.Ctrl, 48);
        AddKey(r6, "NP0", Keys.NumPad0, _pal.SurfaceContainerHighest, 34);
        AddKey(r6, "NP2", Keys.NumPad2, _pal.SurfaceContainerHighest, 34);
        AddKey(r6, "NP4", Keys.NumPad4, _pal.SurfaceContainerHighest, 34);
        AddKey(r6, "NP6", Keys.NumPad6, _pal.SurfaceContainerHighest, 34);
        AddKey(r6, "NP8", Keys.NumPad8, _pal.SurfaceContainerHighest, 34);
        var hideBtn = CreateStyledButton(ctx, "HIDE", _pal.Danger, 48, h, 9.5f, true);
        hideBtn.Click += (_, _) => ToggleKeyboard();
        r6.AddView(hideBtn);
        kb.AddView(r6);

        return kb;
    }

    private enum ModifierKind { Shift, Ctrl, Alt }

    private void ReleaseAllStickyModifiers()
    {
        if (_shiftLatched) { _shiftLatched = false; UserInput.SetVirtualKey(Keys.LeftShift, false); foreach (var b in _shiftButtons) StyleButton(b, _pal.SurfaceContainerHighest, false); }
        if (_ctrlLatched) { _ctrlLatched = false; UserInput.SetVirtualKey(Keys.LeftControl, false); foreach (var b in _ctrlButtons) StyleButton(b, _pal.SurfaceContainerHighest, false); }
        if (_altLatched) { _altLatched = false; UserInput.SetVirtualKey(Keys.LeftAlt, false); foreach (var b in _altButtons) StyleButton(b, _pal.SurfaceContainerHighest, false); }
    }

    // =======================================================================
    // GLASS / MORPHING COMPONENT FACTORIES
    // =======================================================================

    private LinearLayout CreateGlassContainer(Context ctx, Orientation orientation, float cornerDp)
    {
        var box = new LinearLayout(ctx) { Orientation = orientation };
        box.Background = MakeGlassPillBg(ctx, null, cornerDp);
        return box;
    }

    private Drawable MakeGlassPillBg(Context ctx, Color? tintOverride, float cornerDp)
    {
        Color tint = tintOverride ?? MpvThemeEngine.WithAlpha(_pal.SurfaceContainer, MpvThemeEngine.GlassEnabled ? 0.56f * _opacityLevel : 0.78f * _opacityLevel);
        return MpvShapes.GlassSurface(ctx, cornerDp, tint, _opacityLevel, forceBorder: true);
    }

    private FrameLayout CreateGlassCircleIcon(Context ctx, int iconResId, int sizeDp, int iconDp, Color iconTint, Color? containerOverride = null)
    {
        var box = new FrameLayout(ctx)
        {
            Clickable = true,
            Focusable = true
        };
        int px = DpS(sizeDp);
        box.LayoutParameters = new LinearLayout.LayoutParams(px, px);
        Color fill = containerOverride ?? MpvThemeEngine.WithAlpha(_pal.SurfaceContainerHigh, (MpvThemeEngine.GlassEnabled ? 0.58f : 0.78f) * _opacityLevel);
        Color border = MpvThemeEngine.WithAlpha(Color.White, MpvThemeEngine.GlassBorderEnabled ? 0.22f : 0f);
        var morph = new MpvShapes.MorphingControlDrawable(ctx, fill, border, 0.50f, 1f, MpvThemeEngine.GlassEnabled);
        box.Background = MpvShapes.WithRipple(morph, MpvThemeEngine.WithAlpha(_pal.Primary, 0.28f));
        box.Tag = morph;

        var iv = new ImageView(ctx);
        iv.SetImageResource(iconResId);
        iv.ImageTintList = ColorStateList.ValueOf(iconTint);
        int ipx = DpS(iconDp);
        iv.LayoutParameters = new LayoutParams(ipx, ipx, GravityFlags.Center);
        box.AddView(iv);

        MpvMotion.AttachPressFeedback(box, 0.92f, haptics: true);
        return box;
    }

    private void UpdateMorphCircle(FrameLayout box, bool active, Color activeAccent)
    {
        Color activeFill = MpvThemeEngine.WithAlpha(activeAccent, 0.34f + 0.30f * _opacityLevel);
        Color idleFill = MpvThemeEngine.WithAlpha(_pal.SurfaceContainerHigh, (MpvThemeEngine.GlassEnabled ? 0.58f : 0.78f) * _opacityLevel);
        MpvComponents.SetMorphButtonActive(box, active, activeFill, activeAccent, idleFill, _pal.OnSurface, MpvThemeEngine.GlassEnabled);
    }

    private Button CreateStyledButton(Context ctx, string label, Color accent, int widthDp, int heightDp, float textSp, bool isTinted)
    {
        var btn = new Button(ctx)
        {
            Text = label,
            TextSize = textSp * _uiScale
        };
        btn.Typeface = MpvThemeEngine.DisplayBold;
        btn.SetAllCaps(false);
        btn.SetIncludeFontPadding(false);
        btn.SetMinWidth(0);
        btn.SetMinHeight(0);
        btn.SetMinimumWidth(0);
        btn.SetMinimumHeight(0);
        btn.SetPadding(Dp(2), 0, Dp(2), 0);
        btn.LayoutParameters = new LinearLayout.LayoutParams(DpS(widthDp), DpS(heightDp));
        StyleButton(btn, accent, isTinted);
        return btn;
    }

    private void StyleButton(Button btn, Color accent, bool active)
    {
        Color fill = active
            ? MpvThemeEngine.WithAlpha(accent, Math.Clamp(0.45f + 0.38f * _opacityLevel, 0.4f, 0.92f))
            : MpvThemeEngine.WithAlpha(_pal.SurfaceContainerHigh, Math.Clamp(0.62f * _opacityLevel, 0.25f, 0.85f));
        Color stroke = active
            ? MpvThemeEngine.WithAlpha(MpvThemeEngine.Lighten(accent, 0.25f), 0.75f)
            : MpvThemeEngine.WithAlpha(Color.White, 0.16f);
        float radius = active ? 15f : 18f;
        var bg = MpvShapes.Rounded(Context!, fill, radius, stroke, active ? 1.5f : 1f);
        btn.Background = MpvShapes.WithRipple(bg, MpvThemeEngine.WithAlpha(Color.White, 0.28f));
        btn.SetTextColor(active ? MpvThemeEngine.AccessibleContentColor(fill) : _pal.OnSurface);
    }

    private Button CreateHoldPill(Context ctx, string label, UserCommand command, Color accent, int widthDp, int heightDp, float textSp, bool isTinted)
    {
        var btn = CreateStyledButton(ctx, label, accent, widthDp, heightDp, textSp, isTinted);
        AttachHoldCommand(btn, command);
        return btn;
    }

    /// <summary>
    /// Hold-pill with a centered glyph instead of text (ui/11 Phase D): same glass
    /// pill styling, hold-command behavior and haptics as AddHoldPill, plus an
    /// accessible content description. The power desk reads as railway glyphs
    /// (chevron up = increase, down = decrease; green throttle / red brakes)
    /// instead of "THR +/−" text.
    /// </summary>
    private View CreateHoldIconButton(Context ctx, int iconRes, string contentDesc, UserCommand command, Color accent, int widthDp, int heightDp, int iconDp, bool isTinted)
    {
        var pill = new FrameLayout(ctx)
        {
            Clickable = true,
            Focusable = true,
            ContentDescription = contentDesc,
        };
        // (ContentDescription + auto a11y focus is sufficient; SetImportantForAccessibility
        // is not bound in this API level's View binding.)
        pill.LayoutParameters = new LinearLayout.LayoutParams(DpS(widthDp), DpS(heightDp));

        Color fill = isTinted
            ? MpvThemeEngine.WithAlpha(accent, Math.Clamp(0.45f + 0.38f * _opacityLevel, 0.4f, 0.92f))
            : MpvThemeEngine.WithAlpha(_pal.SurfaceContainerHigh, Math.Clamp(0.62f * _opacityLevel, 0.25f, 0.85f));
        Color stroke = isTinted
            ? MpvThemeEngine.WithAlpha(MpvThemeEngine.Lighten(accent, 0.25f), 0.75f)
            : MpvThemeEngine.WithAlpha(Color.White, 0.16f);
        float radius = isTinted ? 15f : 18f;
        var bg = MpvShapes.Rounded(Context!, fill, radius, stroke, isTinted ? 1.5f : 1f);
        pill.Background = MpvShapes.WithRipple(bg, MpvThemeEngine.WithAlpha(Color.White, 0.28f));

        var iconTint = isTinted ? MpvThemeEngine.AccessibleContentColor(fill) : _pal.OnSurface;
        var icon = MpvComponents.MakeIcon(ctx, iconRes, iconDp, iconTint);
        icon.LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Center);
        pill.AddView(icon);

        AttachHoldCommand(pill, command);
        return pill;
    }

    private View AddHoldIconButton(Context ctx, LinearLayout parent, int iconRes, string contentDesc, UserCommand command, Color accent, int widthDp, int heightDp, int iconDp, bool isTinted)
    {
        var v = CreateHoldIconButton(ctx, iconRes, contentDesc, command, accent, widthDp, heightDp, iconDp, isTinted);
        parent.AddView(v);
        return v;
    }

    private Button AddHoldPill(Context ctx, LinearLayout parent, string label, UserCommand command, Color accent, int widthDp, int heightDp, float textSp, bool isTinted = false)
    {
        var btn = CreateHoldPill(ctx, label, command, accent, widthDp, heightDp, textSp, isTinted);
        parent.AddView(btn);
        return btn;
    }

    private void AddHoldPill(Context ctx, LinearLayout parent, string label, Keys key, Color accent, int widthDp, int heightDp, float textSp)
    {
        var btn = CreateStyledButton(ctx, label, accent, widthDp, heightDp, textSp, true);
        btn.Touch += (_, e) =>
        {
            var act = e.Event?.ActionMasked;
            if (act == MotionEventActions.Down || act == MotionEventActions.PointerDown)
            {
                UserInput.SetVirtualKey(key, true);
                UserInput.PulseVirtualKey(key);
                MpvMotion.AnimatePressDown(btn, 0.92f);
            }
            else if (act == MotionEventActions.Up || act == MotionEventActions.PointerUp || act == MotionEventActions.Cancel)
            {
                UserInput.SetVirtualKey(key, false);
                MpvMotion.AnimatePressRelease(btn);
            }
            e.Handled = true;
        };
        parent.AddView(btn);
    }

    private void AttachHoldCommand(View view, UserCommand command)
    {
        view.Touch += (_, e) =>
        {
            var action = e.Event?.ActionMasked;
            if (action == MotionEventActions.Down || action == MotionEventActions.PointerDown)
            {
                UserInput.SetTouchCommand(command, true);
                UserInput.PulseTouchCommand(command);
                try { view.PerformHapticFeedback(FeedbackConstants.KeyboardTap); } catch { }
                MpvMotion.AnimatePressDown(view, 0.92f);
            }
            else if (action == MotionEventActions.Up || action == MotionEventActions.PointerUp || action == MotionEventActions.Cancel)
            {
                UserInput.SetTouchCommand(command, false);
                MpvMotion.AnimatePressRelease(view);
            }
            e.Handled = true;
        };
    }

    private static LinearLayout CreateRow(Context ctx) => new(ctx) { Orientation = Orientation.Horizontal };
    private static LinearLayout CreateCol(Context ctx) => new(ctx) { Orientation = Orientation.Vertical };

    // Compact section label above a control column so players can tell the arrow stacks apart
    // (THROTTLE vs TRAIN BRAKE vs ENGINE BRAKE vs DYNAMIC BRAKE). Added as the column's first child.
    private void AddColLabel(Context ctx, LinearLayout col, string text)
    {
        var lbl = MpvComponents.MakeText(ctx, text, 9f * _uiScale, _pal.OnSurfaceVariant, MpvThemeEngine.BodyBold);
        lbl.Gravity = GravityFlags.CenterHorizontal;
        lbl.SetSingleLine(true);
        lbl.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(2) };
        col.AddView(lbl);
    }

    private void AddGapRight(View v, int dp)
    {
        if (v.LayoutParameters is LinearLayout.LayoutParams lp) lp.RightMargin = Dp(dp);
        else v.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { RightMargin = Dp(dp) };
    }

    private void AddGapBottom(View v, int dp)
    {
        if (v.LayoutParameters is LinearLayout.LayoutParams lp) lp.BottomMargin = Dp(dp);
        else v.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(dp) };
    }

    private int Dp(int dp) => MpvThemeEngine.Dp(Context!, dp);
    private int DpS(int dp) => MpvThemeEngine.Dp(Context!, (int)Math.Round(dp * _uiScale));
}
