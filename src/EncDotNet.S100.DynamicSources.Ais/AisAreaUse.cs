namespace EncDotNet.S100.DynamicSources.Ais;

/// <summary>What an <see cref="AisProviderEntry"/> does with <see cref="AggregatedAisFeatureSource.UpdateArea"/>.</summary>
public enum AisAreaUse
{
    /// <summary>It's asked only for the area, or for everything while there's no area.</summary>
    Filter,

    /// <summary>It's always asked for everything, such as a receiver, which only hears its surroundings.</summary>
    Ignore,

    /// <summary>
    /// It isn't connected until there's an area, such as a worldwide feed.
    /// Once connected it keeps the last area it was given.
    /// </summary>
    Required,
}
