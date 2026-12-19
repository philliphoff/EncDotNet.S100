using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Sonar;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// The list of sonars (#2161): Settings &gt; Vessels adds, changes and removes
/// them, and the Sonar panel shows their state and switches.
/// </summary>
internal sealed class SonarInputsViewModel : ViewModelBase, IDisposable
{
    private readonly SonarState _state;
    private readonly SonarService _sonar;
    private readonly Func<Task<string?>> _pickRecording;
    private readonly Action<Action> _post;
    private int _refreshPending;
    private bool _disposed;
    private SonarInput? _edited;
    private bool _isNew;
    private string _name = string.Empty;
    private string _address = string.Empty;
    private string? _error;

    /// <summary>Creates the list.</summary>
    /// <param name="state">The sonar's set-up.</param>
    /// <param name="sonar">The sonar.</param>
    /// <param name="pickRecording">Asks the user for a recording; <see langword="null"/> when they pick none.</param>
    /// <param name="showList">Opens Settings at the list.</param>
    /// <param name="post">Runs work on the UI thread.</param>
    public SonarInputsViewModel(SonarState state, SonarService sonar, Func<Task<string?>> pickRecording, Action showList, Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(sonar);
        ArgumentNullException.ThrowIfNull(pickRecording);
        ArgumentNullException.ThrowIfNull(showList);
        ArgumentNullException.ThrowIfNull(post);
        _state = state;
        _sonar = sonar;
        _pickRecording = pickRecording;
        _post = post;
        AddNetworkCommand = new RelayCommand(() => Add(SonarInputKind.PingFrames, "udp:10120"));
        AddNmeaCommand = new RelayCommand(() => Add(SonarInputKind.Nmea, "udp:10110"));
        AddRecordingCommand = new RelayCommand(() => Add(SonarInputKind.Recording, string.Empty));
        BrowseCommand = new AsyncRelayCommand(BrowseAsync);
        SaveCommand = new RelayCommand(Save);
        CancelCommand = new RelayCommand(Close);
        ShowListCommand = new RelayCommand(showList);
        _state.Changed += OnStateChanged;
        _sonar.Changed += OnSonarChanged;
        Refresh();
    }

    /// <summary>The sonars, the simulator first.</summary>
    public ObservableCollection<SonarInputRow> Items { get; } = [];

    /// <summary>Starts adding a sonar that sends ping messages.</summary>
    public ICommand AddNetworkCommand { get; }

    /// <summary>Starts adding an echo sounder on NMEA 0183.</summary>
    public ICommand AddNmeaCommand { get; }

    /// <summary>Starts adding a recording.</summary>
    public ICommand AddRecordingCommand { get; }

    /// <summary>Picks the recording's file.</summary>
    public IAsyncRelayCommand BrowseCommand { get; }

    /// <summary>Keeps what was entered, unless the address is wrong.</summary>
    public ICommand SaveCommand { get; }

    /// <summary>Closes the editor and changes nothing.</summary>
    public ICommand CancelCommand { get; }

    /// <summary>Opens Settings at this list.</summary>
    public ICommand ShowListCommand { get; }

    /// <summary>Whether the editor is open.</summary>
    public bool IsEditing => _edited is not null;

    /// <summary>The editor's title.</summary>
    public string EditorTitle => (_isNew, _edited?.Kind) switch
    {
        (true, SonarInputKind.Nmea) => Strings.SonarInputs_AddNmea,
        (true, SonarInputKind.Recording) => Strings.SonarInputs_AddRecording,
        (true, _) => Strings.SonarInputs_AddNetwork,
        _ => string.Format(CultureInfo.CurrentCulture, Strings.SonarInputs_EditTitle, _edited?.DisplayName),
    };

    /// <summary>Whether the input has an address or a file: all but the simulator.</summary>
    public bool HasAddress => _edited is { Kind: not SonarInputKind.Simulator };

    /// <summary>Whether the input is a file to pick.</summary>
    public bool IsRecording => _edited is { Kind: SonarInputKind.Recording };

    /// <summary>What the address box is: an address or a file.</summary>
    public string AddressLabel => IsRecording ? Strings.SonarInputs_Label_File : Strings.SonarInputs_Label_Address;

