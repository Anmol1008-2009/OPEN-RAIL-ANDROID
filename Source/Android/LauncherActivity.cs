using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IOPath = System.IO.Path;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Util;
using Android.Views;
using Android.Widget;
using ORTS.Common;
using ORTS.Settings;

namespace Orts.Android;

[Activity(
    Name = "org.openrails.android.LauncherActivity",
    Label = "@string/app_name",
    MainLauncher = true,
    ScreenOrientation = ScreenOrientation.SensorLandscape,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode
)]
public class LauncherActivity : Activity
{
    private const string LogTag = "OpenRailsLauncher";

    private TextView? _storageBadge;
    private TextView? _foldersText;
    private Button? _grantStorageBtn;
    private Spinner? _routeSpinner;
    private Spinner? _consistSpinner;
    private Spinner? _pathSpinner;
    private TextView? _routeCountText;
    private TextView? _viewDistLabel;
    private SeekBar? _viewDistSeek;
    private Switch? _shadowsSwitch;
    private Switch? _particlesSwitch;
    private Switch? _lowEndSwitch;
    private TextView? _statusBanner;

    private readonly List<RouteEntry> _routes = new();
    private readonly List<string> _consists = new();
    private readonly List<string> _paths = new();

    private int _viewingDistance = 2000;
    private bool _shadowsEnabled = false;
    private bool _particlesEnabled = false;

