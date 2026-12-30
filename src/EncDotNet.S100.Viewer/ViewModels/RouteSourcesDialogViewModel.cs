using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Addins;
using EncDotNet.S100.Viewer.Services.Secrets;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>One discovered <c>routes.provider.v1</c> add-in option in the Route sources editor picker.</summary>
/// <param name="Id">The add-in's manifest id.</param>
/// <param name="DisplayName">The add-in's human-readable display name.</param>
/// <param name="Addin">The discovered add-in record.</param>
internal sealed record RouteAddinChoice(string Id, string DisplayName, DiscoveredAddin Addin)
{
    /// <summary>Label shown in the picker.</summary>
    public string Label => string.Equals(DisplayName, Id, StringComparison.OrdinalIgnoreCase)
        ? DisplayName
        : $"{DisplayName} ({Id})";

    /// <inheritdoc />
    public override string ToString() => Label;
}

/// <summary>
/// Dialog view model for managing external <c>routes.provider.v1</c> sources
/// (local add-ins and remote HTTPS endpoints), their options/secrets via
/// <see cref="SourceOptionEditor"/> + <see cref="ISecretStore"/>, enable
/// toggles, live status indicators, and on-demand "Sync now".
/// </summary>
internal sealed class RouteSourcesDialogViewModel : ViewModelBase, IDisposable
{
    private readonly RouteSyncService _sync;
    private readonly IAddinReviewShell? _review;
    private readonly Func<Uri, CancellationToken, Task<RouteEndpointProbeResult>> _probe;
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private SavedRouteSource? _edited;
    private bool _isNew;
    private RouteAddinChoice? _selectedAddin;
    private string _editorName = string.Empty;
    private string _editorEndpointUrl = string.Empty;
    private bool _editorEnabled = true;
    private string? _editorError;
    private string? _testResult;
    private bool _isTesting;
    private string? _notice;
    private IReadOnlyList<SourceOptionField> _fields = [];
    private CancellationTokenSource? _testCts;
    private bool _disposed;

    /// <summary>Creates the Route sources dialog view model.</summary>
    public RouteSourcesDialogViewModel(
        RouteSyncService sync,
        IAddinReviewShell? review = null,
        Func<Uri, CancellationToken, Task<RouteEndpointProbeResult>>? probe = null,
        TimeProvider? time = null,
        Action<Action>? post = null)
    {
        ArgumentNullException.ThrowIfNull(sync);
        _sync = sync;
        _review = review;
        _probe = probe ?? ((uri, ct) => RouteEndpointProbe.TryAsync(uri, cancellationToken: ct));
        _time = time ?? TimeProvider.System;
        _post = post ?? (static a => a());

        AddAddinCommand = new RelayCommand(BeginAddAddin);
        AddRemoteCommand = new RelayCommand(BeginAddRemote);
        FindAddinsCommand = new RelayCommand(FindAddins);
        OpenFolderCommand = new RelayCommand(OpenFolder, () => _review is not null && !string.IsNullOrWhiteSpace(_sync.AddinsDirectory));
        TestEndpointCommand = new AsyncRelayCommand(TestEndpointAsync, () => IsRemoteEndpoint && !_isTesting);
        SaveCommand = new RelayCommand(SaveEditor);
        CancelEditorCommand = new RelayCommand(CloseEditor);
        CloseCommand = new RelayCommand(() => Closed?.Invoke(this, EventArgs.Empty));

        _sync.Changed += OnSyncChanged;
        RefreshAvailableAddins();
        RefreshRows();
    }

    /// <summary>Raised when the user closes the dialog.</summary>
    public event EventHandler? Closed;

    /// <summary>Configured route provider source rows.</summary>
    public ObservableCollection<RouteSourceRowViewModel> Sources { get; } = [];

    /// <summary>Discovered local <c>routes.provider.v1</c> add-ins selectable when adding a local source.</summary>
    public ObservableCollection<RouteAddinChoice> AvailableAddins { get; } = [];

    /// <summary>Option editors for the currently edited source.</summary>
    public ObservableCollection<LiveFeedOptionViewModel> Options { get; } = [];

