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
        private static readonly ConcurrentDictionary<string, Dictionary<string, string>> DirectoryCache =
            new ConcurrentDictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);

        public static string NormalizePath(string path)
        {
            if (string.IsNullOrEmpty(path))
                return path;
#if WINDOWS
            return path;
#else
            return path.Replace('\\', '/');
#endif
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

            string? resolved = ResolveCaseInsensitive(normalized);
            return resolved ?? normalized;
#endif
        }

        public static void ClearCache()
        {
            DirectoryCache.Clear();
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
                    return null;

                current = matched;
            }

            return current;
        }
    }
}
