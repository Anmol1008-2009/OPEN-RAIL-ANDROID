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
    const string PrefsName = "or_telemetry";
    const string KeyConsent = "telemetry_consent"; // -1 = undecided, 0 = declined, 1 = accepted
    static volatile bool _initialized;
    static volatile bool _consentGranted;

    public static bool HasConsentDecision(Context context)
    {
        try
        {
            var prefs = context.GetSharedPreferences(PrefsName, FileCreationMode.Private);
            return (prefs?.GetInt(KeyConsent, -1) ?? -1) != -1;
        }
        catch { return true; }
    }

    public static bool IsConsentGranted(Context context)
    {
        try
        {
            var prefs = context.GetSharedPreferences(PrefsName, FileCreationMode.Private);
            return (prefs?.GetInt(KeyConsent, -1) ?? -1) == 1;
        }
        catch { return false; }
    }

    public static void SetConsent(Context context, bool granted)
    {
        _consentGranted = granted;
        try
        {
            var prefs = context.GetSharedPreferences(PrefsName, FileCreationMode.Private);
            prefs?.Edit()?.PutInt(KeyConsent, granted ? 1 : 0)?.Apply();
            if (_initialized)
                FirebaseCrashlytics.Instance.SetCrashlyticsCollectionEnabled(granted ? Java.Lang.Boolean.True : Java.Lang.Boolean.False);
        }
        catch { }
    }

    public static void Initialize(Context context, string buildStamp = "v0.6.19-local")
    {
        if (_initialized) return;
        try
        {
            _consentGranted = IsConsentGranted(context);
            if (FirebaseApp.GetApps(context).Count == 0)
                FirebaseApp.InitializeApp(context);

            var crashlytics = FirebaseCrashlytics.Instance;
            crashlytics.SetCrashlyticsCollectionEnabled(_consentGranted ? Java.Lang.Boolean.True : Java.Lang.Boolean.False);
            if (_consentGranted)
            {
                crashlytics.SetCustomKey("build_stamp", buildStamp);
                crashlytics.SetCustomKey("device_model", Build.Model ?? "unknown");
                crashlytics.SetCustomKey("android_sdk", (int)Build.VERSION.SdkInt);
            }
            _initialized = true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Crashlytics init skipped: {ex.Message}");
        }
    }

    public static void SetGameTelemetry(string? route, string? consist, int texMode, int maxTexSize, int upscaleMode, long ramMb = -1, long vramMb = -1)
    {
        if (!_initialized || !_consentGranted) return;
        try
        {
            var c = FirebaseCrashlytics.Instance;
            if (!string.IsNullOrEmpty(route))
                c.SetCustomKey("or_route", route.Length > 64 ? route[..64] : route);
            if (!string.IsNullOrEmpty(consist))
                c.SetCustomKey("or_consist", consist.Length > 64 ? consist[..64] : consist);
            c.SetCustomKey("or_tex_mode", texMode);
            c.SetCustomKey("or_max_tex", maxTexSize);
            c.SetCustomKey("or_upscale", upscaleMode);
            if (ramMb >= 0) c.SetCustomKey("or_ram_mb", ramMb);
            if (vramMb >= 0) c.SetCustomKey("or_vram_mb", vramMb);
        }
        catch { }
    }

    public static void Log(string message)
    {
        if (!_initialized || !_consentGranted || string.IsNullOrEmpty(message)) return;
        try { FirebaseCrashlytics.Instance.Log(message); } catch { }
    }

    public static void SetKey(string key, string value)
    {
        if (!_initialized || !_consentGranted || string.IsNullOrEmpty(key)) return;
        try { FirebaseCrashlytics.Instance.SetCustomKey(key, value ?? ""); } catch { }
    }

    public static void RecordException(Exception ex, string? context = null)
    {
        if (!_initialized || !_consentGranted || ex == null) return;
        try
        {
            if (!string.IsNullOrEmpty(context))
                FirebaseCrashlytics.Instance.Log(context);
            FirebaseCrashlytics.Instance.RecordException(Java.Lang.Throwable.FromException(ex));
        }
        catch { }
    }
}
