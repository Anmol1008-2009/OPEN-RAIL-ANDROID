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

namespace Orts.Android;

/// <summary>
/// Design system tokens and mobile-first (>=48dp touch targets) view factories
/// for the dark rail-sim Open Rails Android launcher.
/// </summary>
internal static class LauncherTheme
{
    // Dark Rail-Sim Color Palette
    public const string BgRootTop = "#0B111A";
    public const string BgRootBottom = "#111A28";
    public const string BgRail = "#0D1522";
    public const string BgStatusBar = "#121C2C";
    public const string BgCard = "#162233";
    public const string BgCardElevated = "#1C2B40";
    public const string BgControl = "#101825";
    public const string BgSelected = "#1A324D";
    public const string BorderSubtle = "#26374E";
    public const string BorderStrong = "#354B68";

    public const string AccentAmber = "#F59E0B";
    public const string AccentAmberSoft = "#FBBF24";
    public const string AccentCyan = "#38BDF8";
    public const string AccentCyanDeep = "#0284C7";
    public const string AccentGreen = "#22C55E";
    public const string AccentGreenDark = "#15803D";
    public const string AccentRed = "#EF4444";

    public const string TextPrimary = "#F8FAFC";
    public const string TextSecondary = "#CBD5E1";
    public const string TextMuted = "#94A3B8";

    public const int MinTouchDp = 48;

    public static int Dp(Context ctx, int dp)
    {
        float density = ctx.Resources?.DisplayMetrics?.Density ?? 2f;
        return (int)Math.Ceiling(dp * density);
    }

    public static Drawable MakeRoundedBg(Context ctx, string fillHex, string strokeHex, int radiusDp, int strokeDp = 1)
    {
        var gd = new GradientDrawable();
        gd.SetColor(Color.ParseColor(fillHex));
        gd.SetCornerRadius(Dp(ctx, radiusDp));
        if (strokeDp > 0)
            gd.SetStroke(Dp(ctx, strokeDp), Color.ParseColor(strokeHex));
        return gd;
    }