    /// <summary>Starts adding a local <c>routes.provider.v1</c> add-in source.</summary>
    public RelayCommand AddAddinCommand { get; }

    /// <summary>Starts adding a remote HTTPS <c>routes.provider.v1</c> endpoint source.</summary>
    public RelayCommand AddRemoteCommand { get; }

    /// <summary>Rescans the add-ins folder for route provider add-ins.</summary>
    public RelayCommand FindAddinsCommand { get; }

    /// <summary>Opens the local add-ins folder in the OS file manager.</summary>
    public RelayCommand OpenFolderCommand { get; }

    /// <summary>Probes the entered remote endpoint URL to inspect its manifest and option schema.</summary>
    public AsyncRelayCommand TestEndpointCommand { get; }

    /// <summary>Saves the source currently open in the inline editor.</summary>
    public RelayCommand SaveCommand { get; }

    /// <summary>Closes the inline editor without saving.</summary>
    public RelayCommand CancelEditorCommand { get; }

    /// <summary>Closes the dialog.</summary>
    public RelayCommand CloseCommand { get; }

    /// <summary>Whether at least one route source is configured.</summary>
    public bool HasSources => Sources.Count > 0;

    /// <summary>Whether the Open folder button is available.</summary>
    public bool CanOpenFolder => _review is not null && !string.IsNullOrWhiteSpace(_sync.AddinsDirectory);

    /// <summary>Whether the inline add/edit form is currently open.</summary>
    public bool IsEditing => _edited is not null;

    /// <summary>Whether the inline editor is creating a brand-new source.</summary>
    public bool IsNew => _isNew;

    /// <summary>Whether the inline editor is editing a local add-in source.</summary>
    public bool IsLocalAddin => _edited is { Kind: RouteProviderSourceKind.LocalAddin };

    /// <summary>Whether the add-in picker should show (creating a new local add-in source).</summary>
    public bool ShowsAddinPicker => IsLocalAddin && _isNew;

    /// <summary>Whether no local <c>routes.provider.v1</c> add-ins were found when adding one.</summary>
    public bool HasNoAvailableAddins => ShowsAddinPicker && AvailableAddins.Count == 0;

    /// <summary>Whether the inline editor is editing a remote HTTPS endpoint source.</summary>
    public bool IsRemoteEndpoint => _edited is { Kind: RouteProviderSourceKind.RemoteEndpoint };

    /// <summary>Whether the currently edited source has manifest-declared options.</summary>
    public bool HasOptions => Options.Count > 0;

    /// <summary>Heading of the inline editor panel.</summary>
    public string EditorTitle => (_isNew, _edited?.Kind) switch
    {
        (true, RouteProviderSourceKind.LocalAddin) => Strings.RouteSources_Editor_AddAddinTitle,
        (true, RouteProviderSourceKind.RemoteEndpoint) => Strings.RouteSources_Editor_AddRemoteTitle,
        _ => string.Format(CultureInfo.CurrentCulture, Strings.RouteSources_Editor_EditTitleFormat, _edited?.DisplayName ?? string.Empty),
    };

    /// <summary>Currently chosen local add-in in the add-in picker.</summary>
    public RouteAddinChoice? SelectedAddin
    {
        get => _selectedAddin;
        set
        {
            if (!SetProperty(ref _selectedAddin, value))
                return;
            EditorError = null;
            if (value is not null)
            {
                if (_isNew && string.IsNullOrWhiteSpace(_editorName))
                    EditorName = value.DisplayName;
                ShowOptions(_sync.OptionsForAddin(value.Id));
            }
            else
            {
                ShowOptions([]);
            }
        }
    }

    /// <summary>Display name text in the inline editor.</summary>
    public string EditorName
    {
        get => _editorName;
        set => SetProperty(ref _editorName, value ?? string.Empty);
    }

