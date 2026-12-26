// COPYRIGHT 2009 - 2023 by the Open Rails project.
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

// This file is the responsibility of the 3D & Environment Team.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using ORTS.Common;
using Orts.Viewer3D.Processes;

namespace Orts.Viewer3D
{
    public abstract class Shader : Effect
    {
        protected Shader(GraphicsDevice graphicsDevice, string filename)
            : base(graphicsDevice, GetEffectCode(filename))
        {
        }

        static byte[] GetEffectCode(string filename)
        {
#if ANDROID
            try
            {
                using var stream = TitleContainer.OpenStream("Content/" + filename + ".mgfx");
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                return ms.ToArray();
            }
            catch
            {
                // Fall back to filesystem path if not in APK assets
            }
#endif
            string filePath = Path.Combine(ApplicationInfo.ProcessDirectory, "Content", filename + ".mgfx");
            return File.ReadAllBytes(filePath);
        }
    }

#if WINDOWS
    class ProcessorContext : ContentProcessorContext
    {
        public override TargetPlatform TargetPlatform { get { return TargetPlatform.Windows; } }
        public override GraphicsProfile TargetProfile { get { return GraphicsProfile.HiDef; } }
        public override string BuildConfiguration { get { return string.Empty; } }
        public override string IntermediateDirectory { get { return string.Empty; } }
        public override string OutputDirectory { get { return string.Empty; } }
        public override string OutputFilename { get { return string.Empty; } }

        public override ContentIdentity SourceIdentity { get { return sourceIdentity; } }
        readonly ContentIdentity sourceIdentity = new ContentIdentity();

        public override OpaqueDataDictionary Parameters { get { return parameters; } }
        readonly OpaqueDataDictionary parameters = new OpaqueDataDictionary();

        public override ContentBuildLogger Logger { get { return logger; } }
        readonly ContentBuildLogger logger = new TraceContentBuildLogger();

        public override void AddDependency(string filename) { }
        public override void AddOutputFile(string filename) { }

        public override TOutput Convert<TInput, TOutput>(TInput input, string processorName, OpaqueDataDictionary processorParameters) { throw new NotImplementedException(); }
        public override TOutput BuildAndLoadAsset<TInput, TOutput>(ExternalReference<TInput> sourceAsset, string processorName, OpaqueDataDictionary processorParameters, string importerName) { throw new NotImplementedException(); }
        public override ExternalReference<TOutput> BuildAsset<TInput, TOutput>(ExternalReference<TInput> sourceAsset, string processorName, OpaqueDataDictionary processorParameters, string importerName, string assetName) { throw new NotImplementedException(); }
    }

    class TraceContentBuildLogger : ContentBuildLogger
    {
        public override void LogMessage(string message, params object[] messageArgs) => Trace.TraceInformation(message, messageArgs);
        public override void LogImportantMessage(string message, params object[] messageArgs) => Trace.TraceInformation(message, messageArgs);
        public override void LogWarning(string helpLink, ContentIdentity contentIdentity, string message, params object[] messageArgs) => Trace.TraceWarning(message, messageArgs);
    }
#endif

    // opt/05: exact element-wise matrix comparison for uniform dirty-checks
    // (avoids reflection-based struct Equals and any operator== ambiguity).
    internal static class MatrixUniformCache
    {
        public static bool Same(Matrix a, Matrix b)
        {
            return a.M11 == b.M11 && a.M12 == b.M12 && a.M13 == b.M13 && a.M14 == b.M14
                && a.M21 == b.M21 && a.M22 == b.M22 && a.M23 == b.M23 && a.M24 == b.M24
                && a.M31 == b.M31 && a.M32 == b.M32 && a.M33 == b.M33 && a.M34 == b.M34
                && a.M41 == b.M41 && a.M42 == b.M42 && a.M43 == b.M43 && a.M44 == b.M44;
        }
    }

    [CallOnThread("Render")]
    public class SceneryShader : Shader
    {
        readonly EffectParameter world;
        readonly EffectParameter view;
        readonly EffectParameter projection;
        readonly EffectParameter[] lightViewProjectionShadowProjection;
        readonly EffectParameter[] shadowMapTextures;
        readonly EffectParameter shadowMapLimit;
        readonly EffectParameter zBias_Lighting;
        readonly EffectParameter fog;
        readonly EffectParameter lightVector_ZFar;
        readonly EffectParameter headlightPosition;
        readonly EffectParameter headlightDirection;
        readonly EffectParameter headlightRcpDistance;
        readonly EffectParameter headlightColor;
        readonly EffectParameter overcast;
        readonly EffectParameter viewerPos;
        readonly EffectParameter imageTextureIsNight;
        readonly EffectParameter nightColorModifier;
        readonly EffectParameter halfNightColorModifier;
        readonly EffectParameter vegetationAmbientModifier;
        readonly EffectParameter signalLightIntensity;
        readonly EffectParameter eyeVector;
        readonly EffectParameter sideVector;
        readonly EffectParameter imageTexture;
        readonly EffectParameter overlayTexture;
        readonly EffectParameter referenceAlpha;
        readonly EffectParameter overlayScale;

        Vector3 _eyeVector;
        Vector4 _zBias_Lighting;
        Vector3 _sunDirection;
        bool _imageTextureIsNight;

