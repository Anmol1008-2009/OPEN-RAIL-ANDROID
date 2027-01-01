// COPYRIGHT 2027 by the Open Rails Android Port contributors.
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
// Consist Replacer engine: scans the consists and the installed trainsets, finds rolling
// stock a consist references but the user does not own (missing .eng/.wag), and proposes a
// compatible substitute from what IS installed. Patching rewrites only the EngineData /
// WagonData tokens in-place (everything else in the .con is preserved) and keeps a .bak copy
// first. Scan() is read-only and never touches the disk.

#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using ORTS.Common;
using System.Threading.Tasks;
using IOPath = System.IO.Path;

namespace Orts.Android;

internal static class ConsistReplacer
{
    internal sealed record StockItem(string Folder, string Name, bool IsEngine, string FilePath);

    internal sealed record Problem(
        string ConsistPath,
        int WagonIndex,          // 0-based order within the consist
        string Kind,             // "Engine" | "Wagon"
        string Folder,
        string Name,
        string Reason);

    internal sealed record Fix(Problem Problem, StockItem Replacement, int Score, string Why);

    internal sealed class Report
    {
        public readonly List<Problem> Problems = new();
        public readonly List<Fix> Fixes = new();
        // Ranked compatible replacements per Problem (parallel index). Candidates[i] may be empty
        // (no compatible stock installed). Candidates[i][0] is the auto pick; manual mode lets the
        // user choose any entry (or skip). Inspired by Railverse's preview_con_replacements flow.
        public readonly List<List<StockItem>> Candidates = new();
        // Full installed-stock snapshot from the scan — powers the "replace leftovers with ANY
        // locomotive/coach" last-resort fallback (BuildAnyChoices). Copied along when a Report is
        // filtered down to leftovers, so the fallback always has stock to draw from.
        public List<StockItem> Inventory = new();
        public int ScannedConsists;
        public int InstalledStock;
    }

    // .con rolling-stock block:  EngineData ( "Name" "Folder" )  /  WagonData ( Name Folder )
    // Each token is either a quoted string or a bare run of non-space, non ')' characters.
    // Group 1 = kind, Group 2 = name token, Group 3 = folder token.
    private static readonly Regex StockBlock = new(
        @"(Engine|Wagon|Eot)Data\s*\(\s*(""[^""]*""|[^\s)]+)\s+(""[^""]*""|[^\s)]+)\s*\)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Scan consists against the installed trainsets. Never writes anything.
    /// The optional <paramref name="progress"/> receives (percent 0-100, status text); it exists so
    /// the launcher can drive the Dynamic-Island pill while the scan runs on a background thread.
    /// NEVER call Scan on the UI thread: inventorying a large trainset tree (multi-GB folders,
    /// thousands of files) can take tens of seconds and would ANR the launcher.</summary>
    public static Report Scan(IReadOnlyList<string> contentRoots, IReadOnlyList<string> consistFiles, Action<int, string>? progress = null)
    {
        var report = new Report();
        progress?.Invoke(0, "Inventorying installed trainsets…");
        var inventory = BuildInventory(contentRoots, progress);
        report.InstalledStock = inventory.Count;
        report.Inventory = inventory;

        int total = consistFiles.Count;
        for (int ci = 0; ci < total; ci++)
        {
            var con = consistFiles[ci];
            report.ScannedConsists++;
            progress?.Invoke(40 + (int)(59.0 * ci / Math.Max(1, total)), $"Scanning consist {ci + 1}/{total}…");
            try
            {
                if (!File.Exists(con)) continue;
                var wagons = ParseConsist(con);
                for (int i = 0; i < wagons.Count; i++)
                {
                    var (kind, name, folder) = wagons[i];
                    if (kind == "Eot") continue; // EOTs live in orts_eot; out of scope for V1
                    if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(folder)) continue;
                    if (ResolveStock(contentRoots, folder, name, kind == "Engine")) continue; // present -> fine
                    var problem = new Problem(con, i, kind, folder, name,
                        $"missing {(kind == "Engine" ? "locomotive" : "coach")} ({folder}/{name})");
                    report.Problems.Add(problem);
                    var cands = GetCandidates(inventory, problem, contentRoots, 8);
                    report.Candidates.Add(cands);
                    if (cands.Count > 0)
                        report.Fixes.Add(new Fix(problem, cands[0], 0, DescribeMatch(cands[0], problem)));
                }
            }
            catch { /* a malformed .con is simply skipped */ }
        }
        progress?.Invoke(100, "Scan complete");
        return report;
    }

