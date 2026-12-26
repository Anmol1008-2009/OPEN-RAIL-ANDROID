#nullable enable

using System;
using System.Collections.Generic;
using Android.App;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Text;
using Android.Views;
using Android.Widget;
using Orts.Android.Ui;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace Orts.Android;

/// <summary>
/// Upgraded Material 3 Expressive design system bridge delegating to MpvThemeEngine, MpvShapes,
/// MpvComponents, and MpvMotion (ported from Riteshp2001/mpvRx) so every launcher card, button,
/// switch, slider, and searchable picker inherits the exact 32-theme palette, AMOLED mode,
/// Google Sans Flex rounded font, and spring physics animations.
/// </summary>
internal static class LauncherTheme
{
    // Legacy token aliases retained for source compatibility; view factories dynamically read MpvThemeEngine.Current.
    public const string BgRootTop = "#161217";
    public const string BgRootBottom = "#110E13";
    public const string BgRail = "#161217";
    public const string BgStatusBar = "#1E1920";
    public const string BgCard = "#1E1920";
    public const string BgCardElevated = "#28222B";
    public const string BgControl = "#241E26";
    public const string BgSelected = "#35283B";
    public const string BorderSubtle = "#3B323E";
    public const string BorderStrong = "#524656";

    public const string AccentAmber = "#F5B7B0";
    public const string AccentAmberSoft = "#F8C8C2";
    public const string AccentCyan = "#E8B5EF";
    public const string AccentCyanDeep = "#794F81";
    public const string AccentGreen = "#4ADE80";
    public const string AccentGreenDark = "#16A34A";
    public const string AccentRed = "#FF6B6B";

    public const string TextPrimary = "#ECE7EE";
    public const string TextSecondary = "#D6C0D6";
    public const string TextMuted = "#A89FAE";

    public const int MinTouchDp = 44;

    public static int Dp(Context ctx, int dp) => MpvThemeEngine.Dp(ctx, dp);

