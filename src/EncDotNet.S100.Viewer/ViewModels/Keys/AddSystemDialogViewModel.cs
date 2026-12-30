using System.Globalization;
using System.Security.Cryptography;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.ProtectedData;
using EncDotNet.S100.Viewer.Services.Secrets;

namespace EncDotNet.S100.Viewer.ViewModels.Keys;

/// <summary>
/// Add a system that protected data is opened as (S-100 Part 15 §15-7.3): from
/// its hardware ID, or from its user permit and the manufacturer key. The key is
/// used once and never kept.
/// </summary>
internal sealed class AddSystemDialogViewModel : ViewModelBase
{
    private readonly ProtectedDataKeyring _keyring;
    private readonly TimeProvider _time;
    private bool _usesUserPermit;
    private string _hardwareIdText = "";
    private string _userPermitText = "";
    private string _manufacturerKeyText = "";
    private string _name;
    private string? _addError;

    public AddSystemDialogViewModel(ProtectedDataKeyring keyring, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(keyring);
        ArgumentNullException.ThrowIfNull(time);
        _keyring = keyring;
        _time = time;
        _name = Environment.MachineName.Split('.')[0];
        AddCommand = new AsyncRelayCommand(AddAsync, () => CanAdd);
        CancelCommand = new RelayCommand(Close);
    }

    /// <summary>Raised when the dialog should close.</summary>
    public event EventHandler? Closed;

    public string Intro => string.Format(CultureInfo.CurrentCulture, Strings.Keys_AddSystem_IntroFormat, _keyring.StoreName);

    /// <summary>Add from the hardware ID.</summary>
    public bool UsesHardwareId
    {
        get => !_usesUserPermit;
        set => UsesUserPermit = !value;
    }

    /// <summary>Add from the user permit and the manufacturer key.</summary>
    public bool UsesUserPermit
    {
        get => _usesUserPermit;
        set
        {
            if (SetProperty(ref _usesUserPermit, value))
                OnInput();
        }
    }

    public string HardwareIdText
    {
        get => _hardwareIdText;
        set => SetInput(ref _hardwareIdText, value);
    }

    public string UserPermitText
    {
        get => _userPermitText;
        set => SetInput(ref _userPermitText, value);
    }

    public string ManufacturerKeyText
    {
        get => _manufacturerKeyText;
        set => SetInput(ref _manufacturerKeyText, value);
    }

    public string Name
    {
        get => _name;
        set => SetInput(ref _name, value);
    }

    /// <summary>What's wrong with what was typed, or why the last attempt failed; <see langword="null"/> when nothing is.</summary>
    public string? Error
    {
        get
        {
            if (_addError is not null)
                return _addError;
            if (UsesHardwareId && HasText(_hardwareIdText) && ParseHardwareId() is null)
                return Strings.Keys_AddSystem_BadHardwareId;
            if (HasText(_userPermitText) && ParseUserPermit() is null)
                return Strings.Keys_AddSystem_BadUserPermit;
            return UsesUserPermit && HasText(_manufacturerKeyText) && ParseManufacturerKey() is null ? Strings.Keys_AddSystem_BadManufacturerKey : null;
        }
    }

    public bool HasError => Error is not null;

    public bool CanAdd => HasText(_name) && (UsesUserPermit
        ? ParseUserPermit() is not null && ParseManufacturerKey() is not null
        : ParseHardwareId() is not null && (!HasText(_userPermitText) || ParseUserPermit() is not null));

    public IAsyncRelayCommand AddCommand { get; }
    public IRelayCommand CancelCommand { get; }

    private async Task AddAsync()
    {
        if (!CanAdd)
            return;
        var userPermit = ParseUserPermit();
        HardwareId hardwareId;
        if (UsesUserPermit)
        {
            var key = ParseManufacturerKey()!;
            hardwareId = userPermit!.DecryptHardwareId(key);
            CryptographicOperations.ZeroMemory(key);
        }
        else
        {
            hardwareId = ParseHardwareId()!;
        }

        if (await _keyring.FindAsync(hardwareId) is { } existing)
        {
            Fail(string.Format(CultureInfo.CurrentCulture, Strings.Keys_AddSystem_DuplicateFormat, existing.Name));
            return;
        }

        try
        {
            _keyring.Add(hardwareId, _name, _time.GetUtcNow(), userPermit);
        }
        catch (SecretStoreException)
        {
            Fail(string.Format(CultureInfo.CurrentCulture, Strings.Keys_AddSystem_StoreRefusedFormat, _keyring.StoreName));
            return;
        }

        Close();
    }

    private void Fail(string error)
    {
        _addError = error;
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(HasError));
    }

    private void Close()
    {
        // The dialog can outlive its closing; what was typed shouldn't.
        _hardwareIdText = _manufacturerKeyText = "";
        OnPropertyChanged(nameof(HardwareIdText));
        OnPropertyChanged(nameof(ManufacturerKeyText));
        Closed?.Invoke(this, EventArgs.Empty);
    }

    private void SetInput(ref string field, string? value, [System.Runtime.CompilerServices.CallerMemberName] string? property = null)
    {
        if (SetProperty(ref field, value ?? "", property))
            OnInput();
    }

    private void OnInput()
    {
        _addError = null;
        OnPropertyChanged(nameof(UsesHardwareId));
        OnPropertyChanged(nameof(Error));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(CanAdd));
        AddCommand.NotifyCanExecuteChanged();
    }

    private HardwareId? ParseHardwareId() => TryParse(_hardwareIdText, HardwareId.Parse);

    private UserPermit? ParseUserPermit() => TryParse(_userPermitText, UserPermit.Parse);

    private byte[]? ParseManufacturerKey() =>
        TryParse(_manufacturerKeyText, Convert.FromHexString) is { Length: 16 } key ? key : null;

    // IDs are often written in groups, so white space doesn't count.
    private static T? TryParse<T>(string text, Func<string, T> parse)
        where T : class
    {
        try
        {
            return HasText(text) ? parse(string.Concat(text.Where(c => !char.IsWhiteSpace(c)))) : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static bool HasText(string text) => !string.IsNullOrWhiteSpace(text);
}
