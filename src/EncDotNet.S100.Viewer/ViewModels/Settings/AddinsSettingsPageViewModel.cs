using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Addins;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>One discovered local add-in row in Settings → Add-ins.</summary>
internal sealed class AddinSettingsItemViewModel : ViewModelBase
{
    private readonly DiscoveredAddin _addin;
    private readonly AddinAlertService? _alerts;

    /// <summary>Creates the row.</summary>
    /// <param name="addin">The discovered add-in snapshot.</param>
    /// <param name="review">Opens the consent/details review dialog.</param>
    /// <param name="revoke">Revokes trust and stops the add-in.</param>
    /// <param name="alerts">Shows add-ins' alerts, or <see langword="null"/> to offer no <b>Raise alerts</b> toggle.</param>
    public AddinSettingsItemViewModel(
        DiscoveredAddin addin,
        Action<DiscoveredAddin> review,
        Func<string, Task> revoke,
        AddinAlertService? alerts = null)
    {
        ArgumentNullException.ThrowIfNull(addin);
        ArgumentNullException.ThrowIfNull(review);
        ArgumentNullException.ThrowIfNull(revoke);
        _addin = addin;
        _alerts = alerts;

        ReviewCommand = new RelayCommand(() => review(_addin), () => _addin.Manifest is not null);
        RevokeCommand = new AsyncRelayCommand(() => revoke(_addin.Id), () => CanRevoke);
    }

    /// <summary>The underlying snapshot.</summary>
    public DiscoveredAddin Addin => _addin;

    /// <summary>Identifier.</summary>
    public string Id => _addin.Id;

    /// <summary>Display name.</summary>
    public string DisplayName => _addin.DisplayName;

    /// <summary>Version text (e.g. <c>v1.0.0</c>), or empty for invalid manifests.</summary>
    public string VersionText => string.IsNullOrWhiteSpace(_addin.Manifest?.Version)
        ? string.Empty
        : string.Format(CultureInfo.CurrentCulture, Strings.Addins_VersionFormat, _addin.Manifest.Version);

    /// <summary>Whether <see cref="VersionText"/> is present.</summary>
    public bool HasVersion => !string.IsNullOrEmpty(VersionText);

    /// <summary>Publisher text (including unverified note).</summary>
    public string Publisher => AddinCapabilityLabels.FormatPublisher(_addin.Verification);

    /// <summary>Offered services summary, or empty for invalid manifests.</summary>
    public string ServicesSummary => _addin.Manifest is null
        ? string.Empty
        : AddinCapabilityLabels.Summarize(_addin.Manifest.Capabilities);

    /// <summary>Whether <see cref="ServicesSummary"/> is present.</summary>
    public bool HasServices => !string.IsNullOrEmpty(ServicesSummary);

    /// <summary>Manifest directory or file path.</summary>
    public string Location => _addin.Manifest?.ManifestDirectory ?? _addin.ManifestPath;

    /// <summary>Validation error for invalid manifests.</summary>
    public string? Error => _addin.Error;

    /// <summary>Whether <see cref="Error"/> is present.</summary>
    public bool HasError => !string.IsNullOrWhiteSpace(Error);

    /// <summary>Human-readable trust and runtime state.</summary>
    public string StateText => _addin.TrustState switch
    {
        AddinTrustState.PendingReview => Strings.Addins_State_PendingReview,
        AddinTrustState.Changed => Strings.Addins_State_Changed,
        AddinTrustState.Denied => Strings.Addins_State_Denied,
        AddinTrustState.Invalid => Strings.Addins_State_Invalid,
        AddinTrustState.Allowed when _addin.IsRunning => Strings.Addins_State_AllowedRunning,
        AddinTrustState.Allowed when _addin.IsSessionAllowed => Strings.Addins_State_AllowedSession,
        _ => Strings.Addins_State_AllowedIdle,
    };

    /// <summary>Whether the row needs user attention (new or changed).</summary>
    public bool NeedsReview => _addin.TrustState is AddinTrustState.PendingReview or AddinTrustState.Changed;

    /// <summary>Whether the row represents an invalid or blocked add-in.</summary>
    public bool IsWarning => _addin.TrustState is AddinTrustState.PendingReview or AddinTrustState.Changed;

    /// <summary>Whether the row represents an invalid manifest.</summary>
    public bool IsError => _addin.TrustState == AddinTrustState.Invalid;

    /// <summary>Whether the add-in is currently allowed and running.</summary>
    public bool IsRunning => _addin.IsRunning;

    /// <summary>Whether Review… should be shown as the primary action.</summary>
    public bool CanReview => _addin.Manifest is not null && _addin.TrustState is AddinTrustState.PendingReview or AddinTrustState.Changed or AddinTrustState.Denied;

    /// <summary>Whether Details… should be shown for an already-allowed add-in.</summary>
    public bool CanShowDetails => _addin.Manifest is not null && _addin.TrustState == AddinTrustState.Allowed;

    /// <summary>Whether Revoke can remove a persisted allow decision.</summary>
    public bool CanRevoke => _addin.TrustState == AddinTrustState.Allowed && !_addin.IsSessionAllowed;

    /// <summary>Whether the row offers the <b>Raise alerts</b> toggle: the add-in offers <c>alerts.provider.v1</c> (#2178).</summary>
    public bool OffersAlerts => _alerts is not null && AddinAlertService.OffersAlerts(_addin);

