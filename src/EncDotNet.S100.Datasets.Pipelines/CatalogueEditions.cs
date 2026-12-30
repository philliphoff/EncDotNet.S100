using System.Collections.Concurrent;
using EncDotNet.S100.Core;
using EncDotNet.S100.Features;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Portrayals;
using EncDotNet.S100.Portrayals.Themes;
using EncDotNet.S100.Specifications;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// Chooses which bundled catalogue edition draws each chart of a product that
/// bundles several, from a per-product <see cref="CatalogueEditionPolicy"/>
/// (<see cref="CatalogueEditionPolicy.Latest"/> unless set).
/// </summary>
/// <remarks>
/// <para>
/// Every processor whose product has a bundled catalogue resolves its feature
/// and portrayal catalogues through <see cref="Select(string, SpecVersion?)"/>
/// (see <see cref="ICatalogueEditionProcessor"/>), so a product gains the
/// choice as soon as a second edition is bundled.
/// </para>
/// <para>
/// The managers' unversioned slot (<c>SpecRef("S-101", default)</c>) holds the
/// catalogue the host registered for the product: the latest bundled edition,
/// or a custom one. The constructor also registers every older bundled edition
/// in a versioned slot (<c>SpecRef("S-101", 2.0.0)</c>), without opening it. A
/// chart drawn with the latest edition uses the unversioned slot, as it did
/// before editions could be chosen; a chart drawn with an older one uses its
/// versioned slot.
/// </para>
/// <para>
/// A custom catalogue wins over the policy for its kind (the viewer's
/// precedence: command line, custom, policy, bundled): a host that registers
/// one calls <see cref="SetOverride"/>, and that kind then always comes from
/// the unversioned slot. The returned <see cref="CatalogueEditionChoice"/>
/// still says which bundled edition the policy chose.
/// </para>
/// <para>Thread-safe. Create it where the host registers its catalogues, on the thread that does.</para>
/// </remarks>
public sealed class CatalogueEditions
{
    private readonly ConcurrentDictionary<string, CatalogueEditionPolicy> _policies = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (bool Feature, bool Portrayal)> _overrides = new(StringComparer.Ordinal);
    private readonly IReadOnlyDictionary<string, IReadOnlyList<SpecVersion>> _editions;
    private readonly IReadOnlyList<CatalogueEditionBundle> _olderPortrayalBundles;
    private readonly PortrayalCatalogueManager _portrayals;
    private ChartTheme _chartTheme = ChartTheme.Ecdis;

    /// <summary>
    /// Creates the service and registers every bundled edition but the latest
    /// of each product with <paramref name="features"/> and
    /// <paramref name="portrayals"/>, in versioned slots, unopened.
    /// </summary>
    /// <param name="features">The feature catalogue manager processors read.</param>
    /// <param name="portrayals">The portrayal catalogue manager processors read.</param>
    public CatalogueEditions(FeatureCatalogueManager features, PortrayalCatalogueManager portrayals)
        : this(features, portrayals, CatalogueEditionBundle.Bundled)
    {
    }

