using System.Globalization;
using EncDotNet.S100.Core;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// The Edition group at the top of a product's Catalogues details (design note
/// <c>catalogue-versions-ux.md</c> D1, D2, D6): the chooser, its help line,
/// the bundled editions and which of them draw the loaded datasets. Only a
/// product bundled at several editions has one (D3).
/// </summary>
internal sealed class CatalogueEditionGroupViewModel : ViewModelBase
{
    private readonly Action<CatalogueEditionPolicy>? _choose;
    private CatalogueProductState _product;
    private CatalogueEditionState _edition;
    private IReadOnlyList<CatalogueEditionChoice> _inUse;
    private CatalogueEditionItemViewModel? _selectedItem;
    private CatalogueEditionPolicy? _requested;

    /// <summary>Creates the group.</summary>
    /// <param name="product">The product's catalogues as in effect.</param>
    /// <param name="edition">Its edition state.</param>
    /// <param name="inUse">The editions that drew its loaded datasets.</param>
    /// <param name="choose">
    /// Asks for a policy the chooser picks, called on every pick; the owner
    /// debounces it (catalogue-versions-ux.md §4). Null leaves the chooser inert.
    /// </param>
    public CatalogueEditionGroupViewModel(
        CatalogueProductState product,
        CatalogueEditionState edition,
        IReadOnlyList<CatalogueEditionChoice> inUse,
        Action<CatalogueEditionPolicy>? choose)
    {
        ArgumentNullException.ThrowIfNull(product);
        ArgumentNullException.ThrowIfNull(edition);
        ArgumentNullException.ThrowIfNull(inUse);
        _product = product;
        _edition = edition;
        _inUse = inUse;
        _choose = choose;
        Items = BuildItems();
        _selectedItem = Items.FirstOrDefault(i => i.Policy == edition.Policy);
    }

    /// <summary>
    /// Swaps in the product's new state, keeping the same items while they
    /// don't change so the chooser's selection isn't reset under it.
    /// </summary>
    /// <param name="product">The product's catalogues as in effect.</param>
    /// <param name="edition">Its edition state.</param>
    /// <param name="inUse">The editions that drew its loaded datasets.</param>
    public void Update(CatalogueProductState product, CatalogueEditionState edition, IReadOnlyList<CatalogueEditionChoice> inUse)
    {
        ArgumentNullException.ThrowIfNull(product);
        ArgumentNullException.ThrowIfNull(edition);
        ArgumentNullException.ThrowIfNull(inUse);
        _product = product;
        _edition = edition;
        _inUse = inUse;
        var items = BuildItems();
        if (!items.SequenceEqual(Items))
        {
            Items = items;
            OnPropertyChanged(nameof(Items));
        }

        // A pick still waiting to apply stays shown; once the policy has
        // caught up with it, the policy is shown again.
        if (_requested == edition.Policy)
            _requested = null;
        _selectedItem = Items.FirstOrDefault(i => i.Policy == (_requested ?? edition.Policy));
        OnPropertyChanged(nameof(SelectedItem));
        OnPropertyChanged(nameof(CanChoose));
        OnPropertyChanged(nameof(HelpText));
        OnPropertyChanged(nameof(IsHelpWarning));
        OnPropertyChanged(nameof(IncludedText));
        OnPropertyChanged(nameof(InUseText));
        OnPropertyChanged(nameof(EditionsInUse));
    }

    /// <summary>EDITION.</summary>
    public string Header => Strings.Catalogues_Edition_Header;

    /// <summary>
    /// Latest, Match, the Always use header and one item per bundled version
    /// (plus a pinned version that isn't bundled, so the box shows it).
    /// </summary>
    public IReadOnlyList<CatalogueEditionItemViewModel> Items { get; private set; }

    /// <summary>The policy in effect; setting it applies another (D5).</summary>
    public CatalogueEditionItemViewModel? SelectedItem
    {
        get => _selectedItem;
        set
        {
            // Only this group's own items: a chooser between data contexts can
            // hand over an item of the previous list.
            if (value is null || !value.IsSelectable || ReferenceEquals(value, _selectedItem)
                || !Items.Any(i => ReferenceEquals(i, value)))
                return;
            _selectedItem = value;
            OnPropertyChanged();
            if (value.Policy is { } policy)
            {
                // Every pick goes to the owner, even back to the policy in
                // effect, so it replaces a pick that hasn't applied yet.
                _requested = policy;
                _choose?.Invoke(policy);
            }
        }
    }

