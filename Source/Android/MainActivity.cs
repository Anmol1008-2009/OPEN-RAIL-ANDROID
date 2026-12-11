using System;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Util;
using Android.Views;
using Microsoft.Xna.Framework;

namespace Orts.Android;

[Activity(
    Name = "org.openrails.android.MainActivity",
    Label = "@string/app_name",
    MainLauncher = true,
    AlwaysRetainTaskState = true,
    LaunchMode = LaunchMode.SingleInstance,
    ScreenOrientation = ScreenOrientation.SensorLandscape,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.Keyboard | ConfigChanges.KeyboardHidden | ConfigChanges.ScreenSize | ConfigChanges.UiMode
)]
public class MainActivity : AndroidGameActivity
{
    public static event Action<string>? ContentFolderPicked;
    public static event Action<bool>? AllFilesAccessResult;

    private Phase1Game? _game;
    private View? _view;

    protected override void OnCreate(Bundle? bundle)
    {
        base.OnCreate(bundle);

        Window?.AddFlags(WindowManagerFlags.KeepScreenOn);

        _game = new Phase1Game();
        _view = _game.Services.GetService(typeof(View)) as View;
        if (_view != null)
        {
            SetContentView(_view);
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
}
