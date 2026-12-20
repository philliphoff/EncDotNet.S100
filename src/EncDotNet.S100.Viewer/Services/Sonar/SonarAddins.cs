using System.Globalization;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.Sonar.V1;
using EncDotNet.S100.Addins.Sonar;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Secrets;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Services.Sonar;

/// <summary>
/// The sonars that other programs supply (#2161): add-ins in the add-ins
/// folder, which are put on the list switched off, and remote endpoints. It
/// opens them, keeps their secrets in the secret store, and takes an input
/// whose service says its pings are made up for a simulated one.
/// </summary>
internal sealed class SonarAddins : IDisposable
{
    private const string AddinPrefix = "addin:";
    private const string RemoteSecretPrefix = "sonar.";

    private readonly SonarState _state;
    private readonly AddinHostManager _addins;
    private readonly ISecretStore? _secrets;
    private readonly Action<Action> _post;
    private readonly TimeProvider _time;
    private readonly ILoggerFactory _loggers;
    private bool _disposed;

    /// <summary>Creates it, and puts the add-ins that are there on the list.</summary>
    /// <param name="state">The sonar's set-up.</param>
    /// <param name="addins">The add-ins.</param>
    /// <param name="secrets">The secret store, or <see langword="null"/> for none.</param>
    /// <param name="directory">The add-ins folder.</param>
    /// <param name="post">Runs work on the UI thread.</param>
    /// <param name="time">The clock.</param>
    /// <param name="loggers">Makes the loggers.</param>
    public SonarAddins(
        SonarState state, AddinHostManager addins, ISecretStore? secrets, string directory, Action<Action> post, TimeProvider time, ILoggerFactory loggers)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(addins);
        ArgumentNullException.ThrowIfNull(directory);
        ArgumentNullException.ThrowIfNull(post);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(loggers);
        _state = state;
        _addins = addins;
        _secrets = secrets;
        Directory = directory;
        _post = post;
        _time = time;
        _loggers = loggers;
        _addins.Changed += OnAddinsChanged;
        AddMissing();
    }

    /// <summary>Raised on the UI thread when an add-in was found, allowed, blocked or changed.</summary>
    public event EventHandler? Changed;

    /// <summary>The add-ins folder.</summary>
    public string Directory { get; }

    /// <summary>Looks in the add-ins folder again.</summary>
    /// <returns>Whether a sonar was found that wasn't on the list.</returns>
    public bool FindNew()
    {
        var before = _state.Current.Inputs.Count;
        _addins.Refresh();
        AddMissing();
        return _state.Current.Inputs.Count > before;
    }

    /// <summary>Finds an input's add-in.</summary>
    /// <param name="input">The input.</param>
    /// <returns>The add-in, or <see langword="null"/> when the input isn't one or it has gone.</returns>
    public DiscoveredAddin? Find(SonarInput input) =>
        input.Kind == SonarInputKind.Addin && _addins.Get(input.Address) is { Manifest: not null } addin
            && addin.SupportsCapability(AddinCapabilities.SonarProviderV1) ? addin : null;

    /// <summary>Says why an input can't be used as it is.</summary>
    /// <param name="input">The input.</param>
    /// <returns>The reason, for the user; <see langword="null"/> when there's none, or it isn't an add-in.</returns>
    public string? Problem(SonarInput input)
    {
        if (input.Kind != SonarInputKind.Addin)
            return null;
        return Find(input) switch
        {
            null => Strings.AisInput_AddinMissing,
            { IsAllowed: true } => null,
            { TrustState: AddinTrustState.Changed } => Strings.AisInputs_Problem_Changed,
            { TrustState: AddinTrustState.Denied } => Strings.AisInputs_Problem_Blocked,
            _ => Strings.AisInputs_Problem_NeedsReview,
        };
    }

    /// <summary>The options of an input's add-in.</summary>
    /// <param name="input">The input.</param>
    /// <returns>The options with their defaults; empty for any other input.</returns>
    public IReadOnlyList<(SourceOptionField Field, string? Default)> Options(SonarInput input)
    {
        if (Find(input)?.Manifest is not { } manifest)
            return [];
        var defaults = AddinOptionSchemaMapper.ToDefaultOptions(manifest);
        return [.. AddinOptionSchemaMapper.ToSourceOptionFields(manifest).Select(f => (f, defaults.GetValueOrDefault(f.Name)))];
    }

    /// <summary>Whether an option is supplied by its environment variable.</summary>
    /// <param name="field">The option.</param>
    public static bool IsFromEnvironment(SourceOptionField field) =>
        field.EnvironmentVariable is { } variable && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable));

    /// <summary>
    /// What says whether an open input must be opened again: it's different once
    /// an add-in is allowed, blocked, replaced or taken away.
    /// </summary>
    /// <param name="input">The input.</param>
    public object? Version(SonarInput input) =>
        input.Kind == SonarInputKind.Addin ? (Find(input)?.ContentHash, Problem(input)) : null;

    /// <summary>Makes the source of an add-in or a remote endpoint.</summary>
    /// <param name="input">The input.</param>
    /// <returns>The source.</returns>
    /// <exception cref="InvalidOperationException">It can't be used as it is; the message is for the user.</exception>
    public ISonarSource Open(SonarInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var metadata = new SonarSourceMetadata { Id = input.Id, DisplayName = input.DisplayName, Kind = input.SourceKind };
        var logger = _loggers.CreateLogger<GrpcSonarSource>();
        void Learn(SonarProviderCapabilities sonar) => _post(() => SetSimulated(input, sonar.IsSimulated));
        if (input.Kind == SonarInputKind.Remote)
        {
            if (SonarInput.RemoteAddress(input.Address) is not { } address)
                throw new InvalidOperationException(SonarInput.AddressError(input.Kind, input.Address));
            var config = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (name, value) in input.Options ?? SonarInput.NoOptions)
            {
                if ((SecretReference.NameOf(value) is { } secret ? ReadOwnSecret(input, secret) : value) is { } text)
                    config[name] = text;
            }

            return GrpcSonarSource.ForEndpoint(address, metadata, config, _time, Learn, logger: logger);
        }

        if (Problem(input) is { } problem || Find(input)?.Manifest is not { } manifest)
            throw new InvalidOperationException(Problem(input) ?? Strings.AisInput_AddinMissing);
        var options = Config(manifest);
        if (AddinOptionSchemaMapper.ToSourceOptionFields(manifest)
                .FirstOrDefault(f => f.Required && string.IsNullOrWhiteSpace(options.GetValueOrDefault(f.Name))) is { } missing)
        {
            throw new InvalidOperationException(string.Format(CultureInfo.CurrentCulture, Strings.AisInput_OptionMissingFormat, missing.Label));
        }

        return GrpcSonarSource.ForAddin(_addins, manifest.Id, metadata, Config, _time, Learn, logger: logger);

        Dictionary<string, string> Config(AddinManifestFile file) =>
            AddinSecretScope.ResolveConfig(file, input.Options, name => _secrets?.Read(name), Environment.GetEnvironmentVariable);
    }

    /// <summary>Puts an input's secrets in the secret store, and a reference to each in its place.</summary>
    /// <param name="input">The input as it was entered.</param>
    /// <param name="fields">Its options.</param>
    /// <returns>The input to keep.</returns>
    /// <exception cref="SecretStoreException">The store refused a secret, or there's none.</exception>
    public SonarInput StoreSecrets(SonarInput input, IEnumerable<SourceOptionField> fields)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Options is null)
            return input;
        var options = new Dictionary<string, string>(input.Options, StringComparer.Ordinal);
        foreach (var field in fields.Where(static f => f.Kind == SourceOptionKind.Secret))
        {
            if (options.GetValueOrDefault(field.Name) is not { Length: > 0 } value || SecretReference.IsReference(value))
                continue;
            if (_secrets is null)
                throw new SecretStoreException(Strings.SonarInputs_Error_NoSecretStore);
            var name = input.Kind == SonarInputKind.Addin ? AddinSecretScope.SecretName(input.Address, field.Name) : RemoteSecret(input, field.Name);
            _secrets.Write(name, value);
            options[field.Name] = SecretReference.For(name);
        }

        return input with { Options = options };
    }

    /// <summary>Deletes the secrets of an endpoint that aren't used any more. An add-in's stay: its AIS or position input may use them.</summary>
    /// <param name="old">The input as it was.</param>
    /// <param name="kept">The input now, or <see langword="null"/> when it was removed.</param>
    public void DeleteSecrets(SonarInput old, SonarInput? kept)
    {
        ArgumentNullException.ThrowIfNull(old);
        if (old is not { Kind: SonarInputKind.Remote, Options: { } options })
            return;
        foreach (var (name, value) in options)
        {
            if (SecretReference.NameOf(value) is not { } secret || kept?.Options?.GetValueOrDefault(name) == value || !IsOwnSecret(old, secret))
                continue;
            try
            {
                _secrets?.Delete(secret);
            }
            catch (SecretStoreException)
            {
                // It's of no use without the input.
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _addins.Changed -= OnAddinsChanged;
    }

    private static string RemoteSecret(SonarInput input, string option) => $"{RemoteSecretPrefix}{input.Id}.{option}";

    // Settings can be edited by hand: an endpoint mustn't be sent another input's secret.
    private static bool IsOwnSecret(SonarInput input, string secret) => secret.StartsWith(RemoteSecret(input, string.Empty), StringComparison.Ordinal);

    private string? ReadOwnSecret(SonarInput input, string secret) => IsOwnSecret(input, secret) ? _secrets?.Read(secret) : null;

    private void OnAddinsChanged(object? sender, EventArgs e) => _post(() =>
    {
        AddMissing();
        Changed?.Invoke(this, EventArgs.Empty);
    });

    private void AddMissing()
    {
        if (_disposed)
            return;
        foreach (var addin in _addins.GetByCapability(AddinCapabilities.SonarProviderV1).Where(static a => a.Manifest is not null))
        {
            var isListed = _state.Current.Inputs.Any(i => i.Kind == SonarInputKind.Addin && string.Equals(i.Address, addin.Id, StringComparison.OrdinalIgnoreCase));
            if (!isListed)
                _state.Update(c => c.WithInput(new SonarInput { Id = AddinPrefix + addin.Id, Kind = SonarInputKind.Addin, Address = addin.Id, Name = addin.DisplayName }));
        }
    }

    /// <summary>
    /// Keeps what a service said about its pings. Made-up ones must never join
    /// real ones, and an add-in mustn't switch a real sonar off: it's switched
    /// off itself instead.
    /// </summary>
    /// <param name="opened">The input that was opened.</param>
    /// <param name="isSimulated">Whether its pings are made up.</param>
    internal void SetSimulated(SonarInput opened, bool isSimulated)
    {
        if (_disposed)
            return;
        _state.Update(c =>
            c.Inputs.FirstOrDefault(i => i.Id == opened.Id) is not { } input || input.Address != opened.Address || input.IsSimulated == isSimulated
                ? c
                : c.WithInput(input with { IsSimulated = isSimulated, IsOn = input.IsOn && (!isSimulated || !c.InputsOn.Any(i => i.Id != input.Id)) }));
    }
}
