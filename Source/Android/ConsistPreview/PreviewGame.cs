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
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Views;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input.Touch;
using Orts.Android.ConsistPreview;
using SystemOperationCanceledException = System.OperationCanceledException;

namespace Orts.Android.ConsistPreview
{
    /// <summary>
    /// MonoGame Game implementation for the consist preview.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This game owns the GraphicsDevice, effect, texture cache, and all GPU resources.
    /// It runs on the MonoGame render thread and must only be created/disposed from
    /// the UI thread via ConsistPreviewView.Attach/Detach.
    /// </para>
    /// <para>
    /// Background work (shape parsing, metadata reading) runs on thread-pool tasks
    /// and posts GPU upload work to the render thread via a thread-safe queue.
    /// </para>
    /// <para>
    /// Teardown: DisposeAsync() sets a flag; the render thread's Update() calls
    /// Dispose(bool) which runs UnloadContent(), disposes GPU resources, and
    /// completes the TaskCompletionSource. Game.Exit() is NOT called.
    /// </para>
    /// </remarks>
    internal sealed class PreviewGame : Game, IDisposable
    {
        // --------------------------------------------------------------------------
        // Constants
        // --------------------------------------------------------------------------

        private const int MaxConcurrentLoads = 2;
        private const int MaxPendingUploads = 128;
        private const float GroundY = -0.15f;
        private const float TrackGauge = 1.435f;
        private const float TieLength = 2.6f;
        private const float TieSpacing = 0.6f;
        private const float RailHeight = 0.18f;

        // Dark studio backdrop matching mpvRx rail-sim UI
        private static readonly Color StudioBackground = new Color(18, 22, 32);

        // --------------------------------------------------------------------------
        // Fields
        // --------------------------------------------------------------------------

        private readonly GraphicsDeviceManager _graphics;
        private readonly ConcurrentQueue<Action> _renderThreadActions = new();
        private readonly SemaphoreSlim _uploadSemaphore = new(MaxConcurrentLoads);
        private int _activeUploadCount = 0;
        private readonly object _uploadCountLock = new();
        private readonly ManualResetEventSlim _allUploadsDone = new(true);

        // Generation counter for cancellation
        private int _generation;
        private CancellationTokenSource? _generationCts;

        // Render resources
        private BasicEffect? _effect;
        private PreviewTextureCache? _textureCache;

        // Ground/track geometry (created once on render thread)
        private VertexBuffer? _groundBuffer;
        private VertexBuffer? _trackBuffer;
        private IndexBuffer? _groundIndexBuffer;
        private IndexBuffer? _trackIndexBuffer;
        private int _groundIndexCount;
        private int _trackIndexCount;

        // Consist state
        private readonly object _consistLock = new();
        private IReadOnlyList<ConsistPreviewCar> _cars = Array.Empty<ConsistPreviewCar>();
        private ConsistPreviewLayout? _layout;
        private readonly Dictionary<string, PreviewCarInstance> _instances = new(StringComparer.Ordinal);
        private string? _selectedCarId;

        // Camera and animation
        private readonly PreviewCamera _camera = new();
        private readonly Dictionary<string, PreviewFlipAnimation> _flipAnimations = new(StringComparer.Ordinal);

        // Picking
        private bool _pickRequested;
        private float _pickX;
        private float _pickY;
        private Action<string?>? _pickCallback;

        // Lifecycle
        private bool _stopping;
        private bool _disposeRequested;
        private TaskCompletionSource<bool>? _disposeTcs;
        private View? _gameView;

        // --------------------------------------------------------------------------
        // Constructor
        // --------------------------------------------------------------------------

        public PreviewGame(Context context)
        {
            _graphics = new GraphicsDeviceManager(this)
            {
                PreferredBackBufferWidth = 800,
                PreferredBackBufferHeight = 600,
                SupportedOrientations = DisplayOrientation.LandscapeLeft | DisplayOrientation.LandscapeRight,
                PreferMultiSampling = false,
                SynchronizeWithVerticalRetrace = true,
            };

            // Ensure content root is set (not used but required by MonoGame)
            Content.RootDirectory = "Content";

            IsMouseVisible = true;
            InactiveSleepTime = TimeSpan.FromMilliseconds(16);
        }

        // --------------------------------------------------------------------------
        // Public API (called from ConsistPreviewView via lock)
        // --------------------------------------------------------------------------

        public View? GameView => _gameView;

        /// <summary>Callback invoked when vehicle loading finishes or status changes.</summary>
        public Action<string>? StatusChanged { get; set; }