    /// <summary>
    /// Creates the service over <paramref name="editions"/> instead of the
    /// editions bundled in <c>EncDotNet.S100.Specifications</c>, and registers
    /// every edition but the latest of each product with
    /// <paramref name="features"/> and <paramref name="portrayals"/>, in
    /// versioned slots, unopened. The latest edition of each product is read
    /// from the unversioned slot, which the host registers.
    /// </summary>
    /// <param name="features">The feature catalogue manager processors read.</param>
    /// <param name="portrayals">The portrayal catalogue manager processors read.</param>
    /// <param name="editions">
    /// The catalogue editions to choose from, e.g.
    /// <see cref="CatalogueEditionBundle.Bundled"/> plus an edition a host
    /// installs itself.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="editions"/> lists a product's edition twice.</exception>
    public CatalogueEditions(
        FeatureCatalogueManager features, PortrayalCatalogueManager portrayals, IEnumerable<CatalogueEditionBundle> editions)
    {
        ArgumentNullException.ThrowIfNull(features);
        ArgumentNullException.ThrowIfNull(portrayals);
        ArgumentNullException.ThrowIfNull(editions);
        _portrayals = portrayals;

        var byProduct = new Dictionary<string, List<CatalogueEditionBundle>>(StringComparer.Ordinal);
        foreach (var edition in editions)
        {
            ArgumentNullException.ThrowIfNull(edition, nameof(editions));
            var name = SpecName.Normalize(edition.Product);
            if (!byProduct.TryGetValue(name, out var list))
                byProduct[name] = list = [];
            if (list.Any(e => e.Version == edition.Version))
                throw new ArgumentException($"{name} edition {edition.Version} is listed twice.", nameof(editions));
            list.Add(edition);
        }

        var olderPortrayals = new List<CatalogueEditionBundle>();
        foreach (var (name, list) in byProduct)
        {
            list.Sort((a, b) => a.Version.CompareTo(b.Version));
            foreach (var edition in list.Take(list.Count - 1))
            {
                var slot = new SpecRef(name, edition.Version);
                if (edition.FeatureCatalogue is { } fc)
                    features.SetSource(slot, fc());
                if (edition.PortrayalCatalogue is { } pc)
                {
                    portrayals.SetSource(slot, pc);
                    olderPortrayals.Add(edition);
                }
            }
        }

        _olderPortrayalBundles = olderPortrayals;

        _editions = byProduct.ToDictionary(
            kv => kv.Key,
            kv => (IReadOnlyList<SpecVersion>)[.. kv.Value.Select(e => e.Version)],
            StringComparer.Ordinal);
    }

    /// <summary>
    /// Raised after <see cref="SetPolicy(string, CatalogueEditionPolicy)"/> changes a product's policy, with the
    /// product in <see cref="CataloguesChangedEventArgs.Spec"/>, on the thread
    /// that changed it. Charts of the product should be drawn again.
    /// </summary>
    public event EventHandler<CataloguesChangedEventArgs>? PolicyChanged;

    /// <summary>
    /// The chart theme currently applied to older bundled portrayal catalogue
    /// slots managed by this instance.
    /// </summary>
    public ChartTheme ChartTheme => _chartTheme;

    /// <summary>
    /// Applies <paramref name="theme"/> to every older bundled portrayal
    /// catalogue slot that supports chart themes (currently S-101, e.g. 2.0.0),
    /// evicting cached providers in the underlying
    /// <see cref="PortrayalCatalogueManager"/>.
    /// </summary>
    /// <param name="theme">The chart theme to apply.</param>
    public void SetTheme(ChartTheme theme)
    {
        if (_chartTheme == theme)
            return;

        _chartTheme = theme;
        foreach (var bundle in _olderPortrayalBundles)
        {
            if (bundle.PortrayalCatalogue is not { } pc || !ChartThemeOverlay.SupportsTheme(bundle.Product))
                continue;

            var slot = new SpecRef(SpecName.Normalize(bundle.Product), bundle.Version);
            _portrayals.SetSource(slot, () => ChartThemeOverlay.Apply(pc(), theme));
        }
    }

    /// <summary>The policy for <paramref name="product"/>; <see cref="CatalogueEditionPolicy.Latest"/> unless set.</summary>
    /// <param name="product">The product, e.g. <c>"S-101"</c> or <c>"S101"</c>.</param>
    /// <returns>The policy.</returns>
    public CatalogueEditionPolicy GetPolicy(string product) =>
        _policies.TryGetValue(SpecName.Normalize(product), out var policy) ? policy : CatalogueEditionPolicy.Latest;

    /// <summary>
    /// Sets the policy for <paramref name="product"/> and raises
    /// <see cref="PolicyChanged"/> when it changed. A pinned version needn't be
    /// bundled: charts are then drawn with the latest edition and the choice
    /// says <see cref="CatalogueEditionReason.PinUnavailable"/>.
    /// </summary>
    /// <param name="product">The product, e.g. <c>"S-101"</c>.</param>
    /// <param name="policy">The policy.</param>
    public void SetPolicy(string product, CatalogueEditionPolicy policy)
    {
        var name = SpecName.Normalize(product);
        var previous = GetPolicy(name);
        _policies[name] = policy;
        if (previous != policy)
            PolicyChanged?.Invoke(this, new CataloguesChangedEventArgs(new SpecRef(name, default)));
    }