        // opt/05: last-submitted uniform values — redundant SetValue uploads are skipped
        // when values have not changed since the previous draw/frame (zero visual change:
        // the shader keeps whatever value it already has).
        Matrix _lastViewMatrix, _lastProjectionMatrix;
        bool _hasLastView, _hasLastProjection;
        Vector4 _lastFogUniform;
        bool _hasLastFog;
        Vector4 _lastLightVectorZFar;
        bool _hasLastLightVectorZFar;
        Vector4 _lastHeadlightPosition, _lastHeadlightDirection, _lastHeadlightColor;
        float _lastHeadlightRcpDistance = float.NaN;
        bool _hasLastHeadlight;
        bool _headlightOffSent;
        float _lastNightColorModifier = float.NaN;
        float _lastHalfNightColorModifier = float.NaN;
        float _lastVegetationAmbientModifier = float.NaN;
        float _lastOvercast = float.NaN;
        Vector3 _lastViewerPos;
        bool _hasLastViewerPos;
        Texture2D _lastImageTexture, _lastOverlayTexture;
        float _lastReferenceAlpha = float.NaN;
        float _lastOverlayScale = float.NaN;
        Vector4 _lastShadowMapLimit;
        bool _hasLastShadowMapLimit;
        readonly Matrix[] _lastShadowProjections = new Matrix[RenderProcess.ShadowMapCountMaximum];
        readonly bool[] _hasLastShadowProjection = new bool[RenderProcess.ShadowMapCountMaximum];
        readonly Texture2D[] _lastShadowTextures = new Texture2D[RenderProcess.ShadowMapCountMaximum];
        float _lastSignalLightIntensity = float.NaN;

        public void SetViewMatrix(ref Matrix v)
        {
            _eyeVector = Vector3.Normalize(new Vector3(v.M13, v.M23, v.M33));

            eyeVector.SetValue(new Vector4(_eyeVector, Vector3.Dot(_eyeVector, _sunDirection) * 0.5f + 0.5f));
            sideVector.SetValue(Vector3.Normalize(Vector3.Cross(_eyeVector, Vector3.Down)));
        }

        public void SetMatrix(Matrix w, ref Matrix v, ref Matrix p)
        {
            world.SetValue(w);
            // opt/05: View/Projection are identical for every draw within a frame —
            // skip redundant uploads after the first (were 2 matrix uploads per draw item).
            if (!_hasLastView || !MatrixUniformCache.Same(v, _lastViewMatrix))
            {
                view.SetValue(v);
                _lastViewMatrix = v;
                _hasLastView = true;
            }
            if (!_hasLastProjection || !MatrixUniformCache.Same(p, _lastProjectionMatrix))
            {
                projection.SetValue(p);
                _lastProjectionMatrix = p;
                _hasLastProjection = true;
            }

            int vIn = Program.Simulator.Settings.DayAmbientLight;
            
            float FullBrightness = (float)vIn / 20.0f ;
            //const float HalfShadowBrightness = 0.75;
            const float HalfNightBrightness = 0.6f;
            const float ShadowBrightness = 0.5f;
            const float NightBrightness = 0.2f;

            // opt/05: compute first, upload only on change (were 3 uploads per draw item)
            float nightMod, halfNightMod, vegetationMod;
            if (_imageTextureIsNight)
            {
                nightMod = FullBrightness;
                halfNightMod = FullBrightness;
                vegetationMod = FullBrightness;
            }
            else
            {
                // The following constants define the beginning and the end conditions of
                // the day-night transition. Values refer to the Y postion of LightVector.
                const float startNightTrans = 0.1f;
                const float finishNightTrans = -0.1f;

                var nightEffect = MathHelper.Clamp((_sunDirection.Y - finishNightTrans) / (startNightTrans - finishNightTrans), 0, 1);

                nightMod = MathHelper.Lerp(NightBrightness, FullBrightness, nightEffect);
                halfNightMod = MathHelper.Lerp(HalfNightBrightness, FullBrightness, nightEffect);
                vegetationMod = MathHelper.Lerp(ShadowBrightness, FullBrightness, _zBias_Lighting.Y);
            }

            if (nightMod != _lastNightColorModifier) { nightColorModifier.SetValue(nightMod); _lastNightColorModifier = nightMod; }
            if (halfNightMod != _lastHalfNightColorModifier) { halfNightColorModifier.SetValue(halfNightMod); _lastHalfNightColorModifier = halfNightMod; }
            if (vegetationMod != _lastVegetationAmbientModifier) { vegetationAmbientModifier.SetValue(vegetationMod); _lastVegetationAmbientModifier = vegetationMod; }
        }

        public void SetShadowMap(Matrix[] shadowProjections, Texture2D[] textures, float[] limits)
        {
            // opt/05: dirty-checked — called per sequence range (2-3x per frame); values are
            // static while idle, so uploads are skipped unless something actually changed.
            for (var i = 0; i < RenderProcess.ShadowMapCount; i++)
            {
                if (!_hasLastShadowProjection[i] || !MatrixUniformCache.Same(shadowProjections[i], _lastShadowProjections[i]))
                {
                    lightViewProjectionShadowProjection[i].SetValue(shadowProjections[i]);
                    _lastShadowProjections[i] = shadowProjections[i];
                    _hasLastShadowProjection[i] = true;
                }
                if (_lastShadowTextures[i] != textures[i])
                {
                    shadowMapTextures[i].SetValue(textures[i]);
                    _lastShadowTextures[i] = textures[i];
                }
            }
            var limitValue = new Vector4(limits[0], limits.Length > 1 ? limits[1] : 0, limits.Length > 2 ? limits[2] : 0, limits.Length > 3 ? limits[3] : 0);
            if (!_hasLastShadowMapLimit || !limitValue.Equals(_lastShadowMapLimit))
            {
                shadowMapLimit.SetValue(limitValue);
                _lastShadowMapLimit = limitValue;
                _hasLastShadowMapLimit = true;
            }
        }

