#nullable enable

using System;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Views;
using Android.Widget;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;
using OsBuild = Android.OS.Build;

namespace Orts.Android.Ui;

/// <summary>
/// Faithful Open Rails adaptation of mpvRx's About screen (about-screen.jpg):
/// hero gradient card with app icon, expressive display wordmark, Libraries &amp; GitHub pills,
/// Device Info readout, Design Credits, and quick storage/log actions.
/// </summary>
public static class MpvAboutView
{
    public static View Build(Activity activity, Action onOpenThemes, Action onOpenStorage, Action onOpenLastError)
    {
        var p = MpvThemeEngine.Current;
        var scroll = new ScrollView(activity) { FillViewport = true };
        var body = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        body.SetPadding(0, 0, 0, MpvThemeEngine.Dp(activity, 92));

        // Hero Gradient Card (matching mpvRx about-screen.jpg)
        var hero = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        var heroGrad = new GradientDrawable(
            GradientDrawable.Orientation.TlBr,
            new[]
            {
                MpvThemeEngine.CompositeOver(MpvThemeEngine.WithAlpha(p.Primary, 0.22f), p.SurfaceContainerHigh).ToArgb(),
                MpvThemeEngine.CompositeOver(MpvThemeEngine.WithAlpha(p.Tertiary, 0.14f), p.SurfaceContainer).ToArgb()
            });
        heroGrad.SetCornerRadius(MpvThemeEngine.DpF(activity, 28f));
        heroGrad.SetStroke(Math.Max(1, MpvThemeEngine.Dp(activity, 1f)), MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.35f));
        hero.Background = heroGrad;
        hero.SetPadding(MpvThemeEngine.Dp(activity, 20), MpvThemeEngine.Dp(activity, 20), MpvThemeEngine.Dp(activity, 20), MpvThemeEngine.Dp(activity, 20));
        hero.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = MpvThemeEngine.Dp(activity, 10)
        };

        var topRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        topRow.SetGravity(GravityFlags.CenterVertical);

        var iconCard = new FrameLayout(activity)
        {
            LayoutParameters = new LinearLayout.LayoutParams(MpvThemeEngine.Dp(activity, 68), MpvThemeEngine.Dp(activity, 68))
            {
                RightMargin = MpvThemeEngine.Dp(activity, 16)
            }
        };
        iconCard.Background = MpvShapes.Rounded(activity, Color.Black, 20f, MpvThemeEngine.WithAlpha(p.Primary, 0.4f), 1f);
        var appIcon = new ImageView(activity);
        appIcon.SetImageResource(Resource.Drawable.ic_launcher);
        appIcon.SetScaleType(ImageView.ScaleType.CenterCrop);
        appIcon.LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
        iconCard.AddView(appIcon);
        topRow.AddView(iconCard);

        var titleCol = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        titleCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        titleCol.AddView(MpvComponents.MakeText(activity, "OpenRails Android", 24f, p.OnSurface, MpvThemeEngine.DisplayBlack));
        var ver = MpvComponents.MakeText(activity, "v1.1 · mpvRx Expressive UI Edition", 12.5f, p.OnSurfaceVariant, MpvThemeEngine.BodyMedium);
        ver.SetPadding(0, MpvThemeEngine.Dp(activity, 2), 0, MpvThemeEngine.Dp(activity, 2));
        titleCol.AddView(ver);
        var credits = MpvComponents.MakeText(activity, "Made by Anmol — with the help of Antigravity", 12f, MpvThemeEngine.WithAlpha(p.OnSurfaceVariant, 0.85f), MpvThemeEngine.BodyMedium);
        credits.SetPadding(0, 0, 0, MpvThemeEngine.Dp(activity, 6));
        titleCol.AddView(credits);

        var badgesRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        badgesRow.AddView(MpvComponents.MakeBadgePill(activity, "MonoGame 3.8.6", MpvThemeEngine.WithAlpha(p.Primary, 0.22f), p.Primary));
        var bGap = new View(activity) { LayoutParameters = new LinearLayout.LayoutParams(MpvThemeEngine.Dp(activity, 6), 1) };
        badgesRow.AddView(bGap);
        badgesRow.AddView(MpvComponents.MakeBadgePill(activity, ".NET 10 ARM64", MpvThemeEngine.WithAlpha(p.Secondary, 0.20f), p.Secondary));
        titleCol.AddView(badgesRow);
        topRow.AddView(titleCol);
        hero.AddView(topRow);

        // Dual Primary Pills (exact match to mpvRx Libraries & GitHub buttons)
        var btnRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        btnRow.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = MpvThemeEngine.Dp(activity, 18),
            BottomMargin = MpvThemeEngine.Dp(activity, 16)
        };
        var themesBtn = MpvComponents.MakePillButton(activity, "Themes & Glass", Resource.Drawable.ic_mpvrx_palette, primary: true, heightDp: 46, onClick: onOpenThemes);
        themesBtn.LayoutParameters = new LinearLayout.LayoutParams(0, MpvThemeEngine.Dp(activity, 46), 1f) { RightMargin = MpvThemeEngine.Dp(activity, 10) };
        btnRow.AddView(themesBtn);

        var ghBtn = MpvComponents.MakePillButton(activity, "GitHub", Resource.Drawable.ic_mpvrx_github, primary: true, heightDp: 46, onClick: () =>
        {
            try
            {
                var intent = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse("https://github.com/Anmol1008-2009/OPEN-RAIL-ANDROID"));
                activity.StartActivity(intent);
            }
            catch { }
        });
        ghBtn.LayoutParameters = new LinearLayout.LayoutParams(0, MpvThemeEngine.Dp(activity, 46), 1f);
        btnRow.AddView(ghBtn);
        hero.AddView(btnRow);

        // Device Info Block
        var infoHdr = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        infoHdr.SetGravity(GravityFlags.CenterVertical);
        var infoIcon = MpvComponents.MakeIcon(activity, Resource.Drawable.ic_mpvrx_info, 18, p.OnSurface);
        if (infoIcon.LayoutParameters is LinearLayout.LayoutParams iilp) iilp.RightMargin = MpvThemeEngine.Dp(activity, 8);
        infoHdr.AddView(infoIcon);
        infoHdr.AddView(MpvComponents.MakeText(activity, "Device & Runtime Info", 14.5f, p.OnSurface, MpvThemeEngine.BodyBold));
        hero.AddView(infoHdr);

        string infoText =
            $"Android version: {OsBuild.VERSION.Release} (API {(int)OsBuild.VERSION.SdkInt})\n" +
            $"Device: {OsBuild.Manufacturer} {OsBuild.Model} ({OsBuild.Device})\n" +
            $"Active theme: {MpvThemeEngine.ThemeName}" + (MpvThemeEngine.AmoledMode ? " • AMOLED" : "") + "\n" +
            $"Liquid Glass: {(MpvThemeEngine.GlassEnabled ? $"ON ({MpvThemeEngine.GlassOpacityPercent}%)" : "OFF")} • Motion: {(MpvThemeEngine.ReduceMotion ? "Reduced" : "Expressive Springs")}\n" +
            $"Font: {(MpvThemeEngine.UseRoundedFont ? "Google Sans Flex (ROND=100)" : "System Sans")}";
        var infoTv = MpvComponents.MakeText(activity, infoText, 12f, p.OnSurfaceVariant, MpvThemeEngine.BodyRegular, tabular: true);
        infoTv.SetLineSpacing(MpvThemeEngine.DpF(activity, 2f), 1.15f);
        infoTv.SetPadding(0, MpvThemeEngine.Dp(activity, 8), 0, 0);
        hero.AddView(infoTv);

        body.AddView(hero);

        // Utilities & Credits
        body.AddView(MpvComponents.MakeSectionHeader(activity, "Credits & Diagnostics"));
        var group = MpvComponents.MakeConnectedGroup(activity);
        group.AddView(MpvComponents.MakeListRow(
            activity,
            Resource.Drawable.ic_mpvrx_folder,
            "Content Folders & Permissions",
            "Manage /OpenRails/Train Simulation storage and All Files Access",
            out _, showChevron: true, onClick: onOpenStorage));
        group.AddView(MpvComponents.MakeListRow(
            activity,
            Resource.Drawable.ic_mpvrx_warning,
            "Inspect Last Game Log",
            "Check android_debug.log for missing stock or runtime errors",
            out _, showChevron: true, onClick: onOpenLastError));
        group.AddView(MpvComponents.MakeListRow(
            activity,
            Resource.Drawable.ic_mpvrx_library_cube,
            "UI Design Inspiration: mpvRx",
            "Color palettes, Google Sans Flex font, shapes & spring motion adapted from Riteshp2001/mpvRx (AGPL-3.0-or-later)",
            out _, showChevron: true, onClick: () =>
            {
                try
                {
                    var intent = new Intent(Intent.ActionView, global::Android.Net.Uri.Parse("https://github.com/Riteshp2001/mpvRx"));
                    activity.StartActivity(intent);
                }
                catch { }
            }));
        group.AddView(MpvComponents.MakeListRow(
            activity,
            Resource.Drawable.ic_mpvrx_train,
            "Open Rails Project",
            "Open-source train simulator core engine (GPL-3.0)",
            out _, showChevron: false));
        MpvComponents.ApplyConnectedCorners(activity, group);
        body.AddView(group);

        scroll.AddView(body);
        return scroll;
    }
}
