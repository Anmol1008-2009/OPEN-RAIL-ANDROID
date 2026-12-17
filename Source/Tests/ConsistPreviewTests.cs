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
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Xunit;
using Orts.Android.ConsistPreview;

namespace Orts.Tests.ConsistPreview
{
    /// <summary>
    /// Pure-logic tests for the consist preview components.
    /// These tests do not require Android, MonoGame, or GPU resources.
    /// </summary>
    public sealed class ConsistPreviewTests
    {
        // --------------------------------------------------------------------------
        // ConsistPreviewLayout tests
        // --------------------------------------------------------------------------

        [Fact]
        public void Layout_CentredSequentialZ_WithGap()
        {
            var cars = new[]
            {
                new ConsistPreviewLayoutCar("car1", 20f),
                new ConsistPreviewLayoutCar("car2", 25f),
                new ConsistPreviewLayoutCar("car3", 18f),
            };

            var layout = ConsistPreviewLayout.Create(cars, 0.5f);

            Assert.Equal(3, layout.Count);
            Assert.Equal(0.5f, layout.CouplingGapMeters);
            // 3 cars + 2 gaps = 20 + 0.5 + 25 + 0.5 + 18 = 64
            Assert.Equal(20f + 0.5f + 25f + 0.5f + 18f, layout.TotalLengthMeters);

            // The layout is centred on the origin: the first car starts at
            // -TotalLength/2 and each following car is placed after the previous
            // one, separated by exactly one gap.
            // Car 1: centred at -22, spans -32 to -12
            var e1 = layout.Cars[0];
            Assert.Equal("car1", e1.Id);
            Assert.Equal(-32f, e1.MinZMeters, 2);
            Assert.Equal(-12f, e1.MaxZMeters, 2);
            Assert.Equal(-22f, e1.CenterZMeters, 2);

            // Car 2: centred at 1, spans -11.5 to 13.5
            var e2 = layout.Cars[1];
            Assert.Equal("car2", e2.Id);
            Assert.Equal(-11.5f, e2.MinZMeters, 2);
            Assert.Equal(13.5f, e2.MaxZMeters, 2);
            Assert.Equal(1f, e2.CenterZMeters, 2);

            // Car 3: centred at 23, spans 14 to 32
            var e3 = layout.Cars[2];
            Assert.Equal("car3", e3.Id);
            Assert.Equal(14f, e3.MinZMeters, 2);
            Assert.Equal(32f, e3.MaxZMeters, 2);
            Assert.Equal(23f, e3.CenterZMeters, 2);
        }

        [Fact]
        public void Layout_DefaultLength_WhenInvalid()
        {
            var cars = new[]
            {
                new ConsistPreviewLayoutCar("car1", float.NaN),
                new ConsistPreviewLayoutCar("car2", -5f),
                new ConsistPreviewLayoutCar("car3", 0f),
                new ConsistPreviewLayoutCar("car4", 30f),
            };

            var layout = ConsistPreviewLayout.Create(cars);

            Assert.Equal(4, layout.Count);
            Assert.Equal(ConsistPreviewLayout.DefaultCarLengthMeters, layout.Cars[0].LengthMeters);
            Assert.Equal(ConsistPreviewLayout.DefaultCarLengthMeters, layout.Cars[1].LengthMeters);
            Assert.Equal(ConsistPreviewLayout.DefaultCarLengthMeters, layout.Cars[2].LengthMeters);
            Assert.Equal(30f, layout.Cars[3].LengthMeters);
        }

        [Fact]
        public void Layout_DuplicateId_Throws()
        {
            var cars = new[]
            {
                new ConsistPreviewLayoutCar("car1", 20f),
                new ConsistPreviewLayoutCar("car1", 20f),
            };

            var ex = Assert.Throws<ArgumentException>(() => ConsistPreviewLayout.Create(cars));
            Assert.Contains("Duplicate", ex.Message);
        }

