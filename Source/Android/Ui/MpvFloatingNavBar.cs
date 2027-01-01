#nullable enable

using System;
using System.Collections.Generic;
using Android.Content;
using Android.Content.Res;
using Android.OS;
using Android.Views;
using Android.Widget;
using Color = Android.Graphics.Color;
using Orientation = Android.Widget.Orientation;

namespace Orts.Android.Ui;

/// <summary>
/// Signature mpvRx floating translucent pill bottom navigation bar (matching jellyfin.jpg)
/// with spring-animated sliding active pill indicator, icon scale pop, and press feedback.
/// </summary>
public sealed class MpvFloatingNavBar : FrameLayout
{
    public sealed record NavItem(string Label, int IconResId);

    private readonly LinearLayout _row;
    private readonly View _indicator;
    private readonly List<LinearLayout> _tabViews = new();
    private readonly List<ImageView> _icons = new();
    private readonly List<TextView> _labels = new();
    private int _selectedIndex;
    private readonly Action<int> _onSelect;

    public MpvFloatingNavBar(Context ctx, IReadOnlyList<NavItem> items, int initialIndex, Action<int> onSelect) : base(ctx)
    {
        var p = MpvThemeEngine.Current;
        _selectedIndex = Math.Clamp(initialIndex, 0, Math.Max(0, items.Count - 1));
        _onSelect = onSelect;

        int padH = MpvThemeEngine.Dp(ctx, 8);
        int padV = MpvThemeEngine.Dp(ctx, 6);
        SetPadding(padH, padV, padH, padV);

        Color glassFill = MpvThemeEngine.GlassEnabled
            ? MpvThemeEngine.WithAlpha(p.SurfaceContainerHigh, 0.86f)
            : p.SurfaceContainerHigh;
        Color rim = MpvThemeEngine.WithAlpha(Color.White, MpvThemeEngine.GlassEnabled ? 0.18f : 0.08f);
        Background = MpvShapes.Rounded(ctx, glassFill, MpvShapes.PillDp, rim, 1f);
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
            Elevation = MpvThemeEngine.DpF(ctx, 10f);

        _indicator = new View(ctx)
        {
            LayoutParameters = new LayoutParams(0, ViewGroup.LayoutParams.MatchParent, GravityFlags.Left | GravityFlags.CenterVertical)
        };
        _indicator.Background = MpvShapes.Rounded(ctx, MpvThemeEngine.WithAlpha(p.Primary, 0.22f), MpvShapes.PillDp, MpvThemeEngine.WithAlpha(p.Primary, 0.45f), 1f);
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
            var item = items[i];
            // Vertical tab (icon above label) — the standard mobile bottom-nav layout. With 5 tabs
            // a horizontal icon+label row clips the words ("Settings" → "Settin…"); stacking puts the
            // label at the full slot width so every word fits on any screen.
            var tab = new LinearLayout(ctx)
            {
                Orientation = Orientation.Vertical,
                Clickable = true,
                Focusable = true
            };
            tab.SetGravity(GravityFlags.Center);
            tab.SetPadding(MpvThemeEngine.Dp(ctx, 3), MpvThemeEngine.Dp(ctx, 5), MpvThemeEngine.Dp(ctx, 3), MpvThemeEngine.Dp(ctx, 5));
            tab.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f);

            var icon = MpvComponents.MakeIcon(ctx, item.IconResId, 19, idx == _selectedIndex ? p.Primary : p.OnSurfaceVariant);
            if (icon.LayoutParameters is LinearLayout.LayoutParams ilp)
                ilp.BottomMargin = MpvThemeEngine.Dp(ctx, 2);
            tab.AddView(icon);

            var tv = MpvComponents.MakeText(ctx, item.Label, 10.5f, idx == _selectedIndex ? p.Primary : p.OnSurfaceVariant,
                idx == _selectedIndex ? MpvThemeEngine.BodyBold : MpvThemeEngine.BodyMedium);
            tv.SetSingleLine(true);
            tv.SetGravity(GravityFlags.CenterHorizontal);
            tab.AddView(tv);

            MpvMotion.AttachPressFeedback(tab, 0.94f, haptics: true);
            tab.Click += (_, _) =>
            {
                if (_selectedIndex != idx)
                {
                    SetSelected(idx, animated: true);
                    _onSelect(idx);
                }
            };

            _tabViews.Add(tab);
            _icons.Add(icon);
            _labels.Add(tv);
            _row.AddView(tab);
        }

        Post(() => MoveIndicator(animated: false));
    }

    public int SelectedIndex => _selectedIndex;

    public void SetSelected(int index, bool animated = true)
    {
        if (_tabViews.Count == 0) return;
        _selectedIndex = Math.Clamp(index, 0, _tabViews.Count - 1);
        var p = MpvThemeEngine.Current;
        for (int i = 0; i < _tabViews.Count; i++)
        {
            bool active = i == _selectedIndex;
            Color c = active ? p.Primary : p.OnSurfaceVariant;
            _icons[i].ImageTintList = ColorStateList.ValueOf(c);
            _labels[i].SetTextColor(c);
            _labels[i].Typeface = active ? MpvThemeEngine.BodyBold : MpvThemeEngine.BodyMedium;
            MpvMotion.AnimateIconPop(_icons[i], active);
        }
        MoveIndicator(animated);
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        if (w > 0 && w != oldw)
            Post(() => MoveIndicator(animated: false));
    }

    private void MoveIndicator(bool animated)
    {
        if (_tabViews.Count == 0 || _row.Width <= 0) return;
        int slotW = _row.Width / _tabViews.Count;
        if (_indicator.LayoutParameters is LayoutParams lp && lp.Width != slotW)
        {
            lp.Width = slotW;
            _indicator.LayoutParameters = lp;
        }
        float tx = slotW * _selectedIndex;
        if (!animated || MpvMotion.ShouldReduceMotion())
        {
            _indicator.TranslationX = tx;
        }
        else
        {
            _indicator.Animate()?.Cancel();
            _indicator.Animate()?
                .TranslationX(tx)
                .SetDuration(360)
                .SetInterpolator(MpvMotion.ExpressiveDefault())
                .Start();
        }
    }
}
