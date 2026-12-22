using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Datasets.Pipelines.Watch;

/// <summary>
/// Maps a charted calling-in point's <c>categoryOfVessel</c> and
/// <c>categoryOfCargo</c> to the AIS ship types a <see cref="ReportingRule"/>
/// takes.
/// </summary>
/// <remarks>
/// <para>
/// Codes are the listed values of S-127 FC 2.0.0 <c>categoryOfVessel</c>
/// (1 general cargo vessel … 17 sport fishing) and <c>categoryOfCargo</c>
/// (1 bulk … 15 break bulk cargo; S-101 FC 2.0.0/2.1.0 uses the same list on
/// an anchorage). AIS ship types are the "type of ship and cargo type" codes
/// of ITU-R M.1371-5, message 5, Table 53: 30 fishing, 31–32 towing,
/// 33 dredging or underwater operations, 35 military operations, 36 sailing,
/// 37 pleasure craft, 52 tug, 53 port tender, 60–69 passenger, 70–79 cargo,
/// 80–89 tanker. Within 20–29, 40–49 and 60–99 the second digit 1–4 says the
/// ship carries dangerous goods, harmful substances or marine pollutants of
/// IMO hazard or pollutant category X, Y, Z or OS.
/// </para>
/// <para>
/// A category that AIS can't express (an offshore installation, ballast) maps
/// to nothing. The mapping is a starting point the operator edits, so where a
/// category spans AIS groups (a ro-ro vessel is a passenger ferry or a cargo
/// ship) it takes them all.
/// </para>
/// </remarks>
public static class ChartReportingRules
{
    private static readonly int[] Passenger = Range(60, 69);
    private static readonly int[] Cargo = Range(70, 79);
    private static readonly int[] Tanker = Range(80, 89);
    private static readonly int[] Towing = [31, 32];

    // ITU-R M.1371-5 Table 53: second digit 1–4 (hazard or pollutant category
    // X, Y, Z, OS) for WIG, HSC, passenger, cargo, tanker and other types.
    private static readonly int[] DangerousGoods =
        [.. new[] { 20, 40, 60, 70, 80, 90 }.SelectMany(tens => Enumerable.Range(tens + 1, 4))];

    /// <summary>
    /// The AIS ship types of an S-127 FC 2.0.0 <c>categoryOfVessel</c> code.
    /// </summary>
    /// <param name="code">The <c>categoryOfVessel</c> code.</param>
    /// <returns>The AIS ship types, ascending; empty when the category has none or the code isn't listed.</returns>
    public static IReadOnlyList<int> ShipTypesForCategoryOfVessel(int code) => code switch
    {
        1 => Cargo,                              // general cargo vessel
        2 => Cargo,                              // container carrier
        3 => Tanker,                             // tanker
        4 => Cargo,                              // bulk carrier
        5 => Passenger,                          // passenger vessel
        6 => [.. Passenger, .. Cargo],           // roll-on roll-off
        7 => Cargo,                              // refrigerated cargo vessel
        8 => [30],                               // fishing vessel
        9 => [31, 32, 33, 52, 53],               // service: tug, anchor handler, survey, supply
        10 => [35],                              // warship
        11 => Towing,                            // towed or pushed composite unit
        12 => [31, 32, 52],                      // tug and tow
        13 => [36, 37],                          // light recreational
        16 => Cargo,                             // livestock carrier
        17 => [37],                              // sport fishing
        _ => [],                                 // 14, 15: offshore installations
    };

    /// <summary>
    /// The AIS ship types of a <c>categoryOfCargo</c> code (S-127 FC 2.0.0,
    /// S-101 FC 2.0.0/2.1.0).
    /// </summary>
    /// <param name="code">The <c>categoryOfCargo</c> code.</param>
    /// <returns>The AIS ship types, ascending; empty when the category has none or the code isn't listed.</returns>
    public static IReadOnlyList<int> ShipTypesForCategoryOfCargo(int code) => code switch
    {
        1 => [.. Cargo, .. Tanker],              // bulk
        2 => Cargo,                              // container
        3 => Cargo,                              // general
        4 => Tanker,                             // liquid
        5 => Passenger,                          // passenger
        6 => Cargo,                              // livestock
        7 => DangerousGoods,                     // dangerous or hazardous
        8 => Cargo,                              // heavy lift
        10 => Cargo,                             // dry bulk cargo
        11 => Tanker,                            // liquid bulk cargo
        12 => Cargo,                             // reefer container cargo
        13 => Cargo,                             // ro-ro cargo
        14 => Cargo,                             // project cargo
        15 => Cargo,                             // break bulk cargo
        _ => [],                                 // 9: ballast
    };

    /// <summary>
    /// The rule a calling-in point's categories start from: vessels of any of
    /// the categories' AIS ship types (the union of both lists).
    /// </summary>
    /// <param name="categoriesOfVessel">The <c>categoryOfVessel</c> codes; empty for none.</param>
    /// <param name="categoriesOfCargo">The <c>categoryOfCargo</c> codes; empty for none.</param>
    /// <returns>
    /// The rule; <see cref="ReportingRule.All"/> when neither list is charted
    /// or no code maps to an AIS ship type.
    /// </returns>
    public static ReportingRule FromCategories(IReadOnlyList<int> categoriesOfVessel, IReadOnlyList<int> categoriesOfCargo)
    {
        ArgumentNullException.ThrowIfNull(categoriesOfVessel);
        ArgumentNullException.ThrowIfNull(categoriesOfCargo);
        var types = new SortedSet<int>();
        foreach (var code in categoriesOfVessel)
        {
            types.UnionWith(ShipTypesForCategoryOfVessel(code));
        }

        foreach (var code in categoriesOfCargo)
        {
            types.UnionWith(ShipTypesForCategoryOfCargo(code));
        }

        return types.Count == 0 ? ReportingRule.All : new ReportingRule(null, types);
    }

    private static int[] Range(int first, int last) => [.. Enumerable.Range(first, last - first + 1)];
}