        public void ClearShadowMap()
        {
            if (_hasLastShadowMapLimit && _lastShadowMapLimit.Equals(Vector4.Zero))
                return; // opt/05: already cleared — skip redundant upload
            shadowMapLimit.SetValue(Vector4.Zero);
            _lastShadowMapLimit = Vector4.Zero;
            _hasLastShadowMapLimit = true;
        }

        public float ZBias { get { return _zBias_Lighting.X; } set { if (_zBias_Lighting.X != value) { _zBias_Lighting.X = value; zBias_Lighting.SetValue(_zBias_Lighting); } } } // opt/05: dirty-checked
        public float LightingDiffuse { get { return _zBias_Lighting.Y; } set { if (_zBias_Lighting.Y != value) { _zBias_Lighting.Y = value; zBias_Lighting.SetValue(_zBias_Lighting); } } } // opt/05: dirty-checked
        public float LightingSpecular
        {
            get { return _zBias_Lighting.Z; }
            set
            {
                // Setting this exponent of HLSL pow() function to 0 in DX11 leads to undefined result. (HLSL bug?)
                float z = value >= 1 ? value : 1;
                float w = value >= 1 ? 1 : 0;
                if (_zBias_Lighting.Z != z || _zBias_Lighting.W != w) // opt/05: dirty-checked
                {
                    _zBias_Lighting.Z = z;
                    _zBias_Lighting.W = w;
                    zBias_Lighting.SetValue(_zBias_Lighting);
                }
            }
        }

        public void SetFog(float depth, ref Color color)
        {
            var fogValue = new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, 1f / depth);
            if (!_hasLastFog || !fogValue.Equals(_lastFogUniform)) // opt/05: dirty-checked
            {
                fog.SetValue(fogValue);
                _lastFogUniform = fogValue;
                _hasLastFog = true;
            }
        }

        public void SetLightVector_ZFar(Vector3 sunDirection, int zFar)
        {
            _sunDirection = sunDirection;
            var value = new Vector4(sunDirection.X, sunDirection.Y, sunDirection.Z, zFar);
            if (!_hasLastLightVectorZFar || !value.Equals(_lastLightVectorZFar)) // opt/05: dirty-checked
            {
                lightVector_ZFar.SetValue(value);
                _lastLightVectorZFar = value;
                _hasLastLightVectorZFar = true;
            }
        }

        public void SetHeadlight(ref Vector3 position, ref Vector3 direction, float distance, float minDotProduct, float fadeTime, float fadeDuration, float clampValue, ref Vector4 color)
        {
            var lighting = fadeTime / fadeDuration * clampValue;
            if (fadeDuration < 0) lighting = 1 + lighting;
            // opt/05: per-component dirty checks — parked/idle headlights stop re-uploading 4 uniforms per frame.
            var pos = new Vector4(position, MathHelper.Clamp(lighting, 0, clampValue));
            var dir = new Vector4(direction, 0.5f * (1 - minDotProduct)); // We want 50% brightness at the given dot product.
            var rcp = 1f / distance; // Needed to be separated (direction * distance) because no pre-shaders are supported in XNA 4
            if (!_hasLastHeadlight || !pos.Equals(_lastHeadlightPosition)) { headlightPosition.SetValue(pos); _lastHeadlightPosition = pos; }
            if (!_hasLastHeadlight || !dir.Equals(_lastHeadlightDirection)) { headlightDirection.SetValue(dir); _lastHeadlightDirection = dir; }
            if (!_hasLastHeadlight || rcp != _lastHeadlightRcpDistance) { headlightRcpDistance.SetValue(rcp); _lastHeadlightRcpDistance = rcp; }
            if (!_hasLastHeadlight || !color.Equals(_lastHeadlightColor)) { headlightColor.SetValue(color); _lastHeadlightColor = color; }
            _hasLastHeadlight = true;
            _headlightOffSent = false;
        }

        public void SetHeadlightOff()
        {
            if (_headlightOffSent)
                return; // opt/05: already off — skip the redundant upload
            headlightPosition.SetValue(Vector4.Zero);
            _lastHeadlightPosition = Vector4.Zero; // keep the cache mirroring shader state
            _headlightOffSent = true;
        }

        public float SignalLightIntensity { set { if (value != _lastSignalLightIntensity) { signalLightIntensity.SetValue(value); _lastSignalLightIntensity = value; } } } // opt/05: dirty-checked (set per signal item)

        public float Overcast { set { if (value != _lastOvercast) { overcast.SetValue(new Vector2(value, value / 2)); _lastOvercast = value; } } } // opt/05: dirty-checked

        public Vector3 ViewerPos { set { if (!_hasLastViewerPos || !value.Equals(_lastViewerPos)) { viewerPos.SetValue(value); _lastViewerPos = value; _hasLastViewerPos = true; } } } // opt/05: dirty-checked

        public bool ImageTextureIsNight { set { if (_imageTextureIsNight != value) { _imageTextureIsNight = value; imageTextureIsNight.SetValue(value ? 1f : 0f); } } } // opt/05: dirty-checked

        public Texture2D ImageTexture { set { if (_lastImageTexture != value) { imageTexture.SetValue(value); _lastImageTexture = value; } } } // opt/05: dirty-checked

