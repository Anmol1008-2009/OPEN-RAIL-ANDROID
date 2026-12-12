using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IOPath = System.IO.Path;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Graphics;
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

    private TextView? _storageStatusText;
    private TextView? _foldersText;
    private Button? _grantStorageBtn;
    private Spinner? _routeSpinner;
    private Spinner? _consistSpinner;
    private Spinner? _pathSpinner;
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
                    _statusBanner.Text = "Last run error: " + errLine;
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
        scroll.SetBackgroundColor(Color.ParseColor("#121824"));

        var root = new LinearLayout(this) { Orientation = Orientation.Vertical };
        int pad = Dp(16);
        root.SetPadding(pad, pad, pad, pad);

        var title = new TextView(this)
        {
            Text = "Open Rails Android (ARM64)",
            TextSize = 22f
        };
        title.SetTextColor(Color.White);
        title.SetTypeface(null, TypefaceStyle.Bold);
        root.AddView(title);

        _statusBanner = new TextView(this)
        {
            Text = "Ready — select a PC Open Rails content folder (ROUTES / TRAINS) to begin.",
            TextSize = 13f
        };
        _statusBanner.SetTextColor(Color.ParseColor("#90CAF9"));
        _statusBanner.SetPadding(0, Dp(4), 0, Dp(12));
        root.AddView(_statusBanner);

        // Storage section
        var storageCard = CreateCard(root, "1. Content Storage (In-Place PC Folders)");
        _storageStatusText = AddLabel(storageCard, "");
        _foldersText = AddLabel(storageCard, "");

        var storageBtnRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _grantStorageBtn = new Button(this) { Text = "Grant All Files Access" };
        _grantStorageBtn.Click += (_, _) => AndroidStorageHelper.RequestAllFilesAccess(this);
        storageBtnRow.AddView(_grantStorageBtn);

        var addFolderBtn = new Button(this) { Text = "+ Select Content Folder" };
        addFolderBtn.Click += (_, _) => AndroidStorageHelper.OpenFolderPicker(this);
        storageBtnRow.AddView(addFolderBtn);

        var rescanBtn = new Button(this) { Text = "Rescan" };
        rescanBtn.Click += (_, _) => ScanContent();
        storageBtnRow.AddView(rescanBtn);
        storageCard.AddView(storageBtnRow);

        // Route & Train section
        var simCard = CreateCard(root, "2. Route, Path & Consist");
        AddLabel(simCard, "Route:");
        _routeSpinner = new Spinner(this);
        _routeSpinner.ItemSelected += (_, _) => RefreshRoutePaths();
        simCard.AddView(_routeSpinner);

        AddLabel(simCard, "Explore Path (.pat):");
        _pathSpinner = new Spinner(this);
        simCard.AddView(_pathSpinner);

        AddLabel(simCard, "Consist (.con):");
        _consistSpinner = new Spinner(this);
        simCard.AddView(_consistSpinner);

        // Settings section
        var settingsCard = CreateCard(root, "3. Mobile & PC Settings");
        _viewDistLabel = AddLabel(settingsCard, $"Viewing Distance: {_viewingDistance} m");
        _viewDistSeek = new SeekBar(this) { Max = 4800, Progress = _viewingDistance - 200 };
        _viewDistSeek.ProgressChanged += (_, e) =>
        {
            _viewingDistance = 200 + e.Progress;
            if (_viewDistLabel != null)
                _viewDistLabel.Text = $"Viewing Distance: {_viewingDistance} m";
        };
        settingsCard.AddView(_viewDistSeek);

        _shadowsSwitch = new Switch(this) { Text = "Dynamic Shadows (OFF recommended)", Checked = _shadowsEnabled };
        _shadowsSwitch.SetTextColor(Color.White);
        _shadowsSwitch.CheckedChange += (_, e) => _shadowsEnabled = e.IsChecked;
        settingsCard.AddView(_shadowsSwitch);

        _particlesSwitch = new Switch(this) { Text = "Particles / Smoke / Steam (OFF recommended)", Checked = _particlesEnabled };
        _particlesSwitch.SetTextColor(Color.White);
        _particlesSwitch.CheckedChange += (_, e) => _particlesEnabled = e.IsChecked;
        settingsCard.AddView(_particlesSwitch);

        _lowEndSwitch = new Switch(this) { Text = "Low-End Mode Preset (500m, Shadows OFF, Particles OFF)", Checked = false };
        _lowEndSwitch.SetTextColor(Color.ParseColor("#FFD54F"));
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

        // Launch buttons
        var launchRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        launchRow.SetPadding(0, Dp(12), 0, Dp(12));

        var launchBtn = new Button(this) { Text = "LAUNCH OPEN RAILS" };
        launchBtn.SetBackgroundColor(Color.ParseColor("#2E7D32"));
        launchBtn.SetTextColor(Color.White);
        launchBtn.Click += (_, _) => LaunchOpenRails();
        launchRow.AddView(launchBtn);

        var testBtn = new Button(this) { Text = "Test 60 FPS Blank Scene" };
        testBtn.Click += (_, _) => LaunchBlankTest();
        launchRow.AddView(testBtn);

        root.AddView(launchRow);
        scroll.AddView(root);
        SetContentView(scroll);
    }

    private LinearLayout CreateCard(LinearLayout parent, string header)
    {
        var card = new LinearLayout(this) { Orientation = Orientation.Vertical };
        card.SetBackgroundColor(Color.ParseColor("#1D2636"));
        int p = Dp(12);
        card.SetPadding(p, p, p, p);
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        lp.SetMargins(0, 0, 0, Dp(10));
        card.LayoutParameters = lp;

        var hdr = new TextView(this) { Text = header, TextSize = 15f };
        hdr.SetTextColor(Color.ParseColor("#81D4FA"));
        hdr.SetTypeface(null, TypefaceStyle.Bold);
        hdr.SetPadding(0, 0, 0, Dp(6));
        card.AddView(hdr);

        parent.AddView(card);
        return card;
    }

    private TextView AddLabel(LinearLayout parent, string text)
    {
        var tv = new TextView(this) { Text = text, TextSize = 13f };
        tv.SetTextColor(Color.ParseColor("#E0E0E0"));
        tv.SetPadding(0, Dp(2), 0, Dp(2));
        parent.AddView(tv);
        return tv;
    }

    private int Dp(int dp) => (int)(dp * (Resources?.DisplayMetrics?.Density ?? 2f));

    private void RefreshStorageStatus()
    {
        bool hasAll = AndroidStorageHelper.HasAllFilesAccess();
        if (_storageStatusText != null)
            _storageStatusText.Text = hasAll
                ? "All Files Access: GRANTED (fast direct FileStream reads)"
                : "All Files Access: NOT GRANTED (only app folder accessible)";

        if (_grantStorageBtn != null)
            _grantStorageBtn.Visibility = hasAll ? ViewStates.Gone : ViewStates.Visible;

        var folders = AndroidStorageHelper.GetSavedContentFolders(this);
        if (_foldersText != null)
            _foldersText.Text = "Folders:\n" + string.Join("\n", folders.Select(f => "  • " + f));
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
                _statusBanner.Text = "Select a valid content folder containing ROUTES, PATHS, and TRAINS/CONSISTS first.";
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
