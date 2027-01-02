using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Datasets.Pipelines.Validation;
using EncDotNet.S100.Validation;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.ViewModels.Validation;

/// <summary>
/// The five severity filters of the Validation tab (validation-findings-ux D7):
/// the four severities of unexpected findings, then expected findings of any
/// severity. The order is the list's order (D4).
/// </summary>
internal enum ValidationSeverityKind
{
    /// <summary>Unexpected <see cref="ValidationSeverity.Critical"/> findings.</summary>
    Critical,

    /// <summary>Unexpected <see cref="ValidationSeverity.Error"/> findings.</summary>
    Error,

    /// <summary>Unexpected <see cref="ValidationSeverity.Warning"/> findings.</summary>
    Warning,

    /// <summary>Unexpected <see cref="ValidationSeverity.Info"/> findings.</summary>
    Info,

    /// <summary>Findings a standard says to expect (<see cref="ValidationFinding.ExpectedBy"/>).</summary>
    Expected,
}

/// <summary>Helpers for <see cref="ValidationSeverityKind"/>.</summary>
internal static class ValidationSeverityKinds
{
    /// <summary>The kind a finding is filtered and ordered by.</summary>
    public static ValidationSeverityKind Of(ValidationFinding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        if (finding.IsExpected)
            return ValidationSeverityKind.Expected;
        return finding.Severity switch
        {
            ValidationSeverity.Critical => ValidationSeverityKind.Critical,
            ValidationSeverity.Error => ValidationSeverityKind.Error,
            ValidationSeverity.Warning => ValidationSeverityKind.Warning,
            _ => ValidationSeverityKind.Info,
        };
    }

    /// <summary>The kind's label, e.g. "Critical".</summary>
    public static string Label(ValidationSeverityKind kind) => kind switch
    {
        ValidationSeverityKind.Critical => Strings.Pane_Validation_Severity_Critical,
        ValidationSeverityKind.Error => Strings.Pane_Validation_Severity_Error,
        ValidationSeverityKind.Warning => Strings.Pane_Validation_Severity_Warning,
        ValidationSeverityKind.Info => Strings.Pane_Validation_Severity_Info,
        _ => Strings.Validation_Severity_Expected,
    };

    /// <summary>The kind as a lower-case word for sentences, e.g. "critical".</summary>
    public static string Word(ValidationSeverityKind kind) => kind switch
    {
        ValidationSeverityKind.Critical => Strings.Validation_SeverityWord_Critical,
        ValidationSeverityKind.Error => Strings.Validation_SeverityWord_Error,
        ValidationSeverityKind.Warning => Strings.Validation_SeverityWord_Warning,
        ValidationSeverityKind.Info => Strings.Validation_SeverityWord_Info,
        _ => Strings.Validation_SeverityWord_Expected,
    };

    /// <summary>
    /// The counts that aren't zero, in words and joined: "101 critical, 3
    /// warnings" (D3, D14). Empty when every count is zero.
    /// </summary>
    public static string CountsInWords(ValidationCounts counts)
    {
        List<string> parts = [];
        Add(parts, counts.Critical, Strings.Validation_Count_Critical);
        Add(parts, counts.Error, Strings.Validation_Count_Error);
        Add(parts, counts.Warning, Strings.Validation_Count_Warning);
        Add(parts, counts.Info, Strings.Validation_Count_Info);
        Add(parts, counts.Expected, Strings.Validation_Count_Expected);
        return string.Join(Strings.Validation_ListSeparator, parts);
    }

    private static void Add(List<string> parts, int count, PluralText text)
    {
        if (count > 0)
            parts.Add(text.Format(count));
    }
}

/// <summary>
/// The key findings are grouped by (validation-findings-ux D4): the rule,
/// severity, expected-by clause, object class and attribute.
/// </summary>
internal readonly record struct ValidationGroupKey(
    string RuleId,
    ValidationSeverity Severity,
    string? ExpectedBy,
    string? FeatureType,
    string? Attribute)
{
    /// <summary>The key of <paramref name="finding"/>.</summary>
    public static ValidationGroupKey Of(ValidationFinding finding) =>
        new(finding.RuleId, finding.Severity, finding.ExpectedBy, finding.FeatureType, finding.Attribute);
}

