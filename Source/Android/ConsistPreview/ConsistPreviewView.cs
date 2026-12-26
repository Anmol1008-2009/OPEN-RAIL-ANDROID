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
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using global::Android.App;
using global::Android.Content;
using global::Android.OS;
using global::Android.Views;
using Microsoft.Xna.Framework;

namespace Orts.Android.ConsistPreview;

/// <summary>
/// Android <see cref="FrameLayout"/> that hosts the TSRE5-style consist preview.
/// </summary>
/// <remarks>
/// <para>
/// The constructor creates no GL resources. Call <see cref="Attach"/> when the
/// builder tab becomes visible, and <see cref="Detach"/> when it is hidden or the
/// activity pauses. Before launching the route activity, always await
/// <see cref="DisposeBeforeRouteAsync"/> so the render loop, GPU resources and
/// MonoGame static state are fully released.
/// </para>
/// <para>
/// <see cref="SetCars"/> may be called before or after <see cref="Attach"/>; the
/// consist is retained and applied when the runtime starts. Selection is always
/// resolved by the stable builder-supplied <see cref="ConsistPreviewCar.Id"/>,
/// never by list index.
/// </para>
/// <para>
/// The preview never calls <c>Game.Exit()</c>, which would move the host activity
/// to the background. All teardown is local to the preview game instance.
/// </para>
/// </remarks>
public sealed class ConsistPreviewView : FrameLayout
{
    // ---------------------------------------------------------------------------
    // Narrow MonoGame 3.8.6 reflection adapter
    //
    // AndroidGameActivity.Game is an internal property with a private getter and
    // an internal setter. Game.Activity is a static property with an internal
    // setter. The preview must capture and restore both so that creating and
    // disposing a preview game never corrupts the host activity's own game.
    // If trimming removes these members, preview is gracefully disabled instead
    // of crashing with TypeInitializationException.
    // ---------------------------------------------------------------------------

    private static readonly PropertyInfo? ActivityGameProperty;
    private static readonly PropertyInfo? StaticActivityProperty;
    private static readonly bool _previewDisabled;

