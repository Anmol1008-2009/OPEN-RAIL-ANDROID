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
        public int ScannedConsists;
        public int InstalledStock;
    }

    // .con rolling-stock block:  EngineData ( "Name" "Folder" )  /  WagonData ( Name Folder )
    // Each token is either a quoted string or a bare run of non-space, non ')' characters.
    // Group 1 = kind, Group 2 = name token, Group 3 = folder token.
    private static readonly Regex StockBlock = new(
        @"(Engine|Wagon|Eot)Data\s*\(\s*(""[^""]*""|[^\s)]+)\s+(""[^""]*""|[^\s)]+)\s*\)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Scan consists against the installed trainsets. Never writes anything.</summary>
    public static Report Scan(IReadOnlyList<string> contentRoots, IReadOnlyList<string> consistFiles)
    {
        var report = new Report();
        var inventory = BuildInventory(contentRoots);
        report.InstalledStock = inventory.Count;

        foreach (var con in consistFiles)
        {
            report.ScannedConsists++;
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
                    var fix = SuggestReplacement(problem, inventory, contentRoots);
                    if (fix != null) report.Fixes.Add(fix);
                }
            }
            catch { /* a malformed .con is simply skipped */ }
        }
        return report;
    }

    /// <summary>
    /// Apply the proposed substitutions in-place. Each touched .con is backed up to .bak first.
    /// Returns the number of files repaired.
    /// </summary>
    public static int ApplyRepairs(Report report)
    {
        var byFile = report.Fixes.GroupBy(f => f.Problem.ConsistPath, StringComparer.OrdinalIgnoreCase);
        int repaired = 0;
        foreach (var group in byFile)
        {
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
        return repaired;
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
    private static string QuoteLike(string originalTok, string bareValue)
        => originalTok.StartsWith("\"") ? "\"" + bareValue + "\"" : bareValue;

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

    private static List<StockItem> BuildInventory(IReadOnlyList<string> contentRoots)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<StockItem>();
        foreach (var root in contentRoots)
        {
            string trainsetDir;
            try { trainsetDir = FileSystemCompat.ResolvePath(IOPath.Combine(root, "TRAINS", "TRAINSET")); }
            catch { continue; }
            if (!Directory.Exists(trainsetDir)) continue;
            foreach (var folder in SafeEnumerateDirectories(trainsetDir))
            {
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
        }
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

    private static Fix? SuggestReplacement(Problem problem, List<StockItem> inventory, IReadOnlyList<string> contentRoots)
    {
        bool wantEngine = problem.Kind == "Engine";
        string targetStandard = StandardOf(problem.Folder + " " + problem.Name);

        StockItem? best = null; int bestScore = 0; string bestWhy = "";
        foreach (var item in inventory)
        {
            if (item.IsEngine != wantEngine) continue;
            if (string.Equals(item.Folder, problem.Folder, StringComparison.OrdinalIgnoreCase)
                && string.Equals(item.Name, problem.Name, StringComparison.OrdinalIgnoreCase)) continue;

            int score = ScoreMatch(problem.Folder + " " + problem.Name, item.Folder + " " + item.Name, targetStandard, StandardOf(item.Folder + " " + item.Name));
            if (score <= 0) continue;
            if (score > bestScore) { bestScore = score; best = item; bestWhy = DescribeMatch(item, targetStandard); }
        }

        if (best == null) return null;
        if (!ResolveStock(contentRoots, best.Folder, best.Name, best.IsEngine)) return null;
        return new Fix(problem, best, bestScore, bestWhy);
    }

    private static int ScoreMatch(string missingText, string candidateText, string missingStd, string candStd)
    {
        // Hard rule: never mix LHB with ICF (or any two different known standards).
        if (missingStd.Length > 0 && candStd.Length > 0 && !string.Equals(missingStd, candStd, StringComparison.OrdinalIgnoreCase))
            return -1;

        int score = 0;
        var a = Tokens(missingText);
        var b = Tokens(candidateText);
        score += a.Intersect(b, StringComparer.OrdinalIgnoreCase).Count() * 10;

        string ca = Compress(missingText), cb = Compress(candidateText);
        if (ca.Length >= 3 && cb.Length >= 3 && (ca.Equals(cb, StringComparison.OrdinalIgnoreCase) || ca.Contains(cb) || cb.Contains(ca)))
            score += 25; // strong family match (WAP4 ~ WAP-4 ~ WAP4V1)

        if (missingStd.Length > 0 && string.Equals(missingStd, candStd, StringComparison.OrdinalIgnoreCase))
            score += 15; // same coach standard (LHB/ICF/...)

        return score;
    }

    private static string DescribeMatch(StockItem item, string std)
    {
        if (std.Length > 0 && string.Equals(std, StandardOf(item.Folder + " " + item.Name), StringComparison.OrdinalIgnoreCase))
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
}
