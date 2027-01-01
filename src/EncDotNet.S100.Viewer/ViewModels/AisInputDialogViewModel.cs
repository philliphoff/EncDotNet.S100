using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Addins.Ais;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Nmea;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Secrets;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// Adds or edits an AIS input: a receiver, aisstream.io, a remote endpoint, or
/// an add-in's options.
/// </summary>
/// <remarks>
/// A remote endpoint describes its own options, so they appear once it has
/// answered. Its saved secrets belong to the address they were entered for:
/// with another address they aren't sent and must be entered again.
/// </remarks>
internal sealed class AisInputDialogViewModel : ViewModelBase
{
    private readonly AisInputService _service;
    private readonly AisInputKind _kind;
    private readonly AisInput? _input;
    private readonly Func<Uri, CancellationToken, Task<AisEndpointProbeResult>> _probe;
    private readonly CancellationTokenSource _closing = new();
    private CancellationTokenSource? _test;
    private (string Origin, AddinManifest Manifest)? _known;
    private string _name;
    private string _address;
    private string? _addressError;
    private string? _addressHint;
    private string? _testResult;
    private string? _error;
    private bool _useInput;
    private bool _isTesting;
    private bool _testFailed;

    /// <summary>Creates the dialog.</summary>
    /// <param name="service">The inputs.</param>
    /// <param name="kind">The kind of input.</param>
    /// <param name="input">The input to edit, or <see langword="null"/> to add one.</param>
    /// <param name="probe">Tries a remote endpoint.</param>
    public AisInputDialogViewModel(
        AisInputService service,
        AisInputKind kind,
        AisInput? input,
        Func<Uri, CancellationToken, Task<AisEndpointProbeResult>> probe)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(probe);
        _service = service;
        _kind = kind;
        _input = input;
        _probe = probe;
        _name = input?.Settings.Name ?? (kind == AisInputKind.Receiver && input is null ? Strings.AisInput_ReceiverName : string.Empty);
        _address = input?.Settings.Address ?? string.Empty;
        _useInput = input?.IsOn ?? true;
        if (input?.Manifest is { } manifest)
        {
            _known = (Origin(_address), manifest);
        }

