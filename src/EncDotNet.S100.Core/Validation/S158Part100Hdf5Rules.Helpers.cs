using System.Globalization;
using System.Text.RegularExpressions;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Pipelines;
using static EncDotNet.S100.Validation.S158Part100Hdf5View;

namespace EncDotNet.S100.Validation;

/// <content>The helpers the rules share.</content>
public static partial class S158Part100Hdf5Rules
{
    /// <summary>
    /// A problem in a group. <paramref name="Subject"/> is the attribute,
    /// dataset or component it is about; problems with the same subject in an
    /// instance's values groups are reported as one.
    /// </summary>
    private readonly record struct Problem(string? Subject, ValidationMessage Description);

    private readonly record struct RuleContext(string RuleId, ValidationSeverity Severity)
    {
        public ValidationFinding Finding(
            GroupView group, ValidationMessage problem, string? subject = null, BoundingBox? bounds = null, int otherGroups = 0) => ValidationFinding.Create(
            RuleId,
            Severity,
            otherGroups switch
            {
                0 => (ValidationMessage)$"{group.Path}: {problem}.",
                1 => $"{group.Path}: {problem} (1 other values group has this problem).",
                _ => $"{group.Path}: {problem} ({otherGroups} other values groups have this problem).",
            }) with
            {
                RelatedFeatureId = group.Path,
                FeatureType = group.FeatureCode,
                Attribute = subject,
                BoundingBox = bounds,
            };
    }

    private readonly record struct AttributeTable(ContainerView Container, IReadOnlyList<Hdf5TypeMember> Columns, IReadOnlyList<double> Identifiers);

    private static IValidationRule<S158Part100Hdf5View> Check(
        string checkId,
        string description,
        Func<S158Part100Hdf5View, RuleContext, ValidationContext, IEnumerable<ValidationFinding>> evaluate,
        bool everyEdition = false)
    {
        var check = S158Part100Checks.Get(checkId);
        var rule = new RuleContext(check.RuleId, check.Severity);
        return ValidationRuleBuilder.RuleFor<S158Part100Hdf5View>(check.RuleId)
            .WithDescription(description)
            .WithSeverity(check.Severity)
            .WithSourceCheck(check.ToReference())
            .Yield((view, context) => everyEdition || !view.IsOlderEdition ? evaluate(view, rule, context) : [])
            .Build();
    }

    /// <summary>
    /// Evaluates each values group of an instance and reports each kind of
    /// problem once, about the first group with it.
    /// </summary>
    private static List<ValidationFinding> PerValuesGroup(
        RuleContext rule, InstanceView instance, Func<ValuesGroupView, IEnumerable<Problem>> evaluate, BoundingBox? bounds = null)
    {
        var first = new Dictionary<string, (ValuesGroupView Group, Problem Problem, int Others)>(StringComparer.Ordinal);
        foreach (var group in instance.ValuesGroups)
        {
            foreach (var bySubject in evaluate(group).GroupBy(p => p.Subject ?? string.Empty, StringComparer.Ordinal))
            {
                first[bySubject.Key] = first.TryGetValue(bySubject.Key, out var known)
                    ? known with { Others = known.Others + 1 }
                    : (group, bySubject.First(), 0);
            }
        }

        return [.. first.Values.Select(f => rule.Finding(
            f.Group,
            f.Problem.Description,
            f.Problem.Subject,
            bounds,
            f.Others))];
    }

    /// <summary>Every group but the values groups.</summary>
    private static IEnumerable<GroupView> Groups(S158Part100Hdf5View view)
    {
        yield return view.Root;
        if (view.FeatureInformation is { } information)
        {
            yield return information;
        }

        foreach (var container in view.Containers)
        {
            yield return container;
            foreach (var instance in container.Instances)
            {
                yield return instance;
                foreach (var group in new[] { instance.Positioning, instance.Tiling, instance.Indexes }.OfType<GroupView>())
                {
                    yield return group;
                }
            }
        }
    }

    private static IEnumerable<(InstanceView Instance, GroupView Positioning)> PositioningGroups(S158Part100Hdf5View view)
    {
        foreach (var instance in view.Instances)
        {
            if (instance.Positioning is { } positioning)
            {
                yield return (instance, positioning);
            }
        }
    }

