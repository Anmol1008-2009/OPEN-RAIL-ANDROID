#nullable enable

using System;
using System.Collections.Generic;
using Android.App;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Text;
using Android.Views;
using Android.Widget;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace Orts.Android.Ui;

/// <summary>
/// Material 3 Expressive &amp; Liquid Glass UI component kit faithfully ported from Riteshp2001/mpvRx
/// with connected card groups, morphing circle↔squircle toggle buttons, animated pill switches
/// with checkmark thumb, vertical-thumb expressive sliders, sliding segmented pills, and modal bottom sheets.
/// </summary>
public static class MpvComponents
{
    public const int MinTouchDp = 44;

    public static ImageView MakeIcon(Context ctx, int drawableResId, int sizeDp, Color tint)
    {
        var iv = new ImageView(ctx);
        iv.SetImageResource(drawableResId);
        iv.ImageTintList = ColorStateList.ValueOf(tint);
        iv.SetScaleType(ImageView.ScaleType.FitCenter);
        int px = MpvThemeEngine.Dp(ctx, sizeDp);
        iv.LayoutParameters = new LinearLayout.LayoutParams(px, px);
        return iv;
    }

    public static TextView MakeText(Context ctx, string text, float sizeSp, Color color, Typeface? tf = null, bool tabular = false)
    {
        var tv = new TextView(ctx) { Text = text, TextSize = sizeSp };
        tv.SetTextColor(color);
        tv.Typeface = tf ?? MpvThemeEngine.BodyRegular;
        tv.SetIncludeFontPadding(false);
        if (tabular && OperatingSystem.IsAndroidVersionAtLeast(21))
            tv.FontFeatureSettings = "tnum";
        return tv;
    }

    /// <summary>
    /// Signature mpvRx 44dp circular icon button with morphing circle↔squircle active state,
    /// press feedback, optional glass surface, and animated icon scale bump.
    /// </summary>
    public static FrameLayout MakeCircleIconButton(
        Context ctx,
        int iconResId,
        int sizeDp = 44,
        int iconSizeDp = 22,
        bool glass = false,
        Color? tintOverride = null,
        Color? containerOverride = null,
        Action? onClick = null)
    {
        var p = MpvThemeEngine.Current;
        var box = new FrameLayout(ctx)
        {
            Clickable = true,
            Focusable = true
        };
        int px = MpvThemeEngine.Dp(ctx, sizeDp);
        box.LayoutParameters = new LinearLayout.LayoutParams(px, px);

        Color fill = containerOverride ?? (glass ? p.PlayerGlassContainer() : p.SurfaceContainerHigh);
        Color border = glass
            ? MpvThemeEngine.WithAlpha(Color.White, MpvThemeEngine.GlassBorderEnabled ? 0.22f : 0f)
            : MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.36f);
        var morph = new MpvShapes.MorphingControlDrawable(ctx, fill, border, 0.50f, 1f, glass);
        box.Background = MpvShapes.WithRipple(morph, MpvThemeEngine.WithAlpha(p.Primary, 0.25f));
        box.Tag = morph;

        var icon = new ImageView(ctx);
        icon.SetImageResource(iconResId);
        icon.ImageTintList = ColorStateList.ValueOf(tintOverride ?? p.OnSurface);
        icon.SetScaleType(ImageView.ScaleType.FitCenter);
        int iconPx = MpvThemeEngine.Dp(ctx, iconSizeDp);
        icon.LayoutParameters = new FrameLayout.LayoutParams(iconPx, iconPx, GravityFlags.Center);
        box.AddView(icon);

