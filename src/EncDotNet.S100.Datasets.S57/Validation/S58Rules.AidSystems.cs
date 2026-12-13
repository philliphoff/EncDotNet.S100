using EncDotNet.S100.Validation;
using EncDotNet.S57;

namespace EncDotNet.S100.Datasets.S57.Validation;

// S-58 §3.4 Errors 1684 (measured distances are grouped in C_AGGR objects,
// S-57 UOC §10.1.3) and 1729 (beacons and buoys conform to the IALA system
// of their MARSYS, UOC §12.2, §12.4.1.1).
public static partial class S58Rules
{
    // CATSPM 17: measured distance mark (S-57 Appendix A Ch. 2).
    private const string MeasuredDistanceMark = "17";

    /// <summary>
    /// <c>S58-1684</c> (E, §3.4): each measured distance mark (<c>CATSPM</c>
    /// 17) is in a <c>C_AGGR</c> (S-57 UOC §10.1.3).
    /// </summary>
    /// <remarks>
    /// S-58 reports a group whose marks and transit lines aren't in a
    /// <c>C_AGGR</c> <i>and</i> whose <c>C_AGGR</c> objects aren't in another
    /// one with the track to follow. A mark in no <c>C_AGGR</c> meets both
    /// conditions; a mark whose <c>C_AGGR</c> isn't itself aggregated meets
    /// only the second, and isn't reported (on the NOAA corpus that is 155
    /// marks, most with no track to follow). Only the marks can be found by
    /// their attributes: a transit line (<c>NAVLNE</c> <c>CATNAV</c> 2) isn't
    /// marked as part of a measured distance, and an ungrouped one is check
    /// 1682's.
    /// </remarks>
    public static IValidationRule<S57Document> MeasuredDistanceAggregated { get; } = Rule("1684", (doc, rule) =>
    {
        var aggregates = Members(doc, S57ObjectCode.C_AGGR);
        return doc.FeatureRecords.Where(f => Values(f, "CATSPM").Contains(MeasuredDistanceMark) && !aggregates.ContainsKey(f))
            .Select(mark => rule.Finding(doc, $"{Describe(mark)} is a measured distance mark (CATSPM 17) that isn't in a C_AGGR.", FeatureId(mark), At(doc, S58Cell.For(doc), mark)));
    });

    // S-57 COLOUR codes (Appendix A Ch. 2).
    private const string White = "1";
    private const string Black = "2";
    private const string Red = "3";
    private const string Green = "4";
    private const string Yellow = "6";

