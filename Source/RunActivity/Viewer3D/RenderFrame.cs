// COPYRIGHT 2009, 2010, 2011, 2012, 2013 by the Open Rails project.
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

// Define this to check every material is resetting the RenderState correctly.
// #define DEBUG_RENDER_STATE

// Define this to enable sorting of blended render primitives. This is a
// complex feature and performance is not guaranteed.
#define RENDER_BLEND_SORTING

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Orts.Viewer3D.Processes;
using ORTS.Common;
using ORTS.Common.Input;
using Game = Orts.Viewer3D.Processes.Game;

namespace Orts.Viewer3D
{
    public enum RenderPrimitiveSequence
    {
        CabOpaque,
        Sky,
        WorldOpaque,
        WorldBlended,
        Lights, // TODO: May not be needed once alpha sorting works.
        Precipitation, // TODO: May not be needed once alpha sorting works.
        Particles,
        InteriorOpaque,
        InteriorBlended,
        Labels,
        CabBlended,
        OverlayOpaque,
        OverlayBlended,
        // This value must be last.
        Sentinel
    }

    public enum RenderPrimitiveGroup
    {
        Cab,
        Sky,
        World,
        Lights, // TODO: May not be needed once alpha sorting works.
        Precipitation, // TODO: May not be needed once alpha sorting works.
        Particles,
        Interior,
        Labels,
        Overlay
    }

    public abstract class RenderPrimitive
    {
        /// <summary>
        /// Mapping from <see cref="RenderPrimitiveGroup"/> to <see cref="RenderPrimitiveSequence"/> for blended
        /// materials. The number of items in the array must equal the number of values in
        /// <see cref="RenderPrimitiveGroup"/>.
        /// </summary>
        public static readonly RenderPrimitiveSequence[] SequenceForBlended = new[] {
			RenderPrimitiveSequence.CabBlended,
            RenderPrimitiveSequence.Sky,
			RenderPrimitiveSequence.WorldBlended,
			RenderPrimitiveSequence.Lights,
			RenderPrimitiveSequence.Precipitation,
            RenderPrimitiveSequence.Particles,
            RenderPrimitiveSequence.InteriorBlended,
            RenderPrimitiveSequence.Labels,
			RenderPrimitiveSequence.OverlayBlended,
		};

        /// <summary>
        /// Mapping from <see cref="RenderPrimitiveGroup"/> to <see cref="RenderPrimitiveSequence"/> for opaque
        /// materials. The number of items in the array must equal the number of values in
        /// <see cref="RenderPrimitiveGroup"/>.
        /// </summary>
        public static readonly RenderPrimitiveSequence[] SequenceForOpaque = new[] {
			RenderPrimitiveSequence.CabOpaque,
            RenderPrimitiveSequence.Sky,
			RenderPrimitiveSequence.WorldOpaque,
			RenderPrimitiveSequence.Lights,
			RenderPrimitiveSequence.Precipitation,
            RenderPrimitiveSequence.Particles,
            RenderPrimitiveSequence.InteriorOpaque,
            RenderPrimitiveSequence.Labels,
			RenderPrimitiveSequence.OverlayOpaque,
		};

        /// <summary>
        /// This is an adjustment for the depth buffer calculation which may be used to reduce the chance of co-planar primitives from fighting each other.
        /// </summary>
        // TODO: Does this actually make any real difference?
        public float ZBias;

        /// <summary>
        /// This is a sorting adjustment for primitives with similar/the same world location. Primitives with higher SortIndex values are rendered after others. Has no effect on non-blended primitives.
        /// </summary>
        public float SortIndex;

        /// <summary>
        /// This is when the object actually renders itself onto the screen.
        /// Do not reference any volatile data.
        /// Executes in the RenderProcess thread
        /// </summary>
        /// <param name="graphicsDevice"></param>
        public abstract void Draw(GraphicsDevice graphicsDevice);

        // We are required to provide all necessary data for the shader code. To avoid needing to split it up into instanced and non-instanced versions, we provide this dummy vertex buffer instead of the instance buffer where needed.
        static VertexBuffer DummyVertexBuffer;
        static internal VertexBuffer GetDummyVertexBuffer(GraphicsDevice graphicsDevice)
        {
            if (DummyVertexBuffer == null)
            {
                DummyVertexBuffer = GraphicsMarshal.Run(() =>
                {
                    var vertexBuffer = new VertexBuffer(graphicsDevice, new VertexDeclaration(ShapeInstanceData.SizeInBytes, ShapeInstanceData.VertexElements), 1, BufferUsage.WriteOnly);
                    vertexBuffer.SetData(new Matrix[] { Matrix.Identity });
                    return vertexBuffer;
                });
            }
            return DummyVertexBuffer;
        }
    }

    [DebuggerDisplay("{Material} {RenderPrimitive} {Flags}")]
    public struct RenderItem
    {
        public Material Material;
        public RenderPrimitive RenderPrimitive;
        public Matrix XNAMatrix;
        public ShapeFlags Flags;
        public object ItemData;

        public RenderItem(Material material, RenderPrimitive renderPrimitive, ref Matrix xnaMatrix, ShapeFlags flags, object itemData = null)
        {
            Material = material;
            RenderPrimitive = renderPrimitive;
            XNAMatrix = xnaMatrix;
            Flags = flags;
            ItemData = itemData;
        }

        public class Comparer : IComparer<RenderItem>
        {
            private Vector3 XNAViewerPos;

            public Comparer(Vector3 viewerPos)
            {
                Initialize(viewerPos);
            }

            public void Initialize(Vector3 viewerPos)
            {
                XNAViewerPos = viewerPos;
                XNAViewerPos.Z *= -1;
            }

            #region IComparer<RenderItem> Members

            public int Compare(RenderItem x, RenderItem y)
            {
                // For unknown reasons, this would crash with an ArgumentException (saying Compare(x, x) != 0)
                // sometimes when calculated as two values and subtracted. Presumed cause is floating point.
                var xd = (x.XNAMatrix.Translation - XNAViewerPos).Length();
                var yd = (y.XNAMatrix.Translation - XNAViewerPos).Length();
                // The following avoids water levels flashing, by forcing that higher water levels are nearer to the
                // camera, which is always true except when camera is under water level, which is quite abnormal
                if (x.Material is WaterMaterial && y.Material is WaterMaterial && Math.Abs(yd - xd) < 1.0 && x.XNAMatrix.Translation.Y < XNAViewerPos.Y)
                {
                    return Math.Sign(x.XNAMatrix.Translation.Y - y.XNAMatrix.Translation.Y);
                }
                // If the absolute difference is >= 1mm use that; otherwise, they're effectively in the same
                // place so fall back to the SortIndex.
                if (Math.Abs(yd - xd) >= 0.001)
                    return Math.Sign(yd - xd);
                return Math.Sign(x.RenderPrimitive.SortIndex - y.RenderPrimitive.SortIndex);
            }

            #endregion
        }
    }

	public class RenderItemCollection : IList<RenderItem>, IEnumerator<RenderItem>
	{
		RenderItem[] Items = new RenderItem[4];
		int ItemCount;
		int EnumeratorIndex;

		public RenderItemCollection()
		{
		}

        public int Capacity
        {
            get
            {
                return Items.Length;
            }
        }

		public int Count
		{
            get
            {
                return ItemCount;
            }
		}

		public void Sort(IComparer<RenderItem> comparer)
		{
			Array.Sort(Items, 0, ItemCount, comparer);
		}

		#region IList<RenderItem> Members

		public int IndexOf(RenderItem item)
		{
            throw new NotSupportedException();
		}

		public void Insert(int index, RenderItem item)
		{
            throw new NotSupportedException();
		}

		public void RemoveAt(int index)
		{
            throw new NotSupportedException();
		}

		public RenderItem this[int index]
		{
			get
			{
				throw new NotSupportedException();
			}
			set
			{
                throw new NotSupportedException();
			}
		}

		#endregion

		#region ICollection<RenderItem> Members

