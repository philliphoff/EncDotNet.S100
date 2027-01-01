using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Addins;

namespace EncDotNet.S100.Viewer.ViewModels.Addins;

/// <summary>One declared option previewed inside <see cref="AddinReviewDialogViewModel"/>.</summary>
internal sealed record AddinReviewOptionItem(string Label, string? Description, string? Tags);

/// <summary>One manifest environment variable previewed inside <see cref="AddinReviewDialogViewModel"/>.</summary>
internal sealed record AddinReviewEnvItem(string Name, string Value);

/// <summary>
/// Consent review dialog shown before a discovered or modified local add-in is
/// allowed to run. Neither "Don't run" nor "Run add-in" is the default action.
/// </summary>
internal sealed class AddinReviewDialogViewModel : ViewModelBase
{
    private readonly DiscoveredAddin _addin;
    private readonly AddinHostManager _hostManager;
    private string? _error;

    /// <summary>Creates the review dialog for <paramref name="addin"/>.</summary>
    /// <param name="addin">The discovered add-in to inspect.</param>
    /// <param name="hostManager">The host manager that records the trust decision.</param>
    public AddinReviewDialogViewModel(DiscoveredAddin addin, AddinHostManager hostManager)
    {
        ArgumentNullException.ThrowIfNull(addin);
        ArgumentNullException.ThrowIfNull(hostManager);
        _addin = addin;
        _hostManager = hostManager;

        var manifest = addin.Manifest;
        Services = manifest is null
            ? []
            : [.. manifest.Capabilities.Select(AddinCapabilityLabels.Describe)];
        HostServices = manifest is null
            ? []
            : [.. manifest.HostServices.Select(AddinCapabilityLabels.DescribeHostService)];
        Options = manifest is null
            ? []
            : [.. manifest.Options.Select(FormatOption)];
        EnvironmentEntries = manifest is null
            ? []
            : [.. manifest.Environment.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new AddinReviewEnvItem(kv.Key, kv.Value))];

        AllowCommand = new RelayCommand(Allow, () => manifest is not null);
        DenyCommand = new AsyncRelayCommand(DenyAsync);
        CancelCommand = new RelayCommand(Close);
    }

    /// <summary>Raised when the user explicitly selects Allow or Don't run.</summary>
    public event EventHandler<AddinTrustDecision>? Decided;

    /// <summary>Raised when the dialog should close.</summary>
    public event EventHandler? Closed;

    /// <summary>Dialog heading.</summary>
    public string Title => Strings.AddinReview_Title;

    /// <summary>Add-in display name.</summary>
    public string DisplayName => _addin.DisplayName;

    /// <summary>Add-in identifier.</summary>
    public string AddinId => _addin.Id;

    /// <summary>Add-in version from <c>addin.json</c>.</summary>
    public string Version => _addin.Manifest?.Version ?? string.Empty;

    /// <summary>Optional description from <c>addin.json</c>.</summary>
    public string? Description => _addin.Manifest?.Description;

    /// <summary>Whether <see cref="Description"/> is present.</summary>
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);

    /// <summary>Publisher text (annotated as not verified until code signing exists).</summary>
    public string Publisher => AddinCapabilityLabels.FormatPublisher(_addin.Verification);

    /// <summary>Whether the add-in was previously allowed but its files changed.</summary>
    public bool IsChanged => _addin.TrustState == AddinTrustState.Changed;

    /// <summary>Human-readable capability lines offered by this add-in.</summary>
    public IReadOnlyList<string> Services { get; }

    /// <summary>What the add-in reads from SoundCharts: each host service it asks to be granted.</summary>
    public IReadOnlyList<string> HostServices { get; }

    /// <summary>Whether the add-in reads anything from SoundCharts.</summary>
    public bool HasHostServices => HostServices.Count > 0;

    /// <summary>Exact executable and arguments that will be launched.</summary>
    public string CommandLine => FormatCommandLine(_addin.Manifest);

    /// <summary>Directory containing <c>addin.json</c>.</summary>
    public string Location => _addin.Manifest?.ManifestDirectory ?? _addin.ManifestPath;

    /// <summary>SHA-256 fingerprint of the add-in's files.</summary>
    public string Fingerprint => _addin.ContentHash ?? string.Empty;

    /// <summary>Declared configuration options and secrets.</summary>
    public IReadOnlyList<AddinReviewOptionItem> Options { get; }

    /// <summary>Whether the manifest declares any options.</summary>
    public bool HasOptions => Options.Count > 0;

    /// <summary>Manifest-declared static environment variables.</summary>
    public IReadOnlyList<AddinReviewEnvItem> EnvironmentEntries { get; }

    /// <summary>Whether the manifest declares any environment variables.</summary>
    public bool HasEnvironmentEntries => EnvironmentEntries.Count > 0;

    /// <summary>Error if recording the decision failed.</summary>
    public string? Error
    {
        get => _error;
        private set
        {
            if (SetProperty(ref _error, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    /// <summary>Whether <see cref="Error"/> is set.</summary>
    public bool HasError => !string.IsNullOrWhiteSpace(_error);

    /// <summary>Approves the add-in for its current fingerprint.</summary>
    public RelayCommand AllowCommand { get; }

    /// <summary>Blocks the add-in ("Don't run").</summary>
    public AsyncRelayCommand DenyCommand { get; }

    /// <summary>Dismisses the dialog without changing trust.</summary>
    public RelayCommand CancelCommand { get; }

    private void Allow()
    {
        try
        {
            _hostManager.Allow(_addin.Id);
            Decided?.Invoke(this, AddinTrustDecision.Allowed);
            Close();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Error = ErrorText.WithCode(CodedError.From(ex));
        }
    }

    private async Task DenyAsync()
    {
        try
        {
            await _hostManager.DenyAsync(_addin.Id).ConfigureAwait(true);
            Decided?.Invoke(this, AddinTrustDecision.Denied);
            Close();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Error = ErrorText.WithCode(CodedError.From(ex));
        }
    }

    private void Close() => Closed?.Invoke(this, EventArgs.Empty);

    private static AddinReviewOptionItem FormatOption(AddinManifestOption option)
    {
        var tags = new List<string>(2);
        if (option.Kind == SourceOptionKind.Secret)
        {
            tags.Add(Strings.AddinReview_OptionSecretTag);
        }

        if (option.Required)
        {
            tags.Add(Strings.AddinReview_OptionRequiredTag);
        }

        return new AddinReviewOptionItem(
            Label: string.IsNullOrWhiteSpace(option.Label) ? option.Name : option.Label,
            Description: option.Description,
            Tags: tags.Count > 0 ? string.Join(" · ", tags) : null);
    }

    private static string FormatCommandLine(AddinManifestFile? manifest)
    {
        if (manifest is null)
        {
            return string.Empty;
        }

        var parts = new List<string>(1 + manifest.Arguments.Count) { manifest.ResolveExecutablePath() };
        foreach (var arg in manifest.Arguments)
        {
            parts.Add(arg.Contains(' ') ? $"\"{arg}\"" : arg);
        }

        return string.Join(" ", parts);
    }
}
