using System.Globalization;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Pipelines;
using static EncDotNet.S100.Validation.S158Part100Hdf5View;

namespace EncDotNet.S100.Validation;

/// <summary>
/// The generic IHO S-158:100 Ed 1.0.0 checks for an HDF5 dataset (S-100
/// Part 10c), shared by S-102, S-104 and S-111. They read the open file
/// through an <see cref="S158Part100Hdf5View"/>, which also holds the
/// <see cref="Hdf5ProductProfile"/> that answers everything a check leaves to
/// the product specification.
/// </summary>
/// <remarks>
/// <para>
/// Each rule implements one check. Its id is <c>S158-100-</c> plus the check
/// id (<c>S158-100-100_0195</c>), its severity is the check's class and its
/// <see cref="IValidationRule{TModel}.SourceCheck"/> cites the check and the
/// S-100 clause. The finding messages are our own; the IHO text isn't
/// reproduced. See <c>docs/design/enc-validation-checks.md</c>.
/// </para>
/// <para>
/// A finding's <see cref="ValidationFinding.RelatedFeatureId"/> is the path of
/// the group it is about. A problem that repeats in an instance's values
/// groups (one per time step or station) is one finding, about the first group
/// that has it, with the number of others.
/// </para>
/// <para>
/// A dataset that declares an older edition of its product specification than
/// the profile (<see cref="S158Part100Hdf5View.IsOlderEdition"/>) follows
/// other tables. Only the rules that hold for every edition run on it:
/// values and grid georeferencing in range, the shape of the values, and the
/// names, number and time order of the values groups.
/// </para>
/// <para>
/// <see cref="NotImplemented"/> lists the checks that aren't here, with why.
/// </para>
/// </remarks>
public static partial class S158Part100Hdf5Rules
{
    /// <summary>The check catalogue these rules implement.</summary>
    public const string Standard = S158Part100Checks.Standard;

    /// <summary>The S-158:100 edition these rules implement.</summary>
    public const string Edition = S158Part100Checks.Edition;

    private const int MaximumValuesGroups = 999;

    private static readonly string[] FeatureDescriptionComponents =
        ["code", "name", "uom.name", "fillValue", "datatype", "lower", "upper", "closure"];

    private static readonly int[] PositioningFormats = [1, 3, 4, 7, 8];

    private static readonly int[] TimeSeriesFormats = [1, 2, 3, 5, 6, 7];

    private static readonly string[] TableIdentifiers = ["id", "featureAttributeTableKey"];

    // ── The whole file (§10c-7 to §10c-9.3) ─────────────────────────────

    /// <summary>
    /// <c>S158-100-100_0188</c> (Critical; S-100 Part 10c §10c-7): attributes
    /// and datasets use only the HDF5 datatypes of Table 10c-1: integers of
    /// 1, 2 or 4 bytes, 32 or 64-bit floats, text, enumerations over 1 or
    /// 2-byte integers, and compounds of these. A <c>gridIndex</c> may also
    /// be a bit field (Table 10c-17).
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> PermittedDatatypes { get; } = Check(
        "100_0188", "Attributes and datasets use datatypes S-100 allows", (view, rule, _) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var group in Groups(view))
            {
                findings.AddRange(Datatypes(group).Select(p => rule.Finding(group, p.Description, p.Subject)));
            }

            foreach (var instance in view.Containers.SelectMany(c => c.Instances))
            {
                findings.AddRange(PerValuesGroup(rule, instance, Datatypes));
            }

            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0189</c> (Critical; S-100 Part 10c §10c-9.4, 9.6, 9.7
    /// and 9.11): the values of a coverage are finite and within the product
    /// specification's bounds, or the fill value. Was <c>S102-R-2.1</c>,
    /// <c>S102-R-5.1</c>, <c>S111-R-4.2</c> and the stations'
    /// <c>S104-STATION-TREND</c>, <c>S111-STATION-SPEED</c> and
    /// <c>S111-STATION-DIRECTION</c>.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> ValuesInProductRange { get; } = Check(
        "100_0189", "Coverage values are within the product specification's bounds", (view, rule, context) =>
        {
            var georeferencing = view.Georeferencing(context);
            return view.Instances.SelectMany(instance => PerValuesGroup(
                rule, instance, g => OutOfRange(view, instance, g), GeographicBounds(view, instance, georeferencing)));
        }, everyEdition: true);

    /// <summary>
    /// <c>S158-100-100_0190</c> (Critical; S-100 Part 10c §10c-8): feature
    /// containers, <c>featureCode</c> entries, <c>Group_F</c> attribute codes
    /// and the components of <c>values</c> have the feature catalogue's
    /// names, letter case included.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> CatalogueNames { get; } = Check(
        "100_0190", "Features and attributes have the feature catalogue's names", (view, rule, _) =>
        {
            var findings = new List<ValidationFinding>();
            var features = view.Profile.Features.Select(f => f.Code).ToList();
            foreach (var container in view.Containers.Where(c => c.Feature is null))
            {
                findings.Add(rule.Finding(container, WithCaseHint($"group '{container.Name}' isn't a feature type of {view.Profile.Product}", container.Name, features)));
            }

            if (view.FeatureInformation is { } information)
            {
                foreach (var code in (information.FeatureCodes ?? []).Where(c => !features.Contains(c)).Distinct(StringComparer.Ordinal))
                {
                    findings.Add(rule.Finding(information, WithCaseHint($"featureCode has '{code}', which isn't a feature type of {view.Profile.Product}", code, features), code));
                }

                foreach (var feature in view.Profile.Features)
                {
                    var known = feature.Attributes.Select(a => a.Code).ToList();
                    foreach (var code in DescribedAttributes(information, feature.Code).Where(c => !known.Contains(c)))
                    {
                        findings.Add(rule.Finding(information, WithCaseHint($"{feature.Code} describes attribute '{code}', which isn't in the feature catalogue", code, known), code));
                    }
                }
            }

            foreach (var instance in view.Instances)
            {
                var known = (instance.Container.Feature?.Attributes ?? []).Select(a => a.Code).ToList();
                findings.AddRange(PerValuesGroup(rule, instance, g => Components(g).Where(c => !known.Contains(c.Name))
                    .Select(c => new Problem(c.Name, WithCaseHint($"values has a component '{c.Name}', which isn't an attribute of {instance.FeatureCode}", c.Name, known)))));
            }

            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0191</c> (Critical; S-100 Part 10c §10c-9.1): the file
    /// has a <c>Group_F</c> and at least one feature container, and each
    /// container holds instances named <c>&lt;feature code&gt;.N</c>, which
    /// hold the values groups.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> GeneralStructure { get; } = Check(
        "100_0191", "The file has the general structure of an S-100 HDF5 dataset", (view, rule, _) =>
        {
            var findings = new List<ValidationFinding>();
            if (view.FeatureInformation is null)
            {
                findings.Add(rule.Finding(view.Root, $"there is no Group_F group"));
            }

            if (view.Containers.Count == 0)
            {
                findings.Add(rule.Finding(view.Root, $"there is no feature container group"));
            }

            foreach (var container in view.Containers)
            {
                if (container.Instances.Count == 0)
                {
                    findings.Add(rule.Finding(container, $"there is no feature instance group named {container.Name}.N"));
                }

                foreach (var other in container.OtherGroups)
                {
                    findings.Add(rule.Finding(container, $"group '{other}' isn't named as a feature instance, {container.Name}.N"));
                }

                findings.AddRange(container.Instances.Where(i => i.ValuesGroups.Count == 0)
                    .Select(i => rule.Finding(i, $"there is no values group")));
            }

            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0195</c> (Critical; S-100 Part 10c §10c-9.3): values
    /// groups are named <c>Group_nnn</c>.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> ValuesGroupNames { get; } = Check(
        "100_0195", "Values groups are named Group_nnn", (view, rule, _) => view.Instances
            .SelectMany(i => i.ValuesGroups.Where(g => !ValuesGroupName().IsMatch(g.Name))
                .Select(g => rule.Finding(i, $"group '{g.Name}' isn't named Group_nnn"))),
        everyEdition: true);

    /// <summary>
    /// <c>S158-100-100_0196</c> (Error; S-100 Part 10c §10c-9.3): an instance
    /// has at most 999 values groups.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> ValuesGroupLimit { get; } = Check(
        "100_0196", "An instance has at most 999 values groups", (view, rule, _) => view.Instances
            .Where(i => i.ValuesGroups.Count > MaximumValuesGroups)
            .Select(i => rule.Finding(i, $"there are {i.ValuesGroups.Count} values groups; S-100 allows {MaximumValuesGroups}")),
        everyEdition: true);

    // ── The root group (§10c-9.4) ───────────────────────────────────────

