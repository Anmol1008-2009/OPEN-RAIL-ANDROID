using System;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Views;
using Android.Widget;
using Orts.Viewer3D;
using ORTS.Common.Input;

namespace Orts.Android;

/// <summary>
/// Authentic Open Rails mobile cab console overlay (glassmorphic dark HUD):
/// - Top-left: Open Rails Simulator HUDs (F4 Track Monitor, F5 Driving, F8 Switch, F9 Ops, F10 Station)
/// - Top-right: Cameras (CAB, EXT, REAR, TRK, PASS), Cab Systems drawer (SYS: BLDJ/CB, Panto, Battery, Aux), HUD toggle
/// - Bottom-left: Throttle (+ / IDLE / -) & Reverser (REV F / REV B)
/// - Bottom-right: Horn, Emergency Brake, Train Brake (+ / REL / -)
/// </summary>
public sealed class TouchControlsOverlay : FrameLayout
{
    private readonly FrameLayout _hudLayer;
    private readonly LinearLayout _systemsDrawer;
    private bool _hudVisible = true;
    private bool _systemsOpen = false;

    public TouchControlsOverlay(Context context) : base(context)
    {
        _hudLayer = new FrameLayout(context)
        {
            LayoutParameters = new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
        };
        AddView(_hudLayer);

        int m = Dp(10);

        // 1. Top-left: Open Rails Simulator HUD popups
        var hudBar = CreateGlassPanel(context, Orientation.Horizontal);
        AddHoldButton(context, hudBar, "F4 MON", UserCommand.DisplayTrackMonitorWindow, "#1E293B", 56, 34);
        AddHoldButton(context, hudBar, "F5 DRV", UserCommand.DisplayTrainDrivingWindow, "#1E293B", 56, 34);
        AddHoldButton(context, hudBar, "F8 SW", UserCommand.DisplaySwitchWindow, "#1E293B", 52, 34);
        AddHoldButton(context, hudBar, "F9 OPS", UserCommand.DisplayTrainOperationsWindow, "#1E293B", 56, 34);
        AddHoldButton(context, hudBar, "F10 STA", UserCommand.DisplayNextStationWindow, "#1E293B", 60, 34);
        var tlLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.Left);
        tlLp.SetMargins(m, m, m, m);
        _hudLayer.AddView(hudBar, tlLp);

        // 2. Top-right: Camera views + SYS drawer toggle
        var camBar = CreateGlassPanel(context, Orientation.Horizontal);
        AddHoldButton(context, camBar, "CAB", UserCommand.CameraCab, "#1E293B", 46, 34);
        AddHoldButton(context, camBar, "EXT", UserCommand.CameraOutsideFront, "#1E293B", 46, 34);
        AddHoldButton(context, camBar, "REAR", UserCommand.CameraOutsideRear, "#1E293B", 50, 34);
        AddHoldButton(context, camBar, "TRK", UserCommand.CameraTrackside, "#1E293B", 46, 34);
        AddHoldButton(context, camBar, "PASS", UserCommand.CameraPassenger, "#1E293B", 50, 34);

        var sysBtn = CreateGlassButton(context, "SYS ▾", "#0F4C81", 58, 34);
        sysBtn.Click += (_, _) =>
        {
            _systemsOpen = !_systemsOpen;
            _systemsDrawer.Visibility = _systemsOpen ? ViewStates.Visible : ViewStates.Gone;
            sysBtn.Text = _systemsOpen ? "SYS ▴" : "SYS ▾";
        };
        camBar.AddView(sysBtn);

