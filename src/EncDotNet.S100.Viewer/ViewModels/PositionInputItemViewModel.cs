using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Position;
using EncDotNet.S100.Viewer.Services.DynamicSources.Position.DeviceLocation;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>One row in <see cref="PositionInputsViewModel"/>.</summary>
internal sealed class PositionInputItemViewModel : ViewModelBase
{
    private readonly Action<string, bool> _setOn;
    private readonly Action<string> _moveUp;
    private readonly Action<string> _moveDown;
    private readonly Action<PositionInput> _edit;
    private readonly Action<string> _remove;
    private readonly Action<string> _retry;
    private readonly Action<PositionInput> _review;
    private PositionInput _input;
    private int _index;
    private int _count;

    public PositionInputItemViewModel(
        PositionInput input,
        int index,
        int count,
        Action<string, bool> setOn,
        Action<string> moveUp,
        Action<string> moveDown,
        Action<PositionInput> edit,
        Action<string> remove,
        Action<string> retry,
        Action<PositionInput> review)
    {
        ArgumentNullException.ThrowIfNull(input);
        _input = input;
        _index = index;
        _count = count;
        _setOn = setOn;
        _moveUp = moveUp;
        _moveDown = moveDown;
        _edit = edit;
        _remove = remove;
        _retry = retry;
        _review = review;

        MoveUpCommand = new RelayCommand(() => _moveUp(_input.Id), () => CanMoveUp);
        MoveDownCommand = new RelayCommand(() => _moveDown(_input.Id), () => CanMoveDown);
        EditCommand = new RelayCommand(() => _edit(_input), () => CanEdit);
        RemoveCommand = new RelayCommand(() => _remove(_input.Id), () => CanRemove);
        RetryCommand = new RelayCommand(() => _retry(_input.Id), () => CanRetry);
        ReviewCommand = new RelayCommand(() => _review(_input), () => CanReview);
    }

    public PositionInput Input => _input;

    public string Id => _input.Id;

    public string Name => _input.Name;

    public string Address => _input.Address ?? string.Empty;

    public bool HasAddress => !string.IsNullOrWhiteSpace(_input.Address);

    public bool IsOn
    {
        get => _input.IsOn;
        set
        {
            if (_input.IsOn != value)
            {
                _setOn(_input.Id, value);
            }
        }
    }

    public bool IsToggleEnabled => !CanReview;

    public bool IsActiveProvider => _input.Status.IsActive;

    public string StateText => FormatState(_input.State);

    /// <summary>That its fixes are made up or recorded, in a word, or <see langword="null"/> when they're live.</summary>
    public string? NotLiveBadge => InputKindText.Badge(_input.Status.Kind);

    /// <summary>What <see cref="NotLiveBadge"/> means.</summary>
    public string? NotLiveText => InputKindText.PositionDescription(_input.Status.Kind);

    /// <summary>Whether its fixes aren't live.</summary>
    public bool IsNotLive => NotLiveBadge is not null;

    public string? ErrorText => ResolveErrorText(_input);

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorText);

    public bool CanMoveUp => _index > 0;

    public bool CanMoveDown => _index + 1 < _count;

    public bool CanEdit => _input.Kind is PositionInputKind.NmeaReceiver or PositionInputKind.Gpsd or PositionInputKind.Remote;

    public bool CanRemove => _input.CanRemove;

    public bool CanRetry => _input.IsOn && !CanReview && _input.State is PositionInputState.Retrying or PositionInputState.Stopped or PositionInputState.NoFix or PositionInputState.Unavailable or PositionInputState.PermissionDenied;

    public bool CanReview => _input.Kind == PositionInputKind.Addin && _input.Addin is { Manifest: not null, IsAllowed: false };

    public RelayCommand MoveUpCommand { get; }

    public RelayCommand MoveDownCommand { get; }

    public RelayCommand EditCommand { get; }

    public RelayCommand RemoveCommand { get; }

    public RelayCommand RetryCommand { get; }

    public RelayCommand ReviewCommand { get; }

    public void Update(PositionInput input, int index, int count)
    {
        _input = input;
        _index = index;
        _count = count;

        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Address));
        OnPropertyChanged(nameof(HasAddress));
        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(IsToggleEnabled));
        OnPropertyChanged(nameof(IsActiveProvider));
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(NotLiveBadge));
        OnPropertyChanged(nameof(NotLiveText));
        OnPropertyChanged(nameof(IsNotLive));
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(HasError));
        OnPropertyChanged(nameof(CanMoveUp));
        OnPropertyChanged(nameof(CanMoveDown));
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanRemove));
        OnPropertyChanged(nameof(CanRetry));
        OnPropertyChanged(nameof(CanReview));

        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
        EditCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        RetryCommand.NotifyCanExecuteChanged();
        ReviewCommand.NotifyCanExecuteChanged();
    }

    private static string? ResolveErrorText(PositionInput input)
    {
        if (!string.IsNullOrWhiteSpace(input.Status.ConnectionStatus.Error))
        {
            return input.Status.ConnectionStatus.Error;
        }

        if (input.Kind != PositionInputKind.DeviceLocation)
        {
            return null;
        }

        return input.State switch
        {
            PositionInputState.PermissionDenied => DeviceLocationGuidance.ForCurrentPlatform(PlatformLocationStatus.PermissionDenied),
            PositionInputState.Unavailable => DeviceLocationGuidance.ForCurrentPlatform(PlatformLocationStatus.Unavailable),
            _ => null,
        };
    }

    private static string FormatState(PositionInputState state) => state switch
    {
        PositionInputState.Off => Strings.PositionInputs_State_Off,
        PositionInputState.Held => Strings.InputSet_State_Held,
        PositionInputState.Inactive => Strings.PositionInputs_State_Inactive,
        PositionInputState.Standby => Strings.PositionInputs_State_Standby,
        PositionInputState.Connecting => Strings.PositionInputs_State_Connecting,
        PositionInputState.AcquiringFix => Strings.PositionInputs_State_AcquiringFix,
        PositionInputState.Receiving => Strings.PositionInputs_State_Receiving,
        PositionInputState.NoFix => Strings.PositionInputs_State_NoFix,
        PositionInputState.PermissionDenied => Strings.PositionInputs_State_PermissionDenied,
        PositionInputState.Unavailable => Strings.PositionInputs_State_Unavailable,
        PositionInputState.Retrying => Strings.PositionInputs_State_Retrying,
        PositionInputState.Restarting => Strings.PositionInputs_State_Restarting,
        PositionInputState.Stopped => Strings.PositionInputs_State_Stopped,
        PositionInputState.KeyNeeded => Strings.PositionInputs_State_KeyNeeded,
        PositionInputState.NeedsSettings => Strings.PositionInputs_State_NeedsSettings,
        PositionInputState.NeedsHttps => Strings.PositionInputs_State_NeedsHttps,
        PositionInputState.NeedsReview => Strings.AisInputs_State_NeedsReview,
        PositionInputState.Changed => Strings.AisInputs_State_Changed,
        PositionInputState.Blocked => Strings.AisInputs_State_Blocked,
        _ => state.ToString(),
    };
}