        SaveCommand = new AsyncRelayCommand(SaveAsync, () => CanUseAddress);
        TestCommand = new AsyncRelayCommand(TestAsync, () => CanUseAddress && !_isTesting);
        StopTestCommand = new RelayCommand(() => _test?.Cancel());
        CancelCommand = new RelayCommand(Close);
        CheckAddress();
        LoadOptions();
    }

    /// <summary>Raised with the input's id after it has been saved.</summary>
    public event EventHandler<string>? Saved;

    /// <summary>Raised when the dialog is done.</summary>
    public event EventHandler? Closed;

    /// <summary>The dialog's title.</summary>
    public string Title => _input is not null ? Format(Strings.AisInputDialog_EditFormat, _input.Name)
        : _kind switch
        {
            AisInputKind.Receiver => Strings.AisInputDialog_AddReceiver,
            AisInputKind.AisStream => Strings.AisInputDialog_AddAisStream,
            AisInputKind.OpenWaters => Strings.AisInputDialog_AddOpenWaters,
            _ => Strings.AisInputDialog_AddRemote,
        };

    /// <summary>Whether the name can be changed.</summary>
    public bool HasName => _kind is AisInputKind.Receiver or AisInputKind.Remote;

    /// <summary>Whether it has an address.</summary>
    public bool HasAddress => HasName;

    /// <summary>Whether it's a remote endpoint, which can be tested.</summary>
    public bool IsRemote => _kind == AisInputKind.Remote;

    /// <summary>The input's name.</summary>
    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value ?? string.Empty);
    }

    /// <summary>An example of an address.</summary>
    public string AddressPlaceholder => IsRemote ? "https://boat-pi.local:7443" : "udp:10110";

    /// <summary>The input's address.</summary>
    public string Address
    {
        get => _address;
        set
        {
            if (SetProperty(ref _address, value ?? string.Empty))
            {
                _test?.Cancel();
                TestResult = null;
                TestFailed = false;
                CheckAddress();
                LoadOptions();
                SaveCommand.NotifyCanExecuteChanged();
                TestCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>What's wrong with the address, or <see langword="null"/>.</summary>
    public string? AddressError
    {
        get => _addressError;
        private set
        {
            if (SetProperty(ref _addressError, value))
            {
                OnPropertyChanged(nameof(HasAddressError));
            }
        }
    }

    /// <summary>Whether there's an <see cref="AddressError"/>.</summary>
    public bool HasAddressError => _addressError is not null;

    /// <summary>How to write the address, or how to put its error right.</summary>
    public string? AddressHint
    {
        get => _addressHint;
        private set
        {
            if (SetProperty(ref _addressHint, value))
            {
                OnPropertyChanged(nameof(HasAddressHint));
            }
        }
    }

    /// <summary>Whether there's an <see cref="AddressHint"/>.</summary>
    public bool HasAddressHint => _addressHint is not null;

    /// <summary>What a test that worked found, or <see langword="null"/>.</summary>
    public string? TestResult
    {
        get => _testResult;
        private set
        {
            if (SetProperty(ref _testResult, value))
            {
                OnPropertyChanged(nameof(HasTestResult));
                OnPropertyChanged(nameof(TestText));
            }
        }
    }

    /// <summary>Whether a test worked.</summary>
    public bool HasTestResult => _testResult is not null;

    /// <summary>Whether a test is running.</summary>
    public bool IsTesting
    {
        get => _isTesting;
        private set
        {
            if (SetProperty(ref _isTesting, value))
            {
                TestCommand.NotifyCanExecuteChanged();
            }
        }
    }

    /// <summary>The test button's text.</summary>
    public string TestText => _testFailed || HasTestResult ? Strings.AisInputDialog_TestAgain : Strings.AisInputDialog_Test;

    private bool TestFailed
    {
        set
        {
            if (SetProperty(ref _testFailed, value))
            {
                OnPropertyChanged(nameof(TestText));
                OnPropertyChanged(nameof(UseHint));
                OnPropertyChanged(nameof(HasUseHint));
            }
        }
    }

    /// <summary>The options.</summary>
    public ObservableCollection<LiveFeedOptionViewModel> Options { get; } = [];

    /// <summary>Whether there are options to set.</summary>
    public bool HasOptions => Options.Count > 0;

    /// <summary>The heading over options the add-in or endpoint describes, or <see langword="null"/> for SoundCharts' own.</summary>
    public string? OptionsHeader => !AisInputService.IsInternetFeed(_kind) && _known is { Manifest: var manifest }
        ? Format(
            Strings.AisInputDialog_OptionsHeaderFormat,
            (string.IsNullOrWhiteSpace(manifest.DisplayName) ? manifest.Id : manifest.DisplayName).ToUpperInvariant())
        : null;

    /// <summary>Whether there's an <see cref="OptionsHeader"/> over options.</summary>
    public bool HasOptionsHeader => HasOptions && OptionsHeader is not null;

    /// <summary>Whether a remote endpoint hasn't said yet what options it has.</summary>
    public bool OptionsComeLater => IsRemote && !IsUnencrypted && CurrentManifest is null;

    /// <summary>Whether keys saved for another address aren't used for this one.</summary>
    public bool KeysStayBehind =>
        IsRemote && !IsSavedOrigin && _input?.Settings.Options?.Values.Any(SecretReference.IsReference) == true;

    /// <summary>Whether it's switched on.</summary>
    public bool UseInput
    {
        get => _useInput;
        set => SetProperty(ref _useInput, value);
    }

    /// <summary>What saving does, under the switch.</summary>
    public string? UseHint => _testFailed ? Strings.AisInputDialog_UseHint : _input is not null ? Strings.AisInputDialog_Restarts : null;

    /// <summary>Whether there's a <see cref="UseHint"/>.</summary>
    public bool HasUseHint => UseHint is not null;

    /// <summary>The save button's text.</summary>
    public string SaveText => _input is null ? Strings.AisInputDialog_Add : Strings.Button_Save;

    /// <summary>Why it can't be saved, or <see langword="null"/>.</summary>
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

    /// <summary>Whether there's an <see cref="Error"/>.</summary>
    public bool HasError => _error is not null;

    /// <summary>Saves the input and closes.</summary>
    public AsyncRelayCommand SaveCommand { get; }

    /// <summary>Connects to the remote endpoint once and reads what it offers, without sending it any option.</summary>
    public AsyncRelayCommand TestCommand { get; }

    /// <summary>Stops a running test.</summary>
    public RelayCommand StopTestCommand { get; }

    /// <summary>Closes without saving.</summary>
    public RelayCommand CancelCommand { get; }

    private bool IsSavedOrigin => _input is not null && (!IsRemote || Origin(_address) == Origin(_input.Settings.Address));

    private AddinManifest? CurrentManifest =>
        _known is { } known && (!IsRemote || known.Origin == Origin(_address)) ? known.Manifest : null;

    /// <summary>Whether the address can be tried: not empty, and not unencrypted to another computer.</summary>
    private bool CanUseAddress => _kind switch
    {
        AisInputKind.Receiver => !string.IsNullOrWhiteSpace(_address) || _service.HasReceiverVariable,
        AisInputKind.Remote => !string.IsNullOrWhiteSpace(_address) && !IsUnencrypted,
        _ => true,
    };

    private bool IsUnencrypted =>
        Uri.TryCreate(_address.Trim(), UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttp
        && !AddinChannelFactory.IsAllowedRemoteAddress(uri);

    /// <summary>What can be said while the address is typed; the rest waits until it's used.</summary>
    private void CheckAddress()
    {
        AddressError = IsRemote && IsUnencrypted ? ErrorText.WithCode(new CodedError(ConnectionErrors.HttpsNeeded)) : null;
        AddressHint = _kind != AisInputKind.Receiver ? null
            : _service.HasReceiverVariable
                ? Strings.AisInputDialog_ReceiverHint + " " + Format(Strings.AisInputDialog_ReceiverEnvironmentFormat, AisFeedOptions.NmeaInputEnvironmentVariable)
                : Strings.AisInputDialog_ReceiverHint;
    }

    /// <summary>The remote endpoint's address, or <see langword="null"/> after saying what's wrong with it.</summary>
    private Uri? RemoteAddress()
    {
        if (!Uri.TryCreate(_address.Trim(), UriKind.Absolute, out var uri)
            || uri.Host.Length == 0
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            AddressError = Strings.AisInputDialog_RemoteInvalid;
            return null;
        }

        if (!AddinChannelFactory.IsAllowedRemoteAddress(uri))
        {
            AddressError = ErrorText.WithCode(new CodedError(ConnectionErrors.HttpsNeeded));
            return null;
        }

        // A password in the address would be saved, and shown, as plain text.
        if (uri.UserInfo.Length > 0 || uri.PathAndQuery != "/" || uri.Fragment.Length > 0)
        {
            AddressError = Strings.AisInputDialog_RemotePlain;
            return null;
        }

        return uri;
    }

    private void LoadOptions()
    {
        Options.Clear();
        var saved = _input?.Settings.Options;
        var manifest = CurrentManifest;
        var staticManifest = _kind == AisInputKind.Addin ? _input?.Addin?.Manifest : null;
        var fields = _kind switch
        {
            AisInputKind.AisStream => AisInputService.AisStreamFields,
            AisInputKind.OpenWaters => AisInputService.OpenWatersFields,
            AisInputKind.Receiver => [],
            // An endpoint on another computer can't ask for this one's environment variables.
            AisInputKind.Remote => Fields(manifest),
            _ => staticManifest is { Options.Count: > 0 }
                ? AddinOptionSchemaMapper.ToSourceOptionFields(staticManifest)
                : Fields(manifest),
        };
        var staticDefaults = staticManifest is null ? null : AddinOptionSchemaMapper.ToDefaultOptions(staticManifest);

        foreach (var field in fields)
        {
            var text = saved?.GetValueOrDefault(field.Name);
            var option = field.Kind == SourceOptionKind.Secret
                ? new LiveFeedOptionViewModel(
                    field,
                    string.Empty,
                    hasSavedSecret: IsSavedOrigin && (!string.IsNullOrWhiteSpace(text) || (_kind == AisInputKind.AisStream && _service.HasEarlierKey)),
                    environmentSet: field.EnvironmentVariable is { } variable && _service.IsVariableSet(variable))
                : new LiveFeedOptionViewModel(field, text ?? DefaultOf(_kind, field, manifest, staticDefaults), false, false);
            option.AutomationId = "AisInputDialog.Option." + field.Name;
            Options.Add(option);
        }

        OnPropertyChanged(nameof(HasOptions));
        OnPropertyChanged(nameof(OptionsHeader));
        OnPropertyChanged(nameof(HasOptionsHeader));
        OnPropertyChanged(nameof(OptionsComeLater));
        OnPropertyChanged(nameof(KeysStayBehind));
    }

    private static IReadOnlyList<SourceOptionField> Fields(AddinManifest? manifest) =>
        manifest is null ? [] : AddinOptionSchemaMapper.ToSourceOptionFields(manifest, allowManifestEnvironmentVariable: false);

    private static string DefaultOf(AisInputKind kind, SourceOptionField field, AddinManifest? manifest, IReadOnlyDictionary<string, string>? staticDefaults) =>
        field.Name == AisInputService.SpanOption && manifest is null && staticDefaults is null
            ? AisInputService.DefaultSpanOf(kind).ToString(CultureInfo.InvariantCulture)
            : staticDefaults?.GetValueOrDefault(field.Name) is { } staticDefault ? staticDefault
            : manifest?.DefaultOptions.GetValueOrDefault(field.Name) is { } text && !SecretReference.IsReference(text) ? text : string.Empty;

    private async Task TestAsync()
    {
        AddressError = null;
        AddressHint = null;
        TestResult = null;
        TestFailed = false;
        if (RemoteAddress() is not { } address)
        {
            return;
        }

        using var test = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        _test = test;
        IsTesting = true;
        try
        {
            var result = await _probe(address, test.Token).ConfigureAwait(true);
            test.Token.ThrowIfCancellationRequested();
            if (result.Manifest is { } manifest)
            {
                _known = (Origin(_address), manifest);
                LoadOptions();
                TestResult = Format(
                    manifest.Options.Count == 0 ? Strings.AisInputDialog_TestedNoOptionsFormat : Strings.AisInputDialog_TestedFormat,
                    AisInputItemViewModel.DescribeManifest(manifest) ?? address.Host);
            }
            else
            {
                TestFailed = true;
                var failure = result.Failure ?? new CodedError(ConnectionErrors.Failed);
                AddressError = ErrorText.WithCode(AisInputText.Failure(failure, address.GetLeftPart(UriPartial.Authority)), failure.Code);
                AddressHint = failure.Code == ConnectionErrors.CertificateUntrusted ? Strings.AisInputs_Problem_CertificateHint : null;
            }
        }
        catch (OperationCanceledException) when (test.IsCancellationRequested)
        {
            // Stopped, or the address changed.
        }
        finally
        {
            _test = null;
            IsTesting = false;
        }
    }

    private async Task SaveAsync()
    {
        Error = null;
        var address = _address.Trim();
        if (_kind == AisInputKind.Receiver && address.Length > 0 && NmeaInput.Parse(address) is null)
        {
            AddressError = Strings.AisInputDialog_ReceiverInvalid;
            return;
        }

        if (IsRemote)
        {
            if (RemoteAddress() is not { } uri)
            {
                return;
            }

            address = uri.GetLeftPart(UriPartial.Authority);
        }

        if (Options.FirstOrDefault(o => !o.IsValid) is { } bad)
        {
            Error = bad.InvalidText;
            return;
        }

        if (AisInputService.IsInternetFeed(_kind)
            && Options.FirstOrDefault(o => o.Field.Name == AisInputService.EndpointOption) is { Text: { } endpoint }
            && !string.IsNullOrWhiteSpace(endpoint)
            && !AisFeedOptions.TryParseEndpoint(endpoint, out _))
        {
            Error = Strings.AisInput_EndpointInvalid;
            return;
        }

        var options = OptionsToSave();
        if (_kind == AisInputKind.Addin && _input is not null)
        {
            try
            {
                var errors = await _service.ValidateAddinOptionsAsync(_input.Id, options, _closing.Token).ConfigureAwait(true);
                if (errors.Count > 0)
                {
                    Error = Format(Strings.AisInputDialog_NotAcceptedFormat, _input.Name, string.Join("; ", errors));
                    return;
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }

        var settings = new AisInputSettings
        {
            Id = _input?.Id ?? _service.NewId(_kind),
            Kind = _kind,
            Name = HasName && !string.IsNullOrWhiteSpace(_name) ? _name.Trim() : null,
            IsOn = _useInput,
            Address = HasAddress && address.Length > 0 ? address : null,
            Options = options.Count > 0 ? options : null,
        };
        try
        {
            _service.Save(settings, [.. Options.Select(o => o.Field)]);
        }
        catch (SecretStoreException ex)
        {
            Error = DescribeSecretError(ex.Error);
            return;
        }

        Saved?.Invoke(this, settings.Id);
        Close();
    }

    private string DescribeSecretError(CodedError error)
    {
        // These keys can come from an environment variable instead.
        var variable = _kind switch
        {
            AisInputKind.AisStream => AisFeedOptions.KeyEnvironmentVariable,
            AisInputKind.OpenWaters => OpenWatersFeedOptions.TokenEnvironmentVariable,
            _ => null,
        };
        return error.Code == ConnectionErrors.NoSecretStore && variable is not null
            ? ErrorText.WithCode(Format(Strings.AisInput_NoSecretStoreFormat, variable), error.Code)
            : ErrorText.WithCode(error);
    }

    private Dictionary<string, string> OptionsToSave()
    {
        var saved = IsSavedOrigin ? _input?.Settings.Options : null;
        if (IsRemote && CurrentManifest is null)
        {
            // It hasn't said what its options are, so they're kept as they were.
            return new(saved ?? []);
        }

        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var option in Options)
        {
            if (!string.IsNullOrWhiteSpace(option.Text))
            {
                options[option.Field.Name] = option.Text.Trim();
            }
            else if (option.IsSecret && saved?.GetValueOrDefault(option.Field.Name) is { Length: > 0 } kept)
            {
                options[option.Field.Name] = kept;
            }
        }

        return options;
    }

    private void Close()
    {
        _closing.Cancel();
        Closed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The scheme, host and port, which say who gets what's sent.</summary>
    private static string Origin(string? address) =>
        Uri.TryCreate(address?.Trim(), UriKind.Absolute, out var uri) ? uri.GetLeftPart(UriPartial.Authority) : string.Empty;

    private static string Format(string format, params object?[] values) => string.Format(CultureInfo.CurrentCulture, format, values);
}
