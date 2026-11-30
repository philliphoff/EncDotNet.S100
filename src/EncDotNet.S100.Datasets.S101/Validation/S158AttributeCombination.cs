namespace EncDotNet.S100.Datasets.S101.Validation;

/// <summary>
/// One row of an S-158:101 linked table of logical attribute combinations
/// for a sounding feature: <c>101_1236</c> (UnderwaterAwashRock),
/// <c>101_1247</c> (Wreck), <c>101_1261</c> (Obstruction) or
/// <c>101_1272</c> (MarineFarmCulture). A feature passes the check when
/// its attributes match at least one row; attributes a table has no column
/// for are <see cref="S158ValueCondition.Optional"/>.
/// </summary>
internal sealed class S158AttributeCombination
{
    /// <summary>The <c>valueOfSounding</c> cell.</summary>
    public S158SoundingCondition ValueOfSounding { get; init; } = S158SoundingCondition.Any;

    /// <summary>The <c>waterLevelEffect</c> cell.</summary>
    public S158ValueCondition WaterLevelEffect { get; init; } = S158ValueCondition.Optional;

    /// <summary>The <c>qualityOfVerticalMeasurement</c> cell.</summary>
    public S158ValueCondition QualityOfVerticalMeasurement { get; init; } = S158ValueCondition.Optional;

    /// <summary>The <c>techniqueOfVerticalMeasurement</c> cell.</summary>
    public S158ValueCondition TechniqueOfVerticalMeasurement { get; init; } = S158ValueCondition.Optional;

    /// <summary>The <c>categoryOfWreck</c> cell (<c>101_1247</c> only).</summary>
    public S158ValueCondition CategoryOfWreck { get; init; } = S158ValueCondition.Optional;

    /// <summary>The <c>height</c> cell (<c>101_1247</c> and <c>101_1261</c>); only presence is tested.</summary>
    public S158ValueCondition Height { get; init; } = S158ValueCondition.Optional;
}
