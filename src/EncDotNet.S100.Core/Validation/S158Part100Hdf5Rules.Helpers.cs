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
    private readonly record struct Problem(string? Subject, string Description);

    private readonly record struct RuleContext(string RuleId, ValidationSeverity Severity)
    {
        public ValidationFinding Finding(GroupView group, string problem, string? subject = null, BoundingBox? bounds = null) => new()
        {
            RuleId = RuleId,
            Severity = Severity,
            Message = $"{group.Path}: {problem}.",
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
            f.Problem.Description + (f.Others switch { 0 => "", 1 => " (1 other values group has this problem)", _ => $" ({f.Others} other values groups have this problem)" }),
            f.Problem.Subject,
            bounds))];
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
    private static string? Disallowed(Hdf5TypeInfo type) => type.Class switch
    {
        Hdf5TypeClass.Integer when type.Size is not (1 or 2 or 4) => $"a {type.Size * 8}-bit integer",
        Hdf5TypeClass.Float when type.Size is not (4 or 8) => $"a {type.Size * 8}-bit float",
        Hdf5TypeClass.Enumeration when type.Size is not (1 or 2) || type.IsSigned == true =>
            $"an enumeration over a {(type.IsSigned == true ? "signed " : "")}{type.Size * 8}-bit integer",
        Hdf5TypeClass.Compound => type.Members
            .Select(m => Disallowed(m.Type) is { } reason ? $"a compound whose component '{m.Name}' is {reason}" : null)
            .FirstOrDefault(r => r is not null),
        Hdf5TypeClass.Bitfield => "a bit field",
        Hdf5TypeClass.Other => "of another HDF5 class",
        _ => null,
    };

    private static IEnumerable<Problem> Unknown(GroupView group, IEnumerable<string> known)
    {
        var names = known.ToHashSet(StringComparer.Ordinal);
        return group.AttributeNames.Where(a => !names.Contains(a))
            .Select(a => new Problem(a, $"attribute '{a}' isn't defined for this group{CaseHint(a, names)}"));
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

    private static string Describe(Hdf5TypeInfo type) => type.Class switch
    {
        Hdf5TypeClass.Integer => $"a {type.Size * 8}-bit {(type.IsSigned == false ? "unsigned" : "signed")} integer",
        Hdf5TypeClass.Float => $"a {type.Size * 8}-bit float",
        Hdf5TypeClass.String => "a string",
        Hdf5TypeClass.Enumeration => "an enumeration",
        Hdf5TypeClass.Compound => "a compound",
        Hdf5TypeClass.Bitfield => "a bit field",
        _ => "of another HDF5 class",
    };

    private static string Describe(Hdf5AttributeRule rule)
    {
        var size = rule.Size is { } bytes ? $"{bytes * 8}-bit " : "";
        var sign = rule.IsSigned switch { true => "signed ", false => "unsigned ", null => "" };
        return rule.Class switch
        {
            Hdf5TypeClass.Integer => $"an integer ({size}{sign}".TrimEnd(' ', '(') + (size.Length + sign.Length > 0 ? ")" : ""),
            Hdf5TypeClass.Float => size.Length > 0 ? $"a {size}float" : "a float",
            Hdf5TypeClass.String => "a string",
            Hdf5TypeClass.Enumeration => "an enumeration",
            _ => rule.Class.ToString(),
        };
    }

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

    private static string? InvalidValue(GroupView group, Hdf5AttributeRule rule)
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
            return $"{rule.Name} is {Text(number)}, not a finite number";
        }

        if (rule.AllowedValues is { } allowed && !allowed.Any(v => v == number))
        {
            return $"{rule.Name} is {Text(number)}; it must be {List(allowed)}";
        }

        var unknown = rule.UnknownValue is { } u ? $" (or {Text(u)} when unknown)" : "";
        if (number < rule.Minimum)
        {
            return $"{rule.Name} is {Text(number)}; it must be at least {Text(rule.Minimum.Value)}{unknown}";
        }

        return number > rule.Maximum
            ? $"{rule.Name} is {Text(number)}; it must be at most {Text(rule.Maximum.Value)}{unknown}"
            : null;
    }

    private static string? InvalidText(string text, Hdf5AttributeRule rule)
    {
        if (rule.RequiredText is { } required)
        {
            return text == required ? null : $"{rule.Name} is '{text}'; it must be '{required}'";
        }

        if (text.Length == 0)
        {
            return rule.IsMandatory ? $"{rule.Name} is empty" : null;
        }

        return rule.Format switch
        {
            Hdf5TextFormat.Date when !(BasicDate().IsMatch(text) && Iso8601Text.IsCalendarDate(text)) =>
                $"{rule.Name} is '{text}', not a date as YYYYMMDD",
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
                yield return new Problem(minimumName, $"{minimumName} {Text(minimum)} is greater than {maximumName} {Text(maximum)}");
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
        string reason)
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
                yield return rule.Finding(information, $"{feature.Code} doesn't describe {attribute.Code}, {reason}", attribute.Code);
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
                    $"{count} of {values.Length} {name} values {(count == 1 ? "isn't" : "aren't")} {Range(attribute)}; the first is {Text(values[firstIndex])}{Position(group, firstIndex)}");
            }
        }
    }

    private static bool InRange(double value, Hdf5FeatureAttribute attribute) =>
        double.IsFinite(value)
        && !(value < attribute.Lower)
        && !(attribute.UpperIsExclusive ? value >= attribute.Upper : value > attribute.Upper);

    private static string Range(Hdf5FeatureAttribute attribute) => (attribute.Lower, attribute.Upper) switch
    {
        ({ } lower, { } upper) => $"in [{Text(lower)}, {Text(upper)}{(attribute.UpperIsExclusive ? ")" : "]")} or the fill value",
        ({ } lower, null) => $"at least {Text(lower)} or the fill value",
        (null, { } upper) => $"at most {Text(upper)} or the fill value",
        _ => "finite",
    };

    private static string Position(ValuesGroupView group, int index) =>
        group.Group.TryGetDatasetShape("values") is { Count: 2 } shape && shape[1] > 0
            ? $" at row {(ulong)index / shape[1]}, column {(ulong)index % shape[1]}"
            : $" at index {index}";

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

    private static string Examples(List<double> identifiers) => identifiers.Count == 1
        ? $"identifier {Text(identifiers[0])}"
        : $"{identifiers.Count} identifiers (such as {string.Join(", ", identifiers.Take(3).Select(Text))})";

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

    private static string CaseHint(string name, IEnumerable<string> known) =>
        known.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase)) is { } match ? $" (it is '{match}' there)" : "";

    private static string Text(double value) => value.ToString("0.########", CultureInfo.InvariantCulture);

    private static string List<T>(IEnumerable<T> codes)
        where T : IFormattable
    {
        var texts = codes.Select(c => c.ToString(null, CultureInfo.InvariantCulture)).ToList();
        return texts.Count == 1 ? texts[0] : $"{string.Join(", ", texts.Take(texts.Count - 1))} or {texts[^1]}";
    }

    private static string Shape(IReadOnlyList<ulong> dimensions) => dimensions.Count == 0 ? "a single value" : string.Join(" × ", dimensions);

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
