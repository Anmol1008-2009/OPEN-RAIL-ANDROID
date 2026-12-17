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

namespace Orts.Android.ConsistPreview
{
    /// <summary>
    /// Immutable metadata extracted from an MSTS-style <c>.wag</c> or <c>.eng</c> rolling-stock file
    /// for the consist preview. This type deliberately contains no Viewer, Simulator or route state:
    /// it only carries the facts the preview needs to lay out and load a car.
    /// </summary>
    public sealed class MstsPreviewMetadata
    {
        public MstsPreviewMetadata(
            string rollingStockPath,
            bool parsedSuccessfully,
            float lengthM,
            bool hasValidSize,
            float? widthM,
            float? heightM,
            string? mainShapePath,
            string? freightShapePath,
            string? selectedShapePath,
            bool usesFreightShape,
            IReadOnlyList<string>? warnings,
            int warningCount)
        {
            RollingStockPath = rollingStockPath;
            ParsedSuccessfully = parsedSuccessfully;
            LengthM = lengthM;
            HasValidSize = hasValidSize;
            WidthM = widthM;
            HeightM = heightM;
            MainShapePath = mainShapePath;
            FreightShapePath = freightShapePath;
            SelectedShapePath = selectedShapePath;
            UsesFreightShape = usesFreightShape;
            Warnings = new List<string>(warnings ?? Array.Empty<string>()).AsReadOnly();
            WarningCount = warningCount;
        }

        /// <summary>Absolute or content-relative path of the rolling-stock file that was read.</summary>
        public string RollingStockPath { get; }

        /// <summary>True when the rolling-stock file could be opened and parsed without a fatal error.</summary>
        public bool ParsedSuccessfully { get; }

        /// <summary>
        /// Physical car length in metres. Missing, non-finite or non-positive values fall back to
        /// <see cref="MstsPreviewMetadataReader.DefaultLengthM"/> (20 m), never the simulator's 40 m default.
        /// </summary>
        public float LengthM { get; }

        /// <summary>True when the file supplied a usable positive <c>Size</c> length.</summary>
        public bool HasValidSize { get; }

        /// <summary>Physical width in metres when supplied by the rolling-stock file.</summary>
        public float? WidthM { get; }

        /// <summary>Physical height in metres when supplied by the rolling-stock file.</summary>
        public float? HeightM { get; }

        /// <summary>Resolved path of the main (<c>WagonShape</c>) shape when it exists on disk.</summary>
        public string? MainShapePath { get; }

        /// <summary>Resolved path of the <c>FreightAnim</c> shape when it exists on disk.</summary>
        public string? FreightShapePath { get; }

        /// <summary>
        /// Shape the preview should draw: the freight animation shape when available, otherwise the
        /// main shape. Null when neither shape could be resolved.
        /// </summary>
        public string? SelectedShapePath { get; }

        /// <summary>True when <see cref="SelectedShapePath"/> is the freight animation shape.</summary>
        public bool UsesFreightShape { get; }

        /// <summary>Directory containing <see cref="SelectedShapePath"/>, useful for bounded texture lookups.</summary>
        public string? SelectedShapeDirectory =>
            SelectedShapePath == null ? null : System.IO.Path.GetDirectoryName(SelectedShapePath);

        /// <summary>True when at least one drawable shape was resolved.</summary>
        public bool HasShape => SelectedShapePath != null;

        /// <summary>Bounded list of warning messages produced while reading this file.</summary>
        public IReadOnlyList<string> Warnings { get; }

        /// <summary>Total number of warnings produced, including any beyond the bounded list.</summary>
        public int WarningCount { get; }
    }
}