    private record RouteEntry(string Name, string RouteDir);

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window?.SetStatusBarColor(Color.ParseColor("#0B101A"));
        Window?.SetNavigationBarColor(Color.ParseColor("#0B101A"));
        BuildUi();
        RefreshStorageStatus();
        ScanContent();
    }

    protected override void OnResume()
    {
        base.OnResume();
        RefreshStorageStatus();
        try
        {
            const string logPath = "/storage/emulated/0/OpenRails/android_debug.log";
            if (File.Exists(logPath) && _statusBanner != null)
            {
                var errLine = File.ReadLines(logPath).LastOrDefault(l => l.StartsWith("Error:", StringComparison.Ordinal));
                if (!string.IsNullOrEmpty(errLine))
                {
                    _statusBanner.Text = "Last run error: " + errLine;
                    _statusBanner.SetTextColor(Color.ParseColor("#FCA5A5"));
                }
            }
        }
        catch { }
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);

        if (requestCode == AndroidStorageHelper.RequestManageAllFiles)
        {
            RefreshStorageStatus();
            ScanContent();
        }
        else if (requestCode == AndroidStorageHelper.RequestPickContentFolder && resultCode == Result.Ok)
        {
            var path = AndroidStorageHelper.ResolveTreeUriToPath(data?.Data);
            if (!string.IsNullOrEmpty(path))
            {
                AndroidStorageHelper.AddContentFolder(this, path);
                Log.Info(LogTag, $"Added content folder: {path}");
                RefreshStorageStatus();
                ScanContent();
            }
        }
    }

    private void BuildUi()
    {
        var scroll = new ScrollView(this);
        scroll.SetBackgroundColor(Color.ParseColor("#0B101A"));

        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        int pad = Dp(14);
        root.SetPadding(pad, Dp(10), pad, Dp(10));

        // Top Header Row
        var headerRow = new LinearLayout(this)
        {
            Orientation = Orientation.Horizontal
        };
        headerRow.SetGravity(GravityFlags.CenterVertical);

        var title = new TextView(this)
        {
            Text = "OPEN RAILS",
            TextSize = 20f
        };
        title.SetTextColor(Color.White);
        title.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        headerRow.AddView(title);

        var archBadge = CreateBadge("ARM64 • GLES3", "#1E293B", "#93C5FD");
        headerRow.AddView(archBadge);

        _storageBadge = CreateBadge("Checking Storage...", "#1E293B", "#CBD5E1");
        headerRow.AddView(_storageBadge);

        root.AddView(headerRow);

        _statusBanner = new TextView(this)
        {
            Text = "Select a PC Open Rails content folder (ROUTES / TRAINS) to drive.",
            TextSize = 12f
        };
        _statusBanner.SetTextColor(Color.ParseColor("#94A3B8"));
        _statusBanner.SetPadding(0, Dp(4), 0, Dp(10));
        root.AddView(_statusBanner);

        // Two-Column Landscape Dashboard
        var columns = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        columns.WeightSum = 100f;

        var leftCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var leftLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 54f);
        leftLp.SetMargins(0, 0, Dp(8), 0);
        leftCol.LayoutParameters = leftLp;

        var rightCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var rightLp = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 46f);
        rightLp.SetMargins(Dp(8), 0, 0, 0);
        rightCol.LayoutParameters = rightLp;

        // Left Card 1: Route, Path & Consist
        var simCard = CreateCard(leftCol, "ROUTE, PATH & CONSIST");
        _routeCountText = AddLabel(simCard, "Scanning content...", "#64748B", 11f);

        AddLabel(simCard, "Route", "#93C5FD", 12f);
        _routeSpinner = CreateDarkSpinner();
        _routeSpinner.ItemSelected += (_, _) => RefreshRoutePaths();
        simCard.AddView(_routeSpinner);

        AddLabel(simCard, "Explore Path (.pat)", "#93C5FD", 12f);
        _pathSpinner = CreateDarkSpinner();
        simCard.AddView(_pathSpinner);

        AddLabel(simCard, "Consist (.con)", "#93C5FD", 12f);
        _consistSpinner = CreateDarkSpinner();
        simCard.AddView(_consistSpinner);

        // Left Card 2: Storage
        var storageCard = CreateCard(leftCol, "CONTENT STORAGE (IN-PLACE PC FOLDERS)");
        _foldersText = AddLabel(storageCard, "", "#CBD5E1", 11.5f);

        var storageBtnRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        storageBtnRow.SetPadding(0, Dp(6), 0, 0);
        _grantStorageBtn = CreatePillButton("Grant All Files", "#B45309");
        _grantStorageBtn.Click += (_, _) => AndroidStorageHelper.RequestAllFilesAccess(this);
        storageBtnRow.AddView(_grantStorageBtn);

        var addFolderBtn = CreatePillButton("+ Add Folder", "#0F4C81");
        addFolderBtn.Click += (_, _) => AndroidStorageHelper.OpenFolderPicker(this);
        storageBtnRow.AddView(addFolderBtn);

        var rescanBtn = CreatePillButton("Rescan", "#334155");
        rescanBtn.Click += (_, _) => ScanContent();
        storageBtnRow.AddView(rescanBtn);
        storageCard.AddView(storageBtnRow);

        // Right Card 1: Graphics & Performance
        var settingsCard = CreateCard(rightCol, "GRAPHICS & PERFORMANCE");
        _viewDistLabel = AddLabel(settingsCard, $"Viewing Distance: {_viewingDistance} m", "#E2E8F0", 13f);
        _viewDistSeek = new SeekBar(this) { Max = 4800, Progress = _viewingDistance - 200 };
        _viewDistSeek.ProgressChanged += (_, e) =>
        {
            _viewingDistance = 200 + e.Progress;
            if (_viewDistLabel != null)
                _viewDistLabel.Text = $"Viewing Distance: {_viewingDistance} m";
        };
        settingsCard.AddView(_viewDistSeek);

        // Quick distance preset chips
        var presetRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        presetRow.SetPadding(0, Dp(4), 0, Dp(8));
        foreach (var (lbl, dist) in new[] { ("200m", 200), ("500m", 500), ("1500m", 1500), ("3000m", 3000), ("5000m", 5000) })
        {
            var chip = CreatePillButton(lbl, "#1E293B", 11f, 4);
            chip.Click += (_, _) =>
            {
                _viewingDistance = dist;
                if (_viewDistSeek != null) _viewDistSeek.Progress = dist - 200;
            };
            presetRow.AddView(chip);
        }
        settingsCard.AddView(presetRow);

        _shadowsSwitch = new Switch(this) { Text = "Dynamic Shadows (OFF recommended)", Checked = _shadowsEnabled };
        _shadowsSwitch.SetTextColor(Color.ParseColor("#E2E8F0"));
        _shadowsSwitch.SetPadding(0, Dp(4), 0, Dp(4));
        _shadowsSwitch.CheckedChange += (_, e) => _shadowsEnabled = e.IsChecked;
        settingsCard.AddView(_shadowsSwitch);

        _particlesSwitch = new Switch(this) { Text = "Particles / Smoke / Steam", Checked = _particlesEnabled };
        _particlesSwitch.SetTextColor(Color.ParseColor("#E2E8F0"));
        _particlesSwitch.SetPadding(0, Dp(4), 0, Dp(4));
        _particlesSwitch.CheckedChange += (_, e) => _particlesEnabled = e.IsChecked;
        settingsCard.AddView(_particlesSwitch);

        _lowEndSwitch = new Switch(this) { Text = "Low-End Mode (500m, Effects OFF)", Checked = false };
        _lowEndSwitch.SetTextColor(Color.ParseColor("#FCD34D"));
        _lowEndSwitch.SetPadding(0, Dp(4), 0, Dp(4));
        _lowEndSwitch.CheckedChange += (_, e) =>
        {
            if (e.IsChecked)
            {
                _viewingDistance = 500;
                _shadowsEnabled = false;
                _particlesEnabled = false;
                if (_viewDistSeek != null) _viewDistSeek.Progress = 300;
                if (_shadowsSwitch != null) _shadowsSwitch.Checked = false;
                if (_particlesSwitch != null) _particlesSwitch.Checked = false;
            }
        };
        settingsCard.AddView(_lowEndSwitch);

        // Right Bottom: Launch Actions
        var launchRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        launchRow.SetPadding(0, Dp(6), 0, 0);

        var launchBtn = CreatePillButton("LAUNCH OPEN RAILS", "#16A34A", 14f, 10);
        launchBtn.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        var launchLp = new LinearLayout.LayoutParams(0, Dp(48), 2f);
        launchLp.SetMargins(0, 0, Dp(6), 0);
        launchBtn.LayoutParameters = launchLp;
        launchBtn.Click += (_, _) => LaunchOpenRails();
        launchRow.AddView(launchBtn);

        var testBtn = CreatePillButton("60 FPS Test", "#1E293B", 12f, 8);
        var testLp = new LinearLayout.LayoutParams(0, Dp(48), 1f);
        testBtn.LayoutParameters = testLp;
        testBtn.Click += (_, _) => LaunchBlankTest();
        launchRow.AddView(testBtn);

        rightCol.AddView(launchRow);

        columns.AddView(leftCol);
        columns.AddView(rightCol);
        root.AddView(columns);
        scroll.AddView(root);
        SetContentView(scroll);
    }

    private TextView CreateBadge(string text, string bgHex, string fgHex)
    {
        var tv = new TextView(this) { Text = text, TextSize = 11f };
        tv.SetTextColor(Color.ParseColor(fgHex));
        tv.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        tv.SetPadding(Dp(8), Dp(3), Dp(8), Dp(3));
        var bg = new GradientDrawable();
        bg.SetColor(Color.ParseColor(bgHex));
        bg.SetCornerRadius(Dp(12));
        bg.SetStroke(Dp(1), Color.ParseColor("#334155"));
        tv.Background = bg;
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        lp.SetMargins(Dp(8), 0, 0, 0);
        tv.LayoutParameters = lp;
        return tv;
    }

    private Spinner CreateDarkSpinner()
    {
        var sp = new Spinner(this);
        var bg = new GradientDrawable();
        bg.SetColor(Color.ParseColor("#1E293B"));
        bg.SetCornerRadius(Dp(8));
        bg.SetStroke(Dp(1), Color.ParseColor("#334155"));
        sp.Background = bg;
        sp.SetPadding(Dp(8), Dp(6), Dp(8), Dp(6));
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.SetMargins(0, Dp(2), 0, Dp(8));
        sp.LayoutParameters = lp;
        return sp;
    }

    private Button CreatePillButton(string text, string hexColor, float textSize = 12f, int padV = 6)
    {
        var btn = new Button(this)
        {
            Text = text,
            TextSize = textSize
        };
        btn.SetTextColor(Color.White);
        btn.SetAllCaps(false);
        btn.SetPadding(Dp(10), Dp(padV), Dp(10), Dp(padV));
        var bg = new GradientDrawable();
        bg.SetColor(Color.ParseColor(hexColor));
        bg.SetCornerRadius(Dp(8));
        bg.SetStroke(Dp(1), Color.Argb(60, 255, 255, 255));
        btn.Background = bg;
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent);
        lp.SetMargins(0, 0, Dp(6), 0);
        btn.LayoutParameters = lp;
        return btn;
    }

    private LinearLayout CreateCard(LinearLayout parent, string header)
    {
        var card = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var bg = new GradientDrawable();
        bg.SetColor(Color.ParseColor("#131C2E"));
        bg.SetCornerRadius(Dp(12));
        bg.SetStroke(Dp(1), Color.ParseColor("#26344D"));
        card.Background = bg;

        int p = Dp(12);
        card.SetPadding(p, p, p, p);
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.SetMargins(0, 0, 0, Dp(10));
        card.LayoutParameters = lp;

        var hdr = new TextView(this) { Text = header, TextSize = 12f };
        hdr.SetTextColor(Color.ParseColor("#38BDF8"));
        hdr.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        hdr.SetPadding(0, 0, 0, Dp(6));
        card.AddView(hdr);

        parent.AddView(card);
        return card;
    }

    private TextView AddLabel(LinearLayout parent, string text, string hexColor = "#E2E8F0", float size = 13f)
    {
        var tv = new TextView(this) { Text = text, TextSize = size };
        tv.SetTextColor(Color.ParseColor(hexColor));
        tv.SetPadding(0, Dp(2), 0, Dp(2));
        parent.AddView(tv);
        return tv;
    }

    private int Dp(int dp) => (int)(dp * (Resources?.DisplayMetrics?.Density ?? 2f));

    private void RefreshStorageStatus()
    {
        bool hasAll = AndroidStorageHelper.HasAllFilesAccess();
        if (_storageBadge != null)
        {
            _storageBadge.Text = hasAll ? "All Files Access: OK" : "All Files: Needed";
            _storageBadge.SetTextColor(Color.ParseColor(hasAll ? "#86EFAC" : "#FCD34D"));
        }

        if (_grantStorageBtn != null)
            _grantStorageBtn.Visibility = hasAll ? ViewStates.Gone : ViewStates.Visible;

        var folders = AndroidStorageHelper.GetSavedContentFolders(this);
        if (_foldersText != null)
            _foldersText.Text = string.Join("\n", folders.Select(f => "• " + f));
    }

    private void ScanContent()
    {
        _routes.Clear();
        _consists.Clear();

        foreach (var root in AndroidStorageHelper.GetSavedContentFolders(this))
        {
            try
            {
                var routesDir = FileSystemCompat.ResolvePath(IOPath.Combine(root, "ROUTES"));
                if (Directory.Exists(routesDir))
                {
                    foreach (var dir in Directory.EnumerateDirectories(routesDir))
                    {
                        var trk = Directory.EnumerateFiles(dir, "*.trk", SearchOption.TopDirectoryOnly).FirstOrDefault();
                        if (trk != null)
                            _routes.Add(new RouteEntry(IOPath.GetFileName(dir), dir));
                    }
                }

                var consistsDir = FileSystemCompat.ResolvePath(IOPath.Combine(root, "TRAINS", "CONSISTS"));
                if (Directory.Exists(consistsDir))
                {
                    foreach (var con in Directory.EnumerateFiles(consistsDir, "*.con", SearchOption.TopDirectoryOnly))
                        _consists.Add(con);
                }
            }
            catch (Exception ex)
            {
                Log.Warn(LogTag, $"Error scanning {root}: {ex.Message}");
            }
        }

        if (_routeCountText != null)
            _routeCountText.Text = $"{_routes.Count} route(s) • {_consists.Count} consist(s) found";

        if (_routeSpinner != null)
        {
            var names = _routes.Count > 0 ? _routes.Select(r => r.Name).ToList() : new List<string> { "(No routes found)" };
            _routeSpinner.Adapter = new ArrayAdapter<string>(this, global::Android.Resource.Layout.SimpleSpinnerDropDownItem, names);
        }

        if (_consistSpinner != null)
        {
            var names = _consists.Count > 0 ? _consists.Select(IOPath.GetFileNameWithoutExtension).ToList() : new List<string> { "(No consists found)" };
            _consistSpinner.Adapter = new ArrayAdapter<string>(this, global::Android.Resource.Layout.SimpleSpinnerDropDownItem, names!);
        }

        RefreshRoutePaths();
    }

    private void RefreshRoutePaths()
    {
        _paths.Clear();
        int idx = _routeSpinner?.SelectedItemPosition ?? -1;
        if (idx >= 0 && idx < _routes.Count)
        {
            var pathsDir = FileSystemCompat.ResolvePath(IOPath.Combine(_routes[idx].RouteDir, "PATHS"));
            if (Directory.Exists(pathsDir))
            {
                foreach (var pat in Directory.EnumerateFiles(pathsDir, "*.pat", SearchOption.TopDirectoryOnly))
                    _paths.Add(pat);
            }
        }

        if (_pathSpinner != null)
        {
            var names = _paths.Count > 0 ? _paths.Select(IOPath.GetFileNameWithoutExtension).ToList() : new List<string> { "(No paths found)" };
            _pathSpinner.Adapter = new ArrayAdapter<string>(this, global::Android.Resource.Layout.SimpleSpinnerDropDownItem, names!);
        }
    }

    private void LaunchBlankTest()
    {
        var intent = new Intent(this, typeof(MainActivity));
        intent.PutExtra("mode", "phase1");
        StartActivity(intent);
    }

    private void LaunchOpenRails()
    {
        int rIdx = _routeSpinner?.SelectedItemPosition ?? -1;
        int pIdx = _pathSpinner?.SelectedItemPosition ?? -1;
        int cIdx = _consistSpinner?.SelectedItemPosition ?? -1;

        if (rIdx < 0 || rIdx >= _routes.Count || pIdx < 0 || pIdx >= _paths.Count || cIdx < 0 || cIdx >= _consists.Count)
        {
            if (_statusBanner != null)
            {
                _statusBanner.Text = "Select a valid content folder containing ROUTES, PATHS, and TRAINS/CONSISTS first.";
                _statusBanner.SetTextColor(Color.ParseColor("#FCD34D"));
            }
            return;
        }

        var intent = new Intent(this, typeof(MainActivity));
        intent.PutExtra("mode", "runactivity");
        intent.PutExtra("path", _paths[pIdx]);
        intent.PutExtra("consist", _consists[cIdx]);
        intent.PutExtra("viewingDistance", _viewingDistance);
        intent.PutExtra("shadows", _shadowsEnabled);
        intent.PutExtra("particles", _particlesEnabled);
        StartActivity(intent);
    }
}