        /// <summary>Sets a single vehicle centered at the origin for TSRE5-style inspection.</summary>
        public void SetSingleVehicle(ConsistPreviewCar? car)
        {
            if (car == null)
            {
                StatusChanged?.Invoke("Select a loco or coach");
                SetConsist(Array.Empty<ConsistPreviewCar>(), ConsistPreviewLayout.Create(Array.Empty<ConsistPreviewLayoutCar>()));
                return;
            }

            lock (_consistLock)
            {
                if (_cars.Count == 1 &&
                    string.Equals(_cars[0].Id, car.Id, StringComparison.Ordinal) &&
                    string.Equals(_cars[0].WagonFilePath, car.WagonFilePath, StringComparison.OrdinalIgnoreCase))
                {
                    // Same vehicle: only update flip animation without re-reading MSTS shape from storage!
                    _cars = new[] { car };
                    if (_flipAnimations.TryGetValue(car.Id, out var anim))
                        anim.SetAuthoritative(car.Flipped, animate: true);
                    if (_instances.TryGetValue(car.Id, out var existing))
                        existing.UpdateFromCar(car);
                    return;
                }
            }

            StatusChanged?.Invoke($"Loading {car.DisplayName}…");
            var layout = ConsistPreviewLayout.Create(new[]
            {
                new ConsistPreviewLayoutCar(car.Id, 20f, car.Flipped)
            });
            SetConsist(new[] { car }, layout);
            Select(car.Id, target: false);
            _camera.SetTarget(new PreviewCameraPoint(0f, 1.8f, 0f), animate: true);
        }

        /// <summary>Sets the consist and starts background loading.</summary>
        public void SetConsist(IReadOnlyList<ConsistPreviewCar> cars, ConsistPreviewLayout layout)
        {
            lock (_consistLock)
            {
                _cars = cars;
                _layout = layout;

                // Build or update instances
                foreach (var car in cars)
                {
                    if (!_instances.TryGetValue(car.Id, out var instance))
                    {
                        var entry = layout.Cars.FirstOrDefault(e => e.Id == car.Id);
                        if (entry != null)
                        {
                            instance = new PreviewCarInstance(car, entry);
                            _instances[car.Id] = instance;
                        }
                    }
                    else
                    {
                        instance.UpdateFromCar(car);
                    }
                }

                // Remove instances for cars no longer in the consist
                var toRemove = new List<string>();
                foreach (var kvp in _instances)
                {
                    bool found = false;
                    foreach (var car in cars)
                    {
                        if (car.Id == kvp.Key)
                        {
                            found = true;
                            break;
                        }
                    }
                    if (!found) toRemove.Add(kvp.Key);
                }
                foreach (var id in toRemove)
                {
                    if (_instances.TryGetValue(id, out var removedInstance))
                    {
                        removedInstance.Dispose();
                    }
                    _instances.Remove(id);
                    _flipAnimations.Remove(id);
                }

                // Ensure flip animations exist
                foreach (var car in cars)
                {
                    if (!_flipAnimations.ContainsKey(car.Id))
                    {
                        _flipAnimations[car.Id] = new PreviewFlipAnimation();
                    }
                    _flipAnimations[car.Id].SetAuthoritative(car.Flipped, animate: false);
                }

                // Kick off background generation
                IncrementGeneration();
            }
        }

        public void UpdateLayout(ConsistPreviewLayout layout)
        {
            // Post layout update to render thread so it applies atomically with GPU resources
            _renderThreadActions.Enqueue(() =>
            {
                lock (_consistLock)
                {
                    _layout = layout;
                    // Update layout entries for existing instances
                    foreach (var entry in layout.Cars)
                    {
                        if (_instances.TryGetValue(entry.Id, out var instance))
                        {
                            instance.UpdateLayoutEntry(entry);
                        }
                    }
                }
            });
        }

        /// <summary>Selects a car by ID, optionally animating the camera to it.</summary>
        public void Select(string id, bool target)
        {
            lock (_consistLock)
            {
                _selectedCarId = id;
                if (target && _layout?.TryGetCar(id, out var entry) == true)
                {
                    var point = new PreviewCameraPoint(0f, 0f, entry.CenterZMeters);
                    _camera.SetTarget(point, animate: true);
                }
            }
        }

        /// <summary>Requests a flip of the currently selected car.</summary>
        public void FlipSelected()
        {
            string? id;
            lock (_consistLock)
            {
                id = _selectedCarId;
            }
            if (id != null)
            {
                // The builder persists the flip; we just animate locally.
                // ConsistPreviewView.Flip() will raise CarFlipRequested and the builder
                // will call SetCars again with the updated Flipped flag.
                lock (_consistLock)
                {
                    if (_flipAnimations.TryGetValue(id, out var anim))
                    {
                        anim.SetAuthoritative(!anim.IsTransitioning && Math.Abs(anim.RotationDegrees - 180f) < 0.01f
                            ? false : true, animate: true);
                    }
                }
            }
        }

        /// <summary>Resets the camera to default framing.</summary>
        public void ResetCamera()
        {
            _camera.Reset(animate: true);
        }

        /// <summary>Animates the camera 180 degrees around the current target.</summary>
        public void OppositeCamera()
        {
            _camera.Opposite(animate: true);
        }

        /// <summary>Orbits the camera by the given deltas (degrees).</summary>
        public void Orbit(float deltaAzimuth, float deltaPitch)
        {
            _camera.Orbit(deltaAzimuth, deltaPitch);
        }

        /// <summary>Zooms the camera by the given delta (metres).</summary>
        public void Zoom(float deltaDistance)
        {
            _camera.Zoom(deltaDistance);
        }