		public void Add(RenderItem item)
		{
			if (ItemCount == Items.Length)
			{
				var items = new RenderItem[Items.Length * 2];
				Array.Copy(Items, 0, items, 0, Items.Length);
                Items = items;
			}
			Items[ItemCount] = item;
			ItemCount++;
		}

		public void Clear()
		{
			Array.Clear(Items, 0, ItemCount);
			ItemCount = 0;
		}

		public bool Contains(RenderItem item)
		{
            throw new NotSupportedException();
		}

		public void CopyTo(RenderItem[] array, int arrayIndex)
		{
            throw new NotSupportedException();
		}

		int ICollection<RenderItem>.Count
		{
            get
            {
                throw new NotSupportedException();
            }
		}

		public bool IsReadOnly
		{
            get
            {
                throw new NotSupportedException();
            }
		}

		public bool Remove(RenderItem item)
		{
			throw new NotSupportedException();
		}

		#endregion

		#region IEnumerable<RenderItem> Members

		public IEnumerator<RenderItem> GetEnumerator()
		{
			Reset();
			return this;
		}

		#endregion

		#region IEnumerable Members

		System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator()
		{
			return GetEnumerator();
		}

		#endregion

		#region IEnumerator<RenderItem> Members

		public RenderItem Current
		{
            get
            {
                return Items[EnumeratorIndex];
            }
		}

		#endregion

		#region IEnumerator Members

		object System.Collections.IEnumerator.Current
		{
            get
            {
                return Current;
            }
		}

		public bool MoveNext()
		{
			EnumeratorIndex++;
			return EnumeratorIndex < ItemCount;
		}

		public void Reset()
		{
			EnumeratorIndex = -1;
		}

		#endregion

		#region IDisposable Members

		public void Dispose()
		{
			// No op.
		}

		#endregion
    }

    public class RenderFrame
    {
        readonly Game Game;

        // Align dimension to 16 for Mali AFBC (16x16 tile boundaries)
        static int Align16(int v) => (v + 15) & ~15;

        // Shared shadow map data.
        static RenderTarget2D[] ShadowMap;
        static RenderTarget2D[] ShadowMapRenderTarget;
        static Vector3 SteppedSolarDirection = Vector3.UnitX;

        // Local shadow map data.
        Matrix[] ShadowMapLightView;
        Matrix[] ShadowMapLightProj;
        Matrix[] ShadowMapLightViewProjShadowProj;
        Vector3 ShadowMapX;
        Vector3 ShadowMapY;
        Vector3[] ShadowMapCenter;

        internal RenderTarget2D RenderSurface;
        RenderTarget2D FsrIntermediateSurface;
        SpriteBatchMaterial RenderSurfaceMaterial;
        FsrShader FsrShader;
        static readonly VertexPositionTexture[] FsrQuadVertices =
        {
            new VertexPositionTexture(new Vector3(-1,  1, 0), new Vector2(0, 0)),
            new VertexPositionTexture(new Vector3(-1, -1, 0), new Vector2(0, 1)),
            new VertexPositionTexture(new Vector3( 1,  1, 0), new Vector2(1, 0)),
            new VertexPositionTexture(new Vector3( 1, -1, 0), new Vector2(1, 1)),
        };

        readonly Material DummyBlendedMaterial;
		readonly Dictionary<Material, RenderItemCollection>[] RenderItems = new Dictionary<Material, RenderItemCollection>[(int)RenderPrimitiveSequence.Sentinel];
        readonly RenderItemCollection[] RenderShadowSceneryItems;
        readonly RenderItemCollection[] RenderShadowForestItems;
        readonly RenderItemCollection[] RenderShadowTerrainItems;
        readonly RenderItemCollection RenderItemsSequence = new RenderItemCollection();
        readonly List<ScreenMaterial> PendingScreenMaterials = new List<ScreenMaterial>(4);

        public bool IsScreenChanged { get; internal set; }
        ShadowMapMaterial ShadowMapMaterial;
        SceneryShader SceneryShader;
        Vector3 SolarDirection;
        Camera Camera;
        Vector3 CameraLocation;
        Vector3 XNACameraLocation;
        Matrix XNACameraView;
        Matrix XNACameraProjection;

        readonly RenderItem.Comparer RenderItemComparer = new RenderItem.Comparer(Vector3.Zero);

        public RenderFrame(Game game)
        {
            Game = game;
            DummyBlendedMaterial = new EmptyMaterial(null);

            for (int i = 0; i < RenderItems.Length; i++)
				RenderItems[i] = new Dictionary<Material, RenderItemCollection>();

            if (Game.Settings.DynamicShadows)
            {
                if (ShadowMap == null)
                {
                    var shadowMapSize = Game.Settings.ShadowMapResolution;
                    ShadowMap = new RenderTarget2D[RenderProcess.ShadowMapCount];
                    ShadowMapRenderTarget = new RenderTarget2D[RenderProcess.ShadowMapCount];
                    for (var shadowMapIndex = 0; shadowMapIndex < RenderProcess.ShadowMapCount; shadowMapIndex++)
                    {
                        ShadowMapRenderTarget[shadowMapIndex] = new RenderTarget2D(Game.RenderProcess.GraphicsDevice, shadowMapSize, shadowMapSize, false, SurfaceFormat.Rg32, DepthFormat.Depth16, 0, RenderTargetUsage.DiscardContents);
                        ShadowMap[shadowMapIndex] = new RenderTarget2D(Game.RenderProcess.GraphicsDevice, shadowMapSize, shadowMapSize, false, SurfaceFormat.Rg32, DepthFormat.Depth16, 0, RenderTargetUsage.DiscardContents);
                    }
                }

                ShadowMapLightView = new Matrix[RenderProcess.ShadowMapCount];
                ShadowMapLightProj = new Matrix[RenderProcess.ShadowMapCount];
                ShadowMapLightViewProjShadowProj = new Matrix[RenderProcess.ShadowMapCount];
                ShadowMapCenter = new Vector3[RenderProcess.ShadowMapCount];

                RenderShadowSceneryItems = new RenderItemCollection[RenderProcess.ShadowMapCount];
                RenderShadowForestItems = new RenderItemCollection[RenderProcess.ShadowMapCount];
                RenderShadowTerrainItems = new RenderItemCollection[RenderProcess.ShadowMapCount];
                for (var shadowMapIndex = 0; shadowMapIndex < RenderProcess.ShadowMapCount; shadowMapIndex++)
                {
                    RenderShadowSceneryItems[shadowMapIndex] = new RenderItemCollection();
                    RenderShadowForestItems[shadowMapIndex] = new RenderItemCollection();
                    RenderShadowTerrainItems[shadowMapIndex] = new RenderItemCollection();
                }
            }

            XNACameraView = Matrix.Identity;
            XNACameraProjection = Matrix.CreateOrthographic(game.RenderProcess.DisplaySize.X, game.RenderProcess.DisplaySize.Y, 1, 100);

            ScreenChanged();
        }

        static void GetDesiredRenderSurfaceSize(GraphicsDevice gd, out int width, out int height)
        {
            int backW = gd.PresentationParameters.BackBufferWidth;
            int backH = gd.PresentationParameters.BackBufferHeight;
            if (Processes.RenderProcess.AndroidUpscaleMode > 0)
            {
                float scale = MathHelper.Clamp(Processes.RenderProcess.AndroidRenderScale, 0.4f, 1.0f);
                width = Align16(Math.Max(640, (int)Math.Round(backW * scale)));
                height = Align16(Math.Max(360, (int)Math.Round(backH * scale)));
            }
            else
            {
                width = Align16(backW);
                height = Align16(backH);
            }
        }