/// <summary>
/// One severity filter in the Validation tab's toolbar (D7): its glyph, its
/// count and whether its findings are shown. Hidden when there are none.
/// The count never changes with the filters (D3).
/// </summary>
internal sealed class ValidationSeverityToggle : ViewModelBase
{
    private readonly Action _changed;
    private bool _isOn = true;
    private int _count;

    public ValidationSeverityToggle(ValidationSeverityKind kind, Action changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        Kind = kind;
        _changed = changed;
        Tooltip = string.Format(CultureInfo.CurrentCulture, Strings.Tooltip_ValidationSeverityToggleFormat, ValidationSeverityKinds.Word(kind));
    }

    /// <summary>The findings this toggle shows or hides.</summary>
    public ValidationSeverityKind Kind { get; }

    /// <summary>The glyph's name (FluentIcons).</summary>
    public string Icon => Kind switch
    {
        ValidationSeverityKind.Critical => "ShieldError",
        ValidationSeverityKind.Error => "ErrorCircle",
        ValidationSeverityKind.Warning => "Warning",
        ValidationSeverityKind.Info => "Info",
        _ => "CheckmarkCircle",
    };

    /// <summary>Bound to the glyph's <c>Classes.Critical</c>.</summary>
    public bool IsCritical => Kind == ValidationSeverityKind.Critical;

    /// <summary>Bound to the glyph's <c>Classes.Error</c>.</summary>
    public bool IsError => Kind == ValidationSeverityKind.Error;

    /// <summary>Bound to the glyph's <c>Classes.Warning</c>.</summary>
    public bool IsWarning => Kind == ValidationSeverityKind.Warning;

    /// <summary>Bound to the glyph's <c>Classes.Info</c>.</summary>
    public bool IsInfo => Kind == ValidationSeverityKind.Info;

    /// <summary>Bound to the glyph's <c>Classes.Expected</c>.</summary>
    public bool IsExpected => Kind == ValidationSeverityKind.Expected;

    /// <summary>"Show or hide critical findings".</summary>
    public string Tooltip { get; }

    /// <summary>The number of findings of this kind in the dataset.</summary>
    public int Count
    {
        get => _count;
        set
        {
            if (SetProperty(ref _count, value))
            {
                OnPropertyChanged(nameof(IsVisible));
                OnPropertyChanged(nameof(Name));
            }
        }
    }

    /// <summary>Whether there is anything to show or hide.</summary>
    public bool IsVisible => _count > 0;

    /// <summary>The accessible name, e.g. "Critical, 101".</summary>
    public string Name => string.Format(CultureInfo.CurrentCulture, Strings.Label_ValidationSeverityToggleFormat,
        ValidationSeverityKinds.Label(Kind), _count);

    /// <summary>Whether this kind's findings are shown.</summary>
    public bool IsOn
    {
        get => _isOn;
        set
        {
            if (SetProperty(ref _isOn, value))
                _changed();
        }
    }

    /// <summary>Turns the toggle on without re-filtering (Clear filters re-filters once).</summary>
    internal void Reset()
    {
        if (!_isOn)
        {
            _isOn = true;
            OnPropertyChanged(nameof(IsOn));
        }
    }
}

/// <summary>
/// A kind of finding (D4): the findings sharing a <see cref="ValidationGroupKey"/>,
/// with the title the list shows for them (D5).
/// </summary>
internal sealed class ValidationGroup
{
    public ValidationGroup(ValidationGroupKey key, IReadOnlyList<ValidationFindingViewModel> findings, ValidationRuleInfo? rule)
    {
        ArgumentNullException.ThrowIfNull(findings);
        if (findings.Count == 0)
            throw new ArgumentException("A group has at least one finding.", nameof(findings));
        Key = key;
        Findings = findings;
        Rule = rule;
        Kind = ValidationSeverityKinds.Of(findings[0].Finding);
        EnglishDescription = string.IsNullOrWhiteSpace(rule?.Description) ? null : rule.Description;
        Description = rule is null || EnglishDescription is null ? null : LocalizedText.Of(RuleTitles.Of(rule));
        Title = Description ?? string.Format(CultureInfo.CurrentCulture, Strings.Validation_ExampleFormat, findings[0].Message);
        ClassText = string.Join(" · ", new[] { key.FeatureType, key.Attribute }.Where(s => !string.IsNullOrEmpty(s)));
    }

    public ValidationGroupKey Key { get; }