    /// <summary>
    /// Forgets a pick that hasn't applied, when the policy was set another way
    /// (Use latest, Undo), so the next update shows the policy in effect.
    /// </summary>
    public void CancelRequest() => _requested = null;

    /// <summary>False while <c>--catalogue-version</c> sets the edition (D6).</summary>
    public bool CanChoose => !_edition.FromCommandLine && _choose is not null;

    /// <summary>The help line under the chooser; it changes with the choice.</summary>
    public string HelpText
    {
        get
        {
            var help = _edition switch
            {
                { FromCommandLine: true } => Strings.Catalogues_Edition_CommandLineHelp,
                { IsPinUnavailable: true } => Format(Strings.Catalogues_Edition_UnavailableHelpFormat, _edition.Policy.PinnedVersion, _edition.Latest),
                { Policy.Kind: CatalogueEditionPolicyKind.MatchChart } => Format(Strings.Catalogues_Edition_MatchHelpFormat, _edition.Latest),
                { Policy.PinnedVersion: { } pinned } => PinnedHelp(pinned),
                _ => Format(
                    Strings.Catalogues_Edition_LatestHelpFormat,
                    _product.Spec,
                    _edition.Latest,
                    Join(_edition.Bundled.Where(v => v != _edition.Latest))),
            };
            var custom = new List<string>(2);
            if (_product.Feature.Origin is CatalogueOrigin.Custom or CatalogueOrigin.CommandLine)
                custom.Add(Format(Strings.Catalogues_Edition_CustomNoteFormat, Strings.Catalogues_Edition_KindFeature));
            if (_product.Portrayal.Origin is CatalogueOrigin.Custom or CatalogueOrigin.CommandLine)
                custom.Add(Format(Strings.Catalogues_Edition_CustomNoteFormat, Strings.Catalogues_Edition_KindPortrayal));
            return string.Join(' ', [help, .. custom]);
        }
    }

    /// <summary>Whether the help line is a warning: the pinned edition isn't bundled.</summary>
    public bool IsHelpWarning => _edition.IsPinUnavailable && !_edition.FromCommandLine;

    /// <summary>The Included field: the bundled editions, newest first.</summary>
    public string IncludedText => Join(_edition.Bundled);

    /// <summary>
    /// The In use field: "2.1.0 for 3 datasets, 1 converted from 2.0.0", one
    /// clause per edition in use, newest first.
    /// </summary>
    public string InUseText
    {
        get
        {
            var drawn = _inUse.Where(c => c.Edition is not null).ToList();
            if (drawn.Count == 0)
                return Strings.Catalogues_InUse_None;
            return string.Join("; ", drawn
                .GroupBy(c => c.Edition)
                .OrderByDescending(g => g.Key)
                .Select(g => DescribeInUse(g.Key?.ToString() ?? string.Empty, [.. g])));
        }
    }

    /// <summary>The editions in use, oldest first, for the row line under Match (D4).</summary>
    public IReadOnlyList<SpecVersion> EditionsInUse =>
        [.. _inUse.Select(c => c.Edition).OfType<SpecVersion>().Distinct().Order()];

    private string PinnedHelp(SpecVersion pinned)
    {
        var newer = _edition.Bundled.Where(v => v > pinned).ToList();
        if (newer.Count == 0)
            return Format(Strings.Catalogues_Edition_PinnedLatestHelpFormat, _product.Spec, pinned);
        var help = Format(Strings.Catalogues_Edition_PinnedHelpFormat, _product.Spec, pinned, Join(newer));
        // S-101 2.0.0 has no Safety Height and reads one language (catalogue-versions-ux.md D11, D12).
        return _product.Spec == "S-101" && pinned.Major == 2 && pinned.Minor == 0
            ? $"{help} {Strings.Catalogues_Edition_PinnedS101LimitsNote}"
            : help;
    }

