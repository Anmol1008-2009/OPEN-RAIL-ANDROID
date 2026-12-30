// COPYRIGHT 2026 Open Rails Android Port contributors.
// Licensed under GPL-3.0-or-later.
//
// Firebase Crashlytics integration for .NET Android (MSBuild).
// Every call is wrapped safely so Crashlytics can never crash the app even when
// google-services.json / firebase_generated.xml is absent in local dev builds.

#nullable enable
using System;
using Android.Content;
using Android.OS;
using Firebase;
using Firebase.Crashlytics;

namespace Orts.Android;

public static class CrashlyticsHelper
{
    static volatile bool _initialized;

    public static void Initialize(Context context, string buildStamp = "feat/firebase-crashlytics")
    {
        if (_initialized) return;
        try
        {
            if (FirebaseApp.GetApps(context).Count == 0)
                FirebaseApp.InitializeApp(context);

            var crashlytics = FirebaseCrashlytics.Instance;
            crashlytics.SetCrashlyticsCollectionEnabled(Java.Lang.Boolean.True);
            crashlytics.SetCustomKey("build_stamp", buildStamp);
            crashlytics.SetCustomKey("device_model", Build.Model ?? "unknown");
            crashlytics.SetCustomKey("android_sdk", (int)Build.VERSION.SdkInt);
            _initialized = true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Crashlytics init skipped: {ex.Message}");
        }
    }

    public static void Log(string message)
    {
        if (!_initialized || string.IsNullOrEmpty(message)) return;
        try { FirebaseCrashlytics.Instance.Log(message); } catch { }
    }

    public static void SetKey(string key, string value)
    {
        if (!_initialized || string.IsNullOrEmpty(key)) return;
        try { FirebaseCrashlytics.Instance.SetCustomKey(key, value ?? ""); } catch { }
    }

    public static void RecordException(Exception ex, string? context = null)
    {
        if (!_initialized || ex == null) return;
        try
        {
            if (!string.IsNullOrEmpty(context))
                FirebaseCrashlytics.Instance.Log(context);
            FirebaseCrashlytics.Instance.RecordException(Java.Lang.Throwable.FromException(ex));
        }
        catch { }
    }
}