        /// <summary>Requests an asynchronous pick at the given screen coordinates.</summary>
        /// <param name="onPicked">Callback invoked on the render thread when pick completes.</param>
        public void RequestPick(float x, float y, Action<string?> onPicked)
        {
            _pickRequested = true;
            _pickX = x;
            _pickY = y;
            _pickCallback = onPicked;
        }

        /// <summary>Stops the render loop and prevents further uploads.</summary>
        public void StopRendering()
        {
            _stopping = true;
            try { _generationCts?.Cancel(); } catch { }
            while (_renderThreadActions.TryDequeue(out _)) { }
        }

        /// <summary>Disposes all resources asynchronously. Must be called from UI thread.</summary>
        public Task DisposeAsync()
        {
            if (_disposeTcs != null) return _disposeTcs.Task;

            _disposeTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            _disposeRequested = true;
            StopRendering();
            // Do NOT call Exit() - it moves the host Activity to background.
            // The render thread will call Dispose() when it processes _disposeRequested in Update.
            return _disposeTcs.Task;
        }

        /// <summary>Fallback cleanup when Pause() stops the render loop before Update() processes _disposeRequested.</summary>
        internal void ForceDisposeAfterPause()
        {
            StopRendering();
            try { _generationCts?.Dispose(); } catch { }
            _generationCts = null;
            _disposeTcs?.TrySetResult(true);
        }

        // --------------------------------------------------------------------------
        // Game overrides
        // --------------------------------------------------------------------------

        protected override void Initialize()
        {
            base.Initialize();

            // Capture the GameView after AndroidGameWindow creates it
            _gameView = Services.GetService(typeof(View)) as View;
        }

        protected override void LoadContent()
        {
            global::Android.Util.Log.Info("ConsistPreview", "LoadContent: starting");
            _effect = new BasicEffect(GraphicsDevice)
            {
                VertexColorEnabled = true,
                LightingEnabled = true,
                AmbientLightColor = new Vector3(0.5f, 0.5f, 0.5f),
                FogEnabled = false,
            };

            // DirectionalLight0 and DirectionalLight1 are read-only properties;
            // configure their members directly instead of assigning via initializer.
            _effect.DirectionalLight0.Direction = Vector3.Normalize(new Vector3(-1, -1, -1));
            _effect.DirectionalLight0.DiffuseColor = new Vector3(0.8f, 0.8f, 0.8f);
            _effect.DirectionalLight0.SpecularColor = Vector3.Zero;
            _effect.DirectionalLight1.Direction = Vector3.Normalize(new Vector3(1, -2, 1));
            _effect.DirectionalLight1.DiffuseColor = new Vector3(0.3f, 0.3f, 0.3f);
            _effect.DirectionalLight1.SpecularColor = Vector3.Zero;

            _textureCache = new PreviewTextureCache(GraphicsDevice);

            CreateGroundAndTrackGeometry();
            global::Android.Util.Log.Info("ConsistPreview", $"LoadContent: ground={_groundBuffer != null}, track={_trackBuffer != null}");

            // Start background generation if we have cars
            lock (_consistLock)
            {
                if (_cars.Count > 0)
                {
                    IncrementGeneration();
                }
            }
        }

        protected override void UnloadContent()
        {
            // Dispose GPU resources on render thread
            _groundBuffer?.Dispose(); _groundBuffer = null;
            _trackBuffer?.Dispose(); _trackBuffer = null;
            _groundIndexBuffer?.Dispose(); _groundIndexBuffer = null;
            _trackIndexBuffer?.Dispose(); _trackIndexBuffer = null;

            lock (_consistLock)
            {
                foreach (var instance in _instances.Values)
                {
                    instance.Dispose();
                }
                _instances.Clear();
            }

            _textureCache?.Dispose(); _textureCache = null;
            _effect?.Dispose(); _effect = null;

            base.UnloadContent();
        }

        protected override void Update(GameTime gameTime)
        {
            // If dispose was requested, run the full dispose on the render thread
            if (_disposeRequested)
            {
                Dispose(true);
                GC.SuppressFinalize(this);
                _disposeTcs?.TrySetResult(true);
                return;
            }

            if (_stopping)
            {
                // Let the dispose complete
                return;
            }

            var deltaSeconds = (float)gameTime.ElapsedGameTime.TotalSeconds;
            if (!float.IsFinite(deltaSeconds) || deltaSeconds <= 0f)
                return;

            // Update camera
            _camera.Update(deltaSeconds);

            // Update flip animations
            lock (_consistLock)
            {
                foreach (var anim in _flipAnimations.Values)
                {
                    anim.Update(deltaSeconds);
                }
            }

            // Process render-thread actions (GPU uploads, etc.)
            // Limit to 4 actions per frame to prevent frame spikes
            for (int i = 0; i < 4 && _renderThreadActions.TryDequeue(out var action); i++)
            {
                try { action(); } catch { /* swallow upload errors */ }
            }

            // Drain pending uploads semaphore - remove busy-loop
            // The semaphore self-regulates via WaitAsync in LoadConsistGenerationAsync

            base.Update(gameTime);
        }