    // ── Attributes ──────────────────────────────────────────────────────

    private static IEnumerable<Problem> Datatypes(GroupView group)
    {
        foreach (var name in group.AttributeNames)
        {
            if (group.TypeOf(name) is { } type && Disallowed(type) is { } reason)
            {
                yield return new Problem(name, $"attribute {name} is {reason}, which S-100 doesn't allow");
            }
        }

        foreach (var name in group.Group.DatasetNames.Order(StringComparer.Ordinal))
        {
            if (group.Group.TryGetDatasetType(name) is { } type && !(name == "gridIndex" && type.Class == Hdf5TypeClass.Bitfield) && Disallowed(type) is { } reason)
            {
                yield return new Problem(name, $"dataset {name} is {reason}, which S-100 doesn't allow");
            }
        }
    }

    // Table 10c-1.
    private static ValidationMessage? Disallowed(Hdf5TypeInfo type) => type.Class switch
    {
        Hdf5TypeClass.Integer when type.Size is not (1 or 2 or 4) => $"a {type.Size * 8}-bit integer",
        Hdf5TypeClass.Float when type.Size is not (4 or 8) => $"a {type.Size * 8}-bit float",
        Hdf5TypeClass.Enumeration when type.IsSigned == true => $"an enumeration over a signed {type.Size * 8}-bit integer",
        Hdf5TypeClass.Enumeration when type.Size is not (1 or 2) => $"an enumeration over a {type.Size * 8}-bit integer",
        Hdf5TypeClass.Compound => type.Members
            .Select(m => Disallowed(m.Type) is { } reason ? (ValidationMessage)$"a compound whose component '{m.Name}' is {reason}" : null)
            .FirstOrDefault(r => r is not null),
        Hdf5TypeClass.Bitfield => $"a bit field",
        Hdf5TypeClass.Other => $"of another HDF5 class",
        _ => null,
    };

    private static IEnumerable<Problem> Unknown(GroupView group, IEnumerable<string> known)
    {
        var names = known.ToHashSet(StringComparer.Ordinal);
        return group.AttributeNames.Where(a => !names.Contains(a))
            .Select(a => new Problem(a, WithCaseHint($"attribute '{a}' isn't defined for this group", a, names)));
    }

    private static IEnumerable<Problem> MissingAttributes(GroupView group, int? dataCodingFormat) => group.AttributeRules.Values
        .Where(r => r.MandatoryFor(dataCodingFormat, group.Group) && !group.Has(r.Name))
        .Select(r => new Problem(r.Name, $"there is no attribute {r.Name}"));

    private static IEnumerable<Problem> MismatchedTypes(GroupView group)
    {
        foreach (var name in group.AttributeNames)
        {
            if (group.AttributeRules.TryGetValue(name, out var rule) && group.TypeOf(name) is { } type && !Matches(rule, type))
            {
                yield return new Problem(name, $"attribute {name} is {Describe(type)}; it must be {Describe(rule)}");
            }
        }
    }

    private static bool Matches(Hdf5AttributeRule rule, Hdf5TypeInfo type)
    {
        if (type.Class == Hdf5TypeClass.Enumeration && rule.AcceptsEnumeration)
        {
            return true;
        }

        return type.Class == rule.Class
            && (rule.Size is null || type.Size == rule.Size)
            && (rule.IsSigned is null || type.IsSigned == rule.IsSigned);
    }

    private static ValidationMessage Describe(Hdf5TypeInfo type) => type.Class switch
    {
        Hdf5TypeClass.Integer when type.IsSigned == false => $"a {type.Size * 8}-bit unsigned integer",
        Hdf5TypeClass.Integer => $"a {type.Size * 8}-bit signed integer",
        Hdf5TypeClass.Float => $"a {type.Size * 8}-bit float",
        Hdf5TypeClass.String => $"a string",
        Hdf5TypeClass.Enumeration => $"an enumeration",
        Hdf5TypeClass.Compound => $"a compound",
        Hdf5TypeClass.Bitfield => $"a bit field",
        _ => $"of another HDF5 class",
    };