    /// <summary>
    /// Sets <paramref name="policy"/> for every product in
    /// <see cref="VersionedProducts"/>, as a command-line option that names no
    /// product does.
    /// </summary>
    /// <param name="policy">The policy.</param>
    public void SetPolicy(CatalogueEditionPolicy policy)
    {
        foreach (var product in VersionedProducts)
            SetPolicy(product, policy);
    }

    /// <summary>
    /// The products whose catalogues are bundled at more than one edition, so a
    /// policy can change which draws, e.g. <c>["S-101"]</c>.
    /// </summary>
    public static IReadOnlyList<string> VersionedProducts { get; } =
        [.. Specification.AvailableSpecs
            .Where(p => Specification.GetCatalogueVersions(p).Count > 1)
            .Select(SpecName.Normalize)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];

    /// <summary>
    /// Says whether the host registered its own feature or portrayal catalogue
    /// for <paramref name="product"/> in the unversioned slot. That catalogue
    /// then draws every chart, whatever the policy.
    /// </summary>
    /// <param name="product">The product, e.g. <c>"S-101"</c>.</param>
    /// <param name="featureCatalogue">Whether a custom feature catalogue is registered.</param>
    /// <param name="portrayalCatalogue">Whether a custom portrayal catalogue is registered.</param>
    public void SetOverride(string product, bool featureCatalogue, bool portrayalCatalogue) =>
        _overrides[SpecName.Normalize(product)] = (featureCatalogue, portrayalCatalogue);

    /// <summary>The bundled catalogue versions of <paramref name="product"/>, oldest first; empty when it has none.</summary>
    /// <param name="product">The product, e.g. <c>"S-101"</c>.</param>
    /// <returns>The versions.</returns>
    public static IReadOnlyList<SpecVersion> GetBundledVersions(string product) =>
        Specification.GetCatalogueVersions(product);

    /// <summary>
    /// The catalogue editions this service chooses from for
    /// <paramref name="product"/>, oldest first: the
    /// <see cref="GetBundledVersions">bundled</see> ones unless it was created
    /// with others. Empty when it has none.
    /// </summary>
    /// <param name="product">The product, e.g. <c>"S-122"</c>.</param>
    /// <returns>The versions.</returns>
    public IReadOnlyList<SpecVersion> GetEditions(string product) =>
        _editions.TryGetValue(SpecName.Normalize(product), out var versions) ? versions : [];

    /// <summary>
    /// Chooses the edition that draws a chart of <paramref name="product"/>
    /// declaring <paramref name="declared"/>, and the manager slots to read its
    /// catalogues from.
    /// </summary>
    /// <param name="product">The product, e.g. <c>"S-101"</c>.</param>
    /// <param name="declared">The edition the chart declares, or <see langword="null"/>.</param>
    /// <returns>The choice and slots.</returns>
    /// <remarks>
    /// A product with fewer than two editions has nothing to choose: the
    /// choice says <see cref="CatalogueEditionReason.NotVersioned"/> and the
    /// unversioned slots draw, so its datasets look as they did before
    /// editions could be chosen (design note <c>catalogue-versions-ux.md</c> D3).
    /// </remarks>
    public CatalogueSelection Select(string product, SpecVersion? declared) =>
        Select(product, GetEditions(product), declared, GetPolicy(product), _overrides.GetValueOrDefault(SpecName.Normalize(product)));

    /// <summary>
    /// The selection when no <see cref="CatalogueEditions"/> is configured: the
    /// latest bundled edition, from the unversioned slots.
    /// </summary>
    /// <param name="product">The product, e.g. <c>"S-101"</c>.</param>
    /// <param name="declared">The edition the chart declares, or <see langword="null"/>.</param>
    /// <returns>The choice and slots.</returns>
    public static CatalogueSelection SelectLatest(string product, SpecVersion? declared) =>
        Select(product, Specification.GetCatalogueVersions(product), declared, CatalogueEditionPolicy.Latest, (true, true));