    static ConsistPreviewView()
    {
        try
        {
            ActivityGameProperty = typeof(AndroidGameActivity).GetProperty("Game",
                BindingFlags.Instance | BindingFlags.NonPublic);
            StaticActivityProperty = typeof(Game).GetProperty("Activity",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            _previewDisabled = ActivityGameProperty == null || StaticActivityProperty == null;
            if (_previewDisabled)
                global::Android.Util.Log.Warn("ConsistPreview",
                    "MonoGame 3.8.6 Game/AndroidGameActivity members not found; preview disabled.");
        }
        catch (Exception ex)
        {
            ActivityGameProperty = null;
            StaticActivityProperty = null;
            _previewDisabled = true;
            global::Android.Util.Log.Warn("ConsistPreview",
                $"Failed to resolve MonoGame reflection members: {ex}");
        }
    }

    // ---------------------------------------------------------------------------
    // State
    // ---------------------------------------------------------------------------

    private readonly object _sync = new();

    private PreviewGame? _game;
    private MonoGameAndroidGameView? _gameView;

    // Captured MonoGame state (per attach).
    private Game? _capturedActivityGame;
    private AndroidGameActivity? _capturedStaticActivity;

    // Latest consist (may be set before Attach).
    private IReadOnlyList<ConsistPreviewCar> _cars = Array.Empty<ConsistPreviewCar>();
    private ConsistPreviewCar? _singleCar;
    private bool _singleCarMode;
    private string? _selectedCarId;

    // Teardown tracking.
    private Task? _teardownTask;
    private bool _stopping;
    private bool _pendingAttach;
    private CancellationTokenSource? _applyCarsCts;

    // Gesture state.
    private bool _gestureActive;
    private bool _isPinch;
    private float _lastTouchX;
    private float _lastTouchY;
    private float _lastPinchDistance;
    private float _downX;
    private float _downY;
    private long _downTimeMs;
    private const float TapSlopPixels = 20f;
    private const long TapMaxDurationMs = 400;

    // ---------------------------------------------------------------------------
    // Constructor
    // ---------------------------------------------------------------------------

    public ConsistPreviewView(Context context) : base(context)
    {
        // Deliberately no GL or game objects created here.
    }

    // ---------------------------------------------------------------------------
    // Events
    // ---------------------------------------------------------------------------

    /// <summary>Raised when the user taps a car in the 3D preview.</summary>
    public event Action<string>? CarTapped;

    /// <summary>Raised when the preview status or loaded vehicle info updates.</summary>
    public event Action<string>? StatusChanged;

    /// <summary>
    /// Raised when the user presses Flip. The builder handler is authoritative
    /// for persisting the flip flag and must call <see cref="SetCars"/> again
    /// with the updated orientation.
    /// </summary>
    public event Action<string>? CarFlipRequested;

    // ---------------------------------------------------------------------------
    // Properties
    // ---------------------------------------------------------------------------

    /// <summary>Stable ID of the currently selected car, or null.</summary>
    public string? SelectedCarId
    {
        get { lock (_sync) return _selectedCarId; }
    }

    // ---------------------------------------------------------------------------
    // Public API
    // ---------------------------------------------------------------------------

    /// <summary>
    /// Replaces the displayed consist. May be called before or after <see cref="Attach"/>.
    /// </summary>
    public void SetCars(IReadOnlyList<ConsistPreviewCar> cars)
    {
        ArgumentNullException.ThrowIfNull(cars);

        lock (_sync)
        {
            _singleCarMode = false;
            _singleCar = null;
            _cars = cars;

            // Clear selection if the selected car was removed.
            if (_selectedCarId != null)
            {
                var found = false;
                foreach (var car in cars)
                {
                    if (string.Equals(car.Id, _selectedCarId, StringComparison.Ordinal))
                    {
                        found = true;
                        break;
                    }
                }
                if (!found) _selectedCarId = null;
            }

            ApplyCarsLocked();
        }
    }

    /// <summary>
    /// Displays a single rolling stock item centered on the studio turntable track.
    /// May be called before or after <see cref="Attach"/>.
    /// </summary>
    public void SetSingleCar(ConsistPreviewCar? car)
    {
        lock (_sync)
        {
            _singleCarMode = true;
            _singleCar = car;
            _selectedCarId = car?.Id;
            _applyCarsCts?.Cancel();
            _applyCarsCts = null;

            if (_game != null)
            {
                _game.SetSingleVehicle(car);
            }
            else if (car == null)
            {
                StatusChanged?.Invoke("Select a loco or coach");
            }
        }
    }

    /// <summary>
    /// Selects a car by its stable ID. When <paramref name="target"/> is true the
    /// camera animates toward the selected car.
    /// </summary>
    public void Select(string id, bool target = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        lock (_sync)
        {
            _selectedCarId = id;
            _game?.Select(id, target);
        }
    }

    /// <summary>
    /// Requests a 180° flip of the selected car with a smooth animation.
    /// Raises <see cref="CarFlipRequested"/> so the builder can persist the change.
    /// </summary>
    public void Flip()
    {
        string? id;
        lock (_sync)
        {
            id = _selectedCarId;
            if (id == null) return;
            _game?.FlipSelected();
        }

        CarFlipRequested?.Invoke(id);
    }

    /// <summary>Animates the camera back to its default position.</summary>
    public void Reset()
    {
        lock (_sync)
        {
            _game?.ResetCamera();
        }
    }

    /// <summary>Animates the camera 180° around the current target.</summary>
    public void Opposite()
    {
        lock (_sync)
        {
            _game?.OppositeCamera();
        }
    }

    // ---------------------------------------------------------------------------
    // Lifecycle
    // ---------------------------------------------------------------------------

    /// <summary>
    /// Creates the preview MonoGame context and starts rendering.
    /// Must be called on the Android UI thread.
    /// </summary>
    public void Attach()
    {
        lock (_sync)
        {
            if (_game != null) return; // already attached
            if (_teardownTask != null && !_teardownTask.IsCompleted)
            {
                // Teardown still in flight; queue reattach instead of crashing.
                _pendingAttach = true;
                return;
            }
            _stopping = false;
            _teardownTask = null;

            if (Context is not AndroidGameActivity activity)
                throw new InvalidOperationException(
                    "ConsistPreviewView requires the host Context to be an AndroidGameActivity.");

            // Capture the host activity's current MonoGame state so we can restore it.
            _capturedActivityGame = ActivityGameProperty.GetValue(activity) as Game;
            _capturedStaticActivity = StaticActivityProperty.GetValue(null) as AndroidGameActivity;

            // Ensure Game.Activity points to the host activity before creating the game.
            StaticActivityProperty.SetValue(null, activity);

            var game = new PreviewGame(Context);
            var gameView = game.GameView;
            if (gameView == null)
            {
                // Fallback: retrieve the GameView from the game's service container.
                gameView = game.Services.GetService(typeof(View)) as View;
            }
            if (gameView == null)
                throw new InvalidOperationException("PreviewGame did not create a GameView.");

            _game = game;
            _gameView = gameView as MonoGameAndroidGameView;

            // Add the game view to this FrameLayout.
            AddView(gameView, new LayoutParams(
                ViewGroup.LayoutParams.MatchParent,
                ViewGroup.LayoutParams.MatchParent));

            // Install our gesture listener (replaces MonoGame's own touch listener).
            gameView.SetOnTouchListener(new PreviewTouchListener(this));

            // Run the game. AndroidGamePlatform.BeforeRun() returns false, so
            // Game.Run() returns early without calling StartRunLoop(). We must
            // call Resume() ourselves after Run().
            game.StatusChanged = msg => StatusChanged?.Invoke(msg);
            game.Run();
            try { _gameView?.Resume(); } catch { }

            // Apply any car/consist that was set before Attach.
            if (_singleCarMode)
            {
                game.SetSingleVehicle(_singleCar);
            }
            else
            {
                ApplyCarsLocked();
                if (_selectedCarId != null)
                    game.Select(_selectedCarId, target: false);
            }
        }
    }

    /// <summary>
    /// Stops the render loop and releases GL resources asynchronously.
    /// Safe to call from OnPause/OnDestroy. Never blocks the UI thread.
    /// </summary>
    public void Detach()
    {
        Task? teardown;
        lock (_sync)
        {
            if (_stopping) return;
            _stopping = true;

            teardown = BeginTeardownLocked();
        }

        // Fire-and-forget; callers that need completion use DisposeBeforeRouteAsync.
        if (teardown != null)
            _ = teardown;
    }

    /// <summary>
    /// Awaits full teardown of the preview runtime. Must be awaited before launching
    /// the route activity. Safe and idempotent: returns an already-completed task
    /// when the view was never attached or is already fully disposed.
    /// </summary>
    public Task DisposeBeforeRouteAsync()
    {
        Task? teardown;
        lock (_sync)
        {
            _stopping = true;
            teardown = BeginTeardownLocked();
        }

        return teardown ?? Task.CompletedTask;
    }

    // ---------------------------------------------------------------------------
    // Internals
    // ---------------------------------------------------------------------------

    /// <summary>
    /// Starts (or returns the in-flight) teardown. Must be called under <see cref="_sync"/>.
    /// </summary>
    private Task? BeginTeardownLocked()
    {
        if (_teardownTask != null) return _teardownTask;

        // Cancel any in-flight ApplyCarsLocked metadata work.
        _applyCarsCts?.Cancel();

        var game = _game;
        var gameView = _gameView;

        if (game == null)
        {
            // Never attached or already fully torn down.
            RestoreCapturedStateLocked();
            return null;
        }

        // Mark the game as stopping so no further uploads are queued.
        game.StopRendering();

        // Remove the game view from the hierarchy immediately.
        if (gameView != null)
            RemoveView(gameView);

        _teardownTask = TeardownAsync(game, gameView);
        return _teardownTask;
    }

    private async Task TeardownAsync(PreviewGame game, MonoGameAndroidGameView? gameView)
    {
        try
        {
            // DisposeAsync handles: stop render loop → dispose GPU buffers/textures
            // on the render thread → await render task → dispose texture cache →
            // dispose Game → dispose AndroidGameWindow (which disposes GameView).
            await game.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Error("ConsistPreview", $"Teardown error: {ex}");
        }
        finally
        {
            lock (_sync)
            {
                RestoreCapturedStateLocked();
                _game = null;
                _gameView = null;
                if (_pendingAttach)
                {
                    _pendingAttach = false;
                    _teardownTask = null;
                    // Reattach now that teardown has completed.
                    var activity = Context as AndroidGameActivity;
                    if (activity != null)
                    {
                        _capturedActivityGame = ActivityGameProperty?.GetValue(activity) as Game;
                        _capturedStaticActivity = StaticActivityProperty?.GetValue(null) as AndroidGameActivity;
                        StaticActivityProperty?.SetValue(null, activity);
                        var newGame = new PreviewGame(Context);
                        var newGameView = newGame.GameView;
                        if (newGameView == null)
                            newGameView = newGame.Services.GetService(typeof(View)) as View;
                        if (newGameView != null)
                        {
                            _game = newGame;
                            _gameView = newGameView as MonoGameAndroidGameView;
                            AddView(newGameView, new LayoutParams(
                                ViewGroup.LayoutParams.MatchParent,
                                ViewGroup.LayoutParams.MatchParent));
                            newGameView.SetOnTouchListener(new PreviewTouchListener(this));
                            newGame.StatusChanged = msg => StatusChanged?.Invoke(msg);
                            newGame.Run();
                            try { _gameView?.Resume(); } catch { }
                            if (_singleCarMode)
                                newGame.SetSingleVehicle(_singleCar);
                            else
                                ApplyCarsLocked();
                        }
                    }
                }
            }
        }
    }

    /// <summary>Restores captured MonoGame static/activity state. Must be called under <see cref="_sync"/>.</summary>
    private void RestoreCapturedStateLocked()
    {
        if (Context is AndroidGameActivity activity && _capturedActivityGame != null)
        {
            try { ActivityGameProperty.SetValue(activity, _capturedActivityGame); }
            catch { /* best effort */ }
        }

        if (_capturedStaticActivity != null)
        {
            try { StaticActivityProperty.SetValue(null, _capturedStaticActivity); }
            catch { /* best effort */ }
        }

        _capturedActivityGame = null;
        _capturedStaticActivity = null;
    }

    /// <summary>Pushes the current consist into the game. Must be called under <see cref="_sync"/>.</summary>
    private async void ApplyCarsLocked()
    {
        var game = _game;
        if (game == null || _cars.Count == 0)
        {
            if (game != null && _cars.Count == 0)
            {
                // Empty consist: clear instances
                game.SetConsist(Array.Empty<ConsistPreviewCar>(), ConsistPreviewLayout.Create(Array.Empty<ConsistPreviewLayoutCar>()));
            }
            return;
        }

        // Cancel any in-flight metadata refresh so only the latest call wins.
        _applyCarsCts?.Cancel();
        _applyCarsCts = new CancellationTokenSource();
        var cts = _applyCarsCts;

        // Snapshot cars under lock so background work never races against SetCars.
        var carsSnapshot = new List<ConsistPreviewCar>();
        lock (_sync)
        {
            carsSnapshot.AddRange(_cars);
        }

        // Build initial layout with default lengths; update with real metadata on background thread
        var layoutCars = new ConsistPreviewLayoutCar[carsSnapshot.Count];
        for (var i = 0; i < carsSnapshot.Count; i++)
        {
            var car = carsSnapshot[i];
            layoutCars[i] = new ConsistPreviewLayoutCar(car.Id, ConsistPreviewLayout.DefaultCarLengthMeters, car.Flipped);
        }

        var layout = ConsistPreviewLayout.Create(layoutCars);
        game.SetConsist(carsSnapshot, layout);

        // Background: read metadata and update layout with real lengths
        _ = Task.Run(async () =>
        {
            var carMetadata = new Dictionary<string, MstsPreviewMetadata>();
            var shapePaths = new Dictionary<string, string>();

            foreach (var car in carsSnapshot)
            {
                if (cts.Token.IsCancellationRequested)
                    return;

                var metadata = MstsPreviewMetadataReader.Read(car.WagonFilePath);
                carMetadata[car.Id] = metadata;
                if (metadata.ParsedSuccessfully && !string.IsNullOrEmpty(metadata.SelectedShapePath))
                {
                    shapePaths[car.Id] = metadata.SelectedShapePath;
                }
            }

            if (cts.Token.IsCancellationRequested)
                return;

            // Build new layout with actual lengths from metadata
            var updatedLayoutCars = new ConsistPreviewLayoutCar[carsSnapshot.Count];
            for (var i = 0; i < carsSnapshot.Count; i++)
            {
                if (cts.Token.IsCancellationRequested)
                    return;

                var car = carsSnapshot[i];
                if (carMetadata.TryGetValue(car.Id, out var metadata) && metadata.HasValidSize)
                {
                    updatedLayoutCars[i] = new ConsistPreviewLayoutCar(car.Id, metadata.LengthM, car.Flipped);
                }
                else
                {
                    updatedLayoutCars[i] = new ConsistPreviewLayoutCar(car.Id, ConsistPreviewLayout.DefaultCarLengthMeters, car.Flipped);
                }
            }

            var updatedLayout = ConsistPreviewLayout.Create(updatedLayoutCars);

            // Apply updated layout on UI thread
            var mainLooper = Looper.MainLooper;
            if (mainLooper != null)
            {
                new Handler(mainLooper).Post(() =>
                {
                    if (cts.Token.IsCancellationRequested)
                        return;

                    lock (_sync)
                    {
                        if (_game != null && !_stopping)
                        {
                            _game.UpdateLayout(updatedLayout);
                        }
                    }
                });
            }
        });
    }

    // ---------------------------------------------------------------------------
    // Touch handling
    // ---------------------------------------------------------------------------

    private bool HandleTouch(MotionEvent e)
    {
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                _gestureActive = true;
                _isPinch = false;
                _lastTouchX = e.GetX();
                _lastTouchY = e.GetY();
                _downX = _lastTouchX;
                _downY = _lastTouchY;
                _downTimeMs = e.EventTime;
                return true;

            case MotionEventActions.PointerDown:
                if (e.PointerCount >= 2)
                {
                    _isPinch = true;
                    _lastPinchDistance = GetPinchDistance(e);
                }
                return true;

            case MotionEventActions.Move:
                if (!_gestureActive) return true;

                if (_isPinch && e.PointerCount >= 2)
                {
                    var dist = GetPinchDistance(e);
                    var delta = _lastPinchDistance - dist;
                    _lastPinchDistance = dist;

                    PreviewGame? game;
                    lock (_sync) game = _game;
                    game?.Zoom(delta * 0.05f);
                }
                else if (e.PointerCount == 1)
                {
                    var x = e.GetX();
                    var y = e.GetY();
                    var dx = x - _lastTouchX;
                    var dy = y - _lastTouchY;
                    _lastTouchX = x;
                    _lastTouchY = y;

                    PreviewGame? game;
                    lock (_sync) game = _game;
                    game?.Orbit(dx * 0.5f, dy * 0.3f);
                }
                return true;

            case MotionEventActions.Up:
                if (!_gestureActive) return true;
                _gestureActive = false;

                // Detect tap (short duration, low movement, single pointer).
                var duration = e.EventTime - _downTimeMs;
                var moveDist = Math.Abs(e.GetX() - _downX) + Math.Abs(e.GetY() - _downY);
                if (duration <= TapMaxDurationMs && moveDist <= TapSlopPixels && !_isPinch)
                {
                    HandleTap(e.GetX(), e.GetY());
                }

                _isPinch = false;
                return true;

            case MotionEventActions.Cancel:
                _gestureActive = false;
                _isPinch = false;
                return true;

            default:
                return true;
        }
    }

    private void HandleTap(float x, float y)
    {
        PreviewGame? game;
        lock (_sync) game = _game;
        if (game == null) return;

        game.RequestPick(x, y, pickedId =>
        {
            if (pickedId != null)
            {
                lock (_sync)
                {
                    _selectedCarId = pickedId;
                    _game?.Select(pickedId, target: true);
                }
                CarTapped?.Invoke(pickedId);
            }
        });
    }

    private static float GetPinchDistance(MotionEvent e)
    {
        if (e.PointerCount < 2) return 0f;
        var dx = e.GetX(0) - e.GetX(1);
        var dy = e.GetY(0) - e.GetY(1);
        return MathF.Sqrt(dx * dx + dy * dy);
    }

    // ---------------------------------------------------------------------------
    // Touch listener
    // ---------------------------------------------------------------------------

    private sealed class PreviewTouchListener : Java.Lang.Object, IOnTouchListener
    {
        private readonly ConsistPreviewView _view;

        internal PreviewTouchListener(ConsistPreviewView view) => _view = view;

        public bool OnTouch(global::Android.Views.View? v, MotionEvent? e)
        {
            if (e == null) return false;
            return _view.HandleTouch(e);
        }
    }
}
