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
        // Fallback suffix lookup (e.g. "jjjpro_wdg6g/cabview3d/speed.ace") for moved/flattened nested folders.
        static volatile Dictionary<string, string>? _suffixLookup;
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
                var suffixMap = new Dictionary<string, string>(raw.Count * 2, StringComparer.OrdinalIgnoreCase);
                var ambiguousSuffix = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in raw)
                {
                    string origFull = Path.GetFullPath(FileSystemCompat.NormalizePath(Path.Combine(trainsDir, kv.Key)));
                    string canonFull = Path.GetFullPath(FileSystemCompat.NormalizePath(kv.Value));
                    map[origFull] = canonFull;

                    // Index unambiguous 3-segment and 2-segment suffixes so flattening wrapper folders never breaks 3D cabs/bodies.
                    string relNorm = kv.Key.Replace('\\', '/').TrimStart('/');
                    string[] parts = relNorm.Split('/', StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length >= 3)
                    {
                        AddSuffix(suffixMap, ambiguousSuffix, string.Join('/', parts[^3..]), canonFull);
                        AddSuffix(suffixMap, ambiguousSuffix, string.Join('/', parts[^2..]), canonFull);
                    }
                    else if (parts.Length == 2)
                    {
                        AddSuffix(suffixMap, ambiguousSuffix, string.Join('/', parts), canonFull);
                    }
                }
                foreach (string bad in ambiguousSuffix)
                    suffixMap.Remove(bad);
                _manifestRoot = trainsDir;
                _manifestLookup = map;
                _suffixLookup = suffixMap;
            }
            catch
            {
                // Never break loading if manifest is unreadable.
                _manifestLookup = null;
                _suffixLookup = null;
            }
        }

        static void AddSuffix(Dictionary<string, string> map, HashSet<string> ambiguous, string suffix, string canonicalPath)
        {
            if (ambiguous.Contains(suffix))
                return;
            if (map.TryGetValue(suffix, out var existing))
            {
                if (!string.Equals(existing, canonicalPath, StringComparison.OrdinalIgnoreCase))
                    ambiguous.Add(suffix);
                return;
            }
            map[suffix] = canonicalPath;
        }

        public static void ClearInMemoryCache()
        {
            _manifestLookup = null;
            _suffixLookup = null;
            _manifestRoot = "";
        }

        /// <summary>
        /// Fast case-insensitive lookup used by FileSystemCompat.ResolvePath.
        /// Falls back to unambiguous folder+file suffixes if a TRAINSET subfolder was moved or flattened.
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

            var suffixMap = _suffixLookup;
            if (suffixMap != null && suffixMap.Count > 0)
            {
                string[] parts = normalizedPath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 3)
                {
                    string s3 = string.Join('/', parts[^3..]);
                    if (suffixMap.TryGetValue(s3, out var t3) && File.Exists(t3))
                    {
                        canonicalPath = t3;
                        return true;
                    }
                }
                if (parts.Length >= 2)
                {
                    string s2 = string.Join('/', parts[^2..]);
                    if (suffixMap.TryGetValue(s2, out var t2) && File.Exists(t2))
                    {
                        canonicalPath = t2;
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// Dry-run scan: groups .ace, .dds, .s, .wav files by exact byte size,
        /// then confirms identical contents via SHA256.
        /// Reports (percent 0..100, message) via onProgress if provided.
        /// </summary>
        public static DedupScanResult DryRunScan(
            string trainsetRoot,
            Func<bool>? isCancelled = null,
            Action<int, string>? onProgress = null)
        {
            var result = new DedupScanResult();
            if (!Directory.Exists(trainsetRoot))
                return result;

            onProgress?.Invoke(0, "Listing files in TRAINSET...");
            var bySize = new Dictionary<long, List<string>>();
            int seen = 0;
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
                    seen++;
                    if (seen % 100 == 0)
                        onProgress?.Invoke(Math.Min(15, seen / 100), $"Indexing {seen:N0} files...");
                }
                catch { }
            }

            // Count how many files actually need SHA256 hashing (size collisions only).
            int totalToHash = 0;
            foreach (var kv in bySize)
                if (kv.Value.Count >= 2)
                    totalToHash += kv.Value.Count;

            if (totalToHash == 0)
            {
                onProgress?.Invoke(100, $"Scanned {seen:N0} files · No duplicates found");
                return result;
            }

            int hashed = 0;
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

                    hashed++;
                    if (hashed % 20 == 0 || hashed == totalToHash)
                    {
                        int pct = 15 + (int)(85.0 * hashed / totalToHash);
                        double mb = result.ReclaimableBytes / (1024.0 * 1024.0);
                        onProgress?.Invoke(Math.Clamp(pct, 15, 99), $"Hashing {hashed:N0}/{totalToHash:N0} · {mb:F1} MB found");
                    }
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

            double finalMb = result.ReclaimableBytes / (1024.0 * 1024.0);
            onProgress?.Invoke(100, $"Found {result.DuplicateGroupCount:N0} groups ({result.DuplicateFileCount:N0} dupes) · {finalMb:F1} MB");
            return result;
        }

        /// <summary>
        /// Applies deduplication: copies one canonical file per duplicate group into
        /// TRAINS/_shared_cache/&lt;sha256&gt;&lt;ext&gt; and writes trainset_dedup.json atomically.
        /// Keeps originals untouched until VerifyAndRemoveOriginals is called.
        /// </summary>
        public static (int groupsApplied, int filesMapped, long reclaimableBytes) ApplyDedup(
            string trainsDir,
            string trainsetRoot,
            Func<bool>? isCancelled = null,
            Action<int, string>? onProgress = null)
        {
            var scan = DryRunScan(
                trainsetRoot,
                isCancelled,
                (pct, msg) => onProgress?.Invoke((int)(pct * 0.7), msg));
            if (isCancelled?.Invoke() == true || scan.GroupsByHash.Count == 0)
                return (0, 0, 0);

            string sharedCache = Path.Combine(trainsDir, SharedCacheFolderName);
            Directory.CreateDirectory(sharedCache);

            // Merge with any existing manifest so repeated Dedup: Apply runs never orphan earlier entries.
            var manifest = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string existingManifestPath = Path.Combine(sharedCache, ManifestFileName);
            if (File.Exists(existingManifestPath))
            {
                try
                {
                    var prev = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(existingManifestPath));
                    if (prev != null)
                        foreach (var pk in prev)
                            if (File.Exists(pk.Value))
                                manifest[pk.Key] = pk.Value;
                }
                catch { }
            }
            int groupsApplied = 0;
            int totalGroups = scan.GroupsByHash.Count;

            foreach (var kv in scan.GroupsByHash)
            {
                if (isCancelled?.Invoke() == true)
                    return (groupsApplied, manifest.Count, scan.ReclaimableBytes);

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
                if (groupsApplied % 10 == 0 || groupsApplied == totalGroups)
                {
                    int pct = 70 + (int)(28.0 * groupsApplied / totalGroups);
                    onProgress?.Invoke(Math.Clamp(pct, 70, 98), $"Caching {groupsApplied:N0}/{totalGroups:N0} groups...");
                }
            }

            WriteManifestAtomic(sharedCache, manifest);
            LoadManifest(trainsDir);
            onProgress?.Invoke(100, $"Mapped {manifest.Count:N0} files · {scan.ReclaimableBytes / (1024.0 * 1024.0):F1} MB ready");
            return (groupsApplied, manifest.Count, scan.ReclaimableBytes);
        }

        /// <summary>
        /// Verifies every canonical file exists and matches its SHA256 before removing
        /// duplicate original copies from TRAINS/TRAINSET to reclaim phone storage.
        /// </summary>
        public static (int removed, int skipped, long bytesFreed) VerifyAndRemoveOriginals(
            string trainsDir,
            Func<bool>? isCancelled = null,
            Action<int, string>? onProgress = null)
        {
            string sharedCache = Path.Combine(trainsDir, SharedCacheFolderName);
            string manifestPath = Path.Combine(sharedCache, ManifestFileName);
            if (!File.Exists(manifestPath))
                return (0, 0, 0);

            var manifest = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(manifestPath));
            if (manifest == null || manifest.Count == 0)
                return (0, 0, 0);

            int total = manifest.Count;
            int processed = 0, removed = 0, skipped = 0;
            long freed = 0;

            foreach (var kv in manifest)
            {
                if (isCancelled?.Invoke() == true)
                    break;

                string origPath = Path.Combine(trainsDir, kv.Key);
                string canonPath = kv.Value;
                string expectedHash = Path.GetFileNameWithoutExtension(canonPath);

                try
                {
                    if (!File.Exists(canonPath) || !string.Equals(ComputeSha256(canonPath), expectedHash, StringComparison.OrdinalIgnoreCase))
                    {
                        skipped++;
                    }
                    else if (File.Exists(origPath))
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

                processed++;
                if (processed % 20 == 0 || processed == total)
                {
                    int pct = (int)(100.0 * processed / total);
                    onProgress?.Invoke(Math.Clamp(pct, 0, 99), $"Verifying {processed:N0}/{total:N0} · Freed {freed / (1024.0 * 1024.0):F1} MB");
                }
            }

            LoadManifest(trainsDir);
            onProgress?.Invoke(100, $"Removed {removed:N0} dupes · Freed {freed / (1024.0 * 1024.0):F1} MB");
            return (removed, skipped, freed);
        }

        /// <summary>
        /// Restores canonical files back to their original paths and clears the manifest
        /// so the folder is 100% standalone PC-compatible again.
        /// </summary>
        public static (int restored, int failed) RestoreOriginals(
            string trainsDir,
            Func<bool>? isCancelled = null,
            Action<int, string>? onProgress = null)
        {
            string sharedCache = Path.Combine(trainsDir, SharedCacheFolderName);
            string manifestPath = Path.Combine(sharedCache, ManifestFileName);
            if (!File.Exists(manifestPath))
                return (0, 0);

            var manifest = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(manifestPath));
            if (manifest == null || manifest.Count == 0)
                return (0, 0);

            int total = manifest.Count;
            int processed = 0, restored = 0, failed = 0;
            foreach (var kv in manifest)
            {
                if (isCancelled?.Invoke() == true)
                    break;

                try
                {
                    string origPath = Path.Combine(trainsDir, kv.Key);
                    string canonPath = kv.Value;
                    if (!File.Exists(canonPath)) { failed++; }
                    else
                    {
                        string? dir = Path.GetDirectoryName(origPath);
                        if (!string.IsNullOrEmpty(dir))
                            Directory.CreateDirectory(dir);
                        File.Copy(canonPath, origPath, overwrite: true);
                        restored++;
                    }
                }
                catch
                {
                    failed++;
                }

                processed++;
                if (processed % 20 == 0 || processed == total)
                {
                    int pct = (int)(100.0 * processed / total);
                    onProgress?.Invoke(Math.Clamp(pct, 0, 99), $"Restoring {processed:N0}/{total:N0}...");
                }
            }

            if (isCancelled?.Invoke() != true)
            {
                try { File.Delete(manifestPath); } catch { }
                ClearInMemoryCache();
            }
            onProgress?.Invoke(100, $"Restored {restored:N0} files ({failed} failed)");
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
