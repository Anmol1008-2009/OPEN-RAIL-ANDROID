#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CancellationTokenSource = System.Threading.CancellationTokenSource;
using CultureInfo = System.Globalization.CultureInfo;
using NumberStyles = System.Globalization.NumberStyles;
using IOPath = System.IO.Path;
using Android.App;
using Android.Content;
using Android.Content.PM;
using ColorStateList = Android.Content.Res.ColorStateList;
using Color = Android.Graphics.Color;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Widget;
using Microsoft.Xna.Framework;
using Orts.Formats.Msts;
using Orts.Formats.OR;
using Orts.Android.ConsistPreview;
using Orts.Android.Ui;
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
public class LauncherActivity : AndroidGameActivity
{
    private const string LogTag = "OpenRailsLauncher";
    private const string PrefsName = "OpenRailsLauncherPrefs";
    private const string BackupLauncherPrefsFile = "/storage/emulated/0/OpenRails/launcher_prefs.ini";

    private const string PresetBalanced30 = "Mali Balanced 30 FPS";
    private const string PresetSmooth40 = "Smooth 40 FPS";
    private const string PresetHighVisuals = "High Visuals";

    // Nav & tab hosts (mpvRx floating pill shell)
    private FrameLayout? _rootHost;
    private MpvFloatingNavBar? _floatingNavBar;
    private readonly List<LinearLayout> _navTabBoxes = new();
    private readonly List<TextView> _navTabLabels = new();
    private readonly List<View> _navIndicators = new();
    private readonly List<View> _tabPanels = new();
    private int _selectedTab;
    private bool _activityResumed;
    private bool _previewAttached;
    private bool _routeLaunchPending;
    private bool _storagePromptShown;
    private bool _hadAllFilesAccess;
    private int _scanGeneration;
    private AlertDialog? _storageDialog;

    // Top status bar views
    private TextView? _topRouteValue;
    private TextView? _topConsistValue;
    private TextView? _topVehiclesValue;
    private TextView? _topSpecValue;
    private TextView? _statusBanner;
    private TextView? _storageBadge;
    private TextView? _routeCountBadge;

    // Drive Hero views
    private ImageView? _heroThumbImg;
    private TextView? _heroThumbMono;
    private TextView? _heroKicker;
    private TextView? _heroTitle;
    private TextView? _heroSubtitle;
    private TextView? _heroDesc;
    private Button? _heroPresetPill;

    // Drive tab selectors & containers
    private readonly List<(Button Btn, int Mode)> _driveModeButtons = new();
    private LinearLayout? _explorerGridContainer;
    private LinearLayout? _activitySection;
    private LinearLayout? _timetableSection;
    private LinearLayout? _resumeSection;
    private LinearLayout? _envCard;
    private LinearLayout? _timeSection;

    private TextView? _driveRouteValue;
    private TextView? _driveRouteDescView;
    private TextView? _drivePathValue;
    private LinearLayout? _quickPathChipsRow;
    private EditText? _driveConsistSearch;
    private TextView? _driveConsistValue;
    private TextView? _driveConsistSpec;
    private LinearLayout? _quickConsistChipsRow;

    private EditText? _activitySearchInput;
    private TextView? _activityValue;
    private TextView? _activityBriefingView;
    private LinearLayout? _activityQuickList;

    private TextView? _ttSetValue;
    private TextView? _ttSheetValue;
    private TextView? _ttTrainValue;
    private TextView? _ttWeatherFileValue;
    private TextView? _ttBriefingView;
    private readonly List<Button> _dayChips = new();
    private readonly List<Button> _timeChips = new();
    private readonly List<Button> _seasonChips = new();
    private readonly List<Button> _weatherChips = new();
    private bool _syncingConsistSearch;

    private LinearLayout? _savesListContainer;

    // Consist Studio views
    private ConsistPreviewView? _builderPreview;
    private EditText? _studioConsistSearch;
    private global::Android.Widget.ListView? _studioConsistListView;
    private StudioConsistAdapter? _studioConsistAdapter;
    private EditText? _builderNameInput;
    private EditText? _builderStockSearch;
    private TextView? _builderStockValue;
    private TextView? _builderSummaryView;
    private TextView? _builderPreviewStatusView;
    private LinearLayout? _builderItemsContainer;
    private string? _selectedBuilderCarId;
    private int _builderTypeFilter = 0; // 0 = All, 1 = Locos, 2 = Wagons
    private bool _builderAddFlipped;
    private bool _builderPreviewMaximized;

    // Routes tab views
    private EditText? _routeSearchInput;
    private int _routeElectrifiedFilter = 0; // 0 = All, 1 = Electrified, 2 = Non-Electrified
    private readonly List<Button> _routeFilterButtons = new();
    private Button? _routesModeCatalogBtn;
    private Button? _routesModeStorageBtn;
    private LinearLayout? _routesCatalogContainer;
    private ScrollView? _routesStorageContainer;
    private global::Android.Widget.ListView? _routesListView;
    private RouteCardsAdapter? _routeCardsAdapter;
    private LinearLayout? _foldersListContainer;
    private Button? _grantStorageBtn;

    // Settings tab sync hooks
    private TextView? _profileBadge;
    private Action? _refreshSettingsUi;

    // Data collections
    private readonly ConsistMetricsCache _metricsCache = new();
    private CancellationTokenSource? _metricsCts;

    private readonly List<RouteEntry> _routes = new();
    private readonly List<RouteEntry> _filteredRoutes = new();
    private readonly List<ConsistEntry> _consists = new();
    private readonly List<ConsistEntry> _filteredConsists = new();
    private readonly List<StockEntry> _allStock = new();
    private readonly List<StockEntry> _filteredStock = new();
    private readonly List<BuilderCarItem> _builderCars = new();
    private readonly List<string> _paths = new();
    private readonly List<ActivityEntry> _activities = new();
    private readonly List<ActivityEntry> _filteredActivities = new();
    private readonly List<TimetableSetEntry> _timetableSets = new();
    private readonly List<TimetableFileLite> _timetables = new();
    private readonly List<TimetableFileLite.TrainInformation> _timetableTrains = new();
    private readonly List<string> _ttWeatherFiles = new();
    private readonly List<SaveEntry> _saves = new();

    // Direct selection indices (replacing desktop Spinners)
    private int _selectedRouteIdx = -1;
    private int _selectedPathIdx = -1;
    private int _selectedConsistIdx = -1;
    private int _selectedActivityIdx = -1;
    private int _selectedTimetableSetIdx = -1;
    private int _selectedTimetableIdx = -1;
    private int _selectedTimetableTrainIdx = -1;
    private int _selectedTtWeatherFileIdx = 0; // 0 = Season & Weather
    private int _selectedSaveIdx = -1;
    private int _selectedStockIdx = -1;

    private int _driveMode = 0; // 0 = Explore, 1 = Activity, 2 = Resume Save, 3 = Explore+ AI, 4 = Timetable
    private int _dayIdx = 0;
    private string _lastRouteDir = string.Empty;
    private string _lastPathFile = string.Empty;
    private string _lastConsistFile = string.Empty;

    // Persisted settings (passed 1:1 to MainActivity)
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
    private bool _modelInstancing = true;
    private bool _performanceTuner = true;
    private int _performanceTarget = 30;
    private bool _lock60Hz = true;
    private bool _showTelemetry = true;
    private int _lodBias = -35;
    private bool _cullTrainDetails = true;
    private int _textureMode = 2;
    private int _maxTextureSize = 2048;
    private int _textureBudgetMb = 500;
    private float _forestDensity = 0.75f;
    private int _shadowMapCount = 1;
    private int _shadowMapDistance = 1500;
    private int _particleLimit = 60;
    private bool _aggressiveTrainCulling = false;
    private int _trainCullDistance = 75;
    private bool _disableWaterReflections = false;
    private bool _simplifyShaderVariants = false;
    private int _maxTrackLODs = 0;
    private bool _tightTrackCulling = false;
    private string _graphicsProfile = PresetBalanced30;
    private bool _applyingProfile = false;
    private int _timeIdx = 1;
    private int _seasonIdx = 1;
    private int _weatherIdx = 0;
    private int _unitsIdx = 0;

    private static readonly string[] DayLabels = { "Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun" };
    private static readonly string[] TimeValues = { "06:30", "12:00", "18:30", "22:00" };
    private static readonly string[] TimeLabels = { "06:30 Dawn", "12:00 Noon", "18:30 Sunset", "22:00 Night" };
    private static readonly string[] SeasonLabels = { "Spring", "Summer", "Autumn", "Winter" };
    private static readonly string[] WeatherLabels = { "Clear", "Snow", "Rain" };
    private static readonly string[] UnitsValues = { "Player", "Metric", "US", "UK" };
    private static readonly string[] PressureUnitsValues = { "Automatic", "bar", "PSI", "inHg", "kgf/cm²" };

    internal sealed record RouteEntry(
        string Name,
        string RouteDir,
        string Description,
        bool IsElectrified,
        string? GraphicFile,
        string? LoadingScreenFile,
        int PathCount,
        int ActivityCount);

    internal sealed record ConsistEntry(string DisplayName, string FilePath, string RawName);

    private sealed class StockEntry
    {
        public string DisplayName { get; init; } = "";
        public string BaseName { get; init; } = "";
        public string FolderName { get; init; } = "";
        public string RootDir { get; init; } = "";
        public bool IsEngine { get; init; }
    }

    private sealed class BuilderCarItem
    {
        public string DisplayName { get; init; } = "";
        public string BaseName { get; init; } = "";
        public string FolderName { get; init; } = "";
        public string RootDir { get; init; } = "";
        public bool IsEngine { get; init; }
        public bool Flip { get; set; }
        public string PreviewId { get; } = Guid.NewGuid().ToString("N");
    }