    /// <summary>Endpoint URL text in the inline editor for remote sources.</summary>
    public string EditorEndpointUrl
    {
        get => _editorEndpointUrl;
        set
        {
            if (!SetProperty(ref _editorEndpointUrl, value ?? string.Empty))
                return;
            EditorError = null;
            CancelTest();
            TestResult = null;
            if (IsRemoteEndpoint && _edited is not null && !string.Equals(_editorEndpointUrl.Trim(), _edited.EndpointUrl, StringComparison.OrdinalIgnoreCase))
                ShowOptions([]);
        }
    }

    /// <summary>Whether the source is enabled in the inline editor.</summary>
    public bool EditorEnabled
    {
        get => _editorEnabled;
        set => SetProperty(ref _editorEnabled, value);
    }

    /// <summary>Validation or save error text in the inline editor.</summary>
    public string? EditorError
    {
        get => _editorError;
        private set
        {
            if (SetProperty(ref _editorError, value))
                OnPropertyChanged(nameof(HasEditorError));
        }
    }

    /// <summary>Whether there is an active editor error.</summary>
    public bool HasEditorError => _editorError is not null;

    /// <summary>Result message from probing a remote endpoint.</summary>
    public string? TestResult
    {
        get => _testResult;
        private set
        {
            if (SetProperty(ref _testResult, value))
                OnPropertyChanged(nameof(HasTestResult));
        }
    }

    /// <summary>Whether a probe result message is present.</summary>
    public bool HasTestResult => _testResult is not null;

    /// <summary>Notice banner shown after scanning for add-ins.</summary>
    public string? Notice
    {
        get => _notice;
        private set
        {
            if (SetProperty(ref _notice, value))
                OnPropertyChanged(nameof(HasNotice));
        }
    }

