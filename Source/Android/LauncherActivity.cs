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

    // Apple Music dark palette
    private const string BgRoot = "#09090C";
    private const string BgSidebar = "#111117";
    private const string BgCard = "#191922";
    private const string BgTrack = "#111118";
    private const string BgControl = "#252532";
    private const string AccentRose = "#FA2D48";
    private const string AccentRoseBright = "#FF375F";
    private const string AccentBlue = "#0A84FF";
    private const string AccentGreen = "#30D158";
    private const string AccentAmber = "#FF9F0A";
    private const string TextPrimary = "#F8FAFC";
    private const string TextSecondary = "#A1A1AA";
    private const string TextMuted = "#71717A";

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

    // Hero Now-Playing card texts
    private TextView? _heroTitle;
    private TextView? _heroSubtitle;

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
    private int _worldObjectDensity = 85;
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
    private int _upscaleMode = 2;
    private float _fsrSharpness = 0.75f;
    private int _maxAnisotropy = 2;
    private float _mipBias = 0.0f;
    private bool _modelInstancing = true;
    private bool _performanceTuner = true;
    private bool _lock60Hz = true;
    private bool _showTelemetry = true;
    private int _lodBias = -35;
    private bool _cullTrainDetails = true;
    private int _textureMode = 0;
    private int _maxTextureSize = 2048;
    private int _textureBudgetMb = 500;
    private float _forestDensity = 0.75f;
    private string _graphicsProfile = "Medium";
    private bool _applyingProfile = false;
    private TextView? _profileBadge;
    private int _timeIdx = 1;
    private int _seasonIdx = 1;
    private int _weatherIdx = 0;
    private int _unitsIdx = 0;

    private static readonly string[] TimeValues = { "06:30", "12:00", "18:30", "22:00" };
    private static readonly string[] TimeLabels = { "06:30 Dawn", "12:00 Noon", "18:30 Sunset", "22:00 Night" };
    private static readonly string[] SeasonLabels = { "Spring", "Summer", "Autumn", "Winter" };
    private static readonly string[] WeatherLabels = { "Clear", "Snow", "Rain" };
    private static readonly string[] UnitsValues = { "Player", "Metric", "US", "UK" };

    private record RouteEntry(string Name, string RouteDir);

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window?.SetStatusBarColor(Color.ParseColor(BgRoot));
        Window?.SetNavigationBarColor(Color.ParseColor(BgRoot));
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
                    _statusBanner.SetTextColor(Color.ParseColor("#FDA4AF"));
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
        _worldObjectDensity = p.GetInt("worldObjectDensity", 85);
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
        _upscaleMode = p.GetInt("upscaleMode", 2);
        _fsrSharpness = p.GetFloat("fsrSharpness", 0.75f);
        _maxAnisotropy = p.GetInt("maxAnisotropy", 2);
        _mipBias = p.GetFloat("mipBias", 0.0f);
        _modelInstancing = p.GetBoolean("modelInstancing", true);
        _performanceTuner = p.GetBoolean("performanceTuner", true);
        _lock60Hz = p.GetBoolean("lock60Hz", true);
        _showTelemetry = p.GetBoolean("showTelemetry", true);
        _lodBias = p.GetInt("lodBias", -35);
        _cullTrainDetails = p.GetBoolean("cullTrainDetails", true);
        _textureMode = p.GetInt("textureMode", 0);
        if (_textureMode == 2) _textureMode = 0;
        _maxTextureSize = p.GetInt("maxTextureSize", 2048);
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
        e.PutInt("upscaleMode", _upscaleMode);
        e.PutFloat("fsrSharpness", _fsrSharpness);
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
        root.SetBackgroundColor(Color.ParseColor(BgRoot));

        // 1. Left Frosted Apple-Music Sidebar Rail
        var rail = new LinearLayout(this) { Orientation = Orientation.Vertical };
        rail.SetBackgroundColor(Color.ParseColor(BgSidebar));
        rail.SetPadding(Dp(12), Dp(14), Dp(12), Dp(12));
        rail.LayoutParameters = new LinearLayout.LayoutParams(Dp(188), ViewGroup.LayoutParams.MatchParent);

        // Brand Header with glowing Apple-style icon tile
        var brandRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        brandRow.SetGravity(GravityFlags.CenterVertical);
        brandRow.SetPadding(Dp(4), 0, 0, Dp(14));

        var logoTile = new TextView(this)
        {
            Text = "OR",
            TextSize = 13f,
            Gravity = GravityFlags.Center
        };
        logoTile.SetTextColor(Color.White);
        logoTile.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        var logoBg = new GradientDrawable(GradientDrawable.Orientation.TlBr, new[] { Color.ParseColor(AccentRoseBright).ToArgb(), Color.ParseColor("#9F1239").ToArgb() });
        logoBg.SetCornerRadius(Dp(10));
        logoTile.Background = logoBg;
        logoTile.LayoutParameters = new LinearLayout.LayoutParams(Dp(34), Dp(34)) { RightMargin = Dp(10) };
        brandRow.AddView(logoTile);

        var brandTextCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var brandTitle = new TextView(this) { Text = "Open Rails", TextSize = 16.5f };
        brandTitle.SetTextColor(Color.White);
        brandTitle.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        brandTextCol.AddView(brandTitle);

        var brandSub = new TextView(this) { Text = "ARM64 • GLES3", TextSize = 10f };
        brandSub.SetTextColor(Color.ParseColor("#FF6482"));
        brandSub.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        brandTextCol.AddView(brandSub);
        brandRow.AddView(brandTextCol);
        rail.AddView(brandRow);

        AddNavTab(rail, "▶   Listen & Drive", 0);
        AddNavTab(rail, "✦   Graphics & HUD", 1);
        AddNavTab(rail, "◉   Sim & Audio", 2);
        AddNavTab(rail, "▤   Library & Files", 3);

        var spacer = new View(this)
        {
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f)
        };
        rail.AddView(spacer);

        _routeCountBadge = CreateSidebarPill("0 routes • 0 consists", TextSecondary);
        rail.AddView(_routeCountBadge);

        _storageBadge = CreateSidebarPill("Checking storage...", TextSecondary);
        ((LinearLayout.LayoutParams)_storageBadge.LayoutParameters!).TopMargin = Dp(6);
        rail.AddView(_storageBadge);

        var ramBadge = CreateSidebarPill(GetDeviceRamText(), TextMuted);
        ((LinearLayout.LayoutParams)ramBadge.LayoutParameters!).TopMargin = Dp(6);
        rail.AddView(ramBadge);

        root.AddView(rail);

        // Thin vertical glass divider
        var divider = new View(this)
        {
            LayoutParameters = new LinearLayout.LayoutParams(Dp(1), ViewGroup.LayoutParams.MatchParent)
        };
        divider.SetBackgroundColor(Color.Argb(24, 255, 255, 255));
        root.AddView(divider);

        // 2. Right Main Stage
        var contentHost = new LinearLayout(this) { Orientation = Orientation.Vertical };
        contentHost.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f);
        contentHost.SetPadding(Dp(18), Dp(12), Dp(18), Dp(12));

        _statusBanner = new TextView(this)
        {
            Text = "Ready — choose your route, path, and consist.",
            TextSize = 12f
        };
        _statusBanner.SetTextColor(Color.ParseColor(TextSecondary));
        _statusBanner.SetPadding(Dp(2), 0, 0, Dp(10));
        contentHost.AddView(_statusBanner);

        var scroll = new ScrollView(this)
        {
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f)
        };
        var panelStack = new FrameLayout(this);

        // ---------------- TAB 0: DRIVE ----------------
        var drivePanel = CreateTabPanel();

        // Apple Music Hero "Featured Route" Card
        var heroCard = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var heroBg = new GradientDrawable(GradientDrawable.Orientation.TlBr, new[] { Color.ParseColor("#2E1322").ToArgb(), Color.ParseColor("#181822").ToArgb() });
        heroBg.SetCornerRadius(Dp(20));
        heroBg.SetStroke(Dp(1), Color.Argb(34, 255, 255, 255));
        heroCard.Background = heroBg;
        heroCard.SetPadding(Dp(18), Dp(16), Dp(18), Dp(16));
        heroCard.SetGravity(GravityFlags.CenterVertical);
        heroCard.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = Dp(12)
        };

        var heroLeft = new LinearLayout(this) { Orientation = Orientation.Vertical };
        heroLeft.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(14) };

        var heroKicker = new TextView(this) { Text = "READY TO DRIVE", TextSize = 10.5f };
        heroKicker.SetTextColor(Color.ParseColor("#FF6482"));
        heroKicker.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        heroLeft.AddView(heroKicker);

        _heroTitle = new TextView(this) { Text = "Select a Route", TextSize = 21f };
        _heroTitle.SetTextColor(Color.White);
        _heroTitle.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        _heroTitle.SetPadding(0, Dp(2), 0, Dp(3));
        heroLeft.AddView(_heroTitle);

        _heroSubtitle = new TextView(this) { Text = "Configure consist & path below", TextSize = 12.5f };
        _heroSubtitle.SetTextColor(Color.ParseColor("#D4D4D8"));
        heroLeft.AddView(_heroSubtitle);
        heroCard.AddView(heroLeft);

        var heroRight = new LinearLayout(this) { Orientation = Orientation.Vertical };
        heroRight.SetGravity(GravityFlags.Right);
        var driveBtn = CreateGradientPillButton("▶  Drive Now", AccentRoseBright, "#D91B38", 14.5f, 152, 46);
        driveBtn.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        driveBtn.Click += (_, _) => LaunchOpenRails();
        heroRight.AddView(driveBtn);

        var testBtn = CreateCapsuleChip("60 FPS Test", false, AccentBlue, 152, 32);
        ((LinearLayout.LayoutParams)testBtn.LayoutParameters!).TopMargin = Dp(6);
        testBtn.Click += (_, _) => LaunchBlankTest();
        heroRight.AddView(testBtn);
        heroCard.AddView(heroRight);
        drivePanel.AddView(heroCard);

        // Route, Path & Consist Card
        var routeCard = CreateGlassCard(drivePanel, "ROUTE & CONSIST");
        AddLabel(routeCard, "Route", TextSecondary, 11.5f);
        _routeSpinner = CreateFrostedSpinner();
        _routeSpinner.ItemSelected += (_, _) => { RefreshRoutePaths(); UpdateHeroBanner(); };
        routeCard.AddView(_routeSpinner);

        var pathConsistRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        pathConsistRow.WeightSum = 2f;
        var pathCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        pathCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(8) };
        AddLabel(pathCol, "Explore Path (.pat)", TextSecondary, 11.5f);
        _pathSpinner = CreateFrostedSpinner();
        _pathSpinner.ItemSelected += (_, _) => UpdateHeroBanner();
        pathCol.AddView(_pathSpinner);
        pathConsistRow.AddView(pathCol);

        var conCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        conCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = Dp(8) };
        AddLabel(conCol, "Consist (.con)", TextSecondary, 11.5f);
        _consistSpinner = CreateFrostedSpinner();
        _consistSpinner.ItemSelected += (_, _) => UpdateHeroBanner();
        conCol.AddView(_consistSpinner);
        pathConsistRow.AddView(conCol);
        routeCard.AddView(pathConsistRow);

        // Environment Card
        var envCard = CreateGlassCard(drivePanel, "ENVIRONMENT");
        var envRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        envRow.WeightSum = 3f;

        var tCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        tCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(6) };
        AddLabel(tCol, "Time of Day", TextSecondary, 11.5f);
        _timeSpinner = CreateFrostedSpinner();
        _timeSpinner.Adapter = new DarkSpinnerAdapter(this, TimeLabels);
        _timeSpinner.SetSelection(Math.Clamp(_timeIdx, 0, TimeLabels.Length - 1));
        _timeSpinner.ItemSelected += (_, e) => { _timeIdx = e.Position; UpdateHeroBanner(); };
        tCol.AddView(_timeSpinner);
        envRow.AddView(tCol);

        var sCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        sCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = Dp(6), RightMargin = Dp(6) };
        AddLabel(sCol, "Season", TextSecondary, 11.5f);
        _seasonSpinner = CreateFrostedSpinner();
        _seasonSpinner.Adapter = new DarkSpinnerAdapter(this, SeasonLabels);
        _seasonSpinner.SetSelection(Math.Clamp(_seasonIdx, 0, SeasonLabels.Length - 1));
        _seasonSpinner.ItemSelected += (_, e) => { _seasonIdx = e.Position; UpdateHeroBanner(); };
        sCol.AddView(_seasonSpinner);
        envRow.AddView(sCol);

        var wCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        wCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = Dp(6) };
        AddLabel(wCol, "Weather", TextSecondary, 11.5f);
        _weatherSpinner = CreateFrostedSpinner();
        _weatherSpinner.Adapter = new DarkSpinnerAdapter(this, WeatherLabels);
        _weatherSpinner.SetSelection(Math.Clamp(_weatherIdx, 0, WeatherLabels.Length - 1));
        _weatherSpinner.ItemSelected += (_, e) => { _weatherIdx = e.Position; UpdateHeroBanner(); };
        wCol.AddView(_weatherSpinner);
        envRow.AddView(wCol);

        envCard.AddView(envRow);
        panelStack.AddView(drivePanel);

        // ---------------- TAB 1: GRAPHICS & HUD ----------------
        var gfxPanel = CreateTabPanel();

        // Profile Card with Highlighted Segmented Bar
        var renderCard = CreateGlassCard(gfxPanel, "GRAPHICS PROFILE & PERFORMANCE");
        _profileBadge = AddLabel(renderCard, $"Profile: {_graphicsProfile}  (adjust any control below for Custom)", "#FF6482", 12f);

        var profileGroup = new List<(Button Btn, string Key)>();
        var profileTrack = CreateSegmentedTrack();
        void RefreshProfileChips()
        {
            foreach (var (b, k) in profileGroup)
                StyleSegmentChip(b, string.Equals(_graphicsProfile, k, StringComparison.OrdinalIgnoreCase), AccentRose);
        }
        var btnLow = CreateSegmentChip("Low-End", AccentRose);
        var btnMed = CreateSegmentChip("Medium (Rec)", AccentRose);
        var btnHigh = CreateSegmentChip("High-End", AccentRose);
        profileGroup.Add((btnLow, "Low-End"));
        profileGroup.Add((btnMed, "Medium"));
        profileGroup.Add((btnHigh, "High-End"));
        profileTrack.AddView(btnLow);
        profileTrack.AddView(btnMed);
        profileTrack.AddView(btnHigh);
        renderCard.AddView(profileTrack);
        RefreshProfileChips();

        // Render Resolution Scale segmented bar
        var resLbl = AddLabel(renderCard, $"Render Resolution: {(int)Math.Round(_renderScale * 100)}%", TextPrimary, 12.5f);
        var resTrack = CreateSegmentedTrack();
        var resGroup = new List<(Button Btn, float Val)>();
        void RefreshResChips()
        {
            foreach (var (b, v) in resGroup)
                StyleSegmentChip(b, Math.Abs(_renderScale - v) < 0.03f, AccentBlue);
        }
        foreach (var (lbl, rs) in new[] { ("50%", 0.50f), ("75% Rec", 0.75f), ("85%", 0.85f), ("100%", 1.00f) })
        {
            var chip = CreateSegmentChip(lbl, AccentBlue);
            resGroup.Add((chip, rs));
            chip.Click += (_, _) =>
            {
                _renderScale = rs;
                resLbl.Text = $"Render Resolution: {(int)Math.Round(_renderScale * 100)}%";
                RefreshResChips();
                MarkCustomProfile(RefreshProfileChips);
            };
            resTrack.AddView(chip);
        }
        renderCard.AddView(resTrack);
        RefreshResChips();

        // Upscaler (AMD FSR 1.0) segmented bar
        string UpscaleLabel(int m) => m == 2 ? "FSR 1.0 Full (EASU + RCAS)" : (m == 1 ? "FSR 1.0 RCAS (Fast Sharp)" : "Hardware Bilinear");
        var fsrLbl = AddLabel(renderCard, $"Upscaler: {UpscaleLabel(_upscaleMode)}", TextPrimary, 12.5f);
        var fsrTrack = CreateSegmentedTrack();
        var fsrGroup = new List<(Button Btn, int Val)>();
        void RefreshFsrChips()
        {
            foreach (var (b, v) in fsrGroup)
                StyleSegmentChip(b, _upscaleMode == v, AccentRose);
        }
        foreach (var (lbl, m) in new[] { ("HW Fast", 0), ("FSR RCAS", 1), ("FSR 1.0 Full", 2) })
        {
            var chip = CreateSegmentChip(lbl, AccentRose);
            fsrGroup.Add((chip, m));
            chip.Click += (_, _) =>
            {
                _upscaleMode = m;
                fsrLbl.Text = $"Upscaler: {UpscaleLabel(_upscaleMode)}";
                RefreshFsrChips();
                MarkCustomProfile(RefreshProfileChips);
            };
            fsrTrack.AddView(chip);
        }
        renderCard.AddView(fsrTrack);
        RefreshFsrChips();

        // Texture Filtering segmented bar
        var anisoLbl = AddLabel(renderCard, $"Texture Filtering: {(_maxAnisotropy <= 1 ? "Fast Linear" : $"{_maxAnisotropy}x Aniso")} • Mip Bias +{_mipBias:F1}", TextPrimary, 12.5f);
        var anisoTrack = CreateSegmentedTrack();
        var anisoGroup = new List<(Button Btn, int Val)>();
        void RefreshAnisoChips()
        {
            foreach (var (b, v) in anisoGroup)
                StyleSegmentChip(b, _maxAnisotropy == v, AccentBlue);
        }
        foreach (var (lbl, aniso, mb) in new[] { ("Fast 1x", 1, 0.3f), ("Balanced 2x", 2, 0.0f), ("Sharp 4x", 4, 0.0f) })
        {
            var chip = CreateSegmentChip(lbl, AccentBlue);
            anisoGroup.Add((chip, aniso));
            chip.Click += (_, _) =>
            {
                _maxAnisotropy = aniso;
                _mipBias = mb;
                anisoLbl.Text = $"Texture Filtering: {(_maxAnisotropy <= 1 ? "Fast Linear" : $"{_maxAnisotropy}x Aniso")} • Mip Bias +{_mipBias:F1}";
                RefreshAnisoChips();
                MarkCustomProfile(RefreshProfileChips);
            };
            anisoTrack.AddView(chip);
        }
        renderCard.AddView(anisoTrack);
        RefreshAnisoChips();

        // Texture Compression & Max Size
        string TexModeLabel(int m) => m == 1 ? "16-bit Opaque (2x Less RAM)" : "Full 32-bit RGBA (Sharp)";
        var texModeLbl = AddLabel(renderCard, $"Textures: {TexModeLabel(_textureMode)} • Max {_maxTextureSize}px", TextPrimary, 12.5f);
        var texModeTrack = CreateSegmentedTrack();
        var texModeGroup = new List<(Button Btn, int Val)>();
        void RefreshTexModeChips()
        {
            foreach (var (b, v) in texModeGroup)
                StyleSegmentChip(b, _textureMode == v, AccentRose);
        }
        foreach (var (lbl, mVal) in new[] { ("Full 32-bit (Rec)", 0), ("16-bit Opaque", 1) })
        {
            var chip = CreateSegmentChip(lbl, AccentRose);
            texModeGroup.Add((chip, mVal));
            chip.Click += (_, _) =>
            {
                _textureMode = mVal;
                texModeLbl.Text = $"Textures: {TexModeLabel(_textureMode)} • Max {_maxTextureSize}px";
                RefreshTexModeChips();
                MarkCustomProfile(RefreshProfileChips);
            };
            texModeTrack.AddView(chip);
        }
        renderCard.AddView(texModeTrack);
        RefreshTexModeChips();

        var texSzTrack = CreateSegmentedTrack();
        var texSzGroup = new List<(Button Btn, int Val)>();
        void RefreshTexSzChips()
        {
            foreach (var (b, v) in texSzGroup)
                StyleSegmentChip(b, _maxTextureSize == v, AccentBlue);
        }
        foreach (var sz in new[] { 512, 1024, 2048 })
        {
            var chip = CreateSegmentChip($"Max {sz}px", AccentBlue);
            texSzGroup.Add((chip, sz));
            chip.Click += (_, _) =>
            {
                _maxTextureSize = sz;
                texModeLbl.Text = $"Textures: {TexModeLabel(_textureMode)} • Max {_maxTextureSize}px";
                RefreshTexSzChips();
                MarkCustomProfile(RefreshProfileChips);
            };
            texSzTrack.AddView(chip);
        }
        renderCard.AddView(texSzTrack);
        RefreshTexSzChips();

        // LRU Budget & Forest Density
        var budgetLbl = AddLabel(renderCard, $"VRAM Cap: {_textureBudgetMb} MB • Forest Density: {(int)Math.Round(_forestDensity * 100)}%", TextPrimary, 12.5f);
        var budgetTrack = CreateSegmentedTrack();
        var budgetGroup = new List<(Button Btn, int Val)>();
        void RefreshBudgetChips()
        {
            foreach (var (b, v) in budgetGroup)
                StyleSegmentChip(b, _textureBudgetMb == v, AccentBlue);
        }
        foreach (var mb in new[] { 256, 384, 500, 1024 })
        {
            var chip = CreateSegmentChip($"{mb} MB", AccentBlue);
            budgetGroup.Add((chip, mb));
            chip.Click += (_, _) =>
            {
                _textureBudgetMb = mb;
                budgetLbl.Text = $"VRAM Cap: {_textureBudgetMb} MB • Forest Density: {(int)Math.Round(_forestDensity * 100)}%";
                RefreshBudgetChips();
                MarkCustomProfile(RefreshProfileChips);
            };
            budgetTrack.AddView(chip);
        }
        renderCard.AddView(budgetTrack);
        RefreshBudgetChips();

        var forestTrack = CreateSegmentedTrack();
        var forestGroup = new List<(Button Btn, float Val)>();
        void RefreshForestChips()
        {
            foreach (var (b, v) in forestGroup)
                StyleSegmentChip(b, Math.Abs(_forestDensity - v) < 0.05f, AccentGreen);
        }
        foreach (var (lbl, fd) in new[] { ("Trees 45%", 0.45f), ("Trees 75%", 0.75f), ("Trees 100%", 1.0f) })
        {
            var chip = CreateSegmentChip(lbl, AccentGreen);
            forestGroup.Add((chip, fd));
            chip.Click += (_, _) =>
            {
                _forestDensity = fd;
                budgetLbl.Text = $"VRAM Cap: {_textureBudgetMb} MB • Forest Density: {(int)Math.Round(_forestDensity * 100)}%";
                RefreshForestChips();
                MarkCustomProfile(RefreshProfileChips);
            };
            forestTrack.AddView(chip);
        }
        renderCard.AddView(forestTrack);
        RefreshForestChips();

        // Viewing Distance & Density & LOD Sliders
        var distLbl = AddLabel(renderCard, $"Viewing Distance: {_viewingDistance} m", TextPrimary, 12.5f);
        var distSeek = CreateStyledSeekBar(4800, _viewingDistance - 200);
        var distGroup = new List<(Button Btn, int Val)>();
        void RefreshDistChips()
        {
            foreach (var (b, v) in distGroup)
                StyleSegmentChip(b, Math.Abs(_viewingDistance - v) < 40, AccentBlue);
        }
        distSeek.ProgressChanged += (_, e) =>
        {
            _viewingDistance = 200 + e.Progress;
            distLbl.Text = $"Viewing Distance: {_viewingDistance} m";
            RefreshDistChips();
            if (!_applyingProfile) MarkCustomProfile(RefreshProfileChips);
        };
        renderCard.AddView(distSeek);

        var distTrack = CreateSegmentedTrack();
        foreach (var dist in new[] { 200, 500, 1500, 3000, 5000 })
        {
            var chip = CreateSegmentChip($"{dist}m", AccentBlue);
            distGroup.Add((chip, dist));
            chip.Click += (_, _) =>
            {
                _viewingDistance = dist;
                distSeek.Progress = dist - 200;
            };
            distTrack.AddView(chip);
        }
        renderCard.AddView(distTrack);
        RefreshDistChips();

        var densityLbl = AddLabel(renderCard, $"World Object Density: {_worldObjectDensity}%", TextPrimary, 12.5f);
        var densitySeek = CreateStyledSeekBar(100, _worldObjectDensity);
        densitySeek.ProgressChanged += (_, e) =>
        {
            _worldObjectDensity = e.Progress;
            densityLbl.Text = $"World Object Density: {_worldObjectDensity}%";
            if (!_applyingProfile) MarkCustomProfile(RefreshProfileChips);
        };
        renderCard.AddView(densitySeek);

        var lodLbl = AddLabel(renderCard, $"Distant Object Detail (LOD Bias): {_lodBias}%", TextPrimary, 12.5f);
        var lodSeek = CreateStyledSeekBar(180, Math.Clamp(_lodBias + 80, 0, 180));
        lodSeek.ProgressChanged += (_, e) =>
        {
            _lodBias = e.Progress - 80;
            lodLbl.Text = $"Distant Object Detail (LOD Bias): {_lodBias}%";
            if (!_applyingProfile) MarkCustomProfile(RefreshProfileChips);
        };
        renderCard.AddView(lodSeek);

        AddHairlineDivider(renderCard);
        var swShadows = AddSwitch(renderCard, "Dynamic Shadows", _shadowsEnabled, v => { _shadowsEnabled = v; if (!_applyingProfile) MarkCustomProfile(RefreshProfileChips); });
        var swShadowAll = AddSwitch(renderCard, "Shadow All Shapes", _shadowAllShapes, v => { _shadowAllShapes = v; if (!_applyingProfile) MarkCustomProfile(RefreshProfileChips); });
        var swDistantMtn = AddSwitch(renderCard, "Distant Mountains", _distantMountains, v => { _distantMountains = v; if (!_applyingProfile) MarkCustomProfile(RefreshProfileChips); });
        var swParticles = AddSwitch(renderCard, "Particles / Smoke / Steam", _particlesEnabled, v => { _particlesEnabled = v; if (!_applyingProfile) MarkCustomProfile(RefreshProfileChips); });
        var swInstancing = AddSwitch(renderCard, "GPU Instancing (batch identical scenery)", _modelInstancing, v => { _modelInstancing = v; if (!_applyingProfile) MarkCustomProfile(RefreshProfileChips); });
        var swPerfTuner = AddSwitch(renderCard, "Dynamic LOD Tuner (auto-target 30+ FPS)", _performanceTuner, v => { _performanceTuner = v; if (!_applyingProfile) MarkCustomProfile(RefreshProfileChips); });
        var swCullTrain = AddSwitch(renderCard, "Cull Distant Train Details (>75m couplers/anim)", _cullTrainDetails, v => { _cullTrainDetails = v; if (!_applyingProfile) MarkCustomProfile(RefreshProfileChips); });
        AddSwitch(renderCard, "Lock Display to 60 Hz (battery & thermals)", _lock60Hz, v => _lock60Hz = v);
        AddSwitch(renderCard, "Show Live Telemetry Pill (FPS • ms • RAM • Temp)", _showTelemetry, v => _showTelemetry = v);

        void ApplyProfile(string name, float rs, int upscale, int aniso, float mb, int dist, int density, int lod, int texMode, int maxTex, int budgetMb, float forestDens, bool shadows, bool shadowAll, bool distMtn, bool particles, bool instancing, bool tuner, bool cullTrain)
        {
            _applyingProfile = true;
            _graphicsProfile = name;
            _renderScale = rs;
            _upscaleMode = upscale;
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

            resLbl.Text = $"Render Resolution: {(int)Math.Round(_renderScale * 100)}%";
            fsrLbl.Text = $"Upscaler: {UpscaleLabel(_upscaleMode)}";
            anisoLbl.Text = $"Texture Filtering: {(_maxAnisotropy <= 1 ? "Fast Linear" : $"{_maxAnisotropy}x Aniso")} • Mip Bias +{_mipBias:F1}";
            texModeLbl.Text = $"Textures: {TexModeLabel(_textureMode)} • Max {_maxTextureSize}px";
            budgetLbl.Text = $"VRAM Cap: {_textureBudgetMb} MB • Forest Density: {(int)Math.Round(_forestDensity * 100)}%";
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
                _profileBadge.Text = $"Profile: {_graphicsProfile}  (adjust any control below for Custom)";
            RefreshProfileChips();
            RefreshResChips();
            RefreshFsrChips();
            RefreshAnisoChips();
            RefreshTexModeChips();
            RefreshTexSzChips();
            RefreshBudgetChips();
            RefreshForestChips();
            RefreshDistChips();
            _applyingProfile = false;
        }

        btnLow.Click += (_, _) => ApplyProfile("Low-End", 0.50f, 2, 1, 0.3f, 500, 50, -60, 1, 1024, 384, 0.45f, false, false, false, false, true, true, true);
        btnMed.Click += (_, _) => ApplyProfile("Medium", 0.75f, 2, 2, 0.0f, 2000, 85, -35, 0, 2048, 500, 0.75f, false, false, false, false, true, true, true);
        btnHigh.Click += (_, _) => ApplyProfile("High-End", 1.00f, 0, 4, 0.0f, 3500, 100, 0, 0, 2048, 1024, 1.0f, true, false, true, true, true, false, false);

        // GUI & HUD Card
        var guiCard = CreateGlassCard(gfxPanel, "IN-GAME GUI & CAB OVERLAY");
        var guiLbl = AddLabel(guiCard, $"OR HUD / Confirmation Bar Scale: {_guiScale:F1}x", TextPrimary, 12.5f);
        var guiSeek = CreateStyledSeekBar(17, (int)Math.Round((_guiScale - 0.8f) * 10f));
        guiSeek.ProgressChanged += (_, e) =>
        {
            _guiScale = 0.8f + e.Progress * 0.1f;
            guiLbl.Text = $"OR HUD / Confirmation Bar Scale: {_guiScale:F1}x";
        };
        guiCard.AddView(guiSeek);

        var guiTrack = CreateSegmentedTrack();
        foreach (var scale in new[] { 1.0f, 1.3f, 1.6f, 2.0f, 2.4f })
        {
            var chip = CreateSegmentChip($"{scale:F1}x", AccentBlue);
            chip.Click += (_, _) =>
            {
                _guiScale = scale;
                guiSeek.Progress = (int)Math.Round((scale - 0.8f) * 10f);
            };
            guiTrack.AddView(chip);
        }
        guiCard.AddView(guiTrack);

        var ovScaleLbl = AddLabel(guiCard, $"Touch Cab Overlay Size: {(int)Math.Round(_overlayScale * 100)}%", TextPrimary, 12.5f);
        var ovScaleSeek = CreateStyledSeekBar(65, (int)Math.Round((_overlayScale - 0.75f) * 100f));
        ovScaleSeek.ProgressChanged += (_, e) =>
        {
            _overlayScale = 0.75f + e.Progress / 100f;
            ovScaleLbl.Text = $"Touch Cab Overlay Size: {(int)Math.Round(_overlayScale * 100)}%";
        };
        guiCard.AddView(ovScaleSeek);

        var ovOpLbl = AddLabel(guiCard, $"Touch Cab Overlay Opacity: {_overlayOpacity}%", TextPrimary, 12.5f);
        var ovOpSeek = CreateStyledSeekBar(60, _overlayOpacity - 40);
        ovOpSeek.ProgressChanged += (_, e) =>
        {
            _overlayOpacity = 40 + e.Progress;
            ovOpLbl.Text = $"Touch Cab Overlay Opacity: {_overlayOpacity}%";
        };
        guiCard.AddView(ovOpSeek);

        AddHairlineDivider(guiCard);
        AddSwitch(guiCard, "Show Throttle / Brake Confirmation Bar", _showConfirmations, v => _showConfirmations = v);
        AddSwitch(guiCard, "Translucent Open Rails HUD Windows", _windowGlass, v => _windowGlass = v);
        panelStack.AddView(gfxPanel);

        // ---------------- TAB 2: SIMULATION & AUDIO ----------------
        var simPanel = CreateTabPanel();
        var audioCard = CreateGlassCard(simPanel, "AUDIO");
        var volLbl = AddLabel(audioCard, $"Master Sound Volume: {_soundVolume}%", TextPrimary, 12.5f);
        var volSeek = CreateStyledSeekBar(100, _soundVolume);
        volSeek.ProgressChanged += (_, e) =>
        {
            _soundVolume = e.Progress;
            volLbl.Text = $"Master Sound Volume: {_soundVolume}%";
        };
        audioCard.AddView(volSeek);

        var physCard = CreateGlassCard(simPanel, "SIMULATION & UNITS");
        AddSwitch(physCard, "Advanced Adhesion Model (Wheel Slip)", _advancedAdhesion, v => _advancedAdhesion = v);
        AddSwitch(physCard, "Cab Vigilance / Alerter", _alerter, v => _alerter = v);
        AddSwitch(physCard, "Simple Control Physics", _simpleControls, v => _simpleControls = v);
        AddLabel(physCard, "Speed & Distance Units", TextSecondary, 11.5f);
        _unitsSpinner = CreateFrostedSpinner();
        _unitsSpinner.Adapter = new DarkSpinnerAdapter(this, UnitsValues);
        _unitsSpinner.SetSelection(Math.Clamp(_unitsIdx, 0, UnitsValues.Length - 1));
        _unitsSpinner.ItemSelected += (_, e) => _unitsIdx = e.Position;
        physCard.AddView(_unitsSpinner);
        panelStack.AddView(simPanel);

        // ---------------- TAB 3: STORAGE ----------------
        var storagePanel = CreateTabPanel();
        var storCard = CreateGlassCard(storagePanel, "IN-PLACE PC CONTENT FOLDERS");
        _foldersText = AddLabel(storCard, "", TextSecondary, 12f);

        var storRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        storRow.SetPadding(0, Dp(10), 0, 0);
        _grantStorageBtn = CreateCapsuleChip("Grant All Files", true, AccentAmber, 0, 36);
        _grantStorageBtn.Click += (_, _) => AndroidStorageHelper.RequestAllFilesAccess(this);
        storRow.AddView(_grantStorageBtn);

        var addFolderBtn = CreateCapsuleChip("+ Add Folder", true, AccentBlue, 0, 36);
        addFolderBtn.Click += (_, _) => AndroidStorageHelper.OpenFolderPicker(this);
        storRow.AddView(addFolderBtn);

        var rescanBtn = CreateCapsuleChip("Rescan", false, AccentBlue, 0, 36);
        rescanBtn.Click += (_, _) => ScanContent();
        storRow.AddView(rescanBtn);

        var clearCacheBtn = CreateCapsuleChip("Clear Tex Cache", false, AccentRose, 0, 36);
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
                    _statusBanner.SetTextColor(Color.ParseColor(TextSecondary));
                }
            }
            catch { }
        };
        storRow.AddView(clearCacheBtn);

        var clearLogBtn = CreateCapsuleChip("Clear Log", false, AccentRose, 0, 36);
        clearLogBtn.Click += (_, _) =>
        {
            try
            {
                const string logPath = "/storage/emulated/0/OpenRails/android_debug.log";
                if (File.Exists(logPath)) File.WriteAllText(logPath, string.Empty);
                if (_statusBanner != null)
                {
                    _statusBanner.Text = "Debug log cleared.";
                    _statusBanner.SetTextColor(Color.ParseColor(TextSecondary));
                }
            }
            catch { }
        };
        storRow.AddView(clearLogBtn);

        storCard.AddView(storRow);
        panelStack.AddView(storagePanel);

        scroll.AddView(panelStack);
        contentHost.AddView(scroll);
        root.AddView(contentHost);
        SetContentView(root);

        SelectTab(0);
    }

    private void UpdateHeroBanner()
    {
        if (_heroTitle == null || _heroSubtitle == null) return;
        int rIdx = _routeSpinner?.SelectedItemPosition ?? -1;
        int pIdx = _pathSpinner?.SelectedItemPosition ?? -1;
        int cIdx = _consistSpinner?.SelectedItemPosition ?? -1;

        _heroTitle.Text = (rIdx >= 0 && rIdx < _routes.Count) ? _routes[rIdx].Name : "No Route Selected";
        string pathName = (pIdx >= 0 && pIdx < _paths.Count) ? IOPath.GetFileNameWithoutExtension(_paths[pIdx]) ?? "—" : "—";
        string conName = (cIdx >= 0 && cIdx < _consists.Count) ? IOPath.GetFileNameWithoutExtension(_consists[cIdx]) ?? "—" : "—";
        string timeStr = TimeLabels[Math.Clamp(_timeIdx, 0, TimeLabels.Length - 1)];
        string seasonStr = SeasonLabels[Math.Clamp(_seasonIdx, 0, SeasonLabels.Length - 1)];
        string weatherStr = WeatherLabels[Math.Clamp(_weatherIdx, 0, WeatherLabels.Length - 1)];
        _heroSubtitle.Text = $"{conName}  •  {pathName}\n{timeStr}  •  {seasonStr}  •  {weatherStr}  •  {_graphicsProfile}";
    }

    private void MarkCustomProfile(Action refreshChips)
    {
        if (_graphicsProfile != "Custom")
        {
            _graphicsProfile = "Custom";
            if (_profileBadge != null)
                _profileBadge.Text = "Profile: Custom  (manual settings)";
            refreshChips();
            UpdateHeroBanner();
        }
    }

    private void AddNavTab(LinearLayout rail, string label, int index)
    {
        var btn = new Button(this)
        {
            Text = label,
            TextSize = 12.5f,
            Gravity = GravityFlags.Left | GravityFlags.CenterVertical
        };
        btn.SetTypeface(Typeface.SansSerif, TypefaceStyle.Normal);
        btn.SetAllCaps(false);
        btn.SetPadding(Dp(12), Dp(6), Dp(12), Dp(6));
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(40));
        lp.SetMargins(0, 0, 0, Dp(5));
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
            bg.SetColor(active ? Color.Argb(42, 250, 45, 72) : Color.Transparent);
            bg.SetCornerRadius(Dp(11));
            _navButtons[i].Background = OperatingSystem.IsAndroidVersionAtLeast(21)
                ? new RippleDrawable(ColorStateList.ValueOf(Color.Argb(55, 250, 45, 72)), bg, null)
                : bg;
            _navButtons[i].SetTextColor(Color.ParseColor(active ? "#FF6482" : TextSecondary));
            _navButtons[i].SetTypeface(Typeface.SansSerif, active ? TypefaceStyle.Bold : TypefaceStyle.Normal);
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

    private LinearLayout CreateGlassCard(LinearLayout parent, string header)
    {
        var card = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var bg = new GradientDrawable();
        bg.SetColor(Color.ParseColor(BgCard));
        bg.SetCornerRadius(Dp(18));
        bg.SetStroke(Dp(1), Color.Argb(24, 255, 255, 255));
        card.Background = bg;

        card.SetPadding(Dp(16), Dp(14), Dp(16), Dp(14));
        card.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = Dp(12)
        };

        var hdr = new TextView(this) { Text = header, TextSize = 11f };
        hdr.SetTextColor(Color.ParseColor("#A1A1AA"));
        hdr.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        hdr.SetPadding(0, 0, 0, Dp(8));
        card.AddView(hdr);

        parent.AddView(card);
        return card;
    }

    private LinearLayout CreateSegmentedTrack()
    {
        var track = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var bg = new GradientDrawable();
        bg.SetColor(Color.ParseColor(BgTrack));
        bg.SetCornerRadius(Dp(12));
        bg.SetStroke(Dp(1), Color.Argb(18, 255, 255, 255));
        track.Background = bg;
        int p = Dp(3);
        track.SetPadding(p, p, p, p);
        track.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = Dp(2),
            BottomMargin = Dp(10)
        };
        return track;
    }

    private Button CreateSegmentChip(string text, string accentHex)
    {
        var btn = new Button(this)
        {
            Text = text,
            TextSize = 11.5f
        };
        btn.SetTypeface(Typeface.SansSerif, TypefaceStyle.Normal);
        btn.SetAllCaps(false);
        btn.SetPadding(Dp(11), Dp(4), Dp(11), Dp(4));
        btn.SetMinHeight(Dp(30));
        btn.SetMinWidth(Dp(48));
        btn.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, Dp(30))
        {
            RightMargin = Dp(3)
        };
        StyleSegmentChip(btn, false, accentHex);
        return btn;
    }

    private void StyleSegmentChip(Button btn, bool active, string accentHex)
    {
        var bg = new GradientDrawable();
        bg.SetColor(active ? Color.ParseColor(accentHex) : Color.Transparent);
        bg.SetCornerRadius(Dp(9));
        btn.Background = OperatingSystem.IsAndroidVersionAtLeast(21)
            ? new RippleDrawable(ColorStateList.ValueOf(Color.Argb(65, 255, 255, 255)), bg, null)
            : bg;
        btn.SetTextColor(Color.ParseColor(active ? "#FFFFFF" : TextSecondary));
        btn.SetTypeface(Typeface.SansSerif, active ? TypefaceStyle.Bold : TypefaceStyle.Normal);
    }

    private Button CreateGradientPillButton(string text, string startHex, string endHex, float textSize, int widthDp, int heightDp)
    {
        var btn = new Button(this)
        {
            Text = text,
            TextSize = textSize
        };
        btn.SetTextColor(Color.White);
        btn.SetAllCaps(false);
        var bg = new GradientDrawable(GradientDrawable.Orientation.LeftRight, new[] { Color.ParseColor(startHex).ToArgb(), Color.ParseColor(endHex).ToArgb() });
        bg.SetCornerRadius(Dp(heightDp / 2));
        bg.SetStroke(Dp(1), Color.Argb(55, 255, 255, 255));
        btn.Background = OperatingSystem.IsAndroidVersionAtLeast(21)
            ? new RippleDrawable(ColorStateList.ValueOf(Color.Argb(90, 255, 255, 255)), bg, null)
            : bg;
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
            btn.Elevation = Dp(4);
        btn.LayoutParameters = new LinearLayout.LayoutParams(Dp(widthDp), Dp(heightDp));
        return btn;
    }

    private Button CreateCapsuleChip(string text, bool filled, string colorHex, int widthDp, int heightDp)
    {
        var btn = new Button(this)
        {
            Text = text,
            TextSize = 11.5f
        };
        btn.SetTypeface(Typeface.SansSerif, TypefaceStyle.Normal);
        btn.SetTextColor(Color.White);
        btn.SetAllCaps(false);
        btn.SetPadding(Dp(12), 0, Dp(12), 0);
        btn.SetMinHeight(Dp(heightDp));
        var bg = new GradientDrawable();
        bg.SetColor(filled ? Color.ParseColor(colorHex) : Color.ParseColor(BgControl));
        bg.SetCornerRadius(Dp(heightDp / 2));
        bg.SetStroke(Dp(1), Color.Argb(32, 255, 255, 255));
        btn.Background = OperatingSystem.IsAndroidVersionAtLeast(21)
            ? new RippleDrawable(ColorStateList.ValueOf(Color.Argb(75, 255, 255, 255)), bg, null)
            : bg;
        int w = widthDp > 0 ? Dp(widthDp) : ViewGroup.LayoutParams.WrapContent;
        btn.LayoutParameters = new LinearLayout.LayoutParams(w, Dp(heightDp)) { RightMargin = Dp(6) };
        return btn;
    }

    private TextView CreateSidebarPill(string text, string fgHex)
    {
        var tv = new TextView(this) { Text = text, TextSize = 10.5f };
        tv.SetTextColor(Color.ParseColor(fgHex));
        tv.SetTypeface(Typeface.SansSerif, TypefaceStyle.Normal);
        tv.SetPadding(Dp(10), Dp(5), Dp(10), Dp(5));
        var bg = new GradientDrawable();
        bg.SetColor(Color.ParseColor("#1B1B24"));
        bg.SetCornerRadius(Dp(10));
        bg.SetStroke(Dp(1), Color.Argb(20, 255, 255, 255));
        tv.Background = bg;
        tv.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        return tv;
    }

    private Spinner CreateFrostedSpinner()
    {
        var sp = new Spinner(this);
        var bg = new GradientDrawable();
        bg.SetColor(Color.ParseColor("#22222E"));
        bg.SetCornerRadius(Dp(12));
        bg.SetStroke(Dp(1), Color.Argb(28, 255, 255, 255));
        sp.Background = bg;
        sp.SetPadding(Dp(10), Dp(7), Dp(10), Dp(7));
        sp.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = Dp(2),
            BottomMargin = Dp(10)
        };
        return sp;
    }

    private Switch AddSwitch(LinearLayout parent, string label, bool initial, Action<bool> onChanged)
    {
        var sw = new Switch(this) { Text = label, Checked = initial, TextSize = 12.5f };
        sw.SetTextColor(Color.ParseColor(TextPrimary));
        sw.SetPadding(0, Dp(6), 0, Dp(6));
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
        {
            sw.ThumbTintList = ColorStateList.ValueOf(Color.ParseColor("#F8FAFC"));
            sw.TrackTintList = new ColorStateList(
                new[] { new[] { global::Android.Resource.Attribute.StateChecked }, Array.Empty<int>() },
                new[] { Color.ParseColor(AccentGreen).ToArgb(), Color.ParseColor("#3F3F46").ToArgb() });
        }
        sw.CheckedChange += (_, e) => onChanged(e.IsChecked);
        parent.AddView(sw);
        return sw;
    }

    private void AddHairlineDivider(LinearLayout parent)
    {
        var line = new View(this)
        {
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(1))
            {
                TopMargin = Dp(6),
                BottomMargin = Dp(6)
            }
        };
        line.SetBackgroundColor(Color.Argb(22, 255, 255, 255));
        parent.AddView(line);
    }

    private SeekBar CreateStyledSeekBar(int max, int progress)
    {
        var sb = new SeekBar(this) { Max = max, Progress = progress };
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
        {
            sb.ProgressTintList = ColorStateList.ValueOf(Color.ParseColor(AccentRoseBright));
            sb.ThumbTintList = ColorStateList.ValueOf(Color.White);
        }
        sb.SetPadding(Dp(4), Dp(4), Dp(4), Dp(6));
        return sb;
    }

    private sealed class DarkSpinnerAdapter : ArrayAdapter<string>
    {
        public DarkSpinnerAdapter(Context ctx, IList<string> items)
            : base(ctx, global::Android.Resource.Layout.SimpleSpinnerItem, items) { }

        public override View GetView(int position, View? convertView, ViewGroup parent)
        {
            var v = (TextView)base.GetView(position, convertView, parent);
            v.SetTextColor(Color.ParseColor(TextPrimary));
            v.TextSize = 13f;
            v.SetTypeface(Typeface.SansSerif, TypefaceStyle.Normal);
            return v;
        }

        public override View GetDropDownView(int position, View? convertView, ViewGroup parent)
        {
            var v = (TextView)base.GetDropDownView(position, convertView, parent);
            v.SetBackgroundColor(Color.ParseColor("#1E1E28"));
            v.SetTextColor(Color.ParseColor(TextPrimary));
            v.TextSize = 13f;
            int p = (int)(12 * (Context?.Resources?.DisplayMetrics?.Density ?? 2f));
            v.SetPadding(p, p, p, p);
            return v;
        }
    }

    private TextView AddLabel(LinearLayout parent, string text, string hexColor = TextPrimary, float size = 13f)
    {
        var tv = new TextView(this) { Text = text, TextSize = size };
        tv.SetTextColor(Color.ParseColor(hexColor));
        tv.SetPadding(0, Dp(3), 0, Dp(3));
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
                return $"Memory: {gb:F1} GB";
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
            _storageBadge.Text = hasAll ? "All Files Access: OK" : "All Files: Tap Storage";
            _storageBadge.SetTextColor(Color.ParseColor(hasAll ? AccentGreen : AccentAmber));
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
            _routeSpinner.Adapter = new DarkSpinnerAdapter(this, names);
        }

        if (_consistSpinner != null)
        {
            var names = _consists.Count > 0 ? _consists.Select(IOPath.GetFileNameWithoutExtension).ToList() : new List<string> { "(No consists found)" };
            _consistSpinner.Adapter = new DarkSpinnerAdapter(this, names!);
        }

        RefreshRoutePaths();
        UpdateHeroBanner();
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
            _pathSpinner.Adapter = new DarkSpinnerAdapter(this, names!);
        }
        UpdateHeroBanner();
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
                _statusBanner.Text = "Select a valid content folder in Library & Files containing ROUTES, PATHS, and TRAINS/CONSISTS.";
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
        intent.PutExtra("upscaleMode", _upscaleMode);
        intent.PutExtra("fsrSharpness", _fsrSharpness);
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