    /// <summary>
    /// <c>S158-100-100_0197</c> (Critical; S-100 Part 10c §10c-9.4): the root
    /// group has only the attributes of Table 10c-6 and the product
    /// specification.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> RootAttributesKnown { get; } = Check(
        "100_0197", "The root group has only attributes S-100 or the product defines",
        (view, rule, _) => Unknown(view.Root, view.Root.AttributeRules.Keys).Select(p => rule.Finding(view.Root, p.Description, p.Subject)));

    /// <summary>
    /// <c>S158-100-100_0198</c> (Critical; S-100 Part 10c §10c-9.4): the root
    /// group's attributes have the datatypes S-100 and the product
    /// specification give.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> RootAttributeTypes { get; } = Check(
        "100_0198", "Root attributes have the specified datatypes",
        (view, rule, _) => MismatchedTypes(view.Root).Select(p => rule.Finding(view.Root, p.Description, p.Subject)));

    /// <summary>
    /// <c>S158-100-100_0199</c> (Critical; S-100 Part 10c §10c-9.4): the root
    /// group has its mandatory attributes, and their values are ones
    /// Table 10c-6 and the product specification allow. Was
    /// <c>S102-R-3.1</c>, <c>S102-R-3.2</c> and <c>S102-R-3.3</c>.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> RootAttributeValues { get; } = Check(
        "100_0199", "Root attributes are present and have permitted values", (view, rule, _) =>
        {
            var root = view.Root;
            var problems = new List<Problem>(MissingAttributes(root, null).Concat(InvalidValues(root)));
            if (view.ProductSpecification is { } specification && !IsProductSpecification(specification, view.Profile.Product))
            {
                problems.Add(new("productSpecification", $"productSpecification is '{specification}', not INT.IHO.{view.Profile.Product} and an edition"));
            }

            if (root.Integer("horizontalCRS") is { } crs && !view.Profile.IsHorizontalCrsAllowed((int)crs))
            {
                problems.Add(new("horizontalCRS", $"horizontalCRS is {crs}; {view.Profile.Product} allows {view.Profile.AllowedHorizontalCrs}"));
            }

            problems.AddRange(InvalidVerticalDatum(view.Profile, root, root));
            if (root.Number("southBoundLatitude") is { } south && root.Number("northBoundLatitude") is { } north && south > north)
            {
                problems.Add(new("southBoundLatitude", $"southBoundLatitude {south:0.########} is north of northBoundLatitude {north:0.########}"));
            }

            return problems.Select(p => rule.Finding(root, p.Description, p.Subject));
        });

    /// <summary>
    /// <c>S158-100-100_0200</c> (Critical; S-100 Part 10c §10c-9.4 Note 1): a
    /// user-defined CRS uses latitude and longitude in degrees (6422) or
    /// eastings and northings in metres (4400, 4500), matching its type.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> UserDefinedCoordinateSystem { get; } = Check(
        "100_0200", "A user-defined CRS uses a supported coordinate system", (view, rule, _) =>
        {
            if (view.HorizontalCrs != -1 || view.Root.Integer("horizontalCS") is not { } system)
            {
                return [];
            }

            long[] allowed = view.Root.Integer("typeOfHorizontalCRS") switch
            {
                1 => [6422],
                2 => [4400, 4500],
                _ => [6422, 4400, 4500],
            };
            return allowed.Contains(system)
                ? []
                : [rule.Finding(view.Root, $"horizontalCS is {system}; this CRS type needs {ValidationMessage.AnyOf(allowed)}", "horizontalCS")];
        });

    /// <summary>
    /// <c>S158-100-100_0201</c> (Critical; S-100 Part 10c §10c-9.4 Note 2):
    /// a user-defined CRS has an EPSG datum, or an EPSG prime meridian and
    /// spheroid.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> UserDefinedDatum { get; } = Check(
        "100_0201", "A user-defined CRS has a datum from EPSG", (view, rule, _) =>
        {
            if (view.HorizontalCrs != -1 || view.Root.Integer("horizontalDatum") is not { } datum || datum > 0)
            {
                return [];
            }

            if (datum != -1)
            {
                return [rule.Finding(view.Root, $"horizontalDatum is {datum}, neither an EPSG code nor -1", "horizontalDatum")];
            }

            return new[] { "primeMeridian", "spheroid" }
                .Where(a => view.Root.Integer(a) is <= 0)
                .Select(a => rule.Finding(view.Root, $"{a} is {view.Root.Integer(a)}, not an EPSG code", a));
        });

    /// <summary>
    /// <c>S158-100-100_0202</c> (Critical; S-100 Part 10c §10c-9.4 Note 3):
    /// <c>projectionMethod</c> is one of Table 10c-24.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> ProjectionMethod { get; } = Check(
        "100_0202", "The projection method is one S-100 supports", (view, rule, _) =>
            view.Root.Integer("projectionMethod") is { } method && !S100Part10cTables.ProjectionMethods.Contains(method)
                ? [rule.Finding(view.Root, $"projectionMethod is {method}, which isn't in S-100 Table 10c-24", "projectionMethod")]
                : []);

    /// <summary>
    /// <c>S158-100-100_0203</c> (Warning; S-100 Part 10c §10c-9.4 Note 4): a
    /// dataset whose CRS has an EPSG code doesn't also give the attributes of
    /// a user-defined CRS.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> SuperfluousCrsAttributes { get; } = Check(
        "100_0203", "A dataset on an EPSG CRS has no user-defined CRS attributes", (view, rule, _) =>
        {
            if (view.Root.Integer("horizontalCRS") is not { } crs || crs == -1)
            {
                return [];
            }

            var extra = S100Part10cTables.UserDefinedCrsAttributes.Where(view.Root.Has).ToList();
            return extra.Count == 0
                ? []
                : [rule.Finding(view.Root, $"horizontalCRS is EPSG:{crs}, but there are attributes of a user-defined CRS: {string.Join(", ", extra)}", extra[0])];
        });

    // ── Feature information, Group_F (§10c-9.5) ─────────────────────────

    /// <summary>
    /// <c>S158-100-100_0204</c> (Critical; S-100 Part 10c §10c-9.5):
    /// <c>Group_F</c> has <c>featureCode</c> and a feature description dataset
    /// for each feature type it names.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> FeatureInformationComplete { get; } = Check(
        "100_0204", "Group_F has featureCode and a description of each feature type", (view, rule, _) =>
        {
            if (view.FeatureInformation is not { } information)
            {
                return []; // 100_0191
            }

            if (!information.HasDataset("featureCode"))
            {
                return [rule.Finding(information, $"there is no featureCode dataset", "featureCode")];
            }

            return (information.FeatureCodes ?? []).Distinct(StringComparer.Ordinal)
                .Where(code => !information.HasDataset(code))
                .Select(code => rule.Finding(information, $"featureCode names {code}, but there is no {code} dataset", code));
        });

    /// <summary>
    /// <c>S158-100-100_0205</c> (Critical; S-100 Part 10c §10c-9.5):
    /// <c>featureCode</c> is a list of strings and each feature description is
    /// a list of records with the eight text components of Table 10c-8.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> FeatureInformationTypes { get; } = Check(
        "100_0205", "The datasets of Group_F have the specified types", (view, rule, _) =>
        {
            if (view.FeatureInformation is not { } information)
            {
                return [];
            }

            var findings = new List<ValidationFinding>();
            if (information.HasDataset("featureCode")
                && (information.FeatureCodes is null || information.Group.TryGetDatasetShape("featureCode") is not { Count: 1 }))
            {
                findings.Add(rule.Finding(information, $"featureCode isn't a one-dimensional array of strings", "featureCode"));
            }

            foreach (var name in information.Group.DatasetNames.Where(n => n != "featureCode").Order(StringComparer.Ordinal))
            {
                if (information.Group.TryGetDatasetType(name) is not { Class: Hdf5TypeClass.Compound } type)
                {
                    findings.Add(rule.Finding(information, $"{name} isn't an array of compound records", name));
                    continue;
                }

                if (information.Group.TryGetDatasetShape(name) is not { Count: 1 })
                {
                    findings.Add(rule.Finding(information, $"{name} isn't one-dimensional", name));
                }

                var members = type.Members.ToDictionary(m => m.Name, m => m.Type, StringComparer.Ordinal);
                var missing = FeatureDescriptionComponents.Where(c => !members.ContainsKey(c)).ToList();
                var extra = members.Keys.Except(FeatureDescriptionComponents, StringComparer.Ordinal).ToList();
                var notText = members.Where(m => m.Value.Class != Hdf5TypeClass.String).Select(m => m.Key).ToList();
                if (missing.Count > 0)
                {
                    findings.Add(rule.Finding(information, $"{name} has no component {string.Join(", ", missing)}", name));
                }

                if (extra.Count > 0)
                {
                    findings.Add(rule.Finding(information, $"{name} has a component S-100 doesn't define: {string.Join(", ", extra)}", name));
                }

                if (notText.Count > 0)
                {
                    findings.Add(rule.Finding(information, $"{name} has a component that isn't a string: {string.Join(", ", notText)}", name));
                }
            }

            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0206</c> (Warning; S-100 Part 10c §10c-9.5):
    /// <c>Group_F</c> has no attributes; none of the products defines any.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> FeatureInformationAttributes { get; } = Check(
        "100_0206", "Group_F has no attributes", (view, rule, _) => view.FeatureInformation is { } information
            ? Unknown(information, []).Select(p => rule.Finding(information, p.Description, p.Subject))
            : []);

    /// <summary>
    /// <c>S158-100-100_0207</c> (Critical; S-100 Part 10c §10c-9.5): the fill
    /// value and bounds of a numeric attribute in <c>Group_F</c> are numbers
    /// or empty.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> FeatureInformationNumbers { get; } = Check(
        "100_0207", "Fill values and bounds in Group_F are numbers or empty", (view, rule, _) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var (information, feature, row) in DescriptionRows(view))
            {
                if (row.GetValueOrDefault("datatype") == "H5T_STRING")
                {
                    continue;
                }

                foreach (var component in new[] { "fillValue", "lower", "upper" })
                {
                    if (row.GetValueOrDefault(component) is { Length: > 0 } text && !IsNumber(text))
                    {
                        findings.Add(rule.Finding(information, $"{feature} gives '{row.GetValueOrDefault("code")}' the {component} '{text}', which isn't a number", row.GetValueOrDefault("code")));
                    }
                }
            }

            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0208</c> (Critical; S-100 Part 10c §10c-9.1, 9.4 and
    /// 9.5): every feature type with a container is in <c>featureCode</c>.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> FeaturesDescribed { get; } = Check(
        "100_0208", "Group_F describes every feature type in the dataset", (view, rule, _) =>
            view.FeatureInformation?.FeatureCodes is { } codes
                ? view.Containers.Where(c => !codes.Contains(c.Name, StringComparer.Ordinal))
                    .Select(c => rule.Finding(c, $"featureCode in Group_F doesn't name {c.Name}"))
                : []);

    /// <summary>
    /// <c>S158-100-100_0209</c> (Critical; S-100 Part 10c §10c-9.5): a feature
    /// description lists all the attributes the feature catalogue makes
    /// mandatory.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> MandatoryAttributesDescribed { get; } = Check(
        "100_0209", "Group_F describes a feature type's mandatory attributes", (view, rule, _) => Undescribed(
            view, rule, (feature, _) => feature.Attributes.Where(a => a.IsMandatory),
            (feature, attribute) => $"{feature} doesn't describe {attribute}, a mandatory attribute"));

    /// <summary>
    /// <c>S158-100-100_0210</c> (Warning; S-100 Part 10c §10c-9.5): a feature
    /// description lists the optional attributes the dataset uses. The clause
    /// lets a producer leave out the ones it doesn't use, so those aren't
    /// reported.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> OptionalAttributesDescribed { get; } = Check(
        "100_0210", "Group_F describes the optional attributes the dataset uses", (view, rule, _) => Undescribed(
            view, rule, (feature, used) => feature.Attributes.Where(a => !a.IsMandatory && used.Contains(a.Code)),
            (feature, attribute) => $"{feature} doesn't describe {attribute}, which the dataset uses"));

    // ── Feature containers (§10c-9.6) ───────────────────────────────────

    /// <summary>
    /// <c>S158-100-100_0211</c> (Critical; S-100 Part 10c §10c-9.6): a feature
    /// container has the mandatory attributes for its data coding format, the
    /// <c>axisNames</c> dataset and, for format 9, a
    /// <c>featureAttributeTable</c>. An attribute every instance overrides
    /// counts as present.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> ContainerComplete { get; } = Check(
        "100_0211", "A feature container has its mandatory attributes and datasets", (view, rule, _) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var container in view.KnownContainers)
            {
                findings.AddRange(MissingAttributes(container, container.DataCodingFormat)
                    .Where(p => container.Instances.Count == 0 || !container.Instances.All(i => i.Has(p.Subject ?? string.Empty)))
                    .Select(p => rule.Finding(container, p.Description, p.Subject)));
                if (!container.HasDataset("axisNames"))
                {
                    findings.Add(rule.Finding(container, $"there is no axisNames dataset", "axisNames"));
                }

                if (UsesFeatureTable(container) && !container.HasDataset("featureAttributeTable"))
                {
                    findings.Add(rule.Finding(container, $"data coding format 9 needs a featureAttributeTable dataset", "featureAttributeTable"));
                }
            }

            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0212</c> (Critical; S-100 Part 10c §10c-9.6): a feature
    /// container's attributes and datasets have the specified types.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> ContainerTypes { get; } = Check(
        "100_0212", "A feature container's attributes and datasets have the specified types", (view, rule, _) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var container in view.KnownContainers)
            {
                var problems = MismatchedTypes(container).ToList();
                if (container.HasDataset("axisNames"))
                {
                    if (container.AxisNames is not { } axes || container.Group.TryGetDatasetShape("axisNames") is not { Count: 1 })
                    {
                        problems.Add(new("axisNames", $"axisNames isn't a one-dimensional array of strings"));
                    }
                    else if (container.Integer("dimension") is { } dimension && axes.Count != dimension)
                    {
                        problems.Add(new("axisNames", $"axisNames has {axes.Count} names, but dimension is {dimension}"));
                    }
                }

                if (container.Group.TryGetDatasetType("featureAttributeTable") is { } table
                    && (table.Class != Hdf5TypeClass.Compound || container.Group.TryGetDatasetShape("featureAttributeTable") is not { Count: 1 }))
                {
                    problems.Add(new("featureAttributeTable", $"featureAttributeTable isn't a one-dimensional array of compound records"));
                }

                if (container.Group.TryGetDatasetType("coordinateSize") is { Class: not Hdf5TypeClass.Integer })
                {
                    problems.Add(new("coordinateSize", $"coordinateSize isn't an array of integers"));
                }

                if (container.Group.TryGetDatasetType("interpolationParameters") is { Class: not Hdf5TypeClass.Float })
                {
                    problems.Add(new("interpolationParameters", $"interpolationParameters isn't an array of floats"));
                }

                findings.AddRange(problems.Select(p => rule.Finding(container, p.Description, p.Subject)));
            }

            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0213</c> (Critical; S-100 Part 10c §10c-9.6): a feature
    /// container has only the attributes of Table 10c-10 and the product
    /// specification.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> ContainerAttributesKnown { get; } = Check(
        "100_0213", "A feature container has only attributes S-100 or the product defines", (view, rule, _) =>
            view.KnownContainers.SelectMany(c => Unknown(c, c.AttributeRules.Keys).Select(p => rule.Finding(c, p.Description, p.Subject))));

    /// <summary>
    /// <c>S158-100-100_0214</c> (Critical; S-100 Part 10c §10c-9.6): the
    /// values of a feature container's attributes are ones Table 10c-10 and
    /// the product specification allow, <c>numInstances</c> counts the
    /// instances and the scan direction names the axes. Was
    /// <c>S104-R-1.2</c>, <c>S104-R-1.3</c> and <c>S111-R-1.3</c>.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> ContainerAttributeValues { get; } = Check(
        "100_0214", "A feature container's attributes have permitted values", (view, rule, _) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var container in view.KnownContainers)
            {
                var problems = new List<Problem>(InvalidValues(container));
                if (container.Feature is { } feature && container.DataCodingFormat is { } format && !feature.DataCodingFormats.Contains(format))
                {
                    problems.Add(new("dataCodingFormat", $"dataCodingFormat is {format}; {view.Profile.Product} allows {ValidationMessage.AnyOf(feature.DataCodingFormats)} for {feature.Code}"));
                }

                if (container.Integer("numInstances") is { } count && count != container.Instances.Count)
                {
                    problems.Add(new("numInstances", container.Instances.Count == 1
                        ? (ValidationMessage)$"numInstances is {count}, but there is 1 instance"
                        : $"numInstances is {count}, but there are {container.Instances.Count} instances"));
                }

                if (container.Text("sequencingRule.scanDirection") is { } scan && container.AxisNames is { } axes
                    && !ScanAxes(scan).Select(a => a.Name).Order(StringComparer.Ordinal).SequenceEqual(axes.Order(StringComparer.Ordinal), StringComparer.Ordinal))
                {
                    problems.Add(new("sequencingRule.scanDirection", $"sequencingRule.scanDirection is '{scan}', which doesn't name each axis of axisNames ({string.Join(", ", axes)}) once"));
                }

                problems.AddRange(Unordered(container));
                findings.AddRange(problems.Select(p => rule.Finding(container, p.Description, p.Subject)));
            }

            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0215</c> (Warning; S-100 Part 10c §10c-9.6.2): the
    /// identifiers in a <c>featureAttributeTable</c> are greater than 0.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> TableIdentifiersPositive { get; } = Check(
        "100_0215", "Feature attribute table identifiers are greater than 0", (view, rule, _) => Tables(view)
            .Where(t => t.Identifiers.Any(id => id <= 0))
            .Select(t => rule.Finding(t.Container, $"featureAttributeTable has {t.Identifiers.Count(id => id <= 0)} identifiers that aren't greater than 0", "featureAttributeTable")));

    /// <summary>
    /// <c>S158-100-100_0216</c> (Warning; S-100 Part 10c §10c-9.6.2): each
    /// record of a <c>featureAttributeTable</c> is used by the values.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> TableIdentifiersUsed { get; } = Check(
        "100_0216", "Feature attribute table records are used by the values", (view, rule, _) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var table in Tables(view))
            {
                var used = table.Container.Instances.SelectMany(i => i.ValuesGroups).SelectMany(g => UsedIdentifiers(table.Container, g)).ToHashSet();
                var unused = table.Identifiers.Where(id => id > 0 && !used.Contains(id)).Distinct().ToList();
                if (unused.Count > 0)
                {
                    findings.Add(rule.Finding(table.Container, $"no value refers to {Examples(unused)} in featureAttributeTable", "featureAttributeTable"));
                }
            }

            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0217</c> (Warning; S-100 Part 10c §10c-9.6.2): a
    /// <c>featureAttributeTable</c> has at least one column besides the
    /// identifier.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> TableHasContent { get; } = Check(
        "100_0217", "A feature attribute table has more than its identifier", (view, rule, _) => Tables(view)
            .Where(t => t.Columns.Count == 0)
            .Select(t => rule.Finding(t.Container, $"featureAttributeTable has no column besides the identifier", "featureAttributeTable")));

    /// <summary>
    /// <c>S158-100-100_0218</c> (Warning; S-100 Part 10c §10c-9.6.2): a
    /// <c>featureAttributeTable</c>'s columns are attributes of the feature
    /// type.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> TableColumnsKnown { get; } = Check(
        "100_0218", "Feature attribute table columns are attributes of the feature type", (view, rule, _) => Tables(view)
            .SelectMany(t => t.Columns.Where(c => !(t.Container.Feature?.FeatureAttributeTableColumns.Contains(c.Name) ?? true))
                .Select(c => rule.Finding(t.Container, $"featureAttributeTable has a column '{c.Name}', which isn't an attribute of {t.Container.Name}", c.Name))));

    /// <summary>
    /// <c>S158-100-100_0219</c> (Warning; S-100 Part 10c §10c-9.6.2): a
    /// <c>featureAttributeTable</c>'s columns have simple datatypes.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> TableColumnsSimple { get; } = Check(
        "100_0219", "Feature attribute table columns have simple datatypes", (view, rule, _) => Tables(view)
            .SelectMany(t => t.Columns.Where(c => c.Type.Class is Hdf5TypeClass.Compound or Hdf5TypeClass.Other)
                .Select(c => rule.Finding(t.Container, $"featureAttributeTable column '{c.Name}' isn't a simple datatype", c.Name))));

    // ── Feature instances (§10c-9.7) ────────────────────────────────────

    /// <summary>
    /// <c>S158-100-100_0220</c> (Critical; S-100 Part 10c §10c-9.7): a feature
    /// instance has the mandatory attributes for its data coding format and an
    /// extent: a bounding box or a <c>domainExtent.polygon</c>, unless the
    /// product lets it use the dataset's.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> InstanceComplete { get; } = Check(
        "100_0220", "A feature instance has its mandatory attributes and an extent", (view, rule, _) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var instance in view.Instances)
            {
                findings.AddRange(MissingAttributes(instance, instance.DataCodingFormat).Select(p => rule.Finding(instance, p.Description, p.Subject)));
                if (!instance.HasAnyBound && !instance.HasDataset("domainExtent.polygon")
                    && instance.Container.Feature is { InstanceMayUseDatasetBounds: false })
                {
                    findings.Add(rule.Finding(instance, $"there is neither a bounding box nor a domainExtent.polygon dataset"));
                }
            }

            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0221</c> (Critical; S-100 Part 10c §10c-9.7): a feature
    /// instance's attributes and its <c>domainExtent.polygon</c>,
    /// <c>extent</c> and <c>uncertainty</c> datasets have the specified types
    /// (Tables 10c-11 and 10c-12).
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> InstanceTypes { get; } = Check(
        "100_0221", "A feature instance's attributes and datasets have the specified types", (view, rule, _) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var instance in view.Instances)
            {
                var problems = MismatchedTypes(instance).ToList();
                var dimension = (int)(instance.EffectiveInteger("dimension") ?? 2);
                AddDatasetProblem("domainExtent.polygon", null, $"domainExtent.polygon isn't a one-dimensional array of records of {dimension} floats",
                    m => m.Count == dimension && m.All(c => c.Type.Class == Hdf5TypeClass.Float));
                AddDatasetProblem("extent", 2, $"extent isn't a one-dimensional array of 2 records of {dimension} integers",
                    m => m.Count == dimension && m.All(c => c.Type.Class == Hdf5TypeClass.Integer));
                AddDatasetProblem("uncertainty", null, $"uncertainty isn't a one-dimensional array of records of a string and a float",
                    m => m.Count == 2 && m[0].Type.Class == Hdf5TypeClass.String && m[1].Type.Class == Hdf5TypeClass.Float);
                findings.AddRange(problems.Select(p => rule.Finding(instance, p.Description, p.Subject)));

                void AddDatasetProblem(string name, ulong? length, ValidationMessage problem, Func<IReadOnlyList<Hdf5TypeMember>, bool> matches)
                {
                    if (instance.Group.TryGetDatasetType(name) is not { } type)
                    {
                        return;
                    }

                    var shape = instance.Group.TryGetDatasetShape(name);
                    if (type.Class != Hdf5TypeClass.Compound || !matches(type.Members) || shape is not { Count: 1 } || (length is { } rows && shape[0] != rows))
                    {
                        problems.Add(new(name, problem));
                    }
                }
            }

            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0222</c> (Critical; S-100 Part 10c §10c-9.7): the
    /// values of a feature instance's attributes are ones Table 10c-12 and the
    /// product specification allow. The bounding box is complete, the first
    /// record isn't later than the last and <c>startSequence</c> has a whole
    /// number for each axis.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> InstanceAttributeValues { get; } = Check(
        "100_0222", "A feature instance's attributes have permitted values", (view, rule, _) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var instance in view.Instances)
            {
                var problems = new List<Problem>(InvalidValues(instance));
                if (instance.HasAnyBound && !instance.HasAllBounds)
                {
                    var missing = S100Part10cTables.BoundingBox.Where(b => !instance.Has(b)).ToList();
                    problems.Add(new(missing[0], $"the bounding box is incomplete: there is no {string.Join(", ", missing)}"));
                }

                problems.AddRange(InvalidVerticalDatum(view.Profile, instance, view.Root));
                problems.AddRange(ReversedTimes(instance, "dateTimeOfFirstRecord", "dateTimeOfLastRecord"));
                if (instance.Text("startSequence") is { } start)
                {
                    var dimension = instance.EffectiveInteger("dimension") ?? 2;
                    if (StartSequence(start) is not { } indexes || indexes.Count != dimension)
                    {
                        problems.Add(new("startSequence", $"startSequence is '{start}', not {dimension} whole numbers separated by commas"));
                    }
                }

                findings.AddRange(problems.Select(p => rule.Finding(instance, p.Description, p.Subject)));
            }

            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0223</c> (Error; S-100 Part 10c §10c-9.7): a feature
    /// instance has only the attributes of Table 10c-12, those it may override
    /// (§10c-9.7.1: any of the container's but <c>numInstances</c>, and the
    /// vertical datum) and the product specification's.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> InstanceAttributesKnown { get; } = Check(
        "100_0223", "A feature instance has only attributes S-100 or the product defines", (view, rule, _) =>
            view.Instances.SelectMany(i => Unknown(i, i.AttributeRules.Keys.Concat(i.Container.AttributeRules.Keys.Where(k => k != "numInstances")))
                .Select(p => rule.Finding(i, p.Description, p.Subject))));

    /// <summary>
    /// <c>S158-100-100_0224</c> (Critical; S-100 Part 10c §10c-9.7): a feature
    /// instance's bounding box is within the range of the horizontal CRS.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> InstanceBoundsInCrsRange { get; } = Check(
        "100_0224", "An instance's bounding box is within the range of its CRS", (view, rule, context) =>
            InstancesWithBounds(view, context).SelectMany(x =>
                x.Georeferencing.CheckPosition(x.Extent.West, x.Extent.South, ValidationMessage.Literal("westBoundLongitude"), ValidationMessage.Literal("southBoundLatitude"))
                    .Concat(x.Georeferencing.CheckPosition(x.Extent.East, x.Extent.North, ValidationMessage.Literal("eastBoundLongitude"), ValidationMessage.Literal("northBoundLatitude")))
                    .Select(p => rule.Finding(x.Instance, p))));

    /// <summary>
    /// <c>S158-100-100_0225</c> (Critical; S-100 Part 10c §10c-9.7): a feature
    /// instance's bounding box has its east bound east of its west bound and
    /// its north bound north of its south bound. For coverages of points
    /// (data coding formats 1, 3, 4, 7 and 8) the bounds may be equal: a
    /// single station has no width.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> InstanceBoundsOrdered { get; } = Check(
        "100_0225", "An instance's bounding box has its bounds in order", (view, rule, context) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var (instance, extent, _) in InstancesWithBounds(view, context))
            {
                var points = instance.DataCodingFormat is { } format && PositioningFormats.Contains(format);
                if (extent.Width < 0 || (extent.Width == 0 && !points))
                {
                    findings.Add(rule.Finding(instance, $"eastBoundLongitude {extent.East:0.########} isn't east of westBoundLongitude {extent.West:0.########}", "eastBoundLongitude"));
                }

                if (extent.Height < 0 || (extent.Height == 0 && !points))
                {
                    findings.Add(rule.Finding(instance, $"northBoundLatitude {extent.North:0.########} isn't north of southBoundLatitude {extent.South:0.########}", "northBoundLatitude"));
                }
            }

            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0226</c> (Critical; S-100 Part 10c §10c-9.7): a feature
    /// instance's bounding box is inside the root's, within
    /// <see cref="Hdf5ProductProfile.RootBoundsTolerance"/>. A projected box
    /// is reprojected, so it needs
    /// <see cref="ValidationContext.CrsTransformFactory"/>. Its edges don't
    /// follow meridians and parallels, and producers derive the root's box
    /// from two of its corners or from all four, so an edge counts as outside
    /// only when all of it is.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> InstanceInsideDataset { get; } = Check(
        "100_0226", "An instance's bounding box is inside the dataset's", (view, rule, context) =>
        {
            if (view.RootExtent is not { } root || root.Height < 0)
            {
                return [];
            }

            var findings = new List<ValidationFinding>();
            foreach (var (instance, extent, georeferencing) in InstancesWithBounds(view, context))
            {
                if (extent.Width < 0 || extent.Height < 0
                    || !georeferencing.TryGetGeographicBounds(extent.West, extent.South, extent.East, extent.North, out var bounds)
                    || bounds is null)
                {
                    continue;
                }

                // A root box across the antimeridian has its west bound east of its east bound.
                var outside = (root.Width >= 0
                        && (Edge(extent.West, extent.South, extent.West, extent.North)?.EastLongitude < root.West - root.Tolerance
                            || Edge(extent.East, extent.South, extent.East, extent.North)?.WestLongitude > root.East + root.Tolerance))
                    || Edge(extent.West, extent.South, extent.East, extent.South)?.NorthLatitude < root.South - root.Tolerance
                    || Edge(extent.West, extent.North, extent.East, extent.North)?.SouthLatitude > root.North + root.Tolerance;
                if (outside)
                {
                    findings.Add(rule.Finding(
                        instance,
                        $"the bounding box ({bounds.SouthLatitude:0.########}, {bounds.WestLongitude:0.########}) to ({bounds.NorthLatitude:0.########}, {bounds.EastLongitude:0.########}) " +
                        $"reaches outside the dataset's, ({root.South:0.########}, {root.West:0.########}) to ({root.North:0.########}, {root.East:0.########})",
                        bounds: bounds));
                }

                BoundingBox? Edge(double x0, double y0, double x1, double y1) =>
                    georeferencing.TryGetGeographicBounds(x0, y0, x1, y1, out var edge) ? edge : null;
            }

            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0227</c> (Critical; S-100 Part 10c §10c-9.7): a grid's
    /// origin is within the range of the horizontal CRS and inside the
    /// instance's bounding box. Was <c>S102-R-4.1</c> and part of
    /// <c>S104-R-4.2</c>.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> GridOrigin { get; } = Check(
        "100_0227", "A grid's origin is in range and inside its bounding box", (view, rule, context) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var (instance, grid, extent, georeferencing) in Grids(view, context))
            {
                var problems = georeferencing.CheckPosition(grid.OriginX, grid.OriginY, ValidationMessage.Literal("gridOriginLongitude"), ValidationMessage.Literal("gridOriginLatitude"));
                if (problems.Count > 0)
                {
                    findings.AddRange(problems.Select(p => rule.Finding(instance, p, "gridOriginLongitude")));
                }
                else if (extent is { Width: >= 0, Height: >= 0 } box && !view.IsOlderEdition && !box.Contains(grid.OriginX, grid.OriginY))
                {
                    findings.Add(rule.Finding(
                        instance,
                        $"the grid origin ({grid.OriginX:0.########}, {grid.OriginY:0.########}) is outside the bounding box, ({box.West:0.########}, {box.South:0.########}) to ({box.East:0.########}, {box.North:0.########})",
                        "gridOriginLongitude",
                        GeographicBounds(view, instance, georeferencing)));
                }
            }

            return findings;
        }, everyEdition: true);

    /// <summary>
    /// <c>S158-100-100_0228</c> (Critical; S-100 Part 10c §10c-9.7): a grid's
    /// spacings are greater than 0.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> GridSpacingPositive { get; } = Check(
        "100_0228", "A grid's spacings are greater than 0", (view, rule, context) => Grids(view, context).SelectMany(g =>
            new[] { ("gridSpacingLongitudinal", g.Grid.SpacingX), ("gridSpacingLatitudinal", g.Grid.SpacingY) }
                .Where(s => !(s.Item2 > 0 && double.IsFinite(s.Item2)))
                .Select(s => rule.Finding(g.Instance, $"{s.Item1} is {s.Item2:0.########}; it must be greater than 0", s.Item1))),
        everyEdition: true);

    /// <summary>
    /// <c>S158-100-100_0229</c> (Critical; S-100 Part 10c §10c-9.7): a grid's
    /// spacings aren't larger than the instance's bounding box.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> GridSpacingWithinBounds { get; } = Check(
        "100_0229", "A grid's spacings aren't larger than its bounding box", (view, rule, context) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var (instance, grid, extent, _) in Grids(view, context))
            {
                if (extent is not { Width: > 0, Height: > 0 } box || !grid.HasValidSpacing)
                {
                    continue;
                }

                if (grid.SpacingX > box.Width + (2 * box.Tolerance))
                {
                    findings.Add(rule.Finding(instance, $"gridSpacingLongitudinal {grid.SpacingX:0.########} is larger than the bounding box's width, {box.Width:0.########}", "gridSpacingLongitudinal"));
                }

                if (grid.SpacingY > box.Height + (2 * box.Tolerance))
                {
                    findings.Add(rule.Finding(instance, $"gridSpacingLatitudinal {grid.SpacingY:0.########} is larger than the bounding box's height, {box.Height:0.########}", "gridSpacingLatitudinal"));
                }
            }

            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0230</c> (Critical; S-100 Part 10c §10c-9.7): a grid
    /// has at least one row and one column. With <c>dataOffsetCode</c> 5 the
    /// point is the centre of the one cell.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> GridSize { get; } = Check(
        "100_0230", "A grid has at least one cell", (view, rule, context) => Grids(view, context).SelectMany(g =>
            new[] { ("numPointsLongitudinal", g.Grid.Columns), ("numPointsLatitudinal", g.Grid.Rows) }
                .Where(n => n.Item2 < 1)
                .Select(n => rule.Finding(g.Instance, $"{n.Item1} is {n.Item2}; a grid has at least 1", n.Item1))));

    /// <summary>
    /// <c>S158-100-100_0231</c> (Critical; S-100 Part 10c §10c-9.7): a grid's
    /// spacing and number of points fit the instance's bounding box, and its
    /// last point is within the range of the horizontal CRS. The box may be
    /// that of the points or of the cells around them, with half a cell to
    /// spare. Was <c>S102-R-4.2</c> and part of <c>S104-R-4.2</c>.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> GridFitsBounds { get; } = Check(
        "100_0231", "A grid's size fits its bounding box and CRS", (view, rule, context) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var (instance, grid, extent, georeferencing) in Grids(view, context))
            {
                if (!grid.HasValidSpacing)
                {
                    continue; // 100_0228
                }

                var bounds = GeographicBounds(view, instance, georeferencing);
                findings.AddRange(georeferencing.CheckPosition(grid.FarX, grid.FarY, $"longitude of the last grid point", $"latitude of the last grid point")
                    .Select(p => rule.Finding(instance, p, "gridSpacingLongitudinal", bounds)));
                if (view.IsOlderEdition || extent is not { Width: > 0, Height: > 0 } box)
                {
                    continue;
                }

                AddMisfit("gridSpacingLongitudinal", grid.SpacingX, grid.Columns, box.Width, box.Tolerance, (points, spacing, width) =>
                    $"numPointsLongitudinal {points} at gridSpacingLongitudinal {spacing:0.########} doesn't fit a bounding box {width:0.########} wide");
                AddMisfit("gridSpacingLatitudinal", grid.SpacingY, grid.Rows, box.Height, box.Tolerance, (points, spacing, height) =>
                    $"numPointsLatitudinal {points} at gridSpacingLatitudinal {spacing:0.########} doesn't fit a bounding box {height:0.########} high");

                void AddMisfit(string spacingName, double spacing, long points, double length, double tolerance, Func<long, double, double, ValidationMessage> problem)
                {
                    var slack = (0.5 * spacing) + (2 * tolerance);
                    if (points >= 1 && (length < ((points - 1) * spacing) - slack || length > (points * spacing) + slack))
                    {
                        findings.Add(rule.Finding(
                            instance,
                            problem(points, spacing, length),
                            spacingName,
                            bounds));
                    }
                }
            }

            return findings;
        }, everyEdition: true);

    /// <summary>
    /// <c>S158-100-100_0232</c> (Critical; S-100 Part 10c §10c-9.7): a grid's
    /// origin is at the corner of the instance's bounding box it belongs to,
    /// allowing for <c>dataOffsetCode</c>: on the edge or up to half a cell
    /// inside it, or a whole cell for the codes of the other cell corners
    /// (2, 3 and 4). A reversed scan direction may start from the opposite
    /// edge.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> GridOriginAtCorner { get; } = Check(
        "100_0232", "A grid's origin is at the corner of its bounding box", (view, rule, context) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var (instance, grid, extent, georeferencing) in Grids(view, context))
            {
                if (extent is not { Width: > 0, Height: > 0 } box || !grid.HasValidSpacing || !box.Contains(grid.OriginX, grid.OriginY))
                {
                    continue; // 100_0225, 100_0227, 100_0228
                }

                var cells = instance.EffectiveInteger("dataOffsetCode") is 2 or 3 or 4 ? 1.0 : 0.5;
                var reversed = ScanAxes(instance.EffectiveText("sequencingRule.scanDirection") ?? string.Empty).Where(a => a.IsReversed).Select(a => a.Name).ToList();
                AddMisplaced("gridOriginLongitude", "westBoundLongitude", grid.OriginX, box.West, box.East, grid.SpacingX, reversed.Any(IsLongitudeAxis));
                AddMisplaced("gridOriginLatitude", "southBoundLatitude", grid.OriginY, box.South, box.North, grid.SpacingY, reversed.Any(a => !IsLongitudeAxis(a)));

                void AddMisplaced(string originName, string edgeName, double origin, double edge, double opposite, double spacing, bool isReversed)
                {
                    var allowed = (cells * spacing * 1.01) + box.Tolerance;
                    if (Math.Abs(origin - edge) > allowed && !(isReversed && Math.Abs(opposite - origin) <= allowed))
                    {
                        findings.Add(rule.Finding(
                            instance,
                            $"{originName} {origin:0.########} is {Math.Abs(origin - edge) / spacing:0.########} cells from {edgeName} {edge:0.########}",
                            originName,
                            GeographicBounds(view, instance, georeferencing)));
                    }
                }
            }

            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0233</c> (Warning; S-100 Part 10c §10c-9.7):
    /// <c>startSequence</c> starts at index 0 on an axis scanned forwards and
    /// at the last index on one scanned in reverse.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> StartMatchesScanDirection { get; } = Check(
        "100_0233", "The start sequence matches the scan direction", (view, rule, context) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var (instance, grid, _, _) in Grids(view, context))
            {
                if (instance.Text("startSequence") is not { } text || StartSequence(text) is not { } start
                    || instance.EffectiveText("sequencingRule.scanDirection") is not { } direction
                    || ScanAxes(direction) is not { } axes || axes.Count != start.Count)
                {
                    continue;
                }

                for (int i = 0; i < axes.Count; i++)
                {
                    var last = IsLongitudeAxis(axes[i].Name) ? grid.Columns - 1 : grid.Rows - 1;
                    var expected = axes[i].IsReversed ? last : 0;
                    if (start[i] != expected)
                    {
                        findings.Add(rule.Finding(instance, $"startSequence '{text}' starts axis {axes[i].Name} at {start[i]}; scan direction '{direction}' needs {expected}", "startSequence"));
                        break;
                    }
                }
            }

            return findings;
        });

    // ── Tiling, indexes and positioning (§10c-9.8 to §10c-9.10) ─────────

    /// <summary>
    /// <c>S158-100-100_0234</c> (Error; S-100 Part 10c §10c-9.8): a dataset
    /// with a <c>Group_TL</c> has more than one tile.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> MoreThanOneTile { get; } = Check(
        "100_0234", "A tiled dataset has more than one tile", (view, rule, _) => view.Instances
            .Select(i => i.Tiling).OfType<GroupView>()
            .Where(t => t.Integer("numTiles") is <= 1)
            .Select(t => rule.Finding(t, $"numTiles is {t.Integer("numTiles")}; a tiled dataset has more than one", "numTiles")));

    /// <summary>
    /// <c>S158-100-100_0236</c> (Error; S-100 Part 10c §10c-9.8):
    /// <c>Group_TL</c> has the structure of Table 10c-13.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> TilingStructure { get; } = Check(
        "100_0236", "The tiling information group has the structure S-100 gives", (view, rule, _) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var tiling in view.Instances.Select(i => i.Tiling).OfType<GroupView>())
            {
                if (tiling.TypeOf("numTiles") is not { Class: Hdf5TypeClass.Integer })
                {
                    findings.Add(rule.Finding(tiling, $"there is no integer attribute numTiles", "numTiles"));
                }

                if (tiling.TypeOf("tilingScheme") is not { Class: Hdf5TypeClass.Enumeration })
                {
                    findings.Add(rule.Finding(tiling, $"there is no enumeration attribute tilingScheme", "tilingScheme"));
                }

                string[] components = [.. S100Part10cTables.BoundingBox, "tileID"];
                if (tiling.Group.TryGetDatasetType("tiles") is not { Class: Hdf5TypeClass.Compound } tiles)
                {
                    findings.Add(rule.Finding(tiling, $"there is no compound dataset tiles", "tiles"));
                }
                else if (components.Except(tiles.Members.Select(m => m.Name), StringComparer.Ordinal).ToList() is { Count: > 0 } missing)
                {
                    findings.Add(rule.Finding(tiling, $"tiles has no component {string.Join(", ", missing)}", "tiles"));
                }
                else if (tiling.Integer("numTiles") is { } count && tiling.Group.TryGetDatasetShape("tiles") is { } shape && Product(shape) != (ulong)Math.Max(0, count))
                {
                    findings.Add(rule.Finding(tiling, $"tiles has {Product(shape)} records, but numTiles is {count}", "tiles"));
                }
            }

            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0237</c> (Critical; S-100 Part 10c §10c-9.9):
    /// <c>Group_IDX</c> has the structure of Table 10c-14.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> IndexStructure { get; } = Check(
        "100_0237", "The indexes group has the structure S-100 gives", (view, rule, _) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var index in view.Instances.Select(i => i.Indexes).OfType<GroupView>())
            {
                if (index.TypeOf("indexingMethod") is not { Class: Hdf5TypeClass.Enumeration })
                {
                    findings.Add(rule.Finding(index, $"there is no enumeration attribute indexingMethod", "indexingMethod"));
                }

                if (!index.HasDataset("spatialIndex"))
                {
                    findings.Add(rule.Finding(index, $"there is no spatialIndex dataset", "spatialIndex"));
                }
            }

            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0238</c> (Critical; S-100 Part 10c §10c-9.10): a
    /// <c>Positioning</c> group has <c>geometryValues</c>, and
    /// <c>triangles</c> for a TIN.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> PositioningComplete { get; } = Check(
        "100_0238", "A Positioning group has its mandatory datasets", (view, rule, _) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var (instance, positioning) in PositioningGroups(view))
            {
                if (!positioning.HasDataset("geometryValues"))
                {
                    findings.Add(rule.Finding(positioning, $"there is no geometryValues dataset", "geometryValues"));
                }

                if (instance.DataCodingFormat == 7 && !positioning.HasDataset("triangles"))
                {
                    findings.Add(rule.Finding(positioning, $"data coding format 7 needs a triangles dataset", "triangles"));
                }
            }

            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0239</c> (Critical; S-100 Part 10c §10c-9.10):
    /// <c>geometryValues</c> is a list of records of one number per axis,
    /// named as in <c>axisNames</c>, with one record per station, node or time
    /// (Tables 10c-15 and 10c-16).
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> PositioningTypes { get; } = Check(
        "100_0239", "A Positioning group's datasets have the specified types", (view, rule, _) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var (instance, positioning) in PositioningGroups(view))
            {
                if (positioning.Group.TryGetDatasetType("geometryValues") is not { } type)
                {
                    continue; // 100_0238
                }

                var shape = positioning.Group.TryGetDatasetShape("geometryValues");
                if (type.Class != Hdf5TypeClass.Compound || shape is not { Count: 1 })
                {
                    findings.Add(rule.Finding(positioning, $"geometryValues isn't a one-dimensional array of compound records", "geometryValues"));
                    continue;
                }

                var names = type.Members.Select(m => m.Name).ToList();
                if (instance.Container.AxisNames is { } axes && !names.Order(StringComparer.Ordinal).SequenceEqual(axes.Order(StringComparer.Ordinal), StringComparer.Ordinal))
                {
                    findings.Add(rule.Finding(positioning, $"geometryValues has components {string.Join(", ", names)}; axisNames has {string.Join(", ", axes)}", "geometryValues"));
                }

                if (type.Members.Any(m => m.Type.Class != Hdf5TypeClass.Float))
                {
                    findings.Add(rule.Finding(positioning, $"geometryValues has a component that isn't a float", "geometryValues"));
                }

                var (countName, count) = instance.DataCodingFormat switch
                {
                    1 or 8 => ("numberOfStations", instance.Integer("numberOfStations")),
                    3 or 7 => ("numberOfNodes", instance.Integer("numberOfNodes")),
                    4 => ("numberOfTimes", instance.Integer("numberOfTimes") ?? instance.ValuesGroups.FirstOrDefault()?.Integer("numberOfTimes")),
                    _ => (string.Empty, null),
                };
                if (count is >= 0 && shape[0] != (ulong)count)
                {
                    findings.Add(rule.Finding(positioning, $"geometryValues has {shape[0]} positions, but {countName} is {count}", "geometryValues"));
                }
            }

            return findings;
        });

    /// <summary>
    /// <c>S158-100-100_0240</c> (Warning; S-100 Part 10c §10c-9.10): a
    /// <c>Positioning</c> group has no attributes.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> PositioningAttributes { get; } = Check(
        "100_0240", "A Positioning group has no attributes", (view, rule, _) => PositioningGroups(view)
            .SelectMany(p => Unknown(p.Positioning, []).Select(x => rule.Finding(p.Positioning, x.Description, x.Subject))));

    /// <summary>
    /// <c>S158-100-100_0241</c> (Critical; S-100 Part 10c §10c-9.10): an
    /// instance has a <c>Positioning</c> group exactly when its data coding
    /// format is 1, 3, 4, 7 or 8.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> PositioningMatchesFormat { get; } = Check(
        "100_0241", "Only point coverages have a Positioning group", (view, rule, _) => view.Instances
            .Where(i => i.DataCodingFormat is { } format && PositioningFormats.Contains(format) != i.Positioning is not null)
            .Select(i => rule.Finding(i, i.Positioning is null
                ? (ValidationMessage)$"data coding format {i.DataCodingFormat} needs a Positioning group"
                : $"data coding format {i.DataCodingFormat} has no Positioning group, but there is one")));

    // ── Values groups (§10c-9.11) ───────────────────────────────────────

    /// <summary>
    /// <c>S158-100-100_0242</c> (Critical; S-100 Part 10c §10c-9.11): a values
    /// group has a <c>values</c> dataset with the feature type's mandatory
    /// attributes, and the mandatory attributes for its data coding format.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> ValuesGroupComplete { get; } = Check(
        "100_0242", "A values group has its mandatory attributes and values", (view, rule, _) => view.Instances.SelectMany(instance => PerValuesGroup(rule, instance, group =>
        {
            var problems = MissingAttributes(group, instance.DataCodingFormat).ToList();
            if (!group.HasDataset("values"))
            {
                problems.Add(new("values", $"there is no values dataset"));
            }
            else if (instance.Container.Feature is { HasPlainValues: false } feature && group.ValuesType is { Class: Hdf5TypeClass.Compound } type)
            {
                problems.AddRange(feature.Attributes.Where(a => a.IsMandatory && !type.Members.Any(m => string.Equals(m.Name, a.Code, StringComparison.OrdinalIgnoreCase)))
                    .Select(a => new Problem(a.Code, $"values has no component {a.Code}")));
            }

            return problems;
        })));

    /// <summary>
    /// <c>S158-100-100_0243</c> (Critical; S-100 Part 10c §10c-9.11): a values
    /// group's attributes and the components of <c>values</c> have the
    /// specified types, and <c>values</c> has the shape the instance's
    /// metadata gives (Table 10c-17). A regular grid with
    /// <c>dataOffsetCode</c> 5 may be one row and one column smaller (S-104
    /// Ed 2.0.0 §10.2.2.7). Was <c>S102-R-1.1</c>, <c>S104-R-1.1</c>,
    /// <c>S111-R-1.1</c>, <c>S104-STATION-SHAPE</c> and
    /// <c>S111-STATION-SHAPE</c>.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> ValuesTypes { get; } = Check(
        "100_0243", "A values group's attributes and values have the specified types and shape",
        (view, rule, _) => view.Instances.SelectMany(instance => PerValuesGroup(rule, instance, g => ValuesTypeProblems(view, instance, g))),
        everyEdition: true);

    /// <summary>
    /// <c>S158-100-100_0244</c> (Critical; S-100 Part 10c §10c-9.11): the
    /// values of a values group's attributes are ones Table 10c-19 and the
    /// product specification allow, minimums aren't above maximums, and a
    /// station's series doesn't end before it starts.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> ValuesGroupAttributeValues { get; } = Check(
        "100_0244", "A values group's attributes have permitted values", (view, rule, _) => view.Instances.SelectMany(instance => PerValuesGroup(
            rule, instance, group => InvalidValues(group)
                .Concat(Unordered(group, instance.Container.Feature))
                .Concat(ReversedTimes(group, "startDateTime", "endDateTime")))));

    /// <summary>
    /// <c>S158-100-100_0245</c> (Critical; S-100 Part 10c §10c-9.11): except
    /// for moving platforms and stationwise series (data coding formats 4 and
    /// 8), a time series has one values group per time, oldest first. Was
    /// <c>S104-R-2.1</c>, the order part of <c>S111-R-2.1</c>,
    /// <c>S104-STATION-TIME</c> and <c>S111-STATION-TIME</c>.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> TimeSeriesStructure { get; } = Check(
        "100_0245", "A time series has one values group per time, oldest first", (view, rule, _) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var instance in view.Instances.Where(i => i.DataCodingFormat is { } format && TimeSeriesFormats.Contains(format)))
            {
                if (instance.Integer("numberOfTimes") is { } times && times != instance.ValuesGroups.Count)
                {
                    findings.Add(rule.Finding(instance, instance.ValuesGroups.Count == 1
                        ? (ValidationMessage)$"numberOfTimes is {times}, but there is 1 values group"
                        : $"numberOfTimes is {times}, but there are {instance.ValuesGroups.Count} values groups", "numberOfTimes"));
                }

                (DateTime Time, string Text, string Name)? previous = null;
                foreach (var group in instance.ValuesGroups)
                {
                    if (group.Text("timePoint") is not { } text || !Iso8601Text.TryParseDateOrDateTime(text, out var time))
                    {
                        continue; // 100_0242, 100_0244
                    }

                    if (previous is { } earlier && time <= earlier.Time)
                    {
                        findings.Add(rule.Finding(group, $"timePoint {text} isn't later than {earlier.Text} of {earlier.Name}", "timePoint"));
                    }

                    previous = (time, text, group.Name);
                }
            }

            return findings;
        }, everyEdition: true);

    /// <summary>
    /// <c>S158-100-100_0246</c> (Critical; S-100 Part 10c §10c-9.11): values
    /// groups are numbered from 001 without gaps.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> ValuesGroupsSequential { get; } = Check(
        "100_0246", "Values groups are numbered in sequence from 001", (view, rule, _) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var instance in view.Instances)
            {
                var numbers = instance.ValuesGroups
                    .Select(g => ValuesGroupName().Match(g.Name))
                    .Where(m => m.Success)
                    .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
                    .Order().ToList();
                for (int i = 0; i < numbers.Count; i++)
                {
                    if (numbers[i] != i + 1)
                    {
                        findings.Add(rule.Finding(instance, $"values group number {numbers[i]} is where {i + 1} should be"));
                        break;
                    }
                }
            }

            return findings;
        }, everyEdition: true);

    /// <summary>
    /// <c>S158-100-100_0247</c> (Critical; S-100 Part 10c §10c-9.11):
    /// <c>numGRP</c> is the number of values groups.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> ValuesGroupCount { get; } = Check(
        "100_0247", "numGRP is the number of values groups", (view, rule, _) => view.Instances
            .Where(i => i.Integer("numGRP") is { } count && count != i.ValuesGroups.Count)
            .Select(i => rule.Finding(i, i.ValuesGroups.Count == 1
                ? (ValidationMessage)$"numGRP is {i.Integer("numGRP")}, but there is 1 values group"
                : $"numGRP is {i.Integer("numGRP")}, but there are {i.ValuesGroups.Count} values groups", "numGRP")),
        everyEdition: true);

    /// <summary>
    /// <c>S158-100-100_0248</c> (Warning; S-100 Part 10c §10c-9.11): a values
    /// group has only the attributes of Table 10c-19 and the product
    /// specification.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> ValuesGroupAttributesKnown { get; } = Check(
        "100_0248", "A values group has only attributes S-100 or the product defines", (view, rule, _) =>
            view.Instances.SelectMany(i => PerValuesGroup(rule, i, g => Unknown(g, g.AttributeRules.Keys))));

    /// <summary>
    /// <c>S158-100-100_0249</c> (Error; S-100 Part 10c §10c-9.11):
    /// <c>timeRecordInterval</c> is greater than 0.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> TimeIntervalPositive { get; } = Check(
        "100_0249", "A time interval is greater than 0", (view, rule, _) => view.Instances.SelectMany(instance =>
            NotPositive(instance).Select(p => rule.Finding(instance, p.Description, p.Subject)).Concat(PerValuesGroup(rule, instance, NotPositive))),
        everyEdition: true);

    /// <summary>
    /// <c>S158-100-100_0250</c> (Critical; S-100 Part 10c §10c-9.11.1): each
    /// value of a feature oriented grid (data coding format 9) is an
    /// identifier in the <c>featureAttributeTable</c>, or the fill value 0.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> ValuesInTable { get; } = Check(
        "100_0250", "Feature oriented grid values are in the feature attribute table", (view, rule, _) =>
        {
            var findings = new List<ValidationFinding>();
            foreach (var table in Tables(view))
            {
                var known = table.Identifiers.ToHashSet();
                foreach (var instance in table.Container.Instances)
                {
                    findings.AddRange(PerValuesGroup(rule, instance, g =>
                    {
                        var unknown = UsedIdentifiers(table.Container, g).Where(id => id != 0 && !known.Contains(id)).Order().ToList();
                        return unknown.Count == 0 ? [] : [new Problem("values", $"values has {Examples(unknown)}, which featureAttributeTable doesn't")];
                    }));
                }
            }

            return findings;
        }, everyEdition: true);

    /// <summary>
    /// <c>S158-100-100_0251</c> (Critical; S-100 Part 10c §10c-13): a
    /// reference to a vector object in another file has the form
    /// <c>extObjRef:&lt;fileName&gt;:&lt;recordIdentifier&gt;</c>. Text that
    /// starts with <c>extObjRef</c> is taken as such a reference.
    /// </summary>
    public static IValidationRule<S158Part100Hdf5View> ExternalReferences { get; } = Check(
        "100_0251", "References to external objects have the form S-100 gives", (view, rule, _) =>
            Groups(view).SelectMany(g => BadReferences(g).Select(p => rule.Finding(g, p.Description, p.Subject)))
                .Concat(view.Containers.SelectMany(c => c.Instances).SelectMany(i => PerValuesGroup(rule, i, BadReferences))));

    // ── The rule set and its coverage ───────────────────────────────────

    /// <summary>All the rules, in check order.</summary>
    public static ValidationRuleSet<S158Part100Hdf5View> Default { get; } = new(
        PermittedDatatypes,
        ValuesInProductRange,
        CatalogueNames,
        GeneralStructure,
        ValuesGroupNames,
        ValuesGroupLimit,
        RootAttributesKnown,
        RootAttributeTypes,
        RootAttributeValues,
        UserDefinedCoordinateSystem,
        UserDefinedDatum,
        ProjectionMethod,
        SuperfluousCrsAttributes,
        FeatureInformationComplete,
        FeatureInformationTypes,
        FeatureInformationAttributes,
        FeatureInformationNumbers,
        FeaturesDescribed,
        MandatoryAttributesDescribed,
        OptionalAttributesDescribed,
        ContainerComplete,
        ContainerTypes,
        ContainerAttributesKnown,
        ContainerAttributeValues,
        TableIdentifiersPositive,
        TableIdentifiersUsed,
        TableHasContent,
        TableColumnsKnown,
        TableColumnsSimple,
        InstanceComplete,
        InstanceTypes,
        InstanceAttributeValues,
        InstanceAttributesKnown,
        InstanceBoundsInCrsRange,
        InstanceBoundsOrdered,
        InstanceInsideDataset,
        GridOrigin,
        GridSpacingPositive,
        GridSpacingWithinBounds,
        GridSize,
        GridFitsBounds,
        GridOriginAtCorner,
        StartMatchesScanDirection,
        MoreThanOneTile,
        TilingStructure,
        IndexStructure,
        PositioningComplete,
        PositioningTypes,
        PositioningAttributes,
        PositioningMatchesFormat,
        ValuesGroupComplete,
        ValuesTypes,
        ValuesGroupAttributeValues,
        TimeSeriesStructure,
        ValuesGroupsSequential,
        ValuesGroupCount,
        ValuesGroupAttributesKnown,
        TimeIntervalPositive,
        ValuesInTable,
        ExternalReferences);

    /// <summary>
    /// The Part 10c checks no rule implements, by check id, with the reason.
    /// Only one Critical check is among them.
    /// </summary>
    public static IReadOnlyDictionary<string, string> NotImplemented { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["100_0186"] = "HDF5 itself gives each object in a file one address and each link in a group one name, so a file the reader opens can't break this.",
        ["100_0187"] = "An object without a link can't be reached through the HDF5 interface, so the reader never sees one.",
        ["100_0192"] = "Whether a dataset has vector meta-features in a separate file is known only from its exchange set; the root attribute metaFeatures is optional.",
        ["100_0193"] = "Critical. It is about irregular grids (data coding formats 5 and 6), which S-102, S-104 and S-111 don't allow; one is reported by S158-100-100_0214.",
        ["100_0194"] = "It is about the tile index of irregular grids, which S-102, S-104 and S-111 don't allow.",
        ["100_0235"] = "It needs the tiling scheme of a product specification; S-102, S-104 and S-111 define none.",
    };

    /// <summary>
    /// How many of S-158:100 Ed 1.0.0's Part 10c data checks these rules
    /// implement, by class.
    /// </summary>
    public static ValidationCatalogueCoverage CheckCoverage => LazyCheckCoverage.Value;

    private static readonly Lazy<ValidationCatalogueCoverage> LazyCheckCoverage = new(() => S158Part100Checks.Coverage(
        nameof(S158Part100Hdf5Rules),
        S158Part100Checks.ForParts("10c"),
        Default.Rules.Select(r => r.SourceCheck),
        []));

    /// <summary>
    /// Runs every rule on an open file.
    /// </summary>
    /// <param name="file">The file. It must stay open until this returns.</param>
    /// <param name="profile">What the product specification says about the product.</param>
    /// <param name="context">
    /// The validation context. Its
    /// <see cref="ValidationContext.CrsTransformFactory"/> is needed to compare
    /// a projected instance's bounding box with the dataset's.
    /// </param>
    /// <returns>The report.</returns>
    public static ValidationReport Run(IHdf5File file, Hdf5ProductProfile profile, ValidationContext? context = null) =>
        Default.Run(new S158Part100Hdf5View(file, profile), context);
}