    public static Drawable MakeRippleBg(Context ctx, Drawable content, string rippleHex = "#3338BDF8")
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
            return new RippleDrawable(ColorStateList.ValueOf(Color.ParseColor(rippleHex)), content, null);
        return content;
    }

    public static Drawable CreateRootCanvasDrawable()
    {
        return new GradientDrawable(
            GradientDrawable.Orientation.TlBr,
            new[] { Color.ParseColor(BgRootTop).ToArgb(), Color.ParseColor(BgRootBottom).ToArgb() });
    }

    public static LinearLayout MakeCard(Context ctx, LinearLayout? parent, string? title = null, string? accentHex = null, int bottomMarginDp = 12)
    {
        var card = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        card.Background = MakeRoundedBg(ctx, BgCard, BorderSubtle, 16, 1);
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
            card.Elevation = Dp(ctx, 2);
        card.SetPadding(Dp(ctx, 16), Dp(ctx, 14), Dp(ctx, 16), Dp(ctx, 14));
        card.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = Dp(ctx, bottomMarginDp)
        };

        if (!string.IsNullOrWhiteSpace(title))
        {
            var hdrRow = new LinearLayout(ctx) { Orientation = Orientation.Horizontal };
            hdrRow.SetGravity(GravityFlags.CenterVertical);
            hdrRow.SetPadding(0, 0, 0, Dp(ctx, 8));

            if (!string.IsNullOrEmpty(accentHex))
            {
                var dot = new View(ctx)
                {
                    LayoutParameters = new LinearLayout.LayoutParams(Dp(ctx, 4), Dp(ctx, 14)) { RightMargin = Dp(ctx, 8) }
                };
                dot.Background = MakeRoundedBg(ctx, accentHex, accentHex, 2, 0);
                hdrRow.AddView(dot);
            }

            var hdr = new TextView(ctx) { Text = title, TextSize = 12f };
            hdr.SetTextColor(Color.ParseColor(TextMuted));
            hdr.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
            hdrRow.AddView(hdr);
            card.AddView(hdrRow);
        }

        parent?.AddView(card);
        return card;
    }

    public static TextView MakeLabel(Context ctx, LinearLayout? parent, string text, string hexColor = TextSecondary, float sizeSp = 13.5f, bool bold = false)
    {
        var tv = new TextView(ctx) { Text = text, TextSize = sizeSp };
        tv.SetTextColor(Color.ParseColor(hexColor));
        tv.SetTypeface(Typeface.SansSerif, bold ? TypefaceStyle.Bold : TypefaceStyle.Normal);
        tv.SetPadding(0, Dp(ctx, 4), 0, Dp(ctx, 4));
        parent?.AddView(tv);
        return tv;
    }

    public static View MakeDivider(Context ctx, LinearLayout parent, int verticalMarginDp = 8)
    {
        var line = new View(ctx)
        {
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(ctx, 1))
            {
                TopMargin = Dp(ctx, verticalMarginDp),
                BottomMargin = Dp(ctx, verticalMarginDp)
            }
        };
        line.SetBackgroundColor(Color.ParseColor(BorderSubtle));
        parent.AddView(line);
        return line;
    }

    /// <summary>
    /// Creates a generous >=48dp touch-friendly selectable chip or action pill.
    /// </summary>
    public static Button MakeChipButton(Context ctx, string label, bool active, string accentHex = AccentCyan, int minHeightDp = MinTouchDp, int widthDp = 0)
    {
        int effectiveH = Math.Max(minHeightDp, MinTouchDp);
        var btn = new Button(ctx)
        {
            Text = label,
            TextSize = 13.5f
        };
        btn.SetAllCaps(false);
        btn.SetSingleLine(true);
        btn.Ellipsize = TextUtils.TruncateAt.End;
        btn.SetMinimumHeight(Dp(ctx, effectiveH));
        btn.SetMinHeight(Dp(ctx, effectiveH));
        btn.SetMinimumWidth(Dp(ctx, MinTouchDp));
        btn.SetMinWidth(Dp(ctx, MinTouchDp));
        btn.SetPadding(Dp(ctx, 14), Dp(ctx, 6), Dp(ctx, 14), Dp(ctx, 6));
        int w = widthDp > 0 ? Dp(ctx, widthDp) : ViewGroup.LayoutParams.WrapContent;
        btn.LayoutParameters = new LinearLayout.LayoutParams(w, Dp(ctx, effectiveH))
        {
            RightMargin = Dp(ctx, 8)
        };
        StyleChipButton(ctx, btn, active, accentHex);
        return btn;
    }

    public static void StyleChipButton(Context ctx, Button btn, bool active, string accentHex = AccentCyan, bool filledActive = false)
    {
        string fill = active ? (filledActive ? accentHex : BgSelected) : BgControl;
        string stroke = active ? accentHex : BorderStrong;
        int strokeDp = active ? 2 : 1;
        var bg = MakeRoundedBg(ctx, fill, stroke, 12, strokeDp);
        btn.Background = MakeRippleBg(ctx, bg);
        btn.SetTextColor(Color.ParseColor(active ? (filledActive ? "#081018" : TextPrimary) : TextSecondary));
        btn.SetTypeface(Typeface.SansSerif, active ? TypefaceStyle.Bold : TypefaceStyle.Normal);
    }

    /// <summary>
    /// Creates a preset pill with a main title and subtle telemetry subtitle, >=52dp tall.
    /// </summary>
    public static LinearLayout MakePresetPill(Context ctx, string title, string subtitle, out TextView titleView, out TextView subView)
    {
        var box = new LinearLayout(ctx)
        {
            Orientation = Orientation.Vertical,
            Clickable = true,
            Focusable = true
        };
        box.SetGravity(GravityFlags.CenterVertical);
        box.SetMinimumHeight(Dp(ctx, 56));
        box.SetPadding(Dp(ctx, 14), Dp(ctx, 8), Dp(ctx, 14), Dp(ctx, 8));
        box.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f)
        {
            RightMargin = Dp(ctx, 8)
        };

        titleView = new TextView(ctx) { Text = title, TextSize = 14f };
        titleView.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        titleView.SetSingleLine(true);
        titleView.Ellipsize = TextUtils.TruncateAt.End;
        box.AddView(titleView);

        subView = new TextView(ctx) { Text = subtitle, TextSize = 11.5f };
        subView.SetSingleLine(true);
        subView.Ellipsize = TextUtils.TruncateAt.End;
        box.AddView(subView);

        StylePresetPill(ctx, box, titleView, subView, false, AccentAmber);
        return box;
    }

    public static void StylePresetPill(Context ctx, LinearLayout box, TextView titleView, TextView subView, bool active, string accentHex)
    {
        var bg = MakeRoundedBg(ctx, active ? BgSelected : BgControl, active ? accentHex : BorderStrong, 14, active ? 2 : 1);
        box.Background = MakeRippleBg(ctx, bg, "#44F59E0B");
        titleView.SetTextColor(Color.ParseColor(active ? AccentAmberSoft : TextPrimary));
        subView.SetTextColor(Color.ParseColor(active ? TextSecondary : TextMuted));
    }

    public static Button MakePrimaryDriveButton(Context ctx, string text)
    {
        var btn = new Button(ctx)
        {
            Text = text,
            TextSize = 16.5f
        };
        btn.SetAllCaps(false);
        btn.SetTextColor(Color.White);
        btn.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        btn.SetMinimumHeight(Dp(ctx, 56));
        btn.SetMinHeight(Dp(ctx, 56));
        btn.SetPadding(Dp(ctx, 20), 0, Dp(ctx, 20), 0);

        var bg = new GradientDrawable(
            GradientDrawable.Orientation.LeftRight,
            new[] { Color.ParseColor(AccentGreen).ToArgb(), Color.ParseColor(AccentGreenDark).ToArgb() });
        bg.SetCornerRadius(Dp(ctx, 16));
        bg.SetStroke(Dp(ctx, 1), Color.ParseColor("#4ADE80"));
        btn.Background = MakeRippleBg(ctx, bg, "#55FFFFFF");
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
            btn.Elevation = Dp(ctx, 4);
        btn.LayoutParameters = new LinearLayout.LayoutParams(Dp(ctx, 184), Dp(ctx, 56));
        return btn;
    }

    public static EditText MakeSearchBox(Context ctx, string hint)
    {
        var input = new EditText(ctx)
        {
            Hint = hint,
            TextSize = 14f,
            ImeOptions = global::Android.Views.InputMethods.ImeAction.Search
        };
        input.SetSingleLine(true);
        input.SetMinimumHeight(Dp(ctx, MinTouchDp));
        input.SetMinHeight(Dp(ctx, MinTouchDp));
        input.SetTextColor(Color.ParseColor(TextPrimary));
        input.SetHintTextColor(Color.ParseColor(TextMuted));
        input.Background = MakeRoundedBg(ctx, BgControl, BorderStrong, 12, 1);
        input.SetPadding(Dp(ctx, 14), Dp(ctx, 10), Dp(ctx, 14), Dp(ctx, 10));
        input.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = Dp(ctx, 8)
        };
        return input;
    }

    /// <summary>
    /// Creates a >=52dp touch selector row replacing desktop Spinner dropdowns.
    /// </summary>
    public static LinearLayout MakeTouchSelectorRow(Context ctx, string caption, string initialValue, out TextView valueView)
    {
        var row = new LinearLayout(ctx)
        {
            Orientation = Orientation.Horizontal,
            Clickable = true,
            Focusable = true
        };
        row.SetGravity(GravityFlags.CenterVertical);
        row.SetMinimumHeight(Dp(ctx, 54));
        row.SetPadding(Dp(ctx, 14), Dp(ctx, 8), Dp(ctx, 14), Dp(ctx, 8));
        row.Background = MakeRippleBg(ctx, MakeRoundedBg(ctx, BgControl, BorderStrong, 12, 1));
        row.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = Dp(ctx, 8)
        };

        var leftCol = new LinearLayout(ctx) { Orientation = Orientation.Vertical };
        leftCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(ctx, 8) };

        var capView = new TextView(ctx) { Text = caption, TextSize = 11f };
        capView.SetTextColor(Color.ParseColor(TextMuted));
        capView.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        leftCol.AddView(capView);

        valueView = new TextView(ctx) { Text = initialValue, TextSize = 14.5f };
        valueView.SetTextColor(Color.ParseColor(TextPrimary));
        valueView.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        valueView.SetSingleLine(true);
        valueView.Ellipsize = TextUtils.TruncateAt.End;
        leftCol.AddView(valueView);
        row.AddView(leftCol);

        var chevron = new TextView(ctx) { Text = "Change ›", TextSize = 12.5f };
        chevron.SetTextColor(Color.ParseColor(AccentCyan));
        chevron.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        row.AddView(chevron);

        return row;
    }

    public static Switch MakeSwitchRow(Context ctx, LinearLayout parent, string label, bool initial, Action<bool> onChanged)
    {
        var sw = new Switch(ctx) { Text = label, Checked = initial, TextSize = 14.5f };
        sw.SetTextColor(Color.ParseColor(TextPrimary));
        sw.SetMinimumHeight(Dp(ctx, MinTouchDp));
        sw.SetMinHeight(Dp(ctx, MinTouchDp));
        sw.SetPadding(Dp(ctx, 4), Dp(ctx, 10), Dp(ctx, 4), Dp(ctx, 10));
        sw.SwitchMinWidth = Dp(ctx, 62);

        var thumb = new GradientDrawable();
        thumb.SetShape(ShapeType.Oval);
        thumb.SetSize(Dp(ctx, 26), Dp(ctx, 26));
        thumb.SetColor(Color.White);
        thumb.SetStroke(Dp(ctx, 1), Color.ParseColor(BorderStrong));
        sw.ThumbDrawable = thumb;

        var trackOn = new GradientDrawable();
        trackOn.SetColor(Color.ParseColor(AccentGreen));
        trackOn.SetCornerRadius(Dp(ctx, 16));
        trackOn.SetSize(Dp(ctx, 60), Dp(ctx, 32));

        var trackOff = new GradientDrawable();
        trackOff.SetColor(Color.ParseColor("#334155"));
        trackOff.SetCornerRadius(Dp(ctx, 16));
        trackOff.SetSize(Dp(ctx, 60), Dp(ctx, 32));

        var trackStates = new StateListDrawable();
        trackStates.AddState(new[] { global::Android.Resource.Attribute.StateChecked }, trackOn);
        trackStates.AddState(Array.Empty<int>(), trackOff);
        sw.TrackDrawable = trackStates;

        sw.CheckedChange += (_, e) => onChanged(e.IsChecked);
        parent.AddView(sw);
        return sw;
    }

    public static SeekBar MakeSeekBar(Context ctx, int max, int progress)
    {
        var sb = new SeekBar(ctx) { Max = max, Progress = progress };
        sb.SetMinimumHeight(Dp(ctx, MinTouchDp));
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
        {
            sb.ProgressTintList = ColorStateList.ValueOf(Color.ParseColor(AccentCyan));
            sb.ThumbTintList = ColorStateList.ValueOf(Color.ParseColor(AccentAmber));
        }
        sb.SetPadding(Dp(ctx, 8), Dp(ctx, 12), Dp(ctx, 8), Dp(ctx, 12));
        return sb;
    }

    /// <summary>
    /// Opens a landscape-friendly dark modal dialog with a live search bar and virtualized ListView
    /// of >=52dp touch rows so large Indian Railways lists never freeze or require tiny dropdowns.
    /// </summary>
    public static void ShowSearchablePicker(
        Activity activity,
        string title,
        IReadOnlyList<string> items,
        int selectedIndex,
        Action<int> onPicked,
        IReadOnlyList<string>? subtitles = null)
    {
        if (activity.IsFinishing || activity.IsDestroyed) return;

        var container = new LinearLayout(activity) { Orientation = Orientation.Vertical };
        container.SetBackgroundColor(Color.ParseColor(BgCard));
        container.SetPadding(Dp(activity, 18), Dp(activity, 16), Dp(activity, 18), Dp(activity, 14));

        var headerRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        headerRow.SetGravity(GravityFlags.CenterVertical);
        headerRow.SetPadding(0, 0, 0, Dp(activity, 10));

        var titleTv = new TextView(activity) { Text = title, TextSize = 17f };
        titleTv.SetTextColor(Color.ParseColor(TextPrimary));
        titleTv.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        titleTv.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        headerRow.AddView(titleTv);

        var countTv = new TextView(activity) { Text = $"{items.Count} items", TextSize = 12.5f };
        countTv.SetTextColor(Color.ParseColor(TextMuted));
        headerRow.AddView(countTv);
        container.AddView(headerRow);

        var search = MakeSearchBox(activity, $"Filter {title.ToLowerInvariant()}...");
        container.AddView(search);

        var filteredIndices = new List<int>(items.Count);
        for (int i = 0; i < items.Count; i++) filteredIndices.Add(i);

        var listView = new global::Android.Widget.ListView(activity)
        {
            DividerHeight = Dp(activity, 6),
            Divider = new ColorDrawable(Color.Transparent)
        };
        listView.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(activity, 260), 1f);

        var adapter = new DarkPickerAdapter(activity, items, subtitles, filteredIndices, selectedIndex);
        listView.Adapter = adapter;
        if (selectedIndex >= 0 && selectedIndex < items.Count)
            listView.SetSelection(selectedIndex);
        container.AddView(listView);

        var footerRow = new LinearLayout(activity) { Orientation = Orientation.Horizontal };
        footerRow.SetGravity(GravityFlags.Right);
        footerRow.SetPadding(0, Dp(activity, 10), 0, 0);
        var closeBtn = MakeChipButton(activity, "Close", false, AccentRed, MinTouchDp, 120);
        footerRow.AddView(closeBtn);
        container.AddView(footerRow);

        var dialog = new AlertDialog.Builder(activity)
            .SetView(container)
            .Create();

        search.TextChanged += (_, _) =>
        {
            string q = search.Text?.Trim() ?? string.Empty;
            filteredIndices.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                bool match = string.IsNullOrEmpty(q)
                    || items[i].Contains(q, StringComparison.OrdinalIgnoreCase)
                    || (subtitles != null && i < subtitles.Count && subtitles[i].Contains(q, StringComparison.OrdinalIgnoreCase));
                if (match) filteredIndices.Add(i);
            }
            countTv.Text = $"{filteredIndices.Count} / {items.Count}";
            adapter.NotifyDataSetChanged();
        };

        listView.ItemClick += (_, e) =>
        {
            if (e.Position >= 0 && e.Position < filteredIndices.Count)
            {
                int origIdx = filteredIndices[e.Position];
                dialog?.Dismiss();
                onPicked(origIdx);
            }
        };

        closeBtn.Click += (_, _) => dialog?.Dismiss();
        dialog?.Show();
        dialog?.Window?.SetBackgroundDrawable(MakeRoundedBg(activity, BgCard, BorderStrong, 18, 1));
    }

    private sealed class DarkPickerAdapter : BaseAdapter<string>
    {
        private readonly Context _ctx;
        private readonly IReadOnlyList<string> _items;
        private readonly IReadOnlyList<string>? _subtitles;
        private readonly List<int> _indices;
        private readonly int _selectedOrigIndex;

        public DarkPickerAdapter(Context ctx, IReadOnlyList<string> items, IReadOnlyList<string>? subtitles, List<int> indices, int selectedOrigIndex)
        {
            _ctx = ctx;
            _items = items;
            _subtitles = subtitles;
            _indices = indices;
            _selectedOrigIndex = selectedOrigIndex;
        }

        public override int Count => _indices.Count;
        public override string this[int position] => _items[_indices[position]];
        public override long GetItemId(int position) => _indices[position];

        public override View GetView(int position, View? convertView, ViewGroup? parent)
        {
            int orig = _indices[position];
            bool selected = orig == _selectedOrigIndex;

            LinearLayout row;
            TextView titleTv;
            TextView subTv;

            if (convertView is LinearLayout existing && existing.ChildCount >= 2 &&
                existing.GetChildAt(0) is TextView t && existing.GetChildAt(1) is TextView s)
            {
                row = existing;
                titleTv = t;
                subTv = s;
            }
            else
            {
                row = new LinearLayout(_ctx) { Orientation = Orientation.Vertical };
                row.SetMinimumHeight(Dp(_ctx, 54));
                row.SetGravity(GravityFlags.CenterVertical);
                row.SetPadding(Dp(_ctx, 14), Dp(_ctx, 8), Dp(_ctx, 14), Dp(_ctx, 8));

                titleTv = new TextView(_ctx) { TextSize = 14.5f };
                titleTv.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
                row.AddView(titleTv);

                subTv = new TextView(_ctx) { TextSize = 11.5f };
                row.AddView(subTv);
            }

            row.Background = MakeRoundedBg(_ctx, selected ? BgSelected : BgControl, selected ? AccentCyan : BorderSubtle, 12, selected ? 2 : 1);
            titleTv.Text = (selected ? "✓  " : "") + _items[orig];
            titleTv.SetTextColor(Color.ParseColor(selected ? AccentCyan : TextPrimary));

            string sub = (_subtitles != null && orig < _subtitles.Count) ? _subtitles[orig] : string.Empty;
            subTv.Text = sub;
            subTv.Visibility = string.IsNullOrWhiteSpace(sub) ? ViewStates.Gone : ViewStates.Visible;
            subTv.SetTextColor(Color.ParseColor(TextMuted));
            return row;
        }
    }
}
