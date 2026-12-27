#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Orts.Formats.Msts;
using Orts.Parsers.Msts;
using ORTS.Common;
using Color = Android.Graphics.Color;
using IOPath = System.IO.Path;

namespace Orts.Android;

internal readonly record struct ConsistSummary(
    string DisplayName,
    int VehicleCount,
    int LocoCount,
    int WagonCount,
    float TotalLengthM,
    float TotalMassTonnes,
    bool HasLengthMetrics,
    bool HasMassMetrics)
{
    public string FormatCounts()
    {
        if (VehicleCount <= 0) return "No vehicles";
        return $"{VehicleCount} veh ({LocoCount}L + {WagonCount}W)";
    }

    public string FormatLengthAndMass()
    {
        if (VehicleCount <= 0) return "—";
        string len = HasLengthMetrics && TotalLengthM > 0f ? $"{TotalLengthM:F1} m" : "? m";
        string mass = HasMassMetrics && TotalMassTonnes > 0f ? $"{TotalMassTonnes:F0} t" : "? t";
        return $"{len} • {mass}";
    }
}

internal readonly record struct RollingStockSpec(
    float LengthM,
    float MassKg,
    bool HasLength,
    bool HasMass);

/// <summary>
/// Thread-safe cached helpers for computing consist vehicle counts, total length, total mass,
/// activity player consist resolution, and route thumbnail bitmaps/drawables without starting a simulator.
/// </summary>
internal sealed class ConsistMetricsCache
{
    private const float FallbackVehicleLengthM = 20f;
    private readonly object _lock = new();
    private readonly Dictionary<string, RollingStockSpec> _stockCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ConsistSummary> _consistCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> _stockPathIndex = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Bitmap?> _routeThumbCache = new(StringComparer.OrdinalIgnoreCase);

    public void ClearAll()
    {
        lock (_lock)
        {
            _stockCache.Clear();
            _consistCache.Clear();
            _stockPathIndex.Clear();
            foreach (var bmp in _routeThumbCache.Values)
            {
                try { bmp?.Dispose(); } catch { }
            }
            _routeThumbCache.Clear();
        }
    }

    public bool TryGetCachedConsistSummary(string conPath, out ConsistSummary summary)
    {
        lock (_lock)
            return _consistCache.TryGetValue(conPath, out summary);
    }

    public ConsistSummary GetOrComputeConsistSummary(string conPath, IReadOnlyList<string> contentRoots, string? fallbackDisplayName = null)
    {
        if (string.IsNullOrWhiteSpace(conPath))
            return new ConsistSummary(fallbackDisplayName ?? "—", 0, 0, 0, 0f, 0f, false, false);

        lock (_lock)
        {
            if (_consistCache.TryGetValue(conPath, out var cached))
                return cached;
        }

        ConsistSummary computed = ComputeConsistSummaryUncached(conPath, contentRoots, fallbackDisplayName);
        lock (_lock)
        {
            _consistCache[conPath] = computed;
        }
        return computed;
    }

    public ConsistSummary ComputeBuilderSummary(IEnumerable<(string FilePath, bool IsEngine)> vehicles)
    {
        int total = 0;
        int locos = 0;
        float totalLen = 0f;
        float totalKg = 0f;
        bool anyLen = false;
        bool anyMass = false;

        foreach (var (filePath, isEngine) in vehicles)
        {
            total++;
            if (isEngine) locos++;
            var spec = ReadStockSpecCached(filePath);
            if (spec.HasLength)
            {
                totalLen += spec.LengthM;
                anyLen = true;
            }
            else
            {
                totalLen += FallbackVehicleLengthM;
            }

            if (spec.HasMass)
            {
                totalKg += spec.MassKg;
                anyMass = true;
            }
        }

        return new ConsistSummary(
            "Custom Consist",
            total,
            locos,
            total - locos,
            totalLen,
            totalKg / 1000f,
            anyLen,
            anyMass);
    }

