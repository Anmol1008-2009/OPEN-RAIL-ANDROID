using System;

namespace Orts.Android.ConsistPreview;

/// <summary>
/// Minimal platform-independent three-dimensional point used by the preview
/// camera. The graphics adapter can map this to its own vector type.
/// </summary>
public readonly struct PreviewCameraPoint
{
    public PreviewCameraPoint(float x, float y, float z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    public float X { get; }

    public float Y { get; }

    public float Z { get; }

    public static PreviewCameraPoint Zero => default;

    public static PreviewCameraPoint Lerp(
        PreviewCameraPoint from,
        PreviewCameraPoint to,
        float amount) => new(
            from.X + (to.X - from.X) * amount,
            from.Y + (to.Y - from.Y) * amount,
            from.Z + (to.Z - from.Z) * amount);

    public override string ToString() => $"({X:0.###}, {Y:0.###}, {Z:0.###})";
}

/// <summary>
/// Platform-independent orbit camera for the consist preview.
/// </summary>
/// <remarks>
/// Azimuth is not limited to a hemisphere: callers can orbit through a full
/// 360 degrees and beyond. Pitch and distance are clamped to the preview's
/// supported ranges. Transitions use elapsed time, never frame counts.
/// </remarks>
public sealed class PreviewCamera
{
    public const float MinPitchDegrees = 5f;
    public const float MaxPitchDegrees = 75f;
    public const float MinDistanceMeters = 4f;
    public const float MaxDistanceMeters = 80f;
    public const float DefaultPitchDegrees = 18f;
    public const float DefaultAzimuthDegrees = 40f;
    public const float DefaultDistanceMeters = 22f;
    public const float TransitionDurationSeconds = 0.35f;

    private float _currentAzimuthDegrees;
    private float _desiredAzimuthDegrees;
    private float _currentPitchDegrees = DefaultPitchDegrees;
    private float _desiredPitchDegrees = DefaultPitchDegrees;
    private float _currentDistanceMeters = DefaultDistanceMeters;
    private float _desiredDistanceMeters = DefaultDistanceMeters;
    private PreviewCameraPoint _currentTarget = PreviewCameraPoint.Zero;
    private PreviewCameraPoint _desiredTarget = PreviewCameraPoint.Zero;

    private bool _transitionActive;
    private float _transitionElapsedSeconds;

    /// <summary>Current azimuth, normalized to [0, 360).</summary>
    public float AzimuthDegrees => NormalizeDegrees(_currentAzimuthDegrees);

    /// <summary>Current pitch in degrees, always in [5, 75].</summary>
    public float PitchDegrees => _currentPitchDegrees;

    /// <summary>Current camera-to-target distance in metres, always in [4, 80].</summary>
    public float DistanceMeters => _currentDistanceMeters;

    public PreviewCameraPoint Target => _currentTarget;

    /// <summary>Desired values, useful for tests and diagnostics.</summary>
    public float DesiredAzimuthDegrees => NormalizeDegrees(_desiredAzimuthDegrees);

    public float DesiredPitchDegrees => _desiredPitchDegrees;

    public float DesiredDistanceMeters => _desiredDistanceMeters;

    public PreviewCameraPoint DesiredTarget => _desiredTarget;

    public bool IsTransitioning => _transitionActive;

    /// <summary>
    /// Immediately applies a user orbit. Azimuth is unrestricted; pitch is
    /// clamped. This is intended for drag input and cancels a running camera
    /// transition.
    /// </summary>
    public void Orbit(float deltaAzimuthDegrees, float deltaPitchDegrees)
    {
        CancelTransition();

        _currentAzimuthDegrees = NormalizeDegrees(_currentAzimuthDegrees + deltaAzimuthDegrees);
        _desiredAzimuthDegrees = _currentAzimuthDegrees;
        _currentPitchDegrees = ClampPitch(_currentPitchDegrees + deltaPitchDegrees);
        _desiredPitchDegrees = _currentPitchDegrees;
    }

    /// <summary>Immediately applies a zoom delta in metres.</summary>
    public void Zoom(float deltaDistanceMeters)
    {
        CancelTransition();

        _currentDistanceMeters = ClampDistance(_currentDistanceMeters + deltaDistanceMeters);
        _desiredDistanceMeters = _currentDistanceMeters;
    }

    /// <summary>Sets the distance in metres, clamped to the supported range.</summary>
    public void SetDistance(float distanceMeters, bool animate = false)
    {
        var distance = ClampDistance(distanceMeters);
        if (!animate)
        {
            CancelTransition();
            _currentDistanceMeters = distance;
            _desiredDistanceMeters = distance;
            return;
        }

        _desiredDistanceMeters = distance;
        StartTransition();
    }

    /// <summary>
    /// Moves the camera target, normally to the selected car's centre.
    /// </summary>
    public void SetTarget(PreviewCameraPoint target, bool animate = true)
    {
        if (!animate)
        {
            CancelTransition();
            _currentTarget = target;
            _desiredTarget = target;
            return;
        }

        _desiredTarget = target;
        StartTransition();
    }

    /// <summary>Rotates the view by 180 degrees over the transition duration.</summary>
    public void Opposite(bool animate = true)
    {
        if (!animate)
        {
            CancelTransition();
            _currentAzimuthDegrees = _currentAzimuthDegrees + 180f;
            _desiredAzimuthDegrees = _currentAzimuthDegrees;
            return;
        }

        _desiredAzimuthDegrees = _currentAzimuthDegrees + 180f;
        StartTransition();
    }

    /// <summary>Restores the default camera framing and target.</summary>
    public void Reset(bool animate = true)
    {
        if (!animate)
        {
            CancelTransition();
            _currentAzimuthDegrees = DefaultAzimuthDegrees;
            _currentPitchDegrees = DefaultPitchDegrees;
            _currentDistanceMeters = DefaultDistanceMeters;
            _currentTarget = PreviewCameraPoint.Zero;
            _desiredAzimuthDegrees = _currentAzimuthDegrees;
            _desiredPitchDegrees = _currentPitchDegrees;
            _desiredDistanceMeters = _currentDistanceMeters;
            _desiredTarget = _currentTarget;
            return;
        }

        _desiredAzimuthDegrees = DefaultAzimuthDegrees;
        _desiredPitchDegrees = DefaultPitchDegrees;
        _desiredDistanceMeters = DefaultDistanceMeters;
        _desiredTarget = PreviewCameraPoint.Zero;
        StartTransition();
    }

    /// <summary>
    /// Advances transitions by elapsed time. Non-finite or negative deltas are
    /// ignored; very large deltas are capped to avoid an animation jumping
    /// multiple times when the app resumes.
    /// </summary>
    public void Update(float deltaSeconds)
    {
        if (!_transitionActive)
        {
            return;
        }

        if (!float.IsFinite(deltaSeconds) || deltaSeconds <= 0f)
        {
            return;
        }

        _transitionElapsedSeconds = Math.Min(
            TransitionDurationSeconds,
            _transitionElapsedSeconds + Math.Min(deltaSeconds, 0.25f));

        var linear = Math.Clamp(
            _transitionElapsedSeconds / TransitionDurationSeconds,
            0f,
            1f);
        var eased = linear * linear * (3f - (2f * linear));

        _currentAzimuthDegrees = LerpAngleDegrees(
            _transitionStartAzimuthDegrees,
            _desiredAzimuthDegrees,
            eased);
        _currentPitchDegrees = _transitionStartPitchDegrees
            + ((_desiredPitchDegrees - _transitionStartPitchDegrees) * eased);
        _currentDistanceMeters = _transitionStartDistanceMeters
            + ((_desiredDistanceMeters - _transitionStartDistanceMeters) * eased);
        _currentTarget = PreviewCameraPoint.Lerp(
            _transitionStartTarget,
            _desiredTarget,
            eased);

        if (linear >= 1f)
        {
            _currentAzimuthDegrees = _desiredAzimuthDegrees;
            _currentPitchDegrees = _desiredPitchDegrees;
            _currentDistanceMeters = _desiredDistanceMeters;
            _currentTarget = _desiredTarget;
            _transitionActive = false;
        }
    }

    public static float ClampPitch(float pitchDegrees) => Math.Clamp(
        pitchDegrees,
        MinPitchDegrees,
        MaxPitchDegrees);

    public static float ClampDistance(float distanceMeters) => Math.Clamp(
        distanceMeters,
        MinDistanceMeters,
        MaxDistanceMeters);

    public static float NormalizeDegrees(float degrees)
    {
        if (!float.IsFinite(degrees))
        {
            return 0f;
        }

        var normalized = degrees % 360f;
        if (normalized < 0f)
        {
            normalized += 360f;
        }

        // Preserve negative zero as zero for deterministic diagnostics.
        return normalized == 0f ? 0f : normalized;
    }

    private float _transitionStartAzimuthDegrees;
    private float _transitionStartPitchDegrees;
    private float _transitionStartDistanceMeters;
    private PreviewCameraPoint _transitionStartTarget;

    private void StartTransition()
    {
        _transitionStartAzimuthDegrees = _currentAzimuthDegrees;
        _transitionStartPitchDegrees = _currentPitchDegrees;
        _transitionStartDistanceMeters = _currentDistanceMeters;
        _transitionStartTarget = _currentTarget;
        _transitionElapsedSeconds = 0f;
        _transitionActive = true;
    }

    private void CancelTransition()
    {
        _transitionActive = false;
        _transitionElapsedSeconds = 0f;

        // User input supersedes every pending transition, including target and
        // distance. Keeping desired state in sync prevents a later opposite
        // or reset animation from reviving an abandoned target.
        _desiredAzimuthDegrees = _currentAzimuthDegrees;
        _desiredPitchDegrees = _currentPitchDegrees;
        _desiredDistanceMeters = _currentDistanceMeters;
        _desiredTarget = _currentTarget;
    }

    private static float LerpAngleDegrees(float from, float to, float amount)
    {
        var delta = ShortestAngleDeltaDegrees(from, to);
        return from + (delta * amount);
    }

    private static float ShortestAngleDeltaDegrees(float from, float to)
    {
        var delta = (to - from) % 360f;
        if (delta > 180f)
        {
            delta -= 360f;
        }
        else if (delta < -180f)
        {
            delta += 360f;
        }

        return delta;
    }
}

/// <summary>
/// Smooth local orientation transition for one car.
/// </summary>
/// <remarks>
/// The authoritative <see cref="ConsistPreviewLayoutEntry.Flipped"/> state is
/// never toggled by this animation. Call <see cref="SetAuthoritative"/> when
/// the builder supplies new state; this prevents a double flip when a persisted
/// consist refresh replaces the visible cars.
/// </remarks>
public sealed class PreviewFlipAnimation
{
    public const float TransitionDurationSeconds = 0.25f;

    private float _startRotationDegrees;
    private float _desiredRotationDegrees;
    private float _currentRotationDegrees;
    private float _elapsedSeconds;
    private bool _transitionActive;

    public bool IsTransitioning => _transitionActive;

    /// <summary>Current visual rotation around the car's vertical axis.</summary>
    public float RotationDegrees => _currentRotationDegrees;

    public void SetAuthoritative(bool flipped, bool animate = true)
    {
        var desired = flipped ? 180f : 0f;

        // Already at the authoritative orientation: do not create an extra
        // half-turn, especially when a builder refresh repeats the same value.
        if (MathfApproximately(_desiredRotationDegrees, desired)
            && MathfApproximately(_currentRotationDegrees, desired))
        {
            _startRotationDegrees = desired;
            _desiredRotationDegrees = desired;
            _currentRotationDegrees = desired;
            _elapsedSeconds = 0f;
            _transitionActive = false;
            return;
        }

        if (!animate)
        {
            _startRotationDegrees = desired;
            _desiredRotationDegrees = desired;
            _currentRotationDegrees = desired;
            _elapsedSeconds = 0f;
            _transitionActive = false;
            return;
        }

        _startRotationDegrees = _currentRotationDegrees;
        _desiredRotationDegrees = desired;
        _elapsedSeconds = 0f;
        _transitionActive = true;
    }

    /// <summary>Updates the animation using elapsed time in seconds.</summary>
    public void Update(float deltaSeconds)
    {
        if (!_transitionActive)
        {
            return;
        }

        if (!float.IsFinite(deltaSeconds) || deltaSeconds <= 0f)
        {
            return;
        }

        _elapsedSeconds = Math.Min(
            TransitionDurationSeconds,
            _elapsedSeconds + Math.Min(deltaSeconds, 0.25f));

        var linear = Math.Clamp(
            _elapsedSeconds / TransitionDurationSeconds,
            0f,
            1f);
        var eased = linear * linear * (3f - (2f * linear));

        _currentRotationDegrees = _startRotationDegrees
            + ((_desiredRotationDegrees - _startRotationDegrees) * eased);

        if (linear >= 1f)
        {
            _currentRotationDegrees = _desiredRotationDegrees;
            _transitionActive = false;
        }
    }

    private static bool MathfApproximately(float left, float right) =>
        Math.Abs(left - right) <= 0.001f;
}