    /// <summary>
    /// <c>S58-1729</c> (E, §3.4): a beacon or buoy whose marine system
    /// (<c>MARSYS</c> on it, or on the <c>M_NSYS</c> it lies in) is IALA A (1)
    /// or B (2) has the colours, topmark and light colour that system gives
    /// its kind of mark (S-57 UOC §12.2, §12.4.1.1).
    /// </summary>
    /// <remarks>
    /// <para>
    /// The IALA Maritime Buoyage System fixes the marks this checks.
    /// </para>
    /// <list type="bullet">
    /// <item>Lateral marks (<c>CATLAM</c>): in IALA A, port-hand marks are red
    /// and starboard-hand marks green. A preferred-channel-to-starboard mark is
    /// mainly red and a preferred-channel-to-port mark mainly green, each with
    /// a band of the other colour. IALA B swaps red and green. The main colour,
    /// the first COLOUR value, is checked; so are the colour of the topmark and
    /// light, and the topmark shape: no cone point up on a port-hand-type mark,
    /// no can on a starboard-hand-type one.</item>
    /// <item>Cardinal marks are black and yellow, with the two cones of their
    /// <c>CATCAM</c> as topmark.</item>
    /// <item>Isolated danger marks are black and red, with two black spheres as
    /// topmark.</item>
    /// <item>Safe water marks are red and white, with a red sphere as
    /// topmark.</item>
    /// <item>Lights on cardinal, isolated danger and safe water marks are
    /// white.</item>
    /// </list>
    /// <para>
    /// Special marks aren't checked: many special-purpose beacons and buoys
    /// (mooring, LANBY, private aids) aren't IALA special marks. A part is a
    /// slave of the structure, or a TOPMAR or LIGHTS on its node. An unknown
    /// value isn't checked.
    /// </para>
    /// </remarks>
    public static IValidationRule<S57Document> AidsFollowIalaSystem { get; } = Rule("1729", (doc, rule) =>
    {
        var cell = S58Cell.For(doc);
        var findings = new List<ValidationFinding>();
        var structures = doc.FeatureRecords.Where(f => IsIalaMark(f.ObjectCode)).ToList();
        if (structures.Count == 0) return findings;
        var slaves = new Dictionary<S57FeatureRecord, List<S57FeatureRecord>>(ReferenceEqualityComparer.Instance);
        foreach (var (master, slave) in MasterSlaves(doc))
        {
            if (!slaves.TryGetValue(master, out var list)) slaves[master] = list = [];
            list.Add(slave);
        }
        var equipmentByNode = doc.FeatureRecords.Where(f => f.ObjectCode is S57ObjectCode.TOPMAR or S57ObjectCode.LIGHTS)
            .SelectMany(f => NodeKeys(f).Select(k => (Key: k, Feature: f)))
            .ToLookup(p => p.Key, p => p.Feature);

        foreach (var mark in structures)
        {
            if (MarineSystem(cell, mark) is not { } system) continue;
            var parts = (slaves.GetValueOrDefault(mark) ?? []).Concat(NodeKeys(mark).SelectMany(k => equipmentByNode[k]))
                .ToHashSet(ReferenceEqualityComparer.Instance).Cast<S57FeatureRecord>().ToList();
            foreach (var problem in IalaProblems(mark, system, parts))
                findings.Add(rule.Finding(doc, $"{Describe(mark)} (IALA {(system == 1 ? "A" : "B")}): {problem}.", FeatureId(mark), At(doc, cell, mark)));
        }
        return findings;
    });

    private static bool IsIalaMark(S57ObjectCode code) => code is
        S57ObjectCode.BCNLAT or S57ObjectCode.BOYLAT or S57ObjectCode.BCNCAR or S57ObjectCode.BOYCAR or
        S57ObjectCode.BCNISD or S57ObjectCode.BOYISD or S57ObjectCode.BCNSAW or S57ObjectCode.BOYSAW;

    // MARSYS 1 (IALA A) or 2 (IALA B) on the mark, else on the M_NSYS it lies in.
    private static int? MarineSystem(S58Cell cell, S57FeatureRecord mark)
    {
        var own = S58Cell.Attribute(mark, "MARSYS");
        if (own is null && cell.ValidGeometry(mark) is { } g)
            own = Covering(cell, S57ObjectCode.M_NSYS, g).Select(m => S58Cell.Attribute(m, "MARSYS")).FirstOrDefault(v => v is not null);
        return own?.Trim() switch { "1" => 1, "2" => 2, _ => null };
    }

