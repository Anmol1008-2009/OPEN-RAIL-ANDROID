using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using Orts.Viewer3D;
using ORTS.Common.Input;

namespace Orts.Android;

/// <summary>
/// Semi-transparent on-screen driving controls overlaid on the MonoGame surface:
/// - Bottom-left: Throttle Up / Throttle Down
/// - Bottom-center: Reverser Forward / Reverse
/// - Bottom-right: Brake Apply / Release, Horn
/// - Top-right: Cab View, Outside View, Headlight, Toggle HUD
/// </summary>
public sealed class TouchControlsOverlay : FrameLayout
{
    private readonly LinearLayout _controlsGroup;
    private bool _hudVisible = true;

    public TouchControlsOverlay(Context context) : base(context)
    {
        _controlsGroup = new LinearLayout(context)
        {
            LayoutParameters = new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
        };
        var overlayFrame = new FrameLayout(context)
        {
            LayoutParameters = new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
        };
        _controlsGroup.AddView(overlayFrame);
        AddView(_controlsGroup);

        int m = Dp(12);

        // Top-right: Camera & Headlight
        var topRight = CreateRow(context);
        AddHoldButton(context, topRight, "CAB", UserCommand.CameraCab, "#37474F");
        AddHoldButton(context, topRight, "EXT", UserCommand.CameraOutsideFront, "#37474F");
        AddHoldButton(context, topRight, "LIGHT", UserCommand.ControlHeadlightIncrease, "#F9A825");
        var topRightLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.Right);
        topRightLp.SetMargins(m, m, Dp(64), m);
        overlayFrame.AddView(topRight, topRightLp);

        // Top-rightmost: HUD show/hide toggle (always visible)
        var toggleBtn = CreateStyledButton(context, "HUD", "#263238");
        toggleBtn.Click += (_, _) =>
        {
            _hudVisible = !_hudVisible;
            _controlsGroup.Visibility = _hudVisible ? ViewStates.Visible : ViewStates.Gone;
        };
        var toggleLp = new LayoutParams(Dp(50), Dp(40), GravityFlags.Top | GravityFlags.Right);
        toggleLp.SetMargins(m, m, m, m);
        AddView(toggleBtn, toggleLp);

        // Bottom-left: Throttle + / -
        var bottomLeft = CreateCol(context);
        AddHoldButton(context, bottomLeft, "THR +", UserCommand.ControlThrottleIncrease, "#2E7D32");
        AddHoldButton(context, bottomLeft, "THR -", UserCommand.ControlThrottleDecrease, "#1B5E20");
        var blLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom | GravityFlags.Left);
        blLp.SetMargins(m, m, m, m);
        overlayFrame.AddView(bottomLeft, blLp);

        // Bottom-center: Reverser Forward / Reverse
        var bottomCenter = CreateRow(context);
        AddHoldButton(context, bottomCenter, "REV F", UserCommand.ControlForwards, "#1565C0");
        AddHoldButton(context, bottomCenter, "REV B", UserCommand.ControlBackwards, "#0D47A1");
        var bcLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom | GravityFlags.CenterHorizontal);
        bcLp.SetMargins(m, m, m, m);
        overlayFrame.AddView(bottomCenter, bcLp);

        // Bottom-right: Horn + Brake + / -
        var bottomRight = CreateCol(context);
        AddHoldButton(context, bottomRight, "HORN", UserCommand.ControlHorn, "#EF6C00");
        var brakeRow = CreateRow(context);
        AddHoldButton(context, brakeRow, "BRK +", UserCommand.ControlTrainBrakeIncrease, "#C62828");
        AddHoldButton(context, brakeRow, "BRK -", UserCommand.ControlTrainBrakeDecrease, "#455A64");
        bottomRight.AddView(brakeRow);
        var brLp = new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom | GravityFlags.Right);
        brLp.SetMargins(m, m, m, m);
        overlayFrame.AddView(bottomRight, brLp);
    }

    private LinearLayout CreateRow(Context ctx) => new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
    private LinearLayout CreateCol(Context ctx) => new LinearLayout(ctx) { Orientation = Orientation.Vertical };

    private Button CreateStyledButton(Context ctx, string label, string hexColor)
    {
        var btn = new Button(ctx)
        {
            Text = label,
            TextSize = 12f
        };
        var color = Color.ParseColor(hexColor);
        btn.SetBackgroundColor(Color.Argb(180, color.R, color.G, color.B));
        btn.SetTextColor(Color.White);
        int p = Dp(6);
        btn.SetPadding(p, p, p, p);
        return btn;
    }

    private void AddHoldButton(Context ctx, LinearLayout parent, string label, UserCommand command, string hexColor)
    {
        var btn = CreateStyledButton(ctx, label, hexColor);
        var lp = new LinearLayout.LayoutParams(Dp(68), Dp(46));
        int gap = Dp(4);
        lp.SetMargins(gap, gap, gap, gap);
        btn.LayoutParameters = lp;

        btn.Touch += (_, e) =>
        {
            var action = e.Event?.ActionMasked;
            if (action == MotionEventActions.Down || action == MotionEventActions.PointerDown)
            {
                UserInput.SetTouchCommand(command, true);
                btn.Alpha = 0.65f;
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