        void ScreenChanged()
        {
            var gd = Game.RenderProcess.GraphicsDevice;
            if (Processes.RenderProcess.AndroidUpscaleMode <= 0)
            {
                // FSR off: no off-screen surface at all. The scene renders straight to the
                // back buffer (the proven pre-FSR baseline path). The old mode-0 detour —
                // scene → RenderSurface → SpriteBatch blit — produced a fully black screen
                // on Mali (user-verified Dec 27), so it no longer exists.
                RenderSurface?.Dispose();
                RenderSurface = null;
                FsrIntermediateSurface?.Dispose();
                FsrIntermediateSurface = null;
                return;
            }
            GetDesiredRenderSurfaceSize(gd, out int targetW, out int targetH);

            RenderSurface?.Dispose();
            RenderSurface = new RenderTarget2D(
                gd,
                targetW,
                targetH,
                false,
                gd.PresentationParameters.BackBufferFormat,
                gd.PresentationParameters.DepthStencilFormat,
                0, // Force MSAA=0 on render surface (Mali AFBC hates MSAA)
                RenderTargetUsage.DiscardContents
            );

            FsrIntermediateSurface?.Dispose();
            FsrIntermediateSurface = null;
            if (Processes.RenderProcess.AndroidUpscaleMode == 2 && targetW < gd.PresentationParameters.BackBufferWidth)
            {
                FsrIntermediateSurface = new RenderTarget2D(
                    gd,
                    Align16(gd.PresentationParameters.BackBufferWidth),
                    Align16(gd.PresentationParameters.BackBufferHeight),
                    false,
                    gd.PresentationParameters.BackBufferFormat,
                    DepthFormat.None,
                    0,
                    RenderTargetUsage.DiscardContents
                );
            }
        }

        public void Clear()
        {
            // Attempt to clean up unused materials over time (max 1 per RenderPrimitiveSequence).
            for (var i = 0; i < RenderItems.Length; i++)
            {
                foreach (var mat in RenderItems[i].Keys)
                {
                    if (RenderItems[i][mat].Count == 0)
                    {
                        RenderItems[i].Remove(mat);
                        break;
                    }
                }
            }
            
            // Clear out (reset) all of the RenderItem lists.
            for (var i = 0; i < RenderItems.Length; i++)
                foreach (var mat in RenderItems[i].Keys)
                    RenderItems[i][mat].Clear();
            PendingScreenMaterials.Clear();

            // Clear out (reset) all of the shadow mapping RenderItem lists.
            if (Game.Settings.DynamicShadows)
            {
                for (var shadowMapIndex = 0; shadowMapIndex < RenderProcess.ShadowMapCount; shadowMapIndex++)
                {
                    RenderShadowSceneryItems[shadowMapIndex].Clear();
                    RenderShadowForestItems[shadowMapIndex].Clear();
                    RenderShadowTerrainItems[shadowMapIndex].Clear();
                }
            }
        }

        public void PrepareFrame(Viewer viewer)
        {
            // The off-screen surface + blit material only exist for the FSR path.
            // With the upscaler off the scene draws directly to the back buffer.
            if (RenderSurfaceMaterial == null && Processes.RenderProcess.AndroidUpscaleMode > 0)
                RenderSurfaceMaterial = new SpriteBatchMaterial(viewer, BlendState.Opaque);

            if (viewer.Settings.UseMSTSEnv == false)
                SolarDirection = viewer.World.Sky.SolarDirection;
            else
                SolarDirection = viewer.World.MSTSSky.mstsskysolarDirection;

            if (ShadowMapMaterial == null)
                ShadowMapMaterial = (ShadowMapMaterial)viewer.MaterialManager.Load("ShadowMap");
            if (SceneryShader == null)
                SceneryShader = viewer.MaterialManager.SceneryShader;
            if (FsrShader == null)
                FsrShader = viewer.MaterialManager.FsrShader;
        }

        public void SetCamera(Camera camera)
        {
            Camera = camera;
            XNACameraLocation = CameraLocation = Camera.Location;
            XNACameraLocation.Z *= -1;
            XNACameraView = Camera.XnaView;
            XNACameraProjection = Camera.XnaProjection;
        }

        static bool LockShadows;
        [CallOnThread("Updater")]
        public void PrepareFrame(ElapsedTime elapsedTime)
        {
            if (UserInput.IsPressed(UserCommand.DebugLockShadows))
                LockShadows = !LockShadows;

            if (Game.Settings.DynamicShadows && (RenderProcess.ShadowMapCount > 0) && !LockShadows)
            {
                var solarDirection = SolarDirection;
                solarDirection.Normalize();
                if (Vector3.Dot(SteppedSolarDirection, solarDirection) < 0.99999)
                    SteppedSolarDirection = solarDirection;

                var cameraDirection = new Vector3(-XNACameraView.M13, -XNACameraView.M23, -XNACameraView.M33);
                cameraDirection.Normalize();

                var shadowMapAlignAxisX = Vector3.Cross(SteppedSolarDirection, Vector3.UnitY);
                var shadowMapAlignAxisY = Vector3.Cross(shadowMapAlignAxisX, SteppedSolarDirection);
                shadowMapAlignAxisX.Normalize();
                shadowMapAlignAxisY.Normalize();
                ShadowMapX = shadowMapAlignAxisX;
                ShadowMapY = shadowMapAlignAxisY;

                for (var shadowMapIndex = 0; shadowMapIndex < RenderProcess.ShadowMapCount; shadowMapIndex++)
                {
                    var viewingDistance = Game.Settings.ViewingDistance;
                    var shadowMapDiameter = RenderProcess.ShadowMapDiameter[shadowMapIndex];
                    var shadowMapLocation = XNACameraLocation + RenderProcess.ShadowMapDistance[shadowMapIndex] * cameraDirection;

                    // Align shadow map location to grid so it doesn't "flutter" so much. This basically means aligning it along a
                    // grid based on the size of a shadow texel (shadowMapSize / shadowMapSize) along the axes of the sun direction
                    // and up/left.
                    var shadowMapAlignmentGrid = (float)shadowMapDiameter / Game.Settings.ShadowMapResolution;
                    var shadowMapSize = Game.Settings.ShadowMapResolution;
                    var adjustX = (float)Math.IEEERemainder(Vector3.Dot(shadowMapAlignAxisX, shadowMapLocation), shadowMapAlignmentGrid);
                    var adjustY = (float)Math.IEEERemainder(Vector3.Dot(shadowMapAlignAxisY, shadowMapLocation), shadowMapAlignmentGrid);
                    shadowMapLocation.X -= shadowMapAlignAxisX.X * adjustX;
                    shadowMapLocation.Y -= shadowMapAlignAxisX.Y * adjustX;
                    shadowMapLocation.Z -= shadowMapAlignAxisX.Z * adjustX;
                    shadowMapLocation.X -= shadowMapAlignAxisY.X * adjustY;
                    shadowMapLocation.Y -= shadowMapAlignAxisY.Y * adjustY;
                    shadowMapLocation.Z -= shadowMapAlignAxisY.Z * adjustY;

                    ShadowMapLightView[shadowMapIndex] = Matrix.CreateLookAt(shadowMapLocation + viewingDistance * SteppedSolarDirection, shadowMapLocation, Vector3.Up);
                    ShadowMapLightProj[shadowMapIndex] = Matrix.CreateOrthographic(shadowMapDiameter, shadowMapDiameter, 0, viewingDistance + shadowMapDiameter / 2);
                    ShadowMapLightViewProjShadowProj[shadowMapIndex] = ShadowMapLightView[shadowMapIndex] * ShadowMapLightProj[shadowMapIndex] * new Matrix(0.5f, 0, 0, 0, 0, -0.5f, 0, 0, 0, 0, 1, 0, 0.5f + 0.5f / shadowMapSize, 0.5f + 0.5f / shadowMapSize, 0, 1);
                    ShadowMapCenter[shadowMapIndex] = shadowMapLocation;
                }
            }
        }