        [Fact]
        public void Layout_TryGetCar_And_IndexOf()
        {
            var cars = new[]
            {
                new ConsistPreviewLayoutCar("car1", 20f),
                new ConsistPreviewLayoutCar("car2", 25f),
            };

            var layout = ConsistPreviewLayout.Create(cars);

            Assert.True(layout.TryGetCar("car1", out var e1));
            Assert.Equal("car1", e1!.Id);

            Assert.True(layout.TryGetCar("car2", out var e2));
            Assert.Equal("car2", e2!.Id);

            Assert.False(layout.TryGetCar("car3", out _));
            Assert.False(layout.TryGetCar("", out _));
            Assert.False(layout.TryGetCar(null, out _));

            Assert.Equal(0, layout.IndexOf("car1"));
            Assert.Equal(1, layout.IndexOf("car2"));
            Assert.Equal(-1, layout.IndexOf("car3"));
            Assert.Equal(-1, layout.IndexOf(""));
            Assert.Equal(-1, layout.IndexOf(null));
        }

        [Fact]
        public void Layout_ZeroCars_EmptyLayout()
        {
            var layout = ConsistPreviewLayout.Create(Array.Empty<ConsistPreviewLayoutCar>());
            Assert.Equal(0, layout.Count);
            Assert.Equal(0f, layout.TotalLengthMeters);
        }

        // --------------------------------------------------------------------------
        // PreviewCamera tests
        // --------------------------------------------------------------------------

        [Fact]
        public void Camera_PitchClamp()
        {
            var cam = new PreviewCamera();

            cam.Orbit(0, -100f); // Try to go below minimum
            Assert.Equal(PreviewCamera.MinPitchDegrees, cam.PitchDegrees);

            cam.Orbit(0, 100f); // Try to go above maximum
            Assert.Equal(PreviewCamera.MaxPitchDegrees, cam.PitchDegrees);

            // Pitch is derived from the clamped value, so after the maximum clamp
            // a small positive delta can no longer exceed the default + delta.
            cam.Reset(animate: false);
            cam.Orbit(0, 10f); // Within range from the reset default
            Assert.Equal(PreviewCamera.DefaultPitchDegrees + 10f, cam.PitchDegrees);
        }

        [Fact]
        public void Camera_DistanceClamp()
        {
            var cam = new PreviewCamera();

            cam.Zoom(-100f); // Try to go below minimum
            Assert.Equal(PreviewCamera.MinDistanceMeters, cam.DistanceMeters);

            cam.Zoom(1000f); // Try to go above maximum
            Assert.Equal(PreviewCamera.MaxDistanceMeters, cam.DistanceMeters);

            // Distance is derived from the clamped value, so after the maximum
            // clamp a small positive delta cannot exceed the default + delta.
            cam.Reset(animate: false);
            cam.Zoom(5f); // Within range from the reset default
            Assert.Equal(PreviewCamera.DefaultDistanceMeters + 5f, cam.DistanceMeters);
        }

        [Fact]
        public void Camera_AzimuthNormalization()
        {
            var cam = new PreviewCamera();

            cam.Orbit(720f, 0); // Two full rotations
            Assert.Equal(0f, cam.AzimuthDegrees); // Normalized to [0, 360)

            cam.Orbit(-90f, 0);
            Assert.Equal(270f, cam.AzimuthDegrees);

            cam.Orbit(450f, 0);
            Assert.Equal(0f, cam.AzimuthDegrees); // 270 + 450 = 720 -> 0 (normalized to [0, 360))
        }

        [Fact]
        public void Camera_Opposite()
        {
            var cam = new PreviewCamera();
            float startAzimuth = cam.AzimuthDegrees;

            cam.Opposite(animate: false);
            float expected = PreviewCamera.NormalizeDegrees(startAzimuth + 180f);
            Assert.Equal(expected, cam.AzimuthDegrees, 3);

            cam.Opposite(animate: false);
            Assert.Equal(startAzimuth, cam.AzimuthDegrees, 3);
        }

