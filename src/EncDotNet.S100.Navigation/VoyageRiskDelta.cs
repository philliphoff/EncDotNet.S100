namespace EncDotNet.S100.Navigation;

/// <summary>
/// A finding present in both consecutive risk reports whose severity group
/// worsened (for example from <see cref="RouteFindingGroup.Info"/> to
/// <see cref="RouteFindingGroup.Check"/> or from
/// <see cref="RouteFindingGroup.Check"/> to
/// <see cref="RouteFindingGroup.MustReview"/>).
/// </summary>
public sealed class VoyageRiskFindingChange
{
    /// <summary>Creates a finding severity change.</summary>
    /// <param name="previous">The finding in the previous report.</param>
    /// <param name="current">The matched finding in the current report.</param>
    public VoyageRiskFindingChange(RouteFinding previous, RouteFinding current)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(current);
        Previous = previous;
        Current = current;
    }

    /// <summary>The finding in the previous report.</summary>
    public RouteFinding Previous { get; }

    /// <summary>The matched finding in the current report.</summary>
    public RouteFinding Current { get; }

    /// <summary>The finding's severity group in the previous report.</summary>
    public RouteFindingGroup PreviousGroup => Previous.Group;

    /// <summary>The finding's severity group in the current report.</summary>
    public RouteFindingGroup CurrentGroup => Current.Group;
}

/// <summary>
/// The difference between a current <see cref="RouteCheckReport"/> and an
/// optional previous report across underway re-evaluations: newly added
/// findings, matched findings whose severity worsened, and findings that are
/// no longer present.
/// </summary>
public sealed class VoyageRiskDelta
{
    private VoyageRiskDelta(
        RouteCheckReport currentReport,
        RouteCheckReport? previousReport,
        IReadOnlyList<RouteFinding> added,
        IReadOnlyList<VoyageRiskFindingChange> worsened,
        IReadOnlyList<RouteFinding> resolved)
    {
        CurrentReport = currentReport;
        PreviousReport = previousReport;
        Added = added;
        Worsened = worsened;
        Resolved = resolved;
    }

    /// <summary>The current route-check report.</summary>
    public RouteCheckReport CurrentReport { get; }

    /// <summary>The previous route-check report, or <c>null</c> for an initial evaluation.</summary>
    public RouteCheckReport? PreviousReport { get; }

    /// <summary>Findings present in <see cref="CurrentReport"/> that did not match any finding in <see cref="PreviousReport"/>.</summary>
    public IReadOnlyList<RouteFinding> Added { get; }

    /// <summary>Matched findings whose <see cref="RouteFinding.Group"/> became more severe than in <see cref="PreviousReport"/>.</summary>
    public IReadOnlyList<VoyageRiskFindingChange> Worsened { get; }

    /// <summary>Findings present in <see cref="PreviousReport"/> that did not match any finding in <see cref="CurrentReport"/>.</summary>
    public IReadOnlyList<RouteFinding> Resolved { get; }

    /// <summary>The verdict of <see cref="PreviousReport"/>, or <c>null</c> when there is no previous report.</summary>
    public RouteCheckVerdict? PreviousVerdict => PreviousReport?.Verdict;

    /// <summary>The verdict of <see cref="CurrentReport"/>.</summary>
    public RouteCheckVerdict CurrentVerdict => CurrentReport.Verdict;

    /// <summary>Whether any findings were added or worsened compared to <see cref="PreviousReport"/>.</summary>
    public bool HasNewOrWorsenedRisks => Added.Count > 0 || Worsened.Count > 0;

    /// <summary>
    /// Whether <see cref="CurrentVerdict"/> is worse than
    /// <see cref="PreviousVerdict"/>. Always <c>false</c> when
    /// <see cref="PreviousReport"/> is <c>null</c>.
    /// </summary>
    public bool VerdictWorsened =>
        PreviousVerdict is { } previous && CurrentVerdict.Kind < previous.Kind;