    /// <summary>Whether a notice banner is visible.</summary>
    public bool HasNotice => _notice is not null;

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _sync.Changed -= OnSyncChanged;
        CancelTest();
    }

    private void BeginAddAddin()
    {
        Notice = null;
        RefreshAvailableAddins();
        var draft = new SavedRouteSource
        {
            Kind = RouteProviderSourceKind.LocalAddin,
            Enabled = true,
        };
        OpenEditor(draft, isNew: true);
        if (AvailableAddins.Count > 0)
            SelectedAddin = AvailableAddins[0];
    }

    private void BeginAddRemote()
    {
        Notice = null;
        var draft = new SavedRouteSource
        {
            Kind = RouteProviderSourceKind.RemoteEndpoint,
            Enabled = true,
        };
        OpenEditor(draft, isNew: true);
    }

    private void BeginEditSource(string sourceId)
    {
        var existing = _sync.Sources.FirstOrDefault(s => string.Equals(s.Id, sourceId, StringComparison.Ordinal));
        if (existing is null)
            return;
        Notice = null;
        RefreshAvailableAddins();
        OpenEditor(existing, isNew: false);
    }

    private void OpenEditor(SavedRouteSource source, bool isNew)
    {
        CancelTest();
        _edited = source;
        _isNew = isNew;
        _editorName = source.DisplayName;
        _editorEndpointUrl = source.EndpointUrl ?? string.Empty;
        _editorEnabled = source.Enabled;
        _editorError = null;
        _testResult = null;
        _selectedAddin = source.Kind == RouteProviderSourceKind.LocalAddin && !string.IsNullOrWhiteSpace(source.AddinId)
            ? AvailableAddins.FirstOrDefault(a => string.Equals(a.Id, source.AddinId, StringComparison.OrdinalIgnoreCase))
            : null;

        if (source.Kind == RouteProviderSourceKind.LocalAddin && !string.IsNullOrWhiteSpace(source.AddinId))
            ShowOptions(_sync.OptionsForAddin(source.AddinId));
        else
            ShowOptions([]);

        OnPropertyChanged(string.Empty);
        TestEndpointCommand.NotifyCanExecuteChanged();
    }

    private void CloseEditor()
    {
        CancelTest();
        _edited = null;
        _isNew = false;
        _selectedAddin = null;
        _editorError = null;
        _testResult = null;
        ShowOptions([]);
        OnPropertyChanged(string.Empty);
        TestEndpointCommand.NotifyCanExecuteChanged();
    }

    private void SaveEditor()
    {
        if (_edited is not { } edited)
            return;

        EditorError = null;
        string? addinId = null;
        string? endpointUrl = null;
        if (edited.Kind == RouteProviderSourceKind.LocalAddin)
        {
            addinId = _isNew ? _selectedAddin?.Id : edited.AddinId;
            if (string.IsNullOrWhiteSpace(addinId))
            {
                EditorError = Strings.RouteSources_Error_AddinRequired;
                return;
            }
        }
        else
        {
            if (!RouteSyncService.TryValidateEndpointUrl(_editorEndpointUrl, out var uri, out var urlError) || uri is null)
            {
                EditorError = urlError ?? Strings.RouteSources_Error_EndpointInvalid;
                return;
            }

            endpointUrl = uri.GetLeftPart(UriPartial.Authority);
        }

        if (Options.FirstOrDefault(static o => !o.IsValid) is { } invalidOption)
        {
            EditorError = string.Format(
                CultureInfo.CurrentCulture,
                invalidOption.Field.Required && string.IsNullOrWhiteSpace(invalidOption.Text)
                    ? Strings.AisInput_OptionMissingFormat
                    : Strings.LiveFeed_InvalidFormat,
                invalidOption.Field.Label);
            return;
        }

        var options = BuildEnteredOptions(edited, endpointUrl);
        var secretKeys = _fields
            .Where(static f => f.Kind == SourceOptionKind.Secret)
            .Select(static f => f.Name)
            .ToList();

        var toSave = new SavedRouteSource
        {
            Id = edited.Id,
            DisplayName = _editorName.Trim(),
            Enabled = _editorEnabled,
            Kind = edited.Kind,
            AddinId = addinId,
            EndpointUrl = endpointUrl,
            Options = options,
            SecretOptionKeys = secretKeys.Count > 0 ? secretKeys : edited.SecretOptionKeys,
        };

        try
        {
            if (_isNew)
                _sync.AddSource(toSave, _fields);
            else
                _sync.UpdateSource(toSave, _fields);
        }
        catch (SecretStoreException ex)
        {
            EditorError = ex.Message;
            return;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or KeyNotFoundException)
        {
            EditorError = ex.Message;
            return;
        }

        CloseEditor();
    }

    private async Task TestEndpointAsync()
    {
        if (!IsRemoteEndpoint)
            return;
        if (!RouteSyncService.TryValidateEndpointUrl(_editorEndpointUrl, out var uri, out var error) || uri is null)
        {
            EditorError = error ?? Strings.RouteSources_Error_EndpointInvalid;
            return;
        }

        EditorError = null;
        CancelTest();
        using var cts = _testCts = new CancellationTokenSource();
        _isTesting = true;
        TestEndpointCommand.NotifyCanExecuteChanged();
        TestResult = Strings.RouteSources_Testing;
        try
        {
            var result = await _probe(uri, cts.Token).ConfigureAwait(true);
            if (cts.IsCancellationRequested)
                return;

            if (result.Manifest is not { } manifest)
            {
                TestResult = null;
                EditorError = result.Error ?? Strings.RouteSources_Error_EndpointInvalid;
                return;
            }

            var name = string.IsNullOrWhiteSpace(manifest.DisplayName) ? manifest.Id : manifest.DisplayName;
            TestResult = string.Format(
                CultureInfo.CurrentCulture,
                result.Capabilities?.IsSimulated == true ? Strings.RouteSources_TestedSimulatedFormat : Strings.RouteSources_TestedFormat,
                name);

            var fields = AddinOptionSchemaMapper.ToSourceOptionFields(manifest, allowManifestEnvironmentVariable: false);
            var defaults = manifest.DefaultOptions;
            ShowOptions([.. fields.Select(f => (f, defaults.GetValueOrDefault(f.Name)))]);
            if (_isNew && string.IsNullOrWhiteSpace(_editorName))
                EditorName = name;
        }
        catch (OperationCanceledException)
        {
            // Cancelled by URL edit or editor close.
        }
        finally
        {
            if (ReferenceEquals(_testCts, cts))
                _testCts = null;
            _isTesting = false;
            TestEndpointCommand.NotifyCanExecuteChanged();
        }
    }

    private void FindAddins()
    {
        var found = _sync.RefreshAddins();
        RefreshAvailableAddins();
        Notice = found.Count == 0
            ? string.Format(CultureInfo.CurrentCulture, Strings.RouteSources_NoAddinsFoundFormat, _sync.AddinsDirectory)
            : null;
        OnPropertyChanged(nameof(HasNoAvailableAddins));
    }

    private void OpenFolder()
    {
        if (_review is not null && !string.IsNullOrWhiteSpace(_sync.AddinsDirectory))
            _review.OpenFolder(_sync.AddinsDirectory);
    }

    private void RemoveSource(string sourceId)
    {
        if (_edited is not null && string.Equals(_edited.Id, sourceId, StringComparison.Ordinal))
            CloseEditor();
        _sync.RemoveSource(sourceId);
    }

    private void ReviewSource(string sourceId)
    {
        if (_review is null)
            return;
        var source = _sync.Sources.FirstOrDefault(s => string.Equals(s.Id, sourceId, StringComparison.Ordinal));
        if (source is not null && _sync.FindAddin(source) is { } addin)
            _review.ShowReview(addin);
    }

    private void ShowOptions(IReadOnlyList<(SourceOptionField Field, string? Default)> options)
    {
        _fields = [.. options.Select(static o => o.Field)];
        Options.Clear();
        var saved = SavedOptionsForCurrentTarget();
        foreach (var (field, defaultValue) in options)
        {
            var value = saved?.GetValueOrDefault(field.Name);
            var isSecret = field.Kind == SourceOptionKind.Secret;
            var envSet = field.EnvironmentVariable is { } variable
                && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable));
            Options.Add(new LiveFeedOptionViewModel(
                field,
                isSecret ? string.Empty : value ?? defaultValue ?? string.Empty,
                hasSavedSecret: isSecret && !string.IsNullOrEmpty(value),
                environmentSet: envSet)
            {
                AutomationId = "RouteSources.Editor.Option." + field.Name,
            });
        }

        OnPropertyChanged(nameof(HasOptions));
    }

    private IReadOnlyDictionary<string, string>? SavedOptionsForCurrentTarget()
    {
        if (_edited is not { Options: { } saved })
            return null;
        if (_edited.Kind == RouteProviderSourceKind.RemoteEndpoint
            && !string.Equals(_editorEndpointUrl.Trim(), _edited.EndpointUrl, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return saved;
    }

    private Dictionary<string, string>? BuildEnteredOptions(SavedRouteSource edited, string? normalizedEndpoint)
    {
        var sameTarget = edited.Kind != RouteProviderSourceKind.RemoteEndpoint
            || string.Equals(normalizedEndpoint, edited.EndpointUrl, StringComparison.OrdinalIgnoreCase);
        var saved = sameTarget ? edited.Options : null;

        if (_fields.Count == 0)
            return saved is { Count: > 0 } ? new Dictionary<string, string>(saved, StringComparer.Ordinal) : null;

        var entered = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var option in Options)
        {
            var text = !string.IsNullOrWhiteSpace(option.Text)
                ? option.Text.Trim()
                : option.IsSecret
                    ? saved?.GetValueOrDefault(option.Field.Name)
                    : null;
            if (!string.IsNullOrEmpty(text))
                entered[option.Field.Name] = text;
        }

        return entered.Count > 0 ? entered : null;
    }

    private void RefreshAvailableAddins()
    {
        var selectedId = _selectedAddin?.Id;
        AvailableAddins.Clear();
        foreach (var addin in _sync.GetAvailableAddins())
            AvailableAddins.Add(new RouteAddinChoice(addin.Id, addin.DisplayName, addin));

        if (selectedId is not null)
            _selectedAddin = AvailableAddins.FirstOrDefault(a => string.Equals(a.Id, selectedId, StringComparison.OrdinalIgnoreCase));
        OnPropertyChanged(nameof(HasNoAvailableAddins));
    }

    private void OnSyncChanged(object? sender, EventArgs e) => _post(() =>
    {
        if (_disposed)
            return;
        RefreshAvailableAddins();
        RefreshRows();
    });

    private void RefreshRows()
    {
        var configured = _sync.Sources;
        for (var i = Sources.Count - 1; i >= 0; i--)
        {
            if (!configured.Any(s => string.Equals(s.Id, Sources[i].Id, StringComparison.Ordinal)))
                Sources.RemoveAt(i);
        }

        for (var i = 0; i < configured.Count; i++)
        {
            var source = configured[i];
            var status = _sync.GetStatus(source.Id);
            var problem = _sync.AddinProblem(source);
            var canReview = _review is not null && source.Kind == RouteProviderSourceKind.LocalAddin && problem is not null && _sync.FindAddin(source) is not null;

            var row = Sources.FirstOrDefault(r => string.Equals(r.Id, source.Id, StringComparison.Ordinal));
            if (row is null)
            {
                row = new RouteSourceRowViewModel(
                    source,
                    status,
                    problem,
                    canReview,
                    _time,
                    (id, enabled) => _sync.SetEnabled(id, enabled),
                    id => _sync.RefreshSourceAsync(id),
                    BeginEditSource,
                    RemoveSource,
                    ReviewSource);
                Sources.Insert(i, row);
            }
            else
            {
                row.Update(source, status, problem, canReview);
            }
        }

        OnPropertyChanged(nameof(HasSources));
    }

    private void CancelTest()
    {
        _testCts?.Cancel();
        _testCts = null;
    }
}

