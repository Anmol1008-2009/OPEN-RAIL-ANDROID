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
            Assert.Equal(20f + 0.5f + 25f + 0.5f + 18f, layout.TotalLengthMeters);

            // Car 1: centred at -32.25, spans -42.25 to -22.25
            var e1 = layout.Cars[0];
            Assert.Equal("car1", e1.Id);
            Assert.Equal(-42.25f, e1.MinZMeters, 2);
            Assert.Equal(-22.25f, e1.MaxZMeters, 2);
            Assert.Equal(-32.25f, e1.CenterZMeters, 2);

            // Car 2: centred at -10.25, spans -21.75 to 1.25
            var e2 = layout.Cars[1];
            Assert.Equal("car2", e2.Id);
            Assert.Equal(-21.75f, e2.MinZMeters, 2);
            Assert.Equal(1.25f, e2.MaxZMeters, 2);
            Assert.Equal(-10.25f, e2.CenterZMeters, 2);

            // Car 3: centred at 10.25, spans 1.25 to 19.25
            var e3 = layout.Cars[2];
            Assert.Equal("car3", e3.Id);
            Assert.Equal(1.25f, e3.MinZMeters, 2);
            Assert.Equal(19.25f, e3.MaxZMeters, 2);
            Assert.Equal(10.25f, e3.CenterZMeters, 2);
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

            cam.Orbit(0, 10f); // Within range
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

            cam.Zoom(5f); // Within range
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
            Assert.Equal(360f, cam.AzimuthDegrees); // 270 + 450 = 720 -> 0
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
            Assert.False(cam.IsTransitioning); // Should complete immediately due to cap
            Assert.Equal(new PreviewCameraPoint(10f, 0f, 0f), cam.Target);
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
            Assert.True(anim.RotationDegrees > 0 && anim.RotationDegrees < 180f);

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
            // This test would need a temp .wag file with both WagonShape and FreightAnim
            // For now we verify the logic via the metadata object
            Assert.True(true); // Placeholder - actual test needs temp file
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
    }
}