        protected override void Draw(GameTime gameTime)
        {
            GraphicsDevice.Clear(StudioBackground);

            if (_effect == null || _textureCache == null)
            {
                global::Android.Util.Log.Warn("ConsistPreview", $"Draw: effect={(_effect != null)}, textureCache={(_textureCache != null)}");
                return;
            }

            var viewport = GraphicsDevice.Viewport;
            var aspectRatio = viewport.Height > 0 ? (float)viewport.Width / viewport.Height : 16f / 9f;

            GraphicsDevice.DepthStencilState = DepthStencilState.Default;
            GraphicsDevice.RasterizerState = RasterizerState.CullNone;
            GraphicsDevice.BlendState = BlendState.AlphaBlend;

            // Camera matrices
            var cameraPos = CalculateCameraPosition();
            var view = Matrix.CreateLookAt(cameraPos, new Vector3(_camera.Target.X, _camera.Target.Y, _camera.Target.Z), Vector3.Up);
            var projection = Matrix.CreatePerspectiveFieldOfView(MathHelper.PiOver4, aspectRatio, 0.1f, 500f);

            _effect.View = view;
            _effect.Projection = projection;

            // Draw ground
            DrawGround();

            // Draw track
            DrawTrack();

            // Draw cars
            DrawCars(view, projection);

            // Draw freight overlays
            DrawFreightOverlays(view, projection);

            // Handle pick request
            if (_pickRequested)
            {
                PerformPick(view, projection, viewport);
            }

            base.Draw(gameTime);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                // Avoid blocking route launch or UI teardown for 5 seconds when stopping.
                if (!_allUploadsDone.Wait(TimeSpan.FromMilliseconds(150)))
                {
                    global::global::Android.Util.Log.Warn("ConsistPreview", "Timed out waiting for uploads to complete during dispose");
                }
                _uploadSemaphore?.Dispose();
                _generationCts?.Dispose();
                _allUploadsDone?.Dispose();
            }
            base.Dispose(disposing);

            _disposeTcs?.TrySetResult(true);
        }

        // --------------------------------------------------------------------------
        // Render-thread helpers
        // --------------------------------------------------------------------------

