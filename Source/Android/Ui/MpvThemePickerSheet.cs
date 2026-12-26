#nullable enable

using System;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace Orts.Android.Ui;

/// <summary>
/// Live 32-theme preview picker sheet + AMOLED + Dynamic Material You + Liquid Glass &amp; Motion tuning.
/// Tapping any palette triggers mpvRx's signature feathered radial reveal from the tapped swatch!
/// </summary>
public static class MpvThemePickerSheet
{
    public static void Show(Activity activity, ViewGroup revealHost, Action onThemeApplied)
    {
        if (activity.IsFinishing || activity.IsDestroyed) return;
        var p = MpvThemeEngine.Current;
        var scroll = new ScrollView(activity) { FillViewport = true };
        var body = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        body.SetPadding(0, 0, 0, MpvThemeEngine.Dp(activity, 8));

        Dialog? sheetDialog = null;

        // Display & Glass Quick Switches (Connected Card Group)
        var group = MpvComponents.MakeConnectedGroup(activity);
        group.AddView(MpvComponents.MakeIconSwitchRow(
            activity,
            Resource.Drawable.ic_mpvrx_sparkle,
            "AMOLED Pure Black",
            "True #000000 background for OLED displays",
            MpvThemeEngine.AmoledMode,
            val =>
            {
                MpvThemeEngine.SetAmoled(activity, val, notify: false);
                sheetDialog?.Dismiss();
                MpvMotion.RunThemeReveal(activity, revealHost, revealHost.Width * 0.5f, revealHost.Height * 0.5f, onThemeApplied);
            }));
        group.AddView(MpvComponents.MakeIconSwitchRow(
            activity,
            Resource.Drawable.ic_mpvrx_layers,
            "Liquid Glass Surfaces",
            "Translucent specular glass buttons & bars",
            MpvThemeEngine.GlassEnabled,
            val =>
            {
                MpvThemeEngine.SetGlass(activity, val, MpvThemeEngine.GlassOpacityPercent, MpvThemeEngine.GlassBorderEnabled, notify: false);
                onThemeApplied();
            }));
        group.AddView(MpvComponents.MakeIconSwitchRow(
            activity,
            Resource.Drawable.ic_mpvrx_tune,
            "Rounded Google Sans Flex Font",
            "Use bundled variable rounded font from mpvRx",
            MpvThemeEngine.UseRoundedFont,
            val =>
            {
                MpvThemeEngine.SetRoundedFont(activity, val, notify: false);
                sheetDialog?.Dismiss();
                onThemeApplied();
            }));
        group.AddView(MpvComponents.MakeIconSwitchRow(
            activity,
            Resource.Drawable.ic_mpvrx_speed,
            "Reduce Motion",
            "Disable spring and radial reveal animations",
            MpvThemeEngine.ReduceMotion,
            val => MpvThemeEngine.SetReduceMotion(activity, val, notify: false)));
        MpvComponents.ApplyConnectedCorners(activity, group);
        body.AddView(group);

        // Glass opacity slider
        var sliderCard = MpvComponents.MakeCard(activity, 20, padH: 4, padV: 2);
        sliderCard.AddView(MpvComponents.MakeExpressiveSliderRow(
            activity,
            Resource.Drawable.ic_mpvrx_eye,
            "Glass Surface Opacity",
            25, 100,
            MpvThemeEngine.GlassOpacityPercent,
            v => $"{v}%",
            v =>
            {
                MpvThemeEngine.SetGlass(activity, MpvThemeEngine.GlassEnabled, v, MpvThemeEngine.GlassBorderEnabled, notify: false);
                onThemeApplied();
            }));
        body.AddView(sliderCard);

        // 32-Theme Grid (4 columns in landscape)
        body.AddView(MpvComponents.MakeSectionHeader(activity, "Color Themes", "32 mpvRx palettes", topMarginDp: 10));

        const int cols = 4;
        var themes = MpvThemeEngine.Themes;
        for (int i = 0; i < themes.Count; i += cols)
        {
            var row = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
            row.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            {
                BottomMargin = MpvThemeEngine.Dp(activity, 8)
            };
            for (int c = 0; c < cols; c++)
            {
                int idx = i + c;
                if (idx >= themes.Count)
                {
                    var spacer = new View(activity)
                    {
                        LayoutParameters = new LinearLayout.LayoutParams(0, 1, 1f)
                    };
                    row.AddView(spacer);
                    continue;
                }
                var seed = themes[idx];
                bool selected = string.Equals(seed.Name, MpvThemeEngine.ThemeName, StringComparison.OrdinalIgnoreCase);
                var card = BuildThemeSwatchCard(activity, seed, selected);
                if (card.LayoutParameters is LinearLayout.LayoutParams clp && c < cols - 1)
                    clp.RightMargin = MpvThemeEngine.Dp(activity, 8);
                card.Click += (_, _) =>
                {
                    int[] loc = new int[2];
                    card.GetLocationInWindow(loc);
                    float cx = loc[0] + card.Width * 0.5f;
                    float cy = loc[1] + card.Height * 0.5f;
                    sheetDialog?.Dismiss();
                    MpvThemeEngine.SetTheme(activity, seed.Name, notify: false);
                    MpvMotion.RunThemeReveal(activity, revealHost, cx, cy, onThemeApplied);
                };
                row.AddView(card);
            }
            body.AddView(row);
        }

        scroll.AddView(body);
        sheetDialog = MpvComponents.ShowExpressiveSheet(activity, "Appearance & Themes", scroll, "Tap any palette for live radial transition", maxHeightPercent: 88);
    }