        [Fact]
        public void Camera_Reset()
        {
            var cam = new PreviewCamera();

            cam.Orbit(100f, 20f);
            cam.Zoom(20f);
            cam.SetTarget(new PreviewCameraPoint(10f, 5f, -5f), animate: false);

            cam.Reset(animate: false);

            Assert.Equal(PreviewCamera.DefaultAzimuthDegrees, cam.AzimuthDegrees);
            Assert.Equal(PreviewCamera.DefaultPitchDegrees, cam.PitchDegrees);
            Assert.Equal(PreviewCamera.DefaultDistanceMeters, cam.DistanceMeters);
            Assert.Equal(PreviewCameraPoint.Zero, cam.Target);
        }

        [Fact]
        public void Camera_Transition_OverTime()
        {
            var cam = new PreviewCamera();

            cam.SetTarget(new PreviewCameraPoint(10f, 0f, 0f), animate: true);
            Assert.True(cam.IsTransitioning);

            // Advance half the transition duration
            cam.Update(PreviewCamera.TransitionDurationSeconds * 0.5f);
            Assert.True(cam.IsTransitioning);
            Assert.True(cam.Target.X > 0 && cam.Target.X < 10f);

            // Complete the transition
            cam.Update(PreviewCamera.TransitionDurationSeconds);
            Assert.False(cam.IsTransitioning);
            Assert.Equal(new PreviewCameraPoint(10f, 0f, 0f), cam.Target);
        }

        [Fact]
        public void Camera_UserInput_CancelsTransition()
        {
            var cam = new PreviewCamera();

            cam.SetTarget(new PreviewCameraPoint(100f, 0f, 0f), animate: true);
            Assert.True(cam.IsTransitioning);

            // User orbits -> cancels transition
            cam.Orbit(10f, 0f);
            Assert.False(cam.IsTransitioning);
            Assert.Equal(10f, cam.AzimuthDegrees); // Only the orbit delta applied
        }

        [Fact]
        public void Camera_LargeDelta_Capped()
        {
            var cam = new PreviewCamera();

            // Simulate app resume with large delta
            cam.Update(10f); // 10 seconds - should be capped to 0.25s
            Assert.False(cam.IsTransitioning); // No transition active, no change

            cam.SetTarget(new PreviewCameraPoint(10f, 0f, 0f), animate: true);
            cam.Update(10f); // Large delta during transition
            // The delta is capped at 0.25 s per update, so a 10 s delta only
            // advances the 0.35 s transition to 0.25 s: it is still animating
            // and the eased position has not reached the target yet.
            Assert.True(cam.IsTransitioning);
            Assert.Equal(new PreviewCameraPoint(0f, 0f, 0f), cam.Target);
        }

        // --------------------------------------------------------------------------
        // PreviewFlipAnimation tests
        // --------------------------------------------------------------------------

        [Fact]
        public void FlipAnimation_ReplaceNotToggle()
        {
            var anim = new PreviewFlipAnimation();

            // First call: set to flipped (180)
            anim.SetAuthoritative(true, animate: false);
            Assert.Equal(180f, anim.RotationDegrees, 1);
            Assert.False(anim.IsTransitioning);

            // Second call with SAME value: should NOT create a 360-degree rotation
            anim.SetAuthoritative(true, animate: false);
            Assert.Equal(180f, anim.RotationDegrees, 1);
            Assert.False(anim.IsTransitioning);

            // Set to not flipped (0)
            anim.SetAuthoritative(false, animate: false);
            Assert.Equal(0f, anim.RotationDegrees, 1);
        }

        [Fact]
        public void FlipAnimation_Animates()
        {
            var anim = new PreviewFlipAnimation();

            anim.SetAuthoritative(true, animate: true);
            Assert.True(anim.IsTransitioning);
            // SetAuthoritative only records the start/end of the animation; the
            // rotation itself is advanced exclusively by Update(), so it stays
            // at the authoritative start value (0) until the first Update.
            Assert.Equal(0f, anim.RotationDegrees);

            anim.Update(PreviewFlipAnimation.TransitionDurationSeconds);
            Assert.False(anim.IsTransitioning);
            Assert.Equal(180f, anim.RotationDegrees, 1);
        }

        // --------------------------------------------------------------------------
        // MstsPreviewMetadataReader tests
        // --------------------------------------------------------------------------

