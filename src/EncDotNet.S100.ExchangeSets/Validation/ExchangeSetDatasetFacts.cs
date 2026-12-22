namespace EncDotNet.S100.ExchangeSets.Validation;

/// <summary>
/// What a dataset file says about itself, for the S-158:100 checks that
/// compare the exchange catalogue with the dataset
/// (<see cref="S158Part100ExchangeSetRules"/>). A value the dataset doesn't
/// carry, or that another rule pack compares, is <see langword="null"/> and
/// isn't checked.
/// </summary>
/// <remarks>
/// This library doesn't read datasets. <c>ExchangeSetDatasetFactsReader</c> in
/// <c>EncDotNet.S100.Datasets.Pipelines</c> fills these in from ISO 8211, GML
/// and HDF5 datasets (S-100 Parts 10a, 10b and 10c).
/// </remarks>
public sealed record ExchangeSetDatasetFacts
{
    /// <summary>The product, such as <c>S-102</c>.</summary>
    public string? ProductIdentifier { get; init; }

    /// <summary>The product specification edition, such as <c>3.0.0</c>.</summary>
    public string? ProductEdition { get; init; }

    /// <summary>The file name the dataset gives itself.</summary>
    public string? FileName { get; init; }

    /// <summary>The dataset's edition number.</summary>
    public int? EditionNumber { get; init; }

    /// <summary>The dataset's update number.</summary>
    public int? UpdateNumber { get; init; }

    /// <summary>The issue date.</summary>
    public DateOnly? IssueDate { get; init; }

    /// <summary>The issue time, in UTC.</summary>
    public TimeOnly? IssueTime { get; init; }

    /// <summary>The limits, in degrees.</summary>
    public BoundingBox? BoundingBox { get; init; }

    /// <summary>The earliest date and time in the dataset.</summary>
    public DateTimeOffset? TemporalBegin { get; init; }

    /// <summary>The latest date and time in the dataset.</summary>
    public DateTimeOffset? TemporalEnd { get; init; }

    /// <summary>The smallest grid spacing along any axis, in metres.</summary>
    public double? MinimumGridSpacing { get; init; }

    /// <summary>The largest grid spacing along any axis, in metres.</summary>
    public double? MaximumGridSpacing { get; init; }

    /// <summary>The names of the files the dataset's attributes refer to.</summary>
    public IReadOnlyList<string> FileReferences { get; init; } = [];
}