    /// <summary>
    /// Computes the risk delta between <paramref name="current"/> and an
    /// optional <paramref name="previous"/> report, matching findings across
    /// route re-slices where leg indices and distances shift.
    /// </summary>
    /// <remarks>
    /// Findings with the same <see cref="RouteFinding.Code"/> are matched
    /// one-to-one greedily in three passes: first by exact
    /// <see cref="RouteFinding.Feature"/> (<c>DatasetId</c> and
    /// <c>FeatureId</c>), then by exact <see cref="RouteFinding.Id"/>, and
    /// finally by case-insensitive non-empty <see cref="RouteFinding.Title"/>.
    /// When <paramref name="previous"/> is <c>null</c>, every finding in
    /// <paramref name="current"/> is reported in <see cref="Added"/> and
    /// <see cref="Worsened"/> and <see cref="Resolved"/> are empty.
    /// </remarks>
    /// <param name="current">The current report.</param>
    /// <param name="previous">The previous report, or <c>null</c> for an initial evaluation.</param>
    /// <returns>The delta between the reports.</returns>
    public static VoyageRiskDelta Diff(RouteCheckReport current, RouteCheckReport? previous)
    {
        ArgumentNullException.ThrowIfNull(current);

        if (previous is null)
        {
            return new VoyageRiskDelta(current, null, current.Findings.ToArray(), [], []);
        }

        var currentFindings = current.Findings;
        var previousFindings = previous.Findings;
        var matchedPreviousForCurrent = new int[currentFindings.Count];
        Array.Fill(matchedPreviousForCurrent, -1);
        var previousMatched = new bool[previousFindings.Count];

        // Pass 1: same Code and exact Feature (DatasetId, FeatureId).
        MatchBy(
            currentFindings,
            previousFindings,
            matchedPreviousForCurrent,
            previousMatched,
            static (curr, prev) =>
                curr.Feature is { } cf
                && prev.Feature is { } pf
                && string.Equals(cf.DatasetId, pf.DatasetId, StringComparison.Ordinal)
                && string.Equals(cf.FeatureId, pf.FeatureId, StringComparison.Ordinal));

        // Pass 2: same Code and exact Id.
        MatchBy(
            currentFindings,
            previousFindings,
            matchedPreviousForCurrent,
            previousMatched,
            static (curr, prev) => string.Equals(curr.Id, prev.Id, StringComparison.Ordinal));

        // Pass 3: same Code and non-empty Title (case-insensitive).
        MatchBy(
            currentFindings,
            previousFindings,
            matchedPreviousForCurrent,
            previousMatched,
            static (curr, prev) =>
                !string.IsNullOrEmpty(curr.Title)
                && !string.IsNullOrEmpty(prev.Title)
                && string.Equals(curr.Title, prev.Title, StringComparison.OrdinalIgnoreCase));

        var added = new List<RouteFinding>();
        var worsened = new List<VoyageRiskFindingChange>();
        for (var i = 0; i < currentFindings.Count; i++)
        {
            var prevIndex = matchedPreviousForCurrent[i];
            if (prevIndex < 0)
            {
                added.Add(currentFindings[i]);
            }
            else if (currentFindings[i].Group < previousFindings[prevIndex].Group)
            {
                worsened.Add(new VoyageRiskFindingChange(previousFindings[prevIndex], currentFindings[i]));
            }
        }

        var resolved = new List<RouteFinding>();
        for (var j = 0; j < previousFindings.Count; j++)
        {
            if (!previousMatched[j])
            {
                resolved.Add(previousFindings[j]);
            }
        }

        return new VoyageRiskDelta(current, previous, added.ToArray(), worsened.ToArray(), resolved.ToArray());
    }

    private static void MatchBy(
        IReadOnlyList<RouteFinding> currentFindings,
        IReadOnlyList<RouteFinding> previousFindings,
        int[] matchedPreviousForCurrent,
        bool[] previousMatched,
        Func<RouteFinding, RouteFinding, bool> predicate)
    {
        for (var i = 0; i < currentFindings.Count; i++)
        {
            if (matchedPreviousForCurrent[i] >= 0)
            {
                continue;
            }

            var currentFinding = currentFindings[i];
            for (var j = 0; j < previousFindings.Count; j++)
            {
                if (previousMatched[j])
                {
                    continue;
                }

                var previousFinding = previousFindings[j];
                if (currentFinding.Code == previousFinding.Code && predicate(currentFinding, previousFinding))
                {
                    matchedPreviousForCurrent[i] = j;
                    previousMatched[j] = true;
                    break;
                }
            }
        }
    }
}