    /// <summary>Auto mode: apply each problem's top-ranked candidate. Backs up every touched .con to .bak.</summary>
    public static int ApplyRepairs(Report report, Action<int, string>? progress = null)
        => ApplyRepairs(report, null, progress);

    /// <summary>
    /// Apply replacements in-place. When <paramref name="manualChoices"/> is null (auto mode) each
    /// problem's top candidate (report.Fixes) is used. Otherwise manual mode: the dictionary maps
    /// problem index -> chosen StockItem (a missing key or null value means "skip this one"). Every
    /// touched .con is backed up to .bak first. Returns the number of files repaired.
    /// </summary>
    public static int ApplyRepairs(Report report, Dictionary<int, StockItem?>? manualChoices, Action<int, string>? progress = null)
    {
        List<Fix> effective;
        if (manualChoices == null)
        {
            effective = report.Fixes;
        }
        else
        {
            effective = new List<Fix>();
            for (int i = 0; i < report.Problems.Count; i++)
                if (manualChoices.TryGetValue(i, out var sel) && sel != null)
                    effective.Add(new Fix(report.Problems[i], sel, 0, DescribeMatch(sel, report.Problems[i])));
        }

        var groups = effective.GroupBy(f => f.Problem.ConsistPath, StringComparer.OrdinalIgnoreCase).ToList();
        int repaired = 0;
        for (int gi = 0; gi < groups.Count; gi++)
        {
            var group = groups[gi];
            progress?.Invoke((int)(100.0 * gi / Math.Max(1, groups.Count)), $"Patching consist {gi + 1}/{groups.Count}…");
            try
            {
                string path = group.Key;
                if (!File.Exists(path)) continue;
                string text = ReadConsist(path, out Encoding enc);
                var fixesByIndex = group.ToDictionary(f => f.Problem.WagonIndex, f => f);
                string updated = ReplaceBlocks(text, fixesByIndex);
                if (!string.Equals(updated, text, StringComparison.Ordinal))
                {
                    string bak = path + ".bak";
                    if (!File.Exists(bak)) File.Copy(path, bak);
                    WriteConsist(path, updated, enc);
                    repaired++;
                }
            }
            catch { /* skip a file we cannot patch */ }
        }
        progress?.Invoke(100, "Repair complete");
        return repaired;
    }

    /// <summary>
    /// Last-resort "anything that drives" choices (user-facing disclaimer applies): every problem
    /// gets the FIRST matching-role stock from the scan inventory — any locomotive for missing
    /// locomotives; for missing coaches, any IR coach-category wagon first, else any wagon. This is
    /// deliberately NOT similarity-matched: the point is to make the consist runnable even when no
    /// good substitute exists. Problems keep a null choice only when the inventory has no stock of
    /// that role at all. Feed the result to ApplyRepairs(report, choices, …).
    /// </summary>
    public static Dictionary<int, StockItem?> BuildAnyChoices(Report report)
    {
        StockItem? anyEngine = null, anyCoach = null, anyWagon = null;
        foreach (var s in report.Inventory)
        {
            if (s.IsEngine)
            {
                anyEngine ??= s;
            }
            else
            {
                anyWagon ??= s;
                if (CoachCategory(s.Folder, s.Name).Length > 0) anyCoach ??= s;
            }
        }

        var choices = new Dictionary<int, StockItem?>();
        for (int i = 0; i < report.Problems.Count; i++)
        {
            var prob = report.Problems[i];
            if (prob.Kind == "Engine")
                choices[i] = anyEngine;
            else
                choices[i] = anyCoach ?? anyWagon;
        }
        return choices;
    }