    private static LinearLayout BuildThemeSwatchCard(Context ctx, MpvThemeEngine.ThemeSeed seed, bool selected)
    {
        var p = MpvThemeEngine.Current;
        var previewBg = MpvThemeEngine.AmoledMode ? Color.Black : Color.ParseColor(seed.BackgroundDark);
        var prim = Color.ParseColor(seed.PrimaryDark);
        var sec = Color.ParseColor(seed.SecondaryDark);
        var tert = Color.ParseColor(seed.TertiaryDark);

        var card = new LinearLayout(ctx)
        {
            Orientation = Orientation.Vertical,
            Clickable = true,
            Focusable = true
        };
        card.SetPadding(MpvThemeEngine.Dp(ctx, 10), MpvThemeEngine.Dp(ctx, 10), MpvThemeEngine.Dp(ctx, 10), MpvThemeEngine.Dp(ctx, 9));
        card.Background = MpvShapes.WithRipple(
            MpvShapes.Rounded(ctx, previewBg, 18f, selected ? prim : MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.35f), selected ? 2.5f : 1f),
            MpvThemeEngine.WithAlpha(prim, 0.28f));
        card.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);

        // Mini preview swatches row
        var dots = new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
        dots.SetGravity(GravityFlags.CenterVertical);
        dots.SetPadding(0, 0, 0, MpvThemeEngine.Dp(ctx, 8));

        AddDot(ctx, dots, prim, 20, 10);
        AddDot(ctx, dots, sec, 16, 8);
        AddDot(ctx, dots, tert, 14, 7);
        if (selected)
        {
            var spacer = new View(ctx) { LayoutParameters = new LinearLayout.LayoutParams(0, 1, 1f) };
            dots.AddView(spacer);
            dots.AddView(MpvComponents.MakeIcon(ctx, Resource.Drawable.ic_mpvrx_check, 16, prim));
        }
        card.AddView(dots);

        var nameTv = MpvComponents.MakeText(ctx, seed.Name, 12f, selected ? prim : Color.ParseColor("#F0EBF2"), MpvThemeEngine.BodyBold);
        nameTv.SetSingleLine(true);
        card.AddView(nameTv);

        MpvMotion.AttachPressFeedback(card, 0.94f, haptics: true);
        return card;
    }

    private static void AddDot(Context ctx, LinearLayout parent, Color color, int sizeDp, int radiusDp)
    {
        var dot = new View(ctx)
        {
            LayoutParameters = new LinearLayout.LayoutParams(MpvThemeEngine.Dp(ctx, sizeDp), MpvThemeEngine.Dp(ctx, sizeDp))
            {
                RightMargin = MpvThemeEngine.Dp(ctx, 4)
            }
        };
        dot.Background = MpvShapes.Rounded(ctx, color, radiusDp);
        parent.AddView(dot);
    }
}