    private static IEnumerable<string> IalaProblems(S57FeatureRecord mark, int system, List<S57FeatureRecord> parts)
    {
        var colours = Values(mark, "COLOUR");
        var topmarks = parts.Where(p => p.ObjectCode == S57ObjectCode.TOPMAR).ToList();
        var lights = parts.Where(p => p.ObjectCode == S57ObjectCode.LIGHTS).ToList();

        switch (mark.ObjectCode)
        {
            case S57ObjectCode.BCNLAT or S57ObjectCode.BOYLAT:
                {
                    if (S58Cell.Attribute(mark, "CATLAM")?.Trim() is not { } catlam || catlam is not ("1" or "2" or "3" or "4")) yield break;
                    // Port-hand-type marks: port (1) and preferred channel to starboard (3).
                    var portType = catlam is "1" or "3";
                    var main = portType == (system == 1) ? Red : Green;
                    if (colours.Count > 0 && colours[0] != main)
                        yield return $"a {LateralName(catlam)} has COLOUR {string.Join(",", colours)}; its main colour is {ColourName(main)}";
                    foreach (var top in topmarks)
                    {
                        var shape = S58Cell.Attribute(top, "TOPSHP")?.Trim();
                        if (portType && shape == "1") yield return $"its topmark is a cone point up, which marks the starboard hand";
                        if (!portType && shape == "5") yield return $"its topmark is a can, which marks the port hand";
                        if (Values(top, "COLOUR") is [var c, ..] && c != main) yield return $"its topmark is {ColourName(c)}, not {ColourName(main)}";
                    }
                    foreach (var light in lights)
                    {
                        if (Values(light, "COLOUR") is [var c] && c != main) yield return $"its light is {ColourName(c)}, not {ColourName(main)}";
                    }
                    yield break;
                }
            case S57ObjectCode.BCNCAR or S57ObjectCode.BOYCAR:
                {
                    if (colours.Count > 0 && (colours.Any(c => c is not (Black or Yellow)) || !colours.Contains(Black) || !colours.Contains(Yellow)))
                        yield return $"a cardinal mark has COLOUR {string.Join(",", colours)}; it is black and yellow";
                    var expected = S58Cell.Attribute(mark, "CATCAM")?.Trim() switch { "1" => "13", "2" => "11", "3" => "14", "4" => "10", _ => null };
                    foreach (var top in topmarks)
                    {
                        if (expected is not null && S58Cell.Attribute(top, "TOPSHP")?.Trim() is { } shape && shape != expected)
                            yield return $"its topmark has TOPSHP {shape}; its CATCAM takes {expected}";
                        if (Values(top, "COLOUR") is { Count: > 0 } c && c.Any(v => v != Black)) yield return "its topmark isn't black";
                    }
                    foreach (var problem in WhiteLights(lights)) yield return problem;
                    yield break;
                }
            case S57ObjectCode.BCNISD or S57ObjectCode.BOYISD:
                {
                    if (colours.Count > 0 && (colours.Any(c => c is not (Black or Red)) || !colours.Contains(Black) || !colours.Contains(Red)))
                        yield return $"an isolated danger mark has COLOUR {string.Join(",", colours)}; it is black with red";
                    foreach (var top in topmarks)
                    {
                        if (S58Cell.Attribute(top, "TOPSHP")?.Trim() is { } shape && shape != "4") yield return $"its topmark has TOPSHP {shape}; it takes two spheres (4)";
                        if (Values(top, "COLOUR") is { Count: > 0 } c && c.Any(v => v != Black)) yield return "its topmark isn't black";
                    }
                    foreach (var problem in WhiteLights(lights)) yield return problem;
                    yield break;
                }
            case S57ObjectCode.BCNSAW or S57ObjectCode.BOYSAW:
                {
                    if (colours.Count > 0 && (colours.Any(c => c is not (Red or White)) || !colours.Contains(Red) || !colours.Contains(White)))
                        yield return $"a safe water mark has COLOUR {string.Join(",", colours)}; it is red and white";
                    foreach (var top in topmarks)
                    {
                        if (S58Cell.Attribute(top, "TOPSHP")?.Trim() is { } shape && shape != "3") yield return $"its topmark has TOPSHP {shape}; it takes a sphere (3)";
                        if (Values(top, "COLOUR") is { Count: > 0 } c && c.Any(v => v != Red)) yield return "its topmark isn't red";
                    }
                    foreach (var problem in WhiteLights(lights)) yield return problem;
                    yield break;
                }
            default:
                yield break;
        }
    }

    private static IEnumerable<string> WhiteLights(IEnumerable<S57FeatureRecord> lights)
        => lights.Where(l => Values(l, "COLOUR") is [var c] && c != White).Select(l => $"its light is {ColourName(Values(l, "COLOUR")[0])}, not white");

    private static string LateralName(string catlam) => catlam switch
    {
        "1" => "port-hand mark",
        "2" => "starboard-hand mark",
        "3" => "preferred-channel-to-starboard mark",
        _ => "preferred-channel-to-port mark",
    };

    private static string ColourName(string code) => code switch
    {
        White => "white",
        Black => "black",
        Red => "red",
        Green => "green",
        Yellow => "yellow",
        _ => $"COLOUR {code}",
    };

    private static IValidationRule<S57Document>[] AidSystemRules =>
    [
        MeasuredDistanceAggregated,
        AidsFollowIalaSystem,
    ];
}
