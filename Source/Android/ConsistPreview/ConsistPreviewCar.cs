// COPYRIGHT 2026 by the Open Rails project.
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

namespace Orts.Android.ConsistPreview
{
    /// <summary>
    /// Describes one rolling-stock item displayed by <see cref="ConsistPreviewView"/>.
    /// </summary>
    /// <remarks>
    /// <see cref="Id"/> is supplied by the consist builder and remains stable when the
    /// consist is refreshed, reordered or edited. The preview uses it for selection
    /// instead of a list index.
    /// </remarks>
    public sealed class ConsistPreviewCar
    {
        public ConsistPreviewCar(
            string id,
            string wagonFilePath,
            bool flipped = false,
            string? displayName = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(id);
            ArgumentException.ThrowIfNullOrWhiteSpace(wagonFilePath);

            Id = id;
            WagonFilePath = wagonFilePath;
            Flipped = flipped;
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? null : displayName;
        }

        /// <summary>Stable, builder-supplied identifier.</summary>
        public string Id { get; }

        /// <summary>Path to the MSTS-style rolling-stock file.</summary>
        public string WagonFilePath { get; }

        /// <summary>
        /// Authoritative orientation supplied by the builder. The preview animates a
        /// local visual change, but the builder remains responsible for persisting it.
        /// </summary>
        public bool Flipped { get; }

        /// <summary>Optional label for builder-side presentation.</summary>
        public string? DisplayName { get; }
    }
}