        /// <summary>
        /// Automatically adds or culls a <see cref="RenderPrimitive"/> based on a location, radius and max viewing distance.
        /// </summary>
        /// <param name="mstsLocation">Center location of the <see cref="RenderPrimitive"/> in MSTS coordinates.</param>
        /// <param name="objectRadius">Radius of a sphere containing the whole <see cref="RenderPrimitive"/>, centered on <paramref name="mstsLocation"/>.</param>
        /// <param name="objectViewingDistance">Maximum distance from which the <see cref="RenderPrimitive"/> should be viewable.</param>
        /// <param name="material"></param>
        /// <param name="primitive"></param>
        /// <param name="group"></param>
        /// <param name="xnaMatrix"></param>
        /// <param name="flags"></param>
        [CallOnThread("Updater")]
        public void AddAutoPrimitive(Vector3 mstsLocation, float objectRadius, float objectViewingDistance, Material material, RenderPrimitive primitive, RenderPrimitiveGroup group, ref Matrix xnaMatrix, ShapeFlags flags)
        {
            if (float.IsPositiveInfinity(objectViewingDistance) || (Camera != null && Camera.InRange(mstsLocation, objectRadius, objectViewingDistance)))
            {
                bool tightCull = group == RenderPrimitiveGroup.World && (flags & (ShapeFlags.AutoZBias | ShapeFlags.RollingStock)) == 0 && !float.IsPositiveInfinity(objectViewingDistance);
                if (Camera != null && (tightCull ? Camera.InFovTight(mstsLocation, objectRadius) : Camera.InFov(mstsLocation, objectRadius)))
                    AddPrimitive(material, primitive, group, ref xnaMatrix, flags);
            }

            if (Game.Settings.DynamicShadows && (RenderProcess.ShadowMapCount > 0) && ((flags & ShapeFlags.ShadowCaster) != 0))
                for (var shadowMapIndex = 0; shadowMapIndex < RenderProcess.ShadowMapCount; shadowMapIndex++)
                    if (IsInShadowMap(shadowMapIndex, mstsLocation, objectRadius, objectViewingDistance))
                        AddShadowPrimitive(shadowMapIndex, material, primitive, ref xnaMatrix, flags);
        }

        [CallOnThread("Updater")]
        public void AddPrimitive(Material material, RenderPrimitive primitive, RenderPrimitiveGroup group, ref Matrix xnaMatrix)
        {
            AddPrimitive(material, primitive, group, ref xnaMatrix, ShapeFlags.None, null);
        }

        static readonly bool[] PrimitiveBlendedScenery = new bool[] { true, false }; // Search for opaque pixels in alpha blended primitives, thus maintaining correct DepthBuffer
        static readonly bool[] PrimitiveBlended = new bool[] { true };
        static readonly bool[] PrimitiveNotBlended = new bool[] { false };

        [CallOnThread("Updater")]
        public void AddPrimitive(Material material, RenderPrimitive primitive, RenderPrimitiveGroup group, ref Matrix xnaMatrix, ShapeFlags flags)
        {
            AddPrimitive(material, primitive, group, ref xnaMatrix, flags, null);
        }

        [CallOnThread("Updater")]
        public void AddPrimitive(Material material, RenderPrimitive primitive, RenderPrimitiveGroup group, ref Matrix xnaMatrix, ShapeFlags flags, object itemData)
        {
            var getBlending = material.GetBlending();
            var blending = getBlending && material is SceneryMaterial ? PrimitiveBlendedScenery : getBlending ? PrimitiveBlended : PrimitiveNotBlended;

            RenderItemCollection items;
            foreach (var blended in blending)
            {
                var sortingMaterial = blended ? DummyBlendedMaterial : material;
                var sequence = RenderItems[(int)GetRenderSequence(group, blended)];

                if (!sequence.TryGetValue(sortingMaterial, out items))
                {
                    items = new RenderItemCollection();
                    sequence.Add(sortingMaterial, items);
                }
                items.Add(new RenderItem(material, primitive, ref xnaMatrix, flags, itemData));
            }
            if (material is ScreenMaterial screenMat && !PendingScreenMaterials.Contains(screenMat))
                PendingScreenMaterials.Add(screenMat);
            if (((flags & ShapeFlags.AutoZBias) != 0) && (primitive.ZBias == 0))
                primitive.ZBias = 1;
        }

        [CallOnThread("Updater")]
        void AddShadowPrimitive(int shadowMapIndex, Material material, RenderPrimitive primitive, ref Matrix xnaMatrix, ShapeFlags flags)
        {
            if (material is SceneryMaterial)
                RenderShadowSceneryItems[shadowMapIndex].Add(new RenderItem(material, primitive, ref xnaMatrix, flags));
            else if (material is ForestMaterial)
                RenderShadowForestItems[shadowMapIndex].Add(new RenderItem(material, primitive, ref xnaMatrix, flags));
            else if (material is TerrainMaterial)
                RenderShadowTerrainItems[shadowMapIndex].Add(new RenderItem(material, primitive, ref xnaMatrix, flags));
            else
                Debug.Fail("Only scenery, forest and terrain materials allowed in shadow map.");
        }

        [CallOnThread("Updater")]
        public void Sort()
        {
            RenderItemComparer.Initialize(CameraLocation);
            foreach (var sequence in RenderItems)
            {
                foreach (var sequenceMaterial in sequence)
                {
                    if (sequenceMaterial.Value.Count == 0)
                        continue;
                    if (sequenceMaterial.Key != DummyBlendedMaterial)
                        continue;
                    sequenceMaterial.Value.Sort(RenderItemComparer);
                }
            }
        }

        bool IsInShadowMap(int shadowMapIndex, Vector3 mstsLocation, float objectRadius, float objectViewingDistance)
        {
            if (ShadowMapRenderTarget == null)
                return false;

            mstsLocation.Z *= -1;
            mstsLocation.X -= ShadowMapCenter[shadowMapIndex].X;
            mstsLocation.Y -= ShadowMapCenter[shadowMapIndex].Y;
            mstsLocation.Z -= ShadowMapCenter[shadowMapIndex].Z;
            objectRadius += RenderProcess.ShadowMapDiameter[shadowMapIndex] / 2;

            // Check if object is inside the sphere.
            var length = mstsLocation.LengthSquared();
            if (length <= objectRadius * objectRadius)
                return true;

            // Check if object is inside cylinder.
            var dotX = Math.Abs(Vector3.Dot(mstsLocation, ShadowMapX));
            if (dotX > objectRadius)
                return false;

            var dotY = Math.Abs(Vector3.Dot(mstsLocation, ShadowMapY));
            if (dotY > objectRadius)
                return false;

            // Check if object is on correct side of center.
            var dotZ = Vector3.Dot(mstsLocation, SteppedSolarDirection);
            if (dotZ < 0)
                return false;

            return true;
        }

        static RenderPrimitiveSequence GetRenderSequence(RenderPrimitiveGroup group, bool blended)
        {
            if (blended)
                return RenderPrimitive.SequenceForBlended[(int)group];
            return RenderPrimitive.SequenceForOpaque[(int)group];
        }

        [CallOnThread("Render")]
        public void Draw(GraphicsDevice graphicsDevice)
        {
            GetDesiredRenderSurfaceSize(graphicsDevice, out int desiredW, out int desiredH);
            bool needIntermediate = Processes.RenderProcess.AndroidUpscaleMode == 2 && desiredW < graphicsDevice.PresentationParameters.BackBufferWidth;
            if (RenderSurface == null || RenderSurface.Width != desiredW || RenderSurface.Height != desiredH || (needIntermediate && FsrIntermediateSurface == null))
                ScreenChanged();

#if DEBUG_RENDER_STATE
            DebugRenderState(graphicsDevice, "RenderFrame.Draw");
#endif
            var logging = UserInput.IsPressed(UserCommand.DebugLogRenderFrame);
            if (logging)
            {
                Console.WriteLine();
                Console.WriteLine();
                Console.WriteLine("Draw {");
            }

            if (Game.Settings.DynamicShadows && (RenderProcess.ShadowMapCount > 0) && ShadowMapMaterial != null)
                DrawShadows(graphicsDevice, logging);

            DrawSimple(graphicsDevice, logging);

            for (var i = 0; i < (int)RenderPrimitiveSequence.Sentinel; i++)
            {
                int count = 0;
                foreach (var list in RenderItems[i].Values)
                    count += list.Count;
                Game.RenderProcess.PrimitiveCount[i] = count;
            }

            if (logging)
            {
                Console.WriteLine("}");
                Console.WriteLine();
            }
        }

#if ANDROID
        int _androidShadowFrameCounter;
#endif

