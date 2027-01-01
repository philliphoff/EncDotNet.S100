using System.Globalization;
using System.Text;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Viewer.Resources;

namespace EncDotNet.S100.Viewer.ViewModels;

internal sealed partial class DatasetEntry
{
    private PortrayalWorkaroundSet? _portrayalWorkarounds;

    /// <summary>
    /// The portrayal workarounds matched for the catalogue that draws the
    /// dataset (encoding-independent portrayal design note §6), or null when
    /// its product has none or before it loads.
    /// </summary>
    public PortrayalWorkaroundSet? PortrayalWorkarounds => _portrayalWorkarounds;

    /// <summary>Records the workarounds the dataset's processor matched.</summary>
    /// <param name="workarounds">The matched set, or null for none.</param>
    public void SetPortrayalWorkarounds(PortrayalWorkaroundSet? workarounds)
    {
        if (ReferenceEquals(_portrayalWorkarounds, workarounds))
            return;
        _portrayalWorkarounds = workarounds;
        OnPropertyChanged(nameof(PortrayalWorkarounds));
        OnPropertyChanged(nameof(PortrayalWorkaroundsLine));
        OnPropertyChanged(nameof(PortrayalWorkaroundsTooltip));
        OnPropertyChanged(nameof(HasPortrayalWorkarounds));
    }

    // The workarounds that concern this catalogue: applied, or in scope but
    // skipped. Out-of-scope ones (another product or rule language) aren't shown.
    private IEnumerable<PortrayalWorkaroundOutcome> RelevantWorkarounds =>
        _portrayalWorkarounds?.Outcomes.Where(o => o.Status != PortrayalWorkaroundStatus.OutOfScope) ?? [];

    /// <summary>True when the inspector shows a Workarounds line.</summary>
    public bool HasPortrayalWorkarounds => RelevantWorkarounds.Any();

    /// <summary>
    /// The inspector's Workarounds line, e.g. "Applied: s128.outline-only";
    /// null when no workaround concerns the catalogue.
    /// </summary>
    public string? PortrayalWorkaroundsLine
    {
        get
        {
            if (!HasPortrayalWorkarounds || _portrayalWorkarounds is not { } set)
                return null;
            return set.Applied.Count == 0
                ? Strings.Workarounds_NoneApplied
                : string.Format(CultureInfo.CurrentCulture, Strings.Workarounds_AppliedFormat, string.Join(", ", set.Applied.Select(w => w.Id)));
        }
    }

    /// <summary>
    /// The Workarounds line's tooltip: each workaround that concerns the
    /// catalogue, its status and the defect it adapts; null when there are none.
    /// </summary>
    public string? PortrayalWorkaroundsTooltip
    {
        get
        {
            if (!HasPortrayalWorkarounds)
                return null;
            var text = new StringBuilder(Strings.Workarounds_TooltipHeader);
            foreach (var outcome in RelevantWorkarounds)
            {
                text.AppendLine();
                text.AppendFormat(
                    CultureInfo.CurrentCulture,
                    Strings.Workarounds_TooltipLineFormat,
                    outcome.Workaround.Id,
                    StatusName(outcome.Status),
                    Strings.WorkaroundReason(outcome.Workaround.Id) ?? outcome.Workaround.Reason);
            }

            return text.ToString();
        }
    }

    private static string StatusName(PortrayalWorkaroundStatus status) => status switch
    {
        PortrayalWorkaroundStatus.Applied => Strings.Workarounds_Status_Applied,
        PortrayalWorkaroundStatus.DefectAbsent => Strings.Workarounds_Status_DefectAbsent,
        _ => Strings.Workarounds_Status_CheckFailed,
    };
}
