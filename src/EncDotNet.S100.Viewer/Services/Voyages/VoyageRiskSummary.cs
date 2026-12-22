using System.Globalization;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services.Voyages;

/// <summary>What lies ahead of a vessel, in one line (#2152).</summary>
/// <param name="Text">"2 new S-124 warnings · Wind above 30 kn for 3 h on leg 6 · 1 more".</param>
/// <param name="Tone">How it's coloured: a warning when something must be reviewed.</param>
/// <param name="HasRisks">Whether there's anything to review or check.</param>
internal sealed record VoyageRiskSummary(string Text, VoyageTone Tone, bool HasRisks)
{
    /// <summary>The check itself failed.</summary>
    public static VoyageRiskSummary Failed => new(Strings.Voyage_Risk_Failed, VoyageTone.Caution, HasRisks: true);

    /// <summary>The line for a result: new warnings first, then the worst of the rest, then how many more there are.</summary>
    /// <param name="delta">The result and what's new in it.</param>
    /// <param name="render">Words a finding of a report, its legs numbered as the full route's.</param>
    public static VoyageRiskSummary Of(VoyageRiskDelta delta, Func<RouteCheckReport, RouteFinding, RouteFinding> render)
    {
        ArgumentNullException.ThrowIfNull(delta);
        ArgumentNullException.ThrowIfNull(render);
        var risks = delta.CurrentReport.Findings.Where(f => f.Group != RouteFindingGroup.Info).ToList();
        if (risks.Count == 0)
            return new(Strings.Voyage_Risk_None, VoyageTone.Neutral, HasRisks: false);

        var fresh = delta.Added.Concat(delta.Worsened.Select(w => w.Current)).ToHashSet();
        var newWarnings = risks.Where(f => f.Category == RouteFindingCategory.Warning && fresh.Contains(f)).ToList();
        var parts = new List<string>();
        if (newWarnings.Count > 0)
            parts.Add(newWarnings.Count == 1 ? Strings.Voyage_Risk_NewWarning : Format(Strings.Voyage_Risk_NewWarningsFormat, newWarnings.Count));

        var worst = risks.Except(newWarnings)
            .OrderBy(f => f.Group)
            .ThenBy(f => fresh.Contains(f) ? 0 : 1)
            .ThenBy(f => f.Code.HeadlineRank)
            .FirstOrDefault();
        if (worst is not null)
        {
            var shown = render(delta.CurrentReport, worst);
            var text = shown.LegIndex is { } leg ? Format(Strings.Voyage_Risk_OnLegFormat, shown.Title, leg + 1) : shown.Title;
            parts.Add(fresh.Contains(worst) ? Format(Strings.Voyage_Risk_NewFormat, text) : text);
        }

        var more = risks.Count - newWarnings.Count - (worst is null ? 0 : 1);
        if (more > 0)
            parts.Add(Format(Strings.Voyage_Risk_MoreFormat, more));
        return new(
            string.Join(Strings.RouteCheck_Separator, parts),
            risks.Any(f => f.Group == RouteFindingGroup.MustReview) ? VoyageTone.Warning : VoyageTone.Caution,
            HasRisks: true);
    }

    private static string Format(string format, params object?[] args) => string.Format(CultureInfo.CurrentCulture, format, args);
}
