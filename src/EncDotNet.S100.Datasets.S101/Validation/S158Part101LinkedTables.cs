using System.Collections.Frozen;

namespace EncDotNet.S100.Datasets.S101.Validation;

/// <summary>
/// The eight linked tables of IHO S-158:101 Ed 1.1.0, one per check that
/// has one, generated from the IHO check list by <c>tools/s158-101-checks</c>.
/// </summary>
internal static partial class S158Part101LinkedTables
{
    private static readonly S158MandatoryAttributes[] MandatoryAttributeRows = CreateMandatoryAttributes();

    private static readonly FrozenDictionary<string, S158MandatoryAttributes> MandatoryAttributesByType =
        MandatoryAttributeRows.ToFrozenDictionary(r => r.TypeCode, StringComparer.Ordinal);

    private static readonly S158LandAreaBoundary[] LandAreaBoundaryRows = CreateLandAreaBoundaries();

    private static readonly FrozenSet<(int NatureOfSurface, int QualifyingTerm)> NatureOfSurfacePairs =
        CreateNatureOfSurfaceCombinations().ToFrozenSet();

    private static readonly S158AttributeCombination[] UnderwaterAwashRockRows = CreateUnderwaterAwashRockCombinations();

    private static readonly S158AttributeCombination[] WreckRows = CreateWreckCombinations();

    private static readonly S158AttributeCombination[] ObstructionRows = CreateObstructionCombinations();

    private static readonly S158AttributeCombination[] MarineFarmCultureRows = CreateMarineFarmCultureCombinations();

    private static readonly FrozenDictionary<int, string> SignalGroupsByCharacteristic =
        CreateLightSignalGroups().ToFrozenDictionary();

    /// <summary><c>101_1004</c>: attributes that must not be unknown, one row per type.</summary>
    public static IReadOnlyList<S158MandatoryAttributes> MandatoryAttributes => MandatoryAttributeRows;

    /// <summary><c>101_1004</c> rows keyed by feature or information type code.</summary>
    public static IReadOnlyDictionary<string, S158MandatoryAttributes> MandatoryAttributesByTypeCode => MandatoryAttributesByType;

    /// <summary><c>101_1116</c>: features a LandArea surface's boundary may coincide with.</summary>
    public static IReadOnlyList<S158LandAreaBoundary> LandAreaBoundaries => LandAreaBoundaryRows;

    /// <summary>
    /// <c>101_1226</c>: the logical pairs of <c>surfaceCharacteristics.natureOfSurface</c>
    /// and <c>natureOfSurfaceQualifyingTerms</c> on a SeabedArea.
    /// </summary>
    public static IReadOnlySet<(int NatureOfSurface, int QualifyingTerm)> NatureOfSurfaceCombinations => NatureOfSurfacePairs;

    /// <summary><c>101_1236</c>: logical attribute combinations for an UnderwaterAwashRock.</summary>
    public static IReadOnlyList<S158AttributeCombination> UnderwaterAwashRockCombinations => UnderwaterAwashRockRows;

    /// <summary><c>101_1247</c>: logical attribute combinations for a Wreck.</summary>
    public static IReadOnlyList<S158AttributeCombination> WreckCombinations => WreckRows;

    /// <summary><c>101_1261</c>: logical attribute combinations for an Obstruction.</summary>
    public static IReadOnlyList<S158AttributeCombination> ObstructionCombinations => ObstructionRows;

    /// <summary><c>101_1272</c>: logical attribute combinations for a MarineFarmCulture.</summary>
    public static IReadOnlyList<S158AttributeCombination> MarineFarmCultureCombinations => MarineFarmCultureRows;

    /// <summary>
    /// <c>101_1324</c>: the <c>signalGroup</c> each listed <c>lightCharacteristic</c>
    /// must have, for example <c>(1)</c> or <c>()</c>.
    /// </summary>
    public static IReadOnlyDictionary<int, string> LightSignalGroups => SignalGroupsByCharacteristic;

    /// <summary>Tests a <c>101_1226</c> pair.</summary>
    /// <param name="natureOfSurface">The <c>natureOfSurface</c> value.</param>
    /// <param name="qualifyingTerm">The <c>natureOfSurfaceQualifyingTerms</c> value.</param>
    /// <returns><see langword="true"/> when the table lists the pair.</returns>
    public static bool IsLogicalNatureOfSurface(int natureOfSurface, int qualifyingTerm) =>
        NatureOfSurfacePairs.Contains((natureOfSurface, qualifyingTerm));
}