    /// <summary>
    /// The feature catalogue slot a chart of <paramref name="product"/>
    /// declaring <paramref name="declared"/> is validated against, whatever
    /// edition draws it: the bundled edition with the same major.minor (its
    /// newest clarification), else the latest. S-158 checks a dataset against
    /// the feature catalogue of the product edition it was made for, so a 2.0
    /// cell isn't faulted for 2.0 classes that 2.1.0 renamed.
    /// </summary>
    /// <param name="product">The product, e.g. <c>"S-101"</c>.</param>
    /// <param name="declared">The edition the chart declares, or <see langword="null"/>.</param>
    /// <returns>The feature catalogue slot.</returns>
    public static SpecRef ValidationFeatureCatalogue(string product, SpecVersion? declared) =>
        Select(product, Specification.GetCatalogueVersions(product), declared, CatalogueEditionPolicy.MatchChart, (false, false)).FeatureCatalogue;

    /// <summary>
    /// The feature catalogue decoder a chart of <paramref name="product"/>
    /// declaring <paramref name="declared"/> is validated with
    /// (<see cref="ValidationFeatureCatalogue"/>). An older edition comes from
    /// <paramref name="features"/>' versioned slot when a
    /// <see cref="CatalogueEditions"/> registered it, else straight from the
    /// bundled catalogue.
    /// </summary>
    /// <param name="features">The host's feature catalogues.</param>
    /// <param name="product">The product, e.g. <c>"S-101"</c>.</param>
    /// <param name="declared">The edition the chart declares, or <see langword="null"/>.</param>
    /// <returns>The decoder, or <see langword="null"/> when no catalogue is available.</returns>
    public static FeatureCatalogueDecoder? ValidationDecoder(FeatureCatalogueManager features, string product, SpecVersion? declared)
    {
        ArgumentNullException.ThrowIfNull(features);
        var slot = ValidationFeatureCatalogue(product, declared);
        if (slot.Edition == default)
            return features.GetDecoder(slot);
        return features.GetDecoder(slot) ?? BundledDecoders.GetOrAdd(slot, s => new Lazy<FeatureCatalogueDecoder?>(() =>
        {
            using var stream = Specification.TryOpenFeatureCatalogue(s.Name, s.Edition);
            return stream is null ? null : new FeatureCatalogueDecoder(FeatureCatalogueReader.Read(stream));
        })).Value;
    }

    private static readonly ConcurrentDictionary<SpecRef, Lazy<FeatureCatalogueDecoder?>> BundledDecoders = new();

    private static CatalogueSelection Select(
        string product, IReadOnlyList<SpecVersion> versions, SpecVersion? declared, CatalogueEditionPolicy policy, (bool Feature, bool Portrayal) overrides)
    {
        var name = SpecName.Normalize(product);

        // One edition leaves nothing to choose (D3): report it as not versioned.
        if (versions.Count < 2)
            versions = [];
        var choice = CatalogueEditionChoice.Resolve(policy, versions, declared);
        var unversioned = new SpecRef(name, default);
        if (choice.Edition is not { } edition || edition == versions[^1])
            return new CatalogueSelection(choice, unversioned, unversioned);

        var versioned = new SpecRef(name, edition);
        return new CatalogueSelection(
            choice,
            overrides.Feature ? unversioned : versioned,
            overrides.Portrayal ? unversioned : versioned);
    }
}

/// <summary>
/// The catalogue edition chosen for a chart and the manager slots its
/// catalogues are read from.
/// </summary>
/// <param name="Choice">The edition chosen, and why.</param>
/// <param name="FeatureCatalogue">The <see cref="FeatureCatalogueManager"/> slot to read.</param>
/// <param name="PortrayalCatalogue">The <see cref="PortrayalCatalogueManager"/> slot to read.</param>
public sealed record CatalogueSelection(CatalogueEditionChoice Choice, SpecRef FeatureCatalogue, SpecRef PortrayalCatalogue);