        void DrawShadows( GraphicsDevice graphicsDevice, bool logging )
        {
            if (logging) Console.WriteLine("  DrawShadows {");
#if ANDROID
            int shadowFrame = _androidShadowFrameCounter++;
            for (var shadowMapIndex = 0; shadowMapIndex < RenderProcess.ShadowMapCount; shadowMapIndex++)
            {
                if (RenderProcess.AndroidThrottleFarShadows && shadowMapIndex > 0 && (shadowFrame % 5 != 0) && ShadowMap?[shadowMapIndex] != null)
                    continue;
                DrawShadows(graphicsDevice, logging, shadowMapIndex);
            }
#else
            for (var shadowMapIndex = 0; shadowMapIndex < RenderProcess.ShadowMapCount; shadowMapIndex++)
                DrawShadows(graphicsDevice, logging, shadowMapIndex);
#endif
            for (var shadowMapIndex = 0; shadowMapIndex < RenderProcess.ShadowMapCount; shadowMapIndex++)
                Game.RenderProcess.ShadowPrimitiveCount[shadowMapIndex] = RenderShadowSceneryItems[shadowMapIndex].Count + RenderShadowForestItems[shadowMapIndex].Count + RenderShadowTerrainItems[shadowMapIndex].Count;
            if (logging) Console.WriteLine("  }");
        }

        void DrawShadows(GraphicsDevice graphicsDevice, bool logging, int shadowMapIndex)
        {
            if (logging) Console.WriteLine("    {0} {{", shadowMapIndex);

            // Prepare renderer for drawing the shadow map.
            graphicsDevice.SetRenderTarget(ShadowMapRenderTarget[shadowMapIndex]);
            graphicsDevice.Clear(ClearOptions.DepthBuffer | ClearOptions.Target, Color.White, 1, 0);

            // Prepare for normal (non-blocking) rendering of scenery.
            ShadowMapMaterial.SetState(graphicsDevice, ShadowMapMaterial.Mode.Normal);

            // Render non-terrain, non-forest shadow items first.
            if (logging) Console.WriteLine("      {0,-5} * SceneryMaterial (normal)", RenderShadowSceneryItems[shadowMapIndex].Count);
            ShadowMapMaterial.Render(graphicsDevice, RenderShadowSceneryItems[shadowMapIndex], ref ShadowMapLightView[shadowMapIndex], ref ShadowMapLightProj[shadowMapIndex]);

            // Prepare for normal (non-blocking) rendering of forests.
            ShadowMapMaterial.SetState(graphicsDevice, ShadowMapMaterial.Mode.Forest);

            // Render forest shadow items next.
            if (logging) Console.WriteLine("      {0,-5} * ForestMaterial (forest)", RenderShadowForestItems[shadowMapIndex].Count);
            ShadowMapMaterial.Render(graphicsDevice, RenderShadowForestItems[shadowMapIndex], ref ShadowMapLightView[shadowMapIndex], ref ShadowMapLightProj[shadowMapIndex]);

            // Prepare for normal (non-blocking) rendering of terrain.
            ShadowMapMaterial.SetState(graphicsDevice, ShadowMapMaterial.Mode.Normal);

            // Render terrain shadow items now, with their magic.
            if (logging) Console.WriteLine("      {0,-5} * TerrainMaterial (normal)", RenderShadowTerrainItems[shadowMapIndex].Count);
            graphicsDevice.Indices = TerrainPrimitive.SharedPatchIndexBuffer;
            ShadowMapMaterial.Render(graphicsDevice, RenderShadowTerrainItems[shadowMapIndex], ref ShadowMapLightView[shadowMapIndex], ref ShadowMapLightProj[shadowMapIndex]);

            // Prepare for blocking rendering of terrain.
            ShadowMapMaterial.SetState(graphicsDevice, ShadowMapMaterial.Mode.Blocker);

            // Render terrain shadow items in blocking mode.
            if (logging) Console.WriteLine("      {0,-5} * TerrainMaterial (blocker)", RenderShadowTerrainItems[shadowMapIndex].Count);
            ShadowMapMaterial.Render(graphicsDevice, RenderShadowTerrainItems[shadowMapIndex], ref ShadowMapLightView[shadowMapIndex], ref ShadowMapLightProj[shadowMapIndex]);

            // All done.
            ShadowMapMaterial.ResetState(graphicsDevice);
#if DEBUG_RENDER_STATE
            DebugRenderState(graphicsDevice, ShadowMapMaterial.ToString());
#endif
#if ANDROID
            AndroidGlHelpers.InvalidateCurrentDepthStencil(depthOnly: true);
#endif
            graphicsDevice.SetRenderTarget(null);

            // Blur the shadow map.
            if (Game.Settings.ShadowMapBlur)
            {
				ShadowMap[shadowMapIndex] = ShadowMapMaterial.ApplyBlur(graphicsDevice, ShadowMap[shadowMapIndex], ShadowMapRenderTarget[shadowMapIndex]);
#if DEBUG_RENDER_STATE
                DebugRenderState(graphicsDevice, ShadowMapMaterial.ToString() + " ApplyBlur()");
#endif
            }
            else
                ShadowMap[shadowMapIndex] = ShadowMapRenderTarget[shadowMapIndex];

            if (logging) Console.WriteLine("    }");
        }

