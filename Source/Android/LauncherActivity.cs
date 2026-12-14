using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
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
using Orts.Formats.Msts;
using Orts.Formats.OR;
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
    private const string PrefsName = "OpenRailsLauncherPrefs";
    private const string BackupLauncherPrefsFile = "/storage/emulated/0/OpenRails/launcher_prefs.ini";

    // Light Frosted iPadOS / Apple Glass palette
    private const string BgRoot = "#EEF4FC";
    private const string BgSidebar = "#DCE9F8";
    private const string BgCard = "#EBFFFFFF";
    private const string BgTrack = "#E2E9F2";
    private const string BgControl = "#EDF2F8";
    private const string AccentRose = "#0A84FF";
    private const string AccentRoseBright = "#007AFF";
    private const string AccentBlue = "#0284C7";
    private const string AccentGreen = "#16A34A";
    private const string AccentAmber = "#D97706";
    private const string TextPrimary = "#0F172A";
    private const string TextSecondary = "#475569";
    private const string TextMuted = "#64748B";

    private TextView? _storageBadge;
    private TextView? _routeCountBadge;
    private LinearLayout? _foldersListContainer;
    private Button? _grantStorageBtn;
    private Spinner? _routeSpinner;
    private TextView? _routeDescView;
    private Spinner? _consistSpinner;
    private EditText? _consistSearchInput;
    private EditText? _builderNameInput;
    private EditText? _builderStockSearch;
    private Spinner? _builderStockSpinner;
    private TextView? _builderSummaryView;
    private LinearLayout? _builderItemsContainer;
    private ImageView? _builderPreviewImage;
    private TextView? _builderPreviewTitle;
    private int _selectedPreviewIndex = -1;
    private Spinner? _pathSpinner;
    private Spinner? _activitySpinner;
    private Spinner? _timetableSetSpinner;
    private Spinner? _timetableSpinner;
    private Spinner? _timetableTrainSpinner;
    private Spinner? _daySpinner;
    private Spinner? _ttWeatherFileSpinner;
    private Spinner? _saveSpinner;
    private TextView? _activityBriefingView;
    private TextView? _timetableBriefingView;
    private LinearLayout? _routeSelectCard;
    private LinearLayout? _explorerSubPanel;
    private LinearLayout? _activitySubPanel;
    private LinearLayout? _timetableSubPanel;
    private LinearLayout? _resumeSubPanel;
    private LinearLayout? _envCard;
    private LinearLayout? _timeCol;
    private Spinner? _timeSpinner;
    private Spinner? _seasonSpinner;
    private Spinner? _weatherSpinner;
    private Spinner? _unitsSpinner;
    private Spinner? _pressureUnitsSpinner;
    private TextView? _statusBanner;

    // Hero Now-Playing card texts
    private TextView? _heroTitle;
    private TextView? _heroSubtitle;
    private TextView? _heroKicker;

    private readonly List<Button> _navButtons = new();
    private readonly List<LinearLayout> _tabPanels = new();

    private readonly List<RouteEntry> _routes = new();
    private readonly List<ConsistEntry> _consists = new();
    private readonly List<ConsistEntry> _filteredConsists = new();
    private readonly List<StockEntry> _allStock = new();
    private readonly List<StockEntry> _filteredStock = new();
    private readonly List<BuilderCarItem> _builderCars = new();
    private int _builderTypeFilter = 0; // 0 = All, 1 = Locos, 2 = Wagons
    private readonly List<string> _paths = new();
    private readonly List<ActivityEntry> _activities = new();
    private readonly List<TimetableSetEntry> _timetableSets = new();
    private readonly List<TimetableFileLite> _timetables = new();
    private readonly List<TimetableFileLite.TrainInformation> _timetableTrains = new();
    private readonly List<string> _ttWeatherFiles = new();
    private readonly List<SaveEntry> _saves = new();

    private int _driveMode = 0; // 0 = Explorer, 1 = Activity, 2 = Resume Save, 3 = Explore+ AI, 4 = Timetable
    private int _dayIdx = 0;
    private string _lastRouteDir = string.Empty;
    private string _lastPathFile = string.Empty;
    private string _lastConsistFile = string.Empty;

    // Persisted settings
    private int _viewingDistance = 2000;
    private int _viewingFov = 45;
    private int _dayAmbientLight = 20;
    private bool _shadowsEnabled = false;
    private bool _shadowAllShapes = false;
    private int _shadowResolution = 1024;
    private bool _distantMountains = false;
    private bool _particlesEnabled = false;
    private int _worldObjectDensity = 85;
    private bool _wireEnabled = true;
    private bool _doubleWire = false;
    private bool _useMstsEnv = false;
    private bool _signalLightGlow = false;
    private bool _lodViewingExtension = true;
    private float _guiScale = 1.6f;
    private float _overlayScale = 1.0f;
    private int _overlayOpacity = 80;
    private bool _showConfirmations = true;
    private bool _windowGlass = true;
    private int _soundVolume = 100;
    private int _soundDetailLevel = 5;
    private int _extSoundPassThru = 30;
    private bool _advancedAdhesion = true;
    private int _adhesionFactor = 100;
    private bool _adhesionProportional = false;
    private bool _alerter = false;
    private bool _speedControl = true;
    private bool _graduatedRelease = false;
    private bool _breakCouplers = false;
    private bool _curveSpeedDependent = false;
    private bool _tunnelResistance = false;
    private bool _windResistance = false;
    private bool _hotStart = true;
    private bool _electricHotStart = true;
    private bool _noDieselStart = false;
    private int _carVibratingLevel = 0;
    private int _brakeChargingRate = 21;
    private int _pressureUnitIdx = 0;
    private bool _autoSaveActive = false;
    private bool _suppressShapeWarnings = true;
    private bool _dataLogger = false;
    private bool _simpleControls = false;
    private float _renderScale = 0.75f;
    private int _upscaleMode = 2;
    private float _fsrSharpness = 0.75f;
    private int _maxAnisotropy = 2;
    private float _mipBias = 0.0f;
    private int _msaaLevel = 2; // 0=None, 1=2x, 2=4x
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
    
    // New mobile GPU optimization parameters
    private int _shadowMapCount = 2;
    private int _shadowMapDistance = 1500;
    private int _shadowMapResolution = 1024;
    private int _particleLimit = 60;
    private bool _aggressiveTrainCulling = false;
    private int _trainCullDistance = 75;  // meters - cull couplers/anim beyond this
    private int _maxDrawCallsPerFrame = 2000;
    private bool _disableWaterReflections = false;
    private bool _simplifyShaderVariants = false;
    private int _maxDynamicLights = 4;
    
    // Track optimization parameters
    private int _maxTrackLODs = 0; // 0 = unlimited
    private bool _tightTrackCulling = true;
    
    private string _graphicsProfile = "Medium";
    private bool _applyingProfile = false;
    private TextView? _profileBadge;
    private int _timeIdx = 1;
    private int _seasonIdx = 1;
    private int _weatherIdx = 0;
    private int _unitsIdx = 0;

    private static readonly string[] DayLabels = { "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday" };
    private static readonly string[] TimeValues = { "06:30", "12:00", "18:30", "22:00" };
    private static readonly string[] TimeLabels = { "06:30 Dawn", "12:00 Noon", "18:30 Sunset", "22:00 Night" };
    private static readonly string[] SeasonLabels = { "Spring", "Summer", "Autumn", "Winter" };
    private static readonly string[] WeatherLabels = { "Clear", "Snow", "Rain" };
    private static readonly string[] UnitsValues = { "Player", "Metric", "US", "UK" };
    private static readonly string[] PressureUnitsValues = { "Automatic", "bar", "PSI", "inHg", "kgf/cm²" };

    private record RouteEntry(string Name, string RouteDir, string Description);
    private record ConsistEntry(string DisplayName, string FilePath);
    private sealed class StockEntry
    {
        public string DisplayName { get; init; } = "";
        public string BaseName { get; init; } = "";
        public string FolderName { get; init; } = "";
        public string RootDir { get; init; } = "";
        public string ShapeFilePath { get; init; } = "";  // Path to .s file for preview
        public bool IsEngine { get; init; }
    }
    private sealed class BuilderCarItem
    {
        public string DisplayName { get; init; } = "";
        public string BaseName { get; init; } = "";
        public string FolderName { get; init; } = "";
        public string RootDir { get; init; } = "";
        public string ShapeFilePath { get; init; } = "";  // Path to .s file for preview
        public bool IsEngine { get; init; }
        public bool Flip { get; set; }
    }
    private record ActivityEntry(string Name, string ActFile, string Briefing);
    private record TimetableSetEntry(string Description, string FilePath, List<TimetableFileLite> Timetables);
    private record SaveEntry(string Label, string SaveFile);

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        Window?.SetStatusBarColor(Color.ParseColor("#EBF4FF"));
        Window?.SetNavigationBarColor(Color.ParseColor("#EEF4FC"));
        LoadPrefs();
        BuildUi();
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            try
            {
                Window?.InsetsController?.SetSystemBarsAppearance(
                    (int)WindowInsetsControllerAppearance.LightStatusBars,
                    (int)WindowInsetsControllerAppearance.LightStatusBars);
            }
            catch { }
        }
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
        ScanSaves();
        UpdateHeroBanner();
        try
        {
            const string logPath = "/storage/emulated/0/OpenRails/android_debug.log";
            if (File.Exists(logPath) && _statusBanner != null)
            {
                var errLine = File.ReadLines(logPath).LastOrDefault(l => l.StartsWith("Error:", StringComparison.Ordinal));
                if (!string.IsNullOrEmpty(errLine))
                {
                    _statusBanner.Text = "Last run error: " + errLine;
                    _statusBanner.SetTextColor(Color.ParseColor("#DC2626"));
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
        if (!p.Contains("graphicsProfile") && AndroidStorageHelper.HasAllFilesAccess() && File.Exists(BackupLauncherPrefsFile))
            RestorePrefsFromBackup(p);
        _viewingDistance = p.GetInt("viewingDistance", 2000);
        _viewingFov = p.GetInt("viewingFov", 45);
        _dayAmbientLight = p.GetInt("dayAmbientLight", 20);
        _shadowsEnabled = p.GetBoolean("shadows", false);
        _shadowAllShapes = p.GetBoolean("shadowAllShapes", false);
        _shadowResolution = p.GetInt("shadowResolution", 1024);
        _distantMountains = p.GetBoolean("distantMountains", false);
        _particlesEnabled = p.GetBoolean("particles", false);
        _worldObjectDensity = p.GetInt("worldObjectDensity", 85);
        _wireEnabled = p.GetBoolean("wireEnabled", true);
        _doubleWire = p.GetBoolean("doubleWire", false);
        _useMstsEnv = p.GetBoolean("useMstsEnv", false);
        _signalLightGlow = p.GetBoolean("signalLightGlow", false);
        _lodViewingExtension = p.GetBoolean("lodViewingExtension", true);
        _guiScale = p.GetFloat("guiScale", 1.6f);
        _overlayScale = p.GetFloat("overlayScale", 1.0f);
        _overlayOpacity = p.GetInt("overlayOpacity", 80);
        _showConfirmations = p.GetBoolean("showConfirmations", true);
        _windowGlass = p.GetBoolean("windowGlass", true);
        _soundVolume = p.GetInt("soundVolume", 100);
        _soundDetailLevel = p.GetInt("soundDetailLevel", 5);
        _extSoundPassThru = p.GetInt("extSoundPassThru", 30);
        _advancedAdhesion = p.GetBoolean("advancedAdhesion", true);
        _adhesionFactor = p.GetInt("adhesionFactor", 100);
        _adhesionProportional = p.GetBoolean("adhesionProportional", false);
        _alerter = p.GetBoolean("alerter", false);
        _speedControl = p.GetBoolean("speedControl", true);
        _graduatedRelease = p.GetBoolean("graduatedRelease", false);
        _breakCouplers = p.GetBoolean("breakCouplers", false);
        _curveSpeedDependent = p.GetBoolean("curveSpeedDependent", false);
        _tunnelResistance = p.GetBoolean("tunnelResistance", false);
        _windResistance = p.GetBoolean("windResistance", false);
        _hotStart = p.GetBoolean("hotStart", true);
        _electricHotStart = p.GetBoolean("electricHotStart", true);
        _noDieselStart = p.GetBoolean("noDieselStart", false);
        _carVibratingLevel = p.GetInt("carVibratingLevel", 0);
        _brakeChargingRate = p.GetInt("brakeChargingRate", 21);
        _pressureUnitIdx = p.GetInt("pressureUnitIdx", 0);
        _autoSaveActive = p.GetBoolean("autoSaveActive", false);
        _suppressShapeWarnings = p.GetBoolean("suppressShapeWarnings", true);
        _dataLogger = p.GetBoolean("dataLogger", false);
        _simpleControls = p.GetBoolean("simpleControls", false);
        _driveMode = p.GetInt("driveMode", 0);
        _dayIdx = p.GetInt("dayIdx", 0);
        _lastRouteDir = p.GetString("lastRouteDir", string.Empty) ?? string.Empty;
        _lastPathFile = p.GetString("lastPathFile", string.Empty) ?? string.Empty;
        _lastConsistFile = p.GetString("lastConsistFile", string.Empty) ?? string.Empty;
        _renderScale = p.GetFloat("renderScale", 0.75f);
        _upscaleMode = p.GetInt("upscaleMode", 2);
        _fsrSharpness = p.GetFloat("fsrSharpness", 0.75f);
        _maxAnisotropy = p.GetInt("maxAnisotropy", 2);
        _mipBias = p.GetFloat("mipBias", 0.0f);
        _msaaLevel = p.GetInt("msaaLevel", 2);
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
        
        // New mobile GPU optimization parameters
        _shadowMapCount = p.GetInt("shadowMapCount", 2);
        _shadowMapDistance = p.GetInt("shadowMapDistance", 1500);
        _shadowMapResolution = p.GetInt("shadowMapResolution", 1024);
        _particleLimit = p.GetInt("particleLimit", 60);
        _aggressiveTrainCulling = p.GetBoolean("aggressiveTrainCulling", false);
        _maxDrawCallsPerFrame = p.GetInt("maxDrawCallsPerFrame", 2000);
        _disableWaterReflections = p.GetBoolean("disableWaterReflections", false);
        _simplifyShaderVariants = p.GetBoolean("simplifyShaderVariants", false);
        _maxDynamicLights = p.GetInt("maxDynamicLights", 4);
        
        // Track optimization parameters
        _maxTrackLODs = p.GetInt("maxTrackLODs", 0); // 0 = unlimited
        _tightTrackCulling = p.GetBoolean("tightTrackCulling", true);
        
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
        e.PutInt("viewingFov", _viewingFov);
        e.PutInt("dayAmbientLight", _dayAmbientLight);
        e.PutBoolean("shadows", _shadowsEnabled);
        e.PutBoolean("shadowAllShapes", _shadowAllShapes);
        e.PutInt("shadowResolution", _shadowResolution);
        e.PutBoolean("distantMountains", _distantMountains);
        e.PutBoolean("particles", _particlesEnabled);
        e.PutInt("worldObjectDensity", _worldObjectDensity);
        e.PutBoolean("wireEnabled", _wireEnabled);
        e.PutBoolean("doubleWire", _doubleWire);
        e.PutBoolean("useMstsEnv", _useMstsEnv);
        e.PutBoolean("signalLightGlow", _signalLightGlow);
        e.PutBoolean("lodViewingExtension", _lodViewingExtension);
        e.PutFloat("guiScale", _guiScale);
        e.PutFloat("overlayScale", _overlayScale);
        e.PutInt("overlayOpacity", _overlayOpacity);
        e.PutBoolean("showConfirmations", _showConfirmations);
        e.PutBoolean("windowGlass", _windowGlass);
        e.PutInt("soundVolume", _soundVolume);
        e.PutInt("soundDetailLevel", _soundDetailLevel);
        e.PutInt("extSoundPassThru", _extSoundPassThru);
        e.PutBoolean("advancedAdhesion", _advancedAdhesion);
        e.PutInt("adhesionFactor", _adhesionFactor);
        e.PutBoolean("adhesionProportional", _adhesionProportional);
        e.PutBoolean("alerter", _alerter);
        e.PutBoolean("speedControl", _speedControl);
        e.PutBoolean("graduatedRelease", _graduatedRelease);
        e.PutBoolean("breakCouplers", _breakCouplers);
        e.PutBoolean("curveSpeedDependent", _curveSpeedDependent);
        e.PutBoolean("tunnelResistance", _tunnelResistance);
        e.PutBoolean("windResistance", _windResistance);
        e.PutBoolean("hotStart", _hotStart);
        e.PutBoolean("electricHotStart", _electricHotStart);
        e.PutBoolean("noDieselStart", _noDieselStart);
        e.PutInt("carVibratingLevel", _carVibratingLevel);
        e.PutInt("brakeChargingRate", _brakeChargingRate);
        e.PutInt("pressureUnitIdx", _pressureUnitIdx);
        e.PutBoolean("autoSaveActive", _autoSaveActive);
        e.PutBoolean("suppressShapeWarnings", _suppressShapeWarnings);
        e.PutBoolean("dataLogger", _dataLogger);
        e.PutBoolean("simpleControls", _simpleControls);
        e.PutInt("driveMode", _driveMode);
        e.PutInt("dayIdx", _dayIdx);
        int rIdx = _routeSpinner?.SelectedItemPosition ?? -1;
        if (rIdx >= 0 && rIdx < _routes.Count) e.PutString("lastRouteDir", _routes[rIdx].RouteDir);
        int pIdx = _pathSpinner?.SelectedItemPosition ?? -1;
        if (pIdx >= 0 && pIdx < _paths.Count) e.PutString("lastPathFile", _paths[pIdx]);
        int cIdx = _consistSpinner?.SelectedItemPosition ?? -1;
        if (cIdx >= 0 && cIdx < _filteredConsists.Count) e.PutString("lastConsistFile", _filteredConsists[cIdx].FilePath);
        e.PutFloat("renderScale", _renderScale);
        e.PutInt("upscaleMode", _upscaleMode);
        e.PutFloat("fsrSharpness", _fsrSharpness);
        e.PutInt("maxAnisotropy", _maxAnisotropy);
        e.PutFloat("mipBias", _mipBias);
        e.PutInt("msaaLevel", _msaaLevel);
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
        
        // New mobile GPU optimization parameters
        e.PutInt("shadowMapCount", _shadowMapCount);
        e.PutInt("shadowMapDistance", _shadowMapDistance);
        e.PutInt("shadowMapResolution", _shadowMapResolution);
        e.PutInt("particleLimit", _particleLimit);
        e.PutBoolean("aggressiveTrainCulling", _aggressiveTrainCulling);
        e.PutInt("maxDrawCallsPerFrame", _maxDrawCallsPerFrame);
        e.PutBoolean("disableWaterReflections", _disableWaterReflections);
        e.PutBoolean("simplifyShaderVariants", _simplifyShaderVariants);
        e.PutInt("maxDynamicLights", _maxDynamicLights);
        
        // Track optimization parameters
        e.PutInt("maxTrackLODs", _maxTrackLODs);
        e.PutBoolean("tightTrackCulling", _tightTrackCulling);
        
        e.PutString("graphicsProfile", _graphicsProfile);
        e.PutInt("timeIdx", _timeIdx);
        e.PutInt("seasonIdx", _seasonIdx);
        e.PutInt("weatherIdx", _weatherIdx);
        e.PutInt("unitsIdx", _unitsIdx);
        e.Apply();
        BackupPrefsToExternal();
    }

    private void BackupPrefsToExternal()
    {
        if (!AndroidStorageHelper.HasAllFilesAccess()) return;
        try
        {
            var all = GetSharedPreferences(PrefsName, FileCreationMode.Private)?.All;
            if (all == null || all.Count == 0) return;
            Directory.CreateDirectory("/storage/emulated/0/OpenRails");
            var lines = new List<string>(all.Count);
            foreach (var kv in all)
            {
                if (kv.Value is bool b) lines.Add($"b:{kv.Key}={(b ? "1" : "0")}");
                else if (kv.Value is Java.Lang.Boolean jb) lines.Add($"b:{kv.Key}={(jb.BooleanValue() ? "1" : "0")}");
                else if (kv.Value is int i) lines.Add($"i:{kv.Key}={i.ToString(CultureInfo.InvariantCulture)}");
                else if (kv.Value is Java.Lang.Integer ji) lines.Add($"i:{kv.Key}={ji.IntValue().ToString(CultureInfo.InvariantCulture)}");
                else if (kv.Value is float f) lines.Add($"f:{kv.Key}={f.ToString(CultureInfo.InvariantCulture)}");
                else if (kv.Value is Java.Lang.Float jf) lines.Add($"f:{kv.Key}={jf.FloatValue().ToString(CultureInfo.InvariantCulture)}");
                else if (kv.Value is string s) lines.Add($"s:{kv.Key}={Uri.EscapeDataString(s)}");
            }
            File.WriteAllLines(BackupLauncherPrefsFile, lines);
        }
        catch { }
    }

    private static void RestorePrefsFromBackup(ISharedPreferences prefs)
    {
        try
        {
            var ed = prefs.Edit();
            if (ed == null) return;
            foreach (var raw in File.ReadAllLines(BackupLauncherPrefsFile))
            {
                int eq = raw.IndexOf('=');
                if (raw.Length < 4 || raw[1] != ':' || eq <= 2) continue;
                char kind = raw[0];
                string key = raw.Substring(2, eq - 2);
                string val = raw.Substring(eq + 1);
                if (kind == 'b') ed.PutBoolean(key, val == "1");
                else if (kind == 'i' && int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int iv)) ed.PutInt(key, iv);
                else if (kind == 'f' && float.TryParse(val, NumberStyles.Float, CultureInfo.InvariantCulture, out float fv)) ed.PutFloat(key, fv);
                else if (kind == 's') ed.PutString(key, Uri.UnescapeDataString(val));
            }
            ed.Commit();
        }
        catch { }
    }

    private void BuildUi()
    {
        var root = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var meshBg = new GradientDrawable(
            GradientDrawable.Orientation.TlBr,
            new[]
            {
                Color.ParseColor("#E4F1FE").ToArgb(),
                Color.ParseColor("#F3F7FC").ToArgb(),
                Color.ParseColor("#F4EEFF").ToArgb(),
                Color.ParseColor("#FFF4EB").ToArgb()
            });
        root.Background = meshBg;

        // 1. Left Frosted Light iPadOS Sidebar Rail
        var rail = new LinearLayout(this) { Orientation = Orientation.Vertical };
        rail.SetBackgroundColor(Color.Argb(205, 245, 249, 255));
        rail.SetPadding(Dp(12), Dp(14), Dp(12), Dp(12));
        rail.LayoutParameters = new LinearLayout.LayoutParams(Dp(196), ViewGroup.LayoutParams.MatchParent);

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
        var logoBg = new GradientDrawable(GradientDrawable.Orientation.TlBr, new[] { Color.ParseColor("#38BDF8").ToArgb(), Color.ParseColor("#0284C7").ToArgb() });
        logoBg.SetCornerRadius(Dp(10));
        logoTile.Background = logoBg;
        logoTile.LayoutParameters = new LinearLayout.LayoutParams(Dp(34), Dp(34)) { RightMargin = Dp(10) };
        brandRow.AddView(logoTile);

        var brandTextCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var brandTitle = new TextView(this) { Text = "OPEN RAILS", TextSize = 16.5f };
        brandTitle.SetTextColor(Color.ParseColor(TextPrimary));
        brandTitle.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        brandTextCol.AddView(brandTitle);

        var brandSub = new TextView(this) { Text = "ARM64 • GLES3", TextSize = 10.5f };
        brandSub.SetTextColor(Color.ParseColor("#0284C7"));
        brandSub.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        brandTextCol.AddView(brandSub);
        brandRow.AddView(brandTextCol);
        rail.AddView(brandRow);

        AddNavTab(rail, "▶   Listen & Drive", 0);
        AddNavTab(rail, "✦   Graphics & HUD", 1);
        AddNavTab(rail, "◉   Sim & Audio", 2);
        AddNavTab(rail, "▤   Library & Files", 3);
        AddNavTab(rail, "⊞   Consist Builder", 4);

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
        divider.SetBackgroundColor(Color.Argb(32, 15, 23, 42));
        root.AddView(divider);

        // 2. Right Main Stage
        var contentHost = new LinearLayout(this) { Orientation = Orientation.Vertical };
        contentHost.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f);
        contentHost.SetPadding(Dp(18), Dp(12), Dp(18), Dp(12));

        _statusBanner = new TextView(this)
        {
            Text = "Ready — choose your route, path, and consist.",
            TextSize = 13.5f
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

        // Light Frosted Sky Hero Card
        var heroCard = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var heroBg = new GradientDrawable(GradientDrawable.Orientation.TlBr, new[] { Color.ParseColor("#E6F4FF").ToArgb(), Color.ParseColor("#F3EEFF").ToArgb() });
        heroBg.SetCornerRadius(Dp(20));
        heroBg.SetStroke(Dp(1), Color.Argb(220, 255, 255, 255));
        heroCard.Background = heroBg;
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
            heroCard.Elevation = Dp(3);
        heroCard.SetPadding(Dp(18), Dp(16), Dp(18), Dp(16));
        heroCard.SetGravity(GravityFlags.CenterVertical);
        heroCard.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = Dp(12)
        };

        var heroLeft = new LinearLayout(this) { Orientation = Orientation.Vertical };
        heroLeft.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(14) };

        _heroKicker = new TextView(this) { Text = "READY TO DRIVE", TextSize = 11.5f };
        _heroKicker.SetTextColor(Color.ParseColor("#0284C7"));
        _heroKicker.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        heroLeft.AddView(_heroKicker);

        _heroTitle = new TextView(this) { Text = "Select a Route", TextSize = 22f };
        _heroTitle.SetTextColor(Color.ParseColor(TextPrimary));
        _heroTitle.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        _heroTitle.SetPadding(0, Dp(2), 0, Dp(3));
        heroLeft.AddView(_heroTitle);

        _heroSubtitle = new TextView(this) { Text = "Configure consist & path below", TextSize = 13.5f };
        _heroSubtitle.SetTextColor(Color.ParseColor(TextSecondary));
        heroLeft.AddView(_heroSubtitle);
        heroCard.AddView(heroLeft);

        var heroRight = new LinearLayout(this) { Orientation = Orientation.Vertical };
        heroRight.SetGravity(GravityFlags.Right);
        var driveBtn = CreateGradientPillButton("▶  Start Sim", "#38BDF8", "#0284C7", 15.5f, 158, 48);
        driveBtn.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        driveBtn.Click += (_, _) => LaunchOpenRails();
        heroRight.AddView(driveBtn);

        var testBtn = CreateCapsuleChip("60 FPS Test", false, AccentBlue, 152, 32);
        ((LinearLayout.LayoutParams)testBtn.LayoutParameters!).TopMargin = Dp(6);
        testBtn.Click += (_, _) => LaunchBlankTest();
        heroRight.AddView(testBtn);
        heroCard.AddView(heroRight);
        drivePanel.AddView(heroCard);

        // Drive Mode + Route / Activity / Resume Card
        var routeCard = CreateGlassCard(drivePanel, "DRIVE MODE & CONTENT");

        var modeScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        var modeTrack = CreateSegmentedTrack();
        var modeGroup = new List<(Button Btn, int Val)>();
        void RefreshDriveModeUi()
        {
            foreach (var (b, v) in modeGroup)
                StyleSegmentChip(b, _driveMode == v, AccentRose);
            bool explorerOrPlus = _driveMode == 0 || _driveMode == 3;
            bool needsEnv = explorerOrPlus || _driveMode == 4;
            if (_routeSelectCard != null) _routeSelectCard.Visibility = _driveMode == 2 ? ViewStates.Gone : ViewStates.Visible;
            if (_explorerSubPanel != null) _explorerSubPanel.Visibility = explorerOrPlus ? ViewStates.Visible : ViewStates.Gone;
            if (_activitySubPanel != null) _activitySubPanel.Visibility = _driveMode == 1 ? ViewStates.Visible : ViewStates.Gone;
            if (_timetableSubPanel != null) _timetableSubPanel.Visibility = _driveMode == 4 ? ViewStates.Visible : ViewStates.Gone;
            if (_resumeSubPanel != null) _resumeSubPanel.Visibility = _driveMode == 2 ? ViewStates.Visible : ViewStates.Gone;
            if (_envCard != null) _envCard.Visibility = needsEnv ? ViewStates.Visible : ViewStates.Gone;
            if (_timeCol != null) _timeCol.Visibility = explorerOrPlus ? ViewStates.Visible : ViewStates.Gone;
            UpdateHeroBanner();
        }
        foreach (var (lbl, m) in new[] { ("Explorer", 0), ("Explore+ AI", 3), ("Activity", 1), ("Timetable", 4), ("Resume", 2) })
        {
            var chip = CreateSegmentChip(lbl, AccentRose);
            modeGroup.Add((chip, m));
            chip.Click += (_, _) =>
            {
                _driveMode = m;
                RefreshDriveModeUi();
            };
            modeTrack.AddView(chip);
        }
        modeScroll.AddView(modeTrack);
        routeCard.AddView(modeScroll);

        _routeSelectCard = new LinearLayout(this) { Orientation = Orientation.Vertical };
        AddLabel(_routeSelectCard, "Route", TextSecondary, 11.5f);
        _routeSpinner = CreateFrostedSpinner();
        _routeSpinner.ItemSelected += (_, _) => { RefreshRoutePaths(); UpdateHeroBanner(); };
        _routeSelectCard.AddView(_routeSpinner);
        _routeDescView = AddLabel(_routeSelectCard, string.Empty, TextMuted, 11f);
        _routeDescView.Visibility = ViewStates.Gone;
        routeCard.AddView(_routeSelectCard);

        _explorerSubPanel = new LinearLayout(this) { Orientation = Orientation.Vertical };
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
        _consistSearchInput = new EditText(this)
        {
            Hint = "Filter consists (e.g. BNSF, Dash9)...",
            TextSize = 12f
        };
        _consistSearchInput.SetSingleLine(true);
        _consistSearchInput.SetTextColor(Color.ParseColor(TextPrimary));
        _consistSearchInput.SetHintTextColor(Color.ParseColor(TextMuted));
        var searchBg = new GradientDrawable();
        searchBg.SetColor(Color.ParseColor("#F8FAFC"));
        searchBg.SetCornerRadius(Dp(10));
        searchBg.SetStroke(Dp(1), Color.ParseColor("#CBD5E1"));
        _consistSearchInput.Background = searchBg;
        _consistSearchInput.SetPadding(Dp(10), Dp(5), Dp(10), Dp(5));
        _consistSearchInput.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(4) };
        _consistSearchInput.TextChanged += (_, _) => ApplyConsistFilter();
        conCol.AddView(_consistSearchInput);
        _consistSpinner = CreateFrostedSpinner();
        _consistSpinner.ItemSelected += (_, _) => UpdateHeroBanner();
        conCol.AddView(_consistSpinner);
        pathConsistRow.AddView(conCol);
        _explorerSubPanel.AddView(pathConsistRow);
        routeCard.AddView(_explorerSubPanel);

        _activitySubPanel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        AddLabel(_activitySubPanel, "Activity (.act) — AI Traffic & Schedule", TextSecondary, 11.5f);
        _activitySpinner = CreateFrostedSpinner();
        _activitySpinner.ItemSelected += (_, _) => UpdateActivityBriefing();
        _activitySubPanel.AddView(_activitySpinner);
        _activityBriefingView = AddLabel(_activitySubPanel, "Select an activity to view briefing.", TextMuted, 11.5f);
        routeCard.AddView(_activitySubPanel);

        _timetableSubPanel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var ttTopRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        ttTopRow.WeightSum = 2f;
        var ttSetCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        ttSetCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(8) };
        AddLabel(ttSetCol, "Timetable Set (.timetable_or)", TextSecondary, 11.5f);
        _timetableSetSpinner = CreateFrostedSpinner();
        _timetableSetSpinner.ItemSelected += (_, _) => RefreshTimetables();
        ttSetCol.AddView(_timetableSetSpinner);
        ttTopRow.AddView(ttSetCol);

        var ttCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        ttCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = Dp(8) };
        AddLabel(ttCol, "Timetable Sheet", TextSecondary, 11.5f);
        _timetableSpinner = CreateFrostedSpinner();
        _timetableSpinner.ItemSelected += (_, _) => RefreshTimetableTrains();
        ttCol.AddView(_timetableSpinner);
        ttTopRow.AddView(ttCol);
        _timetableSubPanel.AddView(ttTopRow);

        var ttBotRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        ttBotRow.WeightSum = 2f;
        var ttTrCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        ttTrCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(8) };
        AddLabel(ttTrCol, "Player Train Service", TextSecondary, 11.5f);
        _timetableTrainSpinner = CreateFrostedSpinner();
        _timetableTrainSpinner.ItemSelected += (_, _) => UpdateTimetableBriefing();
        ttTrCol.AddView(_timetableTrainSpinner);
        ttBotRow.AddView(ttTrCol);

        var ttDayCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        ttDayCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = Dp(8) };
        AddLabel(ttDayCol, "Day of Week", TextSecondary, 11.5f);
        _daySpinner = CreateFrostedSpinner();
        _daySpinner.Adapter = new DarkSpinnerAdapter(this, DayLabels);
        _daySpinner.SetSelection(Math.Clamp(_dayIdx, 0, DayLabels.Length - 1));
        _daySpinner.ItemSelected += (_, e) => { _dayIdx = e.Position; UpdateHeroBanner(); };
        ttDayCol.AddView(_daySpinner);
        ttBotRow.AddView(ttDayCol);
        _timetableSubPanel.AddView(ttBotRow);

        AddLabel(_timetableSubPanel, "Timetable Weather File (.weather-or)", TextSecondary, 11.5f);
        _ttWeatherFileSpinner = CreateFrostedSpinner();
        _timetableSubPanel.AddView(_ttWeatherFileSpinner);
        _timetableBriefingView = AddLabel(_timetableSubPanel, "Select a timetable train to view schedule & consist.", TextMuted, 11.5f);
        routeCard.AddView(_timetableSubPanel);

        _resumeSubPanel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        AddLabel(_resumeSubPanel, "Saved Games (.save) — Press SAVE F2 in-game to create", TextSecondary, 11.5f);
        _saveSpinner = CreateFrostedSpinner();
        _saveSpinner.ItemSelected += (_, _) => UpdateHeroBanner();
        _resumeSubPanel.AddView(_saveSpinner);
        var saveBtnRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var delSaveBtn = CreateCapsuleChip("Delete Selected Save", false, AccentRose, 0, 32);
        delSaveBtn.Click += (_, _) => DeleteSelectedSave();
        saveBtnRow.AddView(delSaveBtn);
        var refSaveBtn = CreateCapsuleChip("Refresh Saves", false, AccentBlue, 0, 32);
        refSaveBtn.Click += (_, _) => { ScanSaves(); UpdateHeroBanner(); };
        saveBtnRow.AddView(refSaveBtn);
        _resumeSubPanel.AddView(saveBtnRow);
        routeCard.AddView(_resumeSubPanel);

        // Environment Card (Explorer mode)
        _envCard = CreateGlassCard(drivePanel, "ENVIRONMENT");
        var envRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        envRow.WeightSum = 3f;

        _timeCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _timeCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(6) };
        AddLabel(_timeCol, "Time of Day", TextSecondary, 11.5f);
        _timeSpinner = CreateFrostedSpinner();
        _timeSpinner.Adapter = new DarkSpinnerAdapter(this, TimeLabels);
        _timeSpinner.SetSelection(Math.Clamp(_timeIdx, 0, TimeLabels.Length - 1));
        _timeSpinner.ItemSelected += (_, e) => { _timeIdx = e.Position; UpdateHeroBanner(); };
        _timeCol.AddView(_timeSpinner);
        envRow.AddView(_timeCol);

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

        _envCard.AddView(envRow);
        panelStack.AddView(drivePanel);
        RefreshDriveModeUi();

        // ---------------- TAB 1: GRAPHICS & HUD ----------------
        var gfxPanel = CreateTabPanel();

        // Profile Card with Highlighted Segmented Bar
        var renderCard = CreateGlassCard(gfxPanel, "GRAPHICS PROFILE & PERFORMANCE");
        _profileBadge = AddLabel(renderCard, $"Profile: {_graphicsProfile}  (adjust any control below for Custom)", AccentRoseBright, 14f);

        var profileGroup = new List<(Button Btn, string Key)>();
        var profileTrack = CreateSegmentedTrack();
        void RefreshProfileChips()
        {
            foreach (var (b, k) in profileGroup)
                StyleSegmentChip(b, string.Equals(_graphicsProfile, k, StringComparison.OrdinalIgnoreCase), AccentRose);
        }
        var btnUltra = CreateSegmentChip("Ultra", AccentRose);
        var btnHigh = CreateSegmentChip("High", AccentRose);
        var btnMed = CreateSegmentChip("Medium (Rec)", AccentRose);
        var btnLow = CreateSegmentChip("Low-End", AccentRose);
        profileGroup.Add((btnUltra, "Ultra"));
        profileGroup.Add((btnHigh, "High"));
        profileGroup.Add((btnMed, "Medium"));
        profileGroup.Add((btnLow, "Low-End"));
        profileTrack.AddView(btnUltra);
        profileTrack.AddView(btnHigh);
        profileTrack.AddView(btnMed);
        profileTrack.AddView(btnLow);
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

        var fsrSharpLbl = AddLabel(renderCard, $"FSR Sharpness: {(int)Math.Round(_fsrSharpness * 100)}%", TextPrimary, 12.5f);
        var fsrSharpSeek = CreateStyledSeekBar(100, (int)Math.Round(_fsrSharpness * 100));
        fsrSharpSeek.ProgressChanged += (_, e) =>
        {
            _fsrSharpness = e.Progress / 100f;
            fsrSharpLbl.Text = $"FSR Sharpness: {e.Progress}%";
        };
        renderCard.AddView(fsrSharpSeek);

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

        var fovLbl = AddLabel(renderCard, $"Field of View (FOV): {_viewingFov}°  •  Day Ambient Light: {_dayAmbientLight}%", TextPrimary, 12.5f);
        var fovSeek = CreateStyledSeekBar(40, Math.Clamp(_viewingFov - 35, 0, 40));
        fovSeek.ProgressChanged += (_, e) =>
        {
            _viewingFov = 35 + e.Progress;
            fovLbl.Text = $"Field of View (FOV): {_viewingFov}°  •  Day Ambient Light: {_dayAmbientLight}%";
        };
        renderCard.AddView(fovSeek);

        var ambSeek = CreateStyledSeekBar(40, Math.Clamp(_dayAmbientLight, 0, 40));
        ambSeek.ProgressChanged += (_, e) =>
        {
            _dayAmbientLight = e.Progress;
            fovLbl.Text = $"Field of View (FOV): {_viewingFov}°  •  Day Ambient Light: {_dayAmbientLight}%";
        };
        renderCard.AddView(ambSeek);

        var shResLbl = AddLabel(renderCard, $"Shadow Map Resolution: {_shadowResolution}px", TextPrimary, 12.5f);
        var shResTrack = CreateSegmentedTrack();
        var shResGroup = new List<(Button Btn, int Val)>();
        void RefreshShadowResChips()
        {
            foreach (var (b, v) in shResGroup)
                StyleSegmentChip(b, _shadowResolution == v, AccentBlue);
        }
        foreach (var sr in new[] { 512, 1024, 2048 })
        {
            var chip = CreateSegmentChip($"{sr}px", AccentBlue);
            shResGroup.Add((chip, sr));
            chip.Click += (_, _) =>
            {
                _shadowResolution = sr;
                shResLbl.Text = $"Shadow Map Resolution: {_shadowResolution}px";
                RefreshShadowResChips();
            };
            shResTrack.AddView(chip);
        }
        renderCard.AddView(shResTrack);
        RefreshShadowResChips();

        AddHairlineDivider(renderCard);
        var swShadows = AddSwitch(renderCard, "Dynamic Shadows", _shadowsEnabled, v => { _shadowsEnabled = v; if (!_applyingProfile) MarkCustomProfile(RefreshProfileChips); });
        var swShadowAll = AddSwitch(renderCard, "Shadow All Shapes", _shadowAllShapes, v => { _shadowAllShapes = v; if (!_applyingProfile) MarkCustomProfile(RefreshProfileChips); });
        var swDistantMtn = AddSwitch(renderCard, "Distant Mountains", _distantMountains, v => { _distantMountains = v; if (!_applyingProfile) MarkCustomProfile(RefreshProfileChips); });
        var swParticles = AddSwitch(renderCard, "Particles / Smoke / Steam", _particlesEnabled, v => { _particlesEnabled = v; if (!_applyingProfile) MarkCustomProfile(RefreshProfileChips); });
        var swWire = AddSwitch(renderCard, "Overhead Wire (Catenary)", _wireEnabled, v => _wireEnabled = v);
        AddSwitch(renderCard, "Double Overhead Wire", _doubleWire, v => _doubleWire = v);
        AddSwitch(renderCard, "MSTS Environments (Legacy Sky/Water)", _useMstsEnv, v => _useMstsEnv = v);
        AddSwitch(renderCard, "Signal Light Glow", _signalLightGlow, v => _signalLightGlow = v);
        AddSwitch(renderCard, "LOD Viewing Extension (match far clip)", _lodViewingExtension, v => _lodViewingExtension = v);
        var swInstancing = AddSwitch(renderCard, "GPU Instancing (batch identical scenery)", _modelInstancing, v => { _modelInstancing = v; if (!_applyingProfile) MarkCustomProfile(RefreshProfileChips); });
        var swPerfTuner = AddSwitch(renderCard, "Dynamic LOD Tuner (auto-target 30+ FPS)", _performanceTuner, v => { _performanceTuner = v; if (!_applyingProfile) MarkCustomProfile(RefreshProfileChips); });
        var swCullTrain = AddSwitch(renderCard, "Cull Distant Train Details (>75m couplers/anim)", _cullTrainDetails, v => { _cullTrainDetails = v; if (!_applyingProfile) MarkCustomProfile(RefreshProfileChips); });
        AddSwitch(renderCard, "Lock Display to 60 Hz (battery & thermals)", _lock60Hz, v => _lock60Hz = v);
        AddSwitch(renderCard, "Show Live Telemetry Pill (FPS • ms • RAM • Temp)", _showTelemetry, v => _showTelemetry = v);

        void ApplyProfile(string name, float rs, int upscale, int aniso, float mb, int dist, int density, int lod, int texMode, int maxTex, int budgetMb, float forestDens, bool shadows, bool shadowAll, bool distMtn, bool particles, bool instancing, bool tuner, bool cullTrain,
            int shadowCount = 2, int shadowDist = 1500, int shadowRes = 1024, int particleLim = 60, bool aggroTrainCull = false, int drawCalls = 2000, bool simpleWater = false, bool simpleShader = false, int maxLights = 4,
            int maxTrackLods = 0, bool tightTrackCull = true, int msaaLevel = 2)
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
            _msaaLevel = msaaLevel;
            
            // New mobile GPU optimization parameters
            _shadowMapCount = shadowCount;
            _shadowMapDistance = shadowDist;
            _shadowMapResolution = shadowRes;
            _particleLimit = particleLim;
            _aggressiveTrainCulling = aggroTrainCull;
            _maxDrawCallsPerFrame = drawCalls;
            _disableWaterReflections = simpleWater;
            _simplifyShaderVariants = simpleShader;
            _maxDynamicLights = maxLights;
            
            // Track optimization parameters
            _maxTrackLODs = maxTrackLods;
            _tightTrackCulling = tightTrackCull;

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

        // Ultra: No optimizations - maximum quality, desktop-like
        btnUltra.Click += (_, _) => ApplyProfile("Ultra", 1.00f, 0, 16, 0.0f, 5000, 100, 0, 0, 4096, 1024, 1.0f,
            true, true, true, true, true, false, false, 4, 4000, 2048, 100, false, 4000, false, false, 4, 0, true, 2);

        // High: Subtle optimizations - barely visible
        // 0.9 render scale + FSR RCAS only, 8x aniso, slight mip bias, 4500m distance, shadows on but fewer maps
        btnHigh.Click += (_, _) => ApplyProfile("High", 0.90f, 1, 8, 0.2f, 4500, 100, -10, 0, 2048, 1024, 0.9f,
            true, false, true, true, true, false, false, 3, 3000, 1024, 80, false, 3000, false, false, 3, 3, true, 1);

        // Medium: Balanced - some visible optimizations
        // 0.75 render scale + FSR 1.0 Full, 2x aniso, moderate LOD bias, 2000m distance, train culling on
        btnMed.Click += (_, _) => ApplyProfile("Medium", 0.75f, 2, 2, 0.0f, 2000, 85, -35, 0, 2048, 500, 0.75f,
            false, false, false, false, true, false, true, 2, 1500, 1024, 60, false, 2000, false, false, 2, 2, true, 0);

        // Low-End: Aggressive - maximum performance
        // 0.5 render scale + FSR 1.0 Full, 1x aniso (linear), heavy mip bias, 500m distance,
        // no shadows, train culling aggressive, particle limits, reduced texture budget
        btnLow.Click += (_, _) => ApplyProfile("Low-End", 0.50f, 2, 1, 0.5f, 500, 50, -60, 1, 1024, 256, 0.45f,
            false, false, false, false, true, false, true, 1, 500, 512, 40, true, 1000, true, true, 1, 1, true, 0);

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

        var sndDetLbl = AddLabel(audioCard, $"Sound Detail Level: {_soundDetailLevel}  •  Cab Sound Pass-Thru: {_extSoundPassThru}%", TextPrimary, 12.5f);
        var sndDetTrack = CreateSegmentedTrack();
        var sndDetGroup = new List<(Button Btn, int Val)>();
        void RefreshSndDetChips()
        {
            foreach (var (b, v) in sndDetGroup)
                StyleSegmentChip(b, _soundDetailLevel == v, AccentBlue);
        }
        foreach (var (lbl, lv) in new[] { ("Low 1", 1), ("Med 3", 3), ("High 5", 5) })
        {
            var chip = CreateSegmentChip(lbl, AccentBlue);
            sndDetGroup.Add((chip, lv));
            chip.Click += (_, _) =>
            {
                _soundDetailLevel = lv;
                sndDetLbl.Text = $"Sound Detail Level: {_soundDetailLevel}  •  Cab Sound Pass-Thru: {_extSoundPassThru}%";
                RefreshSndDetChips();
            };
            sndDetTrack.AddView(chip);
        }
        audioCard.AddView(sndDetTrack);
        RefreshSndDetChips();

        var passSeek = CreateStyledSeekBar(100, Math.Clamp(_extSoundPassThru, 0, 100));
        passSeek.ProgressChanged += (_, e) =>
        {
            _extSoundPassThru = e.Progress;
            sndDetLbl.Text = $"Sound Detail Level: {_soundDetailLevel}  •  Cab Sound Pass-Thru: {_extSoundPassThru}%";
        };
        audioCard.AddView(passSeek);

        var physCard = CreateGlassCard(simPanel, "PHYSICS, BRAKES & ADHESION");
        AddSwitch(physCard, "Advanced Adhesion Model (Wheel Slip)", _advancedAdhesion, v => _advancedAdhesion = v);
        AddSwitch(physCard, "Weather Affects Rail Adhesion (Rain/Snow)", _adhesionProportional, v => _adhesionProportional = v);
        var adhLbl = AddLabel(physCard, $"Adhesion Factor: {_adhesionFactor}%", TextPrimary, 12.5f);
        var adhSeek = CreateStyledSeekBar(100, Math.Clamp(_adhesionFactor - 50, 0, 100));
        adhSeek.ProgressChanged += (_, e) =>
        {
            _adhesionFactor = 50 + e.Progress;
            adhLbl.Text = $"Adhesion Factor: {_adhesionFactor}%";
        };
        physCard.AddView(adhSeek);

        AddSwitch(physCard, "Graduated Release Air Brakes", _graduatedRelease, v => _graduatedRelease = v);
        AddSwitch(physCard, "Overspeed Emergency Control", _speedControl, v => _speedControl = v);
        AddSwitch(physCard, "Cab Vigilance / Alerter", _alerter, v => _alerter = v);
        AddSwitch(physCard, "Break Couplers on Excess Force", _breakCouplers, v => _breakCouplers = v);
        AddSwitch(physCard, "Curve Speed Dependent Resistance", _curveSpeedDependent, v => _curveSpeedDependent = v);
        AddSwitch(physCard, "Tunnel Air Resistance", _tunnelResistance, v => _tunnelResistance = v);
        AddSwitch(physCard, "Wind Resistance", _windResistance, v => _windResistance = v);
        AddSwitch(physCard, "Simple Control Physics", _simpleControls, v => _simpleControls = v);

        AddHairlineDivider(physCard);
        AddSwitch(physCard, "Steam Locomotives Hot-Start", _hotStart, v => _hotStart = v);
        AddSwitch(physCard, "Electric Locomotives Hot-Start (Panto Up)", _electricHotStart, v => _electricHotStart = v);
        AddSwitch(physCard, "Require Manual Diesel Engine Start", _noDieselStart, v => _noDieselStart = v);

        AddLabel(physCard, "Brake Pipe Charging Rate (PSI/min)", TextSecondary, 11.5f);
        var bpTrack = CreateSegmentedTrack();
        var bpGroup = new List<(Button Btn, int Val)>();
        void RefreshBpChips()
        {
            foreach (var (b, v) in bpGroup)
                StyleSegmentChip(b, _brakeChargingRate == v, AccentBlue);
        }
        foreach (var (lbl, r) in new[] { ("21 Std", 21), ("42 Fast", 42), ("1000 Max", 1000) })
        {
            var chip = CreateSegmentChip(lbl, AccentBlue);
            bpGroup.Add((chip, r));
            chip.Click += (_, _) =>
            {
                _brakeChargingRate = r;
                RefreshBpChips();
            };
            bpTrack.AddView(chip);
        }
        physCard.AddView(bpTrack);
        RefreshBpChips();

        AddLabel(physCard, "Cab Camera Vibration Level", TextSecondary, 11.5f);
        var vibTrack = CreateSegmentedTrack();
        var vibGroup = new List<(Button Btn, int Val)>();
        void RefreshVibChips()
        {
            foreach (var (b, v) in vibGroup)
                StyleSegmentChip(b, _carVibratingLevel == v, AccentGreen);
        }
        foreach (var (lbl, v) in new[] { ("Off", 0), ("Subtle", 1), ("Medium", 2), ("Heavy", 3) })
        {
            var chip = CreateSegmentChip(lbl, AccentGreen);
            vibGroup.Add((chip, v));
            chip.Click += (_, _) =>
            {
                _carVibratingLevel = v;
                RefreshVibChips();
            };
            vibTrack.AddView(chip);
        }
        physCard.AddView(vibTrack);
        RefreshVibChips();

        AddLabel(physCard, "Speed & Distance Units", TextSecondary, 11.5f);
        _unitsSpinner = CreateFrostedSpinner();
        _unitsSpinner.Adapter = new DarkSpinnerAdapter(this, UnitsValues);
        _unitsSpinner.SetSelection(Math.Clamp(_unitsIdx, 0, UnitsValues.Length - 1));
        _unitsSpinner.ItemSelected += (_, e) => _unitsIdx = e.Position;
        physCard.AddView(_unitsSpinner);

        AddLabel(physCard, "Air Brake Pressure Units", TextSecondary, 11.5f);
        _pressureUnitsSpinner = CreateFrostedSpinner();
        _pressureUnitsSpinner.Adapter = new DarkSpinnerAdapter(this, PressureUnitsValues);
        _pressureUnitsSpinner.SetSelection(Math.Clamp(_pressureUnitIdx, 0, PressureUnitsValues.Length - 1));
        _pressureUnitsSpinner.ItemSelected += (_, e) => _pressureUnitIdx = e.Position;
        physCard.AddView(_pressureUnitsSpinner);

        var diagCard = CreateGlassCard(simPanel, "SAVES & DIAGNOSTICS");
        AddSwitch(diagCard, "Auto-Save Every 15 Minutes", _autoSaveActive, v => _autoSaveActive = v);
        AddSwitch(diagCard, "Suppress Non-Fatal Shape Warnings", _suppressShapeWarnings, v => _suppressShapeWarnings = v);
        AddSwitch(diagCard, "Enable CSV Physics / Data Logger", _dataLogger, v => _dataLogger = v);

        var ctrlCard = CreateGlassCard(simPanel, "TOUCH GESTURES & GAMEPAD BINDINGS");
        AddLabel(ctrlCard, "Touchscreen: 1-finger drag orbits/pans camera • 2-finger pinch zooms • Horizontal 2D cab swipe changes cab view • Back swipe opens Pause Menu • Tap FPS pill for Detailed HUD • Tap Speed pill for F5 Driving.", TextSecondary, 11.5f);
        AddLabel(ctrlCard, "Bluetooth / USB Controller: L-Stick = Throttle • RT/LT = Train Brake • RB/LB = Engine Brake • D-Pad = Reverser & Dyn Brake • A/B/X/Y = Horn / Bell / Lights / Sand • R-Stick = Camera • Start = Pause.", TextMuted, 11.5f);
        panelStack.AddView(simPanel);

        // ---------------- TAB 3: STORAGE ----------------
        var storagePanel = CreateTabPanel();
        var storCard = CreateGlassCard(storagePanel, "IN-PLACE PC CONTENT FOLDERS");
        _foldersListContainer = new LinearLayout(this) { Orientation = Orientation.Vertical };
        storCard.AddView(_foldersListContainer);

        var storScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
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

        var resetPrefsBtn = CreateCapsuleChip("Reset Settings", false, AccentAmber, 0, 36);
        resetPrefsBtn.Click += (_, _) =>
        {
            try
            {
                GetSharedPreferences(PrefsName, FileCreationMode.Private)?.Edit()?.Clear()?.Apply();
                if (!string.IsNullOrEmpty(SettingsBase.SettingsFilePath) && File.Exists(SettingsBase.SettingsFilePath))
                    File.Delete(SettingsBase.SettingsFilePath);
                if (File.Exists(BackupLauncherPrefsFile))
                    File.Delete(BackupLauncherPrefsFile);
                LoadPrefs();
                ApplyProfile("Medium", 0.75f, 2, 2, 0.0f, 2000, 85, -35, 0, 2048, 500, 0.75f, false, false, false, false, true, false, true, 2, 1500, 1024, 60, false, 2000, false, false, 2, 2, true, 0);
                if (_statusBanner != null)
                {
                    _statusBanner.Text = "Settings & OpenRails.ini layout reset to recommended Android defaults.";
                    _statusBanner.SetTextColor(Color.ParseColor(AccentGreen));
                }
            }
            catch { }
        };
        storRow.AddView(resetPrefsBtn);

        storScroll.AddView(storRow);
        storCard.AddView(storScroll);
        panelStack.AddView(storagePanel);

        // ---------------- TAB 4: CONSIST BUILDER ----------------
        var builderPanel = CreateTabPanel();
        var bldHeaderCard = CreateGlassCard(builderPanel, "CUSTOM CONSIST CREATOR (.con)");
        AddLabel(bldHeaderCard, "Build train consists directly from TRAINS/TRAINSET (.eng / .wag) — no PC tool needed.", TextSecondary, 11.5f);

        _builderNameInput = new EditText(this)
        {
            Text = "Custom Consist",
            Hint = "Consist Name (e.g. BNSF Heavy Freight)",
            TextSize = 13f
        };
        _builderNameInput.SetSingleLine(true);
        _builderNameInput.SetTextColor(Color.ParseColor(TextPrimary));
        _builderNameInput.SetHintTextColor(Color.ParseColor(TextMuted));
        var bldNameBg = new GradientDrawable();
        bldNameBg.SetColor(Color.ParseColor("#F8FAFC"));
        bldNameBg.SetCornerRadius(Dp(10));
        bldNameBg.SetStroke(Dp(1), Color.ParseColor("#CBD5E1"));
        _builderNameInput.Background = bldNameBg;
        _builderNameInput.SetPadding(Dp(12), Dp(7), Dp(12), Dp(7));
        _builderNameInput.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(8) };
        bldHeaderCard.AddView(_builderNameInput);

        var bldBtnScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        var bldBtnRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var bldSaveBtn = CreateCapsuleChip("Save .con & Select", true, AccentGreen, 0, 34);
        bldSaveBtn.Click += (_, _) => SaveCustomConsist();
        bldBtnRow.AddView(bldSaveBtn);

        var bldLoadBtn = CreateCapsuleChip("Load Selected .con", false, AccentBlue, 0, 34);
        bldLoadBtn.Click += (_, _) => LoadSelectedConsistIntoBuilder();
        bldBtnRow.AddView(bldLoadBtn);

        var bldClearBtn = CreateCapsuleChip("Clear List", false, AccentRose, 0, 34);
        bldClearBtn.Click += (_, _) => { _builderCars.Clear(); RefreshBuilderListUi(); };
        bldBtnRow.AddView(bldClearBtn);
        bldBtnScroll.AddView(bldBtnRow);
        bldHeaderCard.AddView(bldBtnScroll);

        _builderSummaryView = AddLabel(bldHeaderCard, "0 Locos • 0 Cars — add rolling stock below.", TextMuted, 11.5f);

        var bldPickCard = CreateGlassCard(builderPanel, "ADD ROLLING STOCK (LOCOMOTIVES & WAGONS)");
        var typeTrack = CreateSegmentedTrack();
        var typeGroup = new List<(Button Btn, int Val)>();
        void RefreshTypeChips()
        {
            foreach (var (b, v) in typeGroup)
                StyleSegmentChip(b, _builderTypeFilter == v, AccentBlue);
        }
        foreach (var (lbl, tv) in new[] { ("All Stock", 0), ("Locomotives (.eng)", 1), ("Wagons (.wag)", 2) })
        {
            var chip = CreateSegmentChip(lbl, AccentBlue);
            typeGroup.Add((chip, tv));
            chip.Click += (_, _) => { _builderTypeFilter = tv; RefreshTypeChips(); ApplyStockFilter(); };
            typeTrack.AddView(chip);
        }
        bldPickCard.AddView(typeTrack);
        RefreshTypeChips();

        _builderStockSearch = new EditText(this)
        {
            Hint = "Search rolling stock (e.g. ES44AC, Coal, Coach)...",
            TextSize = 12f
        };
        _builderStockSearch.SetSingleLine(true);
        _builderStockSearch.SetTextColor(Color.ParseColor(TextPrimary));
        _builderStockSearch.SetHintTextColor(Color.ParseColor(TextMuted));
        var bldSrchBg = new GradientDrawable();
        bldSrchBg.SetColor(Color.ParseColor("#F8FAFC"));
        bldSrchBg.SetCornerRadius(Dp(10));
        bldSrchBg.SetStroke(Dp(1), Color.ParseColor("#CBD5E1"));
        _builderStockSearch.Background = bldSrchBg;
        _builderStockSearch.SetPadding(Dp(10), Dp(6), Dp(10), Dp(6));
        _builderStockSearch.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(6) };
        _builderStockSearch.TextChanged += (_, _) => ApplyStockFilter();
        bldPickCard.AddView(_builderStockSearch);

        _builderStockSpinner = CreateFrostedSpinner();
        bldPickCard.AddView(_builderStockSpinner);

        var addStockScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        var addStockRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var addFwdBtn = CreateCapsuleChip("+ Add Forward", true, AccentRose, 0, 34);
        addFwdBtn.Click += (_, _) => AddSelectedStockToBuilder(false, 1);
        addStockRow.AddView(addFwdBtn);

        var addRevBtn = CreateCapsuleChip("+ Add Flipped ⇄", false, AccentAmber, 0, 34);
        addRevBtn.Click += (_, _) => AddSelectedStockToBuilder(true, 1);
        addStockRow.AddView(addRevBtn);

        var add5Btn = CreateCapsuleChip("+ Add x5", false, AccentBlue, 0, 34);
        add5Btn.Click += (_, _) => AddSelectedStockToBuilder(false, 5);
        addStockRow.AddView(add5Btn);
        addStockScroll.AddView(addStockRow);
        bldPickCard.AddView(addStockScroll);

        // Preview Panel for selected car
        var bldPreviewCard = CreateGlassCard(builderPanel, "CAR PREVIEW");
        var previewLayout = new LinearLayout(this) { Orientation = Orientation.Vertical };
        previewLayout.SetPadding(Dp(12), Dp(12), Dp(12), Dp(12));
        previewLayout.SetGravity(GravityFlags.Center);
        
        _builderPreviewImage = new ImageView(this);
        _builderPreviewImage.SetScaleType(ImageView.ScaleType.FitCenter);
        _builderPreviewImage.LayoutParameters = new LinearLayout.LayoutParams(Dp(200), Dp(150)) { BottomMargin = Dp(8) };
        _builderPreviewImage.SetBackgroundColor(Color.ParseColor("#F0F0F0"));
        previewLayout.AddView(_builderPreviewImage);
        
        _builderPreviewTitle = new TextView(this)
        {
            Text = "Select a car to preview",
            TextSize = 12f,
            Gravity = GravityFlags.Center
        };
        _builderPreviewTitle.SetTextColor(Color.ParseColor(TextMuted));
        previewLayout.AddView(_builderPreviewTitle);
        
        bldPreviewCard.AddView(previewLayout);

        var bldListCard = CreateGlassCard(builderPanel, "CONSIST SEQUENCE (FRONT TO REAR)");
        _builderItemsContainer = new LinearLayout(this) { Orientation = Orientation.Vertical };
        bldListCard.AddView(_builderItemsContainer);

        panelStack.AddView(builderPanel);
        RefreshBuilderListUi();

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

        if (_driveMode == 1)
        {
            int aIdx = _activitySpinner?.SelectedItemPosition ?? -1;
            if (_heroKicker != null) _heroKicker.Text = "ACTIVITY MODE (AI TRAFFIC)";
            _heroTitle.Text = (aIdx >= 0 && aIdx < _activities.Count) ? _activities[aIdx].Name : "No Activity Selected";
            string routeName = (rIdx >= 0 && rIdx < _routes.Count) ? _routes[rIdx].Name : "—";
            _heroSubtitle.Text = $"{routeName}  •  {_graphicsProfile}\nTime, consist & AI traffic controlled by activity";
            return;
        }

        if (_driveMode == 2)
        {
            int sIdx = _saveSpinner?.SelectedItemPosition ?? -1;
            if (_heroKicker != null) _heroKicker.Text = "RESUME SAVED SESSION";
            _heroTitle.Text = (sIdx >= 0 && sIdx < _saves.Count) ? _saves[sIdx].Label : "No Saved Games Found";
            _heroSubtitle.Text = $"{_saves.Count} saved game(s) in Open Rails data folder  •  {_graphicsProfile}";
            return;
        }

        if (_driveMode == 4)
        {
            int tsIdx = _timetableSetSpinner?.SelectedItemPosition ?? -1;
            int ttIdx = _timetableSpinner?.SelectedItemPosition ?? -1;
            int trIdx = _timetableTrainSpinner?.SelectedItemPosition ?? -1;
            if (_heroKicker != null) _heroKicker.Text = "TIMETABLE MODE (24H AI SCHEDULE)";
            string trainTitle = (trIdx >= 0 && trIdx < _timetableTrains.Count)
                ? $"{_timetableTrains[trIdx].Train} ({_timetableTrains[trIdx].StartTime})"
                : "No Timetable Service Selected";
            _heroTitle.Text = trainTitle;
            string ttName = (ttIdx >= 0 && ttIdx < _timetables.Count) ? (_timetables[ttIdx].Description ?? "Timetable") : "No .timetable_or found";
            string dayStr = DayLabels[Math.Clamp(_dayIdx, 0, DayLabels.Length - 1)];
            string ttSeason = SeasonLabels[Math.Clamp(_seasonIdx, 0, SeasonLabels.Length - 1)];
            string ttWeather = WeatherLabels[Math.Clamp(_weatherIdx, 0, WeatherLabels.Length - 1)];
            _heroSubtitle.Text = $"{ttName}  •  {dayStr}  •  {ttSeason}/{ttWeather}  •  {_graphicsProfile}";
            return;
        }

        if (_heroKicker != null) _heroKicker.Text = _driveMode == 3 ? "EXPLORE+ IN ACTIVITY (AI & LOOSE CONSISTS)" : "READY TO DRIVE (EXPLORER)";
        _heroTitle.Text = (rIdx >= 0 && rIdx < _routes.Count) ? _routes[rIdx].Name : "No Route Selected";
        string pathName = (pIdx >= 0 && pIdx < _paths.Count) ? IOPath.GetFileNameWithoutExtension(_paths[pIdx]) ?? "—" : "—";
        string conName = (cIdx >= 0 && cIdx < _filteredConsists.Count) ? _filteredConsists[cIdx].DisplayName : "—";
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
            TextSize = 14.5f,
            Gravity = GravityFlags.Left | GravityFlags.CenterVertical
        };
        btn.SetTypeface(Typeface.SansSerif, TypefaceStyle.Normal);
        btn.SetAllCaps(false);
        btn.SetPadding(Dp(12), Dp(6), Dp(12), Dp(6));
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(46));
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
            bg.SetColor(active ? Color.ParseColor("#D6E8FC") : Color.Transparent);
            bg.SetCornerRadius(Dp(12));
            _navButtons[i].Background = OperatingSystem.IsAndroidVersionAtLeast(21)
                ? new RippleDrawable(ColorStateList.ValueOf(Color.Argb(55, 10, 132, 255)), bg, null)
                : bg;
            _navButtons[i].SetTextColor(Color.ParseColor(active ? AccentRoseBright : TextSecondary));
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
        bg.SetStroke(Dp(1), Color.ParseColor("#DCE6F2"));
        card.Background = bg;
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
            card.Elevation = Dp(2);

        card.SetPadding(Dp(16), Dp(14), Dp(16), Dp(14));
        card.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = Dp(12)
        };

        var hdr = new TextView(this) { Text = header, TextSize = 13f };
        hdr.SetTextColor(Color.ParseColor(TextSecondary));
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
        bg.SetCornerRadius(Dp(14));
        bg.SetStroke(Dp(1), Color.ParseColor("#CBD5E1"));
        track.Background = bg;
        int p = Dp(3);
        track.SetPadding(p, p, p, p);
        track.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = Dp(4),
            BottomMargin = Dp(12)
        };
        return track;
    }

    private Button CreateSegmentChip(string text, string accentHex)
    {
        var btn = new Button(this)
        {
            Text = text,
            TextSize = 13.5f
        };
        btn.SetTypeface(Typeface.SansSerif, TypefaceStyle.Normal);
        btn.SetAllCaps(false);
        btn.SetMinWidth(0);
        btn.SetMinHeight(0);
        btn.SetMinimumWidth(0);
        btn.SetMinimumHeight(0);
        btn.SetPadding(Dp(13), Dp(5), Dp(13), Dp(5));
        btn.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, Dp(36))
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
        bg.SetCornerRadius(Dp(10));
        btn.Background = OperatingSystem.IsAndroidVersionAtLeast(21)
            ? new RippleDrawable(ColorStateList.ValueOf(Color.Argb(65, 10, 132, 255)), bg, null)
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
        int effH = Math.Max(heightDp, 36);
        var btn = new Button(this)
        {
            Text = text,
            TextSize = 13.5f
        };
        btn.SetTypeface(Typeface.SansSerif, filled ? TypefaceStyle.Bold : TypefaceStyle.Normal);
        btn.SetTextColor(Color.ParseColor(filled ? "#FFFFFF" : TextPrimary));
        btn.SetAllCaps(false);
        btn.SetMinWidth(0);
        btn.SetMinHeight(0);
        btn.SetMinimumWidth(0);
        btn.SetMinimumHeight(0);
        btn.SetPadding(Dp(13), 0, Dp(13), 0);
        var bg = new GradientDrawable();
        bg.SetColor(filled ? Color.ParseColor(colorHex) : Color.ParseColor(BgControl));
        bg.SetCornerRadius(Dp(effH / 2));
        bg.SetStroke(Dp(1), filled ? Color.Argb(40, 255, 255, 255) : Color.ParseColor("#CBD5E1"));
        btn.Background = OperatingSystem.IsAndroidVersionAtLeast(21)
            ? new RippleDrawable(ColorStateList.ValueOf(Color.Argb(75, 10, 132, 255)), bg, null)
            : bg;
        int w = widthDp > 0 ? Dp(widthDp) : ViewGroup.LayoutParams.WrapContent;
        btn.LayoutParameters = new LinearLayout.LayoutParams(w, Dp(effH)) { RightMargin = Dp(6) };
        return btn;
    }

    private TextView CreateSidebarPill(string text, string fgHex)
    {
        var tv = new TextView(this) { Text = text, TextSize = 11.5f };
        tv.SetTextColor(Color.ParseColor(fgHex));
        tv.SetTypeface(Typeface.SansSerif, TypefaceStyle.Normal);
        tv.SetPadding(Dp(10), Dp(6), Dp(10), Dp(6));
        var bg = new GradientDrawable();
        bg.SetColor(Color.ParseColor("#EDF3FA"));
        bg.SetCornerRadius(Dp(10));
        bg.SetStroke(Dp(1), Color.ParseColor("#D5E1EF"));
        tv.Background = bg;
        tv.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        return tv;
    }

    private Spinner CreateFrostedSpinner()
    {
        var sp = new Spinner(this);
        var bg = new GradientDrawable();
        bg.SetColor(Color.ParseColor("#F8FAFC"));
        bg.SetCornerRadius(Dp(12));
        bg.SetStroke(Dp(1), Color.ParseColor("#CBD5E1"));
        sp.Background = bg;
        sp.SetPadding(Dp(12), Dp(8), Dp(12), Dp(8));
        sp.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            TopMargin = Dp(2),
            BottomMargin = Dp(10)
        };
        return sp;
    }

    private Switch AddSwitch(LinearLayout parent, string label, bool initial, Action<bool> onChanged)
    {
        var sw = new Switch(this) { Text = label, Checked = initial, TextSize = 15.5f };
        sw.SetTextColor(Color.ParseColor(TextPrimary));
        sw.SetPadding(0, Dp(10), 0, Dp(10));
        sw.SwitchMinWidth = Dp(62);

        var thumb = new GradientDrawable();
        thumb.SetShape(ShapeType.Oval);
        thumb.SetSize(Dp(26), Dp(26));
        thumb.SetColor(Color.White);
        thumb.SetStroke(Dp(1), Color.ParseColor("#CBD5E1"));
        sw.ThumbDrawable = thumb;

        var trackOn = new GradientDrawable();
        trackOn.SetColor(Color.ParseColor("#34C759"));
        trackOn.SetCornerRadius(Dp(16));
        trackOn.SetSize(Dp(60), Dp(32));

        var trackOff = new GradientDrawable();
        trackOff.SetColor(Color.ParseColor("#CBD5E1"));
        trackOff.SetCornerRadius(Dp(16));
        trackOff.SetSize(Dp(60), Dp(32));

        var trackStates = new StateListDrawable();
        trackStates.AddState(new[] { global::Android.Resource.Attribute.StateChecked }, trackOn);
        trackStates.AddState(Array.Empty<int>(), trackOff);
        sw.TrackDrawable = trackStates;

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
                TopMargin = Dp(8),
                BottomMargin = Dp(8)
            }
        };
        line.SetBackgroundColor(Color.ParseColor("#E2E8F0"));
        parent.AddView(line);
    }

    private SeekBar CreateStyledSeekBar(int max, int progress)
    {
        var sb = new SeekBar(this) { Max = max, Progress = progress };
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
        {
            sb.ProgressTintList = ColorStateList.ValueOf(Color.ParseColor(AccentRose));
            sb.ThumbTintList = ColorStateList.ValueOf(Color.ParseColor(AccentRoseBright));
        }
        sb.SetPadding(Dp(4), Dp(6), Dp(4), Dp(8));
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
            v.TextSize = 15f;
            v.SetTypeface(Typeface.SansSerif, TypefaceStyle.Normal);
            return v;
        }

        public override View GetDropDownView(int position, View? convertView, ViewGroup parent)
        {
            var v = (TextView)base.GetDropDownView(position, convertView, parent);
            v.SetBackgroundColor(Color.White);
            v.SetTextColor(Color.ParseColor(TextPrimary));
            v.TextSize = 15f;
            int p = (int)(13 * (Context?.Resources?.DisplayMetrics?.Density ?? 2f));
            v.SetPadding(p, p, p, p);
            return v;
        }
    }

    private TextView AddLabel(LinearLayout parent, string text, string hexColor = TextPrimary, float size = 15f)
    {
        float scaledSize = size < 14f ? size + 1.5f : size;
        var tv = new TextView(this) { Text = text, TextSize = scaledSize };
        tv.SetTextColor(Color.ParseColor(hexColor));
        tv.SetPadding(0, Dp(4), 0, Dp(4));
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
        var defaultExt = AndroidStorageHelper.GetAppExternalContentDir(this);
        if (_foldersListContainer != null)
        {
            _foldersListContainer.RemoveAllViews();
            foreach (var folder in folders)
            {
                var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
                row.SetGravity(GravityFlags.CenterVertical);
                row.SetPadding(0, Dp(4), 0, Dp(4));

                var tv = new TextView(this) { Text = "• " + folder, TextSize = 12f };
                tv.SetTextColor(Color.ParseColor(TextPrimary));
                tv.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(8) };
                row.AddView(tv);

                if (!string.Equals(folder, defaultExt, StringComparison.OrdinalIgnoreCase))
                {
                    var remBtn = CreateCapsuleChip("Remove", false, AccentRose, 0, 28);
                    var captured = folder;
                    remBtn.Click += (_, _) =>
                    {
                        AndroidStorageHelper.RemoveContentFolder(this, captured);
                        RefreshStorageStatus();
                        ScanContent();
                    };
                    row.AddView(remBtn);
                }
                _foldersListContainer.AddView(row);
            }
        }
    }

    private static string ReadMstsText(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            return Encoding.UTF8.GetString(bytes);
        }
        catch { return string.Empty; }
    }

    private static string DescribeConsist(string conPath)
    {
        var fallback = IOPath.GetFileNameWithoutExtension(conPath) ?? "—";
        try
        {
            var text = ReadMstsText(conPath);
            var name = ExtractMstsQuotedValue(text, "Name");
            if (string.IsNullOrWhiteSpace(name)) name = fallback;
            int locos = Regex.Matches(text, @"\bEngine\s*\(", RegexOptions.IgnoreCase).Count;
            int wagons = Regex.Matches(text, @"\bWagon\s*\(", RegexOptions.IgnoreCase).Count;
            if (locos > 0 || wagons > 0)
                return $"{name} ({locos}L+{wagons}W)";
            return name;
        }
        catch { return fallback; }
    }

    private static string ExtractMstsQuotedValue(string content, string key)
    {
        if (string.IsNullOrEmpty(content)) return string.Empty;
        var m = Regex.Match(content, $@"\b{Regex.Escape(key)}\s*\(\s*""([^""]*)""", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Replace("\\n", "\n").Trim() : string.Empty;
    }

    private void ScanContent()
    {
        _routes.Clear();
        _consists.Clear();
        _allStock.Clear();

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
                        {
                            var trkText = ReadMstsText(trk);
                            var friendly = ExtractMstsQuotedValue(trkText, "Name");
                            if (string.IsNullOrWhiteSpace(friendly))
                                friendly = IOPath.GetFileName(dir);
                            var desc = ExtractMstsQuotedValue(trkText, "Description");
                            bool electrified = Regex.IsMatch(trkText, @"\bElectrified\s*\(\s*0*1\s*\)", RegexOptions.IgnoreCase);
                            string tag = electrified ? "[Electrified] " : "";
                            string shortDesc = string.IsNullOrWhiteSpace(desc) ? "" : desc.Replace("\r", " ").Replace("\n", " ").Trim();
                            if (shortDesc.Length > 180) shortDesc = shortDesc.Substring(0, 177) + "...";
                            _routes.Add(new RouteEntry(friendly, dir, tag + shortDesc));
                        }
                    }
                }

                var consistsDir = FileSystemCompat.ResolvePath(IOPath.Combine(root, "TRAINS", "CONSISTS"));
                if (Directory.Exists(consistsDir))
                {
                    foreach (var con in Directory.EnumerateFiles(consistsDir, "*.con", SearchOption.TopDirectoryOnly).OrderBy(c => c))
                        _consists.Add(new ConsistEntry(DescribeConsist(con), con));
                }

                var trainsetDir = FileSystemCompat.ResolvePath(IOPath.Combine(root, "TRAINS", "TRAINSET"));
                if (Directory.Exists(trainsetDir))
                {
                    foreach (var stockDir in Directory.EnumerateDirectories(trainsetDir).OrderBy(d => d))
                    {
                        var folderName = IOPath.GetFileName(stockDir) ?? string.Empty;
                        foreach (var file in Directory.EnumerateFiles(stockDir, "*", SearchOption.TopDirectoryOnly).OrderBy(f => f))
                        {
                            var ext = IOPath.GetExtension(file).ToLowerInvariant();
                            if (ext != ".eng" && ext != ".wag") continue;
                            var baseName = IOPath.GetFileNameWithoutExtension(file) ?? string.Empty;
                            var friendly = ExtractMstsQuotedValue(ReadMstsText(file), "Name");
                            if (string.IsNullOrWhiteSpace(friendly)) friendly = baseName;
                            var tag = ext == ".eng" ? "[LOCO]" : "[CAR]";
                            
                            // Extract shape file path for preview
                            string shapeFilePath = "";
                            var fileText = ReadMstsText(file);
                            var shapeMatch = Regex.Match(fileText, @"Shape\s*\(\s*([^)]+)\s*\)", RegexOptions.IgnoreCase);
                            if (shapeMatch.Success)
                            {
                                string shapeFile = shapeMatch.Groups[1].Value.Trim().Trim('"', '\'');
                                shapeFilePath = FileSystemCompat.ResolvePath(IOPath.Combine(stockDir, shapeFile));
                                if (!File.Exists(shapeFilePath))
                                {
                                    // Try relative to root TRAINS/TRAINSET
                                    shapeFilePath = FileSystemCompat.ResolvePath(IOPath.Combine(root, "TRAINS", "TRAINSET", folderName, shapeFile));
                                }
                            }
                            
                            _allStock.Add(new StockEntry
                            {
                                DisplayName = $"{tag} {friendly}",
                                BaseName = baseName,
                                FolderName = folderName,
                                RootDir = root,
                                ShapeFilePath = shapeFilePath,
                                IsEngine = ext == ".eng"
                            });
                        }
                    }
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
            if (!string.IsNullOrEmpty(_lastRouteDir))
            {
                int savedRouteIdx = _routes.FindIndex(r => string.Equals(r.RouteDir, _lastRouteDir, StringComparison.OrdinalIgnoreCase));
                if (savedRouteIdx >= 0) _routeSpinner.SetSelection(savedRouteIdx);
            }
        }

        ApplyConsistFilter();
        ApplyStockFilter();

        RefreshRoutePaths();
        ScanSaves();
        UpdateHeroBanner();
    }

    private void ApplyStockFilter()
    {
        string q = _builderStockSearch?.Text?.Trim() ?? string.Empty;
        _filteredStock.Clear();
        foreach (var s in _allStock)
        {
            if (_builderTypeFilter == 1 && !s.IsEngine) continue;
            if (_builderTypeFilter == 2 && s.IsEngine) continue;
            if (!string.IsNullOrEmpty(q) &&
                !s.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !s.BaseName.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !s.FolderName.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;
            _filteredStock.Add(s);
        }

        if (_builderStockSpinner != null)
        {
            var names = _filteredStock.Count > 0
                ? _filteredStock.Select(s => $"{s.DisplayName} ({s.FolderName})").ToList()
                : new List<string> { _allStock.Count == 0 ? "(No TRAINS/TRAINSET .eng/.wag found)" : "(No matching stock)" };
            _builderStockSpinner.Adapter = new DarkSpinnerAdapter(this, names);
        }
    }

    private void AddSelectedStockToBuilder(bool flip, int count)
    {
        int idx = _builderStockSpinner?.SelectedItemPosition ?? -1;
        if (idx < 0 || idx >= _filteredStock.Count) return;
        var st = _filteredStock[idx];
        for (int i = 0; i < count; i++)
        {
            _builderCars.Add(new BuilderCarItem
            {
                DisplayName = st.DisplayName,
                BaseName = st.BaseName,
                FolderName = st.FolderName,
                RootDir = st.RootDir,
                ShapeFilePath = st.ShapeFilePath,
                IsEngine = st.IsEngine,
                Flip = flip
            });
        }
        RefreshBuilderListUi();
    }

    private void RefreshBuilderListUi()
    {
        int locos = _builderCars.Count(c => c.IsEngine);
        int wagons = _builderCars.Count - locos;
        if (_builderSummaryView != null)
            _builderSummaryView.Text = $"{locos} Loco(s) • {wagons} Car(s) • Tap ⇄ to flip, ↑/↓ to reorder";

        if (_builderItemsContainer == null) return;
        _builderItemsContainer.RemoveAllViews();
        if (_builderCars.Count == 0)
        {
            AddLabel(_builderItemsContainer, "Consist is empty — add at least one Locomotive first, or tap 'Load Selected .con'.", TextMuted, 12f);
            
            // Reset preview when list is empty
            if (_builderPreviewImage != null)
            {
                _builderPreviewImage.SetImageBitmap(null);
                _builderPreviewImage.SetBackgroundColor(Color.ParseColor("#F0F0F0"));
            }
            if (_builderPreviewTitle != null)
                _builderPreviewTitle.Text = "Select a car to preview";
            _selectedPreviewIndex = -1;
            return;
        }

        // Reset preview if selected index is out of bounds
        if (_selectedPreviewIndex >= _builderCars.Count)
        {
            _selectedPreviewIndex = -1;
            if (_builderPreviewImage != null)
            {
                _builderPreviewImage.SetImageBitmap(null);
                _builderPreviewImage.SetBackgroundColor(Color.ParseColor("#F0F0F0"));
            }
            if (_builderPreviewTitle != null)
                _builderPreviewTitle.Text = "Select a car to preview";
        }

        for (int i = 0; i < _builderCars.Count; i++)
        {
            int pos = i;
            var car = _builderCars[i];
            var row = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetPadding(Dp(10), Dp(6), Dp(8), Dp(6));
            var rBg = new GradientDrawable();
            rBg.SetColor(Color.ParseColor("#F8FAFC"));
            rBg.SetCornerRadius(Dp(10));
            rBg.SetStroke(Dp(1), Color.ParseColor("#CBD5E1"));
            row.Background = rBg;
            row.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(5) };

            // Make row clickable for preview
            int previewIndex = i;
            row.Click += (_, _) => UpdateCarPreview(previewIndex);

            string revBadge = car.Flip ? " ⇄ REV" : "";
            var tv = new TextView(this)
            {
                Text = $"#{i + 1}  {car.DisplayName}{revBadge}",
                TextSize = 13.5f
            };
            tv.SetTextColor(Color.ParseColor(car.IsEngine ? "#0284C7" : TextPrimary));
            tv.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(6) };
            row.AddView(tv);

            var flipBtn = CreateCapsuleChip("⇄", car.Flip, AccentAmber, 38, 28);
            flipBtn.SetPadding(0, 0, 0, 0);
            flipBtn.Click += (_, _) => { car.Flip = !car.Flip; RefreshBuilderListUi(); };
            row.AddView(flipBtn);

            if (pos > 0)
            {
                var upBtn = CreateCapsuleChip("↑", false, AccentBlue, 36, 28);
                upBtn.SetPadding(0, 0, 0, 0);
                upBtn.Click += (_, _) =>
                {
                    (_builderCars[pos - 1], _builderCars[pos]) = (_builderCars[pos], _builderCars[pos - 1]);
                    RefreshBuilderListUi();
                };
                row.AddView(upBtn);
            }

            if (pos < _builderCars.Count - 1)
            {
                var dnBtn = CreateCapsuleChip("↓", false, AccentBlue, 36, 28);
                dnBtn.SetPadding(0, 0, 0, 0);
                dnBtn.Click += (_, _) =>
                {
                    (_builderCars[pos + 1], _builderCars[pos]) = (_builderCars[pos], _builderCars[pos + 1]);
                    RefreshBuilderListUi();
                };
                row.AddView(dnBtn);
            }

            var delBtn = CreateCapsuleChip("✕", false, AccentRose, 36, 28);
            delBtn.SetPadding(0, 0, 0, 0);
            delBtn.Click += (_, _) => { _builderCars.RemoveAt(pos); RefreshBuilderListUi(); };
            row.AddView(delBtn);

            _builderItemsContainer.AddView(row);
        }
    }

    private void UpdateCarPreview(int index)
    {
        _selectedPreviewIndex = index;
        if (index < 0 || index >= _builderCars.Count)
        {
            if (_builderPreviewImage != null)
            {
                _builderPreviewImage.SetImageBitmap(null);
                _builderPreviewImage.SetBackgroundColor(Color.ParseColor("#F0F0F0"));
            }
            if (_builderPreviewTitle != null)
                _builderPreviewTitle.Text = "Select a car to preview";
            return;
        }

        var car = _builderCars[index];
        if (_builderPreviewTitle != null)
            _builderPreviewTitle.Text = $"#{index + 1}  {car.DisplayName}";

        // Load preview from shape file
        if (!string.IsNullOrEmpty(car.ShapeFilePath) && File.Exists(car.ShapeFilePath))
        {
            LoadShapePreviewAsync(car.ShapeFilePath);
        }
        else
        {
            // Show placeholder based on type
            if (_builderPreviewImage != null)
            {
                _builderPreviewImage.SetImageBitmap(null);
                _builderPreviewImage.SetBackgroundColor(Color.ParseColor(car.IsEngine ? "#E0F2FE" : "#FEF3C7"));
            }
        }
    }

    private async void LoadShapePreviewAsync(string shapeFilePath)
    {
        if (_builderPreviewImage == null) return;

        try
        {
            // Show loading state
            _builderPreviewImage.SetBackgroundColor(Color.ParseColor("#E5E7EB"));

            // Extract first texture from shape file as preview
            Bitmap? preview = await Task.Run(() => ExtractShapePreview(shapeFilePath));

            if (preview != null && _builderPreviewImage != null)
            {
                _builderPreviewImage.SetImageBitmap(preview);
                _builderPreviewImage.SetBackgroundColor(Color.Transparent);
            }
            else if (_builderPreviewImage != null)
            {
                _builderPreviewImage.SetBackgroundColor(Color.ParseColor("#FEF3C7"));
            }
        }
        catch
        {
            if (_builderPreviewImage != null)
                _builderPreviewImage.SetBackgroundColor(Color.ParseColor("#FEF3C7"));
        }
    }

    private Bitmap? ExtractShapePreview(string shapeFilePath)
    {
        try
        {
            // Read shape file to find texture references
            string shapeText = File.ReadAllText(shapeFilePath);
            
            // Look for texture references in the shape file
            var textureMatches = Regex.Matches(shapeText, @"Texture\s*\(\s*([^)]+)\s*\)", RegexOptions.IgnoreCase);
            
            foreach (Match match in textureMatches)
            {
                string textureName = match.Groups[1].Value.Trim().Trim('"', '\'');
                if (textureName.EndsWith(".ace", StringComparison.OrdinalIgnoreCase) || 
                    textureName.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase) ||
                    textureName.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                {
                    // Try to find the texture file
                    string texturePath = FindTextureFile(textureName, shapeFilePath);
                    if (!string.IsNullOrEmpty(texturePath) && File.Exists(texturePath))
                    {
                        // For .ace files, we can't easily load them without the ACE loader
                        // For now, return a generated placeholder based on the rolling stock type
                        return GeneratePlaceholderBitmap(textureName);
                    }
                }
            }
        }
        catch
        {
            // Ignore errors
        }
        return null;
    }

    private string FindTextureFile(string textureName, string shapeFilePath)
    {
        try
        {
            string shapeDir = IOPath.GetDirectoryName(shapeFilePath) ?? "";
            
            // Check common texture locations
            string[] searchPaths = {
                IOPath.Combine(shapeDir, textureName),
                IOPath.Combine(shapeDir, "TEXTURES", textureName),
                IOPath.Combine(shapeDir, "..", "TEXTURES", textureName),
                IOPath.Combine(shapeDir, "..", "..", "TEXTURES", textureName),
            };
            
            foreach (string path in searchPaths)
            {
                string fullPath = FileSystemCompat.ResolvePath(path);
                if (File.Exists(fullPath))
                    return fullPath;
            }
        }
        catch { }
        return "";
    }

    private Bitmap? GeneratePlaceholderBitmap(string textureName)
    {
        try
        {
            int width = 200;
            int height = 150;
            Bitmap bitmap = Bitmap.CreateBitmap(width, height, Bitmap.Config.Argb8888);
            using (Canvas canvas = new Canvas(bitmap))
            {
                // Draw gradient background
                using (Paint paint = new Paint())
                {
                    paint.SetShader(new global::Android.Graphics.LinearGradient(
                        0, 0, width, height,
                        new int[] { Color.ParseColor("#E0E7FF"), Color.ParseColor("#FEF3C7") },
                        null, global::Android.Graphics.Shader.TileMode.Clamp!));
                    canvas.DrawRect(0, 0, width, height, paint);
                }
                
                // Draw texture name
                using (Paint textPaint = new Paint())
                {
                    textPaint.Color = Color.ParseColor("#64748B");
                    textPaint.TextSize = 24f;
                    textPaint.TextAlign = Paint.Align.Center;
                    textPaint.AntiAlias = true;
                    
                    string shortName = textureName.Length > 30 ? textureName.Substring(0, 27) + "..." : textureName;
                    canvas.DrawText(shortName, width / 2f, height / 2f + 8, textPaint);
                }
                
                // Draw icon indicator
                using (Paint paint = new Paint())
                {
                    paint.Color = Color.ParseColor("#94A3B8");
                    paint.SetStyle(Paint.Style.Stroke);
                    paint.StrokeWidth = 3f;
                    canvas.DrawCircle(width / 2f, height / 2f - 30, 25, paint);
                }
            }
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private void LoadSelectedConsistIntoBuilder()
    {
        int cIdx = _consistSpinner?.SelectedItemPosition ?? -1;
        if (cIdx < 0 || cIdx >= _filteredConsists.Count)
        {
            if (_statusBanner != null)
            {
                _statusBanner.Text = "Select an existing consist on Listen & Drive first.";
                _statusBanner.SetTextColor(Color.ParseColor("#B45309"));
            }
            return;
        }
        try
        {
            var entry = _filteredConsists[cIdx];
            var cf = new ConsistFile(entry.FilePath, false);
            _builderCars.Clear();
            if (_builderNameInput != null)
                _builderNameInput.Text = string.IsNullOrWhiteSpace(cf.Name) ? IOPath.GetFileNameWithoutExtension(entry.FilePath) : cf.Name;

            var inferredRoot = IOPath.GetDirectoryName(IOPath.GetDirectoryName(IOPath.GetDirectoryName(entry.FilePath))) ?? string.Empty;
            if (cf.Train?.TrainCfg?.WagonList != null)
            {
                foreach (var w in cf.Train.TrainCfg.WagonList)
                {
                    var match = _allStock.FirstOrDefault(s =>
                        string.Equals(s.BaseName, w.Name, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(s.FolderName, w.Folder, StringComparison.OrdinalIgnoreCase));
                    _builderCars.Add(new BuilderCarItem
                    {
                        DisplayName = match?.DisplayName ?? $"{(w.IsEngine ? "[LOCO]" : "[CAR]")} {w.Name}",
                        BaseName = w.Name,
                        FolderName = w.Folder,
                        RootDir = match?.RootDir ?? inferredRoot,
                        ShapeFilePath = match?.ShapeFilePath ?? "",
                        IsEngine = w.IsEngine,
                        Flip = w.Flip
                    });
                }
            }
            RefreshBuilderListUi();
            if (_statusBanner != null)
            {
                _statusBanner.Text = $"Loaded '{IOPath.GetFileName(entry.FilePath)}' into Consist Builder.";
                _statusBanner.SetTextColor(Color.ParseColor(AccentGreen));
            }
        }
        catch (Exception ex)
        {
            if (_statusBanner != null)
            {
                _statusBanner.Text = $"Could not load consist: {ex.Message}";
                _statusBanner.SetTextColor(Color.ParseColor("#DC2626"));
            }
        }
    }

    private static string QuoteMstsToken(string token) =>
        string.IsNullOrEmpty(token) || token.Contains(' ') || token.Contains('\t') ? $"\"{token}\"" : token;

    private void SaveCustomConsist()
    {
        if (_builderCars.Count == 0 || !_builderCars.Any(c => c.IsEngine))
        {
            if (_statusBanner != null)
            {
                _statusBanner.Text = "Add at least one Locomotive (.eng) before saving a playable consist.";
                _statusBanner.SetTextColor(Color.ParseColor("#B45309"));
            }
            return;
        }

        string name = (_builderNameInput?.Text ?? "Custom Consist").Trim();
        if (string.IsNullOrEmpty(name)) name = "Custom Consist";

        var invalid = IOPath.GetInvalidFileNameChars();
        string safeFile = new string(name.Select(ch => Array.IndexOf(invalid, ch) >= 0 ? '_' : ch).ToArray()).Trim();
        if (string.IsNullOrEmpty(safeFile)) safeFile = "Custom_Consist";

        string targetRoot = _builderCars.FirstOrDefault(c => !string.IsNullOrEmpty(c.RootDir))?.RootDir
            ?? AndroidStorageHelper.GetSavedContentFolders(this).FirstOrDefault()
            ?? AndroidStorageHelper.GetAppExternalContentDir(this);
        string consistsDir = FileSystemCompat.ResolvePath(IOPath.Combine(targetRoot, "TRAINS", "CONSISTS"));
        Directory.CreateDirectory(consistsDir);
        string outPath = IOPath.Combine(consistsDir, safeFile + ".con");

        var sb = new StringBuilder();
        sb.AppendLine("SIMISA@@@@@@@@@@JINX0D0t______");
        sb.AppendLine();
        sb.AppendLine("Train (");
        sb.AppendLine($"\tTrainCfg ( \"{name.Replace("\"", "")}\"");
        sb.AppendLine("\t\tSerial ( 1 )");
        sb.AppendLine("\t\tMaxVelocity ( 40.00000 1.00000 )");
        sb.AppendLine($"\t\tNextWagonUID ( {_builderCars.Count} )");
        sb.AppendLine("\t\tDurability ( 1.00000 )");
        for (int i = 0; i < _builderCars.Count; i++)
        {
            var car = _builderCars[i];
            string block = car.IsEngine ? "Engine" : "Wagon";
            string dataTag = car.IsEngine ? "EngineData" : "WagonData";
            sb.AppendLine($"\t\t{block} (");
            if (car.Flip) sb.AppendLine("\t\t\tFlip ( )");
            sb.AppendLine($"\t\t\tUiD ( {i} )");
            sb.AppendLine($"\t\t\t{dataTag} ( {QuoteMstsToken(car.BaseName)} {QuoteMstsToken(car.FolderName)} )");
            sb.AppendLine("\t\t)");
        }
        sb.AppendLine("\t)");
        sb.AppendLine(")");

        File.WriteAllText(outPath, sb.ToString(), Encoding.Unicode);
        _lastConsistFile = outPath;
        if (_consistSearchInput != null && !string.IsNullOrEmpty(_consistSearchInput.Text))
            _consistSearchInput.Text = string.Empty;
        ScanContent();
        if (_statusBanner != null)
        {
            _statusBanner.Text = $"Saved consist '{safeFile}.con' and selected it for driving!";
            _statusBanner.SetTextColor(Color.ParseColor(AccentGreen));
        }
        SelectTab(0);
    }

    private void ApplyConsistFilter()
    {
        string query = _consistSearchInput?.Text?.Trim() ?? string.Empty;
        _filteredConsists.Clear();
        foreach (var c in _consists)
        {
            if (string.IsNullOrEmpty(query) ||
                c.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                (IOPath.GetFileNameWithoutExtension(c.FilePath)?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                _filteredConsists.Add(c);
            }
        }

        if (_consistSpinner != null)
        {
            var names = _filteredConsists.Count > 0
                ? _filteredConsists.Select(c => c.DisplayName).ToList()
                : new List<string> { string.IsNullOrEmpty(query) ? "(No consists found)" : $"(No match for '{query}')" };
            _consistSpinner.Adapter = new DarkSpinnerAdapter(this, names);
            if (!string.IsNullOrEmpty(_lastConsistFile))
            {
                int savedConIdx = _filteredConsists.FindIndex(c => string.Equals(c.FilePath, _lastConsistFile, StringComparison.OrdinalIgnoreCase));
                if (savedConIdx >= 0) _consistSpinner.SetSelection(savedConIdx);
            }
        }
        UpdateHeroBanner();
    }

    private void RefreshRoutePaths()
    {
        _paths.Clear();
        _activities.Clear();
        _timetableSets.Clear();
        _timetables.Clear();
        _timetableTrains.Clear();
        _ttWeatherFiles.Clear();

        int idx = _routeSpinner?.SelectedItemPosition ?? -1;
        if (_routeDescView != null)
        {
            string desc = (idx >= 0 && idx < _routes.Count) ? _routes[idx].Description : string.Empty;
            _routeDescView.Text = desc;
            _routeDescView.Visibility = string.IsNullOrWhiteSpace(desc) ? ViewStates.Gone : ViewStates.Visible;
        }
        if (idx >= 0 && idx < _routes.Count)
        {
            var routeDir = _routes[idx].RouteDir;
            var pathsDir = FileSystemCompat.ResolvePath(IOPath.Combine(routeDir, "PATHS"));
            if (Directory.Exists(pathsDir))
            {
                foreach (var pat in Directory.EnumerateFiles(pathsDir, "*.pat", SearchOption.TopDirectoryOnly).OrderBy(p => p))
                    _paths.Add(pat);
            }

            var actDir = FileSystemCompat.ResolvePath(IOPath.Combine(routeDir, "ACTIVITIES"));
            if (Directory.Exists(actDir))
            {
                foreach (var act in Directory.EnumerateFiles(actDir, "*.act", SearchOption.TopDirectoryOnly).OrderBy(a => a))
                {
                    var text = ReadMstsText(act);
                    var name = ExtractMstsQuotedValue(text, "Name");
                    if (string.IsNullOrWhiteSpace(name))
                        name = IOPath.GetFileNameWithoutExtension(act) ?? act;
                    var brief = ExtractMstsQuotedValue(text, "Briefing");
                    if (string.IsNullOrWhiteSpace(brief))
                        brief = ExtractMstsQuotedValue(text, "Description");
                    _activities.Add(new ActivityEntry(name, act, brief));
                }

                var orTtDir = FileSystemCompat.ResolvePath(IOPath.Combine(actDir, "OPENRAILS"));
                if (Directory.Exists(orTtDir))
                {
                    foreach (var ttFile in Directory.EnumerateFiles(orTtDir, "*", SearchOption.TopDirectoryOnly).OrderBy(f => f))
                    {
                        var ext = IOPath.GetExtension(ttFile).ToLowerInvariant();
                        try
                        {
                            if (ext == ".timetable_or" || ext == ".timetable-or")
                            {
                                var lite = new TimetableFileLite(ttFile);
                                if (lite.Trains.Count > 0)
                                    _timetableSets.Add(new TimetableSetEntry(
                                        lite.Description ?? IOPath.GetFileNameWithoutExtension(ttFile) ?? ttFile,
                                        ttFile,
                                        new List<TimetableFileLite> { lite }));
                            }
                            else if (ext == ".timetablelist_or" || ext == ".timetablelist-or")
                            {
                                var grp = new TimetableGroupFileLite(ttFile, orTtDir);
                                if (grp.ORTTInfo.Count > 0)
                                    _timetableSets.Add(new TimetableSetEntry(
                                        grp.Description ?? IOPath.GetFileNameWithoutExtension(ttFile) ?? ttFile,
                                        ttFile,
                                        grp.ORTTInfo));
                            }
                        }
                        catch (Exception ex)
                        {
                            Log.Warn(LogTag, $"Skipping timetable {ttFile}: {ex.Message}");
                        }
                    }
                }
            }

            var weatherDir = FileSystemCompat.ResolvePath(IOPath.Combine(routeDir, "WeatherFiles"));
            if (Directory.Exists(weatherDir))
            {
                foreach (var wf in Directory.EnumerateFiles(weatherDir, "*", SearchOption.TopDirectoryOnly)
                    .Where(f => IOPath.GetExtension(f).Equals(".weather-or", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(f => f))
                    _ttWeatherFiles.Add(wf);
            }
        }

        if (_pathSpinner != null)
        {
            var names = _paths.Count > 0 ? _paths.Select(IOPath.GetFileNameWithoutExtension).ToList() : new List<string> { "(No paths found)" };
            _pathSpinner.Adapter = new DarkSpinnerAdapter(this, names!);
            if (!string.IsNullOrEmpty(_lastPathFile))
            {
                int savedPathIdx = _paths.FindIndex(p => string.Equals(p, _lastPathFile, StringComparison.OrdinalIgnoreCase));
                if (savedPathIdx >= 0) _pathSpinner.SetSelection(savedPathIdx);
            }
        }

        if (_activitySpinner != null)
        {
            var names = _activities.Count > 0 ? _activities.Select(a => a.Name).ToList() : new List<string> { "(No activities found)" };
            _activitySpinner.Adapter = new DarkSpinnerAdapter(this, names);
        }

        if (_timetableSetSpinner != null)
        {
            var names = _timetableSets.Count > 0 ? _timetableSets.Select(t => t.Description).ToList() : new List<string> { "(No timetables found)" };
            _timetableSetSpinner.Adapter = new DarkSpinnerAdapter(this, names);
        }

        if (_ttWeatherFileSpinner != null)
        {
            var names = new List<string> { "(Use Season & Weather below)" };
            names.AddRange(_ttWeatherFiles.Select(f => IOPath.GetFileName(f) ?? f));
            _ttWeatherFileSpinner.Adapter = new DarkSpinnerAdapter(this, names);
        }

        UpdateActivityBriefing();
        RefreshTimetables();
        UpdateHeroBanner();
    }

    private void RefreshTimetables()
    {
        _timetables.Clear();
        int tsIdx = _timetableSetSpinner?.SelectedItemPosition ?? -1;
        if (tsIdx >= 0 && tsIdx < _timetableSets.Count)
            _timetables.AddRange(_timetableSets[tsIdx].Timetables);

        if (_timetableSpinner != null)
        {
            var names = _timetables.Count > 0
                ? _timetables.Select(t => string.IsNullOrWhiteSpace(t.Description) ? "Timetable" : t.Description).ToList()
                : new List<string> { "(No timetable sheets)" };
            _timetableSpinner.Adapter = new DarkSpinnerAdapter(this, names);
        }
        RefreshTimetableTrains();
    }

    private void RefreshTimetableTrains()
    {
        _timetableTrains.Clear();
        int ttIdx = _timetableSpinner?.SelectedItemPosition ?? -1;
        if (ttIdx >= 0 && ttIdx < _timetables.Count)
        {
            var trains = new List<TimetableFileLite.TrainInformation>(_timetables[ttIdx].Trains);
            trains.Sort();
            _timetableTrains.AddRange(trains);
        }

        if (_timetableTrainSpinner != null)
        {
            var names = _timetableTrains.Count > 0
                ? _timetableTrains.Select(tr => string.IsNullOrWhiteSpace(tr.StartTime) ? tr.Train : $"{tr.Train} ({tr.StartTime})").ToList()
                : new List<string> { "(No trains found)" };
            _timetableTrainSpinner.Adapter = new DarkSpinnerAdapter(this, names);
        }
        UpdateTimetableBriefing();
    }

    private void UpdateTimetableBriefing()
    {
        int trIdx = _timetableTrainSpinner?.SelectedItemPosition ?? -1;
        if (_timetableBriefingView != null)
        {
            if (trIdx >= 0 && trIdx < _timetableTrains.Count)
            {
                var tr = _timetableTrains[trIdx];
                var info = tr.ToInfo();
                var cons = string.IsNullOrWhiteSpace(tr.LeadingConsist) ? tr.Consist : tr.LeadingConsist;
                var extra = string.IsNullOrWhiteSpace(cons) ? "" : $"\nConsist: {cons}";
                _timetableBriefingView.Text = string.Join("\n", info) + extra;
            }
            else
            {
                _timetableBriefingView.Text = "No .timetable_or files found in this route's ACTIVITIES/OPENRAILS folder.";
            }
        }
        UpdateHeroBanner();
    }

    private void UpdateActivityBriefing()
    {
        int aIdx = _activitySpinner?.SelectedItemPosition ?? -1;
        if (_activityBriefingView != null)
        {
            if (aIdx >= 0 && aIdx < _activities.Count)
            {
                var brief = _activities[aIdx].Briefing;
                _activityBriefingView.Text = string.IsNullOrWhiteSpace(brief)
                    ? "No briefing text included in this activity."
                    : brief;
            }
            else
            {
                _activityBriefingView.Text = "No .act files found in this route's ACTIVITIES folder.";
            }
        }
        UpdateHeroBanner();
    }

    private void ScanSaves()
    {
        _saves.Clear();
        try
        {
            var saveDir = UserSettings.UserDataFolder;
            if (!string.IsNullOrEmpty(saveDir) && Directory.Exists(saveDir))
            {
                foreach (var sf in new DirectoryInfo(saveDir).GetFiles("*.save").OrderByDescending(f => f.LastWriteTime))
                {
                    var label = $"{IOPath.GetFileNameWithoutExtension(sf.Name)} ({sf.Length / 1024} KB)";
                    _saves.Add(new SaveEntry(label, sf.FullName));
                }
            }
        }
        catch { }

        if (_saveSpinner != null)
        {
            var names = _saves.Count > 0 ? _saves.Select(s => s.Label).ToList() : new List<string> { "(No saved games found)" };
            _saveSpinner.Adapter = new DarkSpinnerAdapter(this, names);
        }
    }

    private void DeleteSelectedSave()
    {
        int sIdx = _saveSpinner?.SelectedItemPosition ?? -1;
        if (sIdx < 0 || sIdx >= _saves.Count) return;
        try
        {
            var saveFile = _saves[sIdx].SaveFile;
            var stem = IOPath.Combine(IOPath.GetDirectoryName(saveFile) ?? "", IOPath.GetFileNameWithoutExtension(saveFile) ?? "");
            foreach (var ext in new[] { ".save", ".replay", ".txt", ".png", ".evaluation.txt" })
            {
                if (File.Exists(stem + ext)) File.Delete(stem + ext);
            }
        }
        catch { }
        ScanSaves();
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
        var intent = new Intent(this, typeof(MainActivity));
        intent.PutExtra("mode", "runactivity");

        if (_driveMode == 1)
        {
            int aIdx = _activitySpinner?.SelectedItemPosition ?? -1;
            if (aIdx < 0 || aIdx >= _activities.Count)
            {
                if (_statusBanner != null)
                {
                    _statusBanner.Text = "Select a valid activity (.act) or switch back to Explorer mode.";
                    _statusBanner.SetTextColor(Color.ParseColor("#B45309"));
                }
                return;
            }
            intent.PutExtra("launchAction", "activity");
            intent.PutExtra("activityPath", _activities[aIdx].ActFile);
        }
        else if (_driveMode == 4)
        {
            int tsIdx = _timetableSetSpinner?.SelectedItemPosition ?? -1;
            int ttIdx = _timetableSpinner?.SelectedItemPosition ?? -1;
            int trIdx = _timetableTrainSpinner?.SelectedItemPosition ?? -1;
            if (tsIdx < 0 || tsIdx >= _timetableSets.Count || ttIdx < 0 || ttIdx >= _timetables.Count || trIdx < 0 || trIdx >= _timetableTrains.Count)
            {
                if (_statusBanner != null)
                {
                    _statusBanner.Text = "No timetable train selected. Pick a route with ACTIVITIES/OPENRAILS/*.timetable_or or switch mode.";
                    _statusBanner.SetTextColor(Color.ParseColor("#B45309"));
                }
                return;
            }
            int wfIdx = (_ttWeatherFileSpinner?.SelectedItemPosition ?? 0) - 1;
            string weatherFile = (wfIdx >= 0 && wfIdx < _ttWeatherFiles.Count) ? _ttWeatherFiles[wfIdx] : string.Empty;
            string ttDesc = _timetables[ttIdx].Description ?? string.Empty;
            string trainName = _timetableTrains[trIdx].Train ?? string.Empty;

            intent.PutExtra("launchAction", "timetable");
            intent.PutExtra("timetableFile", _timetableSets[tsIdx].FilePath);
            intent.PutExtra("timetableTrain", $"{ttDesc}:{trainName}");
            intent.PutExtra("day", Math.Clamp(_dayIdx, 0, DayLabels.Length - 1).ToString());
            intent.PutExtra("season", Math.Clamp(_seasonIdx, 0, SeasonLabels.Length - 1).ToString());
            intent.PutExtra("weather", Math.Clamp(_weatherIdx, 0, WeatherLabels.Length - 1).ToString());
            intent.PutExtra("weatherFile", weatherFile);
        }
        else if (_driveMode == 2)
        {
            int sIdx = _saveSpinner?.SelectedItemPosition ?? -1;
            if (sIdx < 0 || sIdx >= _saves.Count)
            {
                if (_statusBanner != null)
                {
                    _statusBanner.Text = "No saved game found yet. Tap SYS ▾ -> SAVE F2 while driving first.";
                    _statusBanner.SetTextColor(Color.ParseColor("#B45309"));
                }
                return;
            }
            intent.PutExtra("launchAction", "resume");
            intent.PutExtra("savePath", _saves[sIdx].SaveFile);
        }
        else
        {
            int rIdx = _routeSpinner?.SelectedItemPosition ?? -1;
            int pIdx = _pathSpinner?.SelectedItemPosition ?? -1;
            int cIdx = _consistSpinner?.SelectedItemPosition ?? -1;

            if (rIdx < 0 || rIdx >= _routes.Count || pIdx < 0 || pIdx >= _paths.Count || cIdx < 0 || cIdx >= _filteredConsists.Count)
            {
                if (_statusBanner != null)
                {
                    _statusBanner.Text = "Select a valid content folder in Library & Files containing ROUTES, PATHS, and TRAINS/CONSISTS.";
                    _statusBanner.SetTextColor(Color.ParseColor("#B45309"));
                }
                SelectTab(3);
                return;
            }

            intent.PutExtra("launchAction", _driveMode == 3 ? "exploreactivity" : "explorer");
            intent.PutExtra("path", _paths[pIdx]);
            intent.PutExtra("consist", _filteredConsists[cIdx].FilePath);
            intent.PutExtra("timeOfDay", TimeValues[Math.Clamp(_timeIdx, 0, TimeValues.Length - 1)]);
            intent.PutExtra("season", Math.Clamp(_seasonIdx, 0, SeasonLabels.Length - 1).ToString());
            intent.PutExtra("weather", Math.Clamp(_weatherIdx, 0, WeatherLabels.Length - 1).ToString());
        }

        intent.PutExtra("viewingDistance", _viewingDistance);
        intent.PutExtra("viewingFov", _viewingFov);
        intent.PutExtra("dayAmbientLight", _dayAmbientLight);
        intent.PutExtra("shadows", _shadowsEnabled);
        intent.PutExtra("shadowAllShapes", _shadowAllShapes);
        intent.PutExtra("shadowResolution", _shadowResolution);
        intent.PutExtra("distantMountains", _distantMountains);
        intent.PutExtra("particles", _particlesEnabled);
        intent.PutExtra("worldObjectDensity", _worldObjectDensity);
        intent.PutExtra("wireEnabled", _wireEnabled);
        intent.PutExtra("doubleWire", _doubleWire);
        intent.PutExtra("useMstsEnv", _useMstsEnv);
        intent.PutExtra("signalLightGlow", _signalLightGlow);
        intent.PutExtra("lodViewingExtension", _lodViewingExtension);
        intent.PutExtra("soundVolume", _soundVolume);
        intent.PutExtra("soundDetailLevel", _soundDetailLevel);
        intent.PutExtra("extSoundPassThru", _extSoundPassThru);
        intent.PutExtra("advancedAdhesion", _advancedAdhesion);
        intent.PutExtra("adhesionFactor", _adhesionFactor);
        intent.PutExtra("adhesionProportional", _adhesionProportional);
        intent.PutExtra("alerter", _alerter);
        intent.PutExtra("speedControl", _speedControl);
        intent.PutExtra("graduatedRelease", _graduatedRelease);
        intent.PutExtra("breakCouplers", _breakCouplers);
        intent.PutExtra("curveSpeedDependent", _curveSpeedDependent);
        intent.PutExtra("tunnelResistance", _tunnelResistance);
        intent.PutExtra("windResistance", _windResistance);
        intent.PutExtra("hotStart", _hotStart);
        intent.PutExtra("electricHotStart", _electricHotStart);
        intent.PutExtra("noDieselStart", _noDieselStart);
        intent.PutExtra("carVibratingLevel", _carVibratingLevel);
        intent.PutExtra("brakeChargingRate", _brakeChargingRate);
        intent.PutExtra("pressureUnit", PressureUnitsValues[Math.Clamp(_pressureUnitIdx, 0, PressureUnitsValues.Length - 1)]);
        intent.PutExtra("autoSaveActive", _autoSaveActive);
        intent.PutExtra("suppressShapeWarnings", _suppressShapeWarnings);
        intent.PutExtra("dataLogger", _dataLogger);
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
        intent.PutExtra("msaaLevel", _msaaLevel);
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
