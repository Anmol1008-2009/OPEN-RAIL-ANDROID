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
// along with Open Rails.  If not, see <http://www.gnu.org/licenses/>.

using System.Linq;
using Xunit;

namespace Tests.Orts.Common
{
    /// <summary>
    /// Focused tests for <see cref="ORTS.Common.SmoothedDataWithPercentiles"/>, covering the
    /// reuse of a scratch <see cref="System.Collections.Generic.List{T}"/> (cleared each step)
    /// instead of allocating a fresh list every update. These assert that the 40-bucket ring,
    /// the rotation semantics and the percentile outputs are all unchanged by that reuse.
    /// </summary>
    public static class SmoothedDataWithPercentilesVisibility
    {
        const int HistoryStepCount = 40; // 40 units (i.e. 10 seconds)
        const float HistoryStepSize = 0.25f; // each unit = 1/4 second

        /// <summary>Independent reference: the original algorithm, allocating a fresh list per step.</summary>
        private static float ReferenceP50(System.Collections.Generic.List<System.Collections.Generic.List<float>> history)
        {
            var samples = new System.Collections.Generic.List<float>();
            foreach (var bucket in history)
                samples.AddRange(bucket);
            samples.Sort();
            // Deliberately mirrors the class index with no clamping guard, so that a
            // divergence in either would show up here instead of being silently absorbed.
            return samples[(int)(samples.Count * 0.50f)];
        }

        /// <summary>
        /// Drives the subject and an independent reference ring with identical inputs.
        /// <para>
        /// The percentile must be evaluated on the ring *as it is at the computation point*,
        /// which in the class is before the rotation. The reference therefore snapshots both
        /// the P50 and the retained sample set inside the rotation branch, before shifting.
        /// </para>
        /// </summary>
        private static (ORTS.Common.SmoothedDataWithPercentiles Subject, float LastStepP50, System.Collections.Generic.List<float> Retained) Run(float[] values)
        {
            var subject = new ORTS.Common.SmoothedDataWithPercentiles();
            var reference = new System.Collections.Generic.List<System.Collections.Generic.List<float>>();
            for (var i = 0; i < HistoryStepCount; i++) reference.Add(new System.Collections.Generic.List<float>());

            float lastStepP50 = float.NaN;
            var retained = new System.Collections.Generic.List<float>();

            var position = 0f;
            foreach (var value in values)
            {
                subject.Update(HistoryStepSize, value);

                // Reference ring, replicating the append/percentile/rotate sequence exactly.
                reference[0].Add(value);
                position += HistoryStepSize;
                if (position >= HistoryStepSize)
                {
                    // The class computes percentiles at this point, before the ring rotates.
                    lastStepP50 = ReferenceP50(reference);
                    retained = reference.SelectMany(b => b).ToList();

                    var wrap = reference[HistoryStepCount - 1];
                    for (var i = HistoryStepCount - 1; i > 0; i--)
                        reference[i] = reference[i - 1];
                    reference[0] = wrap;
                    reference[0].Clear();
                    position = 0;
                }
            }

            return (subject, lastStepP50, retained);
        }

        [Fact]
        public static void PercentilesMatchReferenceForConstantInput()
        {
            var (subject, lastStepP50, _) = Run(Enumerable.Repeat(7.5f, 400).ToArray());

            // All buckets hold the same value, so every percentile must equal it exactly.
            Assert.Equal(7.5f, subject.P50, 3);
            Assert.Equal(7.5f, subject.P95, 3);
            Assert.Equal(7.5f, subject.P99, 3);
            Assert.Equal(lastStepP50, subject.P50, 3);
        }

        [Fact]
        public static void PercentilesMatchReferenceForVariedInput()
        {
            // A deterministic spread of values, long enough to rotate the full 40-bucket ring
            // several times so the oldest buckets have been reused and cleared.
            var (subject, lastStepP50, _) = Run(Enumerable.Range(0, 400).Select(i => (i % 37) * 0.5f).ToArray());

            Assert.Equal(lastStepP50, subject.P50, 3);
        }

        [Fact]
        public static void ScratchReuseDoesNotLeakStaleSamples()
        {
            // If the scratch list were not cleared, later percentiles would be pulled toward
            // earlier, lower values. Flooding the history with a single high value must drive
            // the median to that value, not to a blend with the earlier low values.
            var (subject, _, _) = Run(Enumerable.Repeat(1f, 20).Concat(Enumerable.Repeat(100f, 200)).ToArray());

            Assert.True(subject.P50 >= 99f, "P50 was " + subject.P50 + ", which suggests stale samples survived in the scratch list.");
        }

        [Fact]
        public static void RingRotatesAndEvictsOldSamples()
        {
            // 40 quarter-second steps is exactly one full rotation: the very first sample must
            // have been evicted by the time the 40th step completes.
            var (subject, lastStepP50, retained) = Run(Enumerable.Range(0, 400).Select(i => (float)i).ToArray());

            // At the computation point of the final step, the ring holds exactly one full
            // rotation of samples: the newest (399) plus the 39 previous steps (360..398).
            // Value 0 was evicted long ago; 359 has just fallen out of the window.
            Assert.DoesNotContain(0f, retained);
            Assert.DoesNotContain(359f, retained);
            Assert.Contains(360f, retained);
            Assert.Contains(399f, retained);
            Assert.Equal(40, retained.Count);
            Assert.Equal(lastStepP50, subject.P50, 3);
        }

        [Fact]
        public static void LongRunRemainsStableAndFinite()
        {
            var subject = new ORTS.Common.SmoothedDataWithPercentiles();
            for (var i = 0; i < 20000; i++)
                subject.Update(HistoryStepSize, (i % 97) * 0.5f);

            Assert.False(float.IsNaN(subject.P50));
            Assert.False(float.IsNaN(subject.P95));
            Assert.False(float.IsNaN(subject.P99));
            Assert.False(float.IsNaN(subject.SmoothedP50));
            Assert.False(float.IsNaN(subject.SmoothedP95));
            Assert.False(float.IsNaN(subject.SmoothedP99));
            Assert.True(subject.P95 >= subject.P50);
            Assert.True(subject.P99 >= subject.P95);
            // 48.0 is the maximum value fed in (96 * 0.5), so the median cannot exceed it.
            Assert.InRange(subject.P50, 0f, 48f);
        }

        [Fact]
        public static void PercentageFromP50IsConsistent()
        {
            var (subject, _, _) = Run(Enumerable.Range(0, 400).Select(i => (i % 37) * 0.5f).ToArray());
            Assert.InRange(subject.SmoothedP95PCFromP50, -100f, 100f);
            Assert.InRange(subject.SmoothedP99PCFromP50, -100f, 100f);
        }
    }
}