        [Fact]
        public void MetadataReader_MissingFile_ReturnsResultWithWarnings()
        {
            var result = MstsPreviewMetadataReader.Read("/nonexistent/path.wag");

            Assert.False(result.ParsedSuccessfully);
            Assert.Equal(MstsPreviewMetadataReader.DefaultLengthM, result.LengthM);
            Assert.True(result.WarningCount > 0);
            Assert.Contains(result.Warnings, w => w.Contains("does not exist"));
        }

        [Fact]
        public void MetadataReader_NullPath_ReturnsResultWithWarnings()
        {
            var result = MstsPreviewMetadataReader.Read(null);

            Assert.False(result.ParsedSuccessfully);
            Assert.Equal(MstsPreviewMetadataReader.DefaultLengthM, result.LengthM);
            Assert.True(result.WarningCount > 0);
        }

        [Fact]
        public void MetadataReader_DefaultLength_Is20m()
        {
            Assert.Equal(20f, MstsPreviewMetadataReader.DefaultLengthM);
        }

        [Fact]
        public void MetadataReader_FreightAnimSelected_OverMainShape()
        {
            string directory = CreateTempDirectory();
            try
            {
                // FreightAnim wins over WagonShape because the freight animation shape carries the
                // load-specific geometry, which is what the preview draws.
                File.WriteAllText(Path.Combine(directory, "car.wag"), SimisHeader + "\nWagon (\n" +
                    "   Size ( 2.5 3.0 18.5 )\n" +
                    "   WagonShape ( main.s )\n" +
                    "   FreightAnim ( freight.s 0 0 1 )\n" +
                    ")\n");
                File.WriteAllText(Path.Combine(directory, "main.s"), "main shape stub");
                File.WriteAllText(Path.Combine(directory, "freight.s"), "freight shape stub");

                var metadata = ReadRollingStock(Path.Combine(directory, "car.wag"));

                Assert.True(metadata.ParsedSuccessfully);
                Assert.Equal(18.5f, metadata.LengthM, 3);
                Assert.True(metadata.HasValidSize);
                Assert.Equal(2.5f, metadata!.WidthM!.Value, 3);
                Assert.Equal(3.0f, metadata.HeightM!.Value, 3);
                Assert.True(metadata.HasShape);
                Assert.EndsWith("main.s", metadata.MainShapePath!);
                Assert.EndsWith("freight.s", metadata.FreightShapePath!);
                Assert.EndsWith("freight.s", metadata.SelectedShapePath!);
                Assert.True(metadata.UsesFreightShape);
                Assert.Equal(0, metadata.WarningCount);
            }
            finally
            {
                DeleteTempDirectory(directory);
            }
        }

        [Fact]
        public void MetadataReader_NoSizeBlock_UsesDefaultLength()
        {
            string directory = CreateTempDirectory();
            try
            {
                File.WriteAllText(Path.Combine(directory, "car.wag"), SimisHeader + "\nWagon (\n" +
                    "   WagonShape ( main.s )\n" +
                    ")\n");
                File.WriteAllText(Path.Combine(directory, "main.s"), "main shape stub");

                var metadata = ReadRollingStock(Path.Combine(directory, "car.wag"));

                Assert.True(metadata.ParsedSuccessfully);
                Assert.False(metadata.HasValidSize);
                Assert.Equal(MstsPreviewMetadataReader.DefaultLengthM, metadata.LengthM);
                Assert.True(metadata.HasShape);
                Assert.False(metadata.UsesFreightShape);
                AssertWarning(metadata, message => message.Contains("No wagon(Size)"));
            }
            finally
            {
                DeleteTempDirectory(directory);
            }
        }

        [Fact]
        public void MetadataReader_InvalidLength_UsesDefaultLength()
        {
            string directory = CreateTempDirectory();
            try
            {
                // A negative length is not a usable physical length.
                File.WriteAllText(Path.Combine(directory, "car.wag"), SimisHeader + "\nWagon (\n" +
                    "   Size ( 2.5 3.0 -1 )\n" +
                    "   WagonShape ( main.s )\n" +
                    ")\n");
                File.WriteAllText(Path.Combine(directory, "main.s"), "main shape stub");

                var metadata = ReadRollingStock(Path.Combine(directory, "car.wag"));

                Assert.True(metadata.ParsedSuccessfully);
                Assert.False(metadata.HasValidSize);
                Assert.Equal(MstsPreviewMetadataReader.DefaultLengthM, metadata.LengthM);
                Assert.Equal(2.5f, metadata!.WidthM!.Value, 3);
                AssertWarning(metadata, message => message.Contains("invalid length"));
            }
            finally
            {
                DeleteTempDirectory(directory);
            }
        }