    /// <summary>The findings that <paramref name="query"/> leaves, in report order.</summary>
    public IReadOnlyList<ValidationFindingViewModel> Matching(ValidationSearchQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        return query.IsEmpty ? Findings : [.. Findings.Where(f => query.Matches(f.Finding, f.Message, Title, EnglishDescription))];
    }

    /// <summary>The group's findings, in report order.</summary>
    public IReadOnlyList<ValidationFindingViewModel> Findings { get; }

    /// <summary>The rule that emitted them, when the report has it.</summary>
    public ValidationRuleInfo? Rule { get; }

    public ValidationSeverityKind Kind { get; }

    /// <summary>The rule's own description, in the UI's language; null when it has none.</summary>
    public string? Description { get; }

    /// <summary>The description in English, to search for and to look up; null when the rule has none.</summary>
    public string? EnglishDescription { get; }

    /// <summary>The description, or "For example: {first message}" (D5).</summary>
    public string Title { get; }

    /// <summary>"LNDRGN · CATLND", or empty when the findings carry neither.</summary>
    public string ClassText { get; }

    /// <summary>
    /// Groups <paramref name="findings"/> by <see cref="ValidationGroupKey"/>
    /// and orders them (D4): Critical, Error, Warning, Info, then expected;
    /// within each, largest first, then rule id, class and attribute.
    /// </summary>
    public static IReadOnlyList<ValidationGroup> Build(
        IReadOnlyList<ValidationFindingViewModel> findings,
        IReadOnlyList<ValidationRuleInfo> rules)
    {
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentNullException.ThrowIfNull(rules);
        var rulesById = new Dictionary<string, ValidationRuleInfo>(StringComparer.Ordinal);
        foreach (var rule in rules)
            rulesById.TryAdd(rule.RuleId, rule);

        var byKey = new Dictionary<ValidationGroupKey, List<ValidationFindingViewModel>>();
        foreach (var finding in findings)
        {
            var key = ValidationGroupKey.Of(finding.Finding);
            if (!byKey.TryGetValue(key, out var members))
                byKey[key] = members = [];
            members.Add(finding);
        }

        return byKey
            .Select(p => new ValidationGroup(p.Key, p.Value, rulesById.GetValueOrDefault(p.Key.RuleId)))
            .OrderBy(g => g.Kind)
            .ThenByDescending(g => g.Findings.Count)
            .ThenBy(g => g.Key.RuleId, StringComparer.Ordinal)
            .ThenBy(g => g.Key.FeatureType, StringComparer.Ordinal)
            .ThenBy(g => g.Key.Attribute, StringComparer.Ordinal)
            .ToArray();
    }
}

/// <summary>A row of the Validation tab's flat list (D18): a group, or a finding of an open group.</summary>
internal abstract class ValidationRowViewModel : ViewModelBase
{
    /// <summary>The finding whose severity the row's glyph shows.</summary>
    public abstract ValidationFindingViewModel Representative { get; }

    /// <summary>The row's accessible name (D17).</summary>
    public abstract string AccessibleName { get; }

    /// <summary>True for a group row (including a group of one).</summary>
    public abstract bool IsGroupRow { get; }

    /// <summary>True for a finding row inside an open group.</summary>
    public bool IsFindingRow => !IsGroupRow;

    /// <summary>The severity glyph's name.</summary>
    public string SeverityIcon => Representative.SeverityIcon;

    /// <summary>Bound to the glyph's <c>Classes.Critical</c>.</summary>
    public bool IsCritical => Representative.IsCritical;

    /// <summary>Bound to the glyph's <c>Classes.Error</c>.</summary>
    public bool IsError => Representative.IsError;

    /// <summary>Bound to the glyph's <c>Classes.Warning</c>.</summary>
    public bool IsWarning => Representative.IsWarning;

    /// <summary>Bound to the glyph's <c>Classes.Info</c>.</summary>
    public bool IsInfo => Representative.IsInfo;

    /// <summary>Bound to the glyph's <c>Classes.Expected</c>.</summary>
    public bool IsExpected => Representative.IsExpected;

    /// <summary>The severity's label, for the glyph's tooltip.</summary>
    public string SeverityLabel => Representative.SeverityLabel;
}

