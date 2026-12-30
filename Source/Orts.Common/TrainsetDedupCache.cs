// COPYRIGHT 2026 Open Rails Android Port contributors.
// Licensed under GPL-3.0-or-later.
//
// TS-02 Part A: Reversible content-hash deduplication for TRAINS/TRAINSET
// using a case-insensitive JSON manifest (no OS symlinks).
// Covers .ace, .dds, .s, and .wav files losslessly.

#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace ORTS.Common
{
    public sealed class DedupScanResult
    {
        public int TotalFilesScanned { get; set; }
        public int DuplicateGroupCount { get; set; }
        public int DuplicateFileCount { get; set; }
        public long ReclaimableBytes { get; set; }
        public Dictionary<string, List<string>> GroupsByHash { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    public static class TrainsetDedupCache
    {
        public const string SharedCacheFolderName = "_shared_cache";
        public const string ManifestFileName = "trainset_dedup.json";

        static readonly HashSet<string> DedupExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".ace", ".dds", ".s", ".wav"
        };

        // Loaded manifest: full normalized original path (lowercased) -> canonical cache file path
        static volatile Dictionary<string, string>? _manifestLookup;
        static string _manifestRoot = "";

        /// <summary>
        /// Loads trainset_dedup.json from TRAINS/_shared_cache if present.
        /// Safe to call multiple times or when no manifest exists.
        /// </summary>
        public static void LoadManifest(string trainsDir)
        {
            if (string.IsNullOrEmpty(trainsDir))
                return;

            string sharedCache = Path.Combine(trainsDir, SharedCacheFolderName);
            string manifestPath = Path.Combine(sharedCache, ManifestFileName);
            if (!File.Exists(manifestPath))
            {
                _manifestLookup = null;
                _manifestRoot = "";
                return;
            }

            try
            {
                string json = File.ReadAllText(manifestPath);
                var raw = JsonSerializer.Deserialize<Dictionary<string, string>>(json);
                if (raw == null || raw.Count == 0)
                {
                    _manifestLookup = null;
                    return;
                }

                var map = new Dictionary<string, string>(raw.Count, StringComparer.OrdinalIgnoreCase);
                foreach (var kv in raw)
                {
                    string origFull = Path.GetFullPath(FileSystemCompat.NormalizePath(Path.Combine(trainsDir, kv.Key)));
                    string canonFull = Path.GetFullPath(FileSystemCompat.NormalizePath(kv.Value));
                    map[origFull] = canonFull;
                }
                _manifestRoot = trainsDir;
                _manifestLookup = map;
            }
            catch
            {
                // Never break loading if manifest is unreadable.
                _manifestLookup = null;
            }
        }

        public static void ClearInMemoryCache()
        {
            _manifestLookup = null;
            _manifestRoot = "";
        }

        /// <summary>
        /// Fast case-insensitive lookup used by FileSystemCompat.ResolvePath.
        /// </summary>
        public static bool TryResolve(string normalizedPath, out string canonicalPath)
        {
            canonicalPath = "";
            var lookup = _manifestLookup;
            if (lookup == null || lookup.Count == 0 || string.IsNullOrEmpty(normalizedPath))
                return false;

            if (lookup.TryGetValue(normalizedPath, out var target) && File.Exists(target))
            {
                canonicalPath = target;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Dry-run scan: groups .ace, .dds, .s, .wav files by exact byte size,
        /// then confirms identical contents via SHA256.
        /// </summary>
        public static DedupScanResult DryRunScan(string trainsetRoot, Func<bool>? isCancelled = null)
        {
            var result = new DedupScanResult();
            if (!Directory.Exists(trainsetRoot))
                return result;

            var bySize = new Dictionary<long, List<string>>();
            foreach (string file in Directory.EnumerateFiles(trainsetRoot, "*", SearchOption.AllDirectories))
            {
                if (isCancelled?.Invoke() == true)
                    return result;

                if (file.Contains("_optimizer_backup", StringComparison.OrdinalIgnoreCase) ||
                    file.Contains(SharedCacheFolderName, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!DedupExtensions.Contains(Path.GetExtension(file)))
                    continue;

                try
                {
                    long size = new FileInfo(file).Length;
                    if (size <= 0) continue;
                    result.TotalFilesScanned++;
                    if (!bySize.TryGetValue(size, out var list))
                    {
                        list = new List<string>(2);
                        bySize[size] = list;
                    }
                    list.Add(file);
                }
                catch { }
            }

            foreach (var kv in bySize)
            {
                if (isCancelled?.Invoke() == true)
                    return result;
                if (kv.Value.Count < 2)
                    continue;

                var byHash = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                foreach (string file in kv.Value)
                {
                    if (isCancelled?.Invoke() == true)
                        return result;
                    try
                    {
                        string hash = ComputeSha256(file);
                        if (!byHash.TryGetValue(hash, out var list))
                        {
                            list = new List<string>(2);
                            byHash[hash] = list;
                        }
                        list.Add(file);
                    }
                    catch { }
                }

                foreach (var hk in byHash)
                {
                    if (hk.Value.Count < 2) continue;
                    result.GroupsByHash[hk.Key] = hk.Value;
                    result.DuplicateGroupCount++;
                    int extras = hk.Value.Count - 1;
                    result.DuplicateFileCount += extras;
                    result.ReclaimableBytes += extras * kv.Key;
                }
            }

            return result;
        }

        /// <summary>
        /// Applies deduplication: copies one canonical file per duplicate group into
        /// TRAINS/_shared_cache/&lt;sha256&gt;&lt;ext&gt; and writes trainset_dedup.json atomically.
        /// Keeps originals untouched until VerifyAndRemoveOriginals is called.
        /// </summary>
        public static (int groupsApplied, int filesMapped, long reclaimableBytes) ApplyDedup(string trainsDir, string trainsetRoot)
        {
            var scan = DryRunScan(trainsetRoot);
            if (scan.GroupsByHash.Count == 0)
                return (0, 0, 0);

            string sharedCache = Path.Combine(trainsDir, SharedCacheFolderName);
            Directory.CreateDirectory(sharedCache);

            var manifest = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int groupsApplied = 0;

            foreach (var kv in scan.GroupsByHash)
            {
                string hash = kv.Key;
                var files = kv.Value;
                string ext = Path.GetExtension(files[0]).ToLowerInvariant();
                string canonicalPath = Path.Combine(sharedCache, hash + ext);

                if (!File.Exists(canonicalPath))
                    File.Copy(files[0], canonicalPath, overwrite: false);

                foreach (string f in files)
                {
                    string rel = Path.GetRelativePath(trainsDir, f).Replace('\\', '/');
                    manifest[rel] = canonicalPath;
                }
                groupsApplied++;
            }

            WriteManifestAtomic(sharedCache, manifest);
            LoadManifest(trainsDir);
            return (groupsApplied, manifest.Count, scan.ReclaimableBytes);
        }

        /// <summary>
        /// Verifies every canonical file exists and matches its SHA256 before removing
        /// duplicate original copies from TRAINS/TRAINSET to reclaim phone storage.
        /// </summary>
        public static (int removed, int skipped, long bytesFreed) VerifyAndRemoveOriginals(string trainsDir)
        {
            string sharedCache = Path.Combine(trainsDir, SharedCacheFolderName);
            string manifestPath = Path.Combine(sharedCache, ManifestFileName);
            if (!File.Exists(manifestPath))
                return (0, 0, 0);

            var manifest = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(manifestPath));
            if (manifest == null)
                return (0, 0, 0);

            int removed = 0, skipped = 0;
            long freed = 0;

            foreach (var kv in manifest)
            {
                string origPath = Path.Combine(trainsDir, kv.Key);
                string canonPath = kv.Value;
                string expectedHash = Path.GetFileNameWithoutExtension(canonPath);

                try
                {
                    if (!File.Exists(canonPath) || !string.Equals(ComputeSha256(canonPath), expectedHash, StringComparison.OrdinalIgnoreCase))
                    {
                        skipped++;
                        continue;
                    }
                    if (File.Exists(origPath))
                    {
                        long len = new FileInfo(origPath).Length;
                        File.Delete(origPath);
                        freed += len;
                        removed++;
                    }
                }
                catch
                {
                    skipped++;
                }
            }

            LoadManifest(trainsDir);
            return (removed, skipped, freed);
        }

        /// <summary>
        /// Restores canonical files back to their original paths and clears the manifest
        /// so the folder is 100% standalone PC-compatible again.
        /// </summary>
        public static (int restored, int failed) RestoreOriginals(string trainsDir)
        {
            string sharedCache = Path.Combine(trainsDir, SharedCacheFolderName);
            string manifestPath = Path.Combine(sharedCache, ManifestFileName);
            if (!File.Exists(manifestPath))
                return (0, 0);

            var manifest = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(manifestPath));
            if (manifest == null)
                return (0, 0);

            int restored = 0, failed = 0;
            foreach (var kv in manifest)
            {
                try
                {
                    string origPath = Path.Combine(trainsDir, kv.Key);
                    string canonPath = kv.Value;
                    if (!File.Exists(canonPath)) { failed++; continue; }

                    string? dir = Path.GetDirectoryName(origPath);
                    if (!string.IsNullOrEmpty(dir))
                        Directory.CreateDirectory(dir);
                    File.Copy(canonPath, origPath, overwrite: true);
                    restored++;
                }
                catch
                {
                    failed++;
                }
            }

            try { File.Delete(manifestPath); } catch { }
            ClearInMemoryCache();
            return (restored, failed);
        }

        static void WriteManifestAtomic(string sharedCache, Dictionary<string, string> manifest)
        {
            string manifestPath = Path.Combine(sharedCache, ManifestFileName);
            string tmpPath = manifestPath + ".tmp";
            string json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(tmpPath, json);
            File.Move(tmpPath, manifestPath, overwrite: true);
        }

        static string ComputeSha256(string path)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            byte[] hash = SHA256.HashData(fs);
            return Convert.ToHexString(hash).ToLowerInvariant();
        }
    }
}