    /// <summary>What an address looks like.</summary>
    public string AddressHint => _edited?.Kind switch
    {
        SonarInputKind.PingFrames => Strings.SonarInputs_Hint_PingAddress,
        SonarInputKind.Nmea => Strings.SonarInputs_Hint_NmeaAddress,
        SonarInputKind.Recording => Strings.SonarInputs_Hint_File,
        _ => string.Empty,
    };

    /// <summary>The name; empty for the default.</summary>
    public string EditorName
    {
        get => _name;
        set => SetProperty(ref _name, value ?? string.Empty);
    }

    /// <summary>The address or file.</summary>
    public string EditorAddress
    {
        get => _address;
        set
        {
            if (SetProperty(ref _address, value ?? string.Empty))
                Error = null;
        }
    }

    /// <summary>How far the transducer is behind the bow.</summary>
    public decimal? EditorAft
    {
        get => (decimal?)_edited?.TransducerAftOfBow;
        set => Set(value, static (i, v) => i with { TransducerAftOfBow = v });
    }

    /// <summary>How far the transducer is to starboard of the centreline.</summary>
    public decimal? EditorStarboard
    {
        get => (decimal?)_edited?.TransducerStarboard;
        set => Set(value, static (i, v) => i with { TransducerStarboard = v });
    }

    /// <summary>How deep the transducer is below the waterline.</summary>
    public decimal? EditorDepth
    {
        get => (decimal?)_edited?.TransducerDepth;
        set => Set(value, static (i, v) => i with { TransducerDepth = v });
    }

    /// <summary>Seconds added to the time of each ping.</summary>
    public decimal? EditorClock
    {
        get => (decimal?)_edited?.ClockCorrection;
        set => Set(value, static (i, v) => i with { ClockCorrection = v });
    }

    /// <summary>What's wrong with the address, or <see langword="null"/>.</summary>
    public string? Error
    {
        get => _error;
        private set
        {
            if (SetProperty(ref _error, value))
                OnPropertyChanged(nameof(HasError));
        }
    }

    /// <summary>Whether there's an <see cref="Error"/>.</summary>
    public bool HasError => _error is not null;

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _state.Changed -= OnStateChanged;
        _sonar.Changed -= OnSonarChanged;
    }

    private void Add(SonarInputKind kind, string address)
    {
        // A new sonar is most likely where the last one is.
        var like = _state.Current.Inputs[^1];
        Edit(
            new SonarInput
            {
                Id = Guid.NewGuid().ToString("N"),
                Kind = kind,
                Address = address,
                IsOn = true,
                TransducerAftOfBow = like.TransducerAftOfBow,
                TransducerStarboard = like.TransducerStarboard,
                TransducerDepth = like.TransducerDepth,
            },
            isNew: true);
    }

    private void Edit(SonarInput input, bool isNew)
    {
        _isNew = isNew;
        _edited = input;
        _name = input.Name ?? string.Empty;
        _address = input.Address;
        _error = null;
        OnPropertyChanged(string.Empty);
    }

    private void Set(decimal? value, Func<SonarInput, double, SonarInput> change)
    {
        // An emptied box keeps the last value.
        if (value is { } v && _edited is { } input)
            _edited = change(input, (double)v);
    }

    private async Task BrowseAsync()
    {
        if (await _pickRecording() is { } path && IsRecording)
            EditorAddress = path;
    }

    private void Save()
    {
        if (_edited is not { } input)
            return;
        var address = EditorAddress.Trim();
        if (SonarInput.AddressError(input.Kind, address) is { } error)
        {
            Error = error;
            return;
        }

        // The switch may have changed while the editor was open, or the input been removed.
        var now = _state.Current.Inputs.FirstOrDefault(i => i.Id == input.Id);
        if (now is not null || _isNew)
        {
            var saved = input with
            {
                Name = string.IsNullOrWhiteSpace(EditorName) ? null : EditorName.Trim(),
                Address = address,
                IsOn = now?.IsOn ?? true,
            };
            _state.Update(c => c.WithInput(saved));
        }

        Close();
    }

    private void Close()
    {
        _edited = null;
        _error = null;
        OnPropertyChanged(string.Empty);
    }

    private void Remove(string id)
    {
        if (_edited?.Id == id)
            Close();
        _state.Update(c => c.WithoutInput(id));
    }

    private void OnStateChanged(object? sender, EventArgs e) => Refresh();

    private void OnSonarChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _refreshPending, 1) != 0)
            return;
        _post(() =>
        {
            Volatile.Write(ref _refreshPending, 0);
            Refresh();
        });
    }

    private void Refresh()
    {
        if (_disposed)
            return;
        var configuration = _state.Current;
        var statuses = _sonar.Current.Inputs;

        // Rows stay as they change, so focus and a screen reader's place do too.
        for (var i = Items.Count - 1; i >= 0; i--)
        {
            if (!configuration.Inputs.Any(input => input.Id == Items[i].Id))
                Items.RemoveAt(i);
        }

        // Inputs are only added at the end, so the rest are in order.
        for (var i = 0; i < configuration.Inputs.Count; i++)
        {
            var input = configuration.Inputs[i];
            if (i == Items.Count)
            {
                Items.Add(new SonarInputRow(
                    input,
                    (id, isOn) => _state.Update(c => c.WithInputOn(id, isOn)),
                    id =>
                    {
                        if (_state.Current.Inputs.FirstOrDefault(x => x.Id == id) is { } now)
                            Edit(now, isNew: false);
                    },
                    Remove));
            }

            // The sonar hasn't looked since the switch was changed.
            var status = statuses.FirstOrDefault(s => s.Input.Id == input.Id && s.Input.IsOn == input.IsOn)
                ?? new SonarInputStatus(input, !input.IsOn ? SonarInputState.Off : configuration.IsOn ? SonarInputState.Connecting : SonarInputState.Ready);
            Items[i].Show(input, status);
        }
    }
}

