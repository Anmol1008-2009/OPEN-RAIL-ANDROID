// COPYRIGHT 2025 by the Open Rails project.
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
// along with Open Rails.  If not, see <https://www.gnu.org/licenses/>.

#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using Orts.Parsers.Msts;
using ORTS.Common;

namespace Orts.Android.ConsistPreview
{
    /// <summary>
    /// Reads the small, route-independent subset of MSTS rolling-stock metadata needed by the
    /// consist preview. This deliberately uses the existing <see cref="STFReader"/> rather than a
    /// second structured-text parser and does not create a Viewer, Simulator or route state.
    /// </summary>
    /// <remarks>
    /// The canonical rolling-stock convention used by Open Rails is the hierarchical
    /// <c>wagon(Size)</c>, <c>wagon(WagonShape)</c> and <c>wagon(FreightAnim)</c> tree path, which is
    /// shared by <c>.wag</c> files and the wagon block of <c>.eng</c> files. Engine-level
    /// <c>engine(...)</c> variants are accepted as a fallback only, so a canonical wagon block always
    /// wins.
    /// </remarks>
    public static class MstsPreviewMetadataReader
    {
        /// <summary>Physical length used when a rolling-stock file has no usable Size block.</summary>
        public const float DefaultLengthM = 20f;

        /// <summary>Maximum number of warning messages retained by one metadata result.</summary>
        public const int MaxWarningMessages = 12;

        private const int MaxWarningMessageLength = 512;

        /// <summary>
        /// Reads preview metadata from an MSTS-style <c>.wag</c> or <c>.eng</c> file.
        /// Missing files, malformed input and missing shape assets are reported through the result
        /// rather than escaping as exceptions.
        /// </summary>
        /// <param name="rollingStockPath">Path to the rolling-stock file.</param>
        /// <returns>Immutable metadata suitable for preview layout and asset loading.</returns>
        public static MstsPreviewMetadata Read(string? rollingStockPath)
        {
            var warnings = new WarningCollector();

            if (string.IsNullOrWhiteSpace(rollingStockPath))
            {
                warnings.Add("No rolling-stock path was supplied.");
                return CreateResult(string.Empty, false, null, false, null, null, null, null, null, false, warnings);
            }

            string resolvedRollingStockPath;
            try
            {
                resolvedRollingStockPath = FileSystemCompat.ResolvePath(rollingStockPath);
            }
            catch (Exception exception)
            {
                warnings.Add($"Could not resolve rolling-stock path '{rollingStockPath}': {Describe(exception)}");
                return CreateResult(rollingStockPath, false, null, false, null, null, null, null, null, false, warnings);
            }

            try
            {
                if (!File.Exists(resolvedRollingStockPath))
                {
                    warnings.Add($"Rolling-stock file '{resolvedRollingStockPath}' does not exist.");
                    return CreateResult(resolvedRollingStockPath, false, null, false, null, null, null, null, null, false, warnings);
                }
            }
            catch (Exception exception)
            {
                warnings.Add($"Could not inspect rolling-stock file '{resolvedRollingStockPath}': {Describe(exception)}");
                return CreateResult(resolvedRollingStockPath, false, null, false, null, null, null, null, null, false, warnings);
            }

            SizeData wagonSize = default;
            SizeData engineSize = default;
            bool foundWagonSize = false;
            bool foundEngineSize = false;
            string? wagonMainShapeName = null;
            string? engineMainShapeName = null;
            string? wagonFreightShapeName = null;
            string? engineFreightShapeName = null;
            bool parsedSuccessfully = true;

            try
            {
                using (var stf = new STFReader(resolvedRollingStockPath, true))
                {
                    while (!stf.Eof)
                    {
                        stf.ReadItem();
                        string token = stf.Tree.ToLowerInvariant();

                        // Match on the end of the tree path so that a Wagon block nested inside an
                        // Engine block (some .eng files) is handled exactly like a top-level block.
                        if (EndsWithToken(token, "wagon(size"))
                        {
                            foundWagonSize = true;
                            wagonSize = ReadSize(stf);
                        }
                        else if (EndsWithToken(token, "engine(size"))
                        {
                            foundEngineSize = true;
                            engineSize = ReadSize(stf);
                        }
                        else if (EndsWithToken(token, "wagon(wagonshape"))
                        {
                            wagonMainShapeName = stf.ReadStringBlock(null);
                        }
                        else if (EndsWithToken(token, "engine(wagonshape"))
                        {
                            engineMainShapeName = stf.ReadStringBlock(null);
                        }
                        else if (EndsWithToken(token, "wagon(freightanim"))
                        {
                            wagonFreightShapeName = ReadFreightAnim(stf);
                        }
                        else if (EndsWithToken(token, "engine(freightanim"))
                        {
                            engineFreightShapeName = ReadFreightAnim(stf);
                        }
                    }
                }
            }
            catch (Exception exception)
            {
                parsedSuccessfully = false;
                warnings.Add($"Could not parse rolling-stock file '{resolvedRollingStockPath}': {Describe(exception)}");
            }

            SizeData size = foundWagonSize ? wagonSize : foundEngineSize ? engineSize : default;
            bool foundSize = foundWagonSize || foundEngineSize;
            bool hasValidLength = size.HasValidLength;
            float? widthM = size.HasValidWidth ? size.WidthM : null;
            float? heightM = size.HasValidHeight ? size.HeightM : null;

            if (!foundSize)
            {
                warnings.Add($"No wagon(Size) block was found; using {DefaultLengthM:0.##} m.");
            }
            else if (!hasValidLength)
            {
                warnings.Add($"wagon(Size) has an invalid length; using {DefaultLengthM:0.##} m.");
            }

            if (foundSize && (!widthM.HasValue || !heightM.HasValue))
                warnings.Add("wagon(Size) has an invalid width or height; those dimensions were ignored.");

            string? mainShapeName = wagonMainShapeName ?? engineMainShapeName;
            string? freightShapeName = wagonFreightShapeName ?? engineFreightShapeName;

            string? mainShapePath = ResolveShape(
                resolvedRollingStockPath,
                mainShapeName,
                "wagon(WagonShape)",
                warnings);
            string? freightShapePath = ResolveShape(
                resolvedRollingStockPath,
                freightShapeName,
                "wagon(FreightAnim)",
                warnings);

            // The preview draws the freight animation shape when it is available, because it carries
            // the load-specific geometry; the main WagonShape is the fallback.
            string? selectedShapePath = freightShapePath ?? mainShapePath;
            bool usesFreightShape = freightShapePath != null;
            if (selectedShapePath == null)
                warnings.Add("No drawable shape was found for this rolling-stock file.");
            float effectiveLengthM = hasValidLength ? size.LengthM ?? DefaultLengthM : DefaultLengthM;

            return CreateResult(
                resolvedRollingStockPath,
                parsedSuccessfully,
                effectiveLengthM,
                hasValidLength,
                widthM,
                heightM,
                mainShapePath,
                freightShapePath,
                selectedShapePath,
                usesFreightShape,
                warnings);
        }

