using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services.DynamicSources;

/// <summary>The words for an AIS or position input that isn't live.</summary>
internal static class InputKindText
{
    /// <summary>The kind in a word, or <see langword="null"/> for a live input.</summary>
    /// <param name="kind">The kind.</param>
    public static string? Badge(DynamicSourceKind kind) => kind switch
    {
        DynamicSourceKind.Simulated => Strings.InputKind_Simulated,
        DynamicSourceKind.Replayed => Strings.InputKind_Replayed,
        _ => null,
    };

    /// <summary>What the kind means for AIS traffic, or <see langword="null"/> for a live input.</summary>
    /// <param name="kind">The kind.</param>
    public static string? AisDescription(DynamicSourceKind kind) => kind switch
    {
        DynamicSourceKind.Simulated => Strings.AisInputs_SimulatedText,
        DynamicSourceKind.Replayed => Strings.AisInputs_ReplayedText,
        _ => null,
    };

    /// <summary>What the kind means for own ship's position, or <see langword="null"/> for a live input.</summary>
    /// <param name="kind">The kind.</param>
    public static string? PositionDescription(DynamicSourceKind kind) => kind switch
    {
        DynamicSourceKind.Simulated => Strings.PositionInputs_SimulatedText,
        DynamicSourceKind.Replayed => Strings.PositionInputs_ReplayedText,
        _ => null,
    };
}