        [Fact]
        public void MetadataReader_MissingShapeFiles_WarnAndHaveNoShape()
        {
            string directory = CreateTempDirectory();
            try
            {
                // Both referenced shapes are deliberately absent from disk.
                File.WriteAllText(Path.Combine(directory, "car.wag"), SimisHeader + "\nWagon (\n" +
                    "   Size ( 2.5 3.0 18.5 )\n" +
                    "   WagonShape ( main.s )\n" +
                    "   FreightAnim ( freight.s 0 0 1 )\n" +
                    ")\n");

                var metadata = ReadRollingStock(Path.Combine(directory, "car.wag"));

                Assert.True(metadata.ParsedSuccessfully);
                Assert.True(metadata.HasValidSize);
                Assert.Null(metadata.MainShapePath);
                Assert.Null(metadata.FreightShapePath);
                Assert.Null(metadata.SelectedShapePath);
                Assert.False(metadata.HasShape);
                Assert.False(metadata.UsesFreightShape);
                AssertWarning(metadata, message => message.Contains("references missing shape"));
                AssertWarning(metadata, message => message.Contains("No drawable shape"));
            }
            finally
            {
                DeleteTempDirectory(directory);
            }
        }

        [Fact]
        public void MetadataReader_FreightAnimMissing_FallsBackToMainShape()
        {
            string directory = CreateTempDirectory();
            try
            {
                File.WriteAllText(Path.Combine(directory, "car.wag"), SimisHeader + "\nWagon (\n" +
                    "   Size ( 2.5 3.0 18.5 )\n" +
                    "   WagonShape ( main.s )\n" +
                    "   FreightAnim ( freight.s 0 0 1 )\n" +
                    ")\n");
                File.WriteAllText(Path.Combine(directory, "main.s"), "main shape stub");

                var metadata = ReadRollingStock(Path.Combine(directory, "car.wag"));

                Assert.True(metadata.ParsedSuccessfully);
                Assert.NotNull(metadata.MainShapePath);
                Assert.Null(metadata.FreightShapePath);
                Assert.Equal(metadata.MainShapePath, metadata.SelectedShapePath);
                Assert.True(metadata.HasShape);
                Assert.False(metadata.UsesFreightShape);
                AssertWarning(metadata, message => message.Contains("references missing shape"));
            }
            finally
            {
                DeleteTempDirectory(directory);
            }
        }

        [Fact]
        public void MetadataReader_EngineBlockFallback_WhenNoWagonBlock()
        {
            string directory = CreateTempDirectory();
            try
            {
                File.WriteAllText(Path.Combine(directory, "car.eng"), SimisHeader + "\nEngine (\n" +
                    "   Size ( 2.6 3.4 21.0 )\n" +
                    "   WagonShape ( engine.s )\n" +
                    ")\n");
                File.WriteAllText(Path.Combine(directory, "engine.s"), "engine shape stub");

                var metadata = ReadRollingStock(Path.Combine(directory, "car.eng"));

                Assert.True(metadata.ParsedSuccessfully);
                Assert.Equal(21.0f, metadata.LengthM, 3);
                Assert.True(metadata.HasShape);
                Assert.EndsWith("engine.s", metadata.SelectedShapePath!);
                Assert.False(metadata.UsesFreightShape);
            }
            finally
            {
                DeleteTempDirectory(directory);
            }
        }