        private static bool EndsWithToken(string tree, string token)
        {
            return tree.Length >= token.Length &&
                tree.EndsWith(token, StringComparison.Ordinal);
        }

        private static SizeData ReadSize(STFReader stf)
        {
            stf.MustMatch("(");
            float width = stf.ReadFloat(STFReader.UNITS.Distance, null);
            float height = stf.ReadFloat(STFReader.UNITS.Distance, null);
            float length = stf.ReadFloat(STFReader.UNITS.Distance, null);
            stf.SkipRestOfBlock();

            return new SizeData(width, height, length);
        }

        private static string? ReadFreightAnim(STFReader stf)
        {
            stf.MustMatch("(");
            string? shapeName = stf.ReadString();
            _ = stf.ReadFloat(STFReader.UNITS.Distance, null);
            _ = stf.ReadFloat(STFReader.UNITS.Distance, null);

            if (!stf.EndOfBlock())
            {
                _ = stf.ReadFloat(STFReader.UNITS.Distance, 1.0f);
                stf.SkipRestOfBlock();
            }

            return shapeName;
        }

        private static string? ResolveShape(
            string rollingStockPath,
            string? shapeName,
            string source,
            WarningCollector warnings)
        {
            if (string.IsNullOrWhiteSpace(shapeName))
                return null;

            try
            {
                string rollingStockDirectory = Path.GetDirectoryName(rollingStockPath) ?? string.Empty;
                string relativeShapeName = shapeName
                    .Replace('\\', Path.DirectorySeparatorChar)
                    .Replace('/', Path.DirectorySeparatorChar);
                string candidate = Path.Combine(rollingStockDirectory, relativeShapeName);
                string resolvedShapePath = FileSystemCompat.ResolvePath(candidate);

                if (File.Exists(resolvedShapePath))
                    return resolvedShapePath;

                warnings.Add($"{source} references missing shape '{shapeName}'.");
                return null;
            }
            catch (Exception exception)
            {
                warnings.Add($"Could not resolve {source} shape '{shapeName}': {Describe(exception)}");
                return null;
            }
        }

        private static MstsPreviewMetadata CreateResult(
            string rollingStockPath,
            bool parsedSuccessfully,
            float? lengthM,
            bool hasValidSize,
            float? widthM,
            float? heightM,
            string? mainShapePath,
            string? freightShapePath,
            string? selectedShapePath,
            bool usesFreightShape,
            WarningCollector warnings)
        {
            return new MstsPreviewMetadata(
                rollingStockPath,
                parsedSuccessfully,
                lengthM ?? DefaultLengthM,
                hasValidSize,
                widthM,
                heightM,
                mainShapePath,
                freightShapePath,
                selectedShapePath,
                usesFreightShape,
                warnings.Messages,
                warnings.Count);
        }

        private static string Describe(Exception exception)
        {
            string message = exception.Message ?? string.Empty;
            return string.IsNullOrEmpty(message)
                ? exception.GetType().Name
                : $"{exception.GetType().Name}: {message}";
        }

        private readonly struct SizeData
        {
            public SizeData(float width, float height, float length)
            {
                WidthM = float.IsFinite(width) && width > 0f ? width : null;
                HeightM = float.IsFinite(height) && height > 0f ? height : null;
                LengthM = float.IsFinite(length) && length > 0f ? length : null;
            }

            public float? WidthM { get; }

            public float? HeightM { get; }

            public float? LengthM { get; }

            public bool HasValidWidth => WidthM.HasValue;

            public bool HasValidHeight => HeightM.HasValue;

            public bool HasValidLength => LengthM.HasValue;
        }

        private sealed class WarningCollector
        {
            private readonly List<string> _messages = new List<string>();

            public int Count { get; private set; }

            public IReadOnlyList<string> Messages => _messages;

            public void Add(string message)
            {
                Count++;

                if (_messages.Count >= MaxWarningMessages)
                    return;

                if (message.Length > MaxWarningMessageLength)
                    message = message.Substring(0, MaxWarningMessageLength - 1) + "…";

                _messages.Add(message);
            }
        }
    }
}
