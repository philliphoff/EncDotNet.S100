/// <summary>Which services the sample offers, from its command line.</summary>
/// <param name="EnableAis">Whether it's an AIS provider.</param>
/// <param name="EnablePosition">Whether it's a position provider.</param>
/// <param name="DisableUnaryPosition">Whether to refuse one-shot position queries.</param>
internal sealed record SampleCapabilitiesOptions(bool EnableAis, bool EnablePosition, bool DisableUnaryPosition);
