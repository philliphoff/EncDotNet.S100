using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Position;
using EncDotNet.S100.Core;
using EncDotNet.S100.Nmea;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Addins;
using EncDotNet.S100.Viewer.Services.DynamicSources.Position;
using EncDotNet.S100.Viewer.Services.InputSets;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>Manages the ordered list of own-ship position inputs in Settings › Vessels.</summary>
internal sealed class PositionInputsViewModel : ViewModelBase, IDisposable
{
    private readonly PositionInputService _service;
    private readonly IAddinReviewShell? _reviewShell;
    private readonly Action<Action> _dispatch;
    private readonly Func<Uri, CancellationToken, Task<PositionEndpointProbeResult>> _probe;
    private string? _notice;
    private bool _isEditing;
    private string? _editingId;
    private PositionInputKind _editorKind = PositionInputKind.NmeaReceiver;
    private string _editorName = string.Empty;
    private string _editorAddress = string.Empty;
    private string? _editorError;
    private string? _probeMessage;
    private bool _isProbing;
    private CancellationTokenSource? _probeCts;
    private int _syncPosted;

    public PositionInputsViewModel(
        PositionInputService service,
        IAddinReviewShell? reviewShell,
        Action<Action> dispatch,
        Func<Uri, CancellationToken, Task<PositionEndpointProbeResult>>? probe = null)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(dispatch);

        _service = service;
        _reviewShell = reviewShell;
        _dispatch = dispatch;
        _probe = probe ?? (static (uri, ct) => PositionEndpointProbe.TryAsync(uri, cancellationToken: ct));

        BeginAddNmeaCommand = new RelayCommand(() => BeginEdit(PositionInputKind.NmeaReceiver, null));
        BeginAddGpsdCommand = new RelayCommand(() => BeginEdit(PositionInputKind.Gpsd, null));
        AddDeviceLocationCommand = new RelayCommand(AddDeviceLocation, () => CanAddDeviceLocation);
        BeginAddRemoteCommand = new RelayCommand(() => BeginEdit(PositionInputKind.Remote, null));
        FindAddinsCommand = new RelayCommand(FindAddins);
        OpenAddinsFolderCommand = new RelayCommand(OpenAddinsFolder, () => _reviewShell is not null && !string.IsNullOrWhiteSpace(_service.AddinsDirectory));
        SaveEditorCommand = new RelayCommand(SaveEditor, () => IsEditing);
        CancelEditorCommand = new RelayCommand(CancelEditor);
        TestEndpointCommand = new AsyncRelayCommand(TestEndpointAsync, () => CanTestEndpoint && !IsProbing);