    private ConsistSummary ComputeConsistSummaryUncached(string conPath, IReadOnlyList<string> contentRoots, string? fallbackName)
    {
        string baseName = IOPath.GetFileNameWithoutExtension(conPath) ?? "Consist";
        try
        {
            var resolvedCon = FileSystemCompat.ResolvePath(conPath);
            var inferredRoot = IOPath.GetDirectoryName(IOPath.GetDirectoryName(IOPath.GetDirectoryName(resolvedCon))) ?? string.Empty;

            var cf = new ConsistFile(resolvedCon, false);
            string displayName = string.IsNullOrWhiteSpace(cf.Name) ? (fallbackName ?? baseName) : cf.Name.Trim();
            var list = cf.Train?.TrainCfg?.WagonList;
            if (list == null || list.Count == 0)
                return new ConsistSummary(displayName, 0, 0, 0, 0f, 0f, false, false);

            int locos = 0;
            float totalLen = 0f;
            float totalKg = 0f;
            bool anyLen = false;
            bool anyMass = false;

            foreach (var w in list)
            {
                if (w.IsEngine) locos++;
                string? stockPath = ResolveStockFilePath(w.Folder, w.Name, w.IsEngine, inferredRoot, contentRoots);
                if (stockPath != null)
                {
                    var spec = ReadStockSpecCached(stockPath);
                    if (spec.HasLength)
                    {
                        totalLen += spec.LengthM;
                        anyLen = true;
                    }
                    else
                    {
                        totalLen += FallbackVehicleLengthM;
                    }
                    if (spec.HasMass)
                    {
                        totalKg += spec.MassKg;
                        anyMass = true;
                    }
                }
                else
                {
                    totalLen += FallbackVehicleLengthM;
                }
            }

            return new ConsistSummary(
                displayName,
                list.Count,
                locos,
                list.Count - locos,
                totalLen,
                totalKg / 1000f,
                anyLen,
                anyMass);
        }
        catch
        {
            try
            {
                var text = ReadMstsText(conPath);
                var name = ExtractMstsQuotedValue(text, "Name");
                if (string.IsNullOrWhiteSpace(name)) name = fallbackName ?? baseName;
                int locos = Regex.Matches(text, @"\bEngine\s*\(", RegexOptions.IgnoreCase).Count;
                int wagons = Regex.Matches(text, @"\bWagon\s*\(", RegexOptions.IgnoreCase).Count;
                int total = locos + wagons;
                return new ConsistSummary(name, total, locos, wagons, total * FallbackVehicleLengthM, 0f, false, false);
            }
            catch
            {
                return new ConsistSummary(fallbackName ?? baseName, 0, 0, 0, 0f, 0f, false, false);
            }
        }
    }

    private string? ResolveStockFilePath(string? folder, string? name, bool isEngine, string inferredRoot, IReadOnlyList<string> contentRoots)
    {
        if (string.IsNullOrWhiteSpace(folder) || string.IsNullOrWhiteSpace(name))
            return null;

        string ext = isEngine ? ".eng" : ".wag";
        string key = $"{folder}/{name}{ext}";
        lock (_lock)
        {
            if (_stockPathIndex.TryGetValue(key, out var hit))
                return hit;
        }

        string? found = null;
        var candidates = new List<string>(contentRoots.Count + 1);
        if (!string.IsNullOrEmpty(inferredRoot)) candidates.Add(inferredRoot);
        foreach (var r in contentRoots)
        {
            if (!string.Equals(r, inferredRoot, StringComparison.OrdinalIgnoreCase))
                candidates.Add(r);
        }

        foreach (var root in candidates)
        {
            try
            {
                var raw = IOPath.Combine(root, "TRAINS", "TRAINSET", folder, name + ext);
                var resolved = FileSystemCompat.ResolvePath(raw);
                if (File.Exists(resolved))
                {
                    found = resolved;
                    break;
                }
            }
            catch { }
        }

        lock (_lock)
        {
            _stockPathIndex[key] = found;
        }
        return found;
    }

    public RollingStockSpec ReadStockSpecCached(string rollingStockPath)
    {
        if (string.IsNullOrWhiteSpace(rollingStockPath))
            return default;

        lock (_lock)
        {
            if (_stockCache.TryGetValue(rollingStockPath, out var cached))
                return cached;
        }

        RollingStockSpec spec = ParseRollingStockSpec(rollingStockPath);
        lock (_lock)
        {
            _stockCache[rollingStockPath] = spec;
        }
        return spec;
    }

    private static RollingStockSpec ParseRollingStockSpec(string path)
    {
        try
        {
            var resolved = FileSystemCompat.ResolvePath(path);
            if (!File.Exists(resolved)) return default;

            float? wagonLen = null;
            float? engineLen = null;
            float? wagonMassKg = null;

            using var stf = new STFReader(resolved, true);
            while (!stf.Eof)
            {
                stf.ReadItem();
                string token = stf.Tree.ToLowerInvariant();
                if (token.EndsWith("wagon(size", StringComparison.Ordinal))
                {
                    stf.MustMatch("(");
                    _ = stf.ReadFloat(STFReader.UNITS.Distance, null);
                    _ = stf.ReadFloat(STFReader.UNITS.Distance, null);
                    float len = stf.ReadFloat(STFReader.UNITS.Distance, null);
                    stf.SkipRestOfBlock();
                    if (float.IsFinite(len) && len > 0f) wagonLen = len;
                }
                else if (token.EndsWith("engine(size", StringComparison.Ordinal))
                {
                    stf.MustMatch("(");
                    _ = stf.ReadFloat(STFReader.UNITS.Distance, null);
                    _ = stf.ReadFloat(STFReader.UNITS.Distance, null);
                    float len = stf.ReadFloat(STFReader.UNITS.Distance, null);
                    stf.SkipRestOfBlock();
                    if (float.IsFinite(len) && len > 0f) engineLen = len;
                }
                else if (token.EndsWith("wagon(mass", StringComparison.Ordinal))
                {
                    float mass = stf.ReadFloatBlock(STFReader.UNITS.Mass, null);
                    if (float.IsFinite(mass) && mass > 0f) wagonMassKg = mass;
                }
            }

            float finalLen = wagonLen ?? engineLen ?? 0f;
            float finalMass = wagonMassKg ?? 0f;
            return new RollingStockSpec(
                finalLen,
                finalMass,
                finalLen > 0f,
                finalMass > 0f);
        }
        catch
        {
            return default;
        }
    }

