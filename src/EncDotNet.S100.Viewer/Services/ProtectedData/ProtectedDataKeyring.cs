using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Viewer.Services.Secrets;

namespace EncDotNet.S100.Viewer.Services.ProtectedData;

/// <summary>
/// The systems SoundCharts opens data-protected datasets as (S-100 Edition 5.2.1
/// Part 15 §15-7.3), and the keys their permits give for an exchange set.
/// </summary>
/// <remarks>
/// Hardware IDs are kept in the platform's secret store; settings hold only a
/// reference to each. The <see cref="HardwareIdVariable"/> environment variable
/// can add one, as it does for <c>s100</c>. A permit is used only when it chains
/// to a Scheme Administrator that is on (§15-7.4.5). No hardware ID is ever
/// logged or shown in a message.
/// </remarks>
internal sealed class ProtectedDataKeyring
{
    /// <summary>The environment variable that can hold a hardware ID.</summary>
    public const string HardwareIdVariable = "S100_HARDWARE_ID";

    private const string SecretPrefix = "part15.system.";

    private readonly ViewerSettings _settings;
    private readonly ISecretStore _secrets;
    private readonly SchemeAdministratorStore _schemeAdministrators;
    private readonly Func<string, string?> _environment;

    public ProtectedDataKeyring(ViewerSettings settings, ISecretStore secrets, SchemeAdministratorStore schemeAdministrators)
        : this(settings, secrets, schemeAdministrators, Environment.GetEnvironmentVariable)
    {
    }

    internal ProtectedDataKeyring(
        ViewerSettings settings,
        ISecretStore secrets,
        SchemeAdministratorStore schemeAdministrators,
        Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentNullException.ThrowIfNull(schemeAdministrators);
        ArgumentNullException.ThrowIfNull(environment);
        _settings = settings;
        _secrets = secrets;
        _schemeAdministrators = schemeAdministrators;
        _environment = environment;
    }

    /// <summary>Saves a system's hardware ID in the secret store and lists the system in settings.</summary>
    /// <param name="hardwareId">The hardware ID.</param>
    /// <param name="name">What to call the system.</param>
    /// <param name="now">The time to record.</param>
    /// <returns>The system's settings entry.</returns>
    /// <exception cref="SecretStoreException">The store refused it; nothing is saved.</exception>
    public ProtectedSystemReference Add(HardwareId hardwareId, string name, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(hardwareId);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        var id = Guid.NewGuid().ToString("N");
        var secret = SecretPrefix + id;
        _secrets.Write(secret, hardwareId.ToString());
        var system = new ProtectedSystemReference { Id = id, Name = name.Trim(), HardwareId = SecretReference.For(secret), AddedAt = now };
        _settings.ProtectedSystems.Add(system);
        _settings.Save();
        return system;
    }

    /// <summary>Forgets a system and deletes its hardware ID.</summary>
    /// <param name="id">The <see cref="ProtectedSystemReference.Id"/>.</param>
    public void Remove(string id)
    {
        if (_settings.ProtectedSystems.FirstOrDefault(s => s.Id == id) is not { } system)
            return;
        if (SecretReference.NameOf(system.HardwareId) is { } secret)
            _secrets.Delete(secret);
        _settings.ProtectedSystems.Remove(system);
        _settings.Save();
    }

    /// <summary>
    /// The keys of an exchange set's protected datasets, from the permit it
    /// carries. Without a system or a permit that can be used, every protected
    /// dataset stays closed and <see cref="ProtectedDataKeys"/> says why.
    /// </summary>
    /// <param name="source">The exchange set's files as stored, rooted where its catalogue is.</param>
    /// <param name="catalogue">Its catalogue.</param>
    /// <param name="cancellationToken">A cancellation token.</param>
    public async Task<ProtectedDataKeys> ReadKeysAsync(
        IAssetSource source, ExchangeCatalogue catalogue, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(catalogue);

        // Read before leaving the UI thread; a secret store can be slow, so its reads come after.
        var references = _settings.ProtectedSystems.Select(s => SecretReference.NameOf(s.HardwareId)).OfType<string>().ToArray();
        var anchors = new TrustAnchorOptions { TrustedRoots = _schemeAdministrators.TrustAnchors().TrustedRoots };
        return await Task.Run(async () =>
        {
            var systems = references.Select(_secrets.Read)
                .Append(_environment(HardwareIdVariable))
                .Select(TryParse)
                .OfType<HardwareId>()
                .Distinct()
                .Select(id => new DataClientSystem(id))
                .ToArray();
            var permit = await PermitSignatureVerifier.AuthenticateExchangeSetAsync(source, anchors, cancellationToken).ConfigureAwait(false);
            PermitFile[] permits = permit?.PermitFile is { } file ? [file] : [];
            return new ProtectedDataKeys(
                new PermitKeyProvider(new PermitStore(systems, permits), catalogue),
                HasSystem: systems.Length > 0,
                PermitFailure: permit?.Failure);
        }, cancellationToken).ConfigureAwait(true);
    }

    private static HardwareId? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        try
        {
            return HardwareId.Parse(text.Trim());
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

/// <summary>The keys of one exchange set's protected datasets.</summary>
/// <param name="Provider">Evaluates the permit and unwraps the cell keys.</param>
/// <param name="HasSystem">Whether SoundCharts has a hardware ID to open them with.</param>
/// <param name="PermitFailure">Why the set's own permit isn't used, or <see langword="null"/>.</param>
internal sealed record ProtectedDataKeys(PermitKeyProvider Provider, bool HasSystem, ProtectionFailure? PermitFailure)
{
    /// <summary>Why a protected dataset can't be opened, or <see langword="null"/> when a permit allows it.</summary>
    /// <param name="datasetPath">The dataset's path in the exchange set.</param>
    public ProtectedDataProblem? WhyClosed(string datasetPath)
    {
        if (Provider.Evaluate(datasetPath).Failure is not { } failure)
            return null;
        // Without a system no permit can help, so that comes first.
        return !HasSystem ? ProtectedDataProblem.NoSystem
            : ProtectedDataProblems.From(failure == ProtectionFailure.PermitMissing ? PermitFailure ?? failure : failure);
    }
}