        Sync();
        _service.Changed += OnServiceChanged;
    }

    /// <summary>Configured position inputs, highest priority first.</summary>
    public ObservableCollection<PositionInputItemViewModel> Items { get; } = [];

    public bool HasItems => Items.Count > 0;

    /// <summary>What an applied input set does to these inputs, or <see langword="null"/>.</summary>
    public string? InputSetBanner => InputSetText.Banner(_service.AppliedSet, _service.AppliedSet?.Positions.Count ?? 0);

    /// <summary>Whether there's an <see cref="InputSetBanner"/>.</summary>
    public bool HasInputSetBanner => InputSetBanner is not null;

    public bool CanAddDeviceLocation => !Items.Any(i => i.Input.Kind == PositionInputKind.DeviceLocation);

    public string? Notice
    {
        get => _notice;
        private set
        {
            if (SetProperty(ref _notice, value))
            {
                OnPropertyChanged(nameof(HasNotice));
            }
        }
    }

    public bool HasNotice => !string.IsNullOrWhiteSpace(_notice);

    public bool IsEditing
    {
        get => _isEditing;
        private set
        {
            if (SetProperty(ref _isEditing, value))
            {
                SaveEditorCommand.NotifyCanExecuteChanged();
                TestEndpointCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string EditorTitle => _editorKind switch
    {
        PositionInputKind.Gpsd => Strings.PositionInputs_AddGpsd,
        PositionInputKind.Remote => Strings.PositionInputs_AddRemote,
        _ => Strings.PositionInputs_AddNmea,
    };

    public string EditorAddressWatermark => _editorKind switch
    {
        PositionInputKind.Gpsd => Strings.PositionInputs_GpsdWatermark,
        PositionInputKind.Remote => Strings.PositionInputs_RemoteWatermark,
        _ => Strings.PositionInputs_NmeaWatermark,
    };

    public string EditorName
    {
        get => _editorName;
        set => SetProperty(ref _editorName, value);
    }

    public string EditorAddress
    {
        get => _editorAddress;
        set
        {
            if (SetProperty(ref _editorAddress, value))
            {
                EditorError = null;
                ProbeMessage = null;
            }
        }
    }

    public string? EditorError
    {
        get => _editorError;
        private set
        {
            if (SetProperty(ref _editorError, value))
            {
                OnPropertyChanged(nameof(HasEditorError));
            }
        }
    }

    public bool HasEditorError => !string.IsNullOrWhiteSpace(_editorError);

    public bool CanTestEndpoint => _isEditing && _editorKind == PositionInputKind.Remote;

    public bool IsProbing
    {
        get => _isProbing;
        private set
        {
            if (SetProperty(ref _isProbing, value))
            {
                TestEndpointCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string? ProbeMessage
    {
        get => _probeMessage;
        private set
        {
            if (SetProperty(ref _probeMessage, value))
            {
                OnPropertyChanged(nameof(HasProbeMessage));
            }
        }
    }

    public bool HasProbeMessage => !string.IsNullOrWhiteSpace(_probeMessage);

    public RelayCommand BeginAddNmeaCommand { get; }

    public RelayCommand BeginAddGpsdCommand { get; }

    public RelayCommand AddDeviceLocationCommand { get; }

    public RelayCommand BeginAddRemoteCommand { get; }

    public RelayCommand FindAddinsCommand { get; }

    public RelayCommand OpenAddinsFolderCommand { get; }

    public RelayCommand SaveEditorCommand { get; }

    public RelayCommand CancelEditorCommand { get; }

    public IAsyncRelayCommand TestEndpointCommand { get; }

    /// <inheritdoc />
    public void Dispose()
    {
        _service.Changed -= OnServiceChanged;
        _probeCts?.Cancel();
        _probeCts?.Dispose();
    }

    private void OnServiceChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _syncPosted, 1) == 0)
        {
            _dispatch(() =>
            {
                Volatile.Write(ref _syncPosted, 0);
                Sync();
            });
        }
    }

    private void Sync()
    {
        var inputs = _service.Inputs;
        for (var i = Items.Count - 1; i >= 0; i--)
        {
            if (!inputs.Any(input => input.Id == Items[i].Id))
            {
                Items.RemoveAt(i);
            }
        }

        for (var i = 0; i < inputs.Count; i++)
        {
            var existing = Items.FirstOrDefault(x => x.Id == inputs[i].Id);
            if (existing is null)
            {
                Items.Insert(i, new PositionInputItemViewModel(
                    inputs[i],
                    i,
                    inputs.Count,
                    _service.SetOn,
                    MoveUp,
                    MoveDown,
                    EditExisting,
                    _service.Remove,
                    _service.Retry,
                    ReviewAddin));
            }
            else
            {
                existing.Update(inputs[i], i, inputs.Count);
                var currentIndex = Items.IndexOf(existing);
                if (currentIndex != i)
                {
                    Items.Move(currentIndex, i);
                }
            }
        }

        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(InputSetBanner));
        OnPropertyChanged(nameof(HasInputSetBanner));
        OnPropertyChanged(nameof(CanAddDeviceLocation));
        AddDeviceLocationCommand.NotifyCanExecuteChanged();
    }

    private void AddDeviceLocation()
    {
        if (!CanAddDeviceLocation)
        {
            return;
        }

        Notice = null;
        _service.Save(new PositionInputSettings
        {
            Id = _service.NewId(PositionInputKind.DeviceLocation),
            Kind = PositionInputKind.DeviceLocation,
            IsOn = true,
        });
        Sync();
    }

    private void BeginEdit(PositionInputKind kind, PositionInput? existing)
    {
        CancelProbe();
        Notice = null;
        _editorKind = kind;
        _editingId = existing?.Id;
        EditorName = existing?.Settings.Name ?? string.Empty;
        EditorAddress = existing?.Settings.Address ?? (kind == PositionInputKind.Gpsd ? "localhost:2947" : string.Empty);
        EditorError = null;
        ProbeMessage = null;
        IsEditing = true;
        OnPropertyChanged(nameof(EditorTitle));
        OnPropertyChanged(nameof(EditorAddressWatermark));
        OnPropertyChanged(nameof(CanTestEndpoint));
        TestEndpointCommand.NotifyCanExecuteChanged();
    }

    private void EditExisting(PositionInput input) => BeginEdit(input.Kind, input);

    private void SaveEditor()
    {
        var address = EditorAddress.Trim();
        var error = ValidateAddress(_editorKind, address);
        if (error is not null)
        {
            EditorError = error;
            return;
        }

        var existing = _editingId is null
            ? null
            : _service.Inputs.FirstOrDefault(i => i.Id == _editingId)?.Settings;

        var settings = new PositionInputSettings
        {
            Id = existing?.Id ?? _service.NewId(_editorKind),
            Kind = _editorKind,
            Name = string.IsNullOrWhiteSpace(EditorName) ? null : EditorName.Trim(),
            Address = address,
            IsOn = existing?.IsOn ?? true,
            Options = existing?.Options,
        };

        _service.Save(settings);
        CancelEditor();
        Sync();
    }

    private void CancelEditor()
    {
        CancelProbe();
        IsEditing = false;
        _editingId = null;
        EditorError = null;
        ProbeMessage = null;
        OnPropertyChanged(nameof(CanTestEndpoint));
        TestEndpointCommand.NotifyCanExecuteChanged();
    }

    private async Task TestEndpointAsync()
    {
        if (!CanTestEndpoint)
        {
            return;
        }

        var address = EditorAddress.Trim();
        var error = ValidateAddress(PositionInputKind.Remote, address);
        if (error is not null)
        {
            EditorError = error;
            return;
        }

        CancelProbe();
        _probeCts = new CancellationTokenSource();
        var ct = _probeCts.Token;
        EditorError = null;
        IsProbing = true;
        ProbeMessage = Strings.PositionInputs_ProbeTesting;

        try
        {
            var result = await _probe(new Uri(address), ct).ConfigureAwait(false);
            _dispatch(() =>
            {
                if (ct.IsCancellationRequested)
                {
                    return;
                }

                if (result.Succeeded)
                {
                    var name = result.Manifest?.DisplayName ?? address;
                    ProbeMessage = string.Format(CultureInfo.CurrentCulture, Strings.PositionInputs_ProbeSuccessFormat, name);
                    if (string.IsNullOrWhiteSpace(EditorName) && !string.IsNullOrWhiteSpace(result.Manifest?.DisplayName))
                    {
                        EditorName = result.Manifest.DisplayName;
                    }
                }
                else
                {
                    ProbeMessage = null;
                    EditorError = ErrorText.WithCode(result.Failure ?? new CodedError(ConnectionErrors.Failed));
                }
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Replaced or cancelled.
        }
        finally
        {
            _dispatch(() => IsProbing = false);
        }
    }

    private void FindAddins()
    {
        var added = _service.FindAddins();
        Sync();
        Notice = added.Count == 0
            ? string.Format(CultureInfo.CurrentCulture, Strings.PositionInputs_NoNewAddinsFormat, _service.AddinsDirectory)
            : null;
    }

    private void OpenAddinsFolder()
    {
        if (_reviewShell is not null && !string.IsNullOrWhiteSpace(_service.AddinsDirectory))
        {
            _reviewShell.OpenFolder(_service.AddinsDirectory);
        }
    }

    private void MoveUp(string id)
    {
        var index = IndexOf(id);
        if (index > 0)
        {
            _service.Move(id, index - 1);
            Sync();
        }
    }

    private void MoveDown(string id)
    {
        var index = IndexOf(id);
        if (index >= 0 && index + 1 < Items.Count)
        {
            _service.Move(id, index + 1);
            Sync();
        }
    }

    private void ReviewAddin(PositionInput input)
    {
        if (_reviewShell is null || input.Addin is not { Manifest: not null } addin)
        {
            return;
        }

        _reviewShell.ShowReview(addin, decision =>
        {
            if (decision == AddinTrustDecision.Allowed)
            {
                _service.SetOn(addin.Id, true);
            }

            Sync();
        });
    }

    private int IndexOf(string id)
    {
        for (var i = 0; i < Items.Count; i++)
        {
            if (Items[i].Id == id)
            {
                return i;
            }
        }

        return -1;
    }

    private void CancelProbe()
    {
        _probeCts?.Cancel();
        _probeCts?.Dispose();
        _probeCts = null;
        IsProbing = false;
    }

    private static string? ValidateAddress(PositionInputKind kind, string address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return Strings.PositionInput_AddressMissing;
        }

        return kind switch
        {
            PositionInputKind.NmeaReceiver => NmeaLineHub.NormalizeSpec(address) is null
                ? Strings.PositionInput_AddressMissing
                : null,
            PositionInputKind.Gpsd => PositionInputService.TryParseGpsdAddress(address, out _, out _)
                ? null
                : Strings.PositionInput_GpsdAddressInvalid,
            PositionInputKind.Remote => !Uri.TryCreate(address, UriKind.Absolute, out var uri)
                ? Strings.PositionInput_AddressMissing
                : AddinChannelFactory.IsAllowedRemoteAddress(uri)
                    ? null
                    : ErrorText.WithCode(new CodedError(ConnectionErrors.HttpsNeeded)),
            _ => null,
        };
    }
}