    private static ValidationMessage Describe(Hdf5AttributeRule rule) => (rule.Class, rule.Size * 8, rule.IsSigned) switch
    {
        (Hdf5TypeClass.Integer, { } bits, true) => (ValidationMessage)$"an integer ({bits}-bit signed)",
        (Hdf5TypeClass.Integer, { } bits, false) => $"an integer ({bits}-bit unsigned)",
        (Hdf5TypeClass.Integer, { } bits, null) => $"an integer ({bits}-bit)",
        (Hdf5TypeClass.Integer, null, true) => $"an integer (signed)",
        (Hdf5TypeClass.Integer, null, false) => $"an integer (unsigned)",
        (Hdf5TypeClass.Integer, null, null) => $"an integer",
        (Hdf5TypeClass.Float, { } bits, _) => $"a {bits}-bit float",
        (Hdf5TypeClass.Float, null, _) => $"a float",
        (Hdf5TypeClass.String, _, _) => $"a string",
        (Hdf5TypeClass.Enumeration, _, _) => $"an enumeration",
        (Hdf5TypeClass.Compound, _, _) => $"a compound",
        (Hdf5TypeClass.Bitfield, _, _) => $"a bit field",
        _ => $"of another HDF5 class",
    };

    /// <summary>The attributes whose value the group's rules don't allow. An attribute of the wrong type is left to the type checks.</summary>
    private static IEnumerable<Problem> InvalidValues(GroupView group)
    {
        foreach (var name in group.AttributeNames)
        {
            if (group.AttributeRules.TryGetValue(name, out var rule) && InvalidValue(group, rule) is { } problem)
            {
                yield return new Problem(name, problem);
            }
        }
    }

    private static ValidationMessage? InvalidValue(GroupView group, Hdf5AttributeRule rule)
    {
        if (rule.Class == Hdf5TypeClass.String)
        {
            return group.Text(rule.Name) is { } text ? InvalidText(text, rule) : null;
        }

        if (group.Number(rule.Name) is not { } number || number == rule.UnknownValue)
        {
            return null;
        }

        if (!double.IsFinite(number))
        {
            return $"{rule.Name} is {number:0.########}, not a finite number";
        }

        if (rule.AllowedValues is { } allowed && !allowed.Any(v => v == number))
        {
            return $"{rule.Name} is {number:0.########}; it must be {ValidationMessage.AnyOf(allowed)}";
        }

        if (number < rule.Minimum)
        {
            return rule.UnknownValue is { } none
                ? (ValidationMessage)$"{rule.Name} is {number:0.########}; it must be at least {rule.Minimum.Value:0.########} (or {none:0.########} when unknown)"
                : $"{rule.Name} is {number:0.########}; it must be at least {rule.Minimum.Value:0.########}";
        }

        if (number > rule.Maximum)
        {
            return rule.UnknownValue is { } none
                ? (ValidationMessage)$"{rule.Name} is {number:0.########}; it must be at most {rule.Maximum.Value:0.########} (or {none:0.########} when unknown)"
                : $"{rule.Name} is {number:0.########}; it must be at most {rule.Maximum.Value:0.########}";
        }

        return null;
    }