        var trLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.Right);
        trLp.SetMargins(m, m, Dp(58), m);
        _hudLayer.AddView(camBar, trLp);

        // Always-visible top-rightmost HUD hide/show button
        var hudToggle = CreateGlassButton(context, "HUD", "#111827", 44, 34);
        hudToggle.Click += (_, _) =>
        {
            _hudVisible = !_hudVisible;
            _hudLayer.Visibility = _hudVisible ? ViewStates.Visible : ViewStates.Gone;
        };
        var toggleLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.Right);
        toggleLp.SetMargins(m, m, m, m);
        AddView(hudToggle, toggleLp);

        // 3. Expandable Cab Systems / BLDJ / Aux Drawer (top-center)
        _systemsDrawer = CreateGlassPanel(context, Orientation.Vertical);
        _systemsDrawer.Visibility = ViewStates.Gone;

        var elecRow = CreateRow(context);
        AddHoldButton(context, elecRow, "BATT +", UserCommand.ControlBatterySwitchClose, "#1E3A5F", 62, 36);
        AddHoldButton(context, elecRow, "BATT -", UserCommand.ControlBatterySwitchOpen, "#1E293B", 62, 36);
        AddHoldButton(context, elecRow, "PANTO 1", UserCommand.ControlPantograph1, "#0F4C81", 68, 36);
        AddHoldButton(context, elecRow, "PANTO 2", UserCommand.ControlPantograph2, "#0F4C81", 68, 36);
        AddHoldButton(context, elecRow, "BLDJ", UserCommand.ControlCircuitBreakerClosingAuthorization, "#6A1B9A", 56, 36);
        AddHoldButton(context, elecRow, "CB CLS", UserCommand.ControlCircuitBreakerClosingOrder, "#2E7D32", 62, 36);
        AddHoldButton(context, elecRow, "CB OPN", UserCommand.ControlCircuitBreakerOpeningOrder, "#B71C1C", 62, 36);
        _systemsDrawer.AddView(elecRow);

        var auxRow = CreateRow(context);
        AddHoldButton(context, auxRow, "HEAD +", UserCommand.ControlHeadlightIncrease, "#B45309", 62, 36);
        AddHoldButton(context, auxRow, "HEAD -", UserCommand.ControlHeadlightDecrease, "#334155", 62, 36);
        AddHoldButton(context, auxRow, "WIPER", UserCommand.ControlWiper, "#334155", 58, 36);
        AddHoldButton(context, auxRow, "SAND", UserCommand.ControlSanderToggle, "#334155", 56, 36);
        AddHoldButton(context, auxRow, "BELL", UserCommand.ControlBellToggle, "#334155", 54, 36);
        AddHoldButton(context, auxRow, "ALERT", UserCommand.ControlAlerter, "#9A3412", 58, 36);
        AddHoldButton(context, auxRow, "FREE", UserCommand.CameraFree, "#1E293B", 54, 36);
        _systemsDrawer.AddView(auxRow);

        var drawerLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.CenterHorizontal);
        drawerLp.SetMargins(m, Dp(52), m, m);
        _hudLayer.AddView(_systemsDrawer, drawerLp);

        // 4. Bottom-left: Throttle & Reverser Desk
        var leftDesk = CreateGlassPanel(context, Orientation.Horizontal);
        var thrCol = CreateCol(context);
        AddHoldButton(context, thrCol, "THR +", UserCommand.ControlThrottleIncrease, "#166534", 72, 42);
        AddHoldButton(context, thrCol, "IDLE", UserCommand.ControlThrottleZero, "#1E293B", 72, 32);
        AddHoldButton(context, thrCol, "THR -", UserCommand.ControlThrottleDecrease, "#14532D", 72, 42);
        leftDesk.AddView(thrCol);

        var revCol = CreateCol(context);
        AddHoldButton(context, revCol, "REV F", UserCommand.ControlForwards, "#1D4ED8", 64, 56);
        AddHoldButton(context, revCol, "REV B", UserCommand.ControlBackwards, "#1E3A8A", 64, 56);
        leftDesk.AddView(revCol);

        var blLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom | GravityFlags.Left);
        blLp.SetMargins(m, m, m, m);
        _hudLayer.AddView(leftDesk, blLp);

        // 5. Bottom-right: Horn, Emergency & All Three Brake Stands (Dynamic, Engine/Indep, Train)
        var rightDesk = CreateGlassPanel(context, Orientation.Horizontal);
        var hornCol = CreateCol(context);
        AddHoldButton(context, hornCol, "HORN", UserCommand.ControlHorn, "#D97706", 60, 60);
        AddHoldButton(context, hornCol, "EMER", UserCommand.ControlEmergencyPushButton, "#DC2626", 60, 52);
        rightDesk.AddView(hornCol);

        var dynCol = CreateCol(context);
        AddHoldButton(context, dynCol, "DYN +", UserCommand.ControlDynamicBrakeIncrease, "#1D4ED8", 58, 56);
        AddHoldButton(context, dynCol, "DYN -", UserCommand.ControlDynamicBrakeDecrease, "#1E293B", 58, 56);
        rightDesk.AddView(dynCol);

        var engCol = CreateCol(context);
        AddHoldButton(context, engCol, "ENG +", UserCommand.ControlEngineBrakeIncrease, "#991B1B", 58, 42);
        AddHoldButton(context, engCol, "BAIL", UserCommand.ControlBailOff, "#1E293B", 58, 32);
        AddHoldButton(context, engCol, "ENG -", UserCommand.ControlEngineBrakeDecrease, "#334155", 58, 42);
        rightDesk.AddView(engCol);

        var trnCol = CreateCol(context);
        AddHoldButton(context, trnCol, "TRN +", UserCommand.ControlTrainBrakeIncrease, "#B91C1C", 60, 42);
        AddHoldButton(context, trnCol, "REL", UserCommand.ControlTrainBrakeZero, "#1E293B", 60, 32);
        AddHoldButton(context, trnCol, "TRN -", UserCommand.ControlTrainBrakeDecrease, "#334155", 60, 42);
        rightDesk.AddView(trnCol);

        var brLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom | GravityFlags.Right);
        brLp.SetMargins(m, m, m, m);
        _hudLayer.AddView(rightDesk, brLp);
    }

    private LinearLayout CreateGlassPanel(Context ctx, Orientation orientation)
    {
        var panel = new LinearLayout(ctx) { Orientation = orientation };
        int p = Dp(4);
        panel.SetPadding(p, p, p, p);
        var bg = new GradientDrawable();
        bg.SetColor(Color.Argb(175, 11, 16, 26));
        bg.SetCornerRadius(Dp(10));
        bg.SetStroke(Dp(1), Color.Argb(70, 148, 163, 184));
        panel.Background = bg;
        return panel;
    }

    private LinearLayout CreateRow(Context ctx) => new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
    private LinearLayout CreateCol(Context ctx) => new LinearLayout(ctx) { Orientation = Orientation.Vertical };

    private Button CreateGlassButton(Context ctx, string label, string hexColor, int widthDp, int heightDp)
    {
        var btn = new Button(ctx)
        {
            Text = label,
            TextSize = 11f
        };
        btn.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        btn.SetTextColor(Color.White);
        btn.SetAllCaps(false);
        btn.SetPadding(Dp(2), Dp(2), Dp(2), Dp(2));

        var baseColor = Color.ParseColor(hexColor);
        var bg = new GradientDrawable();
        bg.SetColor(Color.Argb(205, baseColor.R, baseColor.G, baseColor.B));
        bg.SetCornerRadius(Dp(7));
        bg.SetStroke(Dp(1), Color.Argb(90, 255, 255, 255));
        btn.Background = bg;

        var lp = new LinearLayout.LayoutParams(Dp(widthDp), Dp(heightDp));
        int gap = Dp(3);
        lp.SetMargins(gap, gap, gap, gap);
        btn.LayoutParameters = lp;
        return btn;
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

    private int Dp(int dp) => (int)(dp * (Resources?.DisplayMetrics?.Density ?? 2f));
}