/// <summary>
/// A group's row (D4, D5): chevron, glyph, title, class and attribute, rule id
/// and count. A group of one is the finding itself: its message, no chevron
/// and no count, and a pin when it has a location.
/// </summary>
internal sealed class ValidationGroupRowViewModel : ValidationRowViewModel
{
    private readonly Action<ValidationGroupRowViewModel, bool> _setExpanded;
    private readonly Dictionary<ValidationFindingViewModel, ValidationFindingRowViewModel> _rows = [];
    private IReadOnlyList<ValidationFindingViewModel> _visible;
    private bool _isExpanded;

    public ValidationGroupRowViewModel(ValidationGroup group, Action<ValidationGroupRowViewModel, bool> setExpanded)
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(setExpanded);
        Group = group;
        _setExpanded = setExpanded;
        _visible = group.Findings;
        ToggleCommand = new RelayCommand(() => _setExpanded(this, !_isExpanded), () => IsExpandable);
    }

    public ValidationGroup Group { get; }

    public override ValidationFindingViewModel Representative => Group.Findings[0];

    public override bool IsGroupRow => true;

    /// <summary>True for a group of one finding, shown as the finding itself.</summary>
    public bool IsSingle => Group.Findings.Count == 1;

    /// <summary>True when the row opens to show its findings.</summary>
    public bool IsExpandable => !IsSingle;

    /// <summary>The finding of a group of one; otherwise null.</summary>
    public ValidationFindingViewModel? Single => IsSingle ? Group.Findings[0] : null;

    /// <summary>The group's title, or a single finding's message.</summary>
    public string Title => IsSingle ? Group.Findings[0].Message : Group.Title;

    /// <summary>"LNDRGN · CATLND" for a group of several; empty otherwise.</summary>
    public string ClassText => IsSingle ? string.Empty : Group.ClassText;

    /// <summary>True when <see cref="ClassText"/> has text.</summary>
    public bool HasClassText => ClassText.Length > 0;

    public string RuleId => Group.Key.RuleId;

    /// <summary>A group of one's pin: it has a location (D11).</summary>
    public bool HasLocation => IsSingle && Group.Findings[0].HasSpatialLocation;

    /// <summary>The findings that pass the filters.</summary>
    public IReadOnlyList<ValidationFindingViewModel> VisibleFindings => _visible;

    /// <summary>"50", or "3 of 14" while the filters hide some (D9); empty for a group of one.</summary>
    public string CountText => IsSingle
        ? string.Empty
        : _visible.Count == Group.Findings.Count
            ? Group.Findings.Count.ToString(CultureInfo.CurrentCulture)
            : string.Format(CultureInfo.CurrentCulture, Strings.Validation_GroupPartialFormat, _visible.Count, Group.Findings.Count);

    /// <summary>Whether the group shows its findings.</summary>
    public bool IsExpanded
    {
        get => _isExpanded;
        internal set => SetProperty(ref _isExpanded, value);
    }

    /// <summary>Opens or closes the group (the chevron).</summary>
    public IRelayCommand ToggleCommand { get; }

    /// <summary>Opens the group (Right, and the expand pattern).</summary>
    public void Expand() => _setExpanded(this, true);

    /// <summary>Closes the group (Left, and the expand pattern).</summary>
    public void Collapse() => _setExpanded(this, false);

    public override string AccessibleName => IsSingle
        ? string.Format(CultureInfo.CurrentCulture, Strings.Label_ValidationFindingFormat, SeverityLabel, Title)
        : HasClassText
            ? Strings.Label_ValidationGroup.Format(_visible.Count, SeverityLabel, Title, ClassText.Replace(" · ", " ", StringComparison.Ordinal))
            : Strings.Label_ValidationGroupNoClass.Format(_visible.Count, SeverityLabel, Title);

    /// <summary>The row of one of the group's findings, made the first time it's shown (D18).</summary>
    internal ValidationFindingRowViewModel RowFor(ValidationFindingViewModel finding)
    {
        if (!_rows.TryGetValue(finding, out var row))
            _rows[finding] = row = new ValidationFindingRowViewModel(finding, this);
        return row;
    }

    internal void SetVisible(IReadOnlyList<ValidationFindingViewModel> visible)
    {
        if (ReferenceEquals(_visible, visible))
            return;
        var changed = _visible.Count != visible.Count;
        _visible = visible;
        if (changed)
        {
            OnPropertyChanged(nameof(CountText));
            OnPropertyChanged(nameof(AccessibleName));
        }
    }
}

