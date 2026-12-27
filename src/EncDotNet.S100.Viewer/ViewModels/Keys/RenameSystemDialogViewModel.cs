using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Viewer.Services.ProtectedData;

namespace EncDotNet.S100.Viewer.ViewModels.Keys;

/// <summary>Renames a system on the Protected data tab.</summary>
internal sealed class RenameSystemDialogViewModel : ViewModelBase
{
    private readonly ProtectedDataKeyring _keyring;
    private readonly string _id;
    private string _name;

    public RenameSystemDialogViewModel(ProtectedDataKeyring keyring, ProtectedSystemReference system)
    {
        ArgumentNullException.ThrowIfNull(keyring);
        ArgumentNullException.ThrowIfNull(system);
        _keyring = keyring;
        _id = system.Id;
        _name = system.Name;
        SaveCommand = new RelayCommand(Save, () => CanSave);
        CancelCommand = new RelayCommand(() => Closed?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>Raised when the dialog should close.</summary>
    public event EventHandler? Closed;

    public string Name
    {
        get => _name;
        set
        {
            if (!SetProperty(ref _name, value ?? ""))
                return;
            OnPropertyChanged(nameof(CanSave));
            SaveCommand.NotifyCanExecuteChanged();
        }
    }

    public bool CanSave => !string.IsNullOrWhiteSpace(_name);

    public IRelayCommand SaveCommand { get; }
    public IRelayCommand CancelCommand { get; }

    private void Save()
    {
        if (!CanSave)
            return;
        _keyring.Rename(_id, _name);
        Closed?.Invoke(this, EventArgs.Empty);
    }
}
