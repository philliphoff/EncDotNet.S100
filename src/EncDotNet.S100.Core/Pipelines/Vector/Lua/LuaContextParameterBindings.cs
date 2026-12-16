using System.Collections.ObjectModel;

namespace EncDotNet.S100.Pipelines.Vector.Lua;

/// <summary>
/// The shared table that maps <see cref="MarinerSettings"/> to every Lua
/// context parameter a portrayal catalogue may declare (S-100 Part 9
/// §9-13.3.22; Part 9a §9a-13), keyed by parameter id.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="LuaRuleExecutor"/> applies a binding only when the catalogue
/// declares its id, so one table serves every product and edition: S-101 PC
/// 2.0.0 declares <c>NationalLanguage</c>, 2.1.0 <c>PreferredLanguage</c> and
/// <c>SafetyHeight</c>; S-131 PC 2.0.0 declares <c>TwoShades</c> (the inverse
/// of S-101's <c>FourShades</c>) and renames several S-101 parameters
/// (<c>ShowIsolatedDangersInShallowWaters</c>, <c>SimplifiedPoints</c>,
/// <c>FullSectors</c>, <c>IgnoreScamin</c>). A new edition that declares a
/// known parameter needs no code. A declared parameter with no entry keeps the
/// catalogue's default, and the executor reports it once.
/// </para>
/// <para>
/// The language parameters are sent only when the mariner chose a language,
/// so a blank choice leaves the catalogue's declared default (<c>eng</c>).
/// </para>
/// </remarks>
public static class LuaContextParameterBindings
{
    /// <summary>The bindings, keyed by declared parameter id (ordinal).</summary>
    public static IReadOnlyDictionary<string, LuaContextParameterBinding> Standard { get; } = Build();

    /// <summary>
    /// The bindings of <see cref="Standard"/> as the list
    /// <see cref="LuaRuleExecutor"/> takes.
    /// </summary>
    public static IReadOnlyList<LuaContextParameterBinding> All { get; } = [.. Standard.Values];

    private static ReadOnlyDictionary<string, LuaContextParameterBinding> Build()
    {
        LuaContextParameterBinding[] bindings =
        [
            new("SafetyContour", m => m.SafetyContour.TotalMetres, LuaValueSerializers.Number),
            new("SafetyDepth", m => m.SafetyDepth.TotalMetres, LuaValueSerializers.Number),
            new("ShallowContour", m => m.ShallowContour.TotalMetres, LuaValueSerializers.Number),
            new("DeepContour", m => m.DeepContour.TotalMetres, LuaValueSerializers.Number),
            new("FourShades", m => m.FourShades, LuaValueSerializers.Bool),
            // S-131 PC 2.0.0 declares the inverse of S-101's FourShades.
            new("TwoShades", m => !m.FourShades, LuaValueSerializers.Bool),
            new("ShallowWaterDangers", m => m.ShallowWaterDangers, LuaValueSerializers.Bool),
            new("ShowIsolatedDangersInShallowWaters", m => m.ShallowWaterDangers, LuaValueSerializers.Bool),
            new("PlainBoundaries", m => m.PlainBoundaries, LuaValueSerializers.Bool),
            new("SimplifiedSymbols", m => m.SimplifiedSymbols, LuaValueSerializers.Bool),
            new("SimplifiedPoints", m => m.SimplifiedSymbols, LuaValueSerializers.Bool),
            new("FullLightLines", m => m.FullLightLines, LuaValueSerializers.Bool),
            new("FullSectors", m => m.FullLightLines, LuaValueSerializers.Bool),
            new("RadarOverlay", m => m.RadarOverlay, LuaValueSerializers.Bool),
            new("IgnoreScaleMinimum", m => m.IgnoreScaleMinimum, LuaValueSerializers.Bool),
            new("IgnoreScamin", m => m.IgnoreScaleMinimum, LuaValueSerializers.Bool),
            // S-101 PC 2.0.0 and S-401 declare NationalLanguage; S-101 PC
            // 2.1.0 and S-131 PC 2.0.0 renamed it PreferredLanguage, an
            // ordered comma-separated list of ISO 639-2 codes.
            new("NationalLanguage", m => m.PreferredLanguages.First, LuaValueSerializers.Str),
            new("PreferredLanguage",
                m => m.PreferredLanguages.Count == 0 ? null : m.PreferredLanguages.ToString(),
                LuaValueSerializers.Str),
            // S-101 PC 2.1.0: the clearance at or below which a bridge span
            // raises NavHazard (SpanFixed / SpanOpening).
            new("SafetyHeight", m => m.SafetyHeight.TotalMetres, LuaValueSerializers.Number),
        ];

        return new ReadOnlyDictionary<string, LuaContextParameterBinding>(
            bindings.ToDictionary(b => b.DeclaredId, StringComparer.Ordinal));
    }
}