    private static string DescribeInUse(string edition, IReadOnlyList<CatalogueEditionChoice> charts)
    {
        var parts = new List<string>
        {
            charts.Count == 1
                ? Format(Strings.Catalogues_InUse_OneFormat, edition)
                : Format(Strings.Catalogues_InUse_ManyFormat, edition, charts.Count),
        };
        foreach (var from in charts.Where(c => c.IsConverted).GroupBy(c => c.Declared).OrderByDescending(g => g.Key))
            parts.Add(Format(Strings.Catalogues_InUse_ConvertedFormat, from.Count(), from.Key));
        foreach (var made in charts.Where(c => c.IsOlderThanChart).GroupBy(c => c.Declared).OrderByDescending(g => g.Key))
            parts.Add(Format(Strings.Catalogues_InUse_MadeForFormat, made.Count(), made.Key));
        var fallback = charts.Count(c => c.Reason is CatalogueEditionReason.MatchFallback or CatalogueEditionReason.PinUnavailable);
        if (fallback > 0)
            parts.Add(Format(Strings.Catalogues_InUse_FallbackFormat, fallback));
        return string.Join(", ", parts);
    }

    private List<CatalogueEditionItemViewModel> BuildItems()
    {
        var latest = _edition.Latest;
        var items = new List<CatalogueEditionItemViewModel>
        {
            new(CatalogueEditionPolicy.Latest,
                Format(Strings.Catalogues_Edition_LatestFormat, latest),
                Format(Strings.Catalogues_Edition_LatestFormat, latest),
                Format(Strings.Catalogues_Edition_LatestItemHelpFormat, latest)),
            new(CatalogueEditionPolicy.MatchChart,
                Strings.Catalogues_Edition_Match,
                Strings.Catalogues_Edition_Match,
                Strings.Catalogues_Edition_MatchItemHelp),
            CatalogueEditionItemViewModel.Heading(Strings.Catalogues_Edition_AlwaysUse),
        };
        var versions = _edition.Bundled.ToList();
        if (_edition.Policy.PinnedVersion is { } pinned && !versions.Contains(pinned))
            versions.Add(pinned);
        foreach (var version in versions.OrderDescending())
        {
            var text = version.ToString();
            items.Add(new(
                CatalogueEditionPolicy.Pin(version),
                text,
                Format(Strings.Catalogues_Edition_PinnedFormat, text),
                !_edition.Bundled.Contains(version)
                    ? Format(Strings.Catalogues_Edition_UnavailableHelpFormat, version, latest)
                    : version == latest
                        ? Format(Strings.Catalogues_Edition_PinnedLatestItemHelpFormat, version)
                        : Strings.Catalogues_Edition_PinnedOlderItemHelp));
        }

        return items;
    }

    private static string Join(IEnumerable<SpecVersion> versions) => string.Join(", ", versions);

    private static string Format(string format, params object?[] args) =>
        string.Format(CultureInfo.CurrentCulture, format, args);
}

/// <summary>An item in the Edition chooser (D2).</summary>
/// <param name="Policy">The policy it applies; null for the Always use heading.</param>
/// <param name="Text">The item's text in the open list, e.g. "2.0.0".</param>
/// <param name="ClosedText">The text in the closed box, e.g. "Always 2.0.0", which is also its accessible name.</param>
/// <param name="Help">The muted second line; empty for the heading.</param>
internal sealed record CatalogueEditionItemViewModel(CatalogueEditionPolicy? Policy, string Text, string ClosedText, string Help)
{
    /// <summary>The Always use heading: shown, not selectable, hidden from assistive tech.</summary>
    /// <param name="text">The heading text.</param>
    public static CatalogueEditionItemViewModel Heading(string text) => new(null, text, text, string.Empty);

    /// <summary>False for the heading.</summary>
    public bool IsSelectable => Policy is not null;

    /// <summary>True for the heading.</summary>
    public bool IsHeading => Policy is null;

    /// <summary>Whether <see cref="Help"/> shows.</summary>
    public bool HasHelp => Help.Length > 0;
}