    private static ValidationMessage? InvalidText(string text, Hdf5AttributeRule rule)
    {
        if (rule.RequiredText is { } required)
        {
            return text == required ? null : (ValidationMessage)$"{rule.Name} is '{text}'; it must be '{required}'";
        }

        if (text.Length == 0)
        {
            return rule.IsMandatory ? (ValidationMessage)$"{rule.Name} is empty" : null;
        }

        return rule.Format switch
        {
            Hdf5TextFormat.Date when !(BasicDate().IsMatch(text) && Iso8601Text.IsCalendarDate(text)) =>
                (ValidationMessage)$"{rule.Name} is '{text}', not a date as YYYYMMDD",
            Hdf5TextFormat.Time when !(BasicTime().IsMatch(text) && Iso8601Text.IsTimeOfDay(text)) =>
                $"{rule.Name} is '{text}', not a time as hhmmss with an optional Z or offset",
            Hdf5TextFormat.DateTime when !(BasicDateTime().IsMatch(text) && Iso8601Text.TryParseDateOrDateTime(text, out _)) =>
                $"{rule.Name} is '{text}', not a date-time as YYYYMMDDThhmmss with an optional Z or offset",
            Hdf5TextFormat.Duration when !Duration().IsMatch(text) =>
                $"{rule.Name} is '{text}', not an ISO 8601 duration",
            Hdf5TextFormat.HttpUrl when !(Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)) =>
                $"{rule.Name} is '{text}', not an http or https URL",
            _ => null,
        };
    }

    private static IEnumerable<Problem> InvalidVerticalDatum(Hdf5ProductProfile profile, GroupView group, GroupView root)
    {
        if (group.Integer("verticalDatum") is not { } datum)
        {
            yield break;
        }

        if ((group.Integer("verticalDatumReference") ?? root.Integer("verticalDatumReference")) == 2)
        {
            if (datum <= 0)
            {
                yield return new Problem("verticalDatum", $"verticalDatum is {datum}, not an EPSG code (verticalDatumReference is 2)");
            }
        }
        else if (!profile.VerticalDatums.Contains(datum))
        {
            yield return new Problem("verticalDatum", $"verticalDatum is {datum}, which isn't a vertical datum {profile.Product} allows");
        }
    }

    private static IEnumerable<Problem> Unordered(ContainerView container) => Unordered(container, container.Feature);

    private static IEnumerable<Problem> Unordered(GroupView group, Hdf5FeatureProfile? feature)
    {
        foreach (var (minimumName, maximumName) in feature?.OrderedAttributes ?? [])
        {
            if (group.Number(minimumName) is { } minimum && group.Number(maximumName) is { } maximum
                && minimum > maximum && !IsPlaceholder(minimum, minimumName) && !IsPlaceholder(maximum, maximumName))
            {
                yield return new Problem(minimumName, $"{minimumName} {minimum:0.########} is greater than {maximumName} {maximum:0.########}");
            }
        }

        bool IsPlaceholder(double value, string name) =>
            (group.AttributeRules.TryGetValue(name, out var rule) && value == rule.UnknownValue)
            || (feature?.Attributes.Any(a => a.FillValue == value) ?? false);
    }

    private static IEnumerable<Problem> ReversedTimes(GroupView group, string startName, string endName)
    {
        if (Iso8601Text.TryParseDateOrDateTime(group.Text(startName), out var start)
            && Iso8601Text.TryParseDateOrDateTime(group.Text(endName), out var end) && start > end)
        {
            yield return new Problem(startName, $"{startName} {group.Text(startName)} is later than {endName} {group.Text(endName)}");
        }
    }

    private static IEnumerable<Problem> NotPositive(GroupView group)
    {
        if (group.Integer("timeRecordInterval") is <= 0 and var interval)
        {
            yield return new Problem("timeRecordInterval", $"timeRecordInterval is {interval}; it must be greater than 0");
        }
    }

    private static IEnumerable<Problem> BadReferences(GroupView group) => group.AttributeNames
        .Select(a => (Name: a, Text: group.Text(a)))
        .Where(a => a.Text is not null && a.Text.StartsWith("extObjRef", StringComparison.OrdinalIgnoreCase) && !ExternalReference().IsMatch(a.Text))
        .Select(a => new Problem(a.Name, $"{a.Name} is '{a.Text}', not extObjRef:<fileName>:<recordIdentifier>"));

    // ── Group_F ─────────────────────────────────────────────────────────

    private static IEnumerable<string> DescribedAttributes(FeatureInformationView information, string feature) =>
        (information.Description(feature) ?? []).Select(r => r.GetValueOrDefault("code")).OfType<string>();

    private static IEnumerable<(FeatureInformationView Information, string Feature, IReadOnlyDictionary<string, string> Row)> DescriptionRows(S158Part100Hdf5View view)
    {
        if (view.FeatureInformation is not { } information)
        {
            yield break;
        }

        foreach (var name in information.Group.DatasetNames.Where(n => n != "featureCode").Order(StringComparer.Ordinal))
        {
            foreach (var row in information.Description(name) ?? [])
            {
                yield return (information, name, row);
            }
        }
    }

    private static IEnumerable<ValidationFinding> Undescribed(
        S158Part100Hdf5View view,
        RuleContext rule,
        Func<Hdf5FeatureProfile, IReadOnlySet<string>, IEnumerable<Hdf5FeatureAttribute>> attributes,
        Func<string, string, ValidationMessage> problem)
    {
        if (view.FeatureInformation is not { } information)
        {
            yield break;
        }

        foreach (var feature in view.Profile.Features.Where(f => information.Description(f.Code) is not null))
        {
            var described = DescribedAttributes(information, feature.Code).ToHashSet(StringComparer.Ordinal);
            var used = view.KnownContainers.Where(c => c.Name == feature.Code)
                .SelectMany(c => c.Instances).SelectMany(i => i.ValuesGroups).SelectMany(Components).Select(c => c.Name)
                .ToHashSet(StringComparer.Ordinal);
            foreach (var attribute in attributes(feature, used).Where(a => !described.Contains(a.Code)))
            {
                yield return rule.Finding(information, problem(feature.Code, attribute.Code), attribute.Code);
            }
        }
    }

    // ── Values ──────────────────────────────────────────────────────────

    /// <summary>The components of a compound <c>values</c>; none for plain numbers.</summary>
    private static IReadOnlyList<Hdf5TypeMember> Components(ValuesGroupView group) =>
        group.ValuesType is { Class: Hdf5TypeClass.Compound } type ? type.Members : [];

    private static IEnumerable<Problem> OutOfRange(S158Part100Hdf5View view, InstanceView instance, ValuesGroupView group)
    {
        if (instance.Container.Feature is not { Attributes.Count: > 0 } feature)
        {
            yield break;
        }

        foreach (var (name, values) in group.ReadValues(feature.Attributes[0].Code))
        {
            if (feature.Attribute(name) is not { } attribute)
            {
                continue; // 100_0190
            }

            // The producer's own fill value counts too: a wrong one is 100_0207's or the product's concern.
            var declaredFill = view.FeatureInformation?.Description(feature.Code)?
                .FirstOrDefault(r => r.GetValueOrDefault("code") == name)?.GetValueOrDefault("fillValue") is { } text
                && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var fill)
                    ? fill
                    : (double?)null;
            int count = 0, firstIndex = -1;
            for (int i = 0; i < values.Length; i++)
            {
                var value = values[i];
                if (value == attribute.FillValue || value == declaredFill || InRange(value, attribute))
                {
                    continue;
                }

                if (count++ == 0)
                {
                    firstIndex = i;
                }
            }

            if (count > 0)
            {
                yield return new Problem(name,
                    count == 1
                        ? (ValidationMessage)$"{count} of {values.Length} {name} values isn't {Range(attribute)}; the first is {values[firstIndex]:0.########} {Position(group, firstIndex)}"
                        : $"{count} of {values.Length} {name} values aren't {Range(attribute)}; the first is {values[firstIndex]:0.########} {Position(group, firstIndex)}");
            }
        }
    }

    private static bool InRange(double value, Hdf5FeatureAttribute attribute) =>
        double.IsFinite(value)
        && !(value < attribute.Lower)
        && !(attribute.UpperIsExclusive ? value >= attribute.Upper : value > attribute.Upper);

    private static ValidationMessage Range(Hdf5FeatureAttribute attribute) => (attribute.Lower, attribute.Upper) switch
    {
        ({ } lower, { } upper) when attribute.UpperIsExclusive => (ValidationMessage)$"in [{lower:0.########}, {upper:0.########}) or the fill value",
        ({ } lower, { } upper) => $"in [{lower:0.########}, {upper:0.########}] or the fill value",
        ({ } lower, null) => $"at least {lower:0.########} or the fill value",
        (null, { } upper) => $"at most {upper:0.########} or the fill value",
        _ => $"finite",
    };

    private static ValidationMessage Position(ValuesGroupView group, int index) =>
        group.Group.TryGetDatasetShape("values") is { Count: 2 } shape && shape[1] > 0
            ? (ValidationMessage)$"at row {(ulong)index / shape[1]}, column {(ulong)index % shape[1]}"
            : $"at index {index}";

    private static IEnumerable<Problem> ValuesTypeProblems(S158Part100Hdf5View view, InstanceView instance, ValuesGroupView group)
    {
        if (!view.IsOlderEdition)
        {
            foreach (var problem in MismatchedTypes(group))
            {
                yield return problem;
            }
        }

        if (group.ValuesType is not { } type || instance.Container.Feature is not { } feature)
        {
            yield break; // 100_0242
        }

        if (!view.IsOlderEdition)
        {
            if (feature.HasPlainValues)
            {
                if (type.Class != Hdf5TypeClass.Integer)
                {
                    yield return new Problem("values", $"values is {Describe(type)}; {feature.Code} needs plain integers");
                }
            }
            else if (type.Class != Hdf5TypeClass.Compound)
            {
                yield return new Problem("values", $"values is {Describe(type)}, not compound records");
            }
            else
            {
                foreach (var member in type.Members)
                {
                    if (feature.Attribute(member.Name) is { } attribute && attribute.Class != member.Type.Class)
                    {
                        yield return new Problem(member.Name, $"values component {member.Name} is {Describe(member.Type)}; it must be {Describe(new Hdf5AttributeRule(member.Name, attribute.Class))}");
                    }
                }
            }
        }

        if (instance.ExpectedShape(group) is { } expected && group.Group.TryGetDatasetShape("values") is { } shape)
        {
            var reduced = instance.DataCodingFormat == 2
                && Hdf5DataOffset.IsReducedCellCentreGrid(
                    (int?)instance.EffectiveInteger("dataOffsetCode"), shape, (long)expected[0], (long)expected[^1]);
            // Older editions left the rank of the array to the producer.
            var fits = view.IsOlderEdition ? Product(shape) == Product(expected) : shape.SequenceEqual(expected);
            if (!fits && !reduced)
            {
                yield return new Problem("values shape", $"values is {Shape(shape)}, but the metadata gives {Shape(expected)}");
            }
        }
    }

    // ── Feature attribute table ─────────────────────────────────────────

    private static bool UsesFeatureTable(ContainerView container) =>
        container.DataCodingFormat == 9 || container.Instances.Any(i => i.DataCodingFormat == 9);

    /// <summary>The feature attribute tables, for the containers that use one.</summary>
    private static IEnumerable<AttributeTable> Tables(S158Part100Hdf5View view)
    {
        foreach (var container in view.KnownContainers.Where(UsesFeatureTable))
        {
            if (container.Group.TryGetDatasetType("featureAttributeTable") is not { Class: Hdf5TypeClass.Compound } type
                || type.Members.FirstOrDefault(m => TableIdentifiers.Contains(m.Name, StringComparer.Ordinal)) is not { } identifier)
            {
                continue; // 100_0211, 100_0212
            }

            yield return new AttributeTable(
                container,
                [.. type.Members.Where(m => m != identifier)],
                container.Group.TryReadCompoundMember("featureAttributeTable", identifier.Name) ?? []);
        }
    }

    private static HashSet<double> UsedIdentifiers(ContainerView container, ValuesGroupView group)
    {
        var name = container.Feature is { Attributes.Count: > 0 } feature ? feature.Attributes[0].Code : "values";
        return group.ReadValues(name).TryGetValue(name, out var values) ? [.. values] : [];
    }

    private static ValidationMessage Examples(List<double> identifiers) => identifiers.Count == 1
        ? (ValidationMessage)$"identifier {identifiers[0]:0.########}"
        : $"{identifiers.Count} identifiers (such as {string.Join(", ", identifiers.Take(3).Select(i => i.ToString("0.########", CultureInfo.InvariantCulture)))})";

    // ── Grids and extents ───────────────────────────────────────────────

    private static IEnumerable<(InstanceView Instance, Extent Extent, GridGeoreferencing Georeferencing)> InstancesWithBounds(
        S158Part100Hdf5View view, ValidationContext context)
    {
        var georeferencing = view.Georeferencing(context);
        foreach (var instance in view.Instances.Where(i => i.HasAllBounds))
        {
            if (view.ExtentOf(instance, georeferencing) is { } extent)
            {
                yield return (instance, extent, georeferencing);
            }
        }
    }

    private static IEnumerable<(InstanceView Instance, GridView Grid, Extent? Extent, GridGeoreferencing Georeferencing)> Grids(
        S158Part100Hdf5View view, ValidationContext context)
    {
        var georeferencing = view.Georeferencing(context);
        foreach (var instance in view.Instances)
        {
            if (instance.Grid is { } grid)
            {
                yield return (instance, grid, view.ExtentOf(instance, georeferencing), georeferencing);
            }
        }
    }

    /// <summary>The instance's extent in WGS 84, for a finding, when it is a real place.</summary>
    private static BoundingBox? GeographicBounds(S158Part100Hdf5View view, InstanceView instance, GridGeoreferencing georeferencing) =>
        view.ExtentOf(instance, georeferencing) is { Width: >= 0, Height: >= 0 } extent
        && georeferencing.TryGetGeographicBounds(extent.West, extent.South, extent.East, extent.North, out var bounds)
        && bounds is { SouthLatitude: >= -90, NorthLatitude: <= 90, WestLongitude: >= -180, EastLongitude: <= 180 }
            ? bounds
            : null;

    private static IReadOnlyList<(string Name, bool IsReversed)> ScanAxes(string scanDirection) =>
        [.. scanDirection.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(a => (a.TrimStart('-').Trim(), a.StartsWith('-')))];

    private static IReadOnlyList<long>? StartSequence(string text)
    {
        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        var indexes = new List<long>(parts.Length);
        foreach (var part in parts)
        {
            if (!long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
            {
                return null;
            }

            indexes.Add(index);
        }

        return indexes;
    }

    private static bool IsLongitudeAxis(string name) =>
        name.Equals("longitude", StringComparison.OrdinalIgnoreCase)
        || name.Equals("easting", StringComparison.OrdinalIgnoreCase)
        || name.Equals("x", StringComparison.OrdinalIgnoreCase);

    // ── Text ────────────────────────────────────────────────────────────

    private static bool IsProductSpecification(string text, string product) =>
        text.StartsWith($"INT.IHO.{product}.", StringComparison.Ordinal) && EditionNumber().IsMatch(text.AsSpan(product.Length + 9));

    private static bool IsNumber(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number);

    /// <summary>The problem, with the known name that differs from <paramref name="name"/> only in letter case, if there is one.</summary>
    private static ValidationMessage WithCaseHint(ValidationMessage problem, string name, IEnumerable<string> known) =>
        known.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase)) is { } match ? $"{problem} (it is '{match}' there)" : problem;

    private static ValidationMessage Shape(IReadOnlyList<ulong> dimensions) => dimensions.Count == 0
        ? (ValidationMessage)$"a single value"
        : ValidationMessage.Literal(string.Join(" × ", dimensions));

    private static ulong Product(IReadOnlyList<ulong> dimensions) => dimensions.Aggregate(1UL, (a, b) => a * b);

    [GeneratedRegex(@"^Group_([0-9]{3,9})$")]
    private static partial Regex ValuesGroupName();

    [GeneratedRegex(@"^[0-9]{8}$")]
    private static partial Regex BasicDate();

    [GeneratedRegex(@"^[0-9]{6}(\.[0-9]+)?(Z|[+-][0-9]{4})?$")]
    private static partial Regex BasicTime();

    [GeneratedRegex(@"^[0-9]{8}T[0-9]{6}(\.[0-9]+)?(Z|[+-][0-9]{4})?$")]
    private static partial Regex BasicDateTime();

    [GeneratedRegex(@"^P(?=[0-9T])([0-9]+Y)?([0-9]+M)?([0-9]+W)?([0-9]+D)?(T(?=[0-9])([0-9]+H)?([0-9]+M)?([0-9]+(\.[0-9]+)?S)?)?$")]
    private static partial Regex Duration();

    [GeneratedRegex(@"^extObjRef:[^:]+:[^:]+$")]
    private static partial Regex ExternalReference();

    [GeneratedRegex(@"^[0-9]+(\.[0-9]+)+$")]
    private static partial Regex EditionNumber();
}
