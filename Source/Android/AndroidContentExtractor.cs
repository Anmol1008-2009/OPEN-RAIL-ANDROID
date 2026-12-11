using System;
using System.IO;
using Android.Content;
using Android.Content.Res;
using Android.Util;
using ORTS.Common;

namespace Orts.Android;

/// <summary>
/// Extracts bundled APK Assets/Content/* to ApplicationInfo.ProcessDirectory/Content
/// so RunActivity's existing File/Path.Combine(ContentPath, ...) loaders work natively.
/// </summary>
public static class AndroidContentExtractor
{
    private const string LogTag = "OpenRailsAssets";
    private const string StampVersion = "v3";

    public static void EnsureContentExtracted(Context context)
    {
        string targetRoot = Path.Combine(ApplicationInfo.ProcessDirectory, "Content");
        string stampFile = Path.Combine(targetRoot, $".extracted_{StampVersion}");
        if (File.Exists(stampFile))
            return;

        try
        {
            var assets = context.Assets;
            if (assets == null)
                return;

            Directory.CreateDirectory(targetRoot);
            ExtractAssetDir(assets, "Content", targetRoot);
            File.WriteAllText(stampFile, DateTime.UtcNow.ToString("O"));
            Log.Info(LogTag, $"Extracted bundled Content assets to {targetRoot}");
        }
        catch (Exception ex)
        {
            Log.Error(LogTag, $"Failed extracting Content assets: {ex}");
        }
    }

    private static void ExtractAssetDir(AssetManager assets, string assetPath, string destDir)
    {
        string[]? entries = assets.List(assetPath);
        if (entries == null || entries.Length == 0)
            return;

        Directory.CreateDirectory(destDir);
        foreach (string entry in entries)
        {
            string childAssetPath = $"{assetPath}/{entry}";
            string childDestPath = Path.Combine(destDir, entry);
            string[]? subEntries = assets.List(childAssetPath);
            if (subEntries != null && subEntries.Length > 0)
            {
                ExtractAssetDir(assets, childAssetPath, childDestPath);
            }
            else
            {
                using var input = assets.Open(childAssetPath);
                using var output = File.Create(childDestPath);
                input.CopyTo(output);
            }
        }
    }
}
