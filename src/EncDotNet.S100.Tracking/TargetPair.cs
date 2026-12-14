namespace EncDotNet.S100.Tracking;

/// <summary>
/// An unordered pair of targets, as the key of an encounter between two
/// vessels. <c>new TargetPair(a, b)</c> and <c>new TargetPair(b, a)</c> are
/// the same pair: <see cref="First"/> is always the lower id (ordinal).
/// </summary>
public readonly record struct TargetPair
{
    /// <summary>Creates the pair of <paramref name="a"/> and <paramref name="b"/>, in either order.</summary>
    /// <param name="a">One target.</param>
    /// <param name="b">The other target; must differ from <paramref name="a"/>.</param>
    /// <exception cref="ArgumentException">The two ids are the same.</exception>
    public TargetPair(TargetId a, TargetId b)
    {
        var order = a.CompareTo(b);
        if (order == 0)
        {
            throw new ArgumentException("A pair needs two different targets.", nameof(b));
        }

        (First, Second) = order < 0 ? (a, b) : (b, a);
    }

    /// <summary>The target with the lower id.</summary>
    public TargetId First { get; }

    /// <summary>The target with the higher id.</summary>
    public TargetId Second { get; }

    /// <summary>Whether <paramref name="id"/> is one of the pair.</summary>
    /// <param name="id">The target.</param>
    public bool Contains(TargetId id) => First == id || Second == id;

    /// <summary>The other target of the pair.</summary>
    /// <param name="id">One of the pair.</param>
    /// <exception cref="ArgumentException"><paramref name="id"/> is not one of the pair.</exception>
    public TargetId Other(TargetId id) =>
        id == First ? Second
        : id == Second ? First
        : throw new ArgumentException($"'{id}' is not one of the pair.", nameof(id));

    /// <inheritdoc />
    public override string ToString() => $"{First} ↔ {Second}";
}