        MpvMotion.AttachPressFeedback(box, 0.93f, haptics: true);
        if (onClick != null) box.Click += (_, _) => onClick();
        return box;
    }

    public static void SetMorphButtonActive(FrameLayout box, bool active, Color activeContainer, Color activeTint, Color idleContainer, Color idleTint, bool glass = false)
    {
        if (box.Tag is MpvShapes.MorphingControlDrawable morph)
        {
            float targetCorner = active ? 0.28f : 0.50f;
            float startCorner = morph.CornerFraction;
            Color border = active
                ? MpvThemeEngine.WithAlpha(activeTint, 0.85f)
                : (glass ? MpvThemeEngine.WithAlpha(Color.White, MpvThemeEngine.GlassBorderEnabled ? 0.20f : 0f)
                         : MpvThemeEngine.WithAlpha(MpvThemeEngine.Current.OutlineVariant, 0.36f));
            morph.SetColors(active ? activeContainer : idleContainer, border);
            MpvMotion.AnimateFloat(startCorner, targetCorner, 340, MpvMotion.ExpressiveDefault(), f => morph.CornerFraction = f);
        }
        if (box.ChildCount > 0 && box.GetChildAt(0) is ImageView iv)
        {
            iv.ImageTintList = ColorStateList.ValueOf(active ? activeTint : idleTint);
            MpvMotion.AnimateIconPop(iv, active);
        }
    }

    /// <summary>
    /// Expressive capsule pill button (matching mpvRx's "Browse series" / "Libraries" / "GitHub" buttons).
    /// </summary>
    public static LinearLayout MakePillButton(
        Context ctx,
        string label,
        int iconResId = 0,
        bool primary = false,
        bool glass = false,
        Color? fillOverride = null,
        Color? contentOverride = null,
        int heightDp = 44,
        int horizontalPadDp = 18,
        float textSizeSp = 13.5f,
        Action? onClick = null)
    {
        var p = MpvThemeEngine.Current;
        var pill = new LinearLayout(ctx)
        {
            Orientation = Orientation.Horizontal,
            Clickable = true,
            Focusable = true
        };
        pill.SetGravity(GravityFlags.Center);
        pill.SetMinimumHeight(MpvThemeEngine.Dp(ctx, heightDp));
        pill.SetPadding(
            MpvThemeEngine.Dp(ctx, horizontalPadDp),
            MpvThemeEngine.Dp(ctx, 6),
            MpvThemeEngine.Dp(ctx, horizontalPadDp),
            MpvThemeEngine.Dp(ctx, 6));

        Color fill = fillOverride ?? (primary ? p.Primary : (glass ? p.PlayerGlassContainer() : p.SurfaceContainerHigh));
        Color fg = contentOverride ?? (primary ? p.OnPrimary : p.OnSurface);
        Color stroke = primary
            ? Color.Transparent
            : (glass ? MpvThemeEngine.WithAlpha(Color.White, 0.22f) : MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.35f));

        var bg = MpvShapes.Rounded(ctx, fill, MpvShapes.PillDp, stroke, primary ? 0f : 1f);
        pill.Background = MpvShapes.WithRipple(bg, MpvThemeEngine.WithAlpha(primary ? p.OnPrimary : p.Primary, 0.22f));

        if (iconResId != 0)
        {
            var iv = MakeIcon(ctx, iconResId, 18, fg);
            if (iv.LayoutParameters is LinearLayout.LayoutParams ilp)
                ilp.RightMargin = MpvThemeEngine.Dp(ctx, 8);
            pill.AddView(iv);
        }

        var tv = MakeText(ctx, label, textSizeSp, fg, MpvThemeEngine.BodyBold, tabular: true);
        tv.SetSingleLine(true);
        tv.Ellipsize = TextUtils.TruncateAt.End;
        pill.AddView(tv);

        pill.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, MpvThemeEngine.Dp(ctx, heightDp));
        MpvMotion.AttachPressFeedback(pill, 0.96f, haptics: true);
        if (onClick != null) pill.Click += (_, _) => onClick();
        return pill;
    }

    public static void StyleChipPill(Context ctx, TextView chip, bool active, Color? accentOverride = null)
    {
        var p = MpvThemeEngine.Current;
        Color accent = accentOverride ?? p.Primary;
        Color fill = active ? accent : p.SurfaceContainerHigh;
        Color fg = active ? MpvThemeEngine.AccessibleContentColor(accent) : p.OnSurfaceVariant;
        Color stroke = active ? accent : MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.34f);
        var bg = MpvShapes.Rounded(ctx, fill, active ? 14f : MpvShapes.PillDp, stroke, active ? 0f : 1f);
        chip.Background = MpvShapes.WithRipple(bg, MpvThemeEngine.WithAlpha(accent, 0.24f));
        chip.SetTextColor(fg);
        chip.Typeface = active ? MpvThemeEngine.BodyBold : MpvThemeEngine.BodyMedium;
    }

    public static TextView MakeBadgePill(Context ctx, string text, Color fill, Color fg)
    {
        var badge = MakeText(ctx, text, 10.5f, fg, MpvThemeEngine.BodyBold, tabular: true);
        badge.SetSingleLine(true);
        badge.SetPadding(MpvThemeEngine.Dp(ctx, 9), MpvThemeEngine.Dp(ctx, 3), MpvThemeEngine.Dp(ctx, 9), MpvThemeEngine.Dp(ctx, 3));
        badge.Background = MpvShapes.Rounded(ctx, fill, MpvShapes.PillDp);
        return badge;
    }

    /// <summary>
    /// Expressive section header matching mpvRx's About ("Support" + short primary accent bar).
    /// </summary>
    public static LinearLayout MakeSectionHeader(Context ctx, string title, string? subtitle = null, int topMarginDp = 14)
    {
        var p = MpvThemeEngine.Current;
        var col = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        col.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = MpvThemeEngine.Dp(ctx, topMarginDp),
            BottomMargin = MpvThemeEngine.Dp(ctx, 8)
        };

        var row = new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
        row.SetGravity(GravityFlags.CenterVertical);
        var titleTv = MakeText(ctx, title, 16.5f, p.OnSurface, MpvThemeEngine.DisplayBold);
        row.AddView(titleTv);

        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var subTv = MakeText(ctx, "  ·  " + subtitle, 12f, p.OnSurfaceVariant, MpvThemeEngine.BodyMedium);
            row.AddView(subTv);
        }
        col.AddView(row);

        var underlineRow = new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
        underlineRow.SetGravity(GravityFlags.CenterVertical);
        underlineRow.SetPadding(0, MpvThemeEngine.Dp(ctx, 5), 0, 0);

        var accentBar = new View(ctx)
        {
            LayoutParameters = new LinearLayout.LayoutParams(MpvThemeEngine.Dp(ctx, 28), MpvThemeEngine.Dp(ctx, 3.5f))
        };
        accentBar.Background = MpvShapes.Rounded(ctx, p.Primary, MpvShapes.PillDp);
        underlineRow.AddView(accentBar);

        var hairline = new View(ctx)
        {
            LayoutParameters = new LinearLayout.LayoutParams(0, Math.Max(1, MpvThemeEngine.Dp(ctx, 1)), 1f)
            {
                LeftMargin = MpvThemeEngine.Dp(ctx, 6)
            }
        };
        hairline.SetBackgroundColor(MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.25f));
        underlineRow.AddView(hairline);

        col.AddView(underlineRow);
        return col;
    }

    public static LinearLayout MakeConnectedGroup(Context ctx)
    {
        var group = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        group.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = MpvThemeEngine.Dp(ctx, 6)
        };
        return group;
    }

    public static void ApplyConnectedCorners(Context ctx, LinearLayout group, Color? fillOverride = null)
    {
        int n = group.ChildCount;
        for (int i = 0; i < n; i++)
        {
            var child = group.GetChildAt(i);
            if (child == null) continue;
            child.Background = MpvShapes.ConnectedCard(ctx, i, n, fillOverride, withRipple: child.Clickable);
            if (child.LayoutParameters is LinearLayout.LayoutParams lp)
                lp.BottomMargin = i < n - 1 ? MpvThemeEngine.Dp(ctx, 3) : 0;
        }
    }

    public static LinearLayout MakeCard(Context ctx, int radiusDp = 22, Color? fillOverride = null, Color? strokeOverride = null, int padH = 16, int padV = 14)
    {
        var p = MpvThemeEngine.Current;
        var card = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        card.SetPadding(MpvThemeEngine.Dp(ctx, padH), MpvThemeEngine.Dp(ctx, padV), MpvThemeEngine.Dp(ctx, padH), MpvThemeEngine.Dp(ctx, padV));
        card.Background = MpvShapes.Rounded(
            ctx,
            fillOverride ?? p.SurfaceContainer,
            radiusDp,
            strokeOverride ?? MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.25f),
            1f);
        card.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = MpvThemeEngine.Dp(ctx, 10)
        };
        return card;
    }

    /// <summary>
    /// Connected settings / selector row matching both mpvRx &amp; modern M3 Expressive grouped cards:
    /// leading icon badge, bold title, muted subtitle, and optional trailing value or chevron.
    /// </summary>
    public static LinearLayout MakeListRow(
        Context ctx,
        int iconResId,
        string title,
        string subtitle,
        out TextView subtitleView,
        View? trailing = null,
        bool showChevron = false,
        Action? onClick = null)
    {
        var p = MpvThemeEngine.Current;
        var row = new LinearLayout(ctx)
        {
            Orientation = Orientation.Horizontal,
            Clickable = onClick != null,
            Focusable = onClick != null
        };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetMinimumHeight(MpvThemeEngine.Dp(ctx, 60));
        row.SetPadding(MpvThemeEngine.Dp(ctx, 14), MpvThemeEngine.Dp(ctx, 10), MpvThemeEngine.Dp(ctx, 14), MpvThemeEngine.Dp(ctx, 10));
        row.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);

        if (iconResId != 0)
        {
            var iconWrap = new FrameLayout(ctx)
            {
                LayoutParameters = new LinearLayout.LayoutParams(MpvThemeEngine.Dp(ctx, 38), MpvThemeEngine.Dp(ctx, 38))
                {
                    RightMargin = MpvThemeEngine.Dp(ctx, 12)
                }
            };
            iconWrap.Background = MpvShapes.Rounded(ctx, MpvThemeEngine.WithAlpha(p.Primary, 0.14f), 12f);
            var iv = new ImageView(ctx);
            iv.SetImageResource(iconResId);
            iv.ImageTintList = ColorStateList.ValueOf(p.Primary);
            int ipx = MpvThemeEngine.Dp(ctx, 20);
            iv.LayoutParameters = new FrameLayout.LayoutParams(ipx, ipx, GravityFlags.Center);
            iconWrap.AddView(iv);
            row.AddView(iconWrap);
        }

        var textCol = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        textCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        {
            RightMargin = MpvThemeEngine.Dp(ctx, 10)
        };
        var titleTv = MakeText(ctx, title, 14f, p.OnSurface, MpvThemeEngine.BodySemiBold);
        titleTv.SetSingleLine(true);
        titleTv.Ellipsize = TextUtils.TruncateAt.End;
        textCol.AddView(titleTv);

        subtitleView = MakeText(ctx, subtitle, 12f, p.OnSurfaceVariant, MpvThemeEngine.BodyRegular);
        subtitleView.SetMaxLines(2);
        subtitleView.Ellipsize = TextUtils.TruncateAt.End;
        if (string.IsNullOrEmpty(subtitle)) subtitleView.Visibility = ViewStates.Gone;
        subtitleView.SetPadding(0, MpvThemeEngine.Dp(ctx, 2), 0, 0);
        textCol.AddView(subtitleView);
        row.AddView(textCol);

        if (trailing != null)
            row.AddView(trailing);
        else if (showChevron)
            row.AddView(MakeIcon(ctx, Resource.Drawable.ic_mpvrx_chevron_right, 20, p.OnSurfaceVariant));

        if (onClick != null)
        {
            MpvMotion.AttachPressFeedback(row, 0.985f);
            row.Click += (_, _) => onClick();
        }
        return row;
    }

    /// <summary>
    /// Animated Material 3 Expressive Pill Switch with checkmark inside the sliding thumb!
    /// </summary>
    public static LinearLayout MakeIconSwitchRow(
        Context ctx,
        int iconResId,
        string title,
        string subtitle,
        bool initial,
        Action<bool> onChanged)
    {
        bool state = initial;
        var toggle = new MpvPillSwitch(ctx, initial);
        var row = MakeListRow(ctx, iconResId, title, subtitle, out _, toggle, false, () =>
        {
            state = !state;
            toggle.SetChecked(state, animated: true);
            onChanged(state);
        });
        toggle.Click += (_, _) =>
        {
            state = !state;
            toggle.SetChecked(state, animated: true);
            onChanged(state);
        };
        return row;
    }

    public sealed class MpvPillSwitch : FrameLayout
    {
        private bool _checked;
        private readonly View _track;
        private readonly FrameLayout _thumb;
        private readonly ImageView _checkIcon;

        public MpvPillSwitch(Context ctx, bool initial) : base(ctx)
        {
            _checked = initial;
            Clickable = true;
            Focusable = true;
            int w = MpvThemeEngine.Dp(ctx, 52);
            int h = MpvThemeEngine.Dp(ctx, 30);
            LayoutParameters = new LinearLayout.LayoutParams(w, h);

            _track = new View(ctx)
            {
                LayoutParameters = new LayoutParams(w, h)
            };
            AddView(_track);

            int tSize = MpvThemeEngine.Dp(ctx, 22);
            _thumb = new FrameLayout(ctx)
            {
                LayoutParameters = new LayoutParams(tSize, tSize, GravityFlags.CenterVertical | GravityFlags.Left)
            };
            _checkIcon = new ImageView(ctx);
            _checkIcon.SetImageResource(Resource.Drawable.ic_mpvrx_check);
            int cSize = MpvThemeEngine.Dp(ctx, 14);
            _checkIcon.LayoutParameters = new LayoutParams(cSize, cSize, GravityFlags.Center);
            _thumb.AddView(_checkIcon);
            AddView(_thumb);

            ApplyVisual(animated: false);
        }

        public bool Checked => _checked;

        public void SetChecked(bool value, bool animated = true)
        {
            if (_checked == value) return;
            _checked = value;
            ApplyVisual(animated);
            try { PerformHapticFeedback(FeedbackConstants.KeyboardTap); } catch { }
        }

        private void ApplyVisual(bool animated)
        {
            var p = MpvThemeEngine.Current;
            var ctx = Context!;
            Color trackColor = _checked ? p.Primary : p.SurfaceContainerHighest;
            Color trackStroke = _checked ? p.Primary : p.Outline;
            _track.Background = MpvShapes.Rounded(ctx, trackColor, MpvShapes.PillDp, trackStroke, _checked ? 0f : 1.5f);

            Color thumbColor = _checked ? p.OnPrimary : p.Outline;
            _thumb.Background = MpvShapes.Rounded(ctx, thumbColor, MpvShapes.PillDp);
            _checkIcon.ImageTintList = ColorStateList.ValueOf(p.Primary);

            float targetX = _checked ? MpvThemeEngine.DpF(ctx, 26f) : MpvThemeEngine.DpF(ctx, 4f);
            float targetScale = _checked ? 1.0f : 0.72f;
            float targetAlpha = _checked ? 1f : 0f;

            if (!animated || MpvMotion.ShouldReduceMotion())
            {
                _thumb.TranslationX = targetX;
                _thumb.ScaleX = targetScale;
                _thumb.ScaleY = targetScale;
                _checkIcon.Alpha = targetAlpha;
            }
            else
            {
                _thumb.Animate()?.Cancel();
                _thumb.Animate()?
                    .TranslationX(targetX)
                    .ScaleX(targetScale)
                    .ScaleY(targetScale)
                    .SetDuration(300)
                    .SetInterpolator(MpvMotion.ExpressiveFast())
                    .Start();
                _checkIcon.Animate()?.Alpha(targetAlpha).SetDuration(160).Start();
            }
        }
    }

    /// <summary>
    /// Expressive Slider with thick pill track, vertical bar pill thumb (matching the user's video!),
    /// and a live tabular value pill badge.
    /// </summary>
    public static LinearLayout MakeExpressiveSliderRow(
        Context ctx,
        int iconResId,
        string title,
        int min,
        int max,
        int initial,
        Func<int, string> formatValue,
        Action<int> onChanged)
    {
        var p = MpvThemeEngine.Current;
        var container = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        container.SetPadding(MpvThemeEngine.Dp(ctx, 14), MpvThemeEngine.Dp(ctx, 10), MpvThemeEngine.Dp(ctx, 14), MpvThemeEngine.Dp(ctx, 10));
        container.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);

        var topRow = new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
        topRow.SetGravity(GravityFlags.CenterVertical);

        if (iconResId != 0)
        {
            var iv = MakeIcon(ctx, iconResId, 18, p.Primary);
            if (iv.LayoutParameters is LinearLayout.LayoutParams ilp)
                ilp.RightMargin = MpvThemeEngine.Dp(ctx, 10);
            topRow.AddView(iv);
        }

        var titleTv = MakeText(ctx, title, 13.5f, p.OnSurface, MpvThemeEngine.BodySemiBold);
        titleTv.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        topRow.AddView(titleTv);

        var valBadge = MakeBadgePill(ctx, formatValue(initial), MpvThemeEngine.WithAlpha(p.Primary, 0.18f), p.Primary);
        topRow.AddView(valBadge);
        container.AddView(topRow);

        var sb = new SeekBar(ctx)
        {
            Max = Math.Max(1, max - min),
            Progress = Math.Clamp(initial - min, 0, Math.Max(1, max - min)),
            SplitTrack = false
        };
        sb.SetMinimumHeight(MpvThemeEngine.Dp(ctx, 40));
        sb.SetPadding(MpvThemeEngine.Dp(ctx, 6), MpvThemeEngine.Dp(ctx, 10), MpvThemeEngine.Dp(ctx, 6), MpvThemeEngine.Dp(ctx, 8));

        // Vertical expressive pill thumb
        var thumb = new GradientDrawable();
        thumb.SetColor(p.Primary);
        thumb.SetCornerRadius(MpvThemeEngine.DpF(ctx, 4f));
        thumb.SetSize(MpvThemeEngine.Dp(ctx, 6), MpvThemeEngine.Dp(ctx, 26));
        thumb.SetStroke(MpvThemeEngine.Dp(ctx, 2), p.SurfaceContainer);
        sb.SetThumb(thumb);

        // Thick pill progress track (cross-SDK safe ScaleDrawable + LayerDrawable)
        var trackBg = new GradientDrawable();
        trackBg.SetColor(p.SurfaceContainerHighest);
        trackBg.SetCornerRadius(MpvThemeEngine.DpF(ctx, 8f));
        var trackFillShape = MpvShapes.Rounded(ctx, p.Primary, 8f);
        var trackFill = new ScaleDrawable(trackFillShape, GravityFlags.Left, 1f, 0f);
        trackFill.SetLevel(1);
        var layer = new LayerDrawable(new Drawable[] { trackBg, trackFill });
        layer.SetId(0, global::Android.Resource.Id.Background);
        layer.SetId(1, global::Android.Resource.Id.Progress);
        if (OperatingSystem.IsAndroidVersionAtLeast(23))
        {
            layer.SetLayerHeight(0, MpvThemeEngine.Dp(ctx, 10));
            layer.SetLayerGravity(0, GravityFlags.CenterVertical);
            layer.SetLayerHeight(1, MpvThemeEngine.Dp(ctx, 10));
            layer.SetLayerGravity(1, GravityFlags.CenterVertical);
        }
        sb.ProgressDrawable = layer;

        sb.ProgressChanged += (_, e) =>
        {
            int val = min + e.Progress;
            valBadge.Text = formatValue(val);
            if (e.FromUser) onChanged(val);
        };
        container.AddView(sb);
        return container;
    }

    /// <summary>
    /// Sliding segmented pill bar (used for Drive Modes, Reverser F/N/R, filters, etc.).
    /// Features mpvRx's spring-animated sliding active pill background!
    /// </summary>
    public sealed class SegmentedPillBar : FrameLayout
    {
        private readonly LinearLayout _row;
        private readonly View _indicator;
        private readonly List<TextView> _labels = new();
        private readonly Color _activeFill;
        private readonly Color _activeFg;
        private readonly Color _idleFg;
        private int _selectedIndex;
        private readonly Action<int> _onSelected;

        public SegmentedPillBar(
            Context ctx,
            IReadOnlyList<string> items,
            int initialIndex,
            Action<int> onSelected,
            Color? containerFill = null,
            Color? activeFill = null,
            Color? activeFg = null,
            Color? idleFg = null,
            int heightDp = 42,
            float textSizeSp = 12.5f) : base(ctx)
        {
            var p = MpvThemeEngine.Current;
            _activeFill = activeFill ?? p.Primary;
            _activeFg = activeFg ?? MpvThemeEngine.AccessibleContentColor(_activeFill);
            _idleFg = idleFg ?? p.OnSurfaceVariant;
            _selectedIndex = Math.Clamp(initialIndex, 0, Math.Max(0, items.Count - 1));
            _onSelected = onSelected;

            int pad = MpvThemeEngine.Dp(ctx, 4);
            SetPadding(pad, pad, pad, pad);
            Background = MpvShapes.Rounded(ctx, containerFill ?? p.SurfaceContainerHigh, MpvShapes.PillDp, MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.3f), 1f);
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, MpvThemeEngine.Dp(ctx, heightDp));

            _indicator = new View(ctx)
            {
                LayoutParameters = new LayoutParams(0, ViewGroup.LayoutParams.MatchParent, GravityFlags.Left | GravityFlags.CenterVertical)
            };
            _indicator.Background = MpvShapes.Rounded(ctx, _activeFill, MpvShapes.PillDp);
            AddView(_indicator);

            _row = new LinearLayout(ctx)
            {
                Orientation = Orientation.Horizontal,
                LayoutParameters = new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
            };
            AddView(_row);

            for (int i = 0; i < items.Count; i++)
            {
                int idx = i;
                var tv = MakeText(ctx, items[i], textSizeSp, idx == _selectedIndex ? _activeFg : _idleFg, MpvThemeEngine.BodyBold, tabular: true);
                tv.Gravity = GravityFlags.Center;
                tv.SetSingleLine(true);
                tv.Clickable = true;
                tv.Focusable = true;
                tv.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f);
                tv.Click += (_, _) =>
                {
                    if (_selectedIndex != idx)
                    {
                        SetSelected(idx, animated: true);
                        try { tv.PerformHapticFeedback(FeedbackConstants.KeyboardTap); } catch { }
                        _onSelected(idx);
                    }
                };
                _labels.Add(tv);
                _row.AddView(tv);
            }

            Post(() => PositionIndicator(animated: false));
        }

        public int SelectedIndex => _selectedIndex;

        public void SetSelected(int index, bool animated = true, Color? activeFillOverride = null)
        {
            if (_labels.Count == 0) return;
            _selectedIndex = Math.Clamp(index, 0, _labels.Count - 1);
            if (activeFillOverride.HasValue)
            {
                _indicator.Background = MpvShapes.Rounded(Context!, activeFillOverride.Value, MpvShapes.PillDp);
            }
            for (int i = 0; i < _labels.Count; i++)
            {
                bool active = i == _selectedIndex;
                Color fg = active
                    ? (activeFillOverride.HasValue ? MpvThemeEngine.AccessibleContentColor(activeFillOverride.Value) : _activeFg)
                    : _idleFg;
                _labels[i].SetTextColor(fg);
                MpvMotion.AnimateIconPop(_labels[i], active);
            }
            PositionIndicator(animated);
        }

        protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
        {
            base.OnSizeChanged(w, h, oldw, oldh);
            if (w > 0 && w != oldw)
                Post(() => PositionIndicator(animated: false));
        }

        private void PositionIndicator(bool animated)
        {
            if (_labels.Count == 0 || _row.Width <= 0) return;
            int slotW = _row.Width / _labels.Count;
            if (_indicator.LayoutParameters is LayoutParams lp && lp.Width != slotW)
            {
                lp.Width = slotW;
                _indicator.LayoutParameters = lp;
            }
            float targetX = slotW * _selectedIndex;
            if (!animated || MpvMotion.ShouldReduceMotion())
            {
                _indicator.TranslationX = targetX;
            }
            else
            {
                _indicator.Animate()?.Cancel();
                _indicator.Animate()?
                    .TranslationX(targetX)
                    .SetDuration(340)
                    .SetInterpolator(MpvMotion.ExpressiveDefault())
                    .Start();
            }
        }
    }

    /// <summary>
    /// Rounded pill search field with leading search icon matching mpvRx &amp; the recorded Settings screen.
    /// </summary>
    public static LinearLayout MakeSearchPill(Context ctx, string hint, out EditText inputView)
    {
        var p = MpvThemeEngine.Current;
        var pill = new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
        pill.SetGravity(GravityFlags.CenterVertical);
        pill.SetMinimumHeight(MpvThemeEngine.Dp(ctx, 46));
        pill.SetPadding(MpvThemeEngine.Dp(ctx, 14), 0, MpvThemeEngine.Dp(ctx, 14), 0);
        pill.Background = MpvShapes.Rounded(ctx, p.SurfaceContainerHigh, MpvShapes.PillDp, MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.30f), 1f);
        pill.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, MpvThemeEngine.Dp(ctx, 46))
        {
            BottomMargin = MpvThemeEngine.Dp(ctx, 8)
        };

        var icon = MakeIcon(ctx, Resource.Drawable.ic_mpvrx_search, 20, p.OnSurfaceVariant);
        if (icon.LayoutParameters is LinearLayout.LayoutParams ilp)
            ilp.RightMargin = MpvThemeEngine.Dp(ctx, 10);
        pill.AddView(icon);

        inputView = new EditText(ctx)
        {
            Hint = hint,
            TextSize = 13.5f,
            ImeOptions = global::Android.Views.InputMethods.ImeAction.Search
        };
        inputView.SetSingleLine(true);
        inputView.SetBackgroundColor(Color.Transparent);
        inputView.SetTextColor(p.OnSurface);
        inputView.SetHintTextColor(p.OnSurfaceVariant);
        inputView.Typeface = MpvThemeEngine.BodyRegular;
        inputView.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f);
        pill.AddView(inputView);

        return pill;
    }

    /// <summary>
    /// Displays an mpvRx-styled animated modal sheet (28dp corners, drag handle, ≤85% height in landscape,
    /// spring slide-up + dimmed scrim).
    /// </summary>
    public static Dialog ShowExpressiveSheet(Activity activity, string title, View content, string? subtitle = null, int maxHeightPercent = 85)
    {
        var p = MpvThemeEngine.Current;
        var dialog = new Dialog(activity, global::Android.Resource.Style.ThemeTranslucentNoTitleBar);
        dialog.Window?.SetBackgroundDrawable(new ColorDrawable(Color.Transparent));
        dialog.Window?.AddFlags(WindowManagerFlags.Fullscreen | WindowManagerFlags.LayoutNoLimits);
        var root = new FrameLayout(activity);
        var scrim = new View(activity)
        {
            LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
        };
        scrim.SetBackgroundColor(Color.Argb(150, 0, 0, 0));
        root.AddView(scrim);

        var sheet = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        sheet.SetPadding(MpvThemeEngine.Dp(activity, 20), MpvThemeEngine.Dp(activity, 10), MpvThemeEngine.Dp(activity, 20), MpvThemeEngine.Dp(activity, 18));
        sheet.Background = MpvShapes.RoundedCorners(
            activity,
            p.SurfaceContainerLow,
            28f, 28f, 24f, 24f,
            MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.35f),
            1f);
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
            sheet.Elevation = MpvThemeEngine.DpF(activity, 12f);

        int screenW = activity.Resources?.DisplayMetrics?.WidthPixels ?? 1920;
        int screenH = activity.Resources?.DisplayMetrics?.HeightPixels ?? 1080;
        int maxW = Math.Min(screenW - MpvThemeEngine.Dp(activity, 32), MpvThemeEngine.Dp(activity, 700));
        int maxH = (int)(screenH * (maxHeightPercent / 100f));

        var slp = new FrameLayout.LayoutParams(maxW, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom | GravityFlags.CenterHorizontal);
        slp.BottomMargin = MpvThemeEngine.Dp(activity, 10);
        sheet.LayoutParameters = slp;

        // Centered drag handle pill
        var handle = new View(activity)
        {
            LayoutParameters = new LinearLayout.LayoutParams(MpvThemeEngine.Dp(activity, 40), MpvThemeEngine.Dp(activity, 4))
            {
                Gravity = GravityFlags.CenterHorizontal,
                BottomMargin = MpvThemeEngine.Dp(activity, 12)
            }
        };
        handle.Background = MpvShapes.Rounded(activity, MpvThemeEngine.WithAlpha(p.OnSurfaceVariant, 0.45f), MpvShapes.PillDp);
        sheet.AddView(handle);

        // Header row
        var hdr = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        hdr.SetGravity(GravityFlags.CenterVertical);
        hdr.SetPadding(0, 0, 0, MpvThemeEngine.Dp(activity, 10));

        var hdrText = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        hdrText.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        hdrText.AddView(MakeText(activity, title, 18f, p.Primary, MpvThemeEngine.DisplayBold));
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var stv = MakeText(activity, subtitle, 12f, p.OnSurfaceVariant, MpvThemeEngine.BodyRegular);
            stv.SetPadding(0, MpvThemeEngine.Dp(activity, 2), 0, 0);
            hdrText.AddView(stv);
        }
        hdr.AddView(hdrText);

        var closeBtn = MakeCircleIconButton(activity, Resource.Drawable.ic_mpvrx_close, 36, 18, false, p.OnSurface, p.SurfaceContainerHigh);
        hdr.AddView(closeBtn);
        sheet.AddView(hdr);

        var bodyWrap = new FrameLayout(activity)
        {
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Math.Min(maxH - MpvThemeEngine.Dp(activity, 100), ViewGroup.LayoutParams.WrapContent))
        };
        if (content.LayoutParameters == null)
            content.LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        bodyWrap.AddView(content);
        sheet.AddView(bodyWrap);

        root.AddView(sheet);
        dialog.SetContentView(root);

        void DismissSmooth() => MpvMotion.AnimateSheetExit(sheet, scrim, () =>
        {
            try { if (dialog.IsShowing) dialog.Dismiss(); } catch { }
        });

        scrim.Click += (_, _) => DismissSmooth();
        closeBtn.Click += (_, _) => DismissSmooth();
        dialog.Show();
        MpvMotion.AnimateSheetEnter(sheet, scrim);
        return dialog;
    }

    /// <summary>
    /// Searchable expressive bottom-sheet picker replacing legacy AlertDialog pickers.
    /// </summary>
    public static void ShowSearchablePickerSheet(
        Activity activity,
        string title,
        IReadOnlyList<string> items,
        int selectedIndex,
        Action<int> onPicked,
        IReadOnlyList<string>? subtitles = null)
    {
        if (activity.IsFinishing || activity.IsDestroyed) return;
        var p = MpvThemeEngine.Current;
        var container = new LinearLayout(activity) { Orientation = Orientation.Vertical };

        var searchPill = MakeSearchPill(activity, $"Filter {title.ToLowerInvariant()}...", out var searchInput);
        container.AddView(searchPill);

        var indices = new List<int>(items.Count);
        for (int i = 0; i < items.Count; i++) indices.Add(i);

        int screenH = activity.Resources?.DisplayMetrics?.HeightPixels ?? 1080;
        int listH = Math.Min(MpvThemeEngine.Dp(activity, 290), (int)(screenH * 0.56f));

        var listView = new global::Android.Widget.ListView(activity)
        {
            DividerHeight = MpvThemeEngine.Dp(activity, 4),
            Divider = new ColorDrawable(Color.Transparent),
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, listH)
        };
        var adapter = new SheetPickerAdapter(activity, items, subtitles, indices, selectedIndex);
        listView.Adapter = adapter;
        if (selectedIndex >= 0 && selectedIndex < items.Count)
            listView.SetSelection(selectedIndex);
        container.AddView(listView);

        var dialog = ShowExpressiveSheet(activity, title, container, $"{items.Count} items");

        searchInput.TextChanged += (_, _) =>
        {
            string q = searchInput.Text?.Trim() ?? string.Empty;
            indices.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                bool match = string.IsNullOrEmpty(q)
                    || items[i].Contains(q, StringComparison.OrdinalIgnoreCase)
                    || (subtitles != null && i < subtitles.Count && subtitles[i].Contains(q, StringComparison.OrdinalIgnoreCase));
                if (match) indices.Add(i);
            }
            adapter.NotifyDataSetChanged();
        };

        listView.ItemClick += (_, e) =>
        {
            if (e.Position >= 0 && e.Position < indices.Count)
            {
                int origIdx = indices[e.Position];
                dialog.Dismiss();
                onPicked(origIdx);
            }
        };
    }

    private sealed class SheetPickerAdapter : BaseAdapter<string>
    {
        private readonly Context _ctx;
        private readonly IReadOnlyList<string> _items;
        private readonly IReadOnlyList<string>? _subtitles;
        private readonly List<int> _indices;
        private readonly int _selectedOrig;

        public SheetPickerAdapter(Context ctx, IReadOnlyList<string> items, IReadOnlyList<string>? subtitles, List<int> indices, int selectedOrig)
        {
            _ctx = ctx;
            _items = items;
            _subtitles = subtitles;
            _indices = indices;
            _selectedOrig = selectedOrig;
        }

        public override int Count => _indices.Count;
        public override string this[int position] => _items[_indices[position]];
        public override long GetItemId(int position) => _indices[position];

        public override View GetView(int position, View? convertView, ViewGroup? parent)
        {
            var p = MpvThemeEngine.Current;
            int orig = _indices[position];
            bool selected = orig == _selectedOrig;

            LinearLayout row;
            TextView titleTv;
            TextView subTv;
            ImageView checkIv;

            if (convertView is LinearLayout existing && existing.Tag is PickerHolder holder)
            {
                row = existing;
                titleTv = holder.Title;
                subTv = holder.Sub;
                checkIv = holder.Check;
            }
            else
            {
                row = new LinearLayout(_ctx) { Orientation = Orientation.Horizontal };
                row.SetGravity(GravityFlags.CenterVertical);
                row.SetMinimumHeight(MpvThemeEngine.Dp(_ctx, 54));
                row.SetPadding(MpvThemeEngine.Dp(_ctx, 14), MpvThemeEngine.Dp(_ctx, 8), MpvThemeEngine.Dp(_ctx, 14), MpvThemeEngine.Dp(_ctx, 8));

                var col = new LinearLayout(_ctx) { Orientation = Orientation.Vertical };
                col.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
                titleTv = MakeText(_ctx, "", 14f, p.OnSurface, MpvThemeEngine.BodySemiBold);
                titleTv.SetSingleLine(true);
                titleTv.Ellipsize = TextUtils.TruncateAt.End;
                col.AddView(titleTv);

                subTv = MakeText(_ctx, "", 11.5f, p.OnSurfaceVariant, MpvThemeEngine.BodyRegular);
                subTv.SetSingleLine(true);
                subTv.Ellipsize = TextUtils.TruncateAt.End;
                col.AddView(subTv);
                row.AddView(col);

                checkIv = MakeIcon(_ctx, Resource.Drawable.ic_mpvrx_check, 20, p.Primary);
                row.AddView(checkIv);
                row.Tag = new PickerHolder(titleTv, subTv, checkIv);
            }

            row.Background = MpvShapes.Rounded(
                _ctx,
                selected ? MpvThemeEngine.WithAlpha(p.Primary, 0.16f) : p.SurfaceContainer,
                selected ? 16f : 12f,
                selected ? p.Primary : MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.22f),
                selected ? 1.5f : 1f);

            titleTv.Text = _items[orig];
            titleTv.SetTextColor(selected ? p.Primary : p.OnSurface);
            string sub = (_subtitles != null && orig < _subtitles.Count) ? _subtitles[orig] : string.Empty;
            subTv.Text = sub;
            subTv.Visibility = string.IsNullOrWhiteSpace(sub) ? ViewStates.Gone : ViewStates.Visible;
            checkIv.Visibility = selected ? ViewStates.Visible : ViewStates.Gone;
            return row;
        }

        private sealed class PickerHolder : Java.Lang.Object
        {
            public readonly TextView Title;
            public readonly TextView Sub;
            public readonly ImageView Check;
            public PickerHolder(TextView title, TextView sub, ImageView check)
            {
                Title = title; Sub = sub; Check = check;
            }
        }
    }
}
