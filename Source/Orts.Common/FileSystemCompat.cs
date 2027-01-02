// COPYRIGHT 2024 by the Open Rails project.
//
// This file is part of Open Rails.
//
// Open Rails is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// Open Rails is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with Open Rails.  If not, see <http://www.gnu.org/licenses/>.

#nullable enable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;

namespace ORTS.Common
{
    /// <summary>
    /// Cross-platform filesystem compatibility helpers.
    ///
    /// MSTS/Open Rails content and much of the engine code build file paths using the
    /// Windows directory separator '\'. On non-Windows platforms '\' is a legal filename
    /// character rather than a separator, so those paths fail to resolve. Windows .NET file
    /// APIs accept '/' as a separator too, so normalizing '\' to '/' is safe on every platform.
    /// On case-sensitive filesystems (Android/Linux), ResolvePath also falls back to a cached
    /// case-insensitive directory lookup so MSTS routes with mixed casing load cleanly.
    /// </summary>
    public static class FileSystemCompat
    {
        static readonly ConcurrentDictionary<string, Dictionary<string, string>> DirectoryCache =
            new ConcurrentDictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
#if WINDOWS
        static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;
#else
        static readonly StringComparer PathComparer = StringComparer.Ordinal;
#endif
        static readonly ConcurrentDictionary<string, byte> MissingFileCache =
            new ConcurrentDictionary<string, byte>(PathComparer);

        public static string NormalizePath(string path)
        {
            if (string.IsNullOrEmpty(path))
                return path;
#if WINDOWS
            return path;
#else
            string normalized = path.Replace('\\', '/');
            if (normalized.Contains("//", StringComparison.Ordinal))
            {
                while (normalized.Contains("//", StringComparison.Ordinal))
                    normalized = normalized.Replace("//", "/", StringComparison.Ordinal);
            }
            return normalized;
#endif
        }

        public static string GetPathCacheKey(string path)
        {
            return Path.GetFullPath(NormalizePath(path));
        }

        public static bool FileExists(string path)
        {
            return FileExists(path, out _);
        }

        /// <summary>
        /// Checks for a file and atomically records an actual miss. The out parameter is true
        /// only when another caller had already recorded this exact normalized path as missing.
        /// I/O and decode exceptions are deliberately not represented by this cache.
        /// </summary>
        public static bool FileExists(string path, out bool alreadyKnownMissing)
        {
            if (string.IsNullOrEmpty(path))
            {
                alreadyKnownMissing = false;
                return false;
            }

            var key = GetPathCacheKey(path);
            if (MissingFileCache.ContainsKey(key))
            {
                alreadyKnownMissing = true;
                return false;
            }

            if (File.Exists(key))
            {
                alreadyKnownMissing = false;
                return true;
            }

            alreadyKnownMissing = !MissingFileCache.TryAdd(key, 0);
            return false;
        }

        public static bool IsKnownMissingFile(string path)
        {
            return !string.IsNullOrEmpty(path) && MissingFileCache.ContainsKey(GetPathCacheKey(path));
        }

        /// <summary>
        /// Normalizes separators and, on case-sensitive platforms (Android/Linux),
        /// resolves an existing file or directory path case-insensitively if an exact match is not found.
        /// </summary>
        public static string ResolvePath(string path)
        {
            string normalized = NormalizePath(path);
#if WINDOWS
            return normalized;
#else
            if (string.IsNullOrEmpty(normalized) || File.Exists(normalized) || Directory.Exists(normalized))
                return normalized;

            // TS-02: Check lossless deduplication manifest before falling back to disk scan.
            if (TrainsetDedupCache.TryResolve(Path.GetFullPath(normalized), out string dedupTarget))
                return dedupTarget;

            // Avoid walking cached directory listings again for a known missing full path.
            // The cache is cleared at route/activity load, not on successful unrelated lookups.
            var key = GetPathCacheKey(normalized);
            if (MissingFileCache.ContainsKey(key))
                return normalized;

            string? resolved = ResolveCaseInsensitive(normalized);
            if (resolved == null)
            {
                MissingFileCache.TryAdd(key, 0);
                return normalized;
            }
            return resolved;
#endif
        }

        public static void ClearCache()
        {
            DirectoryCache.Clear();
            MissingFileCache.Clear();
        }

        private static string? ResolveCaseInsensitive(string normalizedPath)
        {
            bool isRooted = Path.IsPathRooted(normalizedPath);
            var segments = normalizedPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
                return null;

            string current = isRooted ? "/" : ".";
            for (int i = 0; i < segments.Length; i++)
            {
                string segment = segments[i];
                string candidate = current == "/" ? "/" + segment : Path.Combine(current, segment);
                if (File.Exists(candidate) || Directory.Exists(candidate))
                {
                    current = candidate;
                    continue;
                }

                if (!Directory.Exists(current))
                    return null;

                var entries = DirectoryCache.GetOrAdd(current, static dir =>
                {
                    var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    try
                    {
                        foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
                        {
                            var name = Path.GetFileName(entry);
                            if (!string.IsNullOrEmpty(name))
                                map.TryAdd(name, entry);
                        }
                    }
                    catch
                    {
                        // Ignore unreadable directories
                    }
                    return map;
                });

                if (!entries.TryGetValue(segment, out var matched))
                {
                    // Common MSTS/community pack naming aliases (e.g. singular "consist" folder).
                    string? alias = segment.ToUpperInvariant() switch
                    {
                        "CONSISTS" => "CONSIST",
                        "CONSIST" => "CONSISTS",
                        "TEXTURES" => "TEXTURE",
                        "TEXTURE" => "TEXTURES",
                        _ => null
                    };
                    if (alias == null || !entries.TryGetValue(alias, out matched))
                        return null;
                }

                current = matched;
            }

            return current;
        }
    }
}