    private static string ReplaceBlocks(string text, Dictionary<int, Fix> fixesByIndex)
    {
        int idx = -1;
        return StockBlock.Replace(text, m =>
        {
            idx++;
            if (!fixesByIndex.TryGetValue(idx, out var fix)) return m.Value;
            string kind = m.Groups[1].Value;        // Engine | Wagon
            string nameTok = m.Groups[2].Value;      // quoted or bare
            string folderTok = m.Groups[3].Value;
            // Index-drift guard: only patch if this block really is the wagon we diagnosed.
            if (!string.Equals(Unquote(nameTok), fix.Problem.Name, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(Unquote(folderTok), fix.Problem.Folder, StringComparison.OrdinalIgnoreCase))
                return m.Value;
            string newName = fix.Replacement.Name.Replace("\"", "");
            string newFolder = fix.Replacement.Folder.Replace("\"", "");
            return $"{kind}Data ( {QuoteLike(nameTok, newName)} {QuoteLike(folderTok, newFolder)} )";
        });
    }

    private static string Unquote(string tok) => tok.StartsWith("\"") ? tok.Trim('"') : tok;
    // Always quote when the value contains whitespace or parens — regardless of how the ORIGINAL
    // token was written. Writing a multi-word folder ("BGPro - BCNHL Wagons") into a bare-token
    // slot produces "KindData ( name BGPro - BCNHL Wagons )", and the game's STF parser dies on
    // the '-' (")" not found - instead found "-"), killing activity loads. This bit us in
    // v0.6.17 when replacements with spaced folder names landed in bare-token blocks.
    private static string QuoteLike(string originalTok, string bareValue)
    {
        foreach (var ch in bareValue)
            if (char.IsWhiteSpace(ch) || ch == '(' || ch == ')')
                return "\"" + bareValue + "\"";
        return originalTok.StartsWith("\"") ? "\"" + bareValue + "\"" : bareValue;
    }

    private static List<(string Kind, string Name, string Folder)> ParseConsist(string conPath)
    {
        var list = new List<(string, string, string)>();
        string text = ReadConsist(conPath, out _);
        foreach (Match m in StockBlock.Matches(text))
            list.Add((m.Groups[1].Value, Unquote(m.Groups[2].Value), Unquote(m.Groups[3].Value)));
        return list;
    }

    // .con files are variously UTF-16LE (with BOM, as the Consist Builder writes), UTF-8, or
    // plain ASCII — exactly why the game's STFReader uses BOM-detecting StreamReader. Mirror that:
    // detect the encoding from the BOM so scanning never misreads a file, and re-write with the
    // SAME encoding + BOM so a patched .con stays byte-compatible with what the game expects.
    private static string ReadConsist(string path, out Encoding encoding)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        { encoding = Encoding.Unicode; return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2); }
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        { encoding = Encoding.BigEndianUnicode; return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2); }
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        { encoding = new UTF8Encoding(true); return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3); }
        encoding = new UTF8Encoding(false);
        return Encoding.UTF8.GetString(bytes);
    }

    private static void WriteConsist(string path, string text, Encoding encoding)
    {
        byte[] preamble = encoding.GetPreamble();
        byte[] body = encoding.GetBytes(text);
        var all = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, all, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, all, preamble.Length, body.Length);
        File.WriteAllBytes(path, all);
    }

    private static bool ResolveStock(IReadOnlyList<string> contentRoots, string folder, string name, bool isEngine)
    {
        string ext = isEngine ? ".eng" : ".wag";
        foreach (var root in contentRoots)
        {
            try
            {
                var raw = IOPath.Combine(root, "TRAINS", "TRAINSET", folder, name + ext);
                if (File.Exists(FileSystemCompat.ResolvePath(raw))) return true;
            }
            catch { }
        }
        return false;
    }

    private static List<StockItem> BuildInventory(IReadOnlyList<string> contentRoots, Action<int, string>? progress)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<StockItem>();

        // Collect every trainset folder first (cheap metadata), then walk files with progress
        // reports so the caller can show a live percentage.
        var trainsetDirs = new List<string>();
        foreach (var root in contentRoots)
        {
            try
            {
                var trainsetDir = FileSystemCompat.ResolvePath(IOPath.Combine(root, "TRAINS", "TRAINSET"));
                if (!Directory.Exists(trainsetDir)) continue;
                trainsetDirs.AddRange(SafeEnumerateDirectories(trainsetDir));
            }
            catch { }
        }

        int dirCount = trainsetDirs.Count;
        for (int i = 0; i < dirCount; i++)
        {
            if ((i & 7) == 0)
                progress?.Invoke((int)(40.0 * i / Math.Max(1, dirCount)), $"Inventorying trainsets {i + 1}/{dirCount}…");
            string folder = trainsetDirs[i];
            string folderName = IOPath.GetFileName(folder);
            foreach (var file in SafeEnumerateFiles(folder))
            {
                string ext = IOPath.GetExtension(file).ToLowerInvariant();
                if (ext != ".eng" && ext != ".wag") continue;
                string name = IOPath.GetFileNameWithoutExtension(file);
                if (!seen.Add(folderName + "/" + name + ext)) continue;
                list.Add(new StockItem(folderName, name, ext == ".eng", file));
            }
        }
        progress?.Invoke(40, "Inventory complete");
        return list;
    }

    private static IEnumerable<string> SafeEnumerateDirectories(string path)
    {
        try { return Directory.EnumerateDirectories(path).ToList(); } catch { return Array.Empty<string>(); }
    }
    private static IEnumerable<string> SafeEnumerateFiles(string path)
    {
        try { return Directory.EnumerateFiles(path).ToList(); } catch { return Array.Empty<string>(); }
    }

    /// <summary>
    /// IR coach category from folder+name (inspired by Railverse's vg_mapper / con_replacer keyword
    /// rules, written fresh). Conservative, most-specific-first so ambiguous short codes can't
    /// misfire. Returns "" when the stock isn't a recognisable IR coach type (e.g. locomotives).
    /// </summary>
    private static string CoachCategory(string folder, string name)
    {
        string s = (folder + " " + name).ToUpperInvariant();
        if (Any(s, "EOG", "LPR", "GENERATOR", "POWER_CAR")) return "EOG";
        if (Any(s, "SLR", "LDS", "SLRD")) return "SLR";                                  // guard/brake van, before SL
        if (Any(s, "HUMSAFAR")) return "3E";
        if (Any(s, "AC_3_TIER_ECONOMY", "3_TIER_ECONOMY", "THIRD_AC")) return "3E";
        if (Any(s, "HCPV", "PARCEL", "VPU", "LUGGAGE", "BAGGAGE")) return "HCPV";
        if (Any(s, "PANTRY", "DINING")) return "PC";
        if (Any(s, "AC_FIRST_CUM", "AC12")) return "HA";
        if (Any(s, "AC_3_TIER", "3_TIER", "3AC", "AC3", "3A", "3T_")) return "3A";
        if (Any(s, "AC_2_TIER", "2_TIER", "2AC", "AC2", "2A", "AC2WW")) return "2A";
        if (Any(s, "AC_FIRST", "FIRST_AC", "AC1", "1A", "_FC")) return "1A";
        if (Any(s, "SLEEPER", "SLP")) return "SL";
        if (Any(s, "VISTADOME")) return "EV";
        if (Any(s, "ANUBHUTI")) return "EA";
        if (Any(s, "EXEC", "CHAIRCAR_AC_FIRST")) return "EC";
        if (Any(s, "CHAIRCAR", "CHAIR_CAR")) return "CC";
        if (Any(s, "SECONDCLASS", "SECOND_CLASS", "UNRESERVED", "GSDD", "GENERAL")) return "GEN";
        return "";
    }

    private static bool Any(string s, params string[] keys)
    {
        foreach (var k in keys) if (s.Contains(k, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>
    /// Ranked compatible replacements for a missing item (best first). Role-locked (engine→engine,
    /// coach→coach), never mixes LHB/ICF, and prefers same IR coach category + family + standard.
    /// Only returns items that truly resolve on disk.
    /// </summary>
    private static List<StockItem> GetCandidates(List<StockItem> inventory, Problem problem, IReadOnlyList<string> contentRoots, int max)
    {
        bool wantEngine = problem.Kind == "Engine";
        string missingText = problem.Folder + " " + problem.Name;
        string missingStd = StandardOf(missingText);
        string missingCat = CoachCategory(problem.Folder, problem.Name);
        string missingBase = BaseName(problem.Name);

        var scored = new List<(StockItem item, int score)>();
        foreach (var item in inventory)
        {
            if (item.IsEngine != wantEngine) continue;
            if (string.Equals(item.Folder, problem.Folder, StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.Name, problem.Name, StringComparison.OrdinalIgnoreCase)) continue;
            int score = ScoreMatch(missingText, item.Folder + " " + item.Name, missingStd, StandardOf(item.Folder + " " + item.Name),
                missingCat, CoachCategory(item.Folder, item.Name), missingBase, BaseName(item.Name));
            if (score <= 0) continue;
            scored.Add((item, score));
        }

        var ok = new List<StockItem>();
        foreach (var it in scored.OrderByDescending(x => x.score).Select(x => x.item))
        {
            if (ResolveStock(contentRoots, it.Folder, it.Name, it.IsEngine)) ok.Add(it);
            if (ok.Count >= max) break;
        }
        return ok;
    }

    private static int ScoreMatch(string missingText, string candidateText, string missingStd, string candStd,
        string missingCat, string candCat, string missingBase, string candBase)
    {
        // Hard rule: never mix LHB with ICF (or any two different known standards).
        if (missingStd.Length > 0 && candStd.Length > 0 && !string.Equals(missingStd, candStd, StringComparison.OrdinalIgnoreCase))
            return -1;

        int score = 0;
        // Same-class base match with AI/player variant tokens stripped: WAP4_AI ≡ WAP4, WAP-4 ≡ WAP4.
        // A consist's AI variant and the user's plain model are the same class, so this ranks the
        // plain model to the top of the candidate list (auto mode replaces it directly).
        if (missingBase.Length >= 3 && string.Equals(missingBase, candBase, StringComparison.OrdinalIgnoreCase))
            score += 40;
        else if (missingBase.Length >= 3 && candBase.Length >= 3
            && (missingBase.Contains(candBase, StringComparison.OrdinalIgnoreCase) || candBase.Contains(missingBase, StringComparison.OrdinalIgnoreCase)))
            score += 12;
        // IR coach category (3A/SLR/EOG/…): strong preference; mild penalty when both known but different.
        if (missingCat.Length > 0 && candCat.Length > 0)
            score += string.Equals(missingCat, candCat, StringComparison.OrdinalIgnoreCase) ? 30 : -10;
        // Same coach standard (LHB/ICF/…).
        if (missingStd.Length > 0 && string.Equals(missingStd, candStd, StringComparison.OrdinalIgnoreCase))
            score += 15;
        // Token overlap (model family words).
        score += Tokens(missingText).Intersect(Tokens(candidateText), StringComparer.OrdinalIgnoreCase).Count() * 10;
        // Compressed family match (WAP4 ~ WAP-4 ~ WAP4V1).
        string ca = Compress(missingText), cb = Compress(candidateText);
        if (ca.Length >= 3 && cb.Length >= 3 && (ca.Equals(cb, StringComparison.OrdinalIgnoreCase) || ca.Contains(cb) || cb.Contains(ca)))
            score += 25;

        return score;
    }

    /// <summary>Public one-liner for the UI: why this replacement fits (category / standard / family).</summary>
    public static string DescribeReplacement(Problem problem, StockItem item) => DescribeMatch(item, problem);

    private static string DescribeMatch(StockItem item, Problem problem)
    {
        string cat = CoachCategory(item.Folder, item.Name);
        string std = StandardOf(item.Folder + " " + item.Name);
        string pcat = CoachCategory(problem.Folder, problem.Name);
        if (cat.Length > 0 && string.Equals(cat, pcat, StringComparison.OrdinalIgnoreCase))
            return (std.Length > 0 ? std + " · " : "") + cat + " coach — same class";
        // AI/player variant equivalence: WAP4_AI ≡ WAP4 (same class, plain model owned).
        string bItem = BaseName(item.Name), bProb = BaseName(problem.Name);
        if (bItem.Length >= 3 && string.Equals(bItem, bProb, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(item.Name, problem.Name, StringComparison.OrdinalIgnoreCase))
            return $"same class as your {item.Name} ({problem.Name} is a variant of it)";
        if (std.Length > 0 && string.Equals(std, StandardOf(problem.Folder + " " + problem.Name), StringComparison.OrdinalIgnoreCase))
            return $"same family + {std} standard";
        return "compatible " + (item.IsEngine ? "locomotive" : "coach");
    }

    private static string StandardOf(string text)
    {
        string s = text.ToUpperInvariant();
        if (s.Contains("LHB")) return "LHB";
        if (s.Contains("ICF")) return "ICF";
        if (s.Contains("BCOKO") || s.Contains("BKCO")) return "BCoKo";
        return "";
    }

    private static HashSet<string> Tokens(string text)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match word in Regex.Matches(text, "[A-Za-z0-9]+"))
            if (word.Value.Length >= 2) set.Add(word.Value);
        return set;
    }

    private static string Compress(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToUpperInvariant(ch));
        return sb.ToString();
    }

    /// <summary>
    /// Base model name with AI/player variant tokens stripped and separators folded away, so
    /// WAP4_AI, WAP-4-AI and "WAP4 Player" all collapse to WAP4. A downloaded activity often
    /// references the AI variant of a loco the user owns in plain form — same class, so the
    /// plain model is a valid replacement. Variant tokens are dropped wherever they appear
    /// (prefix or suffix); at least one name token always survives.
    /// </summary>
    private static string BaseName(string name)
    {
        string s = name.ToUpperInvariant().Replace('-', ' ').Replace('_', ' ').Replace('.', ' ');
        var sb = new StringBuilder(name.Length);
        foreach (var word in s.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (IsVariantToken(word)) continue;
            foreach (var ch in word)
                if (char.IsLetterOrDigit(ch)) sb.Append(ch);
        }
        return sb.ToString();
    }

    private static bool IsVariantToken(string word) =>
        word is "AI" or "AIs" or "AI1" or "AI2" or "AI3" or "AI4"
            or "PLAYER" or "PLAYERS" or "P1" or "P2" or "P3" or "P4";
}