/// <summary>
/// A finding's row in an open group (D13): its feature id, then its message,
/// muted and trimmed; or its message when it has no feature. A pin when it has
/// a location (D11).
/// </summary>
internal sealed class ValidationFindingRowViewModel : ValidationRowViewModel
{
    public ValidationFindingRowViewModel(ValidationFindingViewModel finding, ValidationGroupRowViewModel group)
    {
        ArgumentNullException.ThrowIfNull(finding);
        ArgumentNullException.ThrowIfNull(group);
        Finding = finding;
        Group = group;
    }

    public ValidationFindingViewModel Finding { get; }

    /// <summary>The group the row belongs to.</summary>
    public ValidationGroupRowViewModel Group { get; }

    public override ValidationFindingViewModel Representative => Finding;

    public override bool IsGroupRow => false;

    /// <summary>The feature id, or the message for a finding with no feature.</summary>
    public string Lead => Finding.Finding.RelatedFeatureId is { Length: > 0 } id ? id : Finding.Message;

    /// <summary>The message after the feature id; empty when <see cref="Lead"/> is the message.</summary>
    public string Muted => Finding.Finding.RelatedFeatureId is { Length: > 0 } ? Finding.Message : string.Empty;

    /// <summary>True when <see cref="Muted"/> has text.</summary>
    public bool HasMuted => Muted.Length > 0;

    /// <summary>The pin: the finding has a location (D11).</summary>
    public bool HasLocation => Finding.HasSpatialLocation;

    public override string AccessibleName => HasMuted
        ? string.Format(CultureInfo.CurrentCulture, Strings.Label_ValidationFindingFormat, Lead, Muted)
        : string.Format(CultureInfo.CurrentCulture, Strings.Label_ValidationFindingFormat, SeverityLabel, Lead);
}

/// <summary>One labelled line in the details pane (D13), e.g. Class: LNDRGN.</summary>
internal sealed record ValidationDetailField(string Label, string Value);

/// <summary>
/// The details pane's content for the selected row (D13): the severity and
/// rule id, the rule's description, the message, the fields, and the location.
/// </summary>
internal sealed class ValidationDetailsViewModel
{
    private ValidationDetailsViewModel(ValidationRowViewModel row, ValidationGroup group, ValidationFindingViewModel? finding)
    {
        Representative = row.Representative;
        HeaderText = string.Format(CultureInfo.CurrentCulture, Strings.Validation_DetailsHeaderFormat,
            row.Representative.SeverityLabel, group.Key.RuleId);
        Description = group.Description ?? string.Empty;
        IsFinding = finding is not null;

        List<ValidationDetailField> fields = [];
        if (finding is not null)
        {
            var f = finding.Finding;
            Message = finding.Message;
            Add(fields, Strings.Validation_Field_Feature, f.RelatedFeatureId);
            Add(fields, Strings.Validation_Field_Class, f.FeatureType);
            Add(fields, Strings.Validation_Field_Attribute, f.Attribute);
            if (ValidationCopyText.PositionOf(f) is { } position)
                Add(fields, Strings.Validation_Field_Position, LatLonFormatter.Format(position.Latitude, position.Longitude));
            CanZoom = finding.HasSpatialLocation;
            LocationNote = CanZoom ? string.Empty : Strings.Validation_NoLocation;
        }
        else
        {
            Message = Strings.Validation_FindingCount.Format(group.Findings.Count);
            Add(fields, Strings.Validation_Field_Class, group.Key.FeatureType);
            Add(fields, Strings.Validation_Field_Attribute, group.Key.Attribute);
            var located = group.Findings.Count(x => x.HasSpatialLocation);
            CanZoom = located > 0;
            LocationNote = located == 0
                ? Strings.Validation_GroupNoLocation
                : located < group.Findings.Count
                    ? string.Format(CultureInfo.CurrentCulture, Strings.Validation_GroupSomeLocatedFormat, located, group.Findings.Count)
                    : string.Empty;
        }
        if (group.Rule?.SourceCheck is { } check)
        {
            Add(fields, Strings.Validation_Field_Check, check.Clause is { Length: > 0 } clause
                ? string.Format(CultureInfo.CurrentCulture, Strings.Validation_CheckWithClauseFormat, check, clause)
                : check.ToString());
        }
        Add(fields, Strings.Validation_Field_ExpectedBy, group.Key.ExpectedBy);
        if (group.EnglishDescription != group.Description)
            Add(fields, Strings.Validation_Field_EnglishTitle, group.EnglishDescription);
        Add(fields, Strings.Validation_Field_EnglishMessage, finding?.EnglishMessage);
        Fields = fields;
        ZoomText = IsFinding ? Strings.Validation_ZoomTo : Strings.Validation_ZoomToAll;
        ZoomTooltip = IsFinding ? Strings.Tooltip_ValidationZoomTo : Strings.Tooltip_ValidationZoomToAll;
        CopyText = IsFinding ? Strings.Validation_CopyFinding : Strings.Validation_CopyGroup;
    }