        [Fact]
        public void MetadataReader_MissingFile_ReportsWarning()
        {
            string directory = CreateTempDirectory();
            try
            {
                string missing = Path.Combine(directory, "absent.wag");

                var metadata = ReadRollingStock(missing);

                Assert.False(metadata.ParsedSuccessfully);
                Assert.False(metadata.HasValidSize);
                Assert.Equal(MstsPreviewMetadataReader.DefaultLengthM, metadata.LengthM);
                Assert.Null(metadata.SelectedShapePath);
                AssertWarning(metadata, message => message.Contains("does not exist"));
            }
            finally
            {
                DeleteTempDirectory(directory);
            }
        }

        [Fact]
        public void MetadataReader_NoPath_ReportsWarning()
        {
            var metadata = MstsPreviewMetadataReader.Read("   ");

            Assert.False(metadata.ParsedSuccessfully);
            Assert.False(metadata.HasValidSize);
            Assert.Equal(MstsPreviewMetadataReader.DefaultLengthM, metadata.LengthM);
            Assert.Null(metadata.SelectedShapePath);
            AssertWarning(metadata, message => message.Contains("No rolling-stock path"));
        }

        // --------------------------------------------------------------------------
        // MstsPreviewMetadata tests
        // --------------------------------------------------------------------------

        [Fact]
        public void Metadata_HasShape_WhenSelectedShapePathNotNull()
        {
            var metadata = new MstsPreviewMetadata(
                "test.wag",
                true,
                20f,
                true,
                3f,
                4f,
                "main.s",
                "freight.s",
                "freight.s",
                true,
                Array.Empty<string>(),
                0);

            Assert.True(metadata.HasShape);
            Assert.Equal("freight.s", metadata.SelectedShapePath);
            Assert.True(metadata.UsesFreightShape);
        }

        [Fact]
        public void Metadata_HasShape_False_WhenNoShape()
        {
            var metadata = new MstsPreviewMetadata(
                "test.wag",
                true,
                20f,
                true,
                3f,
                4f,
                null,
                null,
                null,
                false,
                Array.Empty<string>(),
                0);

            Assert.False(metadata.HasShape);
            Assert.Null(metadata.SelectedShapePath);
            Assert.False(metadata.UsesFreightShape);
        }

        [Fact]
        public void Metadata_SelectedShapeDirectory()
        {
            var metadata = new MstsPreviewMetadata(
                "test.wag",
                true,
                20f,
                true,
                3f,
                4f,
                "main.s",
                null,
                "trains/wagon.s",
                false,
                Array.Empty<string>(),
                0);

            Assert.Equal("trains", metadata.SelectedShapeDirectory);
        }

        // --------------------------------------------------------------------------
        // Helpers for rolling-stock fixture tests
        // --------------------------------------------------------------------------

        // MSTS rolling-stock files begin with a SIMIS signature line, which STFReader reads and
        // discards; the actual content starts on line 2.
        private const string SimisHeader = "SIMISA@@@@@@@@@@JINX0v1_________v_0";

        private static MstsPreviewMetadata ReadRollingStock(string path)
        {
            // FileSystemCompat caches directory listings and known-missing paths statically, so the
            // cache must be cleared around each fixture read to keep the tests independent.
            ORTS.Common.FileSystemCompat.ClearCache();
            try
            {
                return MstsPreviewMetadataReader.Read(path);
            }
            finally
            {
                ORTS.Common.FileSystemCompat.ClearCache();
            }
        }

        private static string CreateTempDirectory()
        {
            string root = Path.Combine(Path.GetTempPath(), "orts-consist-preview-" + Guid.NewGuid().ToString("n"));
            Directory.CreateDirectory(root);
            return root;
        }

        private static void DeleteTempDirectory(string directory)
        {
            try
            {
                if (Directory.Exists(directory))
                    Directory.Delete(directory, true);
            }
            catch (IOException)
            {
                // Cleanup failures must not mask a real test result.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        private static void AssertWarning(MstsPreviewMetadata metadata, Predicate<string> contains)
        {
            Assert.True(metadata.WarningCount > 0, "Expected at least one warning.");
            foreach (string warning in metadata.Warnings)
            {
                if (contains(warning))
                    return;
            }
            Assert.True(false, $"No matching warning found in: {string.Join(" | ", metadata.Warnings)}");
        }
    }
}
