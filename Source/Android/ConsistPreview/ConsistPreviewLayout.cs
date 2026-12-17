using System;
using System.Collections.Generic;

namespace Orts.Android.ConsistPreview;

/// <summary>
/// Describes one rolling-stock item for the preview layout.
/// </summary>
/// <remarks>
/// This type deliberately contains no Android or MonoGame dependencies so layout
/// behaviour can be tested independently of the graphics runtime.
/// </remarks>
public sealed class ConsistPreviewLayoutCar
{
    public ConsistPreviewLayoutCar(string id, float lengthMeters, bool flipped = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        Id = id;
        LengthMeters = float.IsFinite(lengthMeters) && lengthMeters > 0f
            ? lengthMeters
            : ConsistPreviewLayout.DefaultCarLengthMeters;
        Flipped = flipped;
    }

    /// <summary>Stable builder-supplied identifier.</summary>
    public string Id { get; }

    /// <summary>Physical car length in metres. Invalid values become 20 m.</summary>
    public float LengthMeters { get; }

    /// <summary>Authoritative orientation for this car.</summary>
    public bool Flipped { get; }
}

/// <summary>
/// One car placed in the sequential preview layout.
/// </summary>
public sealed class ConsistPreviewLayoutEntry
{
    internal ConsistPreviewLayoutEntry(
        string id,
        float lengthMeters,
        float minZMeters,
        float maxZMeters,
        bool flipped)
    {
        Id = id;
        LengthMeters = lengthMeters;
        MinZMeters = minZMeters;
        MaxZMeters = maxZMeters;
        Flipped = flipped;
    }

    public string Id { get; }

    public float LengthMeters { get; }

    /// <summary>Centre of this car on the preview's Z axis.</summary>
    public float CenterZMeters => (MinZMeters + MaxZMeters) * 0.5f;

    public float MinZMeters { get; }

    public float MaxZMeters { get; }

    /// <summary>
    /// Orientation belonging to this stable ID. This is independent of the
    /// car's index in the consist and is replaced, rather than toggled, when a
    /// new authoritative layout is built.
    /// </summary>
    public bool Flipped { get; internal set; }
}

/// <summary>
/// Pure, deterministic consist layout along the Z axis.
/// </summary>
public sealed class ConsistPreviewLayout
{
    public const float DefaultCarLengthMeters = 20f;
    public const float DefaultCouplingGapMeters = 0.5f;

    private readonly Dictionary<string, ConsistPreviewLayoutEntry> _byId;

    private ConsistPreviewLayout(
        IReadOnlyList<ConsistPreviewLayoutEntry> cars,
        float couplingGapMeters,
        float totalLengthMeters)
    {
        Cars = cars;
        CouplingGapMeters = couplingGapMeters;
        TotalLengthMeters = totalLengthMeters;

        _byId = new Dictionary<string, ConsistPreviewLayoutEntry>(cars.Count, StringComparer.Ordinal);
        foreach (var car in cars)
        {
            _byId.Add(car.Id, car);
        }
    }

    /// <summary>Cars in the exact order supplied by the caller.</summary>
    public IReadOnlyList<ConsistPreviewLayoutEntry> Cars { get; }

    public float CouplingGapMeters { get; }

    /// <summary>Total occupied length, including gaps between adjacent cars.</summary>
    public float TotalLengthMeters { get; }

    public int Count => Cars.Count;

    public bool TryGetCar(string id, out ConsistPreviewLayoutEntry? car)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            car = null;
            return false;
        }

        return _byId.TryGetValue(id, out car);
    }

    public int IndexOf(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return -1;
        }

        for (var index = 0; index < Cars.Count; index++)
        {
            if (string.Equals(Cars[index].Id, id, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return -1;
    }

    /// <summary>
    /// Builds a centred layout. The first car starts at the negative end of the
    /// occupied range and each following car is placed after the previous car.
    /// </summary>
    public static ConsistPreviewLayout Create(
        IReadOnlyList<ConsistPreviewLayoutCar> cars,
        float couplingGapMeters = DefaultCouplingGapMeters)
    {
        ArgumentNullException.ThrowIfNull(cars);

        var gap = float.IsFinite(couplingGapMeters) && couplingGapMeters >= 0f
            ? couplingGapMeters
            : DefaultCouplingGapMeters;

        var totalLength = 0f;
        for (var index = 0; index < cars.Count; index++)
        {
            ArgumentNullException.ThrowIfNull(cars[index], nameof(cars));
            totalLength += cars[index].LengthMeters;
            if (index > 0)
            {
                totalLength += gap;
            }
        }

        var entries = new ConsistPreviewLayoutEntry[cars.Count];
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var cursor = -totalLength * 0.5f;

        for (var index = 0; index < cars.Count; index++)
        {
            var source = cars[index];
            if (!seenIds.Add(source.Id))
            {
                throw new ArgumentException(
                    $"Duplicate consist-preview car ID '{source.Id}'.",
                    nameof(cars));
            }

            var minZ = cursor;
            var maxZ = minZ + source.LengthMeters;
            entries[index] = new ConsistPreviewLayoutEntry(
                source.Id,
                source.LengthMeters,
                minZ,
                maxZ,
                source.Flipped);
            cursor = maxZ + gap;
        }

        return new ConsistPreviewLayout(entries, gap, totalLength);
    }
}