        /// <summary>
        /// Executed in the RenderProcess thread - simple draw
        /// </summary>
        /// <param name="graphicsDevice"></param>
        /// <param name="logging"></param>
#if ANDROID
        static int _cab3dDiagFrames;
        static bool _cab3dDiagLogged;
#endif
        void DrawSimple(GraphicsDevice graphicsDevice, bool logging)
        {
#if ANDROID
            if (!_cab3dDiagLogged && Camera != null && Camera.Style == Camera.Styles.ThreeDimCab)
            {
                if (++_cab3dDiagFrames >= 5)
                {
                    _cab3dDiagLogged = true;
                    try
                    {
                        var seq = new System.Text.StringBuilder();
                        for (int i = 0; i < (int)RenderPrimitiveSequence.Sentinel; i++)
                        {
                            int cnt = 0;
                            foreach (var l in RenderItems[i].Values) cnt += l.Count;
                            if (i > 0) seq.Append(',');
                            seq.Append((RenderPrimitiveSequence)i).Append('=').Append(cnt);
                        }
                        bool viewOk = float.IsFinite(XNACameraView.M11) && float.IsFinite(XNACameraView.M41) && float.IsFinite(XNACameraView.M43);
                        bool projOk = float.IsFinite(XNACameraProjection.M11) && float.IsFinite(XNACameraProjection.M22) && float.IsFinite(XNACameraProjection.M33);
                        bool fsrNow = Processes.RenderProcess.AndroidUpscaleMode > 0 && RenderSurfaceMaterial != null && FsrShader != null;
                        var vp = graphicsDevice.Viewport;
                        var sc = graphicsDevice.ScissorRectangle;
                        var intMatInfo = "";
                        foreach (var kvp in RenderItems[(int)RenderPrimitiveSequence.InteriorOpaque])
                        {
                            intMatInfo = kvp.Key?.GetType().Name + ":" + (kvp.Key?.ToString() ?? "null");
                            break;
                        }
                        Console.WriteLine($"3DCabRenderDiag: useFsr={fsrNow} surf={RenderSurface?.Width}x{RenderSurface?.Height} bb={graphicsDevice.PresentationParameters.BackBufferWidth}x{graphicsDevice.PresentationParameters.BackBufferHeight} depthFmt={graphicsDevice.PresentationParameters.DepthStencilFormat} vp={vp.X},{vp.Y},{vp.Width}x{vp.Height} sc={sc.X},{sc.Y},{sc.Width}x{sc.Height} near={Camera.NearPlane} fov={Camera.FieldOfView:F1} viewOk={viewOk} projOk={projOk} sunY={SolarDirection.Y:F3} screens={PendingScreenMaterials.Count} firstIntMat={intMatInfo} seq=[{seq}]");
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine($"3DCabRenderDiag error: {ex.Message}");
                    }
                }
            }

            // Black-cab bisection test — see CabTestState. Frame counter advances only
            // while the 3D cab camera is active, so switching views pauses the test.
            if (Camera != null && Camera.Style == Camera.Styles.ThreeDimCab)
            {
                CabTestState.Frame++;
                int phase = CabTestState.Frame <= 180 ? 1 : CabTestState.Frame <= 360 ? 2 : CabTestState.Frame <= 540 ? 3 : CabTestState.Frame <= 720 ? 4 : 5;
                if (phase != CabTestState.Phase)
                {
                    CabTestState.Phase = phase;
                    Console.WriteLine($"CabBisectTest: phase {phase} entered at frame {CabTestState.Frame} (1=hide all, 2=hide big3 shell/panels/controllers, 3=hide small7 meters/seats/markings/valsad/blank, 4=hide MARKINGS only, 5=normal).");
                    _cabBisectLumPending = true;
                }
                if (!_cabManifestLogged)
                {
                    _cabManifestLogged = true;
                    LogInteriorManifest();
                }
            }
#endif
            if (PendingScreenMaterials.Count > 0)
            {
                for (var i = 0; i < PendingScreenMaterials.Count; i++)
                    PendingScreenMaterials[i].UpdateScreenTexture(graphicsDevice);
                graphicsDevice.BlendState = BlendState.Opaque;
                graphicsDevice.DepthStencilState = DepthStencilState.Default;
                graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
            }

            // The FSR path is only taken when the whole chain exists: mode > 0, surface
            // material, shader AND the off-screen surface. Anything else (upscaler off,
            // missing shader, transient null surface) renders the scene straight to the
            // back buffer — the proven pre-FSR baseline path.
            bool useFsr = Processes.RenderProcess.AndroidUpscaleMode > 0 && RenderSurfaceMaterial != null && FsrShader != null && RenderSurface != null;
            bool useCombinedFsr = useFsr && FsrShader.Techniques["FsrEasuRcasCombined"] != null;
            if (useFsr)
            {
                graphicsDevice.SetRenderTarget(RenderSurface);
            }
            else
            {
                graphicsDevice.SetRenderTarget(null);
            }

            if (Game.Settings.DistantMountains)
            {
                if (logging) Console.WriteLine("  DrawSimple (Distant Mountains) {");
                graphicsDevice.Clear(ClearOptions.Target | ClearOptions.DepthBuffer | ClearOptions.Stencil, Color.Transparent, 1, 0);
                DrawSequencesDistantMountains(graphicsDevice, logging);
                if (logging) Console.WriteLine("  }");
                if (logging) Console.WriteLine("  DrawSimple {");
                graphicsDevice.Clear(ClearOptions.DepthBuffer, Color.Transparent, 1, 0);
                DrawSequencesRange(graphicsDevice, logging, useFsr ? (int)RenderPrimitiveSequence.Sky : 0, useFsr ? (int)RenderPrimitiveSequence.CabBlended : (int)RenderPrimitiveSequence.Sentinel);
                if (logging) Console.WriteLine("  }");
            }
            else
            {
                if (logging) Console.WriteLine("  DrawSimple {");
                graphicsDevice.Clear(ClearOptions.Target | ClearOptions.DepthBuffer | ClearOptions.Stencil, Color.Transparent, 1, 0);
                DrawSequencesRange(graphicsDevice, logging, useFsr ? (int)RenderPrimitiveSequence.Sky : 0, useFsr ? (int)RenderPrimitiveSequence.CabBlended : (int)RenderPrimitiveSequence.Sentinel);
                if (logging) Console.WriteLine("  }");
            }

            if (useFsr)
            {
#if ANDROID
                AndroidGlHelpers.InvalidateCurrentDepthStencil(depthOnly: false);
#endif
                if (useCombinedFsr)
                {
                    // Combined FSR + Tonemap single pass (saves 2 full-screen passes)
                    ResolveFsrCombined(graphicsDevice);
                }
                else
                {
                    ResolveFsr(graphicsDevice);
                }
                graphicsDevice.DepthStencilState = DepthStencilState.Default;
                graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;
                graphicsDevice.BlendState = BlendState.Opaque;
                graphicsDevice.Clear(ClearOptions.DepthBuffer | ClearOptions.Stencil, Color.Transparent, 1, 0);
                DrawSequencesRange(graphicsDevice, logging, (int)RenderPrimitiveSequence.CabOpaque, (int)RenderPrimitiveSequence.Sky);
                DrawSequencesRange(graphicsDevice, logging, (int)RenderPrimitiveSequence.CabBlended, (int)RenderPrimitiveSequence.Sentinel);
            }
#if ANDROID
            // End-of-frame diagnostics: bisection luma mid-phase + at transitions + general probe.
            if (CabTestState.Phase != 0 &&
                (CabTestState.Frame == 120 || CabTestState.Frame == 270 || CabTestState.Frame == 450 || CabTestState.Frame == 630 || CabTestState.Frame == 810 || _cabBisectLumPending))
            {
                _cabBisectLumPending = false;
                CabBisectLumProbe(graphicsDevice);
            }
            LumProbe(graphicsDevice);
#endif
        }

#if ANDROID
        /// <summary>
        /// One-shot manifest of everything queued in the interior sequences on the first
        /// cab frame: material type, item/triangle counts and cabview texture health.
        /// This is the cast list of the 28 interior prims the bisection test flips on/off.
        /// </summary>
        void LogInteriorManifest()
        {
            try
            {
                Console.WriteLine("CabBisectTest: interior manifest (first cab frame):");
                foreach (var kvp in RenderItems[(int)RenderPrimitiveSequence.InteriorOpaque])
                {
                    string desc = kvp.Key?.GetType().Name ?? "null-material";
                    if (kvp.Key is SceneryMaterial sm)
                    {
                        var tex = sm.DebugTexture;
                        string texInfo = tex == null ? "null" : (tex.IsDisposed ? "DISPOSED!!" : $"{tex.Format} {tex.Width}x{tex.Height}");
                        desc += $" cabview={sm.IsCabViewMaterial} tex={texInfo} {CabTexGpuInfo(sm)} path={sm.TexturePath}";
                    }
                    int tris = 0;
                    foreach (var it in kvp.Value)
                        if (it.RenderPrimitive is ShapePrimitive spM) tris += spM.PrimitiveCount;
                    Console.WriteLine($"  {desc} items={kvp.Value.Count} tris={tris}");
                }
                foreach (var kvp in RenderItems[(int)RenderPrimitiveSequence.InteriorBlended])
                    Console.WriteLine($"  [blended] {kvp.Key?.GetType().Name ?? "null-material"} items={kvp.Value.Count}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"CabBisectTest manifest error: {ex.Message}");
            }
        }

        /// <summary>
        /// Reads the CENTER 4x4 pixels straight off the GPU texture (Texture2D.GetData) and
        /// reports average/min/max luma + the first pixel. This is the ground truth for
        /// "is the cab texture actually black in VRAM" — the C# object can be perfectly
        /// healthy while the GPU contents are garbage if the upload path corrupted them.
        /// One-shot (manifest time), tiny rect, fully exception-guarded.
        /// </summary>
        static string CabTexGpuInfo(SceneryMaterial sm)
        {
            try
            {
                var tex = sm.DebugTexture;
                if (tex == null || tex.IsDisposed || tex == SharedMaterialManager.MissingTexture || tex.Width < 4 || tex.Height < 4)
                    return "gpu=n/a";
                var px = new Color[16];
                tex.GetData(0, new Rectangle(tex.Width / 2 - 2, tex.Height / 2 - 2, 4, 4), px, 0, 16);
                long sum = 0;
                int mn = 999, mx = -1;
                for (int i = 0; i < 16; i++)
                {
                    int l = px[i].R + px[i].G + px[i].B;
                    sum += l;
                    if (l < mn) mn = l;
                    if (l > mx) mx = l;
                }
                return $"gpuCenter(avg={sum / 48} min={mn} max={mx} p0={px[0].R},{px[0].G},{px[0].B},{px[0].A})";
            }
            catch (Exception ex)
            {
                return $"gpuReadbackERR:{ex.GetType().Name}:{ex.Message}";
            }
        }

        void CabBisectLumProbe(GraphicsDevice graphicsDevice)
        {
            try
            {
                int backW = graphicsDevice.PresentationParameters.BackBufferWidth;
                int backH = graphicsDevice.PresentationParameters.BackBufferHeight;
                const int strip = 16;
                int t = -1, c = -1;
                AndroidGlHelpers.TryReadBackbufferStripLuma((backW - strip) / 2, backH - strip, strip, strip, out t);
                AndroidGlHelpers.TryReadBackbufferStripLuma((backW - strip) / 2, (backH - strip) / 2, strip, strip, out c);
                Console.WriteLine($"CabBisectLum: phase={CabTestState.Phase} f={CabTestState.Frame} back(t,c)=({t},{c}) bb={backW}x{backH}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"CabBisectLum error: {ex.Message}");
            }
        }
#endif

#if ANDROID
        /// <summary>
        /// Shared state of the automatic black-cab BISECTION test v2 (render thread only).
        /// fix/05 verdict: the cabview SceneryMaterial group paints the screen black
        /// (phase lum (0,0) with shell shown, (157,*) with it hidden). ALL 28 interior
        /// prims are cabview materials, so v2 splits them by texture name:
        ///   Phase 1 (frames 1-180):  hide ALL interior prims (baseline re-verify)
        ///   Phase 2 (181-360):       hide shell+panels+controllers (the "big 3") — small 7 show
        ///   Phase 3 (361-540):       hide meters/seats/markings/valsad/blank (the "small 7") — big 3 show
        ///   Phase 4 (541-720):       hide ONLY KRG_WAP4_MARKINGS.ace (the NPOT 2000x2000 suspect)
        ///   Phase 5 (721+):          normal rendering
        /// Back-buffer luma at fixed frames + transitions gives an objective verdict per
        /// phase in the log — no eyeballs required.
        /// </summary>
        public static class CabTestState
        {
            public static int Phase;
            public static int Frame;
        }

        static readonly string[] CabBig3 = { "KRG_CAB_ShellG.ace", "KRG_CAB_Panels.ace", "KRG_CAB_Controllers.ace" };
        static readonly string[] CabSmall7 = { "blank.ace", "KRG_CABMeters.ace", "PATCHSeat.ace", "KRG_CAB_Seat.ace", "KRG_CAB_SeatMetal.ace", "KRG_WAP4_MARKINGS.ace", "KRG_WAP4_VALSAD_22940.ace" };

        static bool InNameList(string[] list, string name)
        {
            for (int i = 0; i < list.Length; i++)
                if (string.Equals(list[i], name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>Per-phase interior-material visibility filter (true = hidden).</summary>
        static bool CabGroupHidden(Material m, int phase)
        {
            if (phase == 1) return true;                     // hide everything
            if (!(m is SceneryMaterial sm)) return false;    // other/unknown interior materials: show
            string name = System.IO.Path.GetFileName(sm.TexturePath ?? string.Empty);
            bool inBig3 = InNameList(CabBig3, name);
            switch (phase)
            {
                case 2: return inBig3;                                                          // small 7 show
                case 3: return InNameList(CabSmall7, name);                                     // big 3 show
                case 4: return string.Equals(name, "KRG_WAP4_MARKINGS.ace", StringComparison.OrdinalIgnoreCase);
                default: return false;
            }
        }

        int _lumProbeFrame;
        int _lumProbeCount;
        bool _cabBisectLumPending;
        bool _cabManifestLogged;

        /// <summary>
        /// Reads two tiny 16x16 strips off the CURRENTLY BOUND framebuffer (the back buffer at
        /// this point in the frame) and logs their average luma (0-255). Sparse schedule:
        /// frames 5/240/720/1800 then every 1800, max 12 probes.
        /// SAFETY: no glBindFramebuffer, no render-target GetData — the previous diag round's
        /// raw FBO binding desynced MonoGame's state cache and corrupted the following frames
        /// ("quarter display" regression, user-verified Dec 28). glReadPixels alone does not
        /// change any GL state.
        /// </summary>
        void LumProbe(GraphicsDevice graphicsDevice)
        {
            _lumProbeFrame++;
            // 5/240/720/1800 then every 900 frames: dense enough that even a short
            // gameplay session (the loading phase burns the first ~1800 frames) gets
            // several in-game samples.
            bool probeNow = _lumProbeFrame == 5 || _lumProbeFrame == 240 || _lumProbeFrame == 720 || _lumProbeFrame == 1800 ||
                            (_lumProbeFrame > 1800 && _lumProbeFrame % 900 == 0);
            if (!probeNow || _lumProbeCount >= 12)
                return;
            _lumProbeCount++;

            try
            {
                int backW = graphicsDevice.PresentationParameters.BackBufferWidth;
                int backH = graphicsDevice.PresentationParameters.BackBufferHeight;
                const int strip = 16;

                // GL origin is bottom-left: "top" strip is the high-y one.
                int backTop = -1, backCenter = -1;
                bool topOk = AndroidGlHelpers.TryReadBackbufferStripLuma((backW - strip) / 2, backH - strip, strip, strip, out backTop);
                bool centerOk = AndroidGlHelpers.TryReadBackbufferStripLuma((backW - strip) / 2, (backH - strip) / 2, strip, strip, out backCenter);
                if (!topOk) backTop = -1;
                if (!centerOk) backCenter = -1;

                bool fsrLive = Processes.RenderProcess.AndroidUpscaleMode > 0 && RenderSurfaceMaterial != null && FsrShader != null && RenderSurface != null;
                Console.WriteLine($"LumProbe[{_lumProbeCount}]: f={_lumProbeFrame} fsr={fsrLive} mode={Processes.RenderProcess.AndroidUpscaleMode} back(t,c)=({backTop},{backCenter}) bb={backW}x{backH} cab={Camera?.Style}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"LumProbe error: {ex.Message}");
            }
        }
#endif

        void ResolveFsr(GraphicsDevice gd)
        {
            int backW = gd.PresentationParameters.BackBufferWidth;
            int backH = gd.PresentationParameters.BackBufferHeight;
            float sharpness = Processes.RenderProcess.AndroidFsrSharpness;

            gd.RasterizerState = RasterizerState.CullNone;
            gd.DepthStencilState = DepthStencilState.None;
            gd.BlendState = BlendState.Opaque;

            if (Processes.RenderProcess.AndroidUpscaleMode == 2 && FsrIntermediateSurface != null && RenderSurface.Width < backW)
            {
                gd.SetRenderTarget(FsrIntermediateSurface);
                gd.Clear(ClearOptions.Target | ClearOptions.DepthBuffer | ClearOptions.Stencil, Color.Transparent, 1, 0);
                FsrShader.SetEasu(RenderSurface);
                FsrShader.CurrentTechnique.Passes[0].Apply();
                gd.SamplerStates[0] = SamplerState.LinearClamp;
                gd.DrawUserPrimitives(PrimitiveType.TriangleStrip, FsrQuadVertices, 0, 2);

                gd.SetRenderTarget(null);
                gd.Clear(ClearOptions.Target | ClearOptions.DepthBuffer | ClearOptions.Stencil, Color.Transparent, 1, 0);
                FsrShader.SetRcas(FsrIntermediateSurface, backW, backH, sharpness);
                FsrShader.CurrentTechnique.Passes[0].Apply();
                gd.SamplerStates[0] = SamplerState.LinearClamp;
                gd.DrawUserPrimitives(PrimitiveType.TriangleStrip, FsrQuadVertices, 0, 2);
            }
            else
            {
                gd.SetRenderTarget(null);
                gd.Clear(ClearOptions.Target | ClearOptions.DepthBuffer | ClearOptions.Stencil, Color.Transparent, 1, 0);
                FsrShader.SetRcas(RenderSurface, RenderSurface.Width, RenderSurface.Height, sharpness);
                FsrShader.CurrentTechnique.Passes[0].Apply();
                gd.SamplerStates[0] = SamplerState.LinearClamp;
                gd.DrawUserPrimitives(PrimitiveType.TriangleStrip, FsrQuadVertices, 0, 2);
            }
        }

        void ResolveFsrCombined(GraphicsDevice gd)
        {
            // Combined FSR EASU + RCAS in single pass (no tonemap)
            // Preserves original game color grading
            // Saves 2 full-screen passes = major bandwidth savings on Mali

            int backW = gd.PresentationParameters.BackBufferWidth;
            int backH = gd.PresentationParameters.BackBufferHeight;
            float sharpness = Processes.RenderProcess.AndroidFsrSharpness;

            gd.RasterizerState = RasterizerState.CullNone;
            gd.DepthStencilState = DepthStencilState.None;
            gd.BlendState = BlendState.Opaque;
            gd.SetRenderTarget(null); // Render directly to back buffer
            gd.Clear(ClearOptions.Target | ClearOptions.DepthBuffer | ClearOptions.Stencil, Color.Transparent, 1, 0);

            FsrShader.SetEasuRcas(RenderSurface, sharpness);
            FsrShader.CurrentTechnique.Passes[0].Apply();

            gd.SamplerStates[0] = SamplerState.LinearClamp;
            gd.DrawUserPrimitives(PrimitiveType.TriangleStrip, FsrQuadVertices, 0, 2);
        }

        void DrawSequences(GraphicsDevice graphicsDevice, bool logging)
        {
            DrawSequencesRange(graphicsDevice, logging, 0, (int)RenderPrimitiveSequence.Sentinel);
        }

        void DrawSequencesRange(GraphicsDevice graphicsDevice, bool logging, int startSeq, int endSeq)
        {
            if (Game.Settings.DynamicShadows && (RenderProcess.ShadowMapCount > 0) && SceneryShader != null)
                SceneryShader.SetShadowMap(ShadowMapLightViewProjShadowProj, ShadowMap, RenderProcess.ShadowMapLimit);

            var renderItems = RenderItemsSequence;
            renderItems.Clear();
            for (var i = startSeq; i < endSeq; i++)
            {
                if (logging) Console.WriteLine("    {0} {{", (RenderPrimitiveSequence)i);
                var sequence = RenderItems[i];
                foreach (var sequenceMaterial in sequence)
                {
                    if (sequenceMaterial.Value.Count == 0)
                        continue;
#if ANDROID
                    // Bisection filter v2: per-group interior hiding (see CabGroupHidden).
                    if (CabTestState.Phase >= 1 && CabTestState.Phase <= 4 &&
                        (i == (int)RenderPrimitiveSequence.InteriorOpaque || i == (int)RenderPrimitiveSequence.InteriorBlended))
                    {
                        if (CabGroupHidden(sequenceMaterial.Key, CabTestState.Phase))
                            continue;
                    }
#endif
                    if (sequenceMaterial.Key == DummyBlendedMaterial)
                    {
                        // Blended: multiple materials, group by material as much as possible without destroying ordering.
                        Material lastMaterial = null;
                        foreach (var renderItem in sequenceMaterial.Value)
                        {
                            if (lastMaterial != renderItem.Material)
                            {
                                if (renderItems.Count > 0)
                                {
                                    if (logging) Console.WriteLine("      {0,-5} * {1}", renderItems.Count, lastMaterial);
                                    lastMaterial.Render(graphicsDevice, renderItems, ref XNACameraView, ref XNACameraProjection);
                                    renderItems.Clear();
                                }
                                if (lastMaterial != null)
                                    lastMaterial.ResetState(graphicsDevice);
#if DEBUG_RENDER_STATE
                                if (lastMaterial != null)
                                    DebugRenderState(graphicsDevice, lastMaterial.ToString());
#endif
                                renderItem.Material.SetState(graphicsDevice, lastMaterial);
                                lastMaterial = renderItem.Material;
                            }
                            renderItems.Add(renderItem);
                        }
                        if (renderItems.Count > 0)
                        {
                            if (logging) Console.WriteLine("      {0,-5} * {1}", renderItems.Count, lastMaterial);
                            lastMaterial.Render(graphicsDevice, renderItems, ref XNACameraView, ref XNACameraProjection);
                            renderItems.Clear();
                        }
                        if (lastMaterial != null)
                            lastMaterial.ResetState(graphicsDevice);
#if DEBUG_RENDER_STATE
                        if (lastMaterial != null)
                            DebugRenderState(graphicsDevice, lastMaterial.ToString());
#endif
                    }
                    else
                    {
                        if (Game.Settings.DistantMountains && (sequenceMaterial.Key is TerrainSharedDistantMountain || sequenceMaterial.Key is SkyMaterial
                            || sequenceMaterial.Key is MSTSSkyMaterial))
                            continue;
                        // Opaque: single material, render in one go.
                        sequenceMaterial.Key.SetState(graphicsDevice, null);
                        if (logging) Console.WriteLine("      {0,-5} * {1}", sequenceMaterial.Value.Count, sequenceMaterial.Key);
                        sequenceMaterial.Key.Render(graphicsDevice, sequenceMaterial.Value, ref XNACameraView, ref XNACameraProjection);
                        sequenceMaterial.Key.ResetState(graphicsDevice);
#if DEBUG_RENDER_STATE
                        DebugRenderState(graphicsDevice, sequenceMaterial.Key.ToString());
#endif
                    }
                }
                if (logging) Console.WriteLine("    }");
            }

            if (Game.Settings.DynamicShadows && (RenderProcess.ShadowMapCount > 0) && SceneryShader != null)
                SceneryShader.ClearShadowMap();
        }

        void DrawSequencesDistantMountains(GraphicsDevice graphicsDevice, bool logging)
        {
            for (var i = 0; i < (int)RenderPrimitiveSequence.Sentinel; i++)
            {
                if (logging) Console.WriteLine("    {0} {{", (RenderPrimitiveSequence)i);
                var sequence = RenderItems[i];
                foreach (var sequenceMaterial in sequence)
                {
                    if (sequenceMaterial.Value.Count == 0)
                        continue;
                    if (sequenceMaterial.Key is TerrainSharedDistantMountain || sequenceMaterial.Key is SkyMaterial || sequenceMaterial.Key is MSTSSkyMaterial)
                    {
                        // Opaque: single material, render in one go.
                        sequenceMaterial.Key.SetState(graphicsDevice, null);
                        if (logging) Console.WriteLine("      {0,-5} * {1}", sequenceMaterial.Value.Count, sequenceMaterial.Key);
                        sequenceMaterial.Key.Render(graphicsDevice, sequenceMaterial.Value, ref XNACameraView, ref Camera.XnaDistantMountainProjection);
                        sequenceMaterial.Key.ResetState(graphicsDevice);
#if DEBUG_RENDER_STATE
                        DebugRenderState(graphicsDevice, sequenceMaterial.Key.ToString());
#endif
                    }
                }
                if (logging) Console.WriteLine("    }");
            }
        }

#if DEBUG_RENDER_STATE
        static void DebugRenderState(GraphicsDevice graphicsDevice, string location)
        {
            if (graphicsDevice.BlendState != BlendState.Opaque) throw new InvalidOperationException($"BlendState is {graphicsDevice.BlendState}; expected {BlendState.Opaque} at {location}.");
            if (graphicsDevice.DepthStencilState != DepthStencilState.Default) throw new InvalidOperationException($"DepthStencilState is {graphicsDevice.DepthStencilState}; expected {DepthStencilState.Default} at {location}.");
            if (graphicsDevice.RasterizerState != RasterizerState.CullCounterClockwise) throw new InvalidOperationException($"RasterizerState is {graphicsDevice.RasterizerState}; expected {RasterizerState.CullCounterClockwise} at {location}.");
            // TODO: Check graphicsDevice.ScissorRectangle? Tricky because we struggle to know what the default Width/Height should be (different for shadows vs normal)
        }
#endif
    }
}