    /// <summary>Whether <see cref="RaiseAlerts"/> can be switched: the add-in is allowed.</summary>
    public bool CanRaiseAlerts => OffersAlerts && _addin.TrustState == AddinTrustState.Allowed;

    /// <summary>Whether the add-in's alerts show as notifications. Kept while it isn't allowed, and applied once it is.</summary>
    public bool RaiseAlerts
    {
        get => _alerts?.IsEnabled(_addin.Id) == true;
        set
        {
            if (_alerts is null || value == RaiseAlerts)
                return;
            _alerts.SetEnabled(_addin.Id, value);
            OnPropertyChanged();
        }
    }

    /// <summary>Opens the review dialog.</summary>
    public RelayCommand ReviewCommand { get; }

    /// <summary>Revokes persisted trust and stops the add-in if running.</summary>
    public AsyncRelayCommand RevokeCommand { get; }
}

/// <summary>
/// Settings → Add-ins (#1999): generic management of all local out-of-process
/// add-ins across every capability—discovery, review/consent, revocation, and
/// search directories.
/// </summary>
internal sealed class AddinsSettingsPageViewModel : ViewModelBase, ISettingsPage, IDisposable
{
    private readonly AddinHostManager _hostManager;
    private readonly IAddinReviewShell _shell;
    private readonly ViewerDataPaths _paths;
    private readonly Action<Action> _dispatch;
    private readonly AddinAlertService? _alerts;
    private string? _statusText;
    private int _syncPosted;

    /// <summary>Creates the Settings → Add-ins page.</summary>
    /// <param name="hostManager">Generic add-in catalog and host manager.</param>
    /// <param name="shell">Dialog and folder-opening seam.</param>
    /// <param name="paths">Default add-ins directory path.</param>
    /// <param name="dispatch">Posts UI updates to the UI thread; defaults to <see cref="UiThread.RunOrPost"/>.</param>
    /// <param name="alerts">Shows add-ins' alerts; <see langword="null"/> offers no <b>Raise alerts</b> toggles.</param>
    public AddinsSettingsPageViewModel(
        AddinHostManager hostManager,
        IAddinReviewShell shell,
        ViewerDataPaths paths,
        Action<Action>? dispatch = null,
        AddinAlertService? alerts = null)
    {
        ArgumentNullException.ThrowIfNull(hostManager);
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(paths);
        _hostManager = hostManager;
        _shell = shell;
        _paths = paths;
        _dispatch = dispatch ?? UiThread.RunOrPost;
        _alerts = alerts;

        RefreshCommand = new RelayCommand(Refresh);
        OpenFolderCommand = new RelayCommand(() => _shell.OpenFolder(_paths.AddinsDirectory));

        _hostManager.Changed += OnHostManagerChanged;
        Sync(_hostManager.GetAll());
    }

    /// <inheritdoc />
    public SettingsCategory Category => SettingsCategory.Addins;

    /// <inheritdoc />
    public string Title => Strings.Settings_Category_Addins;

    /// <inheritdoc />
    public int Order => 55;

    /// <inheritdoc />
    public string AutomationId => "Settings.Category.Addins";

    /// <inheritdoc />
    public string? StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>All discovered add-ins (valid and invalid).</summary>
    public ObservableCollection<AddinSettingsItemViewModel> Items { get; } = [];

    /// <summary>Whether any add-ins were discovered.</summary>
    public bool HasItems => Items.Count > 0;

    /// <summary>Default add-ins directory path.</summary>
    public string AddinsDirectory => _paths.AddinsDirectory;

    /// <summary>Empty-state guidance naming <see cref="AddinsDirectory"/>.</summary>
    public string EmptyText => string.Format(CultureInfo.CurrentCulture, Strings.Addins_EmptyTextFormat, AddinsDirectory);

    /// <summary>Re-scans add-in directories without launching any processes.</summary>
    public RelayCommand RefreshCommand { get; }

    /// <summary>Opens the default add-ins folder.</summary>
    public RelayCommand OpenFolderCommand { get; }

    /// <inheritdoc />
    public void OnShown() => Refresh();

    /// <inheritdoc />
    public void Dispose() => _hostManager.Changed -= OnHostManagerChanged;

    private void Refresh() => Sync(_hostManager.Refresh());

    private void OnHostManagerChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _syncPosted, 1) == 0)
        {
            _dispatch(() =>
            {
                Volatile.Write(ref _syncPosted, 0);
                Sync(_hostManager.GetAll());
            });
        }
    }

    private void Sync(IReadOnlyList<DiscoveredAddin> addins)
    {
        Items.Clear();
        foreach (var addin in addins)
        {
            Items.Add(new AddinSettingsItemViewModel(addin, ReviewAddin, RevokeAddinAsync, _alerts));
        }

        OnPropertyChanged(nameof(HasItems));

        var needsReview = addins.Count(a => a.TrustState is AddinTrustState.PendingReview or AddinTrustState.Changed);
        StatusText = needsReview switch
        {
            0 => null,
            1 => Strings.Addins_NeedsReviewStatusOne,
            _ => string.Format(CultureInfo.CurrentCulture, Strings.Addins_NeedsReviewStatusFormat, needsReview),
        };
    }

    private void ReviewAddin(DiscoveredAddin addin) => _shell.ShowReview(addin);

    private async Task RevokeAddinAsync(string addinId) => await _hostManager.RevokeAsync(addinId).ConfigureAwait(true);
}
