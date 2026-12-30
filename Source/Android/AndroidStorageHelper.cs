using System;
using System.Collections.Generic;
using System.IO;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Provider;
using Android.Util;
using Uri = Android.Net.Uri;

namespace Orts.Android;

/// <summary>
/// Manages Android storage access:
/// - MANAGE_EXTERNAL_STORAGE (All Files Access) for fast direct File/FileStream reads on sideloaded APKs.
/// - SAF folder picker (ACTION_OPEN_DOCUMENT_TREE) used ONLY to resolve the real filesystem path once.
/// - App-specific external directory fallback (zero-permission, Play Store compatible).
/// </summary>
public static class AndroidStorageHelper
{
    private const string LogTag = "OpenRailsStorage";
    public const int RequestManageAllFiles = 1001;
    public const int RequestPickContentFolder = 1002;

    private const string PrefsName = "openrails_storage";
    private const string KeyFolderPaths = "content_folder_paths";
    private const string BackupFoldersFile = "/storage/emulated/0/OpenRails/content_folders.txt";

    public static bool HasAllFilesAccess()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            return global::Android.OS.Environment.IsExternalStorageManager;
        }
        return true;
    }

    public static void RequestAllFilesAccess(Activity activity)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(30) || HasAllFilesAccess())
            return;

        try
        {
            var uri = Uri.Parse($"package:{activity.PackageName}");
            var intent = new Intent(global::Android.Provider.Settings.ActionManageAppAllFilesAccessPermission, uri);
            activity.StartActivityForResult(intent, RequestManageAllFiles);
        }
        catch (Exception ex)
        {
            Log.Warn(LogTag, $"Failed to open app-specific all-files settings, falling back: {ex.Message}");
            var intent = new Intent(global::Android.Provider.Settings.ActionManageAllFilesAccessPermission);
            activity.StartActivityForResult(intent, RequestManageAllFiles);
        }
    }

    public static void OpenFolderPicker(Activity activity)
    {
        var intent = new Intent(Intent.ActionOpenDocumentTree);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission | ActivityFlags.GrantPersistableUriPermission);
        activity.StartActivityForResult(intent, RequestPickContentFolder);
    }

    /// <summary>
    /// Converts a SAF tree URI (e.g. content://com.android.externalstorage.documents/tree/primary%3AOpenRails)
    /// into a direct POSIX filesystem path for fast native FileStream reads.
    /// </summary>
    public static string? ResolveTreeUriToPath(Uri? treeUri)
    {
        if (treeUri == null)
            return null;

        try
        {
            var docId = DocumentsContract.GetTreeDocumentId(treeUri);
            if (string.IsNullOrEmpty(docId))
                return null;

            var parts = docId.Split(':', 2);
            var volume = parts[0];
            var relPath = parts.Length > 1 ? parts[1] : string.Empty;

            string root = string.Equals(volume, "primary", StringComparison.OrdinalIgnoreCase)
                ? (global::Android.OS.Environment.ExternalStorageDirectory?.AbsolutePath ?? "/storage/emulated/0")
                : $"/storage/{volume}";

            return string.IsNullOrEmpty(relPath) ? root : Path.Combine(root, relPath);
        }
        catch (Exception ex)
        {
            Log.Error(LogTag, $"Failed to resolve tree URI {treeUri}: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Zero-permission app-specific external content folder (Play Store compatible).
    /// </summary>
    public static string GetAppExternalContentDir(Context context)
    {
        var extDir = context.GetExternalFilesDir(null)?.AbsolutePath;
        if (!string.IsNullOrEmpty(extDir))
        {
            var contentDir = Path.Combine(extDir, "Content");
            try
            {
                Directory.CreateDirectory(contentDir);
                return contentDir;
            }
            catch (UnauthorizedAccessException) { }
            catch (IOException) { }
        }

        // Fallback to always-writable app-private internal storage on restricted Android 14-16 devices.
        var fallbackDir = Path.Combine(context.FilesDir?.AbsolutePath ?? "/data/local/tmp", "Content");
        Directory.CreateDirectory(fallbackDir);
        return fallbackDir;
    }

    public static List<string> GetSavedContentFolders(Context context)
    {
        var prefs = context.GetSharedPreferences(PrefsName, FileCreationMode.Private);
        var raw = prefs?.GetString(KeyFolderPaths, string.Empty) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(raw) && HasAllFilesAccess() && File.Exists(BackupFoldersFile))
        {
            try
            {
                raw = File.ReadAllText(BackupFoldersFile);
                if (!string.IsNullOrWhiteSpace(raw))
                    prefs?.Edit()?.PutString(KeyFolderPaths, raw)?.Apply();
            }
            catch { }
        }

        var list = new List<string>();
        foreach (var line in raw.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = line.Trim();
            if (!string.IsNullOrEmpty(trimmed) && !list.Contains(trimmed))
                list.Add(trimmed);
        }

        var appDir = GetAppExternalContentDir(context);
        if (!list.Contains(appDir))
            list.Add(appDir);

        return list;
    }

    public static void AddContentFolder(Context context, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        var list = GetSavedContentFolders(context);
        if (!list.Contains(path))
        {
            list.Insert(0, path);
            SaveContentFolders(context, list);
        }
    }

    public static void RemoveContentFolder(Context context, string path)
    {
        var list = GetSavedContentFolders(context);
        if (list.Remove(path))
            SaveContentFolders(context, list);
    }

    private static void SaveContentFolders(Context context, List<string> folders)
    {
        var prefs = context.GetSharedPreferences(PrefsName, FileCreationMode.Private);
        var joined = string.Join("\n", folders);
        prefs?.Edit()?.PutString(KeyFolderPaths, joined)?.Apply();
        if (HasAllFilesAccess())
        {
            try
            {
                var appDir = GetAppExternalContentDir(context);
                var userFolders = new List<string>();
                foreach (var f in folders)
                {
                    if (!string.Equals(f, appDir, StringComparison.OrdinalIgnoreCase))
                        userFolders.Add(f);
                }
                Directory.CreateDirectory("/storage/emulated/0/OpenRails");
                File.WriteAllText(BackupFoldersFile, string.Join("\n", userFolders));
            }
            catch { }
        }
    }
}
