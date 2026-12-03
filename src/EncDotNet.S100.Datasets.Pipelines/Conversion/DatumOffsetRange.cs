namespace EncDotNet.S100.Datasets.Pipelines.Conversion;

/// <summary>
/// The smallest and largest datum offset applied by a conversion, in metres
/// (<see cref="S104ConversionResult.DatumOffsets"/>).
/// </summary>
/// <param name="Minimum">The smallest offset, in metres.</param>
/// <param name="Maximum">The largest offset, in metres.</param>
public readonly record struct DatumOffsetRange(double Minimum, double Maximum);