/// <summary>One configured route provider source row in <see cref="RouteSourcesDialogViewModel"/>.</summary>
internal sealed class RouteSourceRowViewModel : ViewModelBase
{
    private readonly TimeProvider _time;
    private readonly Action<string, bool> _setEnabled;
    private SavedRouteSource _source;
    private RouteSourceStatus _status;
    private string? _problem;
    private bool _canReview;

    /// <summary>Creates a row for a configured route source.</summary>
    public RouteSourceRowViewModel(
        SavedRouteSource source,
        RouteSourceStatus status,
        string? problem,
        bool canReview,
        TimeProvider time,
        Action<string, bool> setEnabled,
        Func<string, Task<bool>> syncNow,
        Action<string> edit,
        Action<string> remove,
        Action<string> review)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(time);
        _source = source;
        _status = status;
        _problem = problem;
        _canReview = canReview;
        _time = time;
        _setEnabled = setEnabled;
        SyncNowCommand = new AsyncRelayCommand(() => syncNow(Id), () => CanSyncNow);
        EditCommand = new RelayCommand(() => edit(Id));
        RemoveCommand = new RelayCommand(() => remove(Id));
        ReviewCommand = new RelayCommand(() => review(Id));
    }

    /// <summary>Stable source identifier.</summary>
    public string Id => _source.Id;

    /// <summary>Display name of the route source.</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(_source.DisplayName)
        ? (_source.AddinId ?? _source.EndpointUrl ?? _source.Id)
        : _source.DisplayName;

    /// <summary>Add-in id or remote endpoint URL.</summary>
    public string TargetText => _source.Kind == RouteProviderSourceKind.LocalAddin
        ? (_source.AddinId ?? string.Empty)
        : (_source.EndpointUrl ?? string.Empty);

    /// <summary>Whether the source is a local add-in.</summary>
    public bool IsLocalAddin => _source.Kind == RouteProviderSourceKind.LocalAddin;

    /// <summary>Whether the source is a remote HTTPS endpoint.</summary>
    public bool IsRemoteEndpoint => _source.Kind == RouteProviderSourceKind.RemoteEndpoint;

    /// <summary>Whether the source is enabled.</summary>
    public bool Enabled
    {
        get => _source.Enabled;
        set
        {
            if (value != _source.Enabled)
                _setEnabled(Id, value);
        }
    }

    /// <summary>Whether the live status dot is green (Synced).</summary>
    public bool IsSynced => _status.State == RouteSourceState.Synced && _problem is null;

    /// <summary>Whether the live status indicator shows an error.</summary>
    public bool IsError => _status.State == RouteSourceState.Error || _problem is not null;

    /// <summary>Whether the live status indicator shows connecting or syncing.</summary>
    public bool IsBusy => _status.State is RouteSourceState.Connecting or RouteSourceState.Syncing && _problem is null;

    /// <summary>Whether the live status indicator shows disconnected.</summary>
    public bool IsDisconnected => !IsSynced && !IsError && !IsBusy;

    /// <summary>Whether the source reports synthetic/simulated route data.</summary>
    public bool IsSimulated => _status.IsSimulated;

    /// <summary>Human-readable live sync state summary.</summary>
    public string StatusText
    {
        get
        {
            if (_problem is not null)
                return string.Format(CultureInfo.CurrentCulture, Strings.RouteSources_State_ErrorFormat, _problem);

            return _status.State switch
            {
                RouteSourceState.Connecting => Strings.RouteSources_State_Connecting,
                RouteSourceState.Syncing => Strings.RouteSources_State_Syncing,
                RouteSourceState.Synced => VesselText.Join(Strings.RouteSources_State_Synced, Strings.RouteSources_CountRoutes.Format(_status.RouteCount)),
                RouteSourceState.Error => string.IsNullOrWhiteSpace(_status.Message)
                    ? Strings.RouteSources_State_Error
                    : string.Format(CultureInfo.CurrentCulture, Strings.RouteSources_State_ErrorFormat, _status.Message),
                _ => Strings.RouteSources_State_Disconnected,
            };
        }
    }

    /// <summary>Relative timestamp of the last completed sync, or <see langword="null"/> if never synced.</summary>
    public string? LastSyncedText => _status.LastSyncedAt is { } ts
        ? string.Format(CultureInfo.CurrentCulture, Strings.RouteSources_LastSyncedFormat, VesselText.Ago(ts, _time.GetUtcNow()))
        : null;

    /// <summary>Whether <see cref="LastSyncedText"/> is available.</summary>
    public bool HasLastSynced => _status.LastSyncedAt.HasValue;

    /// <summary>Whether "Sync now" can be invoked on this source.</summary>
    public bool CanSyncNow => _source.Enabled && _problem is null && _status.State is RouteSourceState.Synced or RouteSourceState.Syncing or RouteSourceState.Connecting or RouteSourceState.Error;

    /// <summary>Whether the Review button shows for an unreviewed/changed local add-in.</summary>
    public bool CanReview => _canReview;

    /// <summary>Accessible name for the Sync now button.</summary>
    public string SyncNowName => string.Format(CultureInfo.CurrentCulture, Strings.RouteSources_SyncNowNameFormat, DisplayName);

    /// <summary>Accessible name for the Review button.</summary>
    public string ReviewName => string.Format(CultureInfo.CurrentCulture, Strings.RouteSources_ReviewNameFormat, DisplayName);

    /// <summary>Accessible name for the Edit button.</summary>
    public string EditName => string.Format(CultureInfo.CurrentCulture, Strings.RouteSources_EditNameFormat, DisplayName);

    /// <summary>Accessible name for the Remove button.</summary>
    public string RemoveName => string.Format(CultureInfo.CurrentCulture, Strings.RouteSources_RemoveNameFormat, DisplayName);

    /// <summary>Requests an immediate sync from this source.</summary>
    public AsyncRelayCommand SyncNowCommand { get; }

    /// <summary>Opens the inline editor for this source.</summary>
    public RelayCommand EditCommand { get; }

    /// <summary>Removes this source and its synced routes.</summary>
    public RelayCommand RemoveCommand { get; }

    /// <summary>Opens the add-in review dialog for this local add-in.</summary>
    public RelayCommand ReviewCommand { get; }

    /// <summary>Updates this row with the latest source configuration and live status.</summary>
    public void Update(SavedRouteSource source, RouteSourceStatus status, string? problem, bool canReview)
    {
        _source = source;
        _status = status;
        _problem = problem;
        _canReview = canReview;
        OnPropertyChanged(string.Empty);
        SyncNowCommand.NotifyCanExecuteChanged();
    }
}