        private void CreateGroundAndTrackGeometry()
        {
            // Ground: subtle dark studio floor centered at origin
            var groundColor = new Color(30, 35, 48);
            var groundVertices = new[]
            {
                new VertexPositionColor(new Vector3(-500f, GroundY, -500f), groundColor),
                new VertexPositionColor(new Vector3(500f, GroundY, -500f), groundColor),
                new VertexPositionColor(new Vector3(500f, GroundY, 500f), groundColor),
                new VertexPositionColor(new Vector3(-500f, GroundY, 500f), groundColor),
            };
            var groundIndices = new ushort[] { 0, 1, 2, 2, 3, 0 };

            _groundBuffer = new VertexBuffer(GraphicsDevice, VertexPositionColor.VertexDeclaration, 4, BufferUsage.WriteOnly);
            _groundBuffer.SetData(groundVertices);
            _groundIndexBuffer = new IndexBuffer(GraphicsDevice, IndexElementSize.SixteenBits, 6, BufferUsage.WriteOnly);
            _groundIndexBuffer.SetData(groundIndices);
            _groundIndexCount = 6;

            // Track: simple rails and ties along Z
            var trackVertices = new List<VertexPositionColor>();
            var trackIndices = new List<ushort>();
            var tieColor = new Color(80, 60, 40);
            var railColor = new Color(100, 100, 100);

            // Layout bounds
            float minZ = -200f, maxZ = 200f;
            lock (_consistLock)
            {
                if (_layout != null && _layout.TotalLengthMeters > 0)
                {
                    float half = _layout.TotalLengthMeters * 0.5f + 20f;
                    minZ = -half;
                    maxZ = half;
                }
            }

            int vertexBase = 0;
            for (float z = minZ; z <= maxZ; z += TieSpacing)
            {
                // Tie
                float y = GroundY + 0.02f;
                float halfTie = TieLength * 0.5f;
                trackVertices.Add(new VertexPositionColor(new Vector3(-halfTie, y, z), tieColor));
                trackVertices.Add(new VertexPositionColor(new Vector3(halfTie, y, z), tieColor));
                trackVertices.Add(new VertexPositionColor(new Vector3(halfTie, y + 0.15f, z), tieColor));
                trackVertices.Add(new VertexPositionColor(new Vector3(-halfTie, y + 0.15f, z), tieColor));

                trackIndices.Add((ushort)vertexBase);
                trackIndices.Add((ushort)(vertexBase + 1));
                trackIndices.Add((ushort)(vertexBase + 2));
                trackIndices.Add((ushort)(vertexBase + 2));
                trackIndices.Add((ushort)(vertexBase + 3));
                trackIndices.Add((ushort)vertexBase);

                vertexBase += 4;
            }

            // Rails (two lines along Z)
            float railHalfGauge = TrackGauge * 0.5f;
            float railTop = GroundY + 0.17f + RailHeight;

            // Left rail
            trackVertices.Add(new VertexPositionColor(new Vector3(-railHalfGauge, GroundY + 0.17f, minZ), railColor));
            trackVertices.Add(new VertexPositionColor(new Vector3(-railHalfGauge, railTop, minZ), railColor));
            trackVertices.Add(new VertexPositionColor(new Vector3(-railHalfGauge, railTop, maxZ), railColor));
            trackVertices.Add(new VertexPositionColor(new Vector3(-railHalfGauge, GroundY + 0.17f, maxZ), railColor));
            trackIndices.Add((ushort)vertexBase);
            trackIndices.Add((ushort)(vertexBase + 1));
            trackIndices.Add((ushort)(vertexBase + 2));
            trackIndices.Add((ushort)(vertexBase + 2));
            trackIndices.Add((ushort)(vertexBase + 3));
            trackIndices.Add((ushort)vertexBase);
            vertexBase += 4;

            // Right rail
            trackVertices.Add(new VertexPositionColor(new Vector3(railHalfGauge, GroundY + 0.17f, minZ), railColor));
            trackVertices.Add(new VertexPositionColor(new Vector3(railHalfGauge, railTop, minZ), railColor));
            trackVertices.Add(new VertexPositionColor(new Vector3(railHalfGauge, railTop, maxZ), railColor));
            trackVertices.Add(new VertexPositionColor(new Vector3(railHalfGauge, GroundY + 0.17f, maxZ), railColor));
            trackIndices.Add((ushort)vertexBase);
            trackIndices.Add((ushort)(vertexBase + 1));
            trackIndices.Add((ushort)(vertexBase + 2));
            trackIndices.Add((ushort)(vertexBase + 2));
            trackIndices.Add((ushort)(vertexBase + 3));
            trackIndices.Add((ushort)vertexBase);
            vertexBase += 4;

            _trackBuffer = new VertexBuffer(GraphicsDevice, VertexPositionColor.VertexDeclaration, trackVertices.Count, BufferUsage.WriteOnly);
            _trackBuffer.SetData(trackVertices.ToArray());

            // Use 32-bit indices if track vertex count exceeds 16-bit limit
            var trackIndexElementSize = trackVertices.Count > ushort.MaxValue 
                ? IndexElementSize.ThirtyTwoBits 
                : IndexElementSize.SixteenBits;

            if (trackIndexElementSize == IndexElementSize.ThirtyTwoBits)
            {
                var indices32 = trackIndices.ConvertAll(i => (int)i);
                _trackIndexBuffer = new IndexBuffer(GraphicsDevice, IndexElementSize.ThirtyTwoBits, trackIndices.Count, BufferUsage.WriteOnly);
                _trackIndexBuffer.SetData(indices32.ToArray());
            }
            else
            {
                _trackIndexBuffer = new IndexBuffer(GraphicsDevice, IndexElementSize.SixteenBits, trackIndices.Count, BufferUsage.WriteOnly);
                _trackIndexBuffer.SetData(trackIndices.ToArray());
            }
            _trackIndexCount = trackIndices.Count;
        }

        private Vector3 CalculateCameraPosition()
        {
            float azimuth = MathHelper.ToRadians(_camera.AzimuthDegrees);
            float pitch = MathHelper.ToRadians(_camera.PitchDegrees);
            float distance = _camera.DistanceMeters;

            float x = distance * MathF.Cos(pitch) * MathF.Sin(azimuth);
            float y = distance * MathF.Sin(pitch);
            float z = distance * MathF.Cos(pitch) * MathF.Cos(azimuth);

            return new Vector3(
                _camera.Target.X + x,
                _camera.Target.Y + y,
                _camera.Target.Z + z);
        }

