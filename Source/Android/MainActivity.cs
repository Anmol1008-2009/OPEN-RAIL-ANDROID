using System;
using System.Collections.Generic;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Util;
using Android.Views;
using Microsoft.Xna.Framework;
using Orts.Viewer3D.Processes;
using ORTS.Settings;

namespace Orts.Android;

[Activity(
    Name = "org.openrails.android.MainActivity",
    Label = "@string/app_name",
    MainLauncher = false,
    AlwaysRetainTaskState = false,
    LaunchMode = LaunchMode.Multiple,
    ScreenOrientation = ScreenOrientation.SensorLandscape,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.ScreenSize | ConfigChanges.UiMode
)]
public class MainActivity : AndroidGameActivity
{
    public static event Action<string>? ContentFolderPicked;
    public static event Action<bool>? AllFilesAccessResult;

    private Microsoft.Xna.Framework.Game? _game;
    private View? _view;

    protected override void OnCreate(Bundle? bundle)
    {
        base.OnCreate(bundle);

        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);
        RedirectConsoleToLogcat();
        AndroidContentExtractor.EnsureContentExtracted(this);

        string mode = Intent?.GetStringExtra("mode") ?? "phase1";
        try
        {
            if (mode == "runactivity")
            {
                string path = Intent?.GetStringExtra("path") ?? string.Empty;
                string consist = Intent?.GetStringExtra("consist") ?? string.Empty;
                int viewingDistance = Intent?.GetIntExtra("viewingDistance", 2000) ?? 2000;
                bool shadows = Intent?.GetBooleanExtra("shadows", false) ?? false;

                var args = new[]
                {
                    "-start",
                    "-explorer",
                    path,
                    consist,
                    "12:00",
                    "1", // Summer
                    "0"  // Clear
                };

                var settings = new UserSettings(Array.Empty<string>())
                {
                    ViewingDistance = viewingDistance,
                    DynamicShadows = shadows,
                    FullScreen = true
                };

                var orGame = new Orts.Viewer3D.Processes.Game(settings);
                orGame.AndroidGameExiting += () => RunOnUiThread(() => Finish());
                orGame.PushState(new GameStateRunActivity(args));
                _game = orGame;
                Log.Info("OpenRails", $"Launching RunActivity: path={path}, consist={consist}, dist={viewingDistance}");
            }
            else
            {
                _game = new Phase1Game();
            }
        }
        catch (Exception ex)
        {
            Log.Error("OpenRails", $"Startup exception: {ex}");
            throw;
        }

        _view = _game.Services.GetService(typeof(View)) as View;
        if (_view != null)
        {
            if (mode == "runactivity")
            {
                var container = new global::Android.Widget.FrameLayout(this);
                container.AddView(_view);
                container.AddView(new TouchControlsOverlay(this));
                SetContentView(container);
            }
            else
            {
                SetContentView(_view);
            }
        }

        HideSystemUi();
        _game.Run();
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);

        if (requestCode == AndroidStorageHelper.RequestManageAllFiles)
        {
            bool granted = AndroidStorageHelper.HasAllFilesAccess();
            Log.Info("OpenRailsStorage", $"MANAGE_EXTERNAL_STORAGE granted: {granted}");
            AllFilesAccessResult?.Invoke(granted);
        }
        else if (requestCode == AndroidStorageHelper.RequestPickContentFolder && resultCode == Result.Ok)
        {
            var treeUri = data?.Data;
            var path = AndroidStorageHelper.ResolveTreeUriToPath(treeUri);
            if (!string.IsNullOrEmpty(path))
            {
                AndroidStorageHelper.AddContentFolder(this, path);
                Log.Info("OpenRailsStorage", $"Added content folder: {path}");
                ContentFolderPicked?.Invoke(path);
            }
        }
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus)
        {
            HideSystemUi();
        }
    }

    private void HideSystemUi()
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
                controller.Hide(WindowInsets.Type.StatusBars() | WindowInsets.Type.NavigationBars());
                controller.SystemBarsBehavior = (int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
            }
        }
    }

    private static bool _consoleRedirected;
    private static void RedirectConsoleToLogcat()
    {
        if (_consoleRedirected) return;
        _consoleRedirected = true;
        var writer = new LogcatTextWriter("OpenRails");
        Console.SetOut(writer);
        Console.SetError(writer);
    }

    private sealed class LogcatTextWriter : System.IO.TextWriter
    {
        private readonly string _tag;
        private readonly System.Text.StringBuilder _buffer = new();
        public LogcatTextWriter(string tag) => _tag = tag;
        public override System.Text.Encoding Encoding => System.Text.Encoding.UTF8;
        public override void Write(char value)
        {
            if (value == '\n') FlushLine();
            else if (value != '\r') _buffer.Append(value);
        }
        public override void WriteLine(string? value)
        {
            if (_buffer.Length > 0)
            {
                _buffer.Append(value);
                FlushLine();
            }
            else if (!string.IsNullOrEmpty(value))
            {
                Log.Info(_tag, value);
            }
        }
        private void FlushLine()
        {
            if (_buffer.Length > 0)
            {
                Log.Info(_tag, _buffer.ToString());
                _buffer.Clear();
            }
        }
    }
}
