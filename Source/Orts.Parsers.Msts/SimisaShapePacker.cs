// COPYRIGHT 2026 Open Rails Android Port contributors.
// Licensed under GPL-3.0-or-later.
//
// TS-01: Pure C# lossless SIMISA@F zlib binary .s shape packer,
// round-trip verifier, backup/restore manager, and dry-run junk scanner.

#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Orts.Parsers.Msts
{
    public enum ShapePackStatus
    {
        Compressed,
        SkippedAlreadyCompressed,
        SkippedNotTextShape,
        SkippedNotSmaller,
        SkippedUnsupported,
        Failed
    }

    public sealed class ShapePackResult
    {
        public string FilePath { get; init; } = "";
        public ShapePackStatus Status { get; init; }
        public long OriginalBytes { get; init; }
        public long NewBytes { get; init; }
        public string Message { get; init; } = "";
        public long SavedBytes => Status == ShapePackStatus.Compressed ? Math.Max(0, OriginalBytes - NewBytes) : 0;
    }

    public sealed class ShapeStats
    {
        public int MatrixCount { get; set; }
        public int SubObjectCount { get; set; }
        public int PointCount { get; set; }
    }

    public sealed class JunkScanResult
    {
        public List<string> Files { get; } = new();
        public long TotalBytes { get; set; }
    }

    public static class SimisaShapePacker
    {
        static readonly byte[] SimisaF = Encoding.ASCII.GetBytes("SIMISA@F");
        static readonly byte[] FourAt = Encoding.ASCII.GetBytes("@@@@");
        static readonly byte[] BinarySubHeader = Encoding.ASCII.GetBytes("JINX0s1b______\r\n");

        static readonly HashSet<string> JunkExtensions = new(StringComparer.OrdinalIgnoreCase)
        {
            ".bak", ".psd", ".tga", ".bmp"
        };

        /// <summary>
        /// Checks whether a file starts with a plain-text uncompressed SIMISA shape header
        /// (UTF-16LE BOM or ASCII), and returns its text content if so.
        /// Returns false for already-compressed (SIMISA@F) or non-shape files.
        /// </summary>
        public static bool TryReadTextShape(string filePath, out string? text, out ShapePackStatus skipStatus, out string skipReason)
        {
            text = null;
            skipStatus = ShapePackStatus.SkippedNotTextShape;
            skipReason = "";

            byte[] header = new byte[64];
            int read;
            using (var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                read = fs.Read(header, 0, header.Length);
            }

            if (read < 32)
            {
                skipReason = "File too small for SIMISA header";
                return false;
            }

            bool isUtf16Le = header[0] == 0xFF && header[1] == 0xFE;
            if (isUtf16Le)
            {
                string hdr = Encoding.Unicode.GetString(header, 2, Math.Min(62, read - 2));
                if (hdr.StartsWith("SIMISA@F", StringComparison.Ordinal))
                {
                    skipStatus = ShapePackStatus.SkippedAlreadyCompressed;
                    skipReason = "Already SIMISA@F compressed";
                    return false;
                }
                if (!hdr.StartsWith("SIMISA@@@@@@@@@@JINX0s1t", StringComparison.Ordinal))
                {
                    skipReason = "Not a plain-text JINX0s1t shape";
                    return false;
                }
                text = File.ReadAllText(filePath, Encoding.Unicode);
                return true;
            }

            string asciiHdr = Encoding.ASCII.GetString(header, 0, Math.Min(32, read));
            if (asciiHdr.StartsWith("SIMISA@F", StringComparison.Ordinal))
            {
                skipStatus = ShapePackStatus.SkippedAlreadyCompressed;
                skipReason = "Already SIMISA@F compressed";
                return false;
            }
            if (!asciiHdr.StartsWith("SIMISA@@@@@@@@@@JINX0s1t", StringComparison.Ordinal))
            {
                skipReason = "Not a plain-text JINX0s1t shape";
                return false;
            }

            text = File.ReadAllText(filePath, Encoding.ASCII);
            return true;
        }

        /// <summary>
        /// Packs a single plain-text .s file into SIMISA@F zlib binary format with
        /// strict round-trip verification via SBR.Open and optional backup.
        /// Never leaves a .s.tmp file behind.
        /// </summary>
        public static ShapePackResult PackFile(
            string filePath,
            string trainsetRoot,
            string backupRoot,
            bool keepBackup,
            Func<bool>? isCancelled = null)
        {
            long origLen = new FileInfo(filePath).Length;
            string tmpPath = filePath + ".tmp";

            try
            {
                if (isCancelled?.Invoke() == true)
                {
                    return new ShapePackResult
                    {
                        FilePath = filePath,
                        Status = ShapePackStatus.SkippedUnsupported,
                        OriginalBytes = origLen,
                        Message = "Cancelled"
                    };
                }

                if (!TryReadTextShape(filePath, out string? text, out var skipStatus, out string skipReason) || text == null)
                {
                    return new ShapePackResult
                    {
                        FilePath = filePath,
                        Status = skipStatus,
                        OriginalBytes = origLen,
                        Message = skipReason
                    };
                }

                // Gather reference stats from the original file via SBR.Open.
                ShapeStats origStats = ReadShapeStats(filePath);

                // Parse text tokens and encode to SIMISA binary payload (JINX0s1b).
                int bodyStart = FindShapeBlockStart(text);
                if (bodyStart < 0)
                {
                    return new ShapePackResult
                    {
                        FilePath = filePath,
                        Status = ShapePackStatus.SkippedUnsupported,
                        OriginalBytes = origLen,
                        Message = "Could not locate root shape() block"
                    };
                }

                byte[] binaryPayload = EncodeShapeToBinary(text, bodyStart);

                // Wrap in SIMISA@F header + ZLibStream(CompressionLevel.Optimal).
                WriteCompressedSimisa(tmpPath, binaryPayload);

                long newLen = new FileInfo(tmpPath).Length;
                if (newLen >= origLen)
                {
                    TryDelete(tmpPath);
                    return new ShapePackResult
                    {
                        FilePath = filePath,
                        Status = ShapePackStatus.SkippedNotSmaller,
                        OriginalBytes = origLen,
                        NewBytes = newLen,
                        Message = $"Packed ({newLen:N0} B) not smaller than original ({origLen:N0} B)"
                    };
                }

                // Round-trip verification using Open Rails' own SBR.Open reader.
                ShapeStats packedStats = ReadShapeStats(tmpPath);
                if (packedStats.MatrixCount != origStats.MatrixCount ||
                    packedStats.SubObjectCount != origStats.SubObjectCount ||
                    packedStats.PointCount != origStats.PointCount)
                {
                    TryDelete(tmpPath);
                    return new ShapePackResult
                    {
                        FilePath = filePath,
                        Status = ShapePackStatus.Failed,
                        OriginalBytes = origLen,
                        NewBytes = newLen,
                        Message = $"Round-trip mismatch: orig(M={origStats.MatrixCount},S={origStats.SubObjectCount},P={origStats.PointCount}) != packed(M={packedStats.MatrixCount},S={packedStats.SubObjectCount},P={packedStats.PointCount})"
                    };
                }

                if (isCancelled?.Invoke() == true)
                {
                    TryDelete(tmpPath);
                    return new ShapePackResult
                    {
                        FilePath = filePath,
                        Status = ShapePackStatus.SkippedUnsupported,
                        OriginalBytes = origLen,
                        Message = "Cancelled before replace"
                    };
                }

                if (keepBackup)
                {
                    string rel = Path.GetRelativePath(trainsetRoot, filePath);
                    string backupPath = Path.Combine(backupRoot, rel);
                    string? backupDir = Path.GetDirectoryName(backupPath);
                    if (!string.IsNullOrEmpty(backupDir))
                        Directory.CreateDirectory(backupDir);
                    if (!File.Exists(backupPath))
                        File.Copy(filePath, backupPath, overwrite: false);
                }

                File.Move(tmpPath, filePath, overwrite: true);

                return new ShapePackResult
                {
                    FilePath = filePath,
                    Status = ShapePackStatus.Compressed,
                    OriginalBytes = origLen,
                    NewBytes = newLen,
                    Message = $"OK ({origLen:N0} -> {newLen:N0} B)"
                };
            }
            catch (Exception ex)
            {
                TryDelete(tmpPath);
                return new ShapePackResult
                {
                    FilePath = filePath,
                    Status = ShapePackStatus.SkippedUnsupported,
                    OriginalBytes = origLen,
                    Message = ex.Message
                };
            }
        }

        /// <summary>
        /// Walks a shape via SBR.Open to count matrices, sub_objects, and points for verification.
        /// </summary>
        public static ShapeStats ReadShapeStats(string filePath)
        {
            var stats = new ShapeStats();
            using var root = SBR.Open(filePath);
            WalkStats(root, stats, isRoot: true);
            return stats;
        }

        static void WalkStats(SBR block, ShapeStats stats, bool isRoot)
        {
            if (isRoot)
            {
                // BinaryFileReader.EndOfBlock() calls BinaryReader.PeekChar(), which ALWAYS returns -1
                // on a non-seekable DeflateStream (every compressed SIMISA@F .s file!).
                // Read the single root shape() block directly, matching ShapeFile.cs.
                using var rootShape = block.ReadSubBlock();
                if (rootShape.ID == TokenID.shape)
                    WalkStats(rootShape, stats, isRoot: false);
                else
                    rootShape.Skip();
                return;
            }

            while (!block.EndOfBlock())
            {
                using var sub = block.ReadSubBlock();
                switch (sub.ID)
                {
                    case TokenID.matrix:
                        stats.MatrixCount++;
                        sub.Skip();
                        break;
                    case TokenID.sub_object:
                        stats.SubObjectCount++;
                        WalkStats(sub, stats, isRoot: false);
                        break;
                    case TokenID.point:
                        stats.PointCount++;
                        sub.Skip();
                        break;
                    case TokenID.matrices:
                    case TokenID.points:
                    case TokenID.lod_controls:
                    case TokenID.distance_levels:
                    case TokenID.sub_objects:
                        // List container blocks begin with a 4-byte item count in both text and binary formats.
                        _ = sub.ReadInt();
                        WalkStats(sub, stats, isRoot: false);
                        break;
                    case TokenID.shape:
                    case TokenID.lod_control:
                    case TokenID.distance_level:
                        WalkStats(sub, stats, isRoot: false);
                        break;
                    default:
                        sub.Skip();
                        break;
                }
            }
        }

        static int FindShapeBlockStart(string text)
        {
            int idx = text.IndexOf("shape", StringComparison.Ordinal);
            while (idx >= 0)
            {
                int after = idx + 5;
                while (after < text.Length && char.IsWhiteSpace(text[after])) after++;
                if (after < text.Length && text[after] == '(')
                    return idx;
                idx = text.IndexOf("shape", idx + 5, StringComparison.Ordinal);
            }
            return -1;
        }

        static void WriteCompressedSimisa(string outputPath, byte[] binaryPayload)
        {
            using var fs = new FileStream(outputPath, FileMode.Create, FileAccess.Write, FileShare.None);
            fs.Write(SimisaF, 0, SimisaF.Length);
            byte[] lenBytes = BitConverter.GetBytes((uint)binaryPayload.Length);
            fs.Write(lenBytes, 0, 4);
            fs.Write(FourAt, 0, FourAt.Length);
            using (var zlib = new ZLibStream(fs, CompressionLevel.Optimal, leaveOpen: true))
            {
                zlib.Write(binaryPayload, 0, binaryPayload.Length);
            }
        }

        static byte[] EncodeShapeToBinary(string text, int startIndex)
        {
            var lexer = new ShapeTextLexer(text, startIndex);
            using var ms = new MemoryStream(Math.Max(1024, text.Length / 4));
            ms.Write(BinarySubHeader, 0, BinarySubHeader.Length);
            using var bw = new BinaryWriter(ms, Encoding.Unicode, leaveOpen: true);
            EncodeBlock(lexer, ms, bw);
            bw.Flush();
            return ms.ToArray();
        }

        static void EncodeBlock(ShapeTextLexer lexer, MemoryStream ms, BinaryWriter bw)
        {
            string tokenName = lexer.ReadIdentifier();
            if (!Enum.TryParse<TokenID>(tokenName, ignoreCase: false, out var tokenId))
                throw new NotSupportedException($"Unknown token '{tokenName}'");

            // Optional label before '('
            string label = "";
            if (!lexer.TryConsumeChar('('))
            {
                label = lexer.ReadWordOrString();
                if (!lexer.TryConsumeChar('('))
                    throw new FormatException($"Expected '(' after token '{tokenName}'");
            }

            if (label.Length > 255)
                throw new NotSupportedException($"Block label too long ({label.Length})");

            // Write header (tokenId, flags=0, placeholder length=0) directly to the single stream.
            bw.Write((ushort)tokenId);
            bw.Write((ushort)0);
            long lenPos = ms.Position;
            bw.Write((uint)0);
            long payloadStart = ms.Position;

            bw.Write((byte)label.Length);
            if (label.Length > 0)
                bw.Write(MemoryMarshal.AsBytes(label.AsSpan()));

            // Encode block contents according to Open Rails BinaryBlockReader conventions.
            bool isFlagsBlock = tokenId is TokenID.shape_header or TokenID.sub_object_header
                or TokenID.vtx_state or TokenID.prim_state or TokenID.tex_idxs
                or TokenID.geometry_info or TokenID.dlevel_selection;

            while (true)
            {
                lexer.SkipWhitespace();
                if (lexer.End)
                    throw new FormatException($"Unclosed block '{tokenName}'");
                if (lexer.TryConsumeChar(')'))
                    break;

                if (lexer.PeekChar() == '"')
                {
                    string s = lexer.ReadQuotedString();
                    bw.Write((ushort)s.Length);
                    if (s.Length > 0)
                        bw.Write(MemoryMarshal.AsBytes(s.AsSpan()));
                    continue;
                }

                // Peek ahead to determine if this is a nested sub-block (ident [label] '(') or a scalar value.
                int saved = lexer.Position;
                string tok = lexer.ReadWordOrString();
                lexer.SkipWhitespace();
                char next = lexer.PeekChar();

                if (next == '(' && Enum.TryParse<TokenID>(tok, ignoreCase: false, out _))
                {
                    lexer.Position = saved;
                    EncodeBlock(lexer, ms, bw);
                    continue;
                }

                // If tok is a known TokenID and the next token is a label followed by '('
                if (Enum.TryParse<TokenID>(tok, ignoreCase: false, out _))
                {
                    int afterTok = lexer.Position;
                    if (!lexer.End && next != ')' && next != '(')
                    {
                        _ = lexer.ReadWordOrString();
                        lexer.SkipWhitespace();
                        if (lexer.PeekChar() == '(')
                        {
                            lexer.Position = saved;
                            EncodeBlock(lexer, ms, bw);
                            continue;
                        }
                        lexer.Position = afterTok;
                    }
                }

                // Scalar primitive
                if (isFlagsBlock && tok.Length == 8 && uint.TryParse(tok, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint flagHex))
                {
                    bw.Write(flagHex);
                }
                else if (TryParseHexUint(tok, out uint h))
                {
                    bw.Write(h);
                }
                else if (int.TryParse(tok, NumberStyles.Integer, CultureInfo.InvariantCulture, out int iv))
                {
                    bw.Write(iv);
                }
                else if (uint.TryParse(tok, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint uv))
                {
                    bw.Write(uv);
                }
                else if (!tok.Equals("NaN", StringComparison.OrdinalIgnoreCase) &&
                         !tok.Equals("Infinity", StringComparison.OrdinalIgnoreCase) &&
                         !tok.Equals("-Infinity", StringComparison.OrdinalIgnoreCase) &&
                         float.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out float fv))
                {
                    bw.Write(fv);
                }
                else
                {
                    // String token (e.g. BlendATexDiff, MipLinear, texture filenames)
                    bw.Write((ushort)tok.Length);
                    if (tok.Length > 0)
                        bw.Write(MemoryMarshal.AsBytes(tok.AsSpan()));
                }
            }

            // Patch block payload length in-place (zero allocations).
            bw.Flush();
            long payloadEnd = ms.Position;
            uint payloadLen = checked((uint)(payloadEnd - payloadStart));
            ms.Position = lenPos;
            bw.Write(payloadLen);
            bw.Flush();
            ms.Position = payloadEnd;
        }

        static bool TryParseHexUint(string s, out uint value)
        {
            value = 0;
            if (s.Length == 8 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value))
                return s.Any(c => (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'));
            return false;
        }

        sealed class ShapeTextLexer
        {
            readonly string _text;
            public int Position;
            public bool End => Position >= _text.Length;

            public ShapeTextLexer(string text, int start)
            {
                _text = text;
                Position = start;
            }

            public void SkipWhitespace()
            {
                while (Position < _text.Length && char.IsWhiteSpace(_text[Position]))
                    Position++;
            }

            public char PeekChar()
            {
                SkipWhitespace();
                return Position < _text.Length ? _text[Position] : '\0';
            }

            public bool TryConsumeChar(char c)
            {
                SkipWhitespace();
                if (Position < _text.Length && _text[Position] == c)
                {
                    Position++;
                    return true;
                }
                return false;
            }

            public string ReadIdentifier()
            {
                SkipWhitespace();
                int start = Position;
                while (Position < _text.Length && !char.IsWhiteSpace(_text[Position]) && _text[Position] != '(' && _text[Position] != ')')
                    Position++;
                if (Position == start)
                    throw new FormatException($"Expected identifier at {Position}");
                return _text[start..Position];
            }

            public string ReadQuotedString()
            {
                SkipWhitespace();
                if (Position >= _text.Length || _text[Position] != '"')
                    throw new FormatException($"Expected '\"' at {Position}");
                Position++;
                var sb = new StringBuilder();
                while (Position < _text.Length && _text[Position] != '"')
                {
                    if (_text[Position] == '\\' && Position + 1 < _text.Length)
                    {
                        Position++;
                        sb.Append(_text[Position]);
                    }
                    else
                    {
                        sb.Append(_text[Position]);
                    }
                    Position++;
                }
                if (Position < _text.Length)
                    Position++;
                return sb.ToString();
            }

            public string ReadWordOrString()
            {
                SkipWhitespace();
                if (Position < _text.Length && _text[Position] == '"')
                    return ReadQuotedString();
                return ReadIdentifier();
            }
        }

        /// <summary>
        /// Restores backed-up original .s files from TRAINS/_optimizer_backup back into TRAINS/TRAINSET.
        /// </summary>
        public static (int restored, int failed) RestoreBackups(string trainsetRoot, string backupRoot)
        {
            if (!Directory.Exists(backupRoot))
                return (0, 0);

            int restored = 0, failed = 0;
            foreach (string backupFile in Directory.EnumerateFiles(backupRoot, "*.s", SearchOption.AllDirectories))
            {
                try
                {
                    string rel = Path.GetRelativePath(backupRoot, backupFile);
                    string dest = Path.Combine(trainsetRoot, rel);
                    string? dir = Path.GetDirectoryName(dest);
                    if (!string.IsNullOrEmpty(dir))
                        Directory.CreateDirectory(dir);
                    File.Copy(backupFile, dest, overwrite: true);
                    restored++;
                }
                catch
                {
                    failed++;
                }
            }
            return (restored, failed);
        }

        /// <summary>
        /// Deletes all backup files under TRAINS/_optimizer_backup.
        /// </summary>
        public static long DeleteBackups(string backupRoot)
        {
            if (!Directory.Exists(backupRoot))
                return 0;

            long freed = 0;
            foreach (string f in Directory.EnumerateFiles(backupRoot, "*", SearchOption.AllDirectories))
            {
                try
                {
                    freed += new FileInfo(f).Length;
                    File.Delete(f);
                }
                catch { }
            }
            try { Directory.Delete(backupRoot, recursive: true); } catch { }
            return freed;
        }

        /// <summary>
        /// Dry-run scanner for leftover non-runtime files in TRAINS/TRAINSET
        /// (.bak, .psd, .tga, .bmp, .eng.bak, .wag.bak).
        /// </summary>
        public static JunkScanResult ScanJunkFiles(string trainsetRoot)
        {
            var result = new JunkScanResult();
            if (!Directory.Exists(trainsetRoot))
                return result;

            foreach (string file in Directory.EnumerateFiles(trainsetRoot, "*", SearchOption.AllDirectories))
            {
                string ext = Path.GetExtension(file);
                if (JunkExtensions.Contains(ext) ||
                    file.EndsWith(".eng.bak", StringComparison.OrdinalIgnoreCase) ||
                    file.EndsWith(".wag.bak", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        long len = new FileInfo(file).Length;
                        result.Files.Add(file);
                        result.TotalBytes += len;
                    }
                    catch { }
                }
            }
            return result;
        }

        static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }
    }
}