    private sealed record ActivityEntry(string Name, string ActFile, string Briefing);
    private sealed record TimetableSetEntry(string Description, string FilePath, List<TimetableFileLite> Timetables);
    private sealed record SaveEntry(string Label, string SaveFile);

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        // M3 Expressive platform theme (ui/11): must be set before the theme engine
        // and ANY view construction so official Material Components resolve their
        // theme attributes (color roles, shapes, typography) from Material3.
        SetTheme(Resource.Style.LauncherM3Theme);
        ORTS.Common.CrashLogger.Install();
        MpvThemeEngine.Init(this);
        ControlLayoutPreferences.Load(this);
        Window?.SetStatusBarColor(MpvThemeEngine.Current.Background);
        Window?.SetNavigationBarColor(MpvThemeEngine.Current.Background);
        LoadPrefs();
        _hadAllFilesAccess = AndroidStorageHelper.HasAllFilesAccess();
        try
        {
            BuildUi();
            HideSystemUi();
            RefreshStorageStatus();
            ScanContent();
        }
        catch (Exception ex)
        {
            Log.Error(LogTag, $"Launcher OnCreate crash: {ex}");
            try
            {
                Directory.CreateDirectory("/storage/emulated/0/OpenRails");
                File.WriteAllText("/storage/emulated/0/OpenRails/launcher_crash.log", $"{DateTime.Now:O}\n{ex}\n");
            }
            catch { }
            throw;
        }
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus)
            HideSystemUi();
    }

    private void HideSystemUi()
    {
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(30) && Window?.DecorView != null)
            {
                if (!OperatingSystem.IsAndroidVersionAtLeast(35))
                {
#pragma warning disable CA1422
                    Window.SetDecorFitsSystemWindows(false);
#pragma warning restore CA1422
                }
                var controller = Window.InsetsController;
                if (controller != null)
                {
                    controller.SetSystemBarsAppearance(0, (int)WindowInsetsControllerAppearance.LightStatusBars);
                    controller.Hide(WindowInsets.Type.StatusBars() | WindowInsets.Type.NavigationBars());
                    controller.SystemBarsBehavior = (int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
                }
            }
            else if (Window?.DecorView != null)
            {
#pragma warning disable CA1422
                Window.DecorView.SystemUiVisibility = (StatusBarVisibility)(
                    SystemUiFlags.ImmersiveSticky |
                    SystemUiFlags.HideNavigation |
                    SystemUiFlags.Fullscreen |
                    SystemUiFlags.LayoutHideNavigation |
                    SystemUiFlags.LayoutFullscreen |
                    SystemUiFlags.LayoutStable);
#pragma warning restore CA1422
            }
        }
        catch { }
    }

    protected override void OnPause()
    {
        _activityResumed = false;
        DetachBuilderPreview();
        base.OnPause();
        SavePrefs();
    }

    protected override void OnStop()
    {
        _activityResumed = false;
        DetachBuilderPreview();
        base.OnStop();
    }

    protected override void OnResume()
    {
        base.OnResume();
        HideSystemUi();
        _activityResumed = true;
        _routeLaunchPending = false;
        SyncBuilderPreviewLifecycle();
        RefreshStorageStatus();
        ScanSaves();
        UpdateAllStatusDisplays();
        CheckLastDebugLogError();
        MaybePromptStorageOnResume();
    }

    private void MaybePromptStorageOnResume()
    {
        bool hasAccess = AndroidStorageHelper.HasAllFilesAccess();
        if (hasAccess && _hadAllFilesAccess) return;
        if (_storageDialog != null || _storagePromptShown) return;
        if (!hasAccess)
        {
            _storagePromptShown = true;
            ShowStoragePrompt(force: false);
        }
        else
        {
            _hadAllFilesAccess = true;
            ScanContent();
        }
    }

    protected override void OnDestroy()
    {
        _activityResumed = false;
        _metricsCts?.Cancel();
        DetachBuilderPreview();
        _metricsCache.ClearAll();
        try { _storageDialog?.Dismiss(); } catch { }
        _storageDialog = null;
        base.OnDestroy();
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);

        if (requestCode == AndroidStorageHelper.RequestManageAllFiles)
        {
            try { _storageDialog?.Dismiss(); } catch { }
            _storageDialog = null;
            bool nowHas = AndroidStorageHelper.HasAllFilesAccess();
            _hadAllFilesAccess = nowHas;
            _storagePromptShown = true;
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

    private void CheckLastDebugLogError()
    {
        try
        {
            const string logPath = "/storage/emulated/0/OpenRails/android_debug.log";
            if (File.Exists(logPath) && _statusBanner != null)
            {
                var errLine = File.ReadLines(logPath).LastOrDefault(l => l.StartsWith("Error:", StringComparison.Ordinal));
                if (!string.IsNullOrEmpty(errLine))
                {
                    _statusBanner.Text = "Last run error: " + errLine;
                    _statusBanner.SetTextColor(Color.ParseColor(LauncherTheme.AccentRed));
                }
            }
        }
        catch { }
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
        _modelInstancing = p.GetBoolean("modelInstancing", true);
        _performanceTuner = p.GetBoolean("performanceTuner", true);
        _performanceTarget = p.GetInt("performanceTarget", 30);
        _lock60Hz = p.GetBoolean("lock60Hz", true);
        _showTelemetry = p.GetBoolean("showTelemetry", true);
        _lodBias = p.GetInt("lodBias", -35);
        _cullTrainDetails = p.GetBoolean("cullTrainDetails", true);
        _textureMode = Math.Clamp(p.GetInt("textureMode", 2), 0, 2);
        _maxTextureSize = p.GetInt("maxTextureSize", 2048);
        _textureBudgetMb = p.GetInt("textureBudgetMb", 500);
        _forestDensity = p.GetFloat("forestDensity", 0.75f);
        _shadowMapCount = p.GetInt("shadowMapCount", 1);
        _shadowMapDistance = p.GetInt("shadowMapDistance", 1500);
        _particleLimit = p.GetInt("particleLimit", 60);
        _aggressiveTrainCulling = p.GetBoolean("aggressiveTrainCulling", false);
        _trainCullDistance = p.GetInt("trainCullDistance", 75);
        _disableWaterReflections = p.GetBoolean("disableWaterReflections", false);
        _simplifyShaderVariants = p.GetBoolean("simplifyShaderVariants", false);
        _maxTrackLODs = 0;
        _tightTrackCulling = false;

        var rawProfile = p.GetString("graphicsProfile", PresetBalanced30) ?? PresetBalanced30;
        _graphicsProfile = rawProfile switch
        {
            "Medium" => PresetBalanced30,
            "High" or "Ultra" => PresetHighVisuals,
            "Low-End" => PresetSmooth40,
            _ => rawProfile
        };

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
        if (_selectedRouteIdx >= 0 && _selectedRouteIdx < _routes.Count)
            e.PutString("lastRouteDir", _routes[_selectedRouteIdx].RouteDir);
        if (_selectedPathIdx >= 0 && _selectedPathIdx < _paths.Count)
            e.PutString("lastPathFile", _paths[_selectedPathIdx]);
        if (_selectedConsistIdx >= 0 && _selectedConsistIdx < _filteredConsists.Count)
            e.PutString("lastConsistFile", _filteredConsists[_selectedConsistIdx].FilePath);
        e.PutFloat("renderScale", _renderScale);
        e.PutInt("upscaleMode", _upscaleMode);
        e.PutFloat("fsrSharpness", _fsrSharpness);
        e.PutInt("maxAnisotropy", _maxAnisotropy);
        e.PutFloat("mipBias", _mipBias);
        e.PutBoolean("modelInstancing", _modelInstancing);
        e.PutBoolean("performanceTuner", _performanceTuner);
        e.PutInt("performanceTarget", _performanceTarget);
        e.PutBoolean("lock60Hz", _lock60Hz);
        e.PutBoolean("showTelemetry", _showTelemetry);
        e.PutInt("lodBias", _lodBias);
        e.PutBoolean("cullTrainDetails", _cullTrainDetails);
        e.PutInt("textureMode", _textureMode);
        e.PutInt("maxTextureSize", _maxTextureSize);
        e.PutInt("textureBudgetMb", _textureBudgetMb);
        e.PutFloat("forestDensity", _forestDensity);
        e.PutInt("shadowMapCount", _shadowMapCount);
        e.PutInt("shadowMapDistance", _shadowMapDistance);
        e.PutInt("particleLimit", _particleLimit);
        e.PutBoolean("aggressiveTrainCulling", _aggressiveTrainCulling);
        e.PutInt("trainCullDistance", _trainCullDistance);
        e.PutBoolean("disableWaterReflections", _disableWaterReflections);
        e.PutBoolean("simplifyShaderVariants", _simplifyShaderVariants);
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

    // -----------------------------------------------------------------------
    // UI Construction (Dark Rail-Sim Landscape Layout, >=48dp touch targets)
    // -----------------------------------------------------------------------

    private void BuildUi()
    {
        // Clear dynamic widget collections so live radial theme rebuilds never duplicate entries.
        _tabPanels.Clear();
        _driveModeButtons.Clear();
        _dayChips.Clear();
        _timeChips.Clear();
        _seasonChips.Clear();
        _weatherChips.Clear();
        _routeFilterButtons.Clear();
        _navTabBoxes.Clear();
        _navTabLabels.Clear();
        _navIndicators.Clear();

        var p = MpvThemeEngine.Current;
        Window?.SetStatusBarColor(p.Background);
        Window?.SetNavigationBarColor(p.Background);

        _rootHost = new FrameLayout(this);
        _rootHost.Background = LauncherTheme.CreateRootCanvasDrawable();

        var stage = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
            LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
        };
        stage.SetPadding(Dp(16), Dp(10), Dp(16), 0);

        BuildTopStatusBar(stage);

        _statusBanner = MpvComponents.MakeText(
            this,
            "Ready — select your route, path, and consist.",
            11.5f,
            p.OnSurfaceVariant,
            MpvThemeEngine.BodyMedium);
        _statusBanner.SetSingleLine(true);
        _statusBanner.Ellipsize = TextUtils.TruncateAt.End;
        _statusBanner.SetPadding(Dp(4), Dp(4), Dp(4), Dp(6));
        stage.AddView(_statusBanner);

        var panelStack = new FrameLayout(this)
        {
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f)
        };

        // Tab 0: Unified Drive (Route + Path + Consist + Activity/Timetable/Explore/Resume + Env)
        panelStack.AddView(BuildDriveTab());

        // Tab 1: Consist Studio (3D Preview + Builder)
        panelStack.AddView(BuildConsistStudioTab());

        // Tab 2: Settings (Presets, Appearance/Themes, In-Game Controls, Rendering, Physics)
        panelStack.AddView(BuildSettingsTab());

        // Tab 3: About (Exact mpvRx About layout + Storage & Logs diagnostics)
        var aboutView = MpvAboutView.Build(
            this,
            onOpenThemes: () => MpvThemePickerSheet.Show(this, _rootHost!, RebuildUiAfterThemeChange),
            onOpenStorage: OpenStorageToolsSheet,
            onOpenLastError: () =>
            {
                CheckLastDebugLogError();
                if (_statusBanner != null) ShowToast(_statusBanner.Text ?? "Log checked.");
            });
        aboutView.LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
        _tabPanels.Add(aboutView);
        panelStack.AddView(aboutView);

        stage.AddView(panelStack);
        _rootHost.AddView(stage);

        // Signature mpvRx Floating Translucent Pill Bottom Navigation Bar
        var navItems = new[]
        {
            new MpvFloatingNavBar.NavItem("Drive", Resource.Drawable.ic_mpvrx_train),
            new MpvFloatingNavBar.NavItem("Studio", Resource.Drawable.ic_mpvrx_layers),
            new MpvFloatingNavBar.NavItem("Settings", Resource.Drawable.ic_mpvrx_tune),
            new MpvFloatingNavBar.NavItem("About", Resource.Drawable.ic_mpvrx_info),
        };
        _floatingNavBar = new MpvFloatingNavBar(this, navItems, _selectedTab, SelectTab);
        var navLp = new FrameLayout.LayoutParams(
            Math.Min(Dp(460), (Resources?.DisplayMetrics?.WidthPixels ?? 1280) - Dp(28)),
            Dp(56),
            GravityFlags.Bottom | GravityFlags.CenterHorizontal)
        {
            BottomMargin = Dp(28)
        };
        _rootHost.AddView(_floatingNavBar, navLp);

        // Apply system-bar & display-cutout insets so the gesture nav pill never overlaps the floating bar.
        _rootHost.SetOnApplyWindowInsetsListener(new LauncherInsetsListener(this, stage, _floatingNavBar));

        SetContentView(_rootHost);
        if (OperatingSystem.IsAndroidVersionAtLeast(20))
            _rootHost.RequestApplyInsets();
        SelectTab(Math.Clamp(_selectedTab, 0, Math.Max(0, _tabPanels.Count - 1)));
    }

    private sealed class LauncherInsetsListener : Java.Lang.Object, View.IOnApplyWindowInsetsListener
    {
        private readonly Context _ctx;
        private readonly View _stage;
        private readonly View _navBar;

        public LauncherInsetsListener(Context ctx, View stage, View navBar)
        {
            _ctx = ctx;
            _stage = stage;
            _navBar = navBar;
        }

        public WindowInsets OnApplyWindowInsets(View? v, WindowInsets? insets)
        {
            if (insets == null) return insets!;

            int left = 0, top = 0, right = 0, bottom = 0;
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                var sys = insets.GetInsets(WindowInsets.Type.SystemBars() | WindowInsets.Type.DisplayCutout());
                left = sys.Left;
                top = sys.Top;
                right = sys.Right;
                bottom = sys.Bottom;
            }
            else
            {
#pragma warning disable CA1422
                left = insets.SystemWindowInsetLeft;
                top = insets.SystemWindowInsetTop;
                right = insets.SystemWindowInsetRight;
                bottom = insets.SystemWindowInsetBottom;
#pragma warning restore CA1422
            }

            // Keep the floating bar sleek when sticky immersive mode hides the Android nav bar (bottom == 0),
            // while still clearing the gesture pill/bar if transiently shown or on OEMs that keep it visible.
            int navBottom = bottom > 0 ? bottom + MpvThemeEngine.Dp(_ctx, 12) : MpvThemeEngine.Dp(_ctx, 14);
            if (_navBar.LayoutParameters is FrameLayout.LayoutParams nlp && nlp.BottomMargin != navBottom)
            {
                nlp.BottomMargin = navBottom;
                _navBar.LayoutParameters = nlp;
            }

            int padL = left + MpvThemeEngine.Dp(_ctx, 16);
            int padT = top + MpvThemeEngine.Dp(_ctx, 10);
            int padR = right + MpvThemeEngine.Dp(_ctx, 16);
            int padB = bottom;
            _stage.SetPadding(padL, padT, padR, padB);

            return insets;
        }
    }

    private void RebuildUiAfterThemeChange()
    {
        int prevTab = _selectedTab;
        DetachBuilderPreview();
        BuildUi();
        _selectedTab = Math.Clamp(prevTab, 0, Math.Max(0, _tabPanels.Count - 1));
        SelectTab(_selectedTab);
        RefreshStorageStatus();
        RefreshDriveModeUi();
        RefreshEnvAndDayChips();
        UpdateAllStatusDisplays();
    }

    private void BuildTopStatusBar(LinearLayout stage)
    {
        var p = MpvThemeEngine.Current;
        var topRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        topRow.SetGravity(GravityFlags.CenterVertical);
        topRow.SetPadding(0, Dp(2), 0, Dp(6));
        topRow.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);

        // Brand Wordmark (exact mpvRx BrowserTopBar feel)
        var iconTile = new FrameLayout(this)
        {
            LayoutParameters = new LinearLayout.LayoutParams(Dp(38), Dp(38)) { RightMargin = Dp(10) }
        };
        iconTile.Background = MpvShapes.Rounded(this, p.PrimaryContainer, 12f, MpvThemeEngine.WithAlpha(p.Primary, 0.35f), 1f);
        var logoIcon = new ImageView(this);
        logoIcon.SetImageResource(Resource.Drawable.ic_launcher);
        logoIcon.SetScaleType(ImageView.ScaleType.CenterCrop);
        logoIcon.LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent);
        iconTile.AddView(logoIcon);
        topRow.AddView(iconTile);

        var brandCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        brandCol.SetPadding(0, 0, Dp(12), 0);
        var wordmark = MpvComponents.MakeText(this, "OpenRails", 20f, p.Primary, MpvThemeEngine.DisplayBlack);
        brandCol.AddView(wordmark);
        _routeCountBadge = MpvComponents.MakeText(this, "0 routes · 0 consists", 10.5f, p.OnSurfaceVariant, MpvThemeEngine.BodyMedium, tabular: true);
        brandCol.AddView(_routeCountBadge);
        topRow.AddView(brandCol);

        // Live active route/consist compact pill bar (center)
        var bar = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        bar.Background = MpvShapes.Rounded(this, p.SurfaceContainer, MpvShapes.PillDp, MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.28f), 1f);
        bar.SetPadding(Dp(12), Dp(5), Dp(12), Dp(5));
        bar.SetGravity(GravityFlags.CenterVertical);
        bar.LayoutParameters = new LinearLayout.LayoutParams(0, Dp(42), 1f) { RightMargin = Dp(10) };

        LinearLayout MakeSlot(string label, out TextView valView, float weight, Color valColor, Action? onTap = null)
        {
            var col = new LinearLayout(this) { Orientation = Orientation.Vertical };
            col.SetGravity(GravityFlags.CenterVertical);
            col.SetPadding(Dp(6), 0, Dp(6), 0);
            col.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, weight);
            col.AddView(MpvComponents.MakeText(this, label, 8.5f, p.OnSurfaceVariant, MpvThemeEngine.BodyBold));
            valView = MpvComponents.MakeText(this, "—", 11.5f, valColor, MpvThemeEngine.BodySemiBold, tabular: true);
            valView.SetSingleLine(true);
            valView.Ellipsize = TextUtils.TruncateAt.End;
            col.AddView(valView);
            if (onTap != null)
            {
                col.Clickable = true;
                col.Focusable = true;
                col.Click += (_, _) => onTap();
            }
            return col;
        }

        View MakeSep()
        {
            var v = new View(this) { LayoutParameters = new LinearLayout.LayoutParams(Math.Max(1, Dp(1)), Dp(20)) };
            v.SetBackgroundColor(MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.28f));
            return v;
        }

        bar.AddView(MakeSlot("ROUTE", out _topRouteValue, 1.25f, p.OnSurface, () => OpenRoutesCatalogSheet()));
        bar.AddView(MakeSep());
        bar.AddView(MakeSlot("CONSIST", out _topConsistValue, 1.35f, p.Primary, () => SelectTab(1)));
        bar.AddView(MakeSep());
        bar.AddView(MakeSlot("STOCK", out _topVehiclesValue, 0.75f, p.Secondary));
        bar.AddView(MakeSep());
        bar.AddView(MakeSlot("SPEC", out _topSpecValue, 0.85f, p.Success));
        topRow.AddView(bar);

        // Trailing Circular mpvRx Action Icons
        var themeBtn = MpvComponents.MakeCircleIconButton(this, Resource.Drawable.ic_mpvrx_palette, 40, 20, glass: true, p.Primary, null, () =>
            MpvThemePickerSheet.Show(this, _rootHost!, RebuildUiAfterThemeChange));
        if (themeBtn.LayoutParameters is LinearLayout.LayoutParams tlp) tlp.RightMargin = Dp(6);
        topRow.AddView(themeBtn);

        var folderBtn = MpvComponents.MakeCircleIconButton(this, Resource.Drawable.ic_mpvrx_folder, 40, 19, glass: true, p.OnSurface, null, OpenStorageToolsSheet);
        if (folderBtn.LayoutParameters is LinearLayout.LayoutParams flp) flp.RightMargin = Dp(6);
        topRow.AddView(folderBtn);

        var scanBtn = MpvComponents.MakeCircleIconButton(this, Resource.Drawable.ic_mpvrx_refresh, 40, 20, glass: true, p.OnSurface, null, () =>
        {
            RefreshStorageStatus();
            ScanContent();
            ShowToast("Rescanned routes & consists");
        });
        if (scanBtn.LayoutParameters is LinearLayout.LayoutParams slp) slp.RightMargin = Dp(6);
        topRow.AddView(scanBtn);

        var gearBtn = MpvComponents.MakeCircleIconButton(this, Resource.Drawable.ic_mpvrx_settings, 40, 20, glass: true, p.OnSurface, null, () => SelectTab(2));
        topRow.AddView(gearBtn);

        // Keep _storageBadge initialized invisibly so existing RefreshStorageStatus updates it safely
        _storageBadge = MpvComponents.MakeText(this, "Checking storage...", 10.5f, p.OnSurfaceVariant, MpvThemeEngine.BodyMedium);

        stage.AddView(topRow);
    }

    private void OpenRoutesCatalogSheet()
    {
        if (_routes.Count == 0)
        {
            OpenStorageToolsSheet();
            return;
        }
        var p = MpvThemeEngine.Current;
        var container = new LinearLayout(this) { Orientation = Orientation.Vertical };
        Dialog? dlg = null;

        var searchPill = MpvComponents.MakeSearchPill(this, "Search routes (Mumbai, Delhi, Konkan...)", out var search);
        container.AddView(searchPill);

        var filterRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        filterRow.SetPadding(0, 0, 0, Dp(8));
        var filterChips = new List<(Button Btn, int Val)>();
        var list = new List<RouteEntry>();
        var listView = new global::Android.Widget.ListView(this)
        {
            DividerHeight = Dp(6),
            Divider = new ColorDrawable(Color.Transparent),
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(260))
        };

        void ReloadList()
        {
            string q = search.Text?.Trim() ?? string.Empty;
            list.Clear();
            foreach (var r in _routes)
            {
                bool matchFilter = _routeElectrifiedFilter == 0 ||
                    (_routeElectrifiedFilter == 1 && r.IsElectrified) ||
                    (_routeElectrifiedFilter == 2 && !r.IsElectrified);
                bool matchQ = string.IsNullOrEmpty(q) || r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || r.Description.Contains(q, StringComparison.OrdinalIgnoreCase);
                if (matchFilter && matchQ) list.Add(r);
            }
            listView.Adapter = new RouteCatalogSheetAdapter(this, list, _selectedRouteIdx >= 0 && _selectedRouteIdx < _routes.Count ? _routes[_selectedRouteIdx] : null);
        }

        foreach (var (lbl, val) in new[] { ("All", 0), ("Electrified", 1), ("Diesel / Non-AC", 2) })
        {
            int cap = val;
            var btn = LauncherTheme.MakeChipButton(this, lbl, _routeElectrifiedFilter == cap, LauncherTheme.AccentCyan, 38);
            filterChips.Add((btn, cap));
            btn.Click += (_, _) =>
            {
                _routeElectrifiedFilter = cap;
                foreach (var (b, v) in filterChips)
                    LauncherTheme.StyleChipButton(this, b, _routeElectrifiedFilter == v, LauncherTheme.AccentCyan);
                ReloadList();
            };
            filterRow.AddView(btn);
        }
        container.AddView(filterRow);
        container.AddView(listView);

        search.TextChanged += (_, _) => ReloadList();
        listView.ItemClick += (_, e) =>
        {
            if (e.Position >= 0 && e.Position < list.Count)
            {
                int orig = _routes.IndexOf(list[e.Position]);
                if (orig >= 0) SelectRouteIndex(orig);
                dlg?.Dismiss();
            }
        };

        ReloadList();
        dlg = MpvComponents.ShowExpressiveSheet(this, "Route Catalog", container, $"{_routes.Count} installed routes", maxHeightPercent: 86);
    }

    private sealed class RouteCatalogSheetAdapter : BaseAdapter<RouteEntry>
    {
        private readonly Context _ctx;
        private readonly List<RouteEntry> _items;
        private readonly RouteEntry? _active;
        public RouteCatalogSheetAdapter(Context ctx, List<RouteEntry> items, RouteEntry? active)
        {
            _ctx = ctx; _items = items; _active = active;
        }
        public override int Count => _items.Count;
        public override RouteEntry this[int position] => _items[position];
        public override long GetItemId(int position) => position;
        public override View GetView(int position, View? convertView, ViewGroup? parent)
        {
            var p = MpvThemeEngine.Current;
            var r = _items[position];
            bool selected = _active != null && r.RouteDir == _active.RouteDir;
            var row = new LinearLayout(_ctx) { Orientation = Orientation.Horizontal };
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetPadding(MpvThemeEngine.Dp(_ctx, 14), MpvThemeEngine.Dp(_ctx, 10), MpvThemeEngine.Dp(_ctx, 14), MpvThemeEngine.Dp(_ctx, 10));
            row.Background = MpvShapes.Rounded(_ctx, selected ? MpvThemeEngine.WithAlpha(p.Primary, 0.18f) : p.SurfaceContainer, 18f,
                selected ? p.Primary : MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.25f), selected ? 1.5f : 1f);

            var mono = MpvComponents.MakeText(_ctx, ConsistMetricsCache.GetRouteMonogram(r.Name), 13f, Color.White, MpvThemeEngine.DisplayBold);
            mono.Gravity = GravityFlags.Center;
            mono.Background = ConsistMetricsCache.CreateRouteBadgeDrawable(_ctx, r.Name, r.IsElectrified);
            mono.LayoutParameters = new LinearLayout.LayoutParams(MpvThemeEngine.Dp(_ctx, 44), MpvThemeEngine.Dp(_ctx, 44)) { RightMargin = MpvThemeEngine.Dp(_ctx, 12) };
            row.AddView(mono);

            var col = new LinearLayout(_ctx) { Orientation = Orientation.Vertical };
            col.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
            col.AddView(MpvComponents.MakeText(_ctx, r.Name, 14f, selected ? p.Primary : p.OnSurface, MpvThemeEngine.BodyBold));
            col.AddView(MpvComponents.MakeText(_ctx, $"{(r.IsElectrified ? "Electrified" : "Non-Electrified")} · {r.PathCount} paths · {r.ActivityCount} activities", 11.5f, p.OnSurfaceVariant, MpvThemeEngine.BodyRegular));
            row.AddView(col);
            if (selected) row.AddView(MpvComponents.MakeIcon(_ctx, Resource.Drawable.ic_mpvrx_check, 20, p.Primary));
            return row;
        }
    }

    private void OpenStorageToolsSheet()
    {
        var p = MpvThemeEngine.Current;
        var scroll = new ScrollView(this) { FillViewport = true };
        var body = new LinearLayout(this) { Orientation = Orientation.Vertical };

        var group = MpvComponents.MakeConnectedGroup(this);
        string accessStatus = AndroidStorageHelper.HasAllFilesAccess() ? "Granted — full access to /OpenRails" : "Required to scan routes & consists";
        group.AddView(MpvComponents.MakeListRow(this, Resource.Drawable.ic_mpvrx_folder, "All Files Access", accessStatus, out _, showChevron: true,
            onClick: () => AndroidStorageHelper.RequestAllFilesAccess(this)));
        group.AddView(MpvComponents.MakeListRow(this, Resource.Drawable.ic_mpvrx_add, "Add Content Folder", "Pick an MSTS / Open Rails Train Simulation directory", out _, showChevron: true,
            onClick: () => AndroidStorageHelper.OpenFolderPicker(this)));
        group.AddView(MpvComponents.MakeListRow(this, Resource.Drawable.ic_mpvrx_refresh, "Rescan Content", "Reload routes, consists, activities & timetables", out _, showChevron: true,
            onClick: () => { RefreshStorageStatus(); ScanContent(); ShowToast("Content rescanned"); }));
        group.AddView(MpvComponents.MakeListRow(this, Resource.Drawable.ic_mpvrx_delete, "Clear Texture Cache", "Free disk space used by cached .ace/.dds textures", out _, showChevron: true,
            onClick: () =>
            {
                try
                {
                    var cacheDir = IOPath.Combine(CacheDir?.AbsolutePath ?? string.Empty, "tex_cache");
                    if (!string.IsNullOrEmpty(cacheDir) && Directory.Exists(cacheDir)) Directory.Delete(cacheDir, true);
                    ShowToast("Texture disk cache cleared.");
                }
                catch { }
            }));
        group.AddView(MpvComponents.MakeListRow(this, Resource.Drawable.ic_mpvrx_warning, "Clear Debug Log", "Truncate android_debug.log", out _, showChevron: true,
            onClick: () =>
            {
                try
                {
                    const string logPath = "/storage/emulated/0/OpenRails/android_debug.log";
                    if (File.Exists(logPath)) File.WriteAllText(logPath, string.Empty);
                    ShowToast("Debug log cleared.");
                }
                catch { }
            }));
        group.AddView(MpvComponents.MakeListRow(this, Resource.Drawable.ic_mpvrx_speed, "60 FPS GL Test", "Run lightweight blank MonoGame render benchmark", out _, showChevron: true,
            onClick: LaunchBlankTest));
        MpvComponents.ApplyConnectedCorners(this, group);
        body.AddView(group);

        var folders = AndroidStorageHelper.GetSavedContentFolders(this);
        if (folders.Count > 0)
        {
            body.AddView(MpvComponents.MakeSectionHeader(this, "Active Content Folders", $"{folders.Count}", topMarginDp: 10));
            var fGroup = MpvComponents.MakeConnectedGroup(this);
            foreach (var f in folders)
                fGroup.AddView(MpvComponents.MakeListRow(this, Resource.Drawable.ic_mpvrx_route, f, Directory.Exists(f) ? "Available" : "Missing", out _, showChevron: false));
            MpvComponents.ApplyConnectedCorners(this, fGroup);
            body.AddView(fGroup);
        }

        scroll.AddView(body);
        MpvComponents.ShowExpressiveSheet(this, "Storage & Tools", scroll, GetDeviceRamText(), maxHeightPercent: 84);
    }

    // -----------------------------------------------------------------------
    // TAB 0: DRIVE (Unified Official-Open-Rails Style: Route + Consist + Mode + Env + Hero)
    // -----------------------------------------------------------------------

    private View BuildDriveTab()
    {
        var scroll = new ScrollView(this)
        {
            FillViewport = true,
            LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
        };
        var panel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        panel.SetPadding(0, 0, Dp(2), Dp(12));

        // Hero Dispatch Card
        var hero = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var heroBg = new GradientDrawable(
            GradientDrawable.Orientation.TlBr,
            new[] { Color.ParseColor("#18273B").ToArgb(), Color.ParseColor("#121D2D").ToArgb() });
        heroBg.SetCornerRadius(Dp(18));
        heroBg.SetStroke(Dp(1), Color.ParseColor(LauncherTheme.BorderStrong));
        hero.Background = heroBg;
        if (OperatingSystem.IsAndroidVersionAtLeast(21))
            hero.Elevation = Dp(3);
        hero.SetPadding(Dp(16), Dp(14), Dp(16), Dp(14));
        hero.SetGravity(GravityFlags.CenterVertical);
        hero.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            BottomMargin = Dp(12)
        };

        // Route Thumbnail inside Hero
        var thumbFrame = new FrameLayout(this)
        {
            LayoutParameters = new LinearLayout.LayoutParams(Dp(96), Dp(72)) { RightMargin = Dp(14) }
        };
        _heroThumbMono = new TextView(this)
        {
            Text = "OR",
            TextSize = 20f,
            Gravity = GravityFlags.Center,
            LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
        };
        _heroThumbMono.SetTextColor(Color.ParseColor(LauncherTheme.TextPrimary));
        _heroThumbMono.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        _heroThumbMono.Background = ConsistMetricsCache.CreateRouteBadgeDrawable(this, "OR", true);
        thumbFrame.AddView(_heroThumbMono);

        _heroThumbImg = new ImageView(this)
        {
            Visibility = ViewStates.Gone,
            LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
        };
        _heroThumbImg.SetScaleType(ImageView.ScaleType.CenterCrop);
        thumbFrame.AddView(_heroThumbImg);
        hero.AddView(thumbFrame);

        var heroCenter = new LinearLayout(this) { Orientation = Orientation.Vertical };
        heroCenter.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(14) };

        _heroKicker = new TextView(this) { Text = "EXPLORE ROUTE", TextSize = 11f };
        _heroKicker.SetTextColor(Color.ParseColor(LauncherTheme.AccentAmberSoft));
        _heroKicker.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        heroCenter.AddView(_heroKicker);

        _heroTitle = new TextView(this) { Text = "No Route Selected", TextSize = 20f };
        _heroTitle.SetTextColor(Color.ParseColor(LauncherTheme.TextPrimary));
        _heroTitle.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
        _heroTitle.SetSingleLine(true);
        _heroTitle.Ellipsize = TextUtils.TruncateAt.End;
        heroCenter.AddView(_heroTitle);

        _heroSubtitle = new TextView(this) { Text = "Select route, path & consist below", TextSize = 13f };
        _heroSubtitle.SetTextColor(Color.ParseColor(LauncherTheme.TextSecondary));
        _heroSubtitle.SetMaxLines(2);
        _heroSubtitle.Ellipsize = TextUtils.TruncateAt.End;
        heroCenter.AddView(_heroSubtitle);

        _heroDesc = new TextView(this) { Text = string.Empty, TextSize = 11.5f, Visibility = ViewStates.Gone };
        _heroDesc.SetTextColor(Color.ParseColor(LauncherTheme.TextMuted));
        _heroDesc.SetMaxLines(2);
        _heroDesc.Ellipsize = TextUtils.TruncateAt.End;
        _heroDesc.SetPadding(0, Dp(4), 0, 0);
        heroCenter.AddView(_heroDesc);
        hero.AddView(heroCenter);

        var heroRight = new LinearLayout(this) { Orientation = Orientation.Vertical };
        heroRight.SetGravity(GravityFlags.Right | GravityFlags.CenterVertical);

        var driveBtn = LauncherTheme.MakePrimaryDriveButton(this, "▶  DRIVE");
        driveBtn.Click += (_, _) => LaunchOpenRails();
        heroRight.AddView(driveBtn);

        _heroPresetPill = LauncherTheme.MakeChipButton(this, _graphicsProfile, true, LauncherTheme.AccentAmber, 48, 184);
        ((LinearLayout.LayoutParams)_heroPresetPill.LayoutParameters!).RightMargin = 0;
        ((LinearLayout.LayoutParams)_heroPresetPill.LayoutParameters!).TopMargin = Dp(8);
        _heroPresetPill.Click += (_, _) => SelectTab(2);
        heroRight.AddView(_heroPresetPill);

        hero.AddView(heroRight);
        panel.AddView(hero);

        // Drive Mode Chip Strip (48dp)
        var modeCard = LauncherTheme.MakeCard(this, panel, null, null, 10);
        modeCard.SetPadding(Dp(12), Dp(10), Dp(12), Dp(10));
        var modeScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        var modeRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        foreach (var (lbl, m) in new[]
        {
            ("Explore", 0),
            ("Activity", 1),
            ("Explore+ AI", 3),
            ("Timetable", 4),
            ("Resume Save", 2)
        })
        {
            var chip = LauncherTheme.MakeChipButton(this, lbl, _driveMode == m, LauncherTheme.AccentCyan);
            _driveModeButtons.Add((chip, m));
            chip.Click += (_, _) =>
            {
                _driveMode = m;
                RefreshDriveModeUi();
            };
            modeRow.AddView(chip);
        }
        modeScroll.AddView(modeRow);
        modeCard.AddView(modeScroll);

        // Mode 0/3: Explore Landscape Two-Column Cards (Route & Path | Consist)
        _explorerGridContainer = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _explorerGridContainer.WeightSum = 2f;

        var routePathCard = LauncherTheme.MakeCard(this, null, "ROUTE & START PATH", LauncherTheme.AccentCyan, 12);
        routePathCard.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(6), BottomMargin = Dp(12) };

        var routePickerRow = LauncherTheme.MakeTouchSelectorRow(this, "SELECTED ROUTE", "Choose Route", out _driveRouteValue);
        routePickerRow.Click += (_, _) => OpenRoutePickerDialog();
        routePathCard.AddView(routePickerRow);

        _driveRouteDescView = LauncherTheme.MakeLabel(this, routePathCard, string.Empty, LauncherTheme.TextMuted, 11.5f);
        _driveRouteDescView.SetMaxLines(2);
        _driveRouteDescView.Ellipsize = TextUtils.TruncateAt.End;
        _driveRouteDescView.Visibility = ViewStates.Gone;

        var routeToolsRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        routeToolsRow.SetPadding(0, Dp(2), 0, Dp(6));
        var browseCatalogBtn = LauncherTheme.MakeChipButton(this, "Browse All Routes", false, LauncherTheme.AccentCyan, 40);
        browseCatalogBtn.Click += (_, _) => OpenRoutesCatalogSheet();
        routeToolsRow.AddView(browseCatalogBtn);
        var foldersQuickBtn = LauncherTheme.MakeChipButton(this, "Folders & Storage", false, LauncherTheme.AccentAmber, 40);
        foldersQuickBtn.Click += (_, _) => OpenStorageToolsSheet();
        routeToolsRow.AddView(foldersQuickBtn);
        routePathCard.AddView(routeToolsRow);

        var pathPickerRow = LauncherTheme.MakeTouchSelectorRow(this, "START PATH (.pat)", "Choose Path", out _drivePathValue);
        pathPickerRow.Click += (_, _) => OpenPathPickerDialog();
        routePathCard.AddView(pathPickerRow);

        LauncherTheme.MakeLabel(this, routePathCard, "Quick Paths", LauncherTheme.TextMuted, 11f, true);
        var quickPathScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        _quickPathChipsRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        quickPathScroll.AddView(_quickPathChipsRow);
        routePathCard.AddView(quickPathScroll);

        var consistCard = LauncherTheme.MakeCard(this, null, "ACTIVE CONSIST", LauncherTheme.AccentAmber, 12);
        consistCard.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = Dp(6), BottomMargin = Dp(12) };

        _driveConsistSearch = LauncherTheme.MakeSearchBox(this, "Filter consists (e.g. WAP7, Rajdhani, ICF)...");
        _driveConsistSearch.TextChanged += (_, _) =>
        {
            if (_syncingConsistSearch) return;
            _syncingConsistSearch = true;
            if (_studioConsistSearch != null && _studioConsistSearch.Text != _driveConsistSearch.Text)
                _studioConsistSearch.Text = _driveConsistSearch.Text;
            _syncingConsistSearch = false;
            ApplyConsistFilter(_driveConsistSearch.Text);
        };
        consistCard.AddView(_driveConsistSearch);

        var consistPickerRow = LauncherTheme.MakeTouchSelectorRow(this, "CONSIST (.con)", "Choose Consist", out _driveConsistValue);
        consistPickerRow.Click += (_, _) => OpenConsistPickerDialog();
        consistCard.AddView(consistPickerRow);

        _driveConsistSpec = LauncherTheme.MakeLabel(this, consistCard, "Select a consist to inspect vehicle length & mass", LauncherTheme.AccentCyan, 12f, true);

        var quickConsistScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        _quickConsistChipsRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        quickConsistScroll.AddView(_quickConsistChipsRow);
        consistCard.AddView(quickConsistScroll);

        var openStudioBtn = LauncherTheme.MakeChipButton(this, "Open in Consist Studio ›", false, LauncherTheme.AccentAmber);
        ((LinearLayout.LayoutParams)openStudioBtn.LayoutParameters!).TopMargin = Dp(8);
        openStudioBtn.Click += (_, _) => SelectTab(1);
        consistCard.AddView(openStudioBtn);

        _explorerGridContainer.AddView(routePathCard);
        _explorerGridContainer.AddView(consistCard);
        panel.AddView(_explorerGridContainer);

        // Mode 1: Activity Selector & Briefing
        _activitySection = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        _activitySection.WeightSum = 2f;

        var actListCard = LauncherTheme.MakeCard(this, null, "ACTIVITY (.act) — AI TRAFFIC & SCHEDULE", LauncherTheme.AccentAmber, 12);
        actListCard.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(6), BottomMargin = Dp(12) };

        var actRouteRow = LauncherTheme.MakeTouchSelectorRow(this, "ROUTE", "Choose Route", out var actRouteValView);
        actRouteRow.Click += (_, _) => OpenRoutePickerDialog();
        actListCard.AddView(actRouteRow);
        // Sync route value via hero/top status + dedicated sync hook inside RefreshDriveModeUi
        actListCard.Tag = actRouteValView;

        _activitySearchInput = LauncherTheme.MakeSearchBox(this, "Filter activities...");
        _activitySearchInput.TextChanged += (_, _) => ApplyActivityFilter();
        actListCard.AddView(_activitySearchInput);

        var actPickRow = LauncherTheme.MakeTouchSelectorRow(this, "SELECTED ACTIVITY", "Choose Activity", out _activityValue);
        actPickRow.Click += (_, _) => OpenActivityPickerDialog();
        actListCard.AddView(actPickRow);

        _activityQuickList = new LinearLayout(this) { Orientation = Orientation.Vertical };
        actListCard.AddView(_activityQuickList);

        var actBriefCard = LauncherTheme.MakeCard(this, null, "MISSION BRIEFING", LauncherTheme.AccentCyan, 12);
        actBriefCard.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = Dp(6), BottomMargin = Dp(12) };
        _activityBriefingView = LauncherTheme.MakeLabel(this, actBriefCard, "Select an activity to view its schedule & briefing.", LauncherTheme.TextSecondary, 13f);

        _activitySection.AddView(actListCard);
        _activitySection.AddView(actBriefCard);
        panel.AddView(_activitySection);

        // Mode 4: Timetable
        _timetableSection = LauncherTheme.MakeCard(this, panel, "TIMETABLE MODE (24H AI SCHEDULE)", LauncherTheme.AccentCyan, 12);
        var ttRouteRow = LauncherTheme.MakeTouchSelectorRow(this, "ROUTE", "Choose Route", out var ttRouteValView);
        ttRouteRow.Click += (_, _) => OpenRoutePickerDialog();
        _timetableSection.AddView(ttRouteRow);
        _timetableSection.Tag = ttRouteValView;

        var ttGridTop = new LinearLayout(this) { Orientation = Orientation.Horizontal, WeightSum = 2f };
        var ttSetRow = LauncherTheme.MakeTouchSelectorRow(this, "TIMETABLE SET", "None", out _ttSetValue);
        ttSetRow.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(6), BottomMargin = Dp(8) };
        ttSetRow.Click += (_, _) => OpenTimetableSetPickerDialog();
        ttGridTop.AddView(ttSetRow);

        var ttSheetRow = LauncherTheme.MakeTouchSelectorRow(this, "TIMETABLE SHEET", "None", out _ttSheetValue);
        ttSheetRow.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = Dp(6), BottomMargin = Dp(8) };
        ttSheetRow.Click += (_, _) => OpenTimetableSheetPickerDialog();
        ttGridTop.AddView(ttSheetRow);
        _timetableSection.AddView(ttGridTop);

        var ttGridBot = new LinearLayout(this) { Orientation = Orientation.Horizontal, WeightSum = 2f };
        var ttTrainRow = LauncherTheme.MakeTouchSelectorRow(this, "PLAYER TRAIN SERVICE", "None", out _ttTrainValue);
        ttTrainRow.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(6), BottomMargin = Dp(8) };
        ttTrainRow.Click += (_, _) => OpenTimetableTrainPickerDialog();
        ttGridBot.AddView(ttTrainRow);

        var ttWeatherRow = LauncherTheme.MakeTouchSelectorRow(this, "WEATHER FILE (.weather-or)", "Use Season & Weather", out _ttWeatherFileValue);
        ttWeatherRow.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = Dp(6), BottomMargin = Dp(8) };
        ttWeatherRow.Click += (_, _) => OpenTtWeatherFilePickerDialog();
        ttGridBot.AddView(ttWeatherRow);
        _timetableSection.AddView(ttGridBot);

        LauncherTheme.MakeLabel(this, _timetableSection, "DAY OF WEEK", LauncherTheme.TextMuted, 11f, true);
        var dayScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        var dayRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        for (int i = 0; i < DayLabels.Length; i++)
        {
            int cap = i;
            var chip = LauncherTheme.MakeChipButton(this, DayLabels[i], _dayIdx == cap, LauncherTheme.AccentCyan);
            chip.Click += (_, _) => { _dayIdx = cap; RefreshEnvAndDayChips(); UpdateAllStatusDisplays(); };
            _dayChips.Add(chip);
            dayRow.AddView(chip);
        }
        dayScroll.AddView(dayRow);
        _timetableSection.AddView(dayScroll);

        _ttBriefingView = LauncherTheme.MakeLabel(this, _timetableSection, "Select a timetable train to view schedule & consist.", LauncherTheme.TextMuted, 12.5f);

        // Mode 2: Resume Save
        _resumeSection = LauncherTheme.MakeCard(this, panel, "SAVED SESSIONS (.save)", LauncherTheme.AccentGreen, 12);
        var saveActRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        saveActRow.SetPadding(0, 0, 0, Dp(8));
        var refSaveBtn = LauncherTheme.MakeChipButton(this, "↻ Refresh Saves", false, LauncherTheme.AccentCyan);
        refSaveBtn.Click += (_, _) => { ScanSaves(); UpdateAllStatusDisplays(); };
        saveActRow.AddView(refSaveBtn);
        var delSaveBtn = LauncherTheme.MakeChipButton(this, "Delete Selected Save", false, LauncherTheme.AccentRed);
        delSaveBtn.Click += (_, _) => DeleteSelectedSave();
        saveActRow.AddView(delSaveBtn);
        _resumeSection.AddView(saveActRow);
        _savesListContainer = new LinearLayout(this) { Orientation = Orientation.Vertical };
        _resumeSection.AddView(_savesListContainer);

        // Environment Quick Chips Card (Start Time, Season, Weather)
        _envCard = LauncherTheme.MakeCard(this, panel, "START TIME, SEASON & WEATHER", LauncherTheme.AccentGreen, 12);
        _timeSection = new LinearLayout(this) { Orientation = Orientation.Vertical };
        LauncherTheme.MakeLabel(this, _timeSection, "Start Time", LauncherTheme.TextMuted, 11f, true);
        var timeScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        var timeRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        for (int i = 0; i < TimeLabels.Length; i++)
        {
            int cap = i;
            var chip = LauncherTheme.MakeChipButton(this, TimeLabels[i], _timeIdx == cap, LauncherTheme.AccentAmber);
            chip.Click += (_, _) => { _timeIdx = cap; RefreshEnvAndDayChips(); UpdateAllStatusDisplays(); };
            _timeChips.Add(chip);
            timeRow.AddView(chip);
        }
        timeScroll.AddView(timeRow);
        _timeSection.AddView(timeScroll);
        _envCard.AddView(_timeSection);

        var seasonWeatherGrid = new LinearLayout(this) { Orientation = Orientation.Horizontal, WeightSum = 2f };
        seasonWeatherGrid.SetPadding(0, Dp(6), 0, 0);

        var sCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        sCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(8) };
        LauncherTheme.MakeLabel(this, sCol, "Season", LauncherTheme.TextMuted, 11f, true);
        var sScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        var sRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        for (int i = 0; i < SeasonLabels.Length; i++)
        {
            int cap = i;
            var chip = LauncherTheme.MakeChipButton(this, SeasonLabels[i], _seasonIdx == cap, LauncherTheme.AccentCyan);
            chip.Click += (_, _) => { _seasonIdx = cap; RefreshEnvAndDayChips(); UpdateAllStatusDisplays(); };
            _seasonChips.Add(chip);
            sRow.AddView(chip);
        }
        sScroll.AddView(sRow);
        sCol.AddView(sScroll);

        var wCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        wCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { LeftMargin = Dp(8) };
        LauncherTheme.MakeLabel(this, wCol, "Weather", LauncherTheme.TextMuted, 11f, true);
        var wScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        var wRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        for (int i = 0; i < WeatherLabels.Length; i++)
        {
            int cap = i;
            var chip = LauncherTheme.MakeChipButton(this, WeatherLabels[i], _weatherIdx == cap, LauncherTheme.AccentGreen);
            chip.Click += (_, _) => { _weatherIdx = cap; RefreshEnvAndDayChips(); UpdateAllStatusDisplays(); };
            _weatherChips.Add(chip);
            wRow.AddView(chip);
        }
        wScroll.AddView(wRow);
        wCol.AddView(wScroll);

        seasonWeatherGrid.AddView(sCol);
        seasonWeatherGrid.AddView(wCol);
        _envCard.AddView(seasonWeatherGrid);

        scroll.AddView(panel);
        _tabPanels.Add(scroll);
        RefreshDriveModeUi();
        RefreshEnvAndDayChips();
        return scroll;
    }

    // -----------------------------------------------------------------------
    // TAB 1: CONSIST STUDIO (3D Preview + Virtualized Consist List + Builder)
    // -----------------------------------------------------------------------

    private View BuildConsistStudioTab()
    {
        var p = MpvThemeEngine.Current;
        var splitRoot = new LinearLayout(this)
        {
            Orientation = Orientation.Horizontal,
            WeightSum = 2.18f,
            LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
        };
        splitRoot.SetPadding(0, 0, 0, Dp(86));

        // Left Column: Large 3D Single-Vehicle Preview + Compact Consists Library
        var leftCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        leftCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1.18f) { RightMargin = Dp(10) };

        // 3D Preview Card
        var previewCard = new FrameLayout(this)
        {
            Background = MpvShapes.Rounded(this, Color.ParseColor("#121620"), 22f, MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.36f), 1f),
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 2.2f) { BottomMargin = Dp(10) }
        };

        _builderPreview = new ConsistPreviewView(this)
        {
            LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
        };
        _builderPreview.SetBackgroundColor(Color.ParseColor("#121620"));
        _builderPreview.CarTapped += id => SelectBuilderCar(id);
        _builderPreview.CarFlipRequested += FlipBuilderCar;
        _builderPreview.StatusChanged += msg => RunOnUiThread(() =>
        {
            if (_builderPreviewStatusView != null && !IsFinishing && !IsDestroyed)
                _builderPreviewStatusView.Text = msg;
        });
        previewCard.AddView(_builderPreview);

        // Top-Left Overlay: Single Preview Badge + Live Vehicle Status Pill
        var topLeftOverlay = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
            LayoutParameters = new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent,
                GravityFlags.Top | GravityFlags.Left)
            { TopMargin = Dp(10), LeftMargin = Dp(10) }
        };
        var modeBadge = MpvComponents.MakeBadgePill(
            this,
            "SINGLE PREVIEW",
            MpvThemeEngine.WithAlpha(p.Primary, 0.85f),
            MpvThemeEngine.AccessibleContentColor(p.Primary));
        modeBadge.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(5) };
        topLeftOverlay.AddView(modeBadge);

        _builderPreviewStatusView = MpvComponents.MakeText(
            this,
            "Select a loco or coach",
            11.5f,
            Color.White,
            MpvThemeEngine.BodyMedium,
            tabular: true);
        _builderPreviewStatusView.SetSingleLine(true);
        _builderPreviewStatusView.Ellipsize = TextUtils.TruncateAt.End;
        _builderPreviewStatusView.SetMaxWidth(Dp(230));
        _builderPreviewStatusView.SetPadding(Dp(10), Dp(4), Dp(10), Dp(4));
        _builderPreviewStatusView.Background = MpvShapes.GlassSurface(this, MpvShapes.PillDp, Color.ParseColor("#10141D"), 0.72f);
        topLeftOverlay.AddView(_builderPreviewStatusView);
        previewCard.AddView(topLeftOverlay);

        // Top-Right Overlay: Compact Floating Glass Toolbar (Flip, 180°, Reset, Maximize/Minimize)
        var topRightOverlay = new LinearLayout(this)
        {
            Orientation = Orientation.Horizontal,
            LayoutParameters = new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent,
                GravityFlags.Top | GravityFlags.Right)
            { TopMargin = Dp(10), RightMargin = Dp(10) }
        };
        topRightOverlay.SetGravity(GravityFlags.CenterVertical);

        var flipViewBtn = MpvComponents.MakePillButton(
            this, "Flip", Resource.Drawable.ic_mpvrx_swap,
            glass: true, contentOverride: Color.ParseColor("#FFD08A"),
            heightDp: 34, horizontalPadDp: 11, textSizeSp: 11.5f,
            onClick: () =>
            {
                if (_selectedBuilderCarId != null)
                    FlipBuilderCar(_selectedBuilderCarId);
                else
                    _builderPreview?.Flip();
            });
        ((LinearLayout.LayoutParams)flipViewBtn.LayoutParameters!).RightMargin = Dp(5);
        topRightOverlay.AddView(flipViewBtn);

        var oppBtn = MpvComponents.MakePillButton(
            this, "180°",
            glass: true, contentOverride: Color.White,
            heightDp: 34, horizontalPadDp: 10, textSizeSp: 11.5f,
            onClick: () => _builderPreview?.Opposite());
        ((LinearLayout.LayoutParams)oppBtn.LayoutParameters!).RightMargin = Dp(5);
        topRightOverlay.AddView(oppBtn);

        var rstBtn = MpvComponents.MakePillButton(
            this, "Reset", Resource.Drawable.ic_mpvrx_refresh,
            glass: true, contentOverride: Color.White,
            heightDp: 34, horizontalPadDp: 10, textSizeSp: 11.5f,
            onClick: () => _builderPreview?.Reset());
        ((LinearLayout.LayoutParams)rstBtn.LayoutParameters!).RightMargin = Dp(5);
        topRightOverlay.AddView(rstBtn);

        var maxLabel = new TextView(this);
        var maxBtn = MpvComponents.MakePillButton(
            this, _builderPreviewMaximized ? "Minimize" : "Maximize",
            primary: false, glass: true,
            fillOverride: MpvThemeEngine.WithAlpha(p.PrimaryContainer, 0.88f),
            contentOverride: p.OnPrimaryContainer,
            heightDp: 34, horizontalPadDp: 12, textSizeSp: 11.5f);
        // Grab the TextView inside the pill so we can update its label cleanly.
        for (int ci = 0; ci < maxBtn.ChildCount; ci++)
        {
            if (maxBtn.GetChildAt(ci) is TextView childTv) { maxLabel = childTv; break; }
        }
        topRightOverlay.AddView(maxBtn);
        previewCard.AddView(topRightOverlay);

        // Bottom-Left Subtle Gesture Hint
        var hintTv = MpvComponents.MakeText(
            this,
            "Drag to orbit  ·  Pinch to zoom",
            10.5f,
            MpvThemeEngine.WithAlpha(Color.White, 0.65f),
            MpvThemeEngine.BodyRegular);
        hintTv.SetPadding(Dp(10), Dp(3), Dp(10), Dp(3));
        hintTv.Background = MpvShapes.GlassSurface(this, MpvShapes.PillDp, Color.ParseColor("#10141D"), 0.45f, forceBorder: false);
        hintTv.LayoutParameters = new FrameLayout.LayoutParams(
            ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent,
            GravityFlags.Bottom | GravityFlags.Left)
        { BottomMargin = Dp(8), LeftMargin = Dp(10) };
        previewCard.AddView(hintTv);

        // Compact Consists Library Card (.con)
        var libCard = MpvComponents.MakeCard(this, radiusDp: 20, padH: 12, padV: 10);
        libCard.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f);

        var libHeader = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        libHeader.SetGravity(GravityFlags.CenterVertical);
        libHeader.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(6) };
        var libTitle = MpvComponents.MakeText(this, "Consists Library (.con)", 12.5f, p.Primary, MpvThemeEngine.BodyBold);
        libTitle.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        libHeader.AddView(libTitle);
        var libHint = MpvComponents.MakeText(this, "Tap to load", 10.5f, p.OnSurfaceVariant, MpvThemeEngine.BodyRegular);
        libHeader.AddView(libHint);
        libCard.AddView(libHeader);

        var studioSearchPill = MpvComponents.MakeSearchPill(this, "Search consists (WAP7, Rajdhani, LHB)…", out _studioConsistSearch);
        studioSearchPill.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(40)) { BottomMargin = Dp(6) };
        _studioConsistSearch.TextChanged += (_, _) =>
        {
            if (_syncingConsistSearch) return;
            _syncingConsistSearch = true;
            if (_driveConsistSearch != null && _driveConsistSearch.Text != _studioConsistSearch.Text)
                _driveConsistSearch.Text = _studioConsistSearch.Text;
            _syncingConsistSearch = false;
            ApplyConsistFilter(_studioConsistSearch.Text);
        };
        libCard.AddView(studioSearchPill);

        _studioConsistListView = new global::Android.Widget.ListView(this)
        {
            DividerHeight = Dp(4),
            Divider = new ColorDrawable(Color.Transparent),
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f)
        };
        _studioConsistAdapter = new StudioConsistAdapter(this);
        _studioConsistListView.Adapter = _studioConsistAdapter;
        _studioConsistListView.ItemClick += (_, e) =>
        {
            if (e.Position >= 0 && e.Position < _filteredConsists.Count)
            {
                SelectConsistIndex(e.Position);
                LoadSelectedConsistIntoBuilder();
            }
        };
        libCard.AddView(_studioConsistListView);

        leftCol.AddView(previewCard);
        leftCol.AddView(libCard);

        // Right Column: Scrollable Consist Builder & TSRE5 Stock Adder
        var rightScroll = new ScrollView(this)
        {
            FillViewport = true,
            VerticalScrollBarEnabled = false,
            LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.MatchParent, 1f)
        };
        var rightCol = new LinearLayout(this) { Orientation = Orientation.Vertical };

        // Wire Maximize / Minimize toggle now that libCard & rightScroll exist
        void ApplyPreviewMaximizeState()
        {
            if (_builderPreviewMaximized)
            {
                libCard.Visibility = ViewStates.Gone;
                rightScroll.Visibility = ViewStates.Gone;
                if (leftCol.LayoutParameters is LinearLayout.LayoutParams llp)
                {
                    llp.Weight = 2.18f;
                    llp.RightMargin = 0;
                    leftCol.LayoutParameters = llp;
                }
                if (previewCard.LayoutParameters is LinearLayout.LayoutParams plp)
                {
                    plp.BottomMargin = 0;
                    previewCard.LayoutParameters = plp;
                }
                maxLabel.Text = "Minimize";
            }
            else
            {
                libCard.Visibility = ViewStates.Visible;
                rightScroll.Visibility = ViewStates.Visible;
                if (leftCol.LayoutParameters is LinearLayout.LayoutParams llp)
                {
                    llp.Weight = 1.18f;
                    llp.RightMargin = Dp(10);
                    leftCol.LayoutParameters = llp;
                }
                if (previewCard.LayoutParameters is LinearLayout.LayoutParams plp)
                {
                    plp.BottomMargin = Dp(10);
                    previewCard.LayoutParameters = plp;
                }
                maxLabel.Text = "Maximize";
            }
        }
        maxBtn.Click += (_, _) =>
        {
            _builderPreviewMaximized = !_builderPreviewMaximized;
            ApplyPreviewMaximizeState();
        };

        // CARD 1: Consist Name & Actions
        var creatorCard = MpvComponents.MakeCard(this, radiusDp: 20, padH: 14, padV: 12);
        creatorCard.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(10) };

        var creatorHead = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        creatorHead.SetGravity(GravityFlags.CenterVertical);
        creatorHead.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(8) };
        var creatorTitle = MpvComponents.MakeText(this, "CONSIST BUILDER", 11.5f, p.Primary, MpvThemeEngine.BodyBold);
        creatorTitle.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        creatorHead.AddView(creatorTitle);
        _builderSummaryView = MpvComponents.MakeBadgePill(this, "0 Locos • 0 Wagons", p.SurfaceContainerHigh, p.OnSurfaceVariant);
        creatorHead.AddView(_builderSummaryView);
        creatorCard.AddView(creatorHead);

        var namePill = MpvComponents.MakeSearchPill(this, "Consist name (e.g. 12951 Rajdhani)", out _builderNameInput);
        namePill.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(42)) { BottomMargin = Dp(8) };
        _builderNameInput.Text = "Custom Consist";
        creatorCard.AddView(namePill);

        var bldBtnRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        bldBtnRow.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);

        var bldSaveBtn = MpvComponents.MakePillButton(
            this, "Save & Use", Resource.Drawable.ic_mpvrx_save,
            primary: true, heightDp: 38, horizontalPadDp: 14, textSizeSp: 12f,
            onClick: () => SaveCustomConsist());
        bldSaveBtn.LayoutParameters = new LinearLayout.LayoutParams(0, Dp(38), 1.35f) { RightMargin = Dp(6) };
        bldBtnRow.AddView(bldSaveBtn);

        var bldLoadBtn = MpvComponents.MakePillButton(
            this, "Load", Resource.Drawable.ic_mpvrx_folder,
            heightDp: 38, horizontalPadDp: 12, textSizeSp: 12f,
            onClick: () => LoadSelectedConsistIntoBuilder());
        bldLoadBtn.LayoutParameters = new LinearLayout.LayoutParams(0, Dp(38), 0.9f) { RightMargin = Dp(6) };
        bldBtnRow.AddView(bldLoadBtn);

        var bldClearBtn = MpvComponents.MakePillButton(
            this, "Clear", Resource.Drawable.ic_mpvrx_delete,
            fillOverride: MpvThemeEngine.WithAlpha(p.Error, 0.14f),
            contentOverride: p.Error,
            heightDp: 38, horizontalPadDp: 12, textSizeSp: 12f,
            onClick: () => { _builderCars.Clear(); _selectedBuilderCarId = null; RefreshBuilderListUi(); });
        bldClearBtn.LayoutParameters = new LinearLayout.LayoutParams(0, Dp(38), 0.9f);
        bldBtnRow.AddView(bldClearBtn);
        creatorCard.AddView(bldBtnRow);
        rightCol.AddView(creatorCard);

        // CARD 2: Add Rolling Stock (TSRE5 Front / Back Style)
        var stockCard = MpvComponents.MakeCard(this, radiusDp: 20, padH: 14, padV: 12);
        stockCard.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(10) };

        var stockTitle = MpvComponents.MakeText(this, "ADD ROLLING STOCK (.eng / .wag)", 11.5f, p.Primary, MpvThemeEngine.BodyBold);
        stockTitle.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(8) };
        stockCard.AddView(stockTitle);

        // Segmented Filter Chips (All / Locos / Wagons)
        var typeRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        typeRow.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(8) };
        var typeChips = new List<(TextView Chip, int Val)>();
        void RefreshTypeChips()
        {
            foreach (var (c, v) in typeChips)
                MpvComponents.StyleChipPill(this, c, _builderTypeFilter == v, p.Primary);
        }
        foreach (var (lbl, tv) in new[] { ("All", 0), ("Locos (.eng)", 1), ("Wagons (.wag)", 2) })
        {
            var chip = new TextView(this) { Text = lbl, TextSize = 11.5f, Gravity = GravityFlags.Center, Clickable = true, Focusable = true };
            chip.SetPadding(Dp(12), Dp(6), Dp(12), Dp(6));
            chip.LayoutParameters = new LinearLayout.LayoutParams(0, Dp(34), 1f) { RightMargin = tv == 2 ? 0 : Dp(6) };
            MpvComponents.StyleChipPill(this, chip, _builderTypeFilter == tv, p.Primary);
            MpvMotion.AttachPressFeedback(chip, 0.95f, haptics: true);
            chip.Click += (_, _) => { _builderTypeFilter = tv; RefreshTypeChips(); ApplyStockFilter(); };
            typeChips.Add((chip, tv));
            typeRow.AddView(chip);
        }
        stockCard.AddView(typeRow);

        var stockSearchPill = MpvComponents.MakeSearchPill(this, "Filter stock (WAP7, WDG4, ICF, LHB)…", out _builderStockSearch);
        stockSearchPill.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(40)) { BottomMargin = Dp(8) };
        _builderStockSearch.TextChanged += (_, _) => ApplyStockFilter();
        stockCard.AddView(stockSearchPill);

        // Selected Stock Selector Row (tap to open picker & preview in 3D)
        var stockPickRow = new LinearLayout(this)
        {
            Orientation = Orientation.Horizontal,
            Clickable = true,
            Focusable = true,
            Background = MpvShapes.WithRipple(
                MpvShapes.Rounded(this, p.SurfaceContainerHigh, 14f, MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.35f), 1f),
                MpvThemeEngine.WithAlpha(p.Primary, 0.2f))
        };
        stockPickRow.SetGravity(GravityFlags.CenterVertical);
        stockPickRow.SetPadding(Dp(12), Dp(9), Dp(10), Dp(9));
        stockPickRow.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(8) };
        MpvMotion.AttachPressFeedback(stockPickRow, 0.98f, haptics: true);

        var stockIcon = MpvComponents.MakeIcon(this, Resource.Drawable.ic_mpvrx_train, 20, p.Primary);
        if (stockIcon.LayoutParameters is LinearLayout.LayoutParams silp) silp.RightMargin = Dp(10);
        stockPickRow.AddView(stockIcon);

        var stockTextCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
        stockTextCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        stockTextCol.AddView(MpvComponents.MakeText(this, "SELECTED VEHICLE (TAP TO PICK & PREVIEW)", 9.5f, p.OnSurfaceVariant, MpvThemeEngine.BodyBold));
        _builderStockValue = MpvComponents.MakeText(this, "None", 13f, p.OnSurface, MpvThemeEngine.BodyBold);
        _builderStockValue.SetSingleLine(true);
        _builderStockValue.Ellipsize = TextUtils.TruncateAt.End;
        stockTextCol.AddView(_builderStockValue);
        stockPickRow.AddView(stockTextCol);

        stockPickRow.AddView(MpvComponents.MakeIcon(this, Resource.Drawable.ic_mpvrx_chevron_right, 18, p.OnSurfaceVariant));
        stockPickRow.Click += (_, _) => OpenStockPickerDialog();
        stockCard.AddView(stockPickRow);

        // TSRE5-style Orientation Toggle + Front / Back / ×5 Back Buttons
        var addFlipRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        addFlipRow.SetGravity(GravityFlags.CenterVertical);
        addFlipRow.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(6) };

        var flipToggleChip = new TextView(this)
        {
            Text = _builderAddFlipped ? "⇄ Add Flipped: ON" : "⇄ Add Flipped: OFF",
            TextSize = 11.5f,
            Gravity = GravityFlags.Center,
            Clickable = true,
            Focusable = true
        };
        flipToggleChip.SetPadding(Dp(12), Dp(6), Dp(12), Dp(6));
        flipToggleChip.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, Dp(34)) { RightMargin = Dp(8) };
        MpvComponents.StyleChipPill(this, flipToggleChip, _builderAddFlipped, Color.ParseColor("#F59E0B"));
        MpvMotion.AttachPressFeedback(flipToggleChip, 0.95f, haptics: true);
        flipToggleChip.Click += (_, _) =>
        {
            _builderAddFlipped = !_builderAddFlipped;
            flipToggleChip.Text = _builderAddFlipped ? "⇄ Add Flipped: ON" : "⇄ Add Flipped: OFF";
            MpvComponents.StyleChipPill(this, flipToggleChip, _builderAddFlipped, Color.ParseColor("#F59E0B"));
            PreviewSelectedStockItem();
        };
        addFlipRow.AddView(flipToggleChip);

        var add5Btn = MpvComponents.MakePillButton(
            this, "+5 Back", Resource.Drawable.ic_mpvrx_add,
            fillOverride: p.SurfaceContainerHigh,
            contentOverride: p.OnSurface,
            heightDp: 34, horizontalPadDp: 12, textSizeSp: 11.5f,
            onClick: () => AddSelectedStockToBuilder(atFront: false, flip: _builderAddFlipped, count: 5));
        addFlipRow.AddView(add5Btn);
        stockCard.AddView(addFlipRow);

        var frontBackRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        frontBackRow.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);

        var addFrontBtn = MpvComponents.MakePillButton(
            this, "⇤ Add Front",
            fillOverride: MpvThemeEngine.WithAlpha(p.Secondary, 0.22f),
            contentOverride: p.Secondary,
            heightDp: 40, horizontalPadDp: 12, textSizeSp: 12.5f,
            onClick: () => AddSelectedStockToBuilder(atFront: true, flip: _builderAddFlipped, count: 1));
        addFrontBtn.LayoutParameters = new LinearLayout.LayoutParams(0, Dp(40), 1f) { RightMargin = Dp(8) };
        frontBackRow.AddView(addFrontBtn);

        var addBackBtn = MpvComponents.MakePillButton(
            this, "Add Back ⇥",
            primary: true,
            heightDp: 40, horizontalPadDp: 12, textSizeSp: 12.5f,
            onClick: () => AddSelectedStockToBuilder(atFront: false, flip: _builderAddFlipped, count: 1));
        addBackBtn.LayoutParameters = new LinearLayout.LayoutParams(0, Dp(40), 1f);
        frontBackRow.AddView(addBackBtn);
        stockCard.AddView(frontBackRow);
        rightCol.AddView(stockCard);

        // CARD 3: Consist Sequence (Front to Rear)
        var seqCard = MpvComponents.MakeCard(this, radiusDp: 20, padH: 14, padV: 12);
        seqCard.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(12) };
        var seqHead = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        seqHead.SetGravity(GravityFlags.CenterVertical);
        seqHead.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent) { BottomMargin = Dp(8) };
        var seqTitle = MpvComponents.MakeText(this, "CONSIST SEQUENCE (FRONT → REAR)", 11.5f, p.Primary, MpvThemeEngine.BodyBold);
        seqTitle.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f);
        seqHead.AddView(seqTitle);
        seqHead.AddView(MpvComponents.MakeText(this, "Tap car to preview", 10.5f, p.OnSurfaceVariant, MpvThemeEngine.BodyRegular));
        seqCard.AddView(seqHead);

        _builderItemsContainer = new LinearLayout(this) { Orientation = Orientation.Vertical };
        seqCard.AddView(_builderItemsContainer);
        rightCol.AddView(seqCard);

        rightScroll.AddView(rightCol);
        splitRoot.AddView(leftCol);
        splitRoot.AddView(rightScroll);

        ApplyPreviewMaximizeState();
        _tabPanels.Add(splitRoot);
        RefreshBuilderListUi();
        return splitRoot;
    }

    // -----------------------------------------------------------------------
    // TAB 2: ROUTES (Search + Electrified Filters + Route Cards + Folders)
    // -----------------------------------------------------------------------

    private View BuildRoutesTab()
    {
        var root = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
            LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
        };

        var headerCard = LauncherTheme.MakeCard(this, root, null, null, 10);
        headerCard.SetPadding(Dp(14), Dp(12), Dp(14), Dp(12));

        var topRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        topRow.SetGravity(GravityFlags.CenterVertical);

        _routeSearchInput = LauncherTheme.MakeSearchBox(this, "Search routes (e.g. Mumbai, Delhi, Howrah, Konkan)...");
        _routeSearchInput.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(10) };
        _routeSearchInput.TextChanged += (_, _) => ApplyRouteFilter();
        topRow.AddView(_routeSearchInput);

        _routesModeCatalogBtn = LauncherTheme.MakeChipButton(this, "Route Catalog", true, LauncherTheme.AccentCyan);
        _routesModeCatalogBtn.Click += (_, _) => ToggleRoutesSubView(showStorage: false);
        topRow.AddView(_routesModeCatalogBtn);

        _routesModeStorageBtn = LauncherTheme.MakeChipButton(this, "Folders & Tools", false, LauncherTheme.AccentAmber);
        ((LinearLayout.LayoutParams)_routesModeStorageBtn.LayoutParameters!).RightMargin = 0;
        _routesModeStorageBtn.Click += (_, _) => ToggleRoutesSubView(showStorage: true);
        topRow.AddView(_routesModeStorageBtn);
        headerCard.AddView(topRow);

        var filterScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        filterScroll.SetPadding(0, Dp(8), 0, 0);
        var filterRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        foreach (var (lbl, val) in new[] { ("All Routes", 0), ("Electrified", 1), ("Diesel / Non-AC", 2) })
        {
            var btn = LauncherTheme.MakeChipButton(this, lbl, _routeElectrifiedFilter == val, LauncherTheme.AccentCyan);
            int cap = val;
            btn.Click += (_, _) =>
            {
                _routeElectrifiedFilter = cap;
                RefreshRouteFilterButtons();
                ApplyRouteFilter();
                ToggleRoutesSubView(showStorage: false);
            };
            _routeFilterButtons.Add(btn);
            filterRow.AddView(btn);
        }
        filterScroll.AddView(filterRow);
        headerCard.AddView(filterScroll);

        // Catalog container
        _routesCatalogContainer = new LinearLayout(this)
        {
            Orientation = Orientation.Vertical,
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f)
        };
        _routesListView = new global::Android.Widget.ListView(this)
        {
            DividerHeight = Dp(8),
            Divider = new ColorDrawable(Color.Transparent),
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
        };
        _routeCardsAdapter = new RouteCardsAdapter(this);
        _routesListView.Adapter = _routeCardsAdapter;
        _routesListView.ItemClick += (_, e) =>
        {
            if (e.Position >= 0 && e.Position < _filteredRoutes.Count)
            {
                int origIdx = _routes.IndexOf(_filteredRoutes[e.Position]);
                if (origIdx >= 0) SelectRouteIndex(origIdx);
            }
        };
        _routesCatalogContainer.AddView(_routesListView);
        root.AddView(_routesCatalogContainer);

        // Storage & Folders container
        _routesStorageContainer = new ScrollView(this)
        {
            Visibility = ViewStates.Gone,
            FillViewport = true,
            LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1f)
        };
        var storPanel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        var storCard = LauncherTheme.MakeCard(this, storPanel, "CONTENT FOLDERS & STORAGE ACCESS", LauncherTheme.AccentAmber, 12);
        _foldersListContainer = new LinearLayout(this) { Orientation = Orientation.Vertical };
        storCard.AddView(_foldersListContainer);

        var storScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        var storRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        storRow.SetPadding(0, Dp(10), 0, 0);

        _grantStorageBtn = LauncherTheme.MakeChipButton(this, "Grant All Files Access", true, LauncherTheme.AccentAmber);
        LauncherTheme.StyleChipButton(this, _grantStorageBtn, true, LauncherTheme.AccentAmber, filledActive: true);
        _grantStorageBtn.Click += (_, _) => AndroidStorageHelper.RequestAllFilesAccess(this);
        storRow.AddView(_grantStorageBtn);

        var addFolderBtn = LauncherTheme.MakeChipButton(this, "+ Add Folder", false, LauncherTheme.AccentCyan);
        addFolderBtn.Click += (_, _) => AndroidStorageHelper.OpenFolderPicker(this);
        storRow.AddView(addFolderBtn);

        var rescanBtn = LauncherTheme.MakeChipButton(this, "↻ Rescan Content", false, LauncherTheme.AccentGreen);
        rescanBtn.Click += (_, _) => ScanContent();
        storRow.AddView(rescanBtn);

        storScroll.AddView(storRow);
        storCard.AddView(storScroll);

        var toolsCard = LauncherTheme.MakeCard(this, storPanel, "MAINTENANCE & DIAGNOSTICS", LauncherTheme.AccentCyan, 12);
        var toolsScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        var toolsRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };

        var clearCacheBtn = LauncherTheme.MakeChipButton(this, "Clear Texture Cache", false, LauncherTheme.AccentCyan);
        clearCacheBtn.Click += (_, _) =>
        {
            try
            {
                var cacheDir = IOPath.Combine(CacheDir?.AbsolutePath ?? string.Empty, "tex_cache");
                if (!string.IsNullOrEmpty(cacheDir) && Directory.Exists(cacheDir))
                    Directory.Delete(cacheDir, true);
                SetStatusBanner("Texture disk cache cleared.", LauncherTheme.AccentGreen);
            }
            catch { }
        };
        toolsRow.AddView(clearCacheBtn);

        var clearLogBtn = LauncherTheme.MakeChipButton(this, "Clear Debug Log", false, LauncherTheme.AccentAmber);
        clearLogBtn.Click += (_, _) =>
        {
            try
            {
                const string logPath = "/storage/emulated/0/OpenRails/android_debug.log";
                if (File.Exists(logPath)) File.WriteAllText(logPath, string.Empty);
                SetStatusBanner("Debug log cleared.", LauncherTheme.TextSecondary);
            }
            catch { }
        };
        toolsRow.AddView(clearLogBtn);

        var resetPrefsBtn = LauncherTheme.MakeChipButton(this, "Reset Defaults", false, LauncherTheme.AccentRed);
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
                ApplyNamedPreset(PresetBalanced30);
                SetStatusBanner("Launcher settings reset to Mali Balanced 30 FPS defaults.", LauncherTheme.AccentGreen);
            }
            catch { }
        };
        toolsRow.AddView(resetPrefsBtn);

        var testBtn = LauncherTheme.MakeChipButton(this, "60 FPS GL Test", false, LauncherTheme.AccentCyan);
        testBtn.Click += (_, _) => LaunchBlankTest();
        toolsRow.AddView(testBtn);

        toolsScroll.AddView(toolsRow);
        toolsCard.AddView(toolsScroll);

        _routesStorageContainer.AddView(storPanel);
        root.AddView(_routesStorageContainer);

        _tabPanels.Add(root);
        return root;
    }

    private void ToggleRoutesSubView(bool showStorage)
    {
        if (_routesCatalogContainer != null)
            _routesCatalogContainer.Visibility = showStorage ? ViewStates.Gone : ViewStates.Visible;
        if (_routesStorageContainer != null)
            _routesStorageContainer.Visibility = showStorage ? ViewStates.Visible : ViewStates.Gone;
        if (_routesModeCatalogBtn != null)
            LauncherTheme.StyleChipButton(this, _routesModeCatalogBtn, !showStorage, LauncherTheme.AccentCyan);
        if (_routesModeStorageBtn != null)
            LauncherTheme.StyleChipButton(this, _routesModeStorageBtn, showStorage, LauncherTheme.AccentAmber);
    }

    private void RefreshRouteFilterButtons()
    {
        for (int i = 0; i < _routeFilterButtons.Count; i++)
            LauncherTheme.StyleChipButton(this, _routeFilterButtons[i], _routeElectrifiedFilter == i, LauncherTheme.AccentCyan);
    }

    // -----------------------------------------------------------------------
    // TAB 3: SETTINGS (Graphics Preset Pills + Full Graphics, HUD, Audio & Sim)
    // -----------------------------------------------------------------------

    private View BuildSettingsTab()
    {
        var scroll = new ScrollView(this)
        {
            FillViewport = true,
            LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
        };
        var panel = new LinearLayout(this) { Orientation = Orientation.Vertical };
        panel.SetPadding(0, 0, Dp(2), Dp(14));

        // Graphics Preset Pills Card
        var presetCard = LauncherTheme.MakeCard(this, panel, "GRAPHICS PRESET PROFILES", LauncherTheme.AccentAmber, 12);
        _profileBadge = LauncherTheme.MakeLabel(this, presetCard, $"Active Profile: {_graphicsProfile}", LauncherTheme.AccentAmberSoft, 13.5f, true);

        var presetRow = new LinearLayout(this) { Orientation = Orientation.Horizontal, WeightSum = 3f };
        presetRow.SetPadding(0, Dp(4), 0, Dp(4));

        var pBalanced = LauncherTheme.MakePresetPill(this, PresetBalanced30, "75% FSR • 2000m • Balanced", out var tBal, out var sBal);
        var pSmooth40 = LauncherTheme.MakePresetPill(this, PresetSmooth40, "65% FSR • 1500m • Low Thermal", out var t40, out var s40);
        var pHigh = LauncherTheme.MakePresetPill(this, PresetHighVisuals, "90% Crisp • 3500m • Shadows", out var tHi, out var sHi);
        ((LinearLayout.LayoutParams)pHigh.LayoutParameters!).RightMargin = 0;

        presetRow.AddView(pBalanced);
        presetRow.AddView(pSmooth40);
        presetRow.AddView(pHigh);
        presetCard.AddView(presetRow);

        void RefreshPresetPills()
        {
            LauncherTheme.StylePresetPill(this, pBalanced, tBal, sBal, string.Equals(_graphicsProfile, PresetBalanced30, StringComparison.OrdinalIgnoreCase), LauncherTheme.AccentAmber);
            LauncherTheme.StylePresetPill(this, pSmooth40, t40, s40, string.Equals(_graphicsProfile, PresetSmooth40, StringComparison.OrdinalIgnoreCase), LauncherTheme.AccentGreen);
            LauncherTheme.StylePresetPill(this, pHigh, tHi, sHi, string.Equals(_graphicsProfile, PresetHighVisuals, StringComparison.OrdinalIgnoreCase), LauncherTheme.AccentCyan);
            if (_profileBadge != null)
                _profileBadge.Text = $"Active Profile: {_graphicsProfile}  (adjusting sliders switches to Custom)";
            if (_heroPresetPill != null)
                _heroPresetPill.Text = _graphicsProfile;
        }

        // Display & Rendering Card
        var gfxCard = LauncherTheme.MakeCard(this, panel, "RENDERING, UPSCALING & DETAIL", LauncherTheme.AccentCyan, 12);

        var resLbl = LauncherTheme.MakeLabel(this, gfxCard, $"Render Resolution: {(int)Math.Round(_renderScale * 100)}%", LauncherTheme.TextPrimary, 13f, true);
        var resScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        var resRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var resGroup = new List<(Button Btn, float Val)>();
        void RefreshResChips() { foreach (var (b, v) in resGroup) LauncherTheme.StyleChipButton(this, b, Math.Abs(_renderScale - v) < 0.03f, LauncherTheme.AccentCyan); }
        foreach (var (lbl, rs) in new[] { ("50%", 0.50f), ("65%", 0.65f), ("75%", 0.75f), ("90%", 0.90f), ("100%", 1.00f) })
        {
            var chip = LauncherTheme.MakeChipButton(this, lbl, false, LauncherTheme.AccentCyan);
            resGroup.Add((chip, rs));
            chip.Click += (_, _) =>
            {
                _renderScale = rs;
                resLbl.Text = $"Render Resolution: {(int)Math.Round(_renderScale * 100)}%";
                RefreshResChips();
                MarkCustomProfile(RefreshPresetPills);
            };
            resRow.AddView(chip);
        }
        resScroll.AddView(resRow);
        gfxCard.AddView(resScroll);

        string UpscaleLabel(int m) => m == 2 ? "FSR 1.0 Full (EASU + RCAS)" : (m == 1 ? "FSR 1.0 RCAS" : "Hardware Bilinear");
        var fsrLbl = LauncherTheme.MakeLabel(this, gfxCard, $"Upscaler: {UpscaleLabel(_upscaleMode)}", LauncherTheme.TextPrimary, 13f, true);
        var fsrScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        var fsrRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var fsrGroup = new List<(Button Btn, int Val)>();
        void RefreshFsrChips() { foreach (var (b, v) in fsrGroup) LauncherTheme.StyleChipButton(this, b, _upscaleMode == v, LauncherTheme.AccentAmber); }
        foreach (var (lbl, m) in new[] { ("HW Bilinear", 0), ("FSR RCAS", 1), ("FSR 1.0 Full", 2) })
        {
            var chip = LauncherTheme.MakeChipButton(this, lbl, false, LauncherTheme.AccentAmber);
            fsrGroup.Add((chip, m));
            chip.Click += (_, _) =>
            {
                _upscaleMode = m;
                fsrLbl.Text = $"Upscaler: {UpscaleLabel(_upscaleMode)}";
                RefreshFsrChips();
                MarkCustomProfile(RefreshPresetPills);
            };
            fsrRow.AddView(chip);
        }
        fsrScroll.AddView(fsrRow);
        gfxCard.AddView(fsrScroll);

        var fsrSharpLbl = LauncherTheme.MakeLabel(this, gfxCard, $"FSR Sharpness: {(int)Math.Round(_fsrSharpness * 100)}%", LauncherTheme.TextSecondary, 12.5f);
        var fsrSharpSeek = LauncherTheme.MakeSeekBar(this, 100, (int)Math.Round(_fsrSharpness * 100));
        fsrSharpSeek.ProgressChanged += (_, e) =>
        {
            _fsrSharpness = e.Progress / 100f;
            fsrSharpLbl.Text = $"FSR Sharpness: {e.Progress}%";
        };
        gfxCard.AddView(fsrSharpSeek);

        var anisoLbl = LauncherTheme.MakeLabel(this, gfxCard, $"Texture Filtering: {(_maxAnisotropy <= 1 ? "Fast Linear" : $"{_maxAnisotropy}x Aniso")}", LauncherTheme.TextPrimary, 13f, true);
        var anisoRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var anisoGroup = new List<(Button Btn, int Val)>();
        void RefreshAnisoChips() { foreach (var (b, v) in anisoGroup) LauncherTheme.StyleChipButton(this, b, _maxAnisotropy == v, LauncherTheme.AccentCyan); }
        foreach (var (lbl, aniso, mb) in new[] { ("1x Linear", 1, 0.3f), ("2x Balanced", 2, 0.0f), ("4x", 4, 0.0f), ("8x Crisp", 8, 0.0f) })
        {
            var chip = LauncherTheme.MakeChipButton(this, lbl, false, LauncherTheme.AccentCyan);
            anisoGroup.Add((chip, aniso));
            chip.Click += (_, _) =>
            {
                _maxAnisotropy = aniso;
                _mipBias = mb;
                anisoLbl.Text = $"Texture Filtering: {(_maxAnisotropy <= 1 ? "Fast Linear" : $"{_maxAnisotropy}x Aniso")}";
                RefreshAnisoChips();
                MarkCustomProfile(RefreshPresetPills);
            };
            anisoRow.AddView(chip);
        }
        var anisoScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        anisoScroll.AddView(anisoRow);
        gfxCard.AddView(anisoScroll);

        string TexModeLabel(int m) => m == 2 ? "ETC2 (4-8×)" : (m == 1 ? "16-bit Opaque" : "32-bit RGBA");
        var texLbl = LauncherTheme.MakeLabel(this, gfxCard, $"Textures: {TexModeLabel(_textureMode)} • Max {_maxTextureSize}px • VRAM {_textureBudgetMb} MB • Trees {(int)Math.Round(_forestDensity * 100)}%", LauncherTheme.TextPrimary, 13f, true);

        var texRowScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        var texRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var texModeGroup = new List<(Button Btn, int Val)>();
        void RefreshTexChips()
        {
            foreach (var (b, v) in texModeGroup) LauncherTheme.StyleChipButton(this, b, _textureMode == v, LauncherTheme.AccentAmber);
        }
        foreach (var (lbl, mv) in new[] { ("32-bit RGBA", 0), ("16-bit Low RAM", 1), ("ETC2 (4-8×)", 2) })
        {
            var chip = LauncherTheme.MakeChipButton(this, lbl, false, LauncherTheme.AccentAmber);
            texModeGroup.Add((chip, mv));
            chip.Click += (_, _) =>
            {
                _textureMode = mv;
                texLbl.Text = $"Textures: {TexModeLabel(_textureMode)} • Max {_maxTextureSize}px • VRAM {_textureBudgetMb} MB • Trees {(int)Math.Round(_forestDensity * 100)}%";
                RefreshTexChips();
                MarkCustomProfile(RefreshPresetPills);
            };
            texRow.AddView(chip);
        }
        var texSzGroup = new List<(Button Btn, int Val)>();
        void RefreshTexSzChips() { foreach (var (b, v) in texSzGroup) LauncherTheme.StyleChipButton(this, b, _maxTextureSize == v, LauncherTheme.AccentCyan); }
        foreach (var sz in new[] { 512, 1024, 2048 })
        {
            var chip = LauncherTheme.MakeChipButton(this, $"{sz}px", false, LauncherTheme.AccentCyan);
            texSzGroup.Add((chip, sz));
            chip.Click += (_, _) =>
            {
                _maxTextureSize = sz;
                texLbl.Text = $"Textures: {TexModeLabel(_textureMode)} • Max {_maxTextureSize}px • VRAM {_textureBudgetMb} MB • Trees {(int)Math.Round(_forestDensity * 100)}%";
                RefreshTexSzChips();
                MarkCustomProfile(RefreshPresetPills);
            };
            texRow.AddView(chip);
        }
        texRowScroll.AddView(texRow);
        gfxCard.AddView(texRowScroll);

        var budgetScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        budgetScroll.SetPadding(0, Dp(6), 0, 0);
        var budgetRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var budgetGroup = new List<(Button Btn, int Val)>();
        void RefreshBudgetChips() { foreach (var (b, v) in budgetGroup) LauncherTheme.StyleChipButton(this, b, _textureBudgetMb == v, LauncherTheme.AccentCyan); }
        foreach (var mb in new[] { 256, 384, 500, 1024 })
        {
            var chip = LauncherTheme.MakeChipButton(this, $"{mb} MB VRAM", false, LauncherTheme.AccentCyan);
            budgetGroup.Add((chip, mb));
            chip.Click += (_, _) =>
            {
                _textureBudgetMb = mb;
                texLbl.Text = $"Textures: {TexModeLabel(_textureMode)} • Max {_maxTextureSize}px • VRAM {_textureBudgetMb} MB • Trees {(int)Math.Round(_forestDensity * 100)}%";
                RefreshBudgetChips();
                MarkCustomProfile(RefreshPresetPills);
            };
            budgetRow.AddView(chip);
        }
        var forestGroup = new List<(Button Btn, float Val)>();
        void RefreshForestChips() { foreach (var (b, v) in forestGroup) LauncherTheme.StyleChipButton(this, b, Math.Abs(_forestDensity - v) < 0.08f, LauncherTheme.AccentGreen); }
        foreach (var (lbl, fd) in new[] { ("Trees 50%", 0.50f), ("Trees 75%", 0.75f), ("Trees 95%", 0.90f) })
        {
            var chip = LauncherTheme.MakeChipButton(this, lbl, false, LauncherTheme.AccentGreen);
            forestGroup.Add((chip, fd));
            chip.Click += (_, _) =>
            {
                _forestDensity = fd;
                texLbl.Text = $"Textures: {TexModeLabel(_textureMode)} • Max {_maxTextureSize}px • VRAM {_textureBudgetMb} MB • Trees {(int)Math.Round(_forestDensity * 100)}%";
                RefreshForestChips();
                MarkCustomProfile(RefreshPresetPills);
            };
            budgetRow.AddView(chip);
        }
        budgetScroll.AddView(budgetRow);
        gfxCard.AddView(budgetScroll);

        var distLbl = LauncherTheme.MakeLabel(this, gfxCard, $"Viewing Distance: {_viewingDistance} m", LauncherTheme.TextPrimary, 13f, true);
        var distSeek = LauncherTheme.MakeSeekBar(this, 4800, Math.Clamp(_viewingDistance - 200, 0, 4800));
        var distGroup = new List<(Button Btn, int Val)>();
        void RefreshDistChips() { foreach (var (b, v) in distGroup) LauncherTheme.StyleChipButton(this, b, Math.Abs(_viewingDistance - v) < 40, LauncherTheme.AccentCyan); }
        distSeek.ProgressChanged += (_, e) =>
        {
            _viewingDistance = 200 + e.Progress;
            distLbl.Text = $"Viewing Distance: {_viewingDistance} m";
            RefreshDistChips();
            if (!_applyingProfile) MarkCustomProfile(RefreshPresetPills);
        };
        gfxCard.AddView(distSeek);

        var distScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        var distRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        foreach (var d in new[] { 500, 1500, 2000, 3500, 5000 })
        {
            var chip = LauncherTheme.MakeChipButton(this, $"{d}m", false, LauncherTheme.AccentCyan);
            distGroup.Add((chip, d));
            chip.Click += (_, _) => { _viewingDistance = d; distSeek.Progress = d - 200; };
            distRow.AddView(chip);
        }
        distScroll.AddView(distRow);
        gfxCard.AddView(distScroll);

        var densityLbl = LauncherTheme.MakeLabel(this, gfxCard, $"World Object Density: {_worldObjectDensity}%", LauncherTheme.TextSecondary, 12.5f);
        var densitySeek = LauncherTheme.MakeSeekBar(this, 100, Math.Clamp(_worldObjectDensity, 0, 100));
        densitySeek.ProgressChanged += (_, e) =>
        {
            _worldObjectDensity = e.Progress;
            densityLbl.Text = $"World Object Density: {_worldObjectDensity}%";
            if (!_applyingProfile) MarkCustomProfile(RefreshPresetPills);
        };
        gfxCard.AddView(densitySeek);

        var lodLbl = LauncherTheme.MakeLabel(this, gfxCard, $"LOD Bias: {_lodBias}%", LauncherTheme.TextSecondary, 12.5f);
        var lodSeek = LauncherTheme.MakeSeekBar(this, 180, Math.Clamp(_lodBias + 80, 0, 180));
        lodSeek.ProgressChanged += (_, e) =>
        {
            _lodBias = e.Progress - 80;
            lodLbl.Text = $"LOD Bias: {_lodBias}%";
            if (!_applyingProfile) MarkCustomProfile(RefreshPresetPills);
        };
        gfxCard.AddView(lodSeek);

        var fovLbl = LauncherTheme.MakeLabel(this, gfxCard, $"FOV: {_viewingFov}°  •  Day Ambient Light: {_dayAmbientLight}%", LauncherTheme.TextSecondary, 12.5f);
        var fovSeek = LauncherTheme.MakeSeekBar(this, 40, Math.Clamp(_viewingFov - 35, 0, 40));
        fovSeek.ProgressChanged += (_, e) =>
        {
            _viewingFov = 35 + e.Progress;
            fovLbl.Text = $"FOV: {_viewingFov}°  •  Day Ambient Light: {_dayAmbientLight}%";
        };
        gfxCard.AddView(fovSeek);

        var ambSeek = LauncherTheme.MakeSeekBar(this, 40, Math.Clamp(_dayAmbientLight, 0, 40));
        ambSeek.ProgressChanged += (_, e) =>
        {
            _dayAmbientLight = e.Progress;
            fovLbl.Text = $"FOV: {_viewingFov}°  •  Day Ambient Light: {_dayAmbientLight}%";
        };
        gfxCard.AddView(ambSeek);

        var shResLbl = LauncherTheme.MakeLabel(this, gfxCard, $"Shadow Resolution: {_shadowResolution}px", LauncherTheme.TextSecondary, 12.5f);
        var shResRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var shResGroup = new List<(Button Btn, int Val)>();
        void RefreshShadowResChips() { foreach (var (b, v) in shResGroup) LauncherTheme.StyleChipButton(this, b, _shadowResolution == v, LauncherTheme.AccentCyan); }
        foreach (var sr in new[] { 512, 1024, 2048 })
        {
            var chip = LauncherTheme.MakeChipButton(this, $"{sr}px", false, LauncherTheme.AccentCyan);
            shResGroup.Add((chip, sr));
            chip.Click += (_, _) =>
            {
                _shadowResolution = sr;
                shResLbl.Text = $"Shadow Resolution: {_shadowResolution}px";
                RefreshShadowResChips();
            };
            shResRow.AddView(chip);
        }
        gfxCard.AddView(shResRow);

        LauncherTheme.MakeDivider(this, gfxCard, 10);
        var swShadows = LauncherTheme.MakeSwitchRow(this, gfxCard, "Dynamic Shadows", _shadowsEnabled, v => { _shadowsEnabled = v; if (!_applyingProfile) MarkCustomProfile(RefreshPresetPills); });
        var swShadowAll = LauncherTheme.MakeSwitchRow(this, gfxCard, "Shadow All Shapes", _shadowAllShapes, v => { _shadowAllShapes = v; if (!_applyingProfile) MarkCustomProfile(RefreshPresetPills); });
        var swDistantMtn = LauncherTheme.MakeSwitchRow(this, gfxCard, "Distant Mountains", _distantMountains, v => { _distantMountains = v; if (!_applyingProfile) MarkCustomProfile(RefreshPresetPills); });
        var swParticles = LauncherTheme.MakeSwitchRow(this, gfxCard, "Particles / Smoke / Steam", _particlesEnabled, v => { _particlesEnabled = v; if (!_applyingProfile) MarkCustomProfile(RefreshPresetPills); });
        LauncherTheme.MakeSwitchRow(this, gfxCard, "Overhead Wire (Catenary)", _wireEnabled, v => _wireEnabled = v);
        LauncherTheme.MakeSwitchRow(this, gfxCard, "Double Overhead Wire", _doubleWire, v => _doubleWire = v);
        LauncherTheme.MakeSwitchRow(this, gfxCard, "MSTS Environments (Legacy Sky/Water)", _useMstsEnv, v => _useMstsEnv = v);
        LauncherTheme.MakeSwitchRow(this, gfxCard, "Signal Light Glow", _signalLightGlow, v => _signalLightGlow = v);
        LauncherTheme.MakeSwitchRow(this, gfxCard, "LOD Viewing Extension (match far clip)", _lodViewingExtension, v => _lodViewingExtension = v);
        var swInstancing = LauncherTheme.MakeSwitchRow(this, gfxCard, "GPU Instancing (batch identical scenery)", _modelInstancing, v => { _modelInstancing = v; if (!_applyingProfile) MarkCustomProfile(RefreshPresetPills); });
        var swPerfTuner = LauncherTheme.MakeSwitchRow(this, gfxCard, "Dynamic Performance Tuner", _performanceTuner, v => { _performanceTuner = v; if (!_applyingProfile) MarkCustomProfile(RefreshPresetPills); });
        var swCullTrain = LauncherTheme.MakeSwitchRow(this, gfxCard, "Cull Distant Train Details (couplers & animations only)", _cullTrainDetails, v => { _cullTrainDetails = v; if (!_applyingProfile) MarkCustomProfile(RefreshPresetPills); });
        var swLock60 = LauncherTheme.MakeSwitchRow(this, gfxCard, "Lock Display to 60 Hz (battery & thermals)", _lock60Hz, v => _lock60Hz = v);
        LauncherTheme.MakeSwitchRow(this, gfxCard, "Show Live Telemetry Pill (FPS • ms • RAM • Temp)", _showTelemetry, v => _showTelemetry = v);

        void SyncAllSettingsWidgets()
        {
            _applyingProfile = true;
            resLbl.Text = $"Render Resolution: {(int)Math.Round(_renderScale * 100)}%";
            fsrLbl.Text = $"Upscaler: {UpscaleLabel(_upscaleMode)}";
            fsrSharpSeek.Progress = Math.Clamp((int)Math.Round(_fsrSharpness * 100), 0, 100);
            anisoLbl.Text = $"Texture Filtering: {(_maxAnisotropy <= 1 ? "Fast Linear" : $"{_maxAnisotropy}x Aniso")}";
            texLbl.Text = $"Textures: {TexModeLabel(_textureMode)} • Max {_maxTextureSize}px • VRAM {_textureBudgetMb} MB • Trees {(int)Math.Round(_forestDensity * 100)}%";
            distSeek.Progress = Math.Clamp(_viewingDistance - 200, 0, 4800);
            densitySeek.Progress = Math.Clamp(_worldObjectDensity, 0, 100);
            lodSeek.Progress = Math.Clamp(_lodBias + 80, 0, 180);
            shResLbl.Text = $"Shadow Resolution: {_shadowResolution}px";
            swShadows.Checked = _shadowsEnabled;
            swShadowAll.Checked = _shadowAllShapes;
            swDistantMtn.Checked = _distantMountains;
            swParticles.Checked = _particlesEnabled;
            swInstancing.Checked = _modelInstancing;
            swPerfTuner.Checked = _performanceTuner;
            swCullTrain.Checked = _cullTrainDetails;
            swLock60.Checked = _lock60Hz;

            RefreshPresetPills();
            RefreshResChips();
            RefreshFsrChips();
            RefreshAnisoChips();
            RefreshTexChips();
            RefreshTexSzChips();
            RefreshBudgetChips();
            RefreshForestChips();
            RefreshDistChips();
            RefreshShadowResChips();
            _applyingProfile = false;
        }
        _refreshSettingsUi = SyncAllSettingsWidgets;

        pBalanced.Click += (_, _) => ApplyNamedPreset(PresetBalanced30);
        pSmooth40.Click += (_, _) => ApplyNamedPreset(PresetSmooth40);
        pHigh.Click += (_, _) => ApplyNamedPreset(PresetHighVisuals);
        SyncAllSettingsWidgets();

        // In-Game HUD & Touch Overlay Card
        var hudCard = LauncherTheme.MakeCard(this, panel, "IN-GAME HUD & CAB OVERLAY", LauncherTheme.AccentGreen, 12);
        var guiLbl = LauncherTheme.MakeLabel(this, hudCard, $"HUD Window Scale: {_guiScale:F1}x", LauncherTheme.TextPrimary, 13f, true);
        var guiSeek = LauncherTheme.MakeSeekBar(this, 17, Math.Clamp((int)Math.Round((_guiScale - 0.8f) * 10f), 0, 17));
        guiSeek.ProgressChanged += (_, e) =>
        {
            _guiScale = 0.8f + e.Progress * 0.1f;
            guiLbl.Text = $"HUD Window Scale: {_guiScale:F1}x";
        };
        hudCard.AddView(guiSeek);

        var guiRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        foreach (var scale in new[] { 1.0f, 1.3f, 1.6f, 2.0f, 2.4f })
        {
            var chip = LauncherTheme.MakeChipButton(this, $"{scale:F1}x", false, LauncherTheme.AccentCyan);
            chip.Click += (_, _) => { _guiScale = scale; guiSeek.Progress = Math.Clamp((int)Math.Round((scale - 0.8f) * 10f), 0, 17); };
            guiRow.AddView(chip);
        }
        var guiScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        guiScroll.AddView(guiRow);
        hudCard.AddView(guiScroll);

        var ovScaleLbl = LauncherTheme.MakeLabel(this, hudCard, $"Touch Overlay Size: {(int)Math.Round(_overlayScale * 100)}%", LauncherTheme.TextSecondary, 12.5f);
        var ovScaleSeek = LauncherTheme.MakeSeekBar(this, 65, Math.Clamp((int)Math.Round((_overlayScale - 0.75f) * 100f), 0, 65));
        ovScaleSeek.ProgressChanged += (_, e) =>
        {
            _overlayScale = 0.75f + e.Progress / 100f;
            ovScaleLbl.Text = $"Touch Overlay Size: {(int)Math.Round(_overlayScale * 100)}%";
        };
        hudCard.AddView(ovScaleSeek);

        var ovOpLbl = LauncherTheme.MakeLabel(this, hudCard, $"Touch Overlay Opacity: {_overlayOpacity}%", LauncherTheme.TextSecondary, 12.5f);
        var ovOpSeek = LauncherTheme.MakeSeekBar(this, 60, Math.Clamp(_overlayOpacity - 40, 0, 60));
        ovOpSeek.ProgressChanged += (_, e) =>
        {
            _overlayOpacity = 40 + e.Progress;
            ovOpLbl.Text = $"Touch Overlay Opacity: {_overlayOpacity}%";
        };
        hudCard.AddView(ovOpSeek);

        LauncherTheme.MakeDivider(this, hudCard, 8);
        LauncherTheme.MakeSwitchRow(this, hudCard, "Show Throttle / Brake Confirmation Bar", _showConfirmations, v => _showConfirmations = v);
        LauncherTheme.MakeSwitchRow(this, hudCard, "Translucent Open Rails HUD Windows", _windowGlass, v => _windowGlass = v);

        // Audio & Simulation Card
        var simCard = LauncherTheme.MakeCard(this, panel, "AUDIO, PHYSICS & UNITS", LauncherTheme.AccentAmber, 12);
        var volLbl = LauncherTheme.MakeLabel(this, simCard, $"Master Sound Volume: {_soundVolume}%", LauncherTheme.TextPrimary, 13f, true);
        var volSeek = LauncherTheme.MakeSeekBar(this, 100, Math.Clamp(_soundVolume, 0, 100));
        volSeek.ProgressChanged += (_, e) =>
        {
            _soundVolume = e.Progress;
            volLbl.Text = $"Master Sound Volume: {_soundVolume}%";
        };
        simCard.AddView(volSeek);

        var sndDetLbl = LauncherTheme.MakeLabel(this, simCard, $"Sound Detail: {_soundDetailLevel}  •  Cab Pass-Thru: {_extSoundPassThru}%", LauncherTheme.TextSecondary, 12.5f);
        var sndRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var sndGroup = new List<(Button Btn, int Val)>();
        void RefreshSndChips() { foreach (var (b, v) in sndGroup) LauncherTheme.StyleChipButton(this, b, _soundDetailLevel == v, LauncherTheme.AccentCyan); }
        foreach (var (lbl, lv) in new[] { ("Low 1", 1), ("Med 3", 3), ("High 5", 5) })
        {
            var chip = LauncherTheme.MakeChipButton(this, lbl, _soundDetailLevel == lv, LauncherTheme.AccentCyan);
            sndGroup.Add((chip, lv));
            chip.Click += (_, _) =>
            {
                _soundDetailLevel = lv;
                sndDetLbl.Text = $"Sound Detail: {_soundDetailLevel}  •  Cab Pass-Thru: {_extSoundPassThru}%";
                RefreshSndChips();
            };
            sndRow.AddView(chip);
        }
        simCard.AddView(sndRow);

        var passSeek = LauncherTheme.MakeSeekBar(this, 100, Math.Clamp(_extSoundPassThru, 0, 100));
        passSeek.ProgressChanged += (_, e) =>
        {
            _extSoundPassThru = e.Progress;
            sndDetLbl.Text = $"Sound Detail: {_soundDetailLevel}  •  Cab Pass-Thru: {_extSoundPassThru}%";
        };
        simCard.AddView(passSeek);

        LauncherTheme.MakeDivider(this, simCard, 8);
        LauncherTheme.MakeSwitchRow(this, simCard, "Advanced Adhesion Model (Wheel Slip)", _advancedAdhesion, v => _advancedAdhesion = v);
        LauncherTheme.MakeSwitchRow(this, simCard, "Weather Affects Rail Adhesion", _adhesionProportional, v => _adhesionProportional = v);
        var adhLbl = LauncherTheme.MakeLabel(this, simCard, $"Adhesion Factor: {_adhesionFactor}%", LauncherTheme.TextSecondary, 12.5f);
        var adhSeek = LauncherTheme.MakeSeekBar(this, 100, Math.Clamp(_adhesionFactor - 50, 0, 100));
        adhSeek.ProgressChanged += (_, e) => { _adhesionFactor = 50 + e.Progress; adhLbl.Text = $"Adhesion Factor: {_adhesionFactor}%"; };
        simCard.AddView(adhSeek);

        LauncherTheme.MakeSwitchRow(this, simCard, "Graduated Release Air Brakes", _graduatedRelease, v => _graduatedRelease = v);
        LauncherTheme.MakeSwitchRow(this, simCard, "Overspeed Emergency Control", _speedControl, v => _speedControl = v);
        LauncherTheme.MakeSwitchRow(this, simCard, "Cab Vigilance / Alerter", _alerter, v => _alerter = v);
        LauncherTheme.MakeSwitchRow(this, simCard, "Break Couplers on Excess Force", _breakCouplers, v => _breakCouplers = v);
        LauncherTheme.MakeSwitchRow(this, simCard, "Curve Speed Dependent Resistance", _curveSpeedDependent, v => _curveSpeedDependent = v);
        LauncherTheme.MakeSwitchRow(this, simCard, "Tunnel Air Resistance", _tunnelResistance, v => _tunnelResistance = v);
        LauncherTheme.MakeSwitchRow(this, simCard, "Wind Resistance", _windResistance, v => _windResistance = v);
        LauncherTheme.MakeSwitchRow(this, simCard, "Simple Control Physics", _simpleControls, v => _simpleControls = v);
        LauncherTheme.MakeSwitchRow(this, simCard, "Steam Locomotives Hot-Start", _hotStart, v => _hotStart = v);
        LauncherTheme.MakeSwitchRow(this, simCard, "Electric Locomotives Hot-Start (Panto Up)", _electricHotStart, v => _electricHotStart = v);
        LauncherTheme.MakeSwitchRow(this, simCard, "Require Manual Diesel Engine Start", _noDieselStart, v => _noDieselStart = v);

        LauncherTheme.MakeLabel(this, simCard, "Brake Pipe Charging Rate (PSI/min)", LauncherTheme.TextMuted, 11.5f, true);
        var bpRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var bpGroup = new List<(Button Btn, int Val)>();
        void RefreshBpChips() { foreach (var (b, v) in bpGroup) LauncherTheme.StyleChipButton(this, b, _brakeChargingRate == v, LauncherTheme.AccentCyan); }
        foreach (var (lbl, r) in new[] { ("21 Std", 21), ("42 Fast", 42), ("1000 Max", 1000) })
        {
            var chip = LauncherTheme.MakeChipButton(this, lbl, _brakeChargingRate == r, LauncherTheme.AccentCyan);
            bpGroup.Add((chip, r));
            chip.Click += (_, _) => { _brakeChargingRate = r; RefreshBpChips(); };
            bpRow.AddView(chip);
        }
        simCard.AddView(bpRow);

        LauncherTheme.MakeLabel(this, simCard, "Cab Camera Vibration Level", LauncherTheme.TextMuted, 11.5f, true);
        var vibRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var vibGroup = new List<(Button Btn, int Val)>();
        void RefreshVibChips() { foreach (var (b, v) in vibGroup) LauncherTheme.StyleChipButton(this, b, _carVibratingLevel == v, LauncherTheme.AccentGreen); }
        foreach (var (lbl, v) in new[] { ("Off", 0), ("Subtle", 1), ("Medium", 2), ("Heavy", 3) })
        {
            var chip = LauncherTheme.MakeChipButton(this, lbl, _carVibratingLevel == v, LauncherTheme.AccentGreen);
            vibGroup.Add((chip, v));
            chip.Click += (_, _) => { _carVibratingLevel = v; RefreshVibChips(); };
            vibRow.AddView(chip);
        }
        var vibScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        vibScroll.AddView(vibRow);
        simCard.AddView(vibScroll);

        LauncherTheme.MakeLabel(this, simCard, "Speed & Distance Units", LauncherTheme.TextMuted, 11.5f, true);
        var unitsRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var unitsGroup = new List<(Button Btn, int Idx)>();
        void RefreshUnitsChips() { foreach (var (b, idx) in unitsGroup) LauncherTheme.StyleChipButton(this, b, _unitsIdx == idx, LauncherTheme.AccentCyan); }
        for (int i = 0; i < UnitsValues.Length; i++)
        {
            int cap = i;
            var chip = LauncherTheme.MakeChipButton(this, UnitsValues[i], _unitsIdx == cap, LauncherTheme.AccentCyan);
            unitsGroup.Add((chip, cap));
            chip.Click += (_, _) => { _unitsIdx = cap; RefreshUnitsChips(); };
            unitsRow.AddView(chip);
        }
        simCard.AddView(unitsRow);

        LauncherTheme.MakeLabel(this, simCard, "Air Brake Pressure Units", LauncherTheme.TextMuted, 11.5f, true);
        var pUnitsRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
        var pUnitsGroup = new List<(Button Btn, int Idx)>();
        void RefreshPUnitsChips() { foreach (var (b, idx) in pUnitsGroup) LauncherTheme.StyleChipButton(this, b, _pressureUnitIdx == idx, LauncherTheme.AccentAmber); }
        for (int i = 0; i < PressureUnitsValues.Length; i++)
        {
            int cap = i;
            var chip = LauncherTheme.MakeChipButton(this, PressureUnitsValues[i], _pressureUnitIdx == cap, LauncherTheme.AccentAmber);
            pUnitsGroup.Add((chip, cap));
            chip.Click += (_, _) => { _pressureUnitIdx = cap; RefreshPUnitsChips(); };
            pUnitsRow.AddView(chip);
        }
        var pUnitsScroll = new HorizontalScrollView(this) { HorizontalScrollBarEnabled = false };
        pUnitsScroll.AddView(pUnitsRow);
        simCard.AddView(pUnitsScroll);

        LauncherTheme.MakeDivider(this, simCard, 8);
        LauncherTheme.MakeSwitchRow(this, simCard, "Auto-Save Every 15 Minutes", _autoSaveActive, v => _autoSaveActive = v);
        LauncherTheme.MakeSwitchRow(this, simCard, "Suppress Non-Fatal Shape Warnings", _suppressShapeWarnings, v => _suppressShapeWarnings = v);
        LauncherTheme.MakeSwitchRow(this, simCard, "Enable CSV Physics / Data Logger", _dataLogger, v => _dataLogger = v);

        var ctrlCard = LauncherTheme.MakeCard(this, panel, "TOUCH & CONTROLLER BINDINGS", LauncherTheme.AccentCyan, 12);
        LauncherTheme.MakeLabel(this, ctrlCard, "Touchscreen: 1-finger drag orbits camera • 2-finger pinch zooms • Horizontal 2D cab swipe switches view • Back opens Pause Menu • Tap FPS pill for Detailed HUD • Tap Speed pill for F5 Driving.", LauncherTheme.TextSecondary, 12f);
        LauncherTheme.MakeLabel(this, ctrlCard, "Gamepad: L-Stick = Throttle • RT/LT = Train Brake • RB/LB = Engine Brake • D-Pad = Reverser & Dyn Brake • A/B/X/Y = Horn/Bell/Lights/Sand • R-Stick = Camera • Start = Pause.", LauncherTheme.TextMuted, 11.5f);

        scroll.AddView(panel);
        _tabPanels.Add(scroll);
        return scroll;
    }

    private void ApplyNamedPreset(string presetName)
    {
        _applyingProfile = true;
        _graphicsProfile = presetName;
        if (presetName == PresetSmooth40)
        {
            _renderScale = 0.65f;
            _upscaleMode = 2;
            _fsrSharpness = 0.80f;
            _maxAnisotropy = 2;
            _mipBias = 0.2f;
            _viewingDistance = 1500;
            _worldObjectDensity = 70;
            _lodBias = -45;
            _textureMode = 2;
            _maxTextureSize = 1024;
            _textureBudgetMb = 384;
            _forestDensity = 0.50f;
            _shadowsEnabled = false;
            _shadowAllShapes = false;
            _distantMountains = false;
            _particlesEnabled = false;
            _modelInstancing = true;
            _performanceTuner = true;
            _performanceTarget = 40;
            _cullTrainDetails = true;
            _shadowMapCount = 0;
            _shadowMapDistance = 1000;
            _shadowResolution = 512;
            _particleLimit = 30;
            _aggressiveTrainCulling = false;
            _trainCullDistance = 60;
            _disableWaterReflections = true;
            _simplifyShaderVariants = true;
            _lock60Hz = true;
        }
        else if (presetName == PresetHighVisuals)
        {
            _renderScale = 0.90f;
            _upscaleMode = 1;
            _fsrSharpness = 0.70f;
            _maxAnisotropy = 8;
            _mipBias = 0.0f;
            _viewingDistance = 3500;
            _worldObjectDensity = 100;
            _lodBias = -10;
            _textureMode = 0;
            _maxTextureSize = 2048;
            _textureBudgetMb = 1024;
            _forestDensity = 0.90f;
            _shadowsEnabled = true;
            _shadowAllShapes = false;
            _distantMountains = true;
            _particlesEnabled = true;
            _modelInstancing = true;
            _performanceTuner = false;
            _performanceTarget = 30;
            _cullTrainDetails = false;
            _shadowMapCount = 2;
            _shadowMapDistance = 2000;
            _shadowResolution = 1024;
            _particleLimit = 100;
            _aggressiveTrainCulling = false;
            _trainCullDistance = 100;
            _disableWaterReflections = false;
            _simplifyShaderVariants = false;
            _lock60Hz = false;
        }
        else // Mali Balanced 30 FPS
        {
            _graphicsProfile = PresetBalanced30;
            _renderScale = 0.75f;
            _upscaleMode = 2;
            _fsrSharpness = 0.75f;
            _maxAnisotropy = 2;
            _mipBias = 0.0f;
            _viewingDistance = 2000;
            _worldObjectDensity = 85;
            _lodBias = -35;
            _textureMode = 2;
            _maxTextureSize = 2048;
            _textureBudgetMb = 500;
            _forestDensity = 0.75f;
            _shadowsEnabled = false;
            _shadowAllShapes = false;
            _distantMountains = false;
            _particlesEnabled = false;
            _modelInstancing = true;
            _performanceTuner = true;
            _performanceTarget = 30;
            _cullTrainDetails = true;
            _shadowMapCount = 1;
            _shadowMapDistance = 1500;
            _shadowResolution = 1024;
            _particleLimit = 60;
            _aggressiveTrainCulling = false;
            _trainCullDistance = 75;
            _disableWaterReflections = false;
            _simplifyShaderVariants = false;
            _lock60Hz = true;
        }
        _maxTrackLODs = 0;
        _tightTrackCulling = false;
        _applyingProfile = false;
        _refreshSettingsUi?.Invoke();
        UpdateAllStatusDisplays();
    }

    private void MarkCustomProfile(Action refreshPills)
    {
        if (_graphicsProfile != "Custom")
        {
            _graphicsProfile = "Custom";
            refreshPills();
            UpdateAllStatusDisplays();
        }
    }

    // -----------------------------------------------------------------------
    // Navigation & Preview Lifecycle
    // -----------------------------------------------------------------------

    private void SelectTab(int index)
    {
        if (_tabPanels.Count == 0) return;
        int prev = _selectedTab;
        index = Math.Clamp(index, 0, _tabPanels.Count - 1);
        _selectedTab = index;
        SyncBuilderPreviewLifecycle();
        for (int i = 0; i < _tabPanels.Count; i++)
        {
            bool show = i == index;
            if (show)
            {
                bool wasHidden = _tabPanels[i].Visibility != ViewStates.Visible;
                _tabPanels[i].Visibility = ViewStates.Visible;
                if (wasHidden && prev != index)
                    MpvMotion.AnimateTabSwap(_tabPanels[i], slideRight: index > prev);
            }
            else
            {
                _tabPanels[i].Visibility = ViewStates.Gone;
            }
        }
        _floatingNavBar?.SetSelected(index, animated: prev != index);
    }

    private void SyncBuilderPreviewLifecycle()
    {
        // Tab 1 is Consist Studio
        if (_activityResumed && _selectedTab == 1 && !_routeLaunchPending)
        {
            if (!_previewAttached)
            {
                _builderPreview?.Attach();
                _previewAttached = true;
                SyncBuilderPreview();
            }
        }
        else
        {
            DetachBuilderPreview();
        }
    }

    private void DetachBuilderPreview()
    {
        if (!_previewAttached) return;
        _previewAttached = false;
        _builderPreview?.Detach();
    }

    private async Task<bool> StartRouteActivityAsync(Intent intent)
    {
        if (_routeLaunchPending)
        {
            ShowToast("Launch already in progress — please wait.");
            return false;
        }
        _routeLaunchPending = true;
        DetachBuilderPreview();
        try
        {
            if (_builderPreview != null)
            {
                var disposeTask = _builderPreview.DisposeBeforeRouteAsync();
                var timeout = Task.Delay(TimeSpan.FromSeconds(2));
                var completed = await Task.WhenAny(disposeTask, timeout).ConfigureAwait(true);
                if (completed != disposeTask)
                {
                    Log.Warn(LogTag, "DisposeBeforeRouteAsync timed out — proceeding with route launch anyway.");
                    SetStatusBanner("Preview close timed out, launching anyway.", LauncherTheme.AccentAmber);
                }
                else
                {
                    await disposeTask.ConfigureAwait(true);
                }
            }
            try { SavePrefs(); }
            catch (Exception ex)
            {
                Log.Warn(LogTag, $"SavePrefs failed before launch: {ex}");
            }
            _activityResumed = false;
            Log.Info(LogTag, $"Launching Open Rails: mode={intent.GetStringExtra("mode")}, action={intent.GetStringExtra("launchAction")}");
            SetStatusBanner("Starting Open Rails...", LauncherTheme.AccentCyan);
            StartActivity(intent);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error(LogTag, $"Could not release consist preview before route launch: {ex}");
            SetStatusBanner("Route not started: the 3D preview could not be closed safely. Please retry.", LauncherTheme.AccentRed);
            ShowToast("Route launch failed. Please retry.");
            return false;
        }
        finally
        {
            _routeLaunchPending = false;
            if (!IsFinishing && !IsDestroyed) SyncBuilderPreviewLifecycle();
        }
    }

    // -----------------------------------------------------------------------
    // Mode & Chip Refreshes
    // -----------------------------------------------------------------------

    private void RefreshDriveModeUi()
    {
        foreach (var (b, m) in _driveModeButtons)
            LauncherTheme.StyleChipButton(this, b, _driveMode == m, LauncherTheme.AccentCyan);

        bool explorerOrPlus = _driveMode == 0 || _driveMode == 3;
        bool needsEnv = explorerOrPlus || _driveMode == 4;

        if (_explorerGridContainer != null) _explorerGridContainer.Visibility = explorerOrPlus ? ViewStates.Visible : ViewStates.Gone;
        if (_activitySection != null) _activitySection.Visibility = _driveMode == 1 ? ViewStates.Visible : ViewStates.Gone;
        if (_timetableSection != null) _timetableSection.Visibility = _driveMode == 4 ? ViewStates.Visible : ViewStates.Gone;
        if (_resumeSection != null) _resumeSection.Visibility = _driveMode == 2 ? ViewStates.Visible : ViewStates.Gone;
        if (_envCard != null) _envCard.Visibility = needsEnv ? ViewStates.Visible : ViewStates.Gone;
        if (_timeSection != null) _timeSection.Visibility = explorerOrPlus ? ViewStates.Visible : ViewStates.Gone;

        UpdateAllStatusDisplays();
    }

    private void RefreshEnvAndDayChips()
    {
        for (int i = 0; i < _timeChips.Count; i++)
            LauncherTheme.StyleChipButton(this, _timeChips[i], _timeIdx == i, LauncherTheme.AccentAmber);
        for (int i = 0; i < _seasonChips.Count; i++)
            LauncherTheme.StyleChipButton(this, _seasonChips[i], _seasonIdx == i, LauncherTheme.AccentCyan);
        for (int i = 0; i < _weatherChips.Count; i++)
            LauncherTheme.StyleChipButton(this, _weatherChips[i], _weatherIdx == i, LauncherTheme.AccentGreen);
        for (int i = 0; i < _dayChips.Count; i++)
            LauncherTheme.StyleChipButton(this, _dayChips[i], _dayIdx == i, LauncherTheme.AccentCyan);
    }

    private void SetStatusBanner(string message, string colorHex)
    {
        if (_statusBanner == null) return;
        _statusBanner.Text = message;
        _statusBanner.SetTextColor(Color.ParseColor(colorHex));
    }

    private void ShowToast(string message)
    {
        try
        {
            Toast.MakeText(this, message, ToastLength.Long)?.Show();
        }
        catch { }
    }

    private void ShowStoragePrompt(bool force = false)
    {
        if (_storageDialog != null)
        {
            try { _storageDialog.Dismiss(); } catch { }
            _storageDialog = null;
        }

        var builder = new AlertDialog.Builder(this);
        builder.SetTitle("All Files Access Required");
        builder.SetMessage("Open Rails needs access to your device storage to load routes, consists, and saves.\n\nTap 'Grant Access' to open the settings page and enable \"All files access\" for this app.");
        builder.SetCancelable(!force);
        builder.SetPositiveButton("Grant Access", (_, _) =>
        {
            _storageDialog = null;
            AndroidStorageHelper.RequestAllFilesAccess(this);
        });
        builder.SetNegativeButton("Not Now", (_, _) =>
        {
            _storageDialog = null;
            _storagePromptShown = true;
        });
        _storageDialog = builder.Create();
        _storageDialog.Show();
    }

    // -----------------------------------------------------------------------
    // Touch Picker Dialogs (Searchable dark ListView sheets)
    // -----------------------------------------------------------------------

    private void OpenRoutePickerDialog()
    {
        if (_routes.Count == 0)
        {
            SetStatusBanner("No routes found. Add a content folder in Storage & Tools.", LauncherTheme.AccentAmber);
            OpenStorageToolsSheet();
            return;
        }
        var labels = _routes.Select(r => r.Name).ToList();
        var subs = _routes.Select(r => $"{(r.IsElectrified ? "Electrified" : "Diesel/Non-AC")} • {r.PathCount} paths • {r.ActivityCount} activities").ToList();
        LauncherTheme.ShowSearchablePicker(this, "Routes", labels, _selectedRouteIdx, SelectRouteIndex, subs);
    }

    private void OpenPathPickerDialog()
    {
        if (_paths.Count == 0) return;
        var labels = _paths.Select(p => IOPath.GetFileNameWithoutExtension(p) ?? p).ToList();
        LauncherTheme.ShowSearchablePicker(this, "Explore Paths", labels, _selectedPathIdx, SelectPathIndex);
    }

    private void OpenConsistPickerDialog()
    {
        if (_consists.Count == 0) return;
        var labels = _consists.Select(c => c.DisplayName).ToList();
        var subs = _consists.Select(c =>
        {
            if (_metricsCache.TryGetCachedConsistSummary(c.FilePath, out var sum))
                return $"{sum.FormatCounts()} • {sum.FormatLengthAndMass()}";
            return IOPath.GetFileName(c.FilePath) ?? string.Empty;
        }).ToList();
        int currentGlobal = (_selectedConsistIdx >= 0 && _selectedConsistIdx < _filteredConsists.Count)
            ? _consists.IndexOf(_filteredConsists[_selectedConsistIdx])
            : -1;
        LauncherTheme.ShowSearchablePicker(this, "Consists", labels, currentGlobal, origIdx =>
        {
            if (origIdx < 0 || origIdx >= _consists.Count) return;
            if (_driveConsistSearch != null && !string.IsNullOrEmpty(_driveConsistSearch.Text))
                _driveConsistSearch.Text = string.Empty;
            int fIdx = _filteredConsists.IndexOf(_consists[origIdx]);
            if (fIdx >= 0) SelectConsistIndex(fIdx);
        }, subs);
    }

    private void OpenActivityPickerDialog()
    {
        if (_activities.Count == 0) return;
        var labels = _activities.Select(a => a.Name).ToList();
        var subs = _activities.Select(a => string.IsNullOrWhiteSpace(a.Briefing) ? IOPath.GetFileName(a.ActFile) ?? "" : a.Briefing.Replace('\n', ' ')).ToList();
        LauncherTheme.ShowSearchablePicker(this, "Activities", labels, _selectedActivityIdx, SelectActivityIndex, subs);
    }

    private void OpenTimetableSetPickerDialog()
    {
        if (_timetableSets.Count == 0) return;
        var labels = _timetableSets.Select(t => t.Description).ToList();
        LauncherTheme.ShowSearchablePicker(this, "Timetable Sets", labels, _selectedTimetableSetIdx, idx =>
        {
            _selectedTimetableSetIdx = idx;
            RefreshTimetables();
        });
    }

    private void OpenTimetableSheetPickerDialog()
    {
        if (_timetables.Count == 0) return;
        var labels = _timetables.Select(t => string.IsNullOrWhiteSpace(t.Description) ? "Timetable" : t.Description).ToList();
        LauncherTheme.ShowSearchablePicker(this, "Timetable Sheets", labels, _selectedTimetableIdx, idx =>
        {
            _selectedTimetableIdx = idx;
            RefreshTimetableTrains();
        });
    }

    private void OpenTimetableTrainPickerDialog()
    {
        if (_timetableTrains.Count == 0) return;
        var labels = _timetableTrains.Select(tr => string.IsNullOrWhiteSpace(tr.StartTime) ? tr.Train : $"{tr.Train} ({tr.StartTime})").ToList();
        LauncherTheme.ShowSearchablePicker(this, "Timetable Trains", labels, _selectedTimetableTrainIdx, idx =>
        {
            _selectedTimetableTrainIdx = idx;
            UpdateTimetableBriefing();
        });
    }

    private void OpenTtWeatherFilePickerDialog()
    {
        var labels = new List<string> { "(Use Season & Weather below)" };
        labels.AddRange(_ttWeatherFiles.Select(f => IOPath.GetFileName(f) ?? f));
        LauncherTheme.ShowSearchablePicker(this, "Timetable Weather", labels, _selectedTtWeatherFileIdx, idx =>
        {
            _selectedTtWeatherFileIdx = idx;
            if (_ttWeatherFileValue != null && idx >= 0 && idx < labels.Count)
                _ttWeatherFileValue.Text = labels[idx];
        });
    }

    private void OpenStockPickerDialog()
    {
        if (_filteredStock.Count == 0) return;
        var labels = _filteredStock.Select(s => s.DisplayName).ToList();
        var subs = _filteredStock.Select(s => $"{s.FolderName}/{s.BaseName}").ToList();
        LauncherTheme.ShowSearchablePicker(this, "Rolling Stock", labels, _selectedStockIdx, idx =>
        {
            _selectedStockIdx = idx;
            if (_builderStockValue != null && idx >= 0 && idx < _filteredStock.Count)
                _builderStockValue.Text = $"{_filteredStock[idx].DisplayName} ({_filteredStock[idx].FolderName})";
            PreviewSelectedStockItem();
        }, subs);
    }

    // -----------------------------------------------------------------------
    // Selection Mutators
    // -----------------------------------------------------------------------

    private void SelectRouteIndex(int idx)
    {
        if (idx < 0 || idx >= _routes.Count) return;
        _selectedRouteIdx = idx;
        _lastRouteDir = _routes[idx].RouteDir;
        RefreshRoutePaths();
        _routeCardsAdapter?.NotifyDataSetChanged();
        UpdateAllStatusDisplays();
    }

    private void SelectPathIndex(int idx)
    {
        if (idx < 0 || idx >= _paths.Count) return;
        _selectedPathIdx = idx;
        _lastPathFile = _paths[idx];
        if (_drivePathValue != null)
            _drivePathValue.Text = IOPath.GetFileNameWithoutExtension(_paths[idx]) ?? _paths[idx];
        RebuildQuickPathChips();
        UpdateAllStatusDisplays();
    }

    private void SelectConsistIndex(int filteredIdx)
    {
        if (filteredIdx < 0 || filteredIdx >= _filteredConsists.Count) return;
        _selectedConsistIdx = filteredIdx;
        _lastConsistFile = _filteredConsists[filteredIdx].FilePath;
        if (_driveConsistValue != null)
            _driveConsistValue.Text = _filteredConsists[filteredIdx].DisplayName;
        RebuildQuickConsistChips();
        _studioConsistAdapter?.NotifyDataSetChanged();
        UpdateAllStatusDisplays();
    }

    private void SelectActivityIndex(int idx)
    {
        if (idx < 0 || idx >= _activities.Count) return;
        _selectedActivityIdx = idx;
        UpdateActivityBriefing();
        RebuildActivityQuickList();
        UpdateAllStatusDisplays();
    }

    // -----------------------------------------------------------------------
    // Storage & Content Scanning
    // -----------------------------------------------------------------------

    private void RefreshStorageStatus()
    {
        bool hasAll = AndroidStorageHelper.HasAllFilesAccess();
        if (_storageBadge != null)
        {
            _storageBadge.Text = hasAll ? "Storage Access: OK" : "Grant Storage Access";
            _storageBadge.SetTextColor(Color.ParseColor(hasAll ? LauncherTheme.AccentGreen : LauncherTheme.AccentAmber));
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
                row.SetMinimumHeight(Dp(48));
                row.SetPadding(Dp(4), Dp(4), Dp(4), Dp(4));

                var tv = new TextView(this) { Text = "• " + folder, TextSize = 12.5f };
                tv.SetTextColor(Color.ParseColor(LauncherTheme.TextPrimary));
                tv.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(8) };
                row.AddView(tv);

                if (!string.Equals(folder, defaultExt, StringComparison.OrdinalIgnoreCase))
                {
                    var remBtn = LauncherTheme.MakeChipButton(this, "Remove", false, LauncherTheme.AccentRed);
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

    private void ScanContent()
    {
        int gen = System.Threading.Interlocked.Increment(ref _scanGeneration);
        var folders = AndroidStorageHelper.GetSavedContentFolders(this).ToList();

        if (_routeCountBadge != null)
            _routeCountBadge.Text = "Scanning routes & rolling stock...";

        _heroThumbImg?.SetImageBitmap(null);
        _metricsCache.ClearAll();

        Task.Run(() =>
        {
            var routes = new List<RouteEntry>();
            var consists = new List<ConsistEntry>();
            var allStock = new List<StockEntry>();

            foreach (var root in folders)
            {
                if (System.Threading.Volatile.Read(ref _scanGeneration) != gen)
                    return;

                try
                {
                    var routesDir = FileSystemCompat.ResolvePath(IOPath.Combine(root, "ROUTES"));
                    if (Directory.Exists(routesDir))
                    {
                        foreach (var dir in Directory.EnumerateDirectories(routesDir).OrderBy(d => d))
                        {
                            if (System.Threading.Volatile.Read(ref _scanGeneration) != gen)
                                return;

                            var trk = Directory.EnumerateFiles(dir, "*.trk", SearchOption.TopDirectoryOnly)
                                               .Concat(Directory.EnumerateFiles(dir, "*.TRK", SearchOption.TopDirectoryOnly))
                                               .FirstOrDefault();
                            if (trk == null) continue;

                            var trkText = ConsistMetricsCache.ReadMstsText(trk);
                            var friendly = ConsistMetricsCache.ExtractMstsQuotedValue(trkText, "Name");
                            if (string.IsNullOrWhiteSpace(friendly))
                                friendly = IOPath.GetFileName(dir) ?? "Route";
                            var desc = ConsistMetricsCache.ExtractMstsQuotedValue(trkText, "Description");
                            bool electrified = Regex.IsMatch(trkText, @"\bElectrified\s*\(\s*0*1\s*\)", RegexOptions.IgnoreCase);
                            string shortDesc = string.IsNullOrWhiteSpace(desc) ? "" : desc.Replace("\r", " ").Replace("\n", " ").Trim();
                            if (shortDesc.Length > 200) shortDesc = shortDesc.Substring(0, 197) + "...";

                            var graphic = ConsistMetricsCache.ExtractMstsTokenOrQuotedValue(trkText, "Graphic");
                            var loading = ConsistMetricsCache.ExtractMstsTokenOrQuotedValue(trkText, "LoadingScreen");

                            int pathCnt = 0;
                            try
                            {
                                var pDir = FileSystemCompat.ResolvePath(IOPath.Combine(dir, "PATHS"));
                                if (Directory.Exists(pDir))
                                    pathCnt = Directory.EnumerateFiles(pDir, "*.pat", SearchOption.TopDirectoryOnly).Count()
                                        + Directory.EnumerateFiles(pDir, "*.PAT", SearchOption.TopDirectoryOnly).Count();
                            }
                            catch { }

                            int actCnt = 0;
                            try
                            {
                                var aDir = FileSystemCompat.ResolvePath(IOPath.Combine(dir, "ACTIVITIES"));
                                if (Directory.Exists(aDir))
                                    actCnt = Directory.EnumerateFiles(aDir, "*.act", SearchOption.TopDirectoryOnly).Count()
                                        + Directory.EnumerateFiles(aDir, "*.ACT", SearchOption.TopDirectoryOnly).Count();
                            }
                            catch { }

                            routes.Add(new RouteEntry(friendly, dir, shortDesc, electrified, graphic, loading, pathCnt, actCnt));
                        }
                    }

                    var consistsDir = FileSystemCompat.ResolvePath(IOPath.Combine(root, "TRAINS", "CONSISTS"));
                    if (Directory.Exists(consistsDir))
                    {
                        foreach (var con in Directory.EnumerateFiles(consistsDir, "*.con", SearchOption.TopDirectoryOnly)
                                                    .Concat(Directory.EnumerateFiles(consistsDir, "*.CON", SearchOption.TopDirectoryOnly))
                                                    .OrderBy(c => c))
                        {
                            if (System.Threading.Volatile.Read(ref _scanGeneration) != gen)
                                return;

                            var (disp, rawName) = DescribeConsistQuick(con);
                            consists.Add(new ConsistEntry(disp, con, rawName));
                        }
                    }

                    var trainsetDir = FileSystemCompat.ResolvePath(IOPath.Combine(root, "TRAINS", "TRAINSET"));
                    if (Directory.Exists(trainsetDir))
                    {
                        foreach (var stockDir in Directory.EnumerateDirectories(trainsetDir).OrderBy(d => d))
                        {
                            if (System.Threading.Volatile.Read(ref _scanGeneration) != gen)
                                return;

                            var folderName = IOPath.GetFileName(stockDir) ?? string.Empty;
                            foreach (var file in Directory.EnumerateFiles(stockDir, "*", SearchOption.TopDirectoryOnly).OrderBy(f => f))
                            {
                                var ext = IOPath.GetExtension(file).ToLowerInvariant();
                                if (ext != ".eng" && ext != ".wag") continue;
                                var baseName = IOPath.GetFileNameWithoutExtension(file) ?? string.Empty;
                                var friendly = ConsistMetricsCache.ExtractMstsNameFast(file);
                                if (string.IsNullOrWhiteSpace(friendly)) friendly = baseName;
                                var tag = ext == ".eng" ? "[LOCO]" : "[CAR]";
                                allStock.Add(new StockEntry
                                {
                                    DisplayName = $"{tag} {friendly}",
                                    BaseName = baseName,
                                    FolderName = folderName,
                                    RootDir = root,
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

            if (System.Threading.Volatile.Read(ref _scanGeneration) != gen)
                return;

            RunOnUiThread(() =>
            {
                if (IsFinishing || IsDestroyed || gen != _scanGeneration)
                    return;

                _routes.Clear();
                _routes.AddRange(routes);
                _consists.Clear();
                _consists.AddRange(consists);
                _allStock.Clear();
                _allStock.AddRange(allStock);

                if (_routeCountBadge != null)
                    _routeCountBadge.Text = $"{_routes.Count} routes • {_consists.Count} consists";

                _selectedRouteIdx = _routes.Count > 0 ? 0 : -1;
                if (!string.IsNullOrEmpty(_lastRouteDir))
                {
                    int savedIdx = _routes.FindIndex(r => string.Equals(r.RouteDir, _lastRouteDir, StringComparison.OrdinalIgnoreCase));
                    if (savedIdx >= 0) _selectedRouteIdx = savedIdx;
                }

                ApplyRouteFilter();
                ApplyConsistFilter();
                ApplyStockFilter();
                RefreshRoutePaths();
                ScanSaves();
                UpdateAllStatusDisplays();
            });
        });
    }

    private static (string DisplayName, string RawName) DescribeConsistQuick(string conPath)
    {
        var fallback = IOPath.GetFileNameWithoutExtension(conPath) ?? "—";
        try
        {
            var text = ConsistMetricsCache.ReadMstsText(conPath);
            var name = ConsistMetricsCache.ExtractMstsQuotedValue(text, "Name");
            if (string.IsNullOrWhiteSpace(name)) name = fallback;
            int locos = Regex.Matches(text, @"\bEngine\s*\(", RegexOptions.IgnoreCase).Count;
            int wagons = Regex.Matches(text, @"\bWagon\s*\(", RegexOptions.IgnoreCase).Count;
            string disp = (locos > 0 || wagons > 0) ? $"{name} ({locos}L+{wagons}W)" : name;
            return (disp, name);
        }
        catch { return (fallback, fallback); }
    }

    private static bool TryValidateConsistRollingStock(string conPath, out string? missingDetail)
    {
        missingDetail = null;
        try
        {
            if (string.IsNullOrWhiteSpace(conPath) || !File.Exists(conPath))
                return true;

            var text = ConsistMetricsCache.ReadMstsText(conPath);
            if (string.IsNullOrWhiteSpace(text))
                return true;

            var m = Regex.Match(text, @"\bEngineData\s*\(\s*(?:""([^""]+)""|([^\s""()]+))\s+(?:""([^""]+)""|([^\s""()]+))", RegexOptions.IgnoreCase);
            if (!m.Success)
                return true;

            string name = (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Trim();
            string folder = (m.Groups[3].Success ? m.Groups[3].Value : m.Groups[4].Value).Trim();
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(folder))
                return true;

            string? root = IOPath.GetDirectoryName(IOPath.GetDirectoryName(IOPath.GetDirectoryName(conPath)));
            if (string.IsNullOrEmpty(root))
                return true;

            string engFile = name.EndsWith(".eng", StringComparison.OrdinalIgnoreCase) ? name : name + ".eng";
            string engPath = FileSystemCompat.ResolvePath(IOPath.Combine(root, "TRAINS", "TRAINSET", folder, engFile));
            if (!File.Exists(engPath))
            {
                missingDetail = $"{folder}/{engFile}";
                return false;
            }
            return true;
        }
        catch
        {
            return true;
        }
    }

    private void ApplyRouteFilter()
    {
        string q = _routeSearchInput?.Text?.Trim() ?? string.Empty;
        _filteredRoutes.Clear();
        foreach (var r in _routes)
        {
            if (_routeElectrifiedFilter == 1 && !r.IsElectrified) continue;
            if (_routeElectrifiedFilter == 2 && r.IsElectrified) continue;
            if (!string.IsNullOrEmpty(q) &&
                !r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !r.Description.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;
            _filteredRoutes.Add(r);
        }
        _routeCardsAdapter?.NotifyDataSetChanged();
    }

    private void ApplyConsistFilter(string? overrideQuery = null)
    {
        string q = (overrideQuery ?? _driveConsistSearch?.Text ?? _studioConsistSearch?.Text ?? string.Empty).Trim();

        _filteredConsists.Clear();
        foreach (var c in _consists)
        {
            if (string.IsNullOrEmpty(q) ||
                c.DisplayName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (IOPath.GetFileNameWithoutExtension(c.FilePath)?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                _filteredConsists.Add(c);
            }
        }

        if (_filteredConsists.Count == 0)
        {
            _selectedConsistIdx = -1;
        }
        else
        {
            int savedIdx = !string.IsNullOrEmpty(_lastConsistFile)
                ? _filteredConsists.FindIndex(c => string.Equals(c.FilePath, _lastConsistFile, StringComparison.OrdinalIgnoreCase))
                : -1;
            if (savedIdx >= 0)
            {
                _selectedConsistIdx = savedIdx;
            }
            else
            {
                int firstValid = 0;
                int probeLimit = Math.Min(_filteredConsists.Count, 10);
                for (int i = 0; i < probeLimit; i++)
                {
                    if (TryValidateConsistRollingStock(_filteredConsists[i].FilePath, out _))
                    {
                        firstValid = i;
                        break;
                    }
                }
                _selectedConsistIdx = firstValid;
            }
        }

        if (_driveConsistValue != null)
            _driveConsistValue.Text = (_selectedConsistIdx >= 0 && _selectedConsistIdx < _filteredConsists.Count)
                ? _filteredConsists[_selectedConsistIdx].DisplayName
                : (_consists.Count == 0 ? "(No consists found)" : $"(No match for '{q}')");

        RebuildQuickConsistChips();
        _studioConsistAdapter?.NotifyDataSetChanged();
        UpdateAllStatusDisplays();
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

        _selectedStockIdx = _filteredStock.Count > 0 ? 0 : -1;
        if (_builderStockValue != null)
        {
            _builderStockValue.Text = _selectedStockIdx >= 0
                ? $"{_filteredStock[_selectedStockIdx].DisplayName} ({_filteredStock[_selectedStockIdx].FolderName})"
                : (_allStock.Count == 0 ? "(No TRAINS/TRAINSET .eng/.wag found)" : "(No matching stock)");
        }
    }

    private void RefreshRoutePaths()
    {
        _paths.Clear();
        _activities.Clear();
        _timetableSets.Clear();
        _timetables.Clear();
        _timetableTrains.Clear();
        _ttWeatherFiles.Clear();

        if (_selectedRouteIdx >= 0 && _selectedRouteIdx < _routes.Count)
        {
            var route = _routes[_selectedRouteIdx];
            var routeDir = route.RouteDir;

            var pathsDir = FileSystemCompat.ResolvePath(IOPath.Combine(routeDir, "PATHS"));
            if (Directory.Exists(pathsDir))
            {
                foreach (var pat in Directory.EnumerateFiles(pathsDir, "*.pat", SearchOption.TopDirectoryOnly)
                                             .Concat(Directory.EnumerateFiles(pathsDir, "*.PAT", SearchOption.TopDirectoryOnly))
                                             .OrderBy(p => p))
                    _paths.Add(pat);
            }

            var actDir = FileSystemCompat.ResolvePath(IOPath.Combine(routeDir, "ACTIVITIES"));
            if (Directory.Exists(actDir))
            {
                foreach (var act in Directory.EnumerateFiles(actDir, "*.act", SearchOption.TopDirectoryOnly)
                                             .Concat(Directory.EnumerateFiles(actDir, "*.ACT", SearchOption.TopDirectoryOnly))
                                             .OrderBy(a => a))
                {
                    var text = ConsistMetricsCache.ReadMstsText(act);
                    var name = ConsistMetricsCache.ExtractMstsQuotedValue(text, "Name");
                    if (string.IsNullOrWhiteSpace(name))
                        name = IOPath.GetFileNameWithoutExtension(act) ?? act;
                    var brief = ConsistMetricsCache.ExtractMstsQuotedValue(text, "Briefing");
                    if (string.IsNullOrWhiteSpace(brief))
                        brief = ConsistMetricsCache.ExtractMstsQuotedValue(text, "Description");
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
                        catch (Exception ex) { Log.Warn(LogTag, $"Skipping timetable {ttFile}: {ex.Message}"); }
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

        _selectedPathIdx = _paths.Count > 0 ? 0 : -1;
        if (!string.IsNullOrEmpty(_lastPathFile))
        {
            int savedPath = _paths.FindIndex(p => string.Equals(p, _lastPathFile, StringComparison.OrdinalIgnoreCase));
            if (savedPath >= 0) _selectedPathIdx = savedPath;
        }

        if (_drivePathValue != null)
            _drivePathValue.Text = (_selectedPathIdx >= 0 && _selectedPathIdx < _paths.Count)
                ? (IOPath.GetFileNameWithoutExtension(_paths[_selectedPathIdx]) ?? "—")
                : "(No paths found)";

        _selectedActivityIdx = _activities.Count > 0 ? 0 : -1;
        _selectedTimetableSetIdx = _timetableSets.Count > 0 ? 0 : -1;
        _selectedTtWeatherFileIdx = 0;

        if (_ttWeatherFileValue != null)
            _ttWeatherFileValue.Text = "(Use Season & Weather below)";

        RebuildQuickPathChips();
        ApplyActivityFilter();
        UpdateActivityBriefing();
        RefreshTimetables();
    }

    private void ApplyActivityFilter()
    {
        string q = _activitySearchInput?.Text?.Trim() ?? string.Empty;
        _filteredActivities.Clear();
        foreach (var a in _activities)
        {
            if (string.IsNullOrEmpty(q) || a.Name.Contains(q, StringComparison.OrdinalIgnoreCase))
                _filteredActivities.Add(a);
        }
        RebuildActivityQuickList();
    }

    private void RebuildActivityQuickList()
    {
        if (_activityQuickList == null) return;
        _activityQuickList.RemoveAllViews();
        int cap = Math.Min(_filteredActivities.Count, 12);
        for (int i = 0; i < cap; i++)
        {
            var act = _filteredActivities[i];
            int origIdx = _activities.IndexOf(act);
            bool active = origIdx == _selectedActivityIdx;
            var btn = LauncherTheme.MakeChipButton(this, act.Name, active, LauncherTheme.AccentAmber, 48);
            btn.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(48)) { BottomMargin = Dp(6) };
            btn.Gravity = GravityFlags.Left | GravityFlags.CenterVertical;
            btn.Click += (_, _) => SelectActivityIndex(origIdx);
            _activityQuickList.AddView(btn);
        }
        if (_filteredActivities.Count > cap)
            LauncherTheme.MakeLabel(this, _activityQuickList, $"+ {_filteredActivities.Count - cap} more — tap Selected Activity above to search all.", LauncherTheme.TextMuted, 11.5f);
    }

    private void RebuildQuickPathChips()
    {
        if (_quickPathChipsRow == null) return;
        _quickPathChipsRow.RemoveAllViews();
        int cap = Math.Min(_paths.Count, 8);
        for (int i = 0; i < cap; i++)
        {
            int idx = i;
            string name = IOPath.GetFileNameWithoutExtension(_paths[i]) ?? "Path";
            var chip = LauncherTheme.MakeChipButton(this, name, _selectedPathIdx == idx, LauncherTheme.AccentCyan);
            chip.Click += (_, _) => SelectPathIndex(idx);
            _quickPathChipsRow.AddView(chip);
        }
    }

    private void RebuildQuickConsistChips()
    {
        if (_quickConsistChipsRow == null) return;
        _quickConsistChipsRow.RemoveAllViews();
        int cap = Math.Min(_filteredConsists.Count, 8);
        for (int i = 0; i < cap; i++)
        {
            int idx = i;
            var chip = LauncherTheme.MakeChipButton(this, _filteredConsists[i].DisplayName, _selectedConsistIdx == idx, LauncherTheme.AccentAmber);
            chip.Click += (_, _) => SelectConsistIndex(idx);
            _quickConsistChipsRow.AddView(chip);
        }
    }

    private void RefreshTimetables()
    {
        _timetables.Clear();
        if (_selectedTimetableSetIdx >= 0 && _selectedTimetableSetIdx < _timetableSets.Count)
            _timetables.AddRange(_timetableSets[_selectedTimetableSetIdx].Timetables);

        _selectedTimetableIdx = _timetables.Count > 0 ? 0 : -1;
        if (_ttSetValue != null)
            _ttSetValue.Text = (_selectedTimetableSetIdx >= 0 && _selectedTimetableSetIdx < _timetableSets.Count)
                ? _timetableSets[_selectedTimetableSetIdx].Description
                : "(No timetables found)";
        if (_ttSheetValue != null)
            _ttSheetValue.Text = (_selectedTimetableIdx >= 0 && _selectedTimetableIdx < _timetables.Count)
                ? (string.IsNullOrWhiteSpace(_timetables[_selectedTimetableIdx].Description) ? "Timetable" : _timetables[_selectedTimetableIdx].Description)
                : "(No timetable sheets)";

        RefreshTimetableTrains();
    }

    private void RefreshTimetableTrains()
    {
        _timetableTrains.Clear();
        if (_selectedTimetableIdx >= 0 && _selectedTimetableIdx < _timetables.Count)
        {
            var trains = new List<TimetableFileLite.TrainInformation>(_timetables[_selectedTimetableIdx].Trains);
            trains.Sort();
            _timetableTrains.AddRange(trains);
        }
        _selectedTimetableTrainIdx = _timetableTrains.Count > 0 ? 0 : -1;
        if (_ttTrainValue != null)
            _ttTrainValue.Text = (_selectedTimetableTrainIdx >= 0 && _selectedTimetableTrainIdx < _timetableTrains.Count)
                ? (string.IsNullOrWhiteSpace(_timetableTrains[_selectedTimetableTrainIdx].StartTime)
                    ? _timetableTrains[_selectedTimetableTrainIdx].Train
                    : $"{_timetableTrains[_selectedTimetableTrainIdx].Train} ({_timetableTrains[_selectedTimetableTrainIdx].StartTime})")
                : "(No trains found)";
        UpdateTimetableBriefing();
    }

    private void UpdateTimetableBriefing()
    {
        if (_ttBriefingView != null)
        {
            if (_selectedTimetableTrainIdx >= 0 && _selectedTimetableTrainIdx < _timetableTrains.Count)
            {
                var tr = _timetableTrains[_selectedTimetableTrainIdx];
                var info = tr.ToInfo();
                var cons = string.IsNullOrWhiteSpace(tr.LeadingConsist) ? tr.Consist : tr.LeadingConsist;
                var extra = string.IsNullOrWhiteSpace(cons) ? "" : $"\nConsist: {cons}";
                _ttBriefingView.Text = string.Join("\n", info) + extra;
            }
            else
            {
                _ttBriefingView.Text = "No .timetable_or files found in this route's ACTIVITIES/OPENRAILS folder.";
            }
        }
        UpdateAllStatusDisplays();
    }

    private void UpdateActivityBriefing()
    {
        if (_activityValue != null)
            _activityValue.Text = (_selectedActivityIdx >= 0 && _selectedActivityIdx < _activities.Count)
                ? _activities[_selectedActivityIdx].Name
                : "(No activities found)";
        if (_activityBriefingView != null)
        {
            if (_selectedActivityIdx >= 0 && _selectedActivityIdx < _activities.Count)
            {
                var brief = _activities[_selectedActivityIdx].Briefing;
                _activityBriefingView.Text = string.IsNullOrWhiteSpace(brief)
                    ? "No briefing text included in this activity."
                    : brief;
            }
            else
            {
                _activityBriefingView.Text = "No .act files found in this route's ACTIVITIES folder.";
            }
        }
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

        if (_saves.Count == 0) _selectedSaveIdx = -1;
        else if (_selectedSaveIdx < 0 || _selectedSaveIdx >= _saves.Count) _selectedSaveIdx = 0;

        if (_savesListContainer != null)
        {
            _savesListContainer.RemoveAllViews();
            if (_saves.Count == 0)
            {
                LauncherTheme.MakeLabel(this, _savesListContainer, "No saved games found yet — pause in-game (F2) to create a save.", LauncherTheme.TextMuted, 12.5f);
            }
            else
            {
                for (int i = 0; i < _saves.Count; i++)
                {
                    int cap = i;
                    var btn = LauncherTheme.MakeChipButton(this, _saves[i].Label, _selectedSaveIdx == cap, LauncherTheme.AccentGreen, 50);
                    btn.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, Dp(50)) { BottomMargin = Dp(6) };
                    btn.Gravity = GravityFlags.Left | GravityFlags.CenterVertical;
                    btn.Click += (_, _) => { _selectedSaveIdx = cap; ScanSaves(); UpdateAllStatusDisplays(); };
                    _savesListContainer.AddView(btn);
                }
            }
        }
    }

    private void DeleteSelectedSave()
    {
        if (_selectedSaveIdx < 0 || _selectedSaveIdx >= _saves.Count) return;
        try
        {
            var saveFile = _saves[_selectedSaveIdx].SaveFile;
            var stem = IOPath.Combine(IOPath.GetDirectoryName(saveFile) ?? "", IOPath.GetFileNameWithoutExtension(saveFile) ?? "");
            foreach (var ext in new[] { ".save", ".replay", ".txt", ".png", ".evaluation.txt" })
            {
                if (File.Exists(stem + ext)) File.Delete(stem + ext);
            }
        }
        catch { }
        ScanSaves();
        UpdateAllStatusDisplays();
    }

    // -----------------------------------------------------------------------
    // Top Status Bar, Hero Card & Live Async Consist Metrics
    // -----------------------------------------------------------------------

    private void UpdateAllStatusDisplays()
    {
        RouteEntry? route = (_selectedRouteIdx >= 0 && _selectedRouteIdx < _routes.Count) ? _routes[_selectedRouteIdx] : null;
        string routeName = route?.Name ?? "No Route Selected";

        if (_topRouteValue != null) _topRouteValue.Text = routeName;
        if (_driveRouteValue != null) _driveRouteValue.Text = routeName;
        if (_driveRouteDescView != null)
        {
            string desc = route?.Description ?? string.Empty;
            _driveRouteDescView.Text = desc;
            _driveRouteDescView.Visibility = string.IsNullOrWhiteSpace(desc) ? ViewStates.Gone : ViewStates.Visible;
        }
        if (_activitySection?.GetChildAt(0) is LinearLayout actCard && actCard.Tag is TextView actRouteTv)
            actRouteTv.Text = routeName;
        if (_timetableSection?.Tag is TextView ttRouteTv)
            ttRouteTv.Text = routeName;
        if (_heroPresetPill != null)
            _heroPresetPill.Text = _graphicsProfile;

        // Hero Thumbnail
        if (route != null)
        {
            var bmp = _metricsCache.GetOrLoadRouteThumbnail(route.RouteDir, route.GraphicFile, route.LoadingScreenFile);
            if (bmp != null && _heroThumbImg != null && _heroThumbMono != null)
            {
                _heroThumbImg.SetImageBitmap(bmp);
                _heroThumbImg.Visibility = ViewStates.Visible;
                _heroThumbMono.Visibility = ViewStates.Gone;
            }
            else if (_heroThumbImg != null && _heroThumbMono != null)
            {
                _heroThumbImg.Visibility = ViewStates.Gone;
                _heroThumbMono.Visibility = ViewStates.Visible;
                _heroThumbMono.Text = ConsistMetricsCache.GetRouteMonogram(route.Name);
                _heroThumbMono.Background = ConsistMetricsCache.CreateRouteBadgeDrawable(this, route.Name, route.IsElectrified);
            }
        }
        else if (_heroThumbImg != null && _heroThumbMono != null)
        {
            _heroThumbImg.Visibility = ViewStates.Gone;
            _heroThumbMono.Visibility = ViewStates.Visible;
            _heroThumbMono.Text = "OR";
        }

        // Hero Text by Drive Mode
        string pathName = (_selectedPathIdx >= 0 && _selectedPathIdx < _paths.Count) ? IOPath.GetFileNameWithoutExtension(_paths[_selectedPathIdx]) ?? "—" : "—";
        string timeStr = TimeLabels[Math.Clamp(_timeIdx, 0, TimeLabels.Length - 1)];
        string seasonStr = SeasonLabels[Math.Clamp(_seasonIdx, 0, SeasonLabels.Length - 1)];
        string weatherStr = WeatherLabels[Math.Clamp(_weatherIdx, 0, WeatherLabels.Length - 1)];

        string? activeConPath = null;
        string? activeConLabel = null;

        if (_driveMode == 1)
        {
            var act = (_selectedActivityIdx >= 0 && _selectedActivityIdx < _activities.Count) ? _activities[_selectedActivityIdx] : null;
            if (_heroKicker != null) _heroKicker.Text = "ACTIVITY (AI TRAFFIC & SCHEDULE)";
            if (_heroTitle != null) _heroTitle.Text = act?.Name ?? "No Activity Selected";
            if (_heroSubtitle != null) _heroSubtitle.Text = $"{routeName}  •  {_graphicsProfile}";
            if (_heroDesc != null)
            {
                _heroDesc.Text = route?.Description ?? string.Empty;
                _heroDesc.Visibility = string.IsNullOrWhiteSpace(_heroDesc.Text) ? ViewStates.Gone : ViewStates.Visible;
            }
            if (act != null)
            {
                activeConLabel = $"Activity: {act.Name}";
                RefreshActivityConsistMetricsAsync(act.ActFile);
                return;
            }
        }
        else if (_driveMode == 2)
        {
            var save = (_selectedSaveIdx >= 0 && _selectedSaveIdx < _saves.Count) ? _saves[_selectedSaveIdx] : null;
            if (_heroKicker != null) _heroKicker.Text = "RESUME SAVED SESSION";
            if (_heroTitle != null) _heroTitle.Text = save?.Label ?? "No Saved Games";
            if (_heroSubtitle != null) _heroSubtitle.Text = $"{_saves.Count} save(s) available  •  {_graphicsProfile}";
            if (_heroDesc != null) _heroDesc.Visibility = ViewStates.Gone;
            SetTopConsistMetrics(save?.Label ?? "Saved Session", "Restores saved train", "—");
            return;
        }
        else if (_driveMode == 4)
        {
            var tr = (_selectedTimetableTrainIdx >= 0 && _selectedTimetableTrainIdx < _timetableTrains.Count) ? _timetableTrains[_selectedTimetableTrainIdx] : null;
            if (_heroKicker != null) _heroKicker.Text = "TIMETABLE SERVICE";
            if (_heroTitle != null) _heroTitle.Text = tr != null ? $"{tr.Train} ({tr.StartTime})" : "No Timetable Service";
            string ttName = (_selectedTimetableIdx >= 0 && _selectedTimetableIdx < _timetables.Count) ? (_timetables[_selectedTimetableIdx].Description ?? "Timetable") : "—";
            string dayStr = DayLabels[Math.Clamp(_dayIdx, 0, DayLabels.Length - 1)];
            if (_heroSubtitle != null) _heroSubtitle.Text = $"{ttName} • {dayStr} • {seasonStr}/{weatherStr}";
            if (_heroDesc != null) _heroDesc.Visibility = ViewStates.Gone;
            string ttCon = tr != null ? (string.IsNullOrWhiteSpace(tr.LeadingConsist) ? tr.Consist : tr.LeadingConsist) : string.Empty;
            activeConLabel = string.IsNullOrWhiteSpace(ttCon) ? "Timetable Consist" : ttCon;
            if (!string.IsNullOrWhiteSpace(ttCon))
            {
                var foundCon = _consists.FirstOrDefault(c =>
                    string.Equals(IOPath.GetFileNameWithoutExtension(c.FilePath), IOPath.GetFileNameWithoutExtension(ttCon), StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(c.RawName, ttCon, StringComparison.OrdinalIgnoreCase));
                activeConPath = foundCon?.FilePath;
            }
        }
        else
        {
            var con = (_selectedConsistIdx >= 0 && _selectedConsistIdx < _filteredConsists.Count) ? _filteredConsists[_selectedConsistIdx] : null;
            if (_heroKicker != null) _heroKicker.Text = _driveMode == 3 ? "EXPLORE+ IN ACTIVITY (AI TRAFFIC)" : "EXPLORE ROUTE";
            if (_heroTitle != null) _heroTitle.Text = routeName;
            if (_heroSubtitle != null) _heroSubtitle.Text = $"Path: {pathName}  •  {timeStr}  •  {seasonStr}  •  {weatherStr}";
            if (_heroDesc != null)
            {
                _heroDesc.Text = route?.Description ?? string.Empty;
                _heroDesc.Visibility = string.IsNullOrWhiteSpace(_heroDesc.Text) ? ViewStates.Gone : ViewStates.Visible;
            }
            activeConPath = con?.FilePath;
            activeConLabel = con?.DisplayName;
        }

        if (!string.IsNullOrEmpty(activeConPath))
            RefreshConsistMetricsAsync(activeConPath, activeConLabel ?? "Consist");
        else
            SetTopConsistMetrics(activeConLabel ?? "No Consist Selected", "0 vehicles", "—");
    }

    private void SetTopConsistMetrics(string consistName, string vehiclesText, string specText)
    {
        if (_topConsistValue != null) _topConsistValue.Text = consistName;
        if (_topVehiclesValue != null) _topVehiclesValue.Text = vehiclesText;
        if (_topSpecValue != null) _topSpecValue.Text = specText;
        if (_driveConsistSpec != null)
            _driveConsistSpec.Text = $"{vehiclesText}  •  {specText}";
    }

    private void RefreshConsistMetricsAsync(string conPath, string fallbackName)
    {
        if (_metricsCache.TryGetCachedConsistSummary(conPath, out var cached))
        {
            SetTopConsistMetrics(cached.DisplayName, cached.FormatCounts(), cached.FormatLengthAndMass());
            return;
        }

        SetTopConsistMetrics(fallbackName, "Calculating...", "...");
        _metricsCts?.Cancel();
        var cts = new CancellationTokenSource();
        _metricsCts = cts;
        var roots = AndroidStorageHelper.GetSavedContentFolders(this);

        _ = Task.Run(() =>
        {
            if (cts.Token.IsCancellationRequested) return;
            var sum = _metricsCache.GetOrComputeConsistSummary(conPath, roots, fallbackName);
            if (cts.Token.IsCancellationRequested || IsFinishing || IsDestroyed) return;
            RunOnUiThread(() =>
            {
                if (cts.Token.IsCancellationRequested || IsFinishing || IsDestroyed) return;
                SetTopConsistMetrics(sum.DisplayName, sum.FormatCounts(), sum.FormatLengthAndMass());
                _studioConsistAdapter?.NotifyDataSetChanged();
            });
        }, cts.Token);
    }

    private void RefreshActivityConsistMetricsAsync(string actPath)
    {
        SetTopConsistMetrics("Resolving activity consist...", "Checking .srv", "...");
        _metricsCts?.Cancel();
        var cts = new CancellationTokenSource();
        _metricsCts = cts;
        var roots = AndroidStorageHelper.GetSavedContentFolders(this);

        _ = Task.Run(() =>
        {
            if (cts.Token.IsCancellationRequested) return;
            string? conPath = _metricsCache.TryResolveActivityPlayerConsistPath(actPath, roots);
            ConsistSummary? sum = !string.IsNullOrEmpty(conPath)
                ? _metricsCache.GetOrComputeConsistSummary(conPath, roots)
                : null;
            if (cts.Token.IsCancellationRequested || IsFinishing || IsDestroyed) return;
            RunOnUiThread(() =>
            {
                if (cts.Token.IsCancellationRequested || IsFinishing || IsDestroyed) return;
                if (sum.HasValue)
                    SetTopConsistMetrics(sum.Value.DisplayName, sum.Value.FormatCounts(), sum.Value.FormatLengthAndMass());
                else
                    SetTopConsistMetrics("Activity Controlled", "Service consist", "—");
            });
        }, cts.Token);
    }

    // -----------------------------------------------------------------------
    // Consist Studio Helpers & Virtualized Adapters
    // -----------------------------------------------------------------------

    private static string GetBuilderWagonPath(BuilderCarItem car) => IOPath.Combine(
        car.RootDir, "TRAINS", "TRAINSET", car.FolderName, car.BaseName + (car.IsEngine ? ".eng" : ".wag"));

    private void AddSelectedStockToBuilder(bool atFront, bool flip, int count)
    {
        if (_selectedStockIdx < 0 || _selectedStockIdx >= _filteredStock.Count) return;
        var st = _filteredStock[_selectedStockIdx];
        BuilderCarItem? lastAdded = null;
        for (int i = 0; i < count; i++)
        {
            var item = new BuilderCarItem
            {
                DisplayName = st.DisplayName,
                BaseName = st.BaseName,
                FolderName = st.FolderName,
                RootDir = st.RootDir,
                IsEngine = st.IsEngine,
                Flip = flip
            };
            if (atFront)
                _builderCars.Insert(0, item);
            else
                _builderCars.Add(item);
            lastAdded = item;
        }
        if (lastAdded != null)
            _selectedBuilderCarId = lastAdded.PreviewId;
        RefreshBuilderListUi();
    }

    private void PreviewSelectedStockItem()
    {
        if (_builderPreview == null || _selectedTab != 1 || !_previewAttached) return;
        if (_selectedStockIdx < 0 || _selectedStockIdx >= _filteredStock.Count) return;
        var st = _filteredStock[_selectedStockIdx];
        string path = IOPath.Combine(st.RootDir, "TRAINS", "TRAINSET", st.FolderName, st.BaseName + (st.IsEngine ? ".eng" : ".wag"));
        _builderPreview.SetSingleCar(new ConsistPreviewCar(
            $"stock:{st.FolderName}/{st.BaseName}", path, _builderAddFlipped, st.DisplayName));
    }

    private void RefreshBuilderListUi()
    {
        var p = MpvThemeEngine.Current;
        SyncBuilderPreview();
        var summary = _metricsCache.ComputeBuilderSummary(
            _builderCars.Select(c => (GetBuilderWagonPath(c), c.IsEngine)));

        if (_builderSummaryView != null)
        {
            _builderSummaryView.Text = _builderCars.Count == 0
                ? "0 Locos • 0 Wagons"
                : $"{summary.FormatCounts()}  ·  {summary.FormatLengthAndMass()}";
        }

        if (_builderItemsContainer == null) return;
        _builderItemsContainer.RemoveAllViews();
        if (_builderCars.Count == 0)
        {
            var emptyTv = MpvComponents.MakeText(
                this,
                "Consist is empty — pick a vehicle above and tap Add Front or Add Back.",
                12f,
                p.OnSurfaceVariant,
                MpvThemeEngine.BodyRegular);
            emptyTv.SetPadding(Dp(4), Dp(6), Dp(4), Dp(6));
            _builderItemsContainer.AddView(emptyTv);
            return;
        }

        Color locoColor = Color.ParseColor("#FBBF24");
        Color revBg = MpvThemeEngine.WithAlpha(Color.ParseColor("#F59E0B"), 0.2f);
        Color revFg = Color.ParseColor("#FCD34D");

        for (int i = 0; i < _builderCars.Count; i++)
        {
            var car = _builderCars[i];
            string id = car.PreviewId;
            int pos = i;
            bool selected = id == _selectedBuilderCarId;

            var bg = MpvShapes.ConnectedCard(
                this,
                pos,
                _builderCars.Count,
                fill: selected ? MpvThemeEngine.WithAlpha(p.PrimaryContainer, 0.72f) : p.SurfaceContainerHigh,
                stroke: selected ? p.Primary : MpvThemeEngine.WithAlpha(p.OutlineVariant, 0.25f),
                withRipple: true);

            var row = new LinearLayout(this)
            {
                Orientation = Orientation.Horizontal,
                Clickable = true,
                Focusable = true,
                Background = bg
            };
            row.SetGravity(GravityFlags.CenterVertical);
            row.SetMinimumHeight(Dp(48));
            row.SetPadding(Dp(10), Dp(6), Dp(6), Dp(6));
            row.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
            {
                BottomMargin = pos == _builderCars.Count - 1 ? 0 : Dp(3)
            };
            MpvMotion.AttachPressFeedback(row, 0.98f, haptics: true);
            row.Click += (_, _) => SelectBuilderCar(id);

            // Position / End Badge
            string posLabel = pos == 0
                ? "#1 F"
                : (pos == _builderCars.Count - 1 ? $"#{pos + 1} B" : $"#{pos + 1}");
            var posBadge = MpvComponents.MakeBadgePill(
                this,
                posLabel,
                car.IsEngine ? MpvThemeEngine.WithAlpha(locoColor, 0.22f) : MpvThemeEngine.WithAlpha(p.Secondary, 0.18f),
                car.IsEngine ? locoColor : p.Secondary);
            if (posBadge.LayoutParameters is LinearLayout.LayoutParams pblp) pblp.RightMargin = Dp(8);
            else posBadge.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { RightMargin = Dp(8) };
            row.AddView(posBadge);

            // Vehicle Name + optional REV tag
            var nameCol = new LinearLayout(this) { Orientation = Orientation.Vertical };
            nameCol.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = Dp(4) };

            var nameTv = MpvComponents.MakeText(
                this,
                car.DisplayName,
                12.5f,
                selected ? p.OnPrimaryContainer : (car.IsEngine ? locoColor : p.OnSurface),
                car.IsEngine ? MpvThemeEngine.BodyBold : MpvThemeEngine.BodyMedium);
            nameTv.SetSingleLine(true);
            nameTv.Ellipsize = TextUtils.TruncateAt.End;
            nameCol.AddView(nameTv);

            var metaRow = new LinearLayout(this) { Orientation = Orientation.Horizontal };
            metaRow.SetGravity(GravityFlags.CenterVertical);
            var typeTv = MpvComponents.MakeText(
                this,
                car.IsEngine ? "LOCO" : "COACH",
                9.5f,
                p.OnSurfaceVariant,
                MpvThemeEngine.BodyBold);
            metaRow.AddView(typeTv);
            if (car.Flip)
            {
                var revBadge = MpvComponents.MakeBadgePill(this, "⇄ REV", revBg, revFg);
                revBadge.SetPadding(Dp(6), Dp(1), Dp(6), Dp(1));
                revBadge.TextSize = 9f;
                revBadge.LayoutParameters = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { LeftMargin = Dp(6) };
                metaRow.AddView(revBadge);
            }
            nameCol.AddView(metaRow);
            row.AddView(nameCol);

            // Compact Row Action Icon Buttons (Flip, Up, Down, Delete)
            View MakeRowAction(int iconRes, Color tint, Action onClick, bool last = false)
            {
                var box = new FrameLayout(this)
                {
                    Clickable = true,
                    Focusable = true,
                    Background = MpvShapes.WithRipple(
                        MpvShapes.Rounded(this, MpvThemeEngine.WithAlpha(tint, 0.14f), 10f),
                        MpvThemeEngine.WithAlpha(tint, 0.28f)),
                    LayoutParameters = new LinearLayout.LayoutParams(Dp(34), Dp(34)) { RightMargin = last ? 0 : Dp(4) }
                };
                var iv = MpvComponents.MakeIcon(this, iconRes, 17, tint);
                iv.LayoutParameters = new FrameLayout.LayoutParams(Dp(17), Dp(17), GravityFlags.Center);
                box.AddView(iv);
                MpvMotion.AttachPressFeedback(box, 0.90f, haptics: true);
                box.Click += (_, _) => onClick();
                return box;
            }

            row.AddView(MakeRowAction(Resource.Drawable.ic_mpvrx_swap, car.Flip ? locoColor : p.OnSurfaceVariant, () => FlipBuilderCar(id)));
            if (pos > 0)
                row.AddView(MakeRowAction(Resource.Drawable.ic_mpvrx_arrow_up, p.Primary, () => MoveBuilderCar(id, -1)));
            if (pos < _builderCars.Count - 1)
                row.AddView(MakeRowAction(Resource.Drawable.ic_mpvrx_arrow_down, p.Primary, () => MoveBuilderCar(id, 1)));
            row.AddView(MakeRowAction(Resource.Drawable.ic_mpvrx_close, p.Error, () => DeleteBuilderCar(id), last: true));

            _builderItemsContainer.AddView(row);
        }
    }

    private void SyncBuilderPreview()
    {
        if (_selectedBuilderCarId == null || !_builderCars.Any(c => c.PreviewId == _selectedBuilderCarId))
            _selectedBuilderCarId = _builderCars.FirstOrDefault()?.PreviewId;
        if (_builderPreview == null || _selectedTab != 1 || !_previewAttached) return;

        var selectedCar = _builderCars.FirstOrDefault(c => c.PreviewId == _selectedBuilderCarId);
        if (selectedCar != null)
        {
            _builderPreview.SetSingleCar(new ConsistPreviewCar(
                selectedCar.PreviewId, GetBuilderWagonPath(selectedCar), selectedCar.Flip, selectedCar.DisplayName));
        }
        else if (_selectedStockIdx >= 0 && _selectedStockIdx < _filteredStock.Count)
        {
            PreviewSelectedStockItem();
        }
        else
        {
            _builderPreview.SetSingleCar(null);
        }
    }

    private void SelectBuilderCar(string id)
    {
        if (!_builderCars.Any(c => c.PreviewId == id)) return;
        _selectedBuilderCarId = id;
        RefreshBuilderListUi();
    }

    private void FlipBuilderCar(string id)
    {
        var car = _builderCars.FirstOrDefault(c => c.PreviewId == id);
        if (car == null)
        {
            if (id.StartsWith("stock:", StringComparison.Ordinal))
            {
                _builderAddFlipped = !_builderAddFlipped;
                PreviewSelectedStockItem();
            }
            return;
        }
        _selectedBuilderCarId = id;
        car.Flip = !car.Flip;
        RefreshBuilderListUi();
    }

    private void MoveBuilderCar(string id, int delta)
    {
        int pos = _builderCars.FindIndex(c => c.PreviewId == id);
        int next = pos + delta;
        if (pos < 0 || next < 0 || next >= _builderCars.Count) return;
        (_builderCars[next], _builderCars[pos]) = (_builderCars[pos], _builderCars[next]);
        RefreshBuilderListUi();
    }

    private void DeleteBuilderCar(string id)
    {
        int pos = _builderCars.FindIndex(c => c.PreviewId == id);
        if (pos < 0) return;
        _builderCars.RemoveAt(pos);
        RefreshBuilderListUi();
    }

    private void LoadSelectedConsistIntoBuilder()
    {
        if (_selectedConsistIdx < 0 || _selectedConsistIdx >= _filteredConsists.Count)
        {
            SetStatusBanner("Select an existing consist first.", LauncherTheme.AccentAmber);
            return;
        }
        try
        {
            var entry = _filteredConsists[_selectedConsistIdx];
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
                        IsEngine = w.IsEngine,
                        Flip = w.Flip
                    });
                }
            }
            RefreshBuilderListUi();
            SetStatusBanner($"Loaded '{IOPath.GetFileName(entry.FilePath)}' into Consist Studio.", LauncherTheme.AccentGreen);
        }
        catch (Exception ex)
        {
            SetStatusBanner($"Could not load consist: {ex.Message}", LauncherTheme.AccentRed);
        }
    }

    private static string QuoteMstsToken(string token) =>
        string.IsNullOrEmpty(token) || token.Contains(' ') || token.Contains('\t') ? $"\"{token}\"" : token;

    private void SaveCustomConsist()
    {
        if (_builderCars.Count == 0 || !_builderCars.Any(c => c.IsEngine))
        {
            SetStatusBanner("Add at least one Locomotive (.eng) before saving a consist.", LauncherTheme.AccentAmber);
            return;
        }

        string name = (_builderNameInput?.Text ?? "Custom Consist").Trim();
        if (string.IsNullOrEmpty(name)) name = "Custom Consist";

        var invalid = IOPath.GetInvalidFileNameChars();
        string safeFile = new string(name.Select(ch => Array.IndexOf(invalid, ch) >= 0 ? '_' : ch).ToArray()).Trim();
        if (string.IsNullOrEmpty(safeFile)) safeFile = "Custom_Consist";

        try
        {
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

            // Update _consists in place instead of rescanning every route/eng/wag on disk.
            int locos = 0;
            for (int i = 0; i < _builderCars.Count; i++)
                if (_builderCars[i].IsEngine) locos++;
            int wagons = _builderCars.Count - locos;
            string dispName = $"{name} ({locos}L+{wagons}W)";
            int existingIdx = _consists.FindIndex(c => string.Equals(c.FilePath, outPath, StringComparison.OrdinalIgnoreCase));
            var entry = new ConsistEntry(dispName, outPath, name);
            if (existingIdx >= 0)
                _consists[existingIdx] = entry;
            else
            {
                _consists.Add(entry);
                _consists.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.FilePath, b.FilePath));
            }

            _lastConsistFile = outPath;
            SavePrefs();

            _syncingConsistSearch = true;
            try
            {
                if (_driveConsistSearch != null && !string.IsNullOrEmpty(_driveConsistSearch.Text))
                    _driveConsistSearch.Text = string.Empty;
                if (_studioConsistSearch != null && !string.IsNullOrEmpty(_studioConsistSearch.Text))
                    _studioConsistSearch.Text = string.Empty;
            }
            finally
            {
                _syncingConsistSearch = false;
            }

            if (_routeCountBadge != null)
                _routeCountBadge.Text = $"{_routes.Count} routes • {_consists.Count} consists";

            ApplyConsistFilter(overrideQuery: string.Empty);
            SetStatusBanner($"Saved '{safeFile}.con' and set it active!", LauncherTheme.AccentGreen);
            SelectTab(0);
        }
        catch (Exception ex)
        {
            Log.Error(LogTag, $"SaveCustomConsist failed: {ex}");
            try
            {
                Directory.CreateDirectory("/storage/emulated/0/OpenRails");
                File.WriteAllText("/storage/emulated/0/OpenRails/launcher_crash.log", $"{DateTime.Now:O}\nSaveCustomConsist:\n{ex}\n");
            }
            catch { }
            SetStatusBanner($"Could not save consist: {ex.Message}", LauncherTheme.AccentRed);
        }
    }

    private sealed class StudioConsistAdapter : BaseAdapter<ConsistEntry>
    {
        private readonly LauncherActivity _act;
        public StudioConsistAdapter(LauncherActivity act) => _act = act;
        public override int Count => _act._filteredConsists.Count;
        public override ConsistEntry this[int position] => _act._filteredConsists[position];
        public override long GetItemId(int position) => position;

        public override View GetView(int position, View? convertView, ViewGroup? parent)
        {
            var item = _act._filteredConsists[position];
            bool selected = position == _act._selectedConsistIdx;

            LinearLayout row;
            TextView titleTv;
            TextView subTv;

            if (convertView is LinearLayout ex && ex.ChildCount >= 2 &&
                ex.GetChildAt(0) is TextView t && ex.GetChildAt(1) is TextView s)
            {
                row = ex;
                titleTv = t;
                subTv = s;
            }
            else
            {
                row = new LinearLayout(_act) { Orientation = Orientation.Vertical };
                row.SetMinimumHeight(LauncherTheme.Dp(_act, 52));
                row.SetGravity(GravityFlags.CenterVertical);
                row.SetPadding(LauncherTheme.Dp(_act, 12), LauncherTheme.Dp(_act, 8), LauncherTheme.Dp(_act, 12), LauncherTheme.Dp(_act, 8));

                titleTv = new TextView(_act) { TextSize = 13.5f };
                titleTv.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
                titleTv.SetSingleLine(true);
                titleTv.Ellipsize = TextUtils.TruncateAt.End;
                row.AddView(titleTv);

                subTv = new TextView(_act) { TextSize = 11.5f };
                subTv.SetSingleLine(true);
                subTv.Ellipsize = TextUtils.TruncateAt.End;
                row.AddView(subTv);
            }

            row.Background = LauncherTheme.MakeRoundedBg(
                _act,
                selected ? LauncherTheme.BgSelected : LauncherTheme.BgControl,
                selected ? LauncherTheme.AccentAmber : LauncherTheme.BorderSubtle,
                12,
                selected ? 2 : 1);

            titleTv.Text = (selected ? "●  " : "") + item.DisplayName;
            titleTv.SetTextColor(Color.ParseColor(selected ? LauncherTheme.AccentAmberSoft : LauncherTheme.TextPrimary));

            if (_act._metricsCache.TryGetCachedConsistSummary(item.FilePath, out var sum))
                subTv.Text = $"{sum.FormatCounts()}  •  {sum.FormatLengthAndMass()}";
            else
                subTv.Text = IOPath.GetFileName(item.FilePath) ?? "Consist file";
            subTv.SetTextColor(Color.ParseColor(LauncherTheme.TextMuted));
            return row;
        }
    }

    private sealed class RouteCardsAdapter : BaseAdapter<RouteEntry>
    {
        private readonly LauncherActivity _act;
        public RouteCardsAdapter(LauncherActivity act) => _act = act;
        public override int Count => _act._filteredRoutes.Count;
        public override RouteEntry this[int position] => _act._filteredRoutes[position];
        public override long GetItemId(int position) => position;

        public override View GetView(int position, View? convertView, ViewGroup? parent)
        {
            var route = _act._filteredRoutes[position];
            int origIdx = _act._routes.IndexOf(route);
            bool selected = origIdx == _act._selectedRouteIdx;

            LinearLayout card;
            ImageView imgView;
            TextView monoView;
            TextView nameView;
            TextView metaView;
            TextView descView;
            Button goBtn;

            if (convertView is LinearLayout ex && ex.Tag is RouteViewHolder h)
            {
                card = ex;
                imgView = h.Img;
                monoView = h.Mono;
                nameView = h.Name;
                metaView = h.Meta;
                descView = h.Desc;
                goBtn = h.GoBtn;
            }
            else
            {
                card = new LinearLayout(_act) { Orientation = Orientation.Horizontal };
                card.SetGravity(GravityFlags.CenterVertical);
                card.SetMinimumHeight(LauncherTheme.Dp(_act, 88));
                card.SetPadding(LauncherTheme.Dp(_act, 14), LauncherTheme.Dp(_act, 12), LauncherTheme.Dp(_act, 14), LauncherTheme.Dp(_act, 12));

                var thumbFrame = new FrameLayout(_act)
                {
                    LayoutParameters = new LinearLayout.LayoutParams(LauncherTheme.Dp(_act, 92), LauncherTheme.Dp(_act, 66))
                    { RightMargin = LauncherTheme.Dp(_act, 14) }
                };
                monoView = new TextView(_act)
                {
                    TextSize = 19f,
                    Gravity = GravityFlags.Center,
                    LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
                };
                monoView.SetTextColor(Color.ParseColor(LauncherTheme.TextPrimary));
                monoView.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
                thumbFrame.AddView(monoView);

                imgView = new ImageView(_act)
                {
                    LayoutParameters = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent)
                };
                imgView.SetScaleType(ImageView.ScaleType.CenterCrop);
                thumbFrame.AddView(imgView);
                card.AddView(thumbFrame);

                var center = new LinearLayout(_act) { Orientation = Orientation.Vertical };
                center.LayoutParameters = new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WrapContent, 1f) { RightMargin = LauncherTheme.Dp(_act, 12) };

                nameView = new TextView(_act) { TextSize = 15.5f };
                nameView.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
                nameView.SetSingleLine(true);
                nameView.Ellipsize = TextUtils.TruncateAt.End;
                center.AddView(nameView);

                metaView = new TextView(_act) { TextSize = 12f };
                metaView.SetTypeface(Typeface.SansSerif, TypefaceStyle.Bold);
                metaView.SetPadding(0, LauncherTheme.Dp(_act, 2), 0, LauncherTheme.Dp(_act, 2));
                center.AddView(metaView);

                descView = new TextView(_act) { TextSize = 12f };
                descView.SetMaxLines(2);
                descView.Ellipsize = TextUtils.TruncateAt.End;
                center.AddView(descView);
                card.AddView(center);

                goBtn = LauncherTheme.MakeChipButton(_act, "Select", false, LauncherTheme.AccentCyan, 48, 108);
                ((LinearLayout.LayoutParams)goBtn.LayoutParameters!).RightMargin = 0;
                goBtn.Focusable = false;
                card.AddView(goBtn);

                card.Tag = new RouteViewHolder(imgView, monoView, nameView, metaView, descView, goBtn);
            }

            card.Background = LauncherTheme.MakeRoundedBg(
                _act,
                selected ? LauncherTheme.BgSelected : LauncherTheme.BgCard,
                selected ? LauncherTheme.AccentCyan : LauncherTheme.BorderSubtle,
                16,
                selected ? 2 : 1);

            var bmp = _act._metricsCache.GetOrLoadRouteThumbnail(route.RouteDir, route.GraphicFile, route.LoadingScreenFile);
            if (bmp != null)
            {
                imgView.SetImageBitmap(bmp);
                imgView.Visibility = ViewStates.Visible;
                monoView.Visibility = ViewStates.Gone;
            }
            else
            {
                imgView.Visibility = ViewStates.Gone;
                monoView.Visibility = ViewStates.Visible;
                monoView.Text = ConsistMetricsCache.GetRouteMonogram(route.Name);
                monoView.Background = ConsistMetricsCache.CreateRouteBadgeDrawable(_act, route.Name, route.IsElectrified);
            }

            nameView.Text = route.Name;
            nameView.SetTextColor(Color.ParseColor(LauncherTheme.TextPrimary));
            metaView.Text = $"{(route.IsElectrified ? "Electrified (OHE)" : "Diesel / Non-AC")}  •  {route.PathCount} paths  •  {route.ActivityCount} activities";
            metaView.SetTextColor(Color.ParseColor(route.IsElectrified ? LauncherTheme.AccentCyan : LauncherTheme.AccentAmberSoft));
            descView.Text = string.IsNullOrWhiteSpace(route.Description) ? IOPath.GetFileName(route.RouteDir) : route.Description;
            descView.SetTextColor(Color.ParseColor(LauncherTheme.TextMuted));

            goBtn.Text = selected ? "Active ✓" : "Select ›";
            LauncherTheme.StyleChipButton(_act, goBtn, selected, LauncherTheme.AccentGreen, filledActive: selected);
            goBtn.Tag = new Java.Lang.Integer(origIdx);
            goBtn.Click -= _act.OnRouteCardSelectClick;
            goBtn.Click += _act.OnRouteCardSelectClick;

            return card;
        }

        private sealed class RouteViewHolder : Java.Lang.Object
        {
            public ImageView Img { get; }
            public TextView Mono { get; }
            public TextView Name { get; }
            public TextView Meta { get; }
            public TextView Desc { get; }
            public Button GoBtn { get; }

            public RouteViewHolder(ImageView img, TextView mono, TextView name, TextView meta, TextView desc, Button goBtn)
            {
                Img = img; Mono = mono; Name = name; Meta = meta; Desc = desc; GoBtn = goBtn;
            }
        }
    }

    private void OnRouteCardSelectClick(object? sender, EventArgs e)
    {
        if (sender is Button btn && btn.Tag is Java.Lang.Integer jIdx)
        {
            int origIdx = jIdx.IntValue();
            if (origIdx >= 0 && origIdx < _routes.Count)
            {
                SelectRouteIndex(origIdx);
                SelectTab(0);
            }
        }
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

    private int Dp(int dp) => LauncherTheme.Dp(this, dp);

    // -----------------------------------------------------------------------
    // Launch Hooks (1:1 identical Intent extras consumed by MainActivity.cs)
    // -----------------------------------------------------------------------

    private void LaunchBlankTest()
    {
        var intent = new Intent(this, typeof(MainActivity));
        intent.PutExtra("mode", "phase1");
        _ = StartRouteActivityAsync(intent);
    }

    private void LaunchOpenRails()
    {
        if (!AndroidStorageHelper.HasAllFilesAccess())
        {
            ShowStoragePrompt(force: true);
            ShowToast("Grant All Files Access to continue launching.");
            return;
        }

        var intent = new Intent(this, typeof(MainActivity));
        intent.PutExtra("mode", "runactivity");

        if (_driveMode == 1)
        {
            if (_selectedActivityIdx < 0 || _selectedActivityIdx >= _activities.Count)
            {
                SetStatusBanner("Select a valid activity (.act) or switch back to Explore mode.", LauncherTheme.AccentAmber);
                ShowToast("Select a valid activity (.act) or switch back to Explore mode.");
                return;
            }
            intent.PutExtra("launchAction", "activity");
            intent.PutExtra("activityPath", _activities[_selectedActivityIdx].ActFile);
        }
        else if (_driveMode == 4)
        {
            if (_selectedTimetableSetIdx < 0 || _selectedTimetableSetIdx >= _timetableSets.Count ||
                _selectedTimetableIdx < 0 || _selectedTimetableIdx >= _timetables.Count ||
                _selectedTimetableTrainIdx < 0 || _selectedTimetableTrainIdx >= _timetableTrains.Count)
            {
                SetStatusBanner("No timetable train selected. Pick a route with ACTIVITIES/OPENRAILS/*.timetable_or or switch mode.", LauncherTheme.AccentAmber);
                ShowToast("No timetable train selected.");
                return;
            }
            int wfIdx = _selectedTtWeatherFileIdx - 1;
            string weatherFile = (wfIdx >= 0 && wfIdx < _ttWeatherFiles.Count) ? _ttWeatherFiles[wfIdx] : string.Empty;
            string ttDesc = _timetables[_selectedTimetableIdx].Description ?? string.Empty;
            string trainName = _timetableTrains[_selectedTimetableTrainIdx].Train ?? string.Empty;

            intent.PutExtra("launchAction", "timetable");
            intent.PutExtra("timetableFile", _timetableSets[_selectedTimetableSetIdx].FilePath);
            intent.PutExtra("timetableTrain", $"{ttDesc}:{trainName}");
            intent.PutExtra("day", Math.Clamp(_dayIdx, 0, DayLabels.Length - 1).ToString());
            intent.PutExtra("season", Math.Clamp(_seasonIdx, 0, SeasonLabels.Length - 1).ToString());
            intent.PutExtra("weather", Math.Clamp(_weatherIdx, 0, WeatherLabels.Length - 1).ToString());
            intent.PutExtra("weatherFile", weatherFile);
        }
        else if (_driveMode == 2)
        {
            if (_selectedSaveIdx < 0 || _selectedSaveIdx >= _saves.Count)
            {
                SetStatusBanner("No saved game found yet. Tap SYS -> SAVE F2 while driving first.", LauncherTheme.AccentAmber);
                ShowToast("No saved game found yet.");
                return;
            }
            intent.PutExtra("launchAction", "resume");
            intent.PutExtra("savePath", _saves[_selectedSaveIdx].SaveFile);
        }
        else
        {
            if (_selectedRouteIdx < 0 || _selectedRouteIdx >= _routes.Count ||
                _selectedPathIdx < 0 || _selectedPathIdx >= _paths.Count ||
                _selectedConsistIdx < 0 || _selectedConsistIdx >= _filteredConsists.Count)
            {
                SetStatusBanner("Select a valid content folder in Routes › Folders & Tools with ROUTES, PATHS & CONSISTS.", LauncherTheme.AccentAmber);
                ShowToast("Select a route, path, and consist before driving.");
                OpenStorageToolsSheet();
                return;
            }

            string selectedConsistPath = _filteredConsists[_selectedConsistIdx].FilePath;
            if (!TryValidateConsistRollingStock(selectedConsistPath, out var missingLoco))
            {
                string conName = IOPath.GetFileName(selectedConsistPath) ?? selectedConsistPath;
                string msg = $"Consist '{conName}' is missing locomotive '{missingLoco}' in TRAINS/TRAINSET/. Pick another consist or install the missing trainset.";
                SetStatusBanner(msg, LauncherTheme.AccentRed);
                ShowToast($"Missing loco: {missingLoco}. Pick another consist.");
                return;
            }

            intent.PutExtra("launchAction", _driveMode == 3 ? "exploreactivity" : "explorer");
            intent.PutExtra("path", _paths[_selectedPathIdx]);
            intent.PutExtra("consist", _filteredConsists[_selectedConsistIdx].FilePath);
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
        intent.PutExtra("mipBias", _mipBias);
        intent.PutExtra("modelInstancing", _modelInstancing);
        intent.PutExtra("performanceTuner", _performanceTuner);
        intent.PutExtra("performanceTarget", _performanceTarget);
        intent.PutExtra("lodBias", _lodBias);
        intent.PutExtra("cullTrainDetails", _cullTrainDetails);
        intent.PutExtra("textureMode", _textureMode);
        intent.PutExtra("maxTextureSize", _maxTextureSize);
        intent.PutExtra("textureBudgetMb", _textureBudgetMb);
        intent.PutExtra("forestDensity", _forestDensity);
        intent.PutExtra("shadowMapCount", _shadowMapCount);
        intent.PutExtra("shadowMapDistance", _shadowMapDistance);
        intent.PutExtra("particleLimit", _particleLimit);
        intent.PutExtra("aggressiveTrainCulling", _aggressiveTrainCulling);
        intent.PutExtra("trainCullDistance", _trainCullDistance);
        intent.PutExtra("disableWaterReflections", _disableWaterReflections);
        intent.PutExtra("simplifyShaderVariants", _simplifyShaderVariants);
        intent.PutExtra("maxTrackLODs", _maxTrackLODs);
        intent.PutExtra("tightTrackCulling", _tightTrackCulling);
        intent.PutExtra("lock60Hz", _lock60Hz);
        intent.PutExtra("showTelemetry", _showTelemetry);
        _ = StartRouteActivityAsync(intent);
    }
}