/// <summary>
/// Runs consist scan/repair on a background thread so the launcher UI can never ANR
/// (inventorying a large trainset tree takes tens of seconds). Progress is surfaced through
/// the same Dynamic-Island pill TS-01/TS-02 use, throttled to ~5 updates/second.
/// StateChanged fires from the background thread; subscribers must marshal to the UI thread.
/// </summary>
internal static class ConsistRepairJob
{
    public static volatile bool IsRunning;
    public static volatile int Percent;
    public static volatile string StatusText = "Idle";
    public static event Action? StateChanged;

    static long _lastPushMs;

    static void PushProgress(int pct, string status)
    {
        Percent = Math.Clamp(pct, 0, 100);
        StatusText = status;
        long now = Environment.TickCount64;
        if (pct >= 100 || now - _lastPushMs >= 200)
        {
            _lastPushMs = now;
            StateChanged?.Invoke();
        }
    }

    public static void RunScan(IReadOnlyList<string> roots, IReadOnlyList<string> consists, Action<ConsistReplacer.Report?> onCompleted)
    {
        if (IsRunning) return;
        IsRunning = true;
        Percent = 0;
        StatusText = "Starting scan…";
        StateChanged?.Invoke();
        Task.Run(() =>
        {
            ConsistReplacer.Report? report = null;
            try
            {
                report = ConsistReplacer.Scan(roots, consists, PushProgress);
            }
            catch
            {
                report = null;
            }
            finally
            {
                IsRunning = false;
                Percent = 100;
                StatusText = report == null ? "Scan failed" : "Scan complete";
                StateChanged?.Invoke();
            }
            onCompleted(report);
        });
    }

    public static void RunApply(ConsistReplacer.Report report, Action<int> onCompleted)
        => RunApply(report, null, onCompleted);

    public static void RunApply(ConsistReplacer.Report report, Dictionary<int, ConsistReplacer.StockItem?>? manualChoices, Action<int> onCompleted)
    {
        if (IsRunning) return;
        IsRunning = true;
        Percent = 0;
        StatusText = "Applying repairs…";
        StateChanged?.Invoke();
        Task.Run(() =>
        {
            int repaired = 0;
            try
            {
                repaired = ConsistReplacer.ApplyRepairs(report, manualChoices, PushProgress);
            }
            catch
            {
                repaired = 0;
            }
            finally
            {
                IsRunning = false;
                Percent = 100;
                StatusText = "Repair complete";
                StateChanged?.Invoke();
            }
            onCompleted(repaired);
        });
    }
}