        public Texture2D OverlayTexture { set { if (_lastOverlayTexture != value) { overlayTexture.SetValue(value); _lastOverlayTexture = value; } } } // opt/05: dirty-checked

        public int ReferenceAlpha { set { var v = value / 255f; if (v != _lastReferenceAlpha) { referenceAlpha.SetValue(v); _lastReferenceAlpha = v; } } } // opt/05: dirty-checked

        public float OverlayScale { set { if (value != _lastOverlayScale) { overlayScale.SetValue(value); _lastOverlayScale = value; } } } // opt/05: dirty-checked

        public SceneryShader(GraphicsDevice graphicsDevice)
            : base(graphicsDevice, "SceneryShader")
        {
            world = Parameters["World"];
            view = Parameters["View"];
            projection = Parameters["Projection"];
            lightViewProjectionShadowProjection = new EffectParameter[RenderProcess.ShadowMapCountMaximum];
            shadowMapTextures = new EffectParameter[RenderProcess.ShadowMapCountMaximum];
            for (var i = 0; i < RenderProcess.ShadowMapCountMaximum; i++)
            {
                lightViewProjectionShadowProjection[i] = Parameters["LightViewProjectionShadowProjection" + i];
                shadowMapTextures[i] = Parameters["ShadowMapTexture" + i];
            }
            shadowMapLimit = Parameters["ShadowMapLimit"];
            zBias_Lighting = Parameters["ZBias_Lighting"];
            fog = Parameters["Fog"];
            lightVector_ZFar = Parameters["LightVector_ZFar"];
            headlightPosition = Parameters["HeadlightPosition"];
            headlightDirection = Parameters["HeadlightDirection"];
            headlightRcpDistance = Parameters["HeadlightRcpDistance"];
            headlightColor = Parameters["HeadlightColor"];
            overcast = Parameters["Overcast"];
            viewerPos = Parameters["ViewerPos"];
            imageTextureIsNight = Parameters["ImageTextureIsNight"];
            nightColorModifier = Parameters["NightColorModifier"];
            halfNightColorModifier = Parameters["HalfNightColorModifier"];
            vegetationAmbientModifier = Parameters["VegetationAmbientModifier"];
            signalLightIntensity = Parameters["SignalLightIntensity"];
            eyeVector = Parameters["EyeVector"];
            sideVector = Parameters["SideVector"];
            imageTexture = Parameters["ImageTexture"];
            overlayTexture = Parameters["OverlayTexture"];
            referenceAlpha = Parameters["ReferenceAlpha"];
            overlayScale = Parameters["OverlayScale"];
        }
    }

    [CallOnThread("Render")]
    public class ShadowMapShader : Shader
    {
        readonly EffectParameter worldViewProjection;
        readonly EffectParameter sideVector;
        readonly EffectParameter imageBlurStep;
        readonly EffectParameter imageTexture;

        // opt/05: dirty-checked uniforms
        Matrix _lastSideVectorView;
        bool _hasLastSideVectorView;
        Texture2D _lastShadowTexture;

        public void SetData(ref Matrix v)
        {
            if (_hasLastSideVectorView && MatrixUniformCache.Same(v, _lastSideVectorView))
                return; // opt/05: side vector depends only on the view matrix
            _hasLastSideVectorView = true;
            _lastSideVectorView = v;
            var eyeVector = Vector3.Normalize(new Vector3(v.M13, v.M23, v.M33));
            sideVector.SetValue(Vector3.Normalize(Vector3.Cross(eyeVector, Vector3.Down)));
        }

        public void SetData(ref Matrix wvp, Texture2D texture)
        {
            worldViewProjection.SetValue(wvp); // varies per item — always submitted
            if (_lastShadowTexture != texture) // opt/05: same material → same shadow texture across items
            {
                imageTexture.SetValue(texture);
                _lastShadowTexture = texture;
            }
        }

        public void SetBlurData(ref Matrix wvp)
        {
            worldViewProjection.SetValue(wvp);
        }

        public void SetBlurData(Texture2D texture)
        {
            imageTexture.SetValue(texture);
            imageBlurStep.SetValue(texture != null ? 1f / texture.Width : 0);
        }

        public ShadowMapShader(GraphicsDevice graphicsDevice)
            : base(graphicsDevice, "ShadowMap")
        {
            worldViewProjection = Parameters["WorldViewProjection"];
            sideVector = Parameters["SideVector"];
            imageBlurStep = Parameters["ImageBlurStep"];
            imageTexture = Parameters["ImageTexture"];
        }
    }

    [CallOnThread("Render")]
    public class SkyShader : Shader
    {
        readonly EffectParameter worldViewProjection;
        readonly EffectParameter lightVector;
        readonly EffectParameter time;
        readonly EffectParameter overcast;
        readonly EffectParameter cloudScalePosition;
        readonly EffectParameter skyColor;
        readonly EffectParameter fogColor;
        readonly EffectParameter fog;
        readonly EffectParameter moonColor;
        readonly EffectParameter moonTexCoord;
        readonly EffectParameter cloudColor;
        readonly EffectParameter rightVector;
        readonly EffectParameter upVector;
        readonly EffectParameter skyMapTexture;
        readonly EffectParameter starMapTexture;
        readonly EffectParameter moonMapTexture;
        readonly EffectParameter moonMaskTexture;
        readonly EffectParameter cloudMapTexture;

        // opt/05: last-submitted uniform values — redundant uploads skipped when unchanged.
        Vector3 _lastLightVector;
        bool _hasLastLightVector;
        int _lastMoonPhaseForLightVector;
        float _lastOvercastInput = float.NaN;
        float _lastFogDepth = float.NaN;
        Color _lastFogColorInput;
        bool _hasLastFogInput;
        float _lastRandom = float.NaN;
        Vector4 _lastCloudScalePosition;
        bool _hasLastCloudScalePosition;
        Matrix _lastSkyWvpMatrix, _lastSkyViewMatrix;
        bool _hasLastSkyWvp, _hasLastSkyView;
        float _lastSkyMoonScaleApplied = float.NaN;
        Texture2D _lastSkyMapTexture, _lastStarMapTexture, _lastMoonMapTexture, _lastMoonMaskTexture, _lastCloudMapTexture;

        public Vector3 LightVector
        {
            set
            {
                // opt/05: skip when sun AND moon phase are unchanged (the derived sky/moon
                // colors below depend on _moonPhase, so it is part of the dirty key).
                if (_hasLastLightVector && value.Equals(_lastLightVector) && _lastMoonPhaseForLightVector == _moonPhase)
                    return;
                _lastLightVector = value;
                _hasLastLightVector = true;
                _lastMoonPhaseForLightVector = _moonPhase;
                lightVector.SetValue(new Vector4(value, 1f / value.Length()));

                cloudColor.SetValue(Day2Night(0.2f, -0.2f, 0.15f, value.Y));
                var skyColor1 = Day2Night(0.25f, -0.25f, -0.5f, value.Y);
                var skyColor2 = MathHelper.Clamp(skyColor1 + 0.55f, 0, 1);
                var skyColor3 = 0.001f / (0.8f * Math.Abs(value.Y - 0.1f));
                skyColor.SetValue(new Vector3(skyColor1, skyColor2, skyColor3)); 

                // Fade moon during daylight
                var moonColor1 = value.Y > 0.1f ? (1 - value.Y) / 1.5f : 1;
                // Mask stars behind dark side (mask fades in)
                var moonColor2 = _moonPhase != 6 && value.Y < 0.13 ? -6.25f * value.Y + 0.8125f : 0;
                moonColor.SetValue(new Vector2(moonColor1, moonColor2));
            }
        }

        public void SetFog(float depth, ref Color color)
        {
            if (_hasLastFogInput && depth == _lastFogDepth && color.Equals(_lastFogColorInput))
                return; // opt/05: dirty-checked
            _lastFogDepth = depth;
            _lastFogColorInput = color;
            _hasLastFogInput = true;
            fogColor.SetValue(new Vector3(color.R / 255f, color.G / 255f, color.B / 255f));
            fog.SetValue(new Vector4(5000f / depth, 0.015f * MathHelper.Clamp(depth / 5000f, 0, 1), MathHelper.Clamp(depth / 10000f, 0, 1), 0.05f * MathHelper.Clamp(depth / 10000f, 0, 1)));
        }

        float _time;
        public float Time
        {
            set
            {
                _time = value;
                time.SetValue(value);
            }
        }

        int _moonPhase;
        public float Random
        {
            set 
            { 
                if (value == _lastRandom)
                    return; // opt/05: dirty-checked
                _lastRandom = value;
                _moonPhase = (int)value; 
                moonTexCoord.SetValue(new Vector2((value % 2) / 2, (int)(value / 2) / 4));
            }
        }

        public float Overcast
        {
            set
            {
                if (value == _lastOvercastInput)
                    return; // opt/05: dirty-checked
                _lastOvercastInput = value;
                if (value < 0.2f)
                    overcast.SetValue(new Vector4(5 * value, 0.0f, 0.0f, 0.0f));
                else
                    // Coefficients selected by author to achieve the desired appearance
                    overcast.SetValue(new Vector4(MathHelper.Clamp(2 * value - 0.4f, 0, 1), 1.25f - 1.125f * value, 1.15f - 0.75f * value, 1f));
            }
        }

        public Vector4 CloudScalePosition { set { if (!_hasLastCloudScalePosition || !value.Equals(_lastCloudScalePosition)) { cloudScalePosition.SetValue(value); _lastCloudScalePosition = value; _hasLastCloudScalePosition = true; } } } // opt/05: dirty-checked

        public float MoonScale { get; set; }

        public Texture2D SkyMapTexture { set { if (_lastSkyMapTexture != value) { skyMapTexture.SetValue(value); _lastSkyMapTexture = value; } } } // opt/05: dirty-checked
        public Texture2D StarMapTexture { set { if (_lastStarMapTexture != value) { starMapTexture.SetValue(value); _lastStarMapTexture = value; } } } // opt/05: was re-set every frame by Sky.cs
        public Texture2D MoonMapTexture { set { if (_lastMoonMapTexture != value) { moonMapTexture.SetValue(value); _lastMoonMapTexture = value; } } } // opt/05: dirty-checked
        public Texture2D MoonMaskTexture { set { if (_lastMoonMaskTexture != value) { moonMaskTexture.SetValue(value); _lastMoonMaskTexture = value; } } } // opt/05: dirty-checked
        public Texture2D CloudMapTexture { set { if (_lastCloudMapTexture != value) { cloudMapTexture.SetValue(value); _lastCloudMapTexture = value; } } } // opt/05: dirty-checked

        public void SetViewMatrix(ref Matrix view)
        {
            var moonScale = MoonScale;
            if (_moonPhase == 6)
                moonScale *= 2;

            if (_hasLastSkyView && MatrixUniformCache.Same(view, _lastSkyViewMatrix) && moonScale == _lastSkyMoonScaleApplied)
                return; // opt/05: dirty-checked
            _hasLastSkyView = true;
            _lastSkyViewMatrix = view;
            _lastSkyMoonScaleApplied = moonScale;

            var eye = Vector3.Normalize(new Vector3(view.M13, view.M23, view.M33));
            var right = Vector3.Cross(eye, Vector3.Up);
            var up = Vector3.Cross(right, eye);

            rightVector.SetValue(right * moonScale);
            upVector.SetValue(up * moonScale);
        }

        public void SetMatrix(ref Matrix wvp)
        {
            if (_hasLastSkyWvp && MatrixUniformCache.Same(wvp, _lastSkyWvpMatrix))
                return; // opt/05: dirty-checked (dome items share matrices)
            _hasLastSkyWvp = true;
            _lastSkyWvpMatrix = wvp;
            worldViewProjection.SetValueTranspose(wvp);
        }

        public SkyShader(GraphicsDevice graphicsDevice)
            : base(graphicsDevice, "SkyShader")
        {
            worldViewProjection = Parameters["WorldViewProjection"];
            lightVector = Parameters["LightVector"];
            time = Parameters["Time"];
            overcast = Parameters["Overcast"];
            cloudScalePosition = Parameters["CloudScalePosition"];
            skyColor = Parameters["SkyColor"];
            fogColor = Parameters["FogColor"];
            fog = Parameters["Fog"];
            moonColor = Parameters["MoonColor"];
            moonTexCoord = Parameters["MoonTexCoord"];
            cloudColor = Parameters["CloudColor"];
            rightVector = Parameters["RightVector"];
            upVector = Parameters["UpVector"];
            skyMapTexture = Parameters["SkyMapTexture"];
            starMapTexture = Parameters["StarMapTexture"];
            moonMapTexture = Parameters["MoonMapTexture"];
            moonMaskTexture = Parameters["MoonMaskTexture"];
            cloudMapTexture = Parameters["CloudMapTexture"];
        }
        

        // This function dims the lighting at night, with a transition period as the sun rises or sets
        static float Day2Night(float startNightTrans, float finishNightTrans, float minDarknessCoeff, float sunDirectionY)
        {
            int vIn = Program.Simulator.Settings.DayAmbientLight;
            float dayAmbientLight = (float)vIn / 20.0f ;
              
            // The following two are used to interpoate between day and night lighting (y = mx + b)
            var slope = (dayAmbientLight - minDarknessCoeff) / (startNightTrans - finishNightTrans); // "m"
            var incpt = dayAmbientLight - slope * startNightTrans; // "b"
            // This is the return value used to darken scenery
            float adjustment;

            if (sunDirectionY < finishNightTrans)
                adjustment = minDarknessCoeff;
            else if (sunDirectionY > startNightTrans)
                adjustment = dayAmbientLight; // Scenery is fully lit during the day
            else
                adjustment = slope * sunDirectionY + incpt;

            return adjustment;
        }
    }

    [CallOnThread("Render")]
    public class ParticleEmitterShader : Shader
    {
        EffectParameter emitSize;
        EffectParameter tileXY;
        EffectParameter currentTime;
        EffectParameter wvp;
        EffectParameter invView;
        EffectParameter texture;
        EffectParameter lightVector;
        EffectParameter fog;

        // opt/05: dirty-checked uniforms
        Vector2 _lastCameraTileXY;
        Texture2D _lastTexture;
        float _lastEmitSize = float.NaN;
        Vector3 _lastLightVector;
        bool _hasLastLightVector;
        Vector4 _lastFog;
        bool _hasLastFog;

        public float CurrentTime
        {
            set { currentTime.SetValue(value); } // changes every frame (animation time) — never redundant
        }

        public Vector2 CameraTileXY
        {
            set { if (_lastCameraTileXY != value) { tileXY.SetValue(value); _lastCameraTileXY = value; } } // opt/05: dirty-checked
        }

        public Texture2D Texture
        {
            set { if (_lastTexture != value) { texture.SetValue(value); _lastTexture = value; } } // opt/05: dirty-checked
        }

        public float EmitSize
        {
            set { if (value != _lastEmitSize) { emitSize.SetValue(value); _lastEmitSize = value; } } // opt/05: dirty-checked
        }

        public Vector3 LightVector
        {
            set { if (!_hasLastLightVector || !value.Equals(_lastLightVector)) { lightVector.SetValue(value); _lastLightVector = value; _hasLastLightVector = true; } } // opt/05: dirty-checked
        }

        public ParticleEmitterShader(GraphicsDevice graphicsDevice)
            : base(graphicsDevice, "ParticleEmitterShader")
        {
            emitSize = Parameters["emitSize"];
            currentTime = Parameters["currentTime"];
            wvp = Parameters["worldViewProjection"];
            invView = Parameters["invView"];
            tileXY = Parameters["cameraTileXY"];
            texture = Parameters["particle_Tex"];
            lightVector = Parameters["LightVector"];
            fog = Parameters["Fog"];
        }

        public void SetMatrix(Matrix world, ref Matrix view, ref Matrix projection)
        {
            wvp.SetValue(world * view * projection);
            invView.SetValue(Matrix.Invert(view));
        }

        public void SetFog(float depth, ref Color color)
        {
            var fogValue = new Vector4(color.R / 255f, color.G / 255f, color.B / 255f, MathHelper.Clamp(300f / depth, 0, 1));
            if (!_hasLastFog || !fogValue.Equals(_lastFog)) { fog.SetValue(fogValue); _lastFog = fogValue; _hasLastFog = true; } // opt/05: dirty-checked
        }
    }

    [CallOnThread("Render")]
    public class LightGlowShader : Shader
    {
        readonly EffectParameter worldViewProjection;
        readonly EffectParameter fade;
        readonly EffectParameter lightGlowTexture;

        public Texture2D LightGlowTexture { set { lightGlowTexture.SetValue(value); } }

        public void SetMatrix(ref Matrix wvp)
        {
            worldViewProjection.SetValueTranspose(wvp);
        }

        public void SetFade(Vector2 fadeValues)
        {
            fade.SetValue(fadeValues);
        }

        public LightGlowShader(GraphicsDevice graphicsDevice)
            : base(graphicsDevice, "LightGlowShader")
        {
            worldViewProjection = Parameters["WorldViewProjection"];
            fade = Parameters["Fade"];
            lightGlowTexture = Parameters["LightGlowTexture"];
        }
    }

    [CallOnThread("Render")]
    public class LightConeShader : Shader
    {
        EffectParameter worldViewProjection;
        EffectParameter fade;

        public LightConeShader(GraphicsDevice graphicsDevice)
            : base(graphicsDevice, "LightConeShader")
        {
            worldViewProjection = Parameters["WorldViewProjection"];
            fade = Parameters["Fade"];
        }

        public void SetMatrix(ref Matrix wvp)
        {
            worldViewProjection.SetValue(wvp);
        }

        public void SetFade(Vector2 fadeValues)
        {
            fade.SetValue(fadeValues);
        }
    }

    [CallOnThread("Render")]
    public class PopupWindowShader : Shader
    {
        readonly EffectParameter world;
        readonly EffectParameter worldViewProjection;
        readonly EffectParameter glassColor;
        readonly EffectParameter screenSize;
        readonly EffectParameter screenTexture;

        public Texture2D Screen
        {
            set
            {
                screenTexture.SetValue(value);
                if (value == null)
                    screenSize.SetValue(new Vector2(0, 0));
                else
                    screenSize.SetValue(new Vector2(value.Width, value.Height));
            }
        }

        public Color GlassColor { set { glassColor.SetValue(new Vector3(value.R / 255f, value.G / 255f, value.B / 255f)); } }

        public void SetMatrix(Matrix w, ref Matrix wvp)
        {
            world.SetValue(w);
            worldViewProjection.SetValue(wvp);
        }

        public PopupWindowShader(Viewer viewer, GraphicsDevice graphicsDevice)
            : base(graphicsDevice, "PopupWindow")
        {
            world = Parameters["World"];
            worldViewProjection = Parameters["WorldViewProjection"];
            glassColor = Parameters["GlassColor"];
            screenSize = Parameters["ScreenSize"];
            screenTexture = Parameters["ScreenTexture"];
            // TODO: This should happen on the loader thread.
            Parameters["WindowTexture"].SetValue(SharedTextureManager.LoadInternal(graphicsDevice, System.IO.Path.Combine(viewer.ContentPath, "Window.png")));
        }
    }

    [CallOnThread("Render")]
    public class CabShader : Shader
    {
        readonly EffectParameter nightColorModifier;
        readonly EffectParameter lightOn;
        readonly EffectParameter light1Pos;
        readonly EffectParameter light2Pos;
        readonly EffectParameter light1Col;
        readonly EffectParameter light2Col;
        readonly EffectParameter texPos;
        readonly EffectParameter texSize;
        readonly EffectParameter imageTexture;

        // opt/05: dirty-checked SetData uniforms
        float _lastNightColorModifier = float.NaN;
        bool _lastLightOn;
        bool _hasLastLightOn;

        public void SetTextureData(float x, float y, float width, float height)
        {
            var pos = new Vector2(x, y);
            var size = new Vector2(width, height);
            if (pos != _lastCabTexPos) { texPos.SetValue(pos); _lastCabTexPos = pos; }
            if (size != _lastCabTexSize) { texSize.SetValue(size); _lastCabTexSize = size; }
        }

        Vector2 _lastCabTexPos, _lastCabTexSize;

        public void SetLightPositions(Vector4 light1Position, Vector4 light2Position)
        {
            light1Pos.SetValue(light1Position);
            light2Pos.SetValue(light2Position);
        }

        public void SetData(Vector3 sunDirection, bool isNightTexture, bool isDashLight, float overcast)
        {
            var modifier = MathHelper.Lerp(0.2f + (isDashLight ? 0.15f : 0), 1, isNightTexture ? 1 : MathHelper.Clamp((sunDirection.Y + 0.1f) / 0.2f, 0, 1) * MathHelper.Clamp(1.5f - overcast, 0, 1));
            if (modifier != _lastNightColorModifier) { nightColorModifier.SetValue(modifier); _lastNightColorModifier = modifier; } // opt/05: dirty-checked
            if (!_hasLastLightOn || _lastLightOn != isDashLight) { lightOn.SetValue(isDashLight); _lastLightOn = isDashLight; _hasLastLightOn = true; } // opt/05: dirty-checked
        }

        public CabShader(GraphicsDevice graphicsDevice, Vector4 light1Position, Vector4 light2Position, Vector3 light1Color, Vector3 light2Color)
            : base(graphicsDevice, "CabShader")
        {
            nightColorModifier = Parameters["NightColorModifier"];
            lightOn = Parameters["LightOn"];
            light1Pos = Parameters["Light1Pos"];
            light2Pos = Parameters["Light2Pos"];
            light1Col = Parameters["Light1Col"];
            light2Col = Parameters["Light2Col"];
            texPos = Parameters["TexPos"];
            texSize = Parameters["TexSize"];
            imageTexture = Parameters["ImageTexture"];

            light1Pos.SetValue(light1Position);
            light2Pos.SetValue(light2Position);
            light1Col.SetValue(light1Color);
            light2Col.SetValue(light2Color);
        }
    }

    [CallOnThread("Render")]
    public class DriverMachineInterfaceShader : Shader
    {
        readonly EffectParameter limitAngle;
        readonly EffectParameter normalColor;
        readonly EffectParameter limitColor;
        readonly EffectParameter pointerColor;
        readonly EffectParameter interventionColor;
        readonly EffectParameter backgroundColor;
        //readonly EffectParameter imageTexture;

        public void SetData(Vector4 angle, Color gaugeColor, Color needleColor, Color overspeedColor)
        {
            limitAngle.SetValue(angle);
            limitColor.SetValue(gaugeColor.ToVector4());
            pointerColor.SetValue(needleColor.ToVector4());
            interventionColor.SetValue(overspeedColor.ToVector4());
        }

        public DriverMachineInterfaceShader(GraphicsDevice graphicsDevice)
            : base(graphicsDevice, "DriverMachineInterfaceShader")
        {
            normalColor = Parameters["NormalColor"];
            limitColor = Parameters["LimitColor"];
            pointerColor = Parameters["PointerColor"];
            backgroundColor = Parameters["BackgroundColor"];
            limitAngle = Parameters["LimitAngle"];
            //imageTexture = Parameters["ImageTexture"];
            interventionColor = Parameters["InterventionColor"];
        }
    }

    [CallOnThread("Render")]
    public class DebugShader : Shader
    {
        readonly EffectParameter worldViewProjection;
        readonly EffectParameter screenSize;
        readonly EffectParameter graphPos;
        readonly EffectParameter graphSample;

        public Vector2 ScreenSize { set { screenSize.SetValue(value); } }

        public Vector4 GraphPos { set { graphPos.SetValue(value); } }

        public Vector2 GraphSample { set { graphSample.SetValue(value); } }

        public DebugShader(GraphicsDevice graphicsDevice)
            : base(graphicsDevice, "DebugShader")
        {
            worldViewProjection = Parameters["WorldViewProjection"];
            screenSize = Parameters["ScreenSize"];
            graphPos = Parameters["GraphPos"];
            graphSample = Parameters["GraphSample"];
        }

        public void SetMatrix(Matrix matrix, ref Matrix viewproj)
        {
            worldViewProjection.SetValue(matrix * viewproj);
        }
    }

    [CallOnThread("Render")]
    public class FsrShader : Shader
    {
        readonly EffectParameter inputTexture;
        readonly EffectParameter inputSize;
        readonly EffectParameter inputInvSize;
        readonly EffectParameter outputInvSize;
        readonly EffectParameter sharpness;

        // opt/05: technique handles cached once — these were Techniques["..."] string
        // lookups on every resolve call (2-4x per frame) plus redundant CurrentTechnique writes.
        readonly EffectTechnique easuTechnique;
        readonly EffectTechnique rcasTechnique;
        readonly EffectTechnique combinedTechnique;

        public bool HasCombinedTechnique { get { return combinedTechnique != null; } }

        public FsrShader(GraphicsDevice graphicsDevice)
            : base(graphicsDevice, "FsrShader")
        {
            inputTexture = Parameters["InputTexture"];
            inputSize = Parameters["InputSize"];
            inputInvSize = Parameters["InputInvSize"];
            outputInvSize = Parameters["OutputInvSize"];
            sharpness = Parameters["Sharpness"];
            easuTechnique = Techniques["FsrEasu"];
            rcasTechnique = Techniques["FsrRcas"];
            combinedTechnique = Techniques["FsrEasuRcasCombined"];
        }

        public void SetEasu(Texture2D source)
        {
            if (CurrentTechnique != easuTechnique) CurrentTechnique = easuTechnique; // opt/05: guarded, cached handle
            inputTexture.SetValue(source);
            inputSize.SetValue(new Vector2(source.Width, source.Height));
            inputInvSize.SetValue(new Vector2(1.0f / source.Width, 1.0f / source.Height));
        }

        public void SetRcas(Texture2D source, float stepWidth, float stepHeight, float sharpnessFactor)
        {
            if (CurrentTechnique != rcasTechnique) CurrentTechnique = rcasTechnique; // opt/05: guarded, cached handle
            inputTexture.SetValue(source);
            outputInvSize.SetValue(new Vector2(1.0f / stepWidth, 1.0f / stepHeight));
            sharpness.SetValue(MathHelper.Clamp(sharpnessFactor, 0.0f, 1.0f));
        }

        public void SetEasuRcas(Texture2D source, float sharpnessFactor)
        {
            if (CurrentTechnique != combinedTechnique) CurrentTechnique = combinedTechnique; // opt/05: guarded, cached handle
            inputTexture.SetValue(source);
            inputSize.SetValue(new Vector2(source.Width, source.Height));
            inputInvSize.SetValue(new Vector2(1.0f / source.Width, 1.0f / source.Height));
            outputInvSize.SetValue(new Vector2(1.0f / source.Width, 1.0f / source.Height));
            sharpness.SetValue(MathHelper.Clamp(sharpnessFactor, 0.0f, 1.0f));
        }
    }
}
