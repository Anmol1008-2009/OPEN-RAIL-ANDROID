using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using IOPath = System.IO.Path;
using Android.App;
using Android.Content;
using Android.Content.PM;
using ColorStateList = Android.Content.Res.ColorStateList;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Util;
using Android.Views;
using Android.Widget;
using ORTS.Common;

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
    private const string PrefsName = "OpenRailsLauncherPrefs";

    private TextView? _storageBadge;
    private TextView? _routeCountBadge;
    private TextView? _foldersText;
    private Button? _grantStorageBtn;
    private Spinner? _routeSpinner;
    private Spinner? _consistSpinner;
    private Spinner? _pathSpinner;
    private Spinner? _timeSpinner;
    private Spinner? _seasonSpinner;
    private Spinner? _weatherSpinner;
    private Spinner? _unitsSpinner;
    private TextView? _statusBanner;

    private readonly List<Button> _navButtons = new();
    private readonly List<LinearLayout> _tabPanels = new();

    private readonly List<RouteEntry> _routes = new();
    private readonly List<string> _consists = new();
    private readonly List<string> _paths = new();

    // Persisted settings
    private int _viewingDistance = 2000;
    private bool _shadowsEnabled = false;
    private bool _shadowAllShapes = false;
    private bool _distantMountains = false;
    private bool _particlesEnabled = false;
    private int _worldObjectDensity = 100;
    private float _guiScale = 1.6f;
    private float _overlayScale = 1.0f;
    private int _overlayOpacity = 80;
    private bool _showConfirmations = true;
    private bool _windowGlass = true;
    private int _soundVolume = 100;
    private bool _advancedAdhesion = true;
    private bool _alerter = false;
    private bool _simpleControls = false;
    private float _renderScale = 0.75f;
    private int _maxAnisotropy = 2;
    private float _mipBias = 0.5f;
    private bool _modelInstancing = true;
    private bool _performanceTuner = true;
    private bool _lock60Hz = true;
    private bool _showTelemetry = true;
    private int _lodBias = -35;
    private bool _cullTrainDetails = true;
    private int _textureMode = 2; // 2=ETC2 Hardware, 1=16-bit, 0=Full RGBA
    private int _maxTextureSize = 1024;
    private int _textureBudgetMb = 500;
    private float _forestDensity = 0.75f;
    private string _graphicsProfile = "Medium";
    private bool _applyingProfile = false;
    private TextView? _profileBadge;
    private int _timeIdx = 1;    // 12:00
    private int _seasonIdx = 1;  // Summer
    private int _weatherIdx = 0; // Clear
    private int _unitsIdx = 0;   // Player

    private static readonly string[] TimeValues = { "06:30", "12:00", "18:30", "22:00" };
    private static readonly string[] TimeLabels = { "06:30 Dawn", "12:00 Noon", "18:30 Sunset", "22:00 Night" };
    private static readonly string[] SeasonLabels = { "Spring", "Summer", "Autumn", "Winter" };
    private static readonly string[] WeatherLabels = { "Clear", "Snow", "Rain" };
    private static readonly string[] UnitsValues = { "Player", "Metric", "US", "UK" };

    private record RouteEntry(string Name, string RouteDir);

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window?.SetStatusBarColor(Color.ParseColor("#090E17"));
        Window?.SetNavigationBarColor(Color.ParseColor("#090E17"));
        LoadPrefs();
        BuildUi();
        RefreshStorageStatus();
        ScanContent();
    }

    protected override void OnPause()
    {
        base.OnPause();
        SavePrefs();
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

    private void LoadPrefs()
    {
        var p = GetSharedPreferences(PrefsName, FileCreationMode.Private);
        if (p == null) return;
        _viewingDistance = p.GetInt("viewingDistance", 2000);
        _shadowsEnabled = p.GetBoolean("shadows", false);
        _shadowAllShapes = p.GetBoolean("shadowAllShapes", false);
        _distantMountains = p.GetBoolean("distantMountains", false);
        _particlesEnabled = p.GetBoolean("particles", false);
        _worldObjectDensity = p.GetInt("worldObjectDensity", 100);
        _guiScale = p.GetFloat("guiScale", 1.6f);
        _overlayScale = p.GetFloat("overlayScale", 1.0f);
        _overlayOpacity = p.GetInt("overlayOpacity", 80);
        _showConfirmations = p.GetBoolean("showConfirmations", true);
        _windowGlass = p.GetBoolean("windowGlass", true);
        _soundVolume = p.GetInt("soundVolume", 100);
        _advancedAdhesion = p.GetBoolean("advancedAdhesion", true);
        _alerter = p.GetBoolean("alerter", false);
        _simpleControls = p.GetBoolean("simpleControls", false);
        _renderScale = p.GetFloat("renderScale", 0.75f);
        _maxAnisotropy = p.GetInt("maxAnisotropy", 2);
        _mipBias = p.GetFloat("mipBias", 0.5f);
        _modelInstancing = p.GetBoolean("modelInstancing", true);
        _performanceTuner = p.GetBoolean("performanceTuner", true);
        _lock60Hz = p.GetBoolean("lock60Hz", true);
        _showTelemetry = p.GetBoolean("showTelemetry", true);
        _lodBias = p.GetInt("lodBias", -35);
        _cullTrainDetails = p.GetBoolean("cullTrainDetails", true);
        _textureMode = p.GetInt("textureMode", 2);
        _maxTextureSize = p.GetInt("maxTextureSize", 1024);
        _textureBudgetMb = p.GetInt("textureBudgetMb", 500);
        _forestDensity = p.GetFloat("forestDensity", 0.75f);
        _graphicsProfile = p.GetString("graphicsProfile", "Medium") ?? "Medium";
        _timeIdx = p.GetInt("timeIdx", 1);
        _seasonIdx = p.GetInt("seasonIdx", 1);
        _weatherIdx = p.GetInt("weatherIdx", 0);
        _unitsIdx = p.GetInt("unitsIdx", 0);
    }

    private void SavePrefs()
    {
        var e = GetSharedPreferences(PrefsName, FileCreationMode.Private)?.Edit();
        if (e == null) return;
        e.PutInt("viewingDistance", _viewingDistance);
        e.PutBoolean("shadows", _shadowsEnabled);
        e.PutBoolean("shadowAllShapes", _shadowAllShapes);
        e.PutBoolean("distantMountains", _distantMountains);
        e.PutBoolean("particles", _particlesEnabled);
        e.PutInt("worldObjectDensity", _worldObjectDensity);
        e.PutFloat("guiScale", _guiScale);
        e.PutFloat("overlayScale", _overlayScale);
        e.PutInt("overlayOpacity", _overlayOpacity);
        e.PutBoolean("showConfirmations", _showConfirmations);
        e.PutBoolean("windowGlass", _windowGlass);
        e.PutInt("soundVolume", _soundVolume);
        e.PutBoolean("advancedAdhesion", _advancedAdhesion);
        e.PutBoolean("alerter", _alerter);
        e.PutBoolean("simpleControls", _simpleControls);
        e.PutFloat("renderScale", _renderScale);
        e.PutInt("maxAnisotropy", _maxAnisotropy);
        e.PutFloat("mipBias", _mipBias);
        e.PutBoolean("modelInstancing", _modelInstancing);
        e.PutBoolean("performanceTuner", _performanceTuner);
        e.PutBoolean("lock60Hz", _lock60Hz);
        e.PutBoolean("showTelemetry", _showTelemetry);
        e.PutInt("lodBias", _lodBias);
        e.PutBoolean("cullTrainDetails", _cullTrainDetails);
        e.PutInt("textureMode", _textureMode);
        e.PutInt("maxTextureSize", _maxTextureSize);
        e.PutInt("textureBudgetMb", _textureBudgetMb);
        e.PutFloat("forestDensity", _forestDensity);
        e.PutString("graphicsProfile", _graphicsProfile);
        e.PutInt("timeIdx", _timeIdx);
        e.PutInt("seasonIdx", _seasonIdx);
        e.PutInt("weatherIdx", _weatherIdx);
        e.PutInt("unitsIdx", _unitsIdx);
        e.Apply();
    }

    private void BuildUi()
    {
        var root = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        root.SetBackgroundColor(Color.ParseColor("#090E17"));

        // 1. Left Horizon/OpenOMSI-style Navigation Rail
        var rail = new LinearLayout(this) { Orientation = Orientation.Vertical };
        rail.SetBackgroundColor(Color.ParseColor("#0F172A"));
        rail.SetPadding(Dp(10), Dp(12), Dp(10), Dp(10));
        rail.LayoutParameters = new LinearLayout.LayoutParams(Dp(172), ViewGroup.LayoutParams.MatchParent);

        var brandTitle = new TextView(this) { Text = "OPEN RAILS", TextSize = 18f };
        brandTitle.SetTextColor(Color.White);
        brandTitle.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        rail.AddView(brandTitle);

        var brandSub = new TextView(this) { Text = "ANDROID • ARM64 GLES3", TextSize = 10f };
        brandSub.SetTextColor(Color.ParseColor("#38BDF8"));
        brandSub.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        brandSub.SetPadding(0, Dp(1), 0, Dp(12));
        rail.AddView(brandSub);

        AddNavTab(rail, "▶  Drive", 0);
        AddNavTab(rail, "⚙  Graphics & GUI", 1);
        AddNavTab(rail, "🚂  Sim & Audio", 2);
        AddNavTab(rail, "📁  Storage", 3);

        var spacer = new View(this)
        {
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f)
        };
        rail.AddView(spacer);

        _routeCountBadge = CreateBadge("0 routes", "#1E293B", "#93C5FD");
        rail.AddView(_routeCountBadge);

        _storageBadge = CreateBadge("Checking...", "#1E293B", "#CBD5E1");
        ((LinearLayout.LayoutParams)_storageBadge.LayoutParameters!).TopMargin = Dp(6);
        rail.AddView(_storageBadge);

        var ramBadge = CreateBadge(GetDeviceRamText(), "#1E293B", "#94A3B8");
        ((LinearLayout.LayoutParams)ramBadge.LayoutParameters!).TopMargin = Dp(6);
        rail.AddView(ramBadge);

        root.AddView(rail);

        // 2. Right Main Content Area
        var contentHost = new LinearLayout(this) { Orientation = Orientation.Vertical };
        contentHost.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f);
        contentHost.SetPadding(Dp(14), Dp(10), Dp(14), Dp(10));

        _statusBanner = new TextView(this)
        {
            Text = "Ready — choose a route, path, and consist to drive.",
            TextSize = 12f
        };
        _statusBanner.SetTextColor(Color.ParseColor("#94A3B8"));
        _statusBanner.SetPadding(0, 0, 0, Dp(8));
        contentHost.AddView(_statusBanner);

        var scroll = new ScrollView(this)
        {
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f)
        };
        var panelStack = new FrameLayout(this);

        // TAB 0: DRIVE
        var drivePanel = CreateTabPanel();
        var routeCard = CreateCard(drivePanel, "ROUTE, PATH & CONSIST");
        AddLabel(routeCard, "Route", "#93C5FD", 12f);
        _routeSpinner = CreateDarkSpinner();
        _routeSpinner.ItemSelected += (_, _) => RefreshRoutePaths();
        routeCard.AddView(_routeSpinner);

        var pathConsistRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        pathConsistRow.WeightSum = 2f;
        var pathCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        pathCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(6) };
        AddLabel(pathCol, "Explore Path (.pat)", "#93C5FD", 12f);
        _pathSpinner = CreateDarkSpinner();
        pathCol.AddView(_pathSpinner);
        pathConsistRow.AddView(pathCol);

        var conCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        conCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = Dp(6) };
        AddLabel(conCol, "Consist (.con)", "#93C5FD", 12f);
        _consistSpinner = CreateDarkSpinner();
        conCol.AddView(_consistSpinner);
        pathConsistRow.AddView(conCol);
        routeCard.AddView(pathConsistRow);

        var envCard = CreateCard(drivePanel, "TIME, SEASON & WEATHER");
        var envRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        envRow.WeightSum = 3f;

        var tCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        tCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(4) };
        AddLabel(tCol, "Time of Day", "#93C5FD", 11.5f);
        _timeSpinner = CreateDarkSpinner();
        _timeSpinner.Adapter = CreateDarkAdapter(TimeLabels);
        _timeSpinner.SetSelection(Math.Clamp(_timeIdx, 0, TimeLabels.Length - 1));
        _timeSpinner.ItemSelected += (_, e) => _timeIdx = e.Position;
        tCol.AddView(_timeSpinner);
        envRow.AddView(tCol);

        var sCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        sCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = Dp(4), RightMargin = Dp(4) };
        AddLabel(sCol, "Season", "#93C5FD", 11.5f);
        _seasonSpinner = CreateDarkSpinner();
        _seasonSpinner.Adapter = CreateDarkAdapter(SeasonLabels);
        _seasonSpinner.SetSelection(Math.Clamp(_seasonIdx, 0, SeasonLabels.Length - 1));
        _seasonSpinner.ItemSelected += (_, e) => _seasonIdx = e.Position;
        sCol.AddView(_seasonSpinner);
        envRow.AddView(sCol);

        var wCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        wCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = Dp(4) };
        AddLabel(wCol, "Weather", "#93C5FD", 11.5f);
        _weatherSpinner = CreateDarkSpinner();
        _weatherSpinner.Adapter = CreateDarkAdapter(WeatherLabels);
        _weatherSpinner.SetSelection(Math.Clamp(_weatherIdx, 0, WeatherLabels.Length - 1));
        _weatherSpinner.ItemSelected += (_, e) => _weatherIdx = e.Position;
        wCol.AddView(_weatherSpinner);
        envRow.AddView(wCol);

        envCard.AddView(envRow);

        var launchRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        launchRow.SetPadding(0, Dp(4), 0, 0);
        var driveBtn = CreatePillButton("▶  DRIVE NOW", "#16A34A", 14f, 11);
        driveBtn.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        driveBtn.LayoutParameters = new LinearLayout.LayoutParams(0, Dp(48), 2.2f) { RightMargin = Dp(8) };
        driveBtn.Click += (_, _) => LaunchOpenRails();
        launchRow.AddView(driveBtn);

        var testBtn = CreatePillButton("60 FPS Blank Test", "#1E293B", 12f, 9);
        testBtn.LayoutParameters = new LinearLayout.LayoutParams(0, Dp(48), 1f);
        testBtn.Click += (_, _) => LaunchBlankTest();
        launchRow.AddView(testBtn);
        drivePanel.AddView(launchRow);
        panelStack.AddView(drivePanel);

        // TAB 1: GRAPHICS & GUI
        var gfxPanel = CreateTabPanel();
        var guiCard = CreateCard(gfxPanel, "IN-GAME GUI & HUD SCALING");
        var guiLbl = AddLabel(guiCard, $"In-Game GUI / Confirmation Bar Scale: {_guiScale:F1}x", "#E2E8F0", 12.5f);
        var guiSeek = new SeekBar(this) { Max = 17, Progress = (int)Math.Round((_guiScale - 0.8f) * 10f) };
        guiSeek.ProgressChanged += (_, e) =>
        {
            _guiScale = 0.8f + e.Progress * 0.1f;
            guiLbl.Text = $"In-Game GUI / Confirmation Bar Scale: {_guiScale:F1}x";
        };
        guiCard.AddView(guiSeek);

        var guiPresetRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        guiPresetRow.SetPadding(0, Dp(4), 0, Dp(8));
        foreach (var scale in new[] { 1.0f, 1.3f, 1.6f, 2.0f, 2.4f })
        {
            var chip = CreatePillButton($"{scale:F1}x", "#1E293B", 11f, 4);
            chip.Click += (_, _) =>
            {
                _guiScale = scale;
                guiSeek.Progress = (int)Math.Round((scale - 0.8f) * 10f);
            };
            guiPresetRow.AddView(chip);
        }
        guiCard.AddView(guiPresetRow);

        var ovScaleLbl = AddLabel(guiCard, $"Touch Cab Overlay Scale: {(int)Math.Round(_overlayScale * 100)}%", "#E2E8F0", 12.5f);
        var ovScaleSeek = new SeekBar(this) { Max = 65, Progress = (int)Math.Round((_overlayScale - 0.75f) * 100f) };
        ovScaleSeek.ProgressChanged += (_, e) =>
        {
            _overlayScale = 0.75f + e.Progress / 100f;
            ovScaleLbl.Text = $"Touch Cab Overlay Scale: {(int)Math.Round(_overlayScale * 100)}%";
        };
        guiCard.AddView(ovScaleSeek);

        var ovOpLbl = AddLabel(guiCard, $"Touch Cab Overlay Opacity: {_overlayOpacity}%", "#E2E8F0", 12.5f);
        var ovOpSeek = new SeekBar(this) { Max = 60, Progress = _overlayOpacity - 40 };
        ovOpSeek.ProgressChanged += (_, e) =>
        {
            _overlayOpacity = 40 + e.Progress;
            ovOpLbl.Text = $"Touch Cab Overlay Opacity: {_overlayOpacity}%";
        };
        guiCard.AddView(ovOpSeek);

        AddSwitch(guiCard, "Show Throttle / Brake Confirmation Bar", _showConfirmations, v => _showConfirmations = v);
        AddSwitch(guiCard, "Translucent Open Rails HUD Windows", _windowGlass, v => _windowGlass = v);

        var renderCard = CreateCard(gfxPanel, "GRAPHICS PROFILE & PERFORMANCE");
        _profileBadge = AddLabel(renderCard, $"Active Profile: {_graphicsProfile} (tweak any control below for Custom)", "#38BDF8", 12f);
        var profileRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        profileRow.SetPadding(0, Dp(2), 0, Dp(8));
        var btnLow = CreatePillButton("Low-End", "#7C2D12", 11.5f, 5);
        var btnMed = CreatePillButton("Medium (Rec)", "#0F4C81", 11.5f, 5);
        var btnHigh = CreatePillButton("High-End", "#14532D", 11.5f, 5);
        profileRow.AddView(btnLow);
        profileRow.AddView(btnMed);
        profileRow.AddView(btnHigh);
        renderCard.AddView(profileRow);

        var resLbl = AddLabel(renderCard, $"Render Resolution Scale: {(int)Math.Round(_renderScale * 100)}%", "#E2E8F0", 12.5f);
        var resRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        resRow.SetPadding(0, Dp(2), 0, Dp(8));
        foreach (var (lbl, rs) in new[] { ("50%", 0.50f), ("75% (Rec)", 0.75f), ("85%", 0.85f), ("100%", 1.00f) })
        {
            var chip = CreatePillButton(lbl, "#1E293B", 11f, 4);
            chip.Click += (_, _) =>
            {
                _renderScale = rs;
                resLbl.Text = $"Render Resolution Scale: {(int)Math.Round(_renderScale * 100)}%";
                MarkCustomProfile();
            };
            resRow.AddView(chip);
        }
        renderCard.AddView(resRow);

        var anisoLbl = AddLabel(renderCard, $"Texture Filtering: {(_maxAnisotropy <= 1 ? "Fast Linear" : $"{_maxAnisotropy}x Aniso")} • Mip Bias: {_mipBias:F1}", "#E2E8F0", 12.5f);
        var anisoRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        anisoRow.SetPadding(0, Dp(2), 0, Dp(8));
        foreach (var (lbl, aniso, mb) in new[] { ("Fast (1x, +1.0)", 1, 1.0f), ("Balanced (2x, +0.5)", 2, 0.5f), ("Sharp (4x, 0.0)", 4, 0.0f) })
        {
            var chip = CreatePillButton(lbl, "#1E293B", 11f, 4);
            chip.Click += (_, _) =>
            {
                _maxAnisotropy = aniso;
                _mipBias = mb;
                anisoLbl.Text = $"Texture Filtering: {(_maxAnisotropy <= 1 ? "Fast Linear" : $"{_maxAnisotropy}x Aniso")} • Mip Bias: {_mipBias:F1}";
                MarkCustomProfile();
            };
            anisoRow.AddView(chip);
        }
        renderCard.AddView(anisoRow);

        var distLbl = AddLabel(renderCard, $"Viewing Distance: {_viewingDistance} m", "#E2E8F0", 12.5f);
        var distSeek = CreateStyledSeekBar(4800, _viewingDistance - 200);
        distSeek.ProgressChanged += (_, e) =>
        {
            _viewingDistance = 200 + e.Progress;
            distLbl.Text = $"Viewing Distance: {_viewingDistance} m";
            if (!_applyingProfile) MarkCustomProfile();
        };
        renderCard.AddView(distSeek);

        var presetRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        presetRow.SetPadding(0, Dp(4), 0, Dp(8));
        foreach (var (lbl, dist) in new[] { ("200m", 200), ("500m", 500), ("1500m", 1500), ("3000m", 3000), ("5000m", 5000) })
        {
            var chip = CreatePillButton(lbl, "#1E293B", 11f, 4);
            chip.Click += (_, _) =>
            {
                _viewingDistance = dist;
                distSeek.Progress = dist - 200;
            };
            presetRow.AddView(chip);
        }
        renderCard.AddView(presetRow);

        var densityLbl = AddLabel(renderCard, $"World Object Density: {_worldObjectDensity}%", "#E2E8F0", 12.5f);
        var densitySeek = CreateStyledSeekBar(100, _worldObjectDensity);
        densitySeek.ProgressChanged += (_, e) =>
        {
            _worldObjectDensity = e.Progress;
            densityLbl.Text = $"World Object Density: {_worldObjectDensity}%";
            if (!_applyingProfile) MarkCustomProfile();
        };
        renderCard.AddView(densitySeek);

        var lodLbl = AddLabel(renderCard, $"Distant Object Detail (LOD Bias): {_lodBias}% (negative = blurry/fast far, sharp near)", "#E2E8F0", 12f);
        var lodSeek = CreateStyledSeekBar(180, Math.Clamp(_lodBias + 80, 0, 180));
        lodSeek.ProgressChanged += (_, e) =>
        {
            _lodBias = e.Progress - 80;
            lodLbl.Text = $"Distant Object Detail (LOD Bias): {_lodBias}% (negative = blurry/fast far, sharp near)";
            if (!_applyingProfile) MarkCustomProfile();
        };
        renderCard.AddView(lodSeek);

        string TexModeLabel(int m) => m == 2 ? "ETC2 Hardware (4x-8x Less RAM)" : (m == 1 ? "16-bit Compact (2x)" : "Full 32-bit RGBA");
        var texModeLbl = AddLabel(renderCard, $"Texture Compression & Cache: {TexModeLabel(_textureMode)} • Max {_maxTextureSize}px", "#E2E8F0", 12f);
        var texModeRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        texModeRow.SetPadding(0, Dp(2), 0, Dp(6));
        foreach (var (lbl, mVal) in new[] { ("ETC2 (Rec)", 2), ("16-bit", 1), ("Full RGBA", 0) })
        {
            var chip = CreatePillButton(lbl, "#1E293B", 11f, 4);
            chip.Click += (_, _) =>
            {
                _textureMode = mVal;
                texModeLbl.Text = $"Texture Compression & Cache: {TexModeLabel(_textureMode)} • Max {_maxTextureSize}px";
                MarkCustomProfile();
            };
            texModeRow.AddView(chip);
        }
        foreach (var (lbl, sz) in new[] { ("512px", 512), ("1024px", 1024), ("2048px", 2048) })
        {
            var chip = CreatePillButton(lbl, "#0F4C81", 11f, 4);
            chip.Click += (_, _) =>
            {
                _maxTextureSize = sz;
                texModeLbl.Text = $"Texture Compression & Cache: {TexModeLabel(_textureMode)} • Max {_maxTextureSize}px";
                MarkCustomProfile();
            };
            texModeRow.AddView(chip);
        }
        renderCard.AddView(texModeRow);

        var budgetLbl = AddLabel(renderCard, $"LRU Texture RAM Cap: {_textureBudgetMb} MB • Forest Density: {(int)Math.Round(_forestDensity * 100)}%", "#E2E8F0", 12f);
        var budgetRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        budgetRow.SetPadding(0, Dp(2), 0, Dp(8));
        foreach (var mb in new[] { 256, 384, 500, 1024 })
        {
            var chip = CreatePillButton($"{mb}MB", "#1E293B", 11f, 4);
            chip.Click += (_, _) =>
            {
                _textureBudgetMb = mb;
                budgetLbl.Text = $"LRU Texture RAM Cap: {_textureBudgetMb} MB • Forest Density: {(int)Math.Round(_forestDensity * 100)}%";
                MarkCustomProfile();
            };
            budgetRow.AddView(chip);
        }
        foreach (var (lbl, fd) in new[] { ("Trees 45%", 0.45f), ("75%", 0.75f), ("100%", 1.0f) })
        {
            var chip = CreatePillButton(lbl, "#14532D", 11f, 4);
            chip.Click += (_, _) =>
            {
                _forestDensity = fd;
                budgetLbl.Text = $"LRU Texture RAM Cap: {_textureBudgetMb} MB • Forest Density: {(int)Math.Round(_forestDensity * 100)}%";
                MarkCustomProfile();
            };
            budgetRow.AddView(chip);
        }
        renderCard.AddView(budgetRow);

        var swShadows = AddSwitch(renderCard, "Dynamic Shadows", _shadowsEnabled, v => { _shadowsEnabled = v; if (!_applyingProfile) MarkCustomProfile(); });
        var swShadowAll = AddSwitch(renderCard, "Shadow All Shapes", _shadowAllShapes, v => { _shadowAllShapes = v; if (!_applyingProfile) MarkCustomProfile(); });
        var swDistantMtn = AddSwitch(renderCard, "Distant Mountains", _distantMountains, v => { _distantMountains = v; if (!_applyingProfile) MarkCustomProfile(); });
        var swParticles = AddSwitch(renderCard, "Particles / Smoke / Steam", _particlesEnabled, v => { _particlesEnabled = v; if (!_applyingProfile) MarkCustomProfile(); });
        var swInstancing = AddSwitch(renderCard, "GPU Instancing (batch identical scenery)", _modelInstancing, v => { _modelInstancing = v; if (!_applyingProfile) MarkCustomProfile(); });
        var swPerfTuner = AddSwitch(renderCard, "Dynamic LOD Tuner (auto-scale for 30+ FPS)", _performanceTuner, v => { _performanceTuner = v; if (!_applyingProfile) MarkCustomProfile(); });
        var swCullTrain = AddSwitch(renderCard, "Cull Distant Train Details (couplers/animations >75m)", _cullTrainDetails, v => { _cullTrainDetails = v; if (!_applyingProfile) MarkCustomProfile(); });
        AddSwitch(renderCard, "Lock Display to 60 Hz (saves battery & heat)", _lock60Hz, v => _lock60Hz = v);
        AddSwitch(renderCard, "Show Telemetry HUD (FPS / ms / RAM / Thermal)", _showTelemetry, v => _showTelemetry = v);

        void ApplyProfile(string name, float rs, int aniso, float mb, int dist, int density, int lod, int texMode, int maxTex, int budgetMb, float forestDens, bool shadows, bool shadowAll, bool distMtn, bool particles, bool instancing, bool tuner, bool cullTrain)
        {
            _applyingProfile = true;
            _graphicsProfile = name;
            _renderScale = rs;
            _maxAnisotropy = aniso;
            _mipBias = mb;
            _viewingDistance = dist;
            _worldObjectDensity = density;
            _lodBias = lod;
            _textureMode = texMode;
            _maxTextureSize = maxTex;
            _textureBudgetMb = budgetMb;
            _forestDensity = forestDens;
            _shadowsEnabled = shadows;
            _shadowAllShapes = shadowAll;
            _distantMountains = distMtn;
            _particlesEnabled = particles;
            _modelInstancing = instancing;
            _performanceTuner = tuner;
            _cullTrainDetails = cullTrain;

            resLbl.Text = $"Render Resolution Scale: {(int)Math.Round(_renderScale * 100)}%";
            anisoLbl.Text = $"Texture Filtering: {(_maxAnisotropy <= 1 ? "Fast Linear" : $"{_maxAnisotropy}x Aniso")} • Mip Bias: {_mipBias:F1}";
            texModeLbl.Text = $"Texture Compression & Cache: {TexModeLabel(_textureMode)} • Max {_maxTextureSize}px";
            budgetLbl.Text = $"LRU Texture RAM Cap: {_textureBudgetMb} MB • Forest Density: {(int)Math.Round(_forestDensity * 100)}%";
            distSeek.Progress = Math.Clamp(dist - 200, 0, 4800);
            densitySeek.Progress = Math.Clamp(density, 0, 100);
            lodSeek.Progress = Math.Clamp(lod + 80, 0, 180);
            swShadows.Checked = shadows;
            swShadowAll.Checked = shadowAll;
            swDistantMtn.Checked = distMtn;
            swParticles.Checked = particles;
            swInstancing.Checked = instancing;
            swPerfTuner.Checked = tuner;
            swCullTrain.Checked = cullTrain;
            if (_profileBadge != null)
                _profileBadge.Text = $"Active Profile: {_graphicsProfile} (tweak any control below for Custom)";
            _applyingProfile = false;
        }

        btnLow.Click += (_, _) => ApplyProfile("Low-End", 0.50f, 1, 1.0f, 500, 50, -60, 2, 512, 256, 0.45f, false, false, false, false, true, true, true);
        btnMed.Click += (_, _) => ApplyProfile("Medium", 0.75f, 2, 0.5f, 2000, 85, -35, 2, 1024, 500, 0.75f, false, false, false, false, true, true, true);
        btnHigh.Click += (_, _) => ApplyProfile("High-End", 1.00f, 4, 0.0f, 3500, 100, 0, 0, 2048, 1024, 1.0f, true, false, true, true, true, false, false);
        panelStack.AddView(gfxPanel);

        // TAB 2: SIMULATION & AUDIO
        var simPanel = CreateTabPanel();
        var audioCard = CreateCard(simPanel, "AUDIO");
        var volLbl = AddLabel(audioCard, $"Master Sound Volume: {_soundVolume}%", "#E2E8F0", 12.5f);
        var volSeek = new SeekBar(this) { Max = 100, Progress = _soundVolume };
        volSeek.ProgressChanged += (_, e) =>
        {
            _soundVolume = e.Progress;
            volLbl.Text = $"Master Sound Volume: {_soundVolume}%";
        };
        audioCard.AddView(volSeek);

        var physCard = CreateCard(simPanel, "SIMULATION & UNITS");
        AddSwitch(physCard, "Advanced Adhesion Model (Wheel Slip)", _advancedAdhesion, v => _advancedAdhesion = v);
        AddSwitch(physCard, "Cab Vigilance / Alerter", _alerter, v => _alerter = v);
        AddSwitch(physCard, "Simple Control Physics", _simpleControls, v => _simpleControls = v);
        AddLabel(physCard, "Speed & Distance Units", "#93C5FD", 12f);
        _unitsSpinner = CreateDarkSpinner();
        _unitsSpinner.Adapter = CreateDarkAdapter(UnitsValues);
        _unitsSpinner.SetSelection(Math.Clamp(_unitsIdx, 0, UnitsValues.Length - 1));
        _unitsSpinner.ItemSelected += (_, e) => _unitsIdx = e.Position;
        physCard.AddView(_unitsSpinner);
        panelStack.AddView(simPanel);

        // TAB 3: STORAGE
        var storagePanel = CreateTabPanel();
        var storCard = CreateCard(storagePanel, "IN-PLACE PC CONTENT FOLDERS");
        _foldersText = AddLabel(storCard, "", "#CBD5E1", 12f);

        var storRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        storRow.SetPadding(0, Dp(8), 0, 0);
        _grantStorageBtn = CreatePillButton("Grant All Files Access", "#B45309");
        _grantStorageBtn.Click += (_, _) => AndroidStorageHelper.RequestAllFilesAccess(this);
        storRow.AddView(_grantStorageBtn);

        var addFolderBtn = CreatePillButton("+ Add Folder", "#0F4C81");
        addFolderBtn.Click += (_, _) => AndroidStorageHelper.OpenFolderPicker(this);
        storRow.AddView(addFolderBtn);

        var rescanBtn = CreatePillButton("Rescan", "#334155");
        rescanBtn.Click += (_, _) => ScanContent();
        storRow.AddView(rescanBtn);

        var clearLogBtn = CreatePillButton("Clear Log", "#7F1D1D");
        clearLogBtn.Click += (_, _) =>
        {
            try
            {
                const string logPath = "/storage/emulated/0/OpenRails/android_debug.log";
                if (File.Exists(logPath)) File.WriteAllText(logPath, string.Empty);
                if (_statusBanner != null)
                {
                    _statusBanner.Text = "Debug log cleared.";
                    _statusBanner.SetTextColor(Color.ParseColor("#94A3B8"));
                }
            }
            catch { }
        };
        storRow.AddView(clearLogBtn);

        var clearCacheBtn = CreatePillButton("Clear Tex Cache", "#4C1D95");
        clearCacheBtn.Click += (_, _) =>
        {
            try
            {
                var cacheDir = IOPath.Combine(CacheDir?.AbsolutePath ?? string.Empty, "tex_cache");
                if (!string.IsNullOrEmpty(cacheDir) && Directory.Exists(cacheDir))
                    Directory.Delete(cacheDir, true);
                if (_statusBanner != null)
                {
                    _statusBanner.Text = "Texture disk cache cleared.";
                    _statusBanner.SetTextColor(Color.ParseColor("#94A3B8"));
                }
            }
            catch { }
        };
        storRow.AddView(clearCacheBtn);

        storCard.AddView(storRow);
        panelStack.AddView(storagePanel);

        scroll.AddView(panelStack);
        contentHost.AddView(scroll);
        root.AddView(contentHost);
        SetContentView(root);

        SelectTab(0);
    }

    private void AddNavTab(LinearLayout rail, string label, int index)
    {
        var btn = new Button(this)
        {
            Text = label,
            TextSize = 12.5f,
            Gravity = GravityFlags.Left | GravityFlags.CenterVertical
        };
        btn.SetTextColor(Color.White);
        btn.SetAllCaps(false);
        btn.SetPadding(Dp(10), Dp(8), Dp(10), Dp(8));
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(42));
        lp.SetMargins(0, 0, 0, Dp(6));
        btn.LayoutParameters = lp;
        btn.Click += (_, _) => SelectTab(index);
        _navButtons.Add(btn);
        rail.AddView(btn);
    }

    private void SelectTab(int index)
    {
        for (int i = 0; i < _tabPanels.Count; i++)
            _tabPanels[i].Visibility = i == index ? ViewStates.Visible : ViewStates.Gone;

        for (int i = 0; i < _navButtons.Count; i++)
        {
            bool active = i == index;
            var bg = new GradientDrawable();
            bg.SetColor(Color.ParseColor(active ? "#1E293B" : "#0F172A"));
            bg.SetCornerRadius(Dp(8));
            if (active)
                bg.SetStroke(Dp(1), Color.ParseColor("#38BDF8"));
            _navButtons[i].Background = bg;
            _navButtons[i].SetTextColor(Color.ParseColor(active ? "#38BDF8" : "#CBD5E1"));
        }
    }

    private LinearLayout CreateTabPanel()
    {
        var panel = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
            LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        };
        _tabPanels.Add(panel);
        return panel;
    }

    private void MarkCustomProfile()
    {
        if (_graphicsProfile != "Custom")
        {
            _graphicsProfile = "Custom";
            if (_profileBadge != null)
                _profileBadge.Text = "Active Profile: Custom (manual settings)";
        }
    }

    private Switch AddSwitch(LinearLayout parent, string label, bool initial, Action<bool> onChanged, string textColor = "#E2E8F0")
    {
        var sw = new Switch(this) { Text = label, Checked = initial };
        sw.SetTextColor(Color.ParseColor(textColor));
        sw.SetPadding(0, Dp(4), 0, Dp(4));
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
        {
            sw.ThumbTintList = ColorStateList.ValueOf(Color.ParseColor("#38BDF8"));
            sw.TrackTintList = ColorStateList.ValueOf(Color.ParseColor("#334155"));
        }
        sw.CheckedChange += (_, e) => onChanged(e.IsChecked);
        parent.AddView(sw);
        return sw;
    }

    private SeekBar CreateStyledSeekBar(int max, int progress)
    {
        var sb = new SeekBar(this) { Max = max, Progress = progress };
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
        {
            sb.ProgressTintList = ColorStateList.ValueOf(Color.ParseColor("#38BDF8"));
            sb.ThumbTintList = ColorStateList.ValueOf(Color.ParseColor("#7DD3FC"));
        }
        return sb;
    }

    private ArrayAdapter<string> CreateDarkAdapter(IList<string> items)
    {
        return new DarkSpinnerAdapter(this, items);
    }

    private sealed class DarkSpinnerAdapter : ArrayAdapter<string>
    {
        public DarkSpinnerAdapter(Context ctx, IList<string> items)
            : base(ctx, global::Android.Resource.Layout.SimpleSpinnerItem, items) { }

        public override View GetView(int position, View? convertView, ViewGroup parent)
        {
            var v = (TextView)base.GetView(position, convertView, parent);
            v.SetTextColor(Color.ParseColor("#F8FAFC"));
            v.TextSize = 13f;
            return v;
        }

        public override View GetDropDownView(int position, View? convertView, ViewGroup parent)
        {
            var v = (TextView)base.GetDropDownView(position, convertView, parent);
            v.SetBackgroundColor(Color.ParseColor("#1E293B"));
            v.SetTextColor(Color.ParseColor("#F8FAFC"));
            v.TextSize = 13f;
            int p = (int)(10 * (Context?.Resources?.DisplayMetrics?.Density ?? 2f));
            v.SetPadding(p, p, p, p);
            return v;
        }
    }

    private TextView CreateBadge(string text, string bgHex, string fgHex)
    {
        var tv = new TextView(this) { Text = text, TextSize = 11f };
        tv.SetTextColor(Color.ParseColor(fgHex));
        tv.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        tv.SetPadding(Dp(8), Dp(4), Dp(8), Dp(4));
        var bg = new GradientDrawable();
        bg.SetColor(Color.ParseColor(bgHex));
        bg.SetCornerRadius(Dp(8));
        bg.SetStroke(Dp(1), Color.ParseColor("#334155"));
        tv.Background = bg;
        tv.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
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
        bg.SetCornerRadius(Dp(9));
        bg.SetStroke(Dp(1), Color.Argb(75, 255, 255, 255));
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
            btn.Background = new RippleDrawable(ColorStateList.ValueOf(Color.Argb(85, 255, 255, 255)), bg, null);
        else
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

        var hdr = new TextView(this) { Text = header, TextSize = 11.5f };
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

    private string GetDeviceRamText()
    {
        try
        {
            if (GetSystemService(ActivityService) is ActivityManager am)
            {
                var mi = new ActivityManager.MemoryInfo();
                am.GetMemoryInfo(mi);
                double gb = mi.TotalMem / (1024.0 * 1024.0 * 1024.0);
                return $"RAM: {gb:F1} GB";
            }
        }
        catch { }
        return "ARM64 Device";
    }

    private int Dp(int dp) => (int)(dp * (Resources?.DisplayMetrics?.Density ?? 2f));

    private void RefreshStorageStatus()
    {
        bool hasAll = AndroidStorageHelper.HasAllFilesAccess();
        if (_storageBadge != null)
        {
            _storageBadge.Text = hasAll ? "All Files: OK" : "All Files: Needed";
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

        if (_routeCountBadge != null)
            _routeCountBadge.Text = $"{_routes.Count} routes • {_consists.Count} consists";

        if (_routeSpinner != null)
        {
            var names = _routes.Count > 0 ? _routes.Select(r => r.Name).ToList() : new List<string> { "(No routes found)" };
            _routeSpinner.Adapter = CreateDarkAdapter(names);
        }

        if (_consistSpinner != null)
        {
            var names = _consists.Count > 0 ? _consists.Select(IOPath.GetFileNameWithoutExtension).ToList() : new List<string> { "(No consists found)" };
            _consistSpinner.Adapter = CreateDarkAdapter(names!);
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
            _pathSpinner.Adapter = CreateDarkAdapter(names!);
        }
    }

    private void LaunchBlankTest()
    {
        SavePrefs();
        var intent = new Intent(this, typeof(MainActivity));
        intent.PutExtra("mode", "phase1");
        StartActivity(intent);
    }

    private void LaunchOpenRails()
    {
        SavePrefs();
        int rIdx = _routeSpinner?.SelectedItemPosition ?? -1;
        int pIdx = _pathSpinner?.SelectedItemPosition ?? -1;
        int cIdx = _consistSpinner?.SelectedItemPosition ?? -1;

        if (rIdx < 0 || rIdx >= _routes.Count || pIdx < 0 || pIdx >= _paths.Count || cIdx < 0 || cIdx >= _consists.Count)
        {
            if (_statusBanner != null)
            {
                _statusBanner.Text = "Select a valid content folder in Storage containing ROUTES, PATHS, and TRAINS/CONSISTS first.";
                _statusBanner.SetTextColor(Color.ParseColor("#FCD34D"));
            }
            SelectTab(3);
            return;
        }

        var intent = new Intent(this, typeof(MainActivity));
        intent.PutExtra("mode", "runactivity");
        intent.PutExtra("path", _paths[pIdx]);
        intent.PutExtra("consist", _consists[cIdx]);
        intent.PutExtra("timeOfDay", TimeValues[Math.Clamp(_timeIdx, 0, TimeValues.Length - 1)]);
        intent.PutExtra("season", Math.Clamp(_seasonIdx, 0, SeasonLabels.Length - 1).ToString());
        intent.PutExtra("weather", Math.Clamp(_weatherIdx, 0, WeatherLabels.Length - 1).ToString());
        intent.PutExtra("viewingDistance", _viewingDistance);
        intent.PutExtra("shadows", _shadowsEnabled);
        intent.PutExtra("shadowAllShapes", _shadowAllShapes);
        intent.PutExtra("distantMountains", _distantMountains);
        intent.PutExtra("particles", _particlesEnabled);
        intent.PutExtra("worldObjectDensity", _worldObjectDensity);
        intent.PutExtra("soundVolume", _soundVolume);
        intent.PutExtra("advancedAdhesion", _advancedAdhesion);
        intent.PutExtra("alerter", _alerter);
        intent.PutExtra("simpleControls", _simpleControls);
        intent.PutExtra("suppressConfirmations", _showConfirmations ? 0 : 1);
        intent.PutExtra("windowGlass", _windowGlass);
        intent.PutExtra("units", UnitsValues[Math.Clamp(_unitsIdx, 0, UnitsValues.Length - 1)]);
        intent.PutExtra("guiScale", _guiScale);
        intent.PutExtra("overlayScale", _overlayScale);
        intent.PutExtra("overlayOpacity", _overlayOpacity);
        intent.PutExtra("renderScale", _renderScale);
        intent.PutExtra("maxAnisotropy", _maxAnisotropy);
        intent.PutExtra("mipBias", _mipBias);
        intent.PutExtra("modelInstancing", _modelInstancing);
        intent.PutExtra("performanceTuner", _performanceTuner);
        intent.PutExtra("performanceTarget", 30);
        intent.PutExtra("lodBias", _lodBias);
        intent.PutExtra("cullTrainDetails", _cullTrainDetails);
        intent.PutExtra("textureMode", _textureMode);
        intent.PutExtra("maxTextureSize", _maxTextureSize);
        intent.PutExtra("textureBudgetMb", _textureBudgetMb);
        intent.PutExtra("forestDensity", _forestDensity);
        intent.PutExtra("lock60Hz", _lock60Hz);
        intent.PutExtra("showTelemetry", _showTelemetry);
        StartActivity(intent);
    }
}