    /// <summary>Details of <paramref name="row"/>; null for no row.</summary>
    public static ValidationDetailsViewModel? For(ValidationRowViewModel? row) => row switch
    {
        ValidationFindingRowViewModel f => new ValidationDetailsViewModel(row, f.Group.Group, f.Finding),
        ValidationGroupRowViewModel g => new ValidationDetailsViewModel(row, g.Group, g.Single),
        _ => null,
    };

    /// <summary>The finding whose glyph the header shows.</summary>
    public ValidationFindingViewModel Representative { get; }

    /// <summary>"Critical · S58-507".</summary>
    public string HeaderText { get; }

    /// <summary>The rule's description; empty when it has none.</summary>
    public string Description { get; }

    public bool HasDescription => Description.Length > 0;

    /// <summary>The full message, or a group's "{n} findings".</summary>
    public string Message { get; }

    /// <summary>True for a finding, false for a group.</summary>
    public bool IsFinding { get; }

    public IReadOnlyList<ValidationDetailField> Fields { get; }

    /// <summary>Whether Zoom to (or Zoom to all) has somewhere to go.</summary>
    public bool CanZoom { get; }

    /// <summary>"This finding has no location." and the like; empty when there's nothing to say.</summary>
    public string LocationNote { get; }

    public bool HasLocationNote => LocationNote.Length > 0;

    /// <summary>"Zoom to" or "Zoom to all".</summary>
    public string ZoomText { get; }

    public string ZoomTooltip { get; }

    /// <summary>"Copy finding" or "Copy group".</summary>
    public string CopyText { get; }

    private static void Add(List<ValidationDetailField> fields, string label, string? value)
    {
        if (!string.IsNullOrEmpty(value))
            fields.Add(new ValidationDetailField(label, value));
    }
}

/// <summary>The tab-separated text that Copy finding, Copy group and Copy all give (D19).</summary>
internal static class ValidationCopyText
{
    /// <summary>A header row, then one row per finding.</summary>
    public static string Of(IEnumerable<ValidationFindingViewModel> findings)
    {
        ArgumentNullException.ThrowIfNull(findings);
        var builder = new System.Text.StringBuilder();
        builder.Append(Strings.Validation_CopyHeader).Append('\n');
        foreach (var finding in findings)
        {
            var f = finding.Finding;
            var position = PositionOf(f);
            builder.Append(Clean(finding.SeverityLabel)).Append('\t')
                .Append(Clean(f.RuleId)).Append('\t')
                .Append(Clean(f.FeatureType)).Append('\t')
                .Append(Clean(f.Attribute)).Append('\t')
                .Append(Clean(f.RelatedFeatureId)).Append('\t')
                .Append(position is { } p ? p.Latitude.ToString("0.######", CultureInfo.InvariantCulture) : string.Empty).Append('\t')
                .Append(position is { } q ? q.Longitude.ToString("0.######", CultureInfo.InvariantCulture) : string.Empty).Append('\t')
                .Append(Clean(finding.Message)).Append('\n');
        }
        return builder.ToString();
    }

    /// <summary>The finding's point, or its bounding box's centre; null without a location.</summary>
    public static EncDotNet.S100.DataModel.GeoPosition? PositionOf(ValidationFinding finding)
    {
        if (finding.Point is { } point)
            return point;
        if (finding.BoundingBox is { } box)
        {
            return new EncDotNet.S100.DataModel.GeoPosition(
                (box.SouthLatitude + box.NorthLatitude) / 2,
                (box.WestLongitude + box.EastLongitude) / 2);
        }
        return null;
    }

    private static string Clean(string? value) =>
        value is null ? string.Empty : value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
}
