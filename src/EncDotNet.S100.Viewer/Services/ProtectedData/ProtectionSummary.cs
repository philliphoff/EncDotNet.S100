using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.Services.ProtectedData;

/// <summary>What the exchange-set inspector says about protected datasets (S-100 Part 15).</summary>
/// <param name="Open">How many can be read.</param>
/// <param name="Closed">Why the others can't, with how many each.</param>
internal sealed record ProtectionSummary(int Open, IReadOnlyList<(ProtectedDataProblem Problem, int Datasets)> Closed)
{
    /// <summary>How many protected datasets there are.</summary>
    public int Total => Open + Closed.Sum(c => c.Datasets);

    /// <summary>Whether any stay closed.</summary>
    public bool HasClosed => Closed.Count > 0;

    /// <summary>"210 of 214 protected datasets open".</summary>
    public string Text => Strings.ProtectedData_OpenCount.Format(Total, Open);

    /// <summary>"3 closed: permit's issuer isn't trusted (SND2104)", one per reason.</summary>
    public IReadOnlyList<string> ClosedLines =>
        [.. Closed.Select(c => Strings.ProtectedData_ClosedCount.Format(
            c.Datasets, $"{ProtectedDataProblems.DescribeShort(c.Problem)} ({ProtectedDataProblems.CodeOf(c.Problem)})"))];

    /// <summary>Counts problems, most datasets first.</summary>
    /// <param name="open">How many datasets can be read.</param>
    /// <param name="problems">Why each of the others can't.</param>
    public static ProtectionSummary Of(int open, IEnumerable<ProtectedDataProblem> problems) =>
        new(open, [.. problems.GroupBy(p => p).Select(g => (g.Key, g.Count())).OrderByDescending(g => g.Item2).ThenBy(g => g.Key)]);
}
