#nullable enable

using System;
using System.Collections.Generic;
using Android.Content;
using Android.Graphics;
using Android.Text;
using Android.Views;
using Android.Widget;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace Orts.Android.Ui;

/// <summary>
/// Material 3 Expressive composition components for the redesigned launcher screens
/// (Settings + Consist Studio). Purely additive on top of MpvThemeEngine / MpvShapes /
/// MpvComponents / MpvMotion — every existing screen keeps its current helpers, so the
/// Drive tab and bottom bar are untouched.
///
/// Expressive ingredients used here:
///  - tonal surface hierarchy (SurfaceContainerLow/High steps instead of one flat fill)
///  - large expressive corner radii (18-26dp) and connected segmented pills
///  - filled+checked selected states with the accessible-content color for contrast
///  - spring press feedback with haptics (MpvMotion) on every interactive element
/// </summary>
public static class M3EComponents
{
    /// <summary>
    /// Tonal group card: expressive large radius, tonal surface step by level
    /// (0 = container low, 1 = container, 2 = container high), hairline outline,
    /// no accent bar. The building block for M3E grouped settings sections.
    /// </summary>
    public static LinearLayout MakeTonalCard(Context ctx, LinearLayout? parent, int level = 0, int bottomMarginDp = 14, float radiusDp = 26f)
    {
        var p = MpvThemeEngine.Current;
        var fill = level switch
        {
            1 => p.SurfaceContainer,
            2 => p.SurfaceContainerHigh,
            _ => p.SurfaceContainerLow,
        };
        var card = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        card.Background = MpvShapes.Rounded(ctx, fill, radiusDp, MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.16f), 1f);
        card.SetPadding(MpvThemeEngine.Dp(ctx, 16), MpvThemeEngine.Dp(ctx, 14), MpvThemeEngine.Dp(ctx, 16), MpvThemeEngine.Dp(ctx, 14));
        card.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = MpvThemeEngine.Dp(ctx, bottomMarginDp),
        };
        parent?.AddView(card);
        return card;
    }

    /// <summary>
    /// M3E segmented button row: connected segments sharing one pill outline; the
    /// selected segment is tonally filled with the accent, checked and bold.
    /// Call Refresh(index) when the selection changes.
    /// </summary>
    public static (LinearLayout Row, Action<int> Refresh) MakeSegmentedRow(Context ctx, string[] labels, int selected, Action<int> onSelected, string accentHex = "#E8B5EF", int heightDp = 44)
    {
        var p = MpvThemeEngine.Current;
        var accent = LauncherTheme.ResolveAccent(accentHex);
        var row = new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
        var segs = new List<Button>(labels.Length);

        for (int i = 0; i < labels.Length; i++)
        {
            var b = new Button(ctx) { Text = labels[i], TextSize = 12.5f };
            b.SetAllCaps(false);
            b.SetSingleLine(true);
            b.Ellipsize = TextUtils.TruncateAt.End;
            b.SetIncludeFontPadding(false);
            b.Gravity = (int)(GravityFlags.Center | GravityFlags.CenterVertical);
            b.SetMinWidth(0);
            b.SetMinHeight(0);
            b.SetPadding(MpvThemeEngine.Dp(ctx, 6), 0, MpvThemeEngine.Dp(ctx, 6), 0);
            b.LayoutParameters = new LinearLayout.LayoutParams(0, MpvThemeEngine.Dp(ctx, heightDp), 1f)
            {
                RightMargin = i == labels.Length - 1 ? 0 : MpvThemeEngine.Dp(ctx, 2),
            };
            int idx = i;
            b.Click += (_, _) => onSelected(idx);
            MpvMotion.AttachPressFeedback(b, 0.97f, haptics: true);
            row.AddView(b);
            segs.Add(b);
        }

        void Refresh(int sel)
        {
            for (int i = 0; i < segs.Count; i++)
            {
                var b = segs[i];
                bool on = i == sel;
                // Connected pill chain: outer ends fully round, joints slightly round.
                float tl = i == 0 ? 18f : 6f;
                float tr = i == segs.Count - 1 ? 18f : 6f;
                var fill = on ? MpvThemeEngine.WithAlpha(accent, 0.26f) : p.SurfaceContainerLow;
                var stroke = on ? accent : MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.30f);
                b.Background = MpvShapes.RoundedCorners(ctx, fill, tl, tr, tr, tl, stroke, on ? 1.6f : 1f);
                b.SetTextColor(on ? accent : p.OnSurfaceVariant);
                b.Typeface = on ? MpvThemeEngine.BodyBold : MpvThemeEngine.BodyMedium;
                string raw = labels[i];
                b.Text = on ? "\u2713 " + raw : raw;
            }
        }

        Refresh(selected);
        return (row, Refresh);
    }

    /// <summary>
    /// M3E selectable card (presets / options): large expressive radius, tonal
    /// selected fill with accent stroke and a check badge. Weight-1 layout so a
    /// row of cards splits evenly (matches the existing preset-pill pattern).
    /// Click always selects (true); the caller enforces single-selection and
    /// Refresh()es every card in the group.
    /// </summary>
    public static (LinearLayout Card, Action<bool> Refresh) MakeSelectableCard(Context ctx, LinearLayout parent, string title, string subtitle, bool selected, Action<bool> onSelect, string accentHex = "#E8B5EF")
    {
        var p = MpvThemeEngine.Current;
        var accent = LauncherTheme.ResolveAccent(accentHex);

        var card = new LinearLayout(ctx) { Orientation = Orientation.Vertical, Clickable = true, Focusable = true };
        card.SetPadding(MpvThemeEngine.Dp(ctx, 14), MpvThemeEngine.Dp(ctx, 12), MpvThemeEngine.Dp(ctx, 14), MpvThemeEngine.Dp(ctx, 12));
        card.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        {
            RightMargin = MpvThemeEngine.Dp(ctx, 8),
        };

        var titleRow = new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
        titleRow.SetGravity(GravityFlags.CenterVertical);
        var t = MpvComponents.MakeText(ctx, title, 13.5f, p.OnSurface, MpvThemeEngine.BodyBold);
        t.SetSingleLine(true);
        t.Ellipsize = TextUtils.TruncateAt.End;
        t.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        {
            RightMargin = MpvThemeEngine.Dp(ctx, 6),
        };
        titleRow.AddView(t);
        var badge = MpvComponents.MakeText(ctx, "\u2713", 13.5f, accent, MpvThemeEngine.BodyBold);
        badge.Visibility = selected ? ViewStates.Visible : ViewStates.Gone;
        titleRow.AddView(badge);
        card.AddView(titleRow);

        var s = MpvComponents.MakeText(ctx, subtitle, 11f, p.OnSurfaceVariant, MpvThemeEngine.BodyRegular);
        s.SetSingleLine(true);
        s.Ellipsize = TextUtils.TruncateAt.End;
        s.SetPadding(0, MpvThemeEngine.Dp(ctx, 3), 0, 0);
        card.AddView(s);

        void Refresh(bool on)
        {
            var bg = MpvShapes.Rounded(
                ctx,
                on ? MpvThemeEngine.WithAlpha(accent, 0.18f) : p.SurfaceContainerLow,
                on ? 22f : 18f,
                on ? accent : MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.30f),
                on ? 1.8f : 1f);
            card.Background = MpvShapes.WithRipple(bg, MpvThemeEngine.WithAlpha(accent, 0.25f));
            t.SetTextColor(on ? accent : p.OnSurface);
            s.SetTextColor(on ? p.OnSurface : p.OnSurfaceVariant);
            badge.Visibility = on ? ViewStates.Visible : ViewStates.Gone;
        }

        Refresh(selected);
        card.Click += (_, _) => onSelect(true);
        MpvMotion.AttachPressFeedback(card, 0.96f, haptics: true);
        parent.AddView(card);
        return (card, Refresh);
    }

    /// <summary>
    /// M3E primary action button: full pill, solid accent fill, accessible content
    /// color for the label, contrasting spring ripple. For hero actions
    /// ("SAVE CONSIST", "START", ...).
    /// </summary>
    public static Button MakePrimaryActionButton(Context ctx, string text, string accentHex = "#E8B5EF", int heightDp = 52)
    {
        var accent = LauncherTheme.ResolveAccent(accentHex);
        var contentColor = MpvThemeEngine.AccessibleContentColor(accent);
        var b = new Button(ctx) { Text = text, TextSize = 14.5f };
        b.SetAllCaps(false);
        b.SetSingleLine(true);
        b.Ellipsize = TextUtils.TruncateAt.End;
        b.SetIncludeFontPadding(false);
        b.Typeface = MpvThemeEngine.BodyBold;
        b.SetTextColor(contentColor);
        b.SetMinimumHeight(MpvThemeEngine.Dp(ctx, heightDp));
        b.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, MpvThemeEngine.Dp(ctx, heightDp));
        var bg = MpvShapes.Rounded(ctx, accent, MpvShapes.PillDp);
        b.Background = MpvShapes.WithRipple(bg, MpvThemeEngine.WithAlpha(contentColor, 0.22f));
        MpvMotion.AttachPressFeedback(b, 0.96f, haptics: true);
        return b;
    }
}
