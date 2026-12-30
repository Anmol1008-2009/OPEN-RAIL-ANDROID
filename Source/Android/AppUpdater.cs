// COPYRIGHT 2026 Open Rails Android Port contributors.
// Licensed under GPL-3.0-or-later.
//
// Free GitHub-hosted version.json auto-updater.
// Supports "browser" mode (opens URL shortener / MediaFire / Drive link in Chrome)
// so creators can monetize updates cleanly without bypassing ad/shortener pages.

#nullable enable
using System;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.OS;

namespace Orts.Android;

public sealed class RemoteVersionInfo
{
    public int VersionCode { get; set; }
    public string VersionName { get; set; } = "";
    public string Mode { get; set; } = "browser";
    public string Changelog { get; set; } = "";
    public string DownloadUrl { get; set; } = "";
}

public static class AppUpdater
{
    // Edit version.json on your GitHub repo (bump versionCode + paste your shortener URL)
    // to push an update popup to every installed APK automatically.
    public const string VersionJsonUrl =
        "https://raw.githubusercontent.com/Anmol1008-2009/OPEN-RAIL-ANDROID/main/version.json";

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(6) };
    static volatile bool _checkedThisSession;

    public static void CheckInBackground(Activity activity, bool manual = false)
    {
        if (!manual && _checkedThisSession)
            return;
        _checkedThisSession = true;

        _ = Task.Run(async () =>
        {
            try
            {
                string json = await Http.GetStringAsync(VersionJsonUrl).ConfigureAwait(false);
                var info = JsonSerializer.Deserialize<RemoteVersionInfo>(json, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });

                if (info == null || string.IsNullOrWhiteSpace(info.DownloadUrl))
                {
                    if (manual)
                        activity.RunOnUiThread(() => ShowSimpleDialog(activity, "Updates", "Could not read update info."));
                    return;
                }

                long currentCode = GetCurrentVersionCode(activity);
                if (info.VersionCode > currentCode)
                {
                    activity.RunOnUiThread(() => ShowUpdateDialog(activity, info));
                }
                else if (manual)
                {
                    activity.RunOnUiThread(() =>
                        ShowSimpleDialog(activity, "Up to Date", $"You already have the latest version (v{GetCurrentVersionName(activity)})."));
                }
            }
            catch
            {
                if (manual)
                    activity.RunOnUiThread(() => ShowSimpleDialog(activity, "Updates", "Could not check for updates. Check your internet connection."));
            }
        });
    }

    static long GetCurrentVersionCode(Context context)
    {
        try
        {
            var pkg = context.PackageManager?.GetPackageInfo(context.PackageName ?? "", 0);
            if (pkg == null) return 1;
            return Build.VERSION.SdkInt >= BuildVersionCodes.P ? pkg.LongVersionCode : pkg.VersionCode;
        }
        catch
        {
            return 1;
        }
    }

    static string GetCurrentVersionName(Context context)
    {
        try
        {
            var pkg = context.PackageManager?.GetPackageInfo(context.PackageName ?? "", 0);
            return pkg?.VersionName ?? "0.1.0";
        }
        catch
        {
            return "0.1.0";
        }
    }

    static void ShowUpdateDialog(Activity activity, RemoteVersionInfo info)
    {
        if (activity.IsFinishing || activity.IsDestroyed)
            return;

        string msg = string.IsNullOrWhiteSpace(info.Changelog)
            ? "A new version of Open Rails Android is available."
            : info.Changelog;
        msg += "\n\nTap Update Now to open the download page in your browser.";

        new AlertDialog.Builder(activity)
            .SetTitle($"Update Available · v{info.VersionName}")
            .SetMessage(msg)
            .SetNegativeButton("Later", (_, _) => { })
            .SetPositiveButton("Update Now", (_, _) =>
            {
                try
                {
                    var uri = global::Android.Net.Uri.Parse(info.DownloadUrl);
                    var intent = new Intent(Intent.ActionView, uri);
                    intent.AddFlags(ActivityFlags.NewTask);
                    activity.StartActivity(intent);
                }
                catch { }
            })
            .Show();
    }

    static void ShowSimpleDialog(Activity activity, string title, string message)
    {
        if (activity.IsFinishing || activity.IsDestroyed)
            return;

        new AlertDialog.Builder(activity)
            .SetTitle(title)
            .SetMessage(message)
            .SetPositiveButton("OK", (_, _) => { })
            .Show();
    }
}
