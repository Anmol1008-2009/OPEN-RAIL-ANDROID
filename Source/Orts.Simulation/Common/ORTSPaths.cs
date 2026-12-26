// COPYRIGHT 2009, 2013 by the Open Rails project.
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

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text;
using ORTS.Common;


namespace Orts.Common
{
    public static class ORTSPaths
    {
        //<CJComment> Cleaner to use GetFileFromFolders() instead, but not sure how to test this. </CJComment>
        public static string FindTrainCarPlugin( string initialFolder, string filename )
        {
            // opt/fix: case-insensitive resolution for mixed-case MSTS installs on case-sensitive storage
            string dllPath = FileSystemCompat.ResolvePath(initialFolder + "/" + filename);  // search in trainset folder
            if (File.Exists(dllPath))
                return dllPath;
            string rootFolder = FileSystemCompat.ResolvePath(Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(initialFolder))) + "/OpenRails");
            if( Directory.Exists( rootFolder ) )
            {
                dllPath = FileSystemCompat.ResolvePath(rootFolder + "/" + filename);
                if (File.Exists(dllPath))
                    return dllPath;
            }
            return filename;   // then search in OpenRails program folder
        }

        /// <summary>
        /// Negative cache for the entire ordered search request, including every root.
        /// This prevents repeated sound lookups and duplicate first-miss warnings without
        /// confusing an identical branch searched below a different set of roots.
        /// </summary>
#if WINDOWS
        static readonly StringComparer RequestComparer = StringComparer.OrdinalIgnoreCase;
#else
        static readonly StringComparer RequestComparer = StringComparer.Ordinal;
#endif
        static readonly ConcurrentDictionary<string, byte> MissingRequests =
            new ConcurrentDictionary<string, byte>(RequestComparer);

        public static void ClearCache()
        {
            MissingRequests.Clear();
        }

        static string GetRequestKey(string[] pathArray, string branch)
        {
            var key = new StringBuilder();
            foreach (var path in pathArray)
            {
                var fullPath = FileSystemCompat.GetPathCacheKey(Path.Combine(path ?? string.Empty, branch));
                // Length-prefix each candidate so root boundaries cannot be ambiguous.
                key.Append(fullPath.Length).Append(':').Append(fullPath).Append(';');
            }
            return key.ToString();
        }

        /// <summary>
        /// Search an array of paths for a file. Paths must be in search sequence.
        /// No need for trailing "\" on path or leading "\" on branch parameter.
        /// </summary>
        /// <param name="pathArray">2 or more folders, e.g. "D:\MSTS", E:\OR"</param>
        /// <param name="branch">a filename possibly prefixed by a folder, e.g. "folder\file.ext"</param>
        /// <returns>null or the full file path of the first file found</returns>
        public static string GetFileFromFolders(string[] pathArray, string branch)
        {
            if (branch == null) return null;

            var requestKey = GetRequestKey(pathArray, branch);
            if (MissingRequests.ContainsKey(requestKey))
                return null;

            foreach (var path in pathArray)
            {
                if (path != null)
                {
                    var fullPath = FileSystemCompat.ResolvePath(Path.Combine(path, branch));
                    if (FileSystemCompat.FileExists(fullPath))
                        return fullPath;
                }
            }
            // Only the thread that first registers this complete request emits the warning.
            if (MissingRequests.TryAdd(requestKey, 0))
                Trace.TraceWarning("File {0} missing from {1}", branch, pathArray[0]);
            return null;
        }
    }
}