        private void DrawGround()
        {
            if (_groundBuffer == null || _groundIndexBuffer == null || _effect == null) return;

            _effect.World = Matrix.Identity;
            _effect.TextureEnabled = false;
            _effect.VertexColorEnabled = true;
            _effect.LightingEnabled = false; // Ground has no normals, disable lighting

            foreach (var pass in _effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                GraphicsDevice.SetVertexBuffer(_groundBuffer);
                GraphicsDevice.Indices = _groundIndexBuffer;
                GraphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, _groundIndexCount / 3);
            }
        }

        private void DrawTrack()
        {
            if (_trackBuffer == null || _trackIndexBuffer == null || _effect == null) return;

            _effect.World = Matrix.Identity;
            _effect.TextureEnabled = false;
            _effect.VertexColorEnabled = true;
            _effect.LightingEnabled = false; // Track has no normals, disable lighting

            foreach (var pass in _effect.CurrentTechnique.Passes)
            {
                pass.Apply();
                GraphicsDevice.SetVertexBuffer(_trackBuffer);
                GraphicsDevice.Indices = _trackIndexBuffer;
                GraphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, _trackIndexCount / 3);
            }
        }

        private void DrawCars(Matrix view, Matrix projection)
        {
            if (_effect == null || _textureCache == null) return;

            lock (_consistLock)
            {
                foreach (var entry in _layout?.Cars ?? Array.Empty<ConsistPreviewLayoutEntry>())
                {
                    if (!_instances.TryGetValue(entry.Id, out var instance)) continue;
                    if (instance.CpuShape == null) continue;

                    var flipAnim = _flipAnimations.GetValueOrDefault(entry.Id);
                    float flipRotation = flipAnim?.RotationDegrees ?? (entry.Flipped ? 180f : 0f);
                    float flipRad = MathHelper.ToRadians(flipRotation);

                    var world = Matrix.CreateRotationY(flipRad) *
                                Matrix.CreateTranslation(0f, 0f, entry.CenterZMeters); // Z is forward in our layout

                    _effect.World = world;
                    _effect.View = view;
                    _effect.Projection = projection;

                    // Draw each sub-object using GPU buffers
                    foreach (var subObject in instance.CpuShape.SubObjects)
                    {
                        if (subObject.VertexBuffer == null || subObject.IndexBuffers.Count == 0) continue;

                        _effect.VertexColorEnabled = false;
                        GraphicsDevice.SetVertexBuffer(subObject.VertexBuffer);

                        foreach (var primitive in subObject.Primitives)
                        {
                            if (!subObject.IndexBuffers.TryGetValue(primitive.GetHashCode(), out var indexBuffer))
                                continue;

                            _effect.World = primitive.Matrix * world;

                            // Bind texture for this primitive
                            var texture = _textureCache.GetOrLoad(primitive.TextureImageName, instance.CpuShape.ShapeDirectory);
                            _effect.Texture = texture;
                            _effect.TextureEnabled = texture != null;

                            foreach (var pass in _effect.CurrentTechnique.Passes)
                            {
                                pass.Apply();
                                GraphicsDevice.Indices = indexBuffer;
                                GraphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, indexBuffer.IndexCount / 3);
                            }
                        }
                    }
                }
            }
        }

        private void DrawFreightOverlays(Matrix view, Matrix projection)
        {
            if (_effect == null || _textureCache == null) return;

            lock (_consistLock)
            {
                foreach (var entry in _layout?.Cars ?? Array.Empty<ConsistPreviewLayoutEntry>())
                {
                    if (!_instances.TryGetValue(entry.Id, out var instance)) continue;
                    if (instance.FreightCpuShape == null) continue;

                    var flipAnim = _flipAnimations.GetValueOrDefault(entry.Id);
                    float flipRotation = flipAnim?.RotationDegrees ?? (entry.Flipped ? 180f : 0f);
                    float flipRad = MathHelper.ToRadians(flipRotation);

                    var world = Matrix.CreateRotationY(flipRad) *
                                Matrix.CreateTranslation(0f, 0f, entry.CenterZMeters);

                    _effect.World = world;
                    _effect.View = view;
                    _effect.Projection = projection;

                    // Draw each sub-object using GPU buffers (freight overlay)
                    foreach (var subObject in instance.FreightCpuShape.SubObjects)
                    {
                        if (subObject.VertexBuffer == null || subObject.IndexBuffers.Count == 0) continue;

                        _effect.VertexColorEnabled = false;
                        GraphicsDevice.SetVertexBuffer(subObject.VertexBuffer);

                        foreach (var primitive in subObject.Primitives)
                        {
                            if (!subObject.IndexBuffers.TryGetValue(primitive.GetHashCode(), out var indexBuffer))
                                continue;

                            _effect.World = primitive.Matrix * world;

                            // Bind texture for this primitive
                            var texture = _textureCache.GetOrLoad(primitive.TextureImageName, instance.FreightCpuShape.ShapeDirectory);
                            _effect.Texture = texture;
                            _effect.TextureEnabled = texture != null;

                            foreach (var pass in _effect.CurrentTechnique.Passes)
                            {
                                pass.Apply();
                                GraphicsDevice.Indices = indexBuffer;
                                GraphicsDevice.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, indexBuffer.IndexCount / 3);
                            }
                        }
                    }
                }
            }
        }

        private void PerformPick(Matrix view, Matrix projection, Viewport viewport)
        {
            _pickRequested = false;
            var callback = _pickCallback;
            _pickCallback = null;
            string? pickedId = null;

            // Create ray from screen coordinates
            var nearPoint = viewport.Unproject(new Vector3(_pickX, _pickY, 0f), projection, view, Matrix.Identity);
            var farPoint = viewport.Unproject(new Vector3(_pickX, _pickY, 1f), projection, view, Matrix.Identity);
            var rayDirection = Vector3.Normalize(farPoint - nearPoint);
            var ray = new Ray(nearPoint, rayDirection);

            float closestDistance = float.MaxValue;

            lock (_consistLock)
            {
                foreach (var entry in _layout?.Cars ?? Array.Empty<ConsistPreviewLayoutEntry>())
                {
                    if (!_instances.TryGetValue(entry.Id, out var instance)) continue;
                    if (instance.CpuShape == null || !instance.CpuShape.HasBounds) continue;

                    // Transform ray into local space of this car
                    var flipAnim = _flipAnimations.GetValueOrDefault(entry.Id);
                    float flipRotation = flipAnim?.RotationDegrees ?? (entry.Flipped ? 180f : 0f);
                    float flipRad = MathHelper.ToRadians(flipRotation);

                    var world = Matrix.CreateRotationY(flipRad) *
                                Matrix.CreateTranslation(0f, 0f, entry.CenterZMeters);

                    // Inverse world matrix to transform ray to local space
                    Matrix.Invert(ref world, out var invWorld);
                    var localOrigin = Vector3.Transform(ray.Position, invWorld);
                    var localDirection = Vector3.TransformNormal(ray.Direction, invWorld);
                    var localRay = new Ray(localOrigin, localDirection);

                    var bounds = instance.CpuShape.Bounds;
                    var box = new BoundingBox(bounds.Min, bounds.Max);

                    localRay.Intersects(ref box, out float? distance);
                    if (distance.HasValue && distance.Value < closestDistance)
                    {
                        closestDistance = distance.Value;
                        pickedId = entry.Id;
                    }
                }
            }

            // Post callback to Android UI thread
            var cb = callback;
            if (cb != null)
            {
                new Handler(Looper.MainLooper).Post(() => cb(pickedId));
            }
        }

        // --------------------------------------------------------------------------
        // Background generation
        // --------------------------------------------------------------------------

        private void IncrementGeneration()
        {
            int gen = Interlocked.Increment(ref _generation);
            _generationCts?.Cancel();
            _generationCts = new CancellationTokenSource();
            var cts = _generationCts;
            var token = cts.Token;

            Task.Run(async () =>
            {
                await LoadConsistGenerationAsync(gen, token).ConfigureAwait(false);
            }, token);
        }

        private async Task LoadConsistGenerationAsync(int generation, CancellationToken token)
        {
            try
            {
                // Read metadata for all cars (outside lock to avoid blocking render thread)
                var carMetadata = new Dictionary<string, MstsPreviewMetadata>();
                var mainShapePaths = new Dictionary<string, string>();
                var freightShapePaths = new Dictionary<string, string>();

                // Copy car list under lock, then release for metadata reading
                ConsistPreviewCar[] carsSnapshot;
                lock (_consistLock)
                {
                    carsSnapshot = _cars.ToArray();
                }

                foreach (var car in carsSnapshot)
                {
                    if (token.IsCancellationRequested) return;

                    var metadata = MstsPreviewMetadataReader.Read(car.WagonFilePath);
                    carMetadata[car.Id] = metadata;

                    if (metadata.ParsedSuccessfully)
                    {
                        if (!string.IsNullOrEmpty(metadata.MainShapePath))
                        {
                            mainShapePaths[car.Id] = metadata.MainShapePath;
                        }
                        if (!string.IsNullOrEmpty(metadata.FreightShapePath))
                        {
                            freightShapePaths[car.Id] = metadata.FreightShapePath;
                        }
                    }
                }

                // Load shapes in parallel (bounded)
                var shapeTasks = new List<Task>();
                var semaphore = new SemaphoreSlim(MaxConcurrentLoads);

                // Load main shapes
                foreach (var kvp in mainShapePaths)
                {
                    if (token.IsCancellationRequested) break;

                    string carId = kvp.Key;
                    string shapePath = kvp.Value;

                    await semaphore.WaitAsync(token).ConfigureAwait(false);

                    var task = Task.Run(async () =>
                    {
                        try
                        {
                            if (token.IsCancellationRequested) return;

                            var cpuShape = PreviewCpuShape.Load(shapePath, token);

                            // Post GPU upload to render thread
                            if (cpuShape != null && !token.IsCancellationRequested)
                            {
                                await UploadShapeToGpuAsync(carId, cpuShape, generation, token, isFreight: false).ConfigureAwait(false);
                            }
                        }
                        catch (SystemOperationCanceledException) { }
                        catch (Exception ex)
                        {
                            global::global::Android.Util.Log.Error("ConsistPreview", $"Main shape load failed for {carId}: {ex}");
                        }
                        finally
                        {
                            semaphore.Release();
                        }
                    }, token);

                    shapeTasks.Add(task);
                }

                // Load freight shapes (overlay)
                foreach (var kvp in freightShapePaths)
                {
                    if (token.IsCancellationRequested) break;

                    string carId = kvp.Key;
                    string shapePath = kvp.Value;

                    await semaphore.WaitAsync(token).ConfigureAwait(false);

                    var task = Task.Run(async () =>
                    {
                        try
                        {
                            if (token.IsCancellationRequested) return;

                            var cpuShape = PreviewCpuShape.Load(shapePath, token);

                            // Post GPU upload to render thread
                            if (cpuShape != null && !token.IsCancellationRequested)
                            {
                                await UploadShapeToGpuAsync(carId, cpuShape, generation, token, isFreight: true).ConfigureAwait(false);
                            }
                        }
                        catch (SystemOperationCanceledException) { }
                        catch (Exception ex)
                        {
                            global::global::Android.Util.Log.Error("ConsistPreview", $"Freight shape load failed for {carId}: {ex}");
                        }
                        finally
                        {
                            semaphore.Release();
                        }
                    }, token);

                    shapeTasks.Add(task);
                }

                await Task.WhenAll(shapeTasks).ConfigureAwait(false);
            }
            catch (SystemOperationCanceledException) { }
            catch (Exception ex)
            {
                global::global::Android.Util.Log.Error("ConsistPreview", $"Generation {generation} failed: {ex}");
            }
        }

        private Task UploadShapeToGpuAsync(string carId, PreviewCpuShape cpuShape, int generation, CancellationToken token, bool isFreight)
        {
            var tcs = new TaskCompletionSource<bool>();

            // Track active upload
            lock (_uploadCountLock)
            {
                _activeUploadCount++;
                _allUploadsDone.Reset();
            }

            // Queue upload on render thread
            _renderThreadActions.Enqueue(() =>
            {
                try
                {
                    // Generation check: only apply if this generation is still current
                    if (generation != _generation)
                    {
                        return;
                    }

                    lock (_consistLock)
                    {
                        if (_instances.TryGetValue(carId, out var instance))
                        {
                            if (isFreight)
                            {
                                instance.SetFreightCpuShape(cpuShape, GraphicsDevice);
                            }
                            else
                            {
                                instance.SetCpuShape(cpuShape, GraphicsDevice);
                                if (cpuShape.HasBounds)
                                {
                                    var ext = cpuShape.Bounds.Extents;
                                    var center = cpuShape.Bounds.Center;
                                    float maxSpan = Math.Max(ext.Z, Math.Max(ext.X, ext.Y));
                                    float idealDist = Math.Clamp(maxSpan * 1.25f, 10f, 38f);
                                    _camera.SetTarget(new PreviewCameraPoint(0f, Math.Max(1.2f, center.Y), 0f), animate: true);
                                    _camera.SetDistance(idealDist, animate: true);
                                    StatusChanged?.Invoke($"{instance.Car.DisplayName}  ·  {ext.Z:F1}m");
                                }
                                else
                                {
                                    StatusChanged?.Invoke(instance.Car.DisplayName);
                                }
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    global::global::Android.Util.Log.Error("ConsistPreview", $"GPU upload failed for {carId}: {ex}");
                }
                finally
                {
                    tcs.TrySetResult(true);
                    lock (_uploadCountLock)
                    {
                        _activeUploadCount--;
                        if (_activeUploadCount == 0)
                            _allUploadsDone.Set();
                    }
                }
            });

            return tcs.Task;
        }

        // --------------------------------------------------------------------------
        // Car instance
        // --------------------------------------------------------------------------

        private sealed class PreviewCarInstance : IDisposable
        {
            public ConsistPreviewCar Car { get; }
            public ConsistPreviewLayoutEntry LayoutEntry { get; private set; }
            public PreviewCpuShape? CpuShape { get; private set; }
            public PreviewCpuShape? FreightCpuShape { get; private set; }
            private bool _disposed;

            public PreviewCarInstance(ConsistPreviewCar car, ConsistPreviewLayoutEntry entry)
            {
                Car = car;
                LayoutEntry = entry;
            }

            public void UpdateLayoutEntry(ConsistPreviewLayoutEntry entry)
            {
                LayoutEntry = entry;
            }

            public void UpdateFromCar(ConsistPreviewCar car)
            {
                // Car properties that can change: Flipped, DisplayName
                // LayoutEntry.Flipped is updated by the layout rebuild
            }

            public void SetCpuShape(PreviewCpuShape shape, GraphicsDevice device)
            {
                CpuShape = shape;
                // Create GPU buffers for each sub-object
                foreach (var subObject in shape.SubObjects)
                {
                    // Create vertex buffer
                    var vertexBuffer = new VertexBuffer(device, VertexPositionNormalTexture.VertexDeclaration, subObject.Vertices.Length, BufferUsage.WriteOnly);
                    vertexBuffer.SetData(subObject.Vertices);

                    // Create per-primitive index buffers (32-bit where needed)
                    subObject.SetGpuBuffers(vertexBuffer, device);
                }
            }

            public void SetFreightCpuShape(PreviewCpuShape shape, GraphicsDevice device)
            {
                FreightCpuShape = shape;
                // Create GPU buffers for each sub-object (freight overlay)
                foreach (var subObject in shape.SubObjects)
                {
                    // Create vertex buffer
                    var vertexBuffer = new VertexBuffer(device, VertexPositionNormalTexture.VertexDeclaration, subObject.Vertices.Length, BufferUsage.WriteOnly);
                    vertexBuffer.SetData(subObject.Vertices);

                    // Create per-primitive index buffers (32-bit where needed)
                    subObject.SetGpuBuffers(vertexBuffer, device);
                }
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;

                if (CpuShape != null)
                {
                    foreach (var subObject in CpuShape.SubObjects)
                    {
                        subObject.DisposeGpuBuffers();
                    }
                }
                
                if (FreightCpuShape != null)
                {
                    foreach (var subObject in FreightCpuShape.SubObjects)
                    {
                        subObject.DisposeGpuBuffers();
                    }
                }
                // CpuShape has no GPU resources
            }
        }
    }
}