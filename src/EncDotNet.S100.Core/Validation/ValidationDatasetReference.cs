namespace EncDotNet.S100.Validation;

/// <summary>
/// Another dataset a finding is about, besides the one its
/// <see cref="ValidationFinding.DatasetId"/> names.
/// </summary>
/// <param name="DatasetId">The dataset's identifier, in the same form as <see cref="ValidationFinding.DatasetId"/>.</param>
/// <param name="FeatureId">
/// The feature or other object in that dataset the finding is about, or
/// <see langword="null"/> for the dataset as a whole.
/// </param>
public sealed record ValidationDatasetReference(string DatasetId, string? FeatureId = null);