    /// <summary>
    /// Resolves the player consist (.con) referenced by an Activity's Player_Service_Definition -> ServiceFile.
    /// Returns null cleanly if missing or unreadable.
    /// </summary>
    public string? TryResolveActivityPlayerConsistPath(string actFilePath, IReadOnlyList<string> contentRoots)
    {
        try
        {
            var routeDir = IOPath.GetDirectoryName(IOPath.GetDirectoryName(actFilePath));
            if (string.IsNullOrEmpty(routeDir)) return null;

            var actText = ReadMstsText(actFilePath);
            var m = Regex.Match(actText, @"\bPlayer_Service_Definition\s*\(\s*(?:""([^""]+)""|([^\s\)]+))", RegexOptions.IgnoreCase);
            string srvName = m.Success ? (!string.IsNullOrEmpty(m.Groups[1].Value) ? m.Groups[1].Value : m.Groups[2].Value) : string.Empty;
            if (string.IsNullOrWhiteSpace(srvName)) return null;

            if (!srvName.EndsWith(".srv", StringComparison.OrdinalIgnoreCase))
                srvName += ".srv";

            var srvPath = FileSystemCompat.ResolvePath(IOPath.Combine(routeDir, "SERVICES", srvName));
            if (!File.Exists(srvPath)) return null;

            var sf = new ServiceFile(srvPath);
            if (string.IsNullOrWhiteSpace(sf.Train_Config)) return null;

            var conFile = sf.Train_Config.Trim();
            if (!conFile.EndsWith(".con", StringComparison.OrdinalIgnoreCase))
                conFile += ".con";

            var routeRoot = IOPath.GetDirectoryName(IOPath.GetDirectoryName(routeDir)) ?? string.Empty;
            var roots = new List<string>(contentRoots.Count + 1);
            if (!string.IsNullOrEmpty(routeRoot)) roots.Add(routeRoot);
            foreach (var r in contentRoots)
            {
                if (!string.Equals(r, routeRoot, StringComparison.OrdinalIgnoreCase))
                    roots.Add(r);
            }

            foreach (var r in roots)
            {
                var candidate = FileSystemCompat.ResolvePath(IOPath.Combine(r, "TRAINS", "CONSISTS", conFile));
                if (File.Exists(candidate))
                    return candidate;
            }
        }
        catch { }
        return null;
    }

    public Bitmap? GetOrLoadRouteThumbnail(string routeDir, string? graphicFile, string? loadingScreenFile)
    {
        if (string.IsNullOrEmpty(routeDir)) return null;

        lock (_lock)
        {
            if (_routeThumbCache.TryGetValue(routeDir, out var cached))
                return cached;
        }

        Bitmap? decoded = null;
        try
        {
            var candidates = new List<string>();
            void AddCandidate(string? rel)
            {
                if (string.IsNullOrWhiteSpace(rel)) return;
                var clean = rel.Replace('\\', IOPath.DirectorySeparatorChar).Replace('/', IOPath.DirectorySeparatorChar).Trim();
                candidates.Add(IOPath.Combine(routeDir, clean));
                var stem = IOPath.GetFileNameWithoutExtension(clean);
                if (!string.IsNullOrEmpty(stem))
                {
                    foreach (var ext in new[] { ".png", ".jpg", ".jpeg", ".webp" })
                        candidates.Add(IOPath.Combine(routeDir, stem + ext));
                }
            }

            AddCandidate(graphicFile);
            AddCandidate(loadingScreenFile);
            foreach (var common in new[] { "load.png", "load.jpg", "thumbnail.png", "thumbnail.jpg", "route.png", "route.jpg" })
                candidates.Add(IOPath.Combine(routeDir, common));

            foreach (var rawPath in candidates)
            {
                var ext = IOPath.GetExtension(rawPath).ToLowerInvariant();
                if (ext != ".png" && ext != ".jpg" && ext != ".jpeg" && ext != ".webp" && ext != ".bmp")
                    continue;
                var resolved = FileSystemCompat.ResolvePath(rawPath);
                if (!File.Exists(resolved)) continue;

                var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
                BitmapFactory.DecodeFile(resolved, bounds);
                if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0) continue;

                int sample = 1;
                while (bounds.OutWidth / sample > 320) sample *= 2;
                var opts = new BitmapFactory.Options { InSampleSize = sample };
                decoded = BitmapFactory.DecodeFile(resolved, opts);
                if (decoded != null) break;
            }
        }
        catch { decoded = null; }