/// <summary>One sonar in the list.</summary>
internal sealed class SonarInputRow : ViewModelBase
{
    private readonly Action<string, bool> _switch;
    private SonarInput _input;
    private SonarInputStatus _status;

    /// <summary>Creates a row.</summary>
    /// <param name="input">The sonar.</param>
    /// <param name="switchInput">Switches it on or off.</param>
    /// <param name="edit">Opens it in the editor.</param>
    /// <param name="remove">Removes it.</param>
    public SonarInputRow(SonarInput input, Action<string, bool> switchInput, Action<string> edit, Action<string> remove)
    {
        ArgumentNullException.ThrowIfNull(input);
        _input = input;
        _status = new SonarInputStatus(input, SonarInputState.Off);
        _switch = switchInput;
        EditCommand = new RelayCommand(() => edit(Id));
        RemoveCommand = new RelayCommand(() => remove(Id));
    }

    /// <summary>The input's id.</summary>
    public string Id => _input.Id;

    /// <summary>Its name.</summary>
    public string Name => _input.DisplayName;

    /// <summary>Its address or file, when the name isn't already that.</summary>
    public string Address => _input.Address == Name ? string.Empty : _input.Address;

    /// <summary>Whether there's an <see cref="Address"/> to show.</summary>
    public bool HasAddress => Address.Length > 0;

    /// <summary>Whether it's switched on.</summary>
    public bool IsOn
    {
        get => _input.IsOn;
        set
        {
            if (value != _input.IsOn)
                _switch(Id, value);
        }
    }

    /// <summary>What it's doing.</summary>
    public string StateText => SonarText.State(_status.State);

    /// <summary>Why it failed.</summary>
    public string? ErrorText => _status.Error;

    /// <summary>Whether it failed.</summary>
    public bool HasError => _status.Error is not null;

    /// <summary>Whether it can be removed: all but the simulator.</summary>
    public bool CanRemove => _input.Kind != SonarInputKind.Simulator;

    /// <summary>The Edit button for a screen reader.</summary>
    public string EditName => string.Format(CultureInfo.CurrentCulture, Strings.SonarInputs_EditTitle, Name);

    /// <summary>The Remove button for a screen reader.</summary>
    public string RemoveName => string.Format(CultureInfo.CurrentCulture, Strings.SonarInputs_RemoveName, Name);

    /// <summary>Opens it in the editor.</summary>
    public ICommand EditCommand { get; }

    /// <summary>Removes it from the list.</summary>
    public ICommand RemoveCommand { get; }

    /// <summary>Shows the input as it is now.</summary>
    /// <param name="input">The input.</param>
    /// <param name="status">What it's doing.</param>
    public void Show(SonarInput input, SonarInputStatus status)
    {
        if (input == _input && status.State == _status.State && status.Error == _status.Error)
            return;
        _input = input;
        _status = status;
        OnPropertyChanged(string.Empty);
    }
}