    public static Color ResolveAccent(string hex)
    {
        var p = MpvThemeEngine.Current;
        return hex switch
        {
            AccentCyan or AccentCyanDeep => p.Primary,
            AccentAmber or AccentAmberSoft => p.Tertiary,
            AccentGreen => p.Success,
            AccentGreenDark => MpvThemeEngine.Darken(p.Success, 0.28f),
            AccentRed => p.Danger,
            TextPrimary => p.OnSurface,
            TextSecondary => p.OnSurfaceVariant,
            TextMuted => MpvThemeEngine.WithAlpha(p.OnSurfaceVariant, 0.80f),
            BgCard or BgStatusBar => p.SurfaceContainer,
            BgCardElevated => p.SurfaceContainerHigh,
            BgControl => p.SurfaceContainerLow,
            BgSelected => MpvThemeEngine.WithAlpha(p.Primary, 0.20f),
            BorderSubtle => MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.28f),
            BorderStrong => MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.45f),
            _ => Color.ParseColor(hex)
        };
    }

    public static Drawable MakeRoundedBg(Context ctx, string fillHex, string strokeHex, int radiusDp, int strokeDp = 1) =>
        MpvShapes.Rounded(ctx, ResolveAccent(fillHex), radiusDp, strokeDp > 0 ? ResolveAccent(strokeHex) : null, strokeDp);

    public static Drawable MakeRippleBg(Context ctx, Drawable content, string rippleHex = "#33E8B5EF")
    {
        var p = MpvThemeEngine.Current;
        return MpvShapes.WithRipple(content, MpvThemeEngine.WithAlpha(p.Primary, 0.22f));
    }

    public static Drawable CreateRootCanvasDrawable()
    {
        var p = MpvThemeEngine.Current;
        var topGlow = p.IsAmoled
            ? Color.Black
            : MpvThemeEngine.CompositeOver(MpvThemeEngine.WithAlpha(p.Primary, 0.08f), p.Background);
        return new GradientDrawable(
            GradientDrawable.Orientation.TlBr,
            new[] { topGlow.ToArgb(), p.Background.ToArgb() });
    }

    public static LinearLayout MakeCard(Context ctx, LinearLayout? parent, string? title = null, string? accentHex = null, int bottomMarginDp = 12)
    {
        var p = MpvThemeEngine.Current;
        var card = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        card.Background = MpvShapes.Rounded(
            ctx,
            p.SurfaceContainer,
            22f,
            MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.26f),
            1f);
        card.SetPadding(Dp(ctx, 16), Dp(ctx, 14), Dp(ctx, 16), Dp(ctx, 14));
        card.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = Dp(ctx, bottomMarginDp)
        };

        if (!string.IsNullOrWhiteSpace(title))
        {
            Color accent = string.IsNullOrEmpty(accentHex) ? p.Primary : ResolveAccent(accentHex);
            var hdrRow = new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
            hdrRow.SetGravity(GravityFlags.CenterVertical);
            hdrRow.SetPadding(0, 0, 0, Dp(ctx, 8));

            var pillDot = new View(ctx)
            {
                LayoutParameters = new LinearLayout.LayoutParams(Dp(ctx, 14), Dp(ctx, 4)) { RightMargin = Dp(ctx, 8) }
            };
            pillDot.Background = MpvShapes.Rounded(ctx, accent, MpvShapes.PillDp);
            hdrRow.AddView(pillDot);

            var hdr = MpvComponents.MakeText(ctx, title, 11.5f, p.OnSurfaceVariant, MpvThemeEngine.BodyBold);
            hdrRow.AddView(hdr);
            card.AddView(hdrRow);
        }

        parent?.AddView(card);
        return card;
    }

    public static TextView MakeLabel(Context ctx, LinearLayout? parent, string text, string hexColor = TextSecondary, float sizeSp = 13f, bool bold = false)
    {
        var tv = MpvComponents.MakeText(
            ctx,
            text,
            sizeSp,
            ResolveAccent(hexColor),
            bold ? MpvThemeEngine.BodyBold : MpvThemeEngine.BodyRegular);
        tv.SetPadding(0, Dp(ctx, 4), 0, Dp(ctx, 4));
        parent?.AddView(tv);
        return tv;
    }

    public static View MakeDivider(Context ctx, LinearLayout parent, int verticalMarginDp = 8)
    {
        var p = MpvThemeEngine.Current;
        var line = new View(ctx)
        {
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Max(1, Dp(ctx, 1)))
            {
                TopMargin = Dp(ctx, verticalMarginDp),
                BottomMargin = Dp(ctx, verticalMarginDp)
            }
        };
        line.SetBackgroundColor(MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.25f));
        parent.AddView(line);
        return line;
    }

    public static Button MakeChipButton(Context ctx, string label, bool active, string accentHex = AccentCyan, int minHeightDp = MinTouchDp, int widthDp = 0)
    {
        int effectiveH = Math.Max(minHeightDp, 40);
        var btn = new Button(ctx)
        {
            Text = label,
            TextSize = 12.5f
        };
        btn.SetAllCaps(false);
        btn.SetSingleLine(true);
        btn.Ellipsize = TextUtils.TruncateAt.End;
        btn.SetIncludeFontPadding(false);
        btn.SetMinimumHeight(Dp(ctx, effectiveH));
        btn.SetMinHeight(Dp(ctx, effectiveH));
        btn.SetMinimumWidth(Dp(ctx, 44));
        btn.SetMinWidth(Dp(ctx, 44));
        btn.SetPadding(Dp(ctx, 16), Dp(ctx, 6), Dp(ctx, 16), Dp(ctx, 6));
        int w = widthDp > 0 ? Dp(ctx, widthDp) : ViewGroup.LayoutParams.WrapContent;
        btn.LayoutParameters = new LinearLayout.LayoutParams(w, Dp(ctx, effectiveH))
        {
            RightMargin = Dp(ctx, 8)
        };
        StyleChipButton(ctx, btn, active, accentHex);
        MpvMotion.AttachPressFeedback(btn, 0.94f, haptics: true);
        return btn;
    }

    public static void StyleChipButton(Context ctx, Button btn, bool active, string accentHex = AccentCyan, bool filledActive = false)
    {
        var p = MpvThemeEngine.Current;
        Color accent = ResolveAccent(accentHex);
        bool solid = active && filledActive;
        Color fill = solid ? accent : (active ? MpvThemeEngine.WithAlpha(accent, 0.20f) : p.SurfaceContainerHigh);
        Color stroke = active ? accent : MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.34f);
        float radius = active ? 14f : MpvShapes.PillDp;
        var bg = MpvShapes.Rounded(ctx, fill, radius, stroke, active ? (solid ? 0f : 1.5f) : 1f);
        btn.Background = MpvShapes.WithRipple(bg, MpvThemeEngine.WithAlpha(accent, 0.24f));
        btn.SetTextColor(active ? (solid ? MpvThemeEngine.AccessibleContentColor(accent) : accent) : p.OnSurfaceVariant);
        btn.Typeface = active ? MpvThemeEngine.BodyBold : MpvThemeEngine.BodyMedium;
    }

    public static LinearLayout MakePresetPill(Context ctx, string title, string subtitle, out TextView titleView, out TextView subView)
    {
        var box = new LinearLayout(ctx)
        {
            Orientation = Orientation.Vertical,
            Clickable = true,
            Focusable = true
        };
        box.SetGravity(GravityFlags.CenterVertical);
        box.SetMinimumHeight(Dp(ctx, 60));
        box.SetPadding(Dp(ctx, 14), Dp(ctx, 10), Dp(ctx, 14), Dp(ctx, 10));
        box.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        {
            RightMargin = Dp(ctx, 8)
        };

        titleView = MpvComponents.MakeText(ctx, title, 13.5f, MpvThemeEngine.Current.OnSurface, MpvThemeEngine.BodyBold);
        titleView.SetSingleLine(true);
        titleView.Ellipsize = TextUtils.TruncateAt.End;
        box.AddView(titleView);

        subView = MpvComponents.MakeText(ctx, subtitle, 11f, MpvThemeEngine.Current.OnSurfaceVariant, MpvThemeEngine.BodyRegular);
        subView.SetSingleLine(true);
        subView.Ellipsize = TextUtils.TruncateAt.End;
        subView.SetPadding(0, Dp(ctx, 2), 0, 0);
        box.AddView(subView);

        StylePresetPill(ctx, box, titleView, subView, false, AccentAmber);
        MpvMotion.AttachPressFeedback(box, 0.96f, haptics: true);
        return box;
    }

    public static void StylePresetPill(Context ctx, LinearLayout box, TextView titleView, TextView subView, bool active, string accentHex)
    {
        var p = MpvThemeEngine.Current;
        Color accent = ResolveAccent(accentHex);
        var bg = MpvShapes.Rounded(
            ctx,
            active ? MpvThemeEngine.WithAlpha(accent, 0.18f) : p.SurfaceContainerLow,
            active ? 20f : 16f,
            active ? accent : MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.30f),
            active ? 1.8f : 1f);
        box.Background = MpvShapes.WithRipple(bg, MpvThemeEngine.WithAlpha(accent, 0.25f));
        titleView.SetTextColor(active ? accent : p.OnSurface);
        subView.SetTextColor(active ? p.OnSurface : p.OnSurfaceVariant);
    }

    public static Button MakePrimaryDriveButton(Context ctx, string text)
    {
        var p = MpvThemeEngine.Current;
        var btn = new Button(ctx)
        {
            Text = text,
            TextSize = 15.5f
        };
        btn.SetAllCaps(false);
        btn.SetIncludeFontPadding(false);
        btn.SetTextColor(p.OnPrimary);
        btn.Typeface = MpvThemeEngine.DisplayBold;
        btn.SetMinimumHeight(Dp(ctx, 52));
        btn.SetMinHeight(Dp(ctx, 52));
        btn.SetPadding(Dp(ctx, 22), 0, Dp(ctx, 22), 0);

        var bg = MpvShapes.Rounded(ctx, p.Primary, MpvShapes.PillDp);
        btn.Background = MpvShapes.WithRipple(bg, MpvThemeEngine.WithAlpha(p.OnPrimary, 0.26f));
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
            btn.Elevation = Dp(ctx, 4);
        btn.LayoutParameters = new LinearLayout.LayoutParams(Dp(ctx, 184), Dp(ctx, 52));
        MpvMotion.AttachPressFeedback(btn, 0.94f, haptics: true);
        return btn;
    }

    public static EditText MakeSearchBox(Context ctx, string hint)
    {
        var p = MpvThemeEngine.Current;
        var input = new EditText(ctx)
        {
            Hint = hint,
            TextSize = 13.5f,
            ImeOptions = global::Android.Views.InputMethods.ImeAction.Search
        };
        input.SetSingleLine(true);
        input.SetMinimumHeight(Dp(ctx, 46));
        input.SetMinHeight(Dp(ctx, 46));
        input.SetTextColor(p.OnSurface);
        input.SetHintTextColor(p.OnSurfaceVariant);
        input.Typeface = MpvThemeEngine.BodyRegular;
        input.Background = MpvShapes.Rounded(ctx, p.SurfaceContainerHigh, MpvShapes.PillDp, MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.30f), 1f);
        input.SetPadding(Dp(ctx, 16), Dp(ctx, 8), Dp(ctx, 16), Dp(ctx, 8));
        input.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = Dp(ctx, 8)
        };
        return input;
    }

    public static LinearLayout MakeTouchSelectorRow(Context ctx, string caption, string initialValue, out TextView valueView)
    {
        var p = MpvThemeEngine.Current;
        var row = new LinearLayout(ctx)
        {
            Orientation = Orientation.Horizontal,
            Clickable = true,
            Focusable = true
        };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetMinimumHeight(Dp(ctx, 56));
        row.SetPadding(Dp(ctx, 14), Dp(ctx, 9), Dp(ctx, 12), Dp(ctx, 9));
        var bg = MpvShapes.Rounded(ctx, p.SurfaceContainerHigh, 16f, MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.28f), 1f);
        row.Background = MpvShapes.WithRipple(bg, MpvThemeEngine.WithAlpha(p.Primary, 0.18f));
        row.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = Dp(ctx, 8)
        };

        var leftCol = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        leftCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(ctx, 8) };

        var capView = MpvComponents.MakeText(ctx, caption, 10.5f, p.Primary, MpvThemeEngine.BodyBold);
        leftCol.AddView(capView);

        valueView = MpvComponents.MakeText(ctx, initialValue, 14f, p.OnSurface, MpvThemeEngine.BodySemiBold);
        valueView.SetSingleLine(true);
        valueView.Ellipsize = TextUtils.TruncateAt.End;
        valueView.SetPadding(0, Dp(ctx, 2), 0, 0);
        leftCol.AddView(valueView);
        row.AddView(leftCol);

        var chev = MpvComponents.MakeIcon(ctx, Resource.Drawable.ic_mpvrx_chevron_right, 20, p.OnSurfaceVariant);
        row.AddView(chev);

        MpvMotion.AttachPressFeedback(row, 0.98f, haptics: true);
        return row;
    }

    public static Switch MakeSwitchRow(Context ctx, LinearLayout parent, string label, bool initial, Action<bool> onChanged)
    {
        var p = MpvThemeEngine.Current;
        var row = new LinearLayout(ctx) { Orientation = Orientation.Horizontal, Clickable = true, Focusable = true };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetMinimumHeight(Dp(ctx, 50));
        row.SetPadding(Dp(ctx, 8), Dp(ctx, 6), Dp(ctx, 8), Dp(ctx, 6));
        row.Background = MpvShapes.WithRipple(new ColorDrawable(Color.Transparent), MpvThemeEngine.WithAlpha(p.Primary, 0.14f));

        var lbl = MpvComponents.MakeText(ctx, label, 13.5f, p.OnSurface, MpvThemeEngine.BodyMedium);
        lbl.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(ctx, 10) };
        row.AddView(lbl);

        var pillToggle = new MpvComponents.MpvPillSwitch(ctx, initial);
        row.AddView(pillToggle);

        // Return a lightweight hidden Switch proxy so callers keeping a Switch reference compile cleanly
        var proxy = new Switch(ctx) { Checked = initial, Visibility = ViewStates.Gone };
        void Toggle(bool next)
        {
            pillToggle.SetChecked(next, animated: true);
            proxy.Checked = next;
            onChanged(next);
        }
        row.Click += (_, _) => Toggle(!pillToggle.Checked);
        pillToggle.Click += (_, _) => Toggle(!pillToggle.Checked);
        proxy.CheckedChange += (_, e) => pillToggle.SetChecked(e.IsChecked, animated: true);
        MpvMotion.AttachPressFeedback(row, 0.985f);

        parent.AddView(row);
        parent.AddView(proxy);
        return proxy;
    }

    public static SeekBar MakeSeekBar(Context ctx, int max, int progress)
    {
        var p = MpvThemeEngine.Current;
        var sb = new SeekBar(ctx) { Max = Math.Max(1, max), Progress = progress, SplitTrack = false };
        sb.SetMinimumHeight(Dp(ctx, 40));
        sb.SetPadding(Dp(ctx, 8), Dp(ctx, 10), Dp(ctx, 8), Dp(ctx, 10));

        // Vertical expressive pill thumb matching the video
        var thumb = new GradientDrawable();
        thumb.SetColor(p.Primary);
        thumb.SetCornerRadius(MpvThemeEngine.DpF(ctx, 4f));
        thumb.SetSize(Dp(ctx, 6), Dp(ctx, 26));
        thumb.SetStroke(Dp(ctx, 2), p.SurfaceContainer);
        sb.SetThumb(thumb);

        var trackBg = new GradientDrawable();
        trackBg.SetColor(p.SurfaceContainerHighest);
        trackBg.SetCornerRadius(MpvThemeEngine.DpF(ctx, 8f));
        var trackFill = new ScaleDrawable(MpvShapes.Rounded(ctx, p.Primary, 8f), GravityFlags.Left, 1f, 0f);
        trackFill.SetLevel(1);
        var layer = new LayerDrawable(new Drawable[] { trackBg, trackFill });
        layer.SetId(0, global::Android.Resource.Id.Background);
        layer.SetId(1, global::Android.Resource.Id.Progress);
        if (OperatingSystem.IsAndroidVersionAtLeast(23))
        {
            layer.SetLayerHeight(0, Dp(ctx, 10));
            layer.SetLayerGravity(0, GravityFlags.CenterVertical);
            layer.SetLayerHeight(1, Dp(ctx, 10));
            layer.SetLayerGravity(1, GravityFlags.CenterVertical);
        }
        sb.ProgressDrawable = layer;
        return sb;
    }

    public static void ShowSearchablePicker(
        Activity activity,
        string title,
        IReadOnlyList<string> items,
        int selectedIndex,
        Action<int> onPicked,
        IReadOnlyList<string>? subtitles = null)
    {
        MpvComponents.ShowSearchablePickerSheet(activity, title, items, selectedIndex, onPicked, subtitles);
    }
}