        lock (_lock)
        {
            _routeThumbCache[routeDir] = decoded;
        }
        return decoded;
    }

    public static Drawable CreateRouteBadgeDrawable(Context ctx, string routeName, bool electrified)
    {
        int hash = Math.Abs(routeName?.GetHashCode() ?? 0);
        string[] paletteStarts = { "#0F2942", "#1A2E44", "#272442", "#1B3330", "#33241D" };
        string[] paletteEnds = { "#1E4D72", "#0C4A6E", "#4338CA", "#0F5132", "#7C2D12" };
        int p = hash % paletteStarts.Length;

        var gd = new GradientDrawable(
            GradientDrawable.Orientation.TlBr,
            new[] { Color.ParseColor(paletteStarts[p]).ToArgb(), Color.ParseColor(paletteEnds[p]).ToArgb() });
        gd.SetCornerRadius(LauncherTheme.Dp(ctx, 12));
        gd.SetStroke(LauncherTheme.Dp(ctx, 1), Color.ParseColor(electrified ? LauncherTheme.AccentCyan : LauncherTheme.AccentAmber));
        return gd;
    }

    public static string GetRouteMonogram(string routeName)
    {
        if (string.IsNullOrWhiteSpace(routeName)) return "OR";
        var parts = routeName.Split(new[] { ' ', '-', '_', '/' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2)
            return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[1][0])}";
        return routeName.Length >= 2
            ? routeName.Substring(0, 2).ToUpperInvariant()
            : routeName.ToUpperInvariant();
    }

    public static string ReadMstsText(string path)
    {
        try
        {
            var resolved = FileSystemCompat.ResolvePath(path);
            var bytes = File.ReadAllBytes(resolved);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            return Encoding.UTF8.GetString(bytes);
        }
        catch { return string.Empty; }
    }

    public static string ExtractMstsQuotedValue(string content, string key)
    {
        if (string.IsNullOrEmpty(content)) return string.Empty;
        var m = Regex.Match(content, $@"\b{Regex.Escape(key)}\s*\(\s*""([^""]*)""", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value.Replace("\\n", "\n").Trim() : string.Empty;
    }

    public static string ExtractMstsTokenOrQuotedValue(string content, string key)
    {
        if (string.IsNullOrEmpty(content)) return string.Empty;
        var m = Regex.Match(content, $@"\b{Regex.Escape(key)}\s*\(\s*(?:""([^""]*)""|([^\s\)]+))", RegexOptions.IgnoreCase);
        if (!m.Success) return string.Empty;
        string raw = !string.IsNullOrEmpty(m.Groups[1].Value) ? m.Groups[1].Value : m.Groups[2].Value;
        return raw.Trim();
    }

    private static readonly Regex FastNameRegex = new(@"\bName\s*\(\s*""([^""]*)""", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// Streams an MSTS text file line-by-line to locate the first Name ( "..." ) entry
    /// without allocating the entire file into memory.
    /// </summary>
    public static string ExtractMstsNameFast(string path)
    {
        try
        {
            var resolved = FileSystemCompat.ResolvePath(path);
            using var fs = new FileStream(resolved, FileMode.Open, FileAccess.Read, FileShare.Read, 4096);
            Encoding enc = Encoding.UTF8;
            int b0 = fs.ReadByte();
            int b1 = fs.ReadByte();
            if (b0 == 0xFF && b1 == 0xFE)
                enc = Encoding.Unicode;
            else if (b0 == 0xFE && b1 == 0xFF)
                enc = Encoding.BigEndianUnicode;
            else
                fs.Position = 0;

            using var sr = new StreamReader(fs, enc, detectEncodingFromByteOrderMarks: false, bufferSize: 4096);
            string? line;
            while ((line = sr.ReadLine()) != null)
            {
                if (line.IndexOf("Name", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                var m = FastNameRegex.Match(line);
                if (m.Success)
                    return m.Groups[1].Value.Replace("\\n", "\n").Trim();
            }
        }
        catch { }
        return string.Empty;
    }
}
