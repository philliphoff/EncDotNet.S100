using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Sonar;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Addins;
using EncDotNet.S100.Viewer.Services.InputSets;
using EncDotNet.S100.Viewer.Services.Secrets;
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
    private readonly SonarAddins _addins;
    private readonly IAddinReviewShell _review;
    private readonly Func<Task<string?>> _pickRecording;
    private readonly Action<Action> _post;
    private int _refreshPending;
    private bool _disposed;
    private SonarInput? _edited;
    private bool _isNew;
    private string _name = string.Empty;
    private string _address = string.Empty;
    private string? _error;
    private string? _notice;
    private string? _testResult;
    private IReadOnlyList<SourceOptionField> _fields = [];
    private CancellationTokenSource? _test;

    /// <summary>Creates the list.</summary>
    /// <param name="state">The sonar's set-up.</param>
    /// <param name="sonar">The sonar.</param>
    /// <param name="addins">The sonars that other programs supply.</param>
    /// <param name="review">Asks the user whether an add-in may run.</param>
    /// <param name="pickRecording">Asks the user for a recording; <see langword="null"/> when they pick none.</param>
    /// <param name="showList">Opens Settings at the list.</param>
    /// <param name="post">Runs work on the UI thread.</param>
    public SonarInputsViewModel(
        SonarState state,
        SonarService sonar,
        SonarAddins addins,
        IAddinReviewShell review,
        Func<Task<string?>> pickRecording,
        Action showList,
        Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(sonar);
        ArgumentNullException.ThrowIfNull(addins);
        ArgumentNullException.ThrowIfNull(review);
        ArgumentNullException.ThrowIfNull(pickRecording);
        ArgumentNullException.ThrowIfNull(showList);
        ArgumentNullException.ThrowIfNull(post);
        _state = state;
        _sonar = sonar;
        _addins = addins;
        _review = review;
        _pickRecording = pickRecording;
        _post = post;
        AddNetworkCommand = new RelayCommand(() => Add(SonarInputKind.PingFrames, "udp:10120"));
        AddNmeaCommand = new RelayCommand(() => Add(SonarInputKind.Nmea, "udp:10110"));
        AddRecordingCommand = new RelayCommand(() => Add(SonarInputKind.Recording, string.Empty));
        AddRemoteCommand = new RelayCommand(() => Add(SonarInputKind.Remote, string.Empty));
        FindAddinsCommand = new RelayCommand(FindAddins);
        OpenFolderCommand = new RelayCommand(() => _review.OpenFolder(_addins.Directory));
        TestCommand = new AsyncRelayCommand(TestAsync);
        BrowseCommand = new AsyncRelayCommand(BrowseAsync);
        SaveCommand = new RelayCommand(Save);
        CancelCommand = new RelayCommand(Close);
        ShowListCommand = new RelayCommand(showList);
        _state.Changed += OnStateChanged;
        _sonar.Changed += OnSonarChanged;
        _addins.Changed += OnStateChanged;
        Refresh();
    }

    /// <summary>The sonars, the simulator first.</summary>
    public ObservableCollection<SonarInputRow> Items { get; } = [];

    /// <summary>What an applied input set does to these inputs, or <see langword="null"/>.</summary>
    public string? InputSetBanner => InputSetText.SonarBanner(_state.AppliedSet, _state.Current.Inputs.Any(_state.IsHeld));

    /// <summary>Whether there's an <see cref="InputSetBanner"/>.</summary>
    public bool HasInputSetBanner => InputSetBanner is not null;

    /// <summary>Starts adding a sonar that sends ping messages.</summary>
    public ICommand AddNetworkCommand { get; }

    /// <summary>Starts adding an echo sounder on NMEA 0183.</summary>
    public ICommand AddNmeaCommand { get; }

    /// <summary>Starts adding a recording.</summary>
    public ICommand AddRecordingCommand { get; }

    /// <summary>Starts adding a service at an address.</summary>
    public ICommand AddRemoteCommand { get; }

    /// <summary>Looks for sonars in the add-ins folder.</summary>
    public ICommand FindAddinsCommand { get; }

    /// <summary>Opens the add-ins folder.</summary>
    public ICommand OpenFolderCommand { get; }

    /// <summary>Connects to the address once and reads what it offers. Nothing is sent to it.</summary>
    public IAsyncRelayCommand TestCommand { get; }

    /// <summary>What came of looking for add-ins, or <see langword="null"/>.</summary>
    public string? Notice
    {
        get => _notice;
        private set
        {
            if (SetProperty(ref _notice, value))
                OnPropertyChanged(nameof(HasNotice));
        }
    }

    /// <summary>Whether there's a <see cref="Notice"/>.</summary>
    public bool HasNotice => _notice is not null;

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
        (true, SonarInputKind.Remote) => Strings.SonarInputs_AddRemote,
        (true, _) => Strings.SonarInputs_AddNetwork,
        _ => string.Format(CultureInfo.CurrentCulture, Strings.SonarInputs_EditTitle, _edited?.DisplayName),
    };

    /// <summary>Whether the input has an address or a file.</summary>
    public bool HasAddress => _edited is { Kind: not (SonarInputKind.Simulator or SonarInputKind.Addin) };

    /// <summary>Whether its pings have times to correct: all but the simulator's.</summary>
    public bool HasClock => _edited is { Kind: not SonarInputKind.Simulator };

    /// <summary>Whether it's a service at an address.</summary>
    public bool IsRemote => _edited is { Kind: SonarInputKind.Remote };

    /// <summary>The options of an add-in, or of an endpoint that has been tested.</summary>
    public ObservableCollection<LiveFeedOptionViewModel> Options { get; } = [];

    /// <summary>Whether there are <see cref="Options"/>.</summary>
    public bool HasOptions => Options.Count > 0;

    /// <summary>What the address answered, or <see langword="null"/>.</summary>
    public string? TestResult
    {
        get => _testResult;
        private set
        {
            if (SetProperty(ref _testResult, value))
                OnPropertyChanged(nameof(HasTestResult));
        }
    }

    /// <summary>Whether there's a <see cref="TestResult"/>.</summary>
    public bool HasTestResult => _testResult is not null;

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
        SonarInputKind.Remote => Strings.SonarInputs_Hint_Remote,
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
            if (!SetProperty(ref _address, value ?? string.Empty))
                return;
            Error = null;

            // The options are those of the address that was tested.
            if (IsRemote)
                ShowOptions([]);
            _test?.Cancel();
            TestResult = null;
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
        _addins.Changed -= OnStateChanged;
        _test?.Cancel();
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
        ShowOptions(_addins.Options(input));
        ForgetTest();
        OnPropertyChanged(string.Empty);
    }

    private void ForgetTest()
    {
        _test?.Cancel();
        _test = null;
        _testResult = null;
    }

    private void ShowOptions(IReadOnlyList<(SourceOptionField Field, string? Default)> options)
    {
        _fields = [.. options.Select(static o => o.Field)];
        Options.Clear();
        var saved = SavedOptions();
        foreach (var (field, standard) in options)
        {
            var value = saved?.GetValueOrDefault(field.Name);
            var isSecret = field.Kind == SourceOptionKind.Secret;
            Options.Add(new LiveFeedOptionViewModel(
                field, isSecret ? string.Empty : value ?? standard ?? string.Empty, isSecret && !string.IsNullOrEmpty(value), SonarAddins.IsFromEnvironment(field))
            {
                AutomationId = "SonarInputs.Editor.Option." + field.Name,
            });
        }

        OnPropertyChanged(nameof(HasOptions));
    }

    // What was saved for one endpoint, its keys above all, is never sent to another.
    private IReadOnlyDictionary<string, string>? SavedOptions() =>
        _edited is not { } input || (input.Kind == SonarInputKind.Remote && SonarInput.RemoteAddress(_address) != SonarInput.RemoteAddress(input.Address))
            ? null
            : input.Options;

    private IReadOnlyDictionary<string, string>? EnteredOptions()
    {
        var saved = SavedOptions();

        // An endpoint that wasn't tested hasn't said what its options are.
        if (_fields.Count == 0)
            return saved;
        var entered = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var option in Options)
        {
            var text = !string.IsNullOrWhiteSpace(option.Text) ? option.Text.Trim() : option.IsSecret ? saved?.GetValueOrDefault(option.Field.Name) : null;
            if (text is { Length: > 0 })
                entered[option.Field.Name] = text;
        }

        // The same object when nothing changed, so that the sonar isn't opened again.
        return saved is not null && saved.Count == entered.Count && entered.All(e => saved.GetValueOrDefault(e.Key) == e.Value) ? saved
            : entered.Count == 0 ? null : entered;
    }

    private async Task TestAsync()
    {
        if (_edited is not { Kind: SonarInputKind.Remote } input)
            return;
        if (SonarInput.RemoteAddress(EditorAddress) is not { } address)
        {
            Error = Strings.SonarInputs_Error_Remote;
            return;
        }

        Error = null;
        _test?.Cancel();
        using var test = _test = new CancellationTokenSource();
        TestResult = Strings.AisInputDialog_Testing;
        try
        {
            var answer = await SonarEndpointProbe.TryAsync(address, cancellationToken: test.Token);
            if (test.IsCancellationRequested)
                return;
            if (answer is not { Manifest: { } manifest, Capabilities: { } sonar })
            {
                TestResult = null;
                Error = answer.Error;
                return;
            }

            TestResult = string.Format(
                CultureInfo.CurrentCulture, sonar.IsSimulated ? Strings.SonarInputs_Tested_SimulatedFormat : Strings.AisInputDialog_TestedFormat, manifest.DisplayName);
            ShowOptions([.. manifest.Options.Select(static o => (AddinOptionSchemaMapper.ToSourceOptionField(o), (string?)null))]);
            if (_isNew && string.IsNullOrWhiteSpace(EditorName))
                EditorName = manifest.DisplayName;
        }
        catch (OperationCanceledException)
        {
            // The address was changed, or the editor closed.
        }
        finally
        {
            if (ReferenceEquals(_test, test))
                _test = null;
        }
    }

    private void FindAddins()
    {
        var isFound = _addins.FindNew();
        Notice = isFound ? null : string.Format(CultureInfo.CurrentCulture, Strings.SonarInputs_NoNewAddinsFormat, _addins.Directory);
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

        if (Options.FirstOrDefault(static o => !o.IsValid) is { } wrong)
        {
            Error = string.Format(
                CultureInfo.CurrentCulture,
                wrong.Field.Required && string.IsNullOrWhiteSpace(wrong.Text) ? Strings.AisInput_OptionMissingFormat : Strings.LiveFeed_InvalidFormat,
                wrong.Field.Label);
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

                // Another address hasn't said yet.
                IsSimulated = address == now?.Address && now.IsSimulated,
                Options = EnteredOptions(),
            };
            try
            {
                if (saved.Options is not null && saved.Options != now?.Options)
                    saved = _addins.StoreSecrets(saved, _fields);
            }
            catch (SecretStoreException ex)
            {
                Error = ex.Message;
                return;
            }

            if (now is not null)
                _addins.DeleteSecrets(now, saved);
            _state.Update(c => c.WithInput(saved));
        }

        Close();
    }

    private void Close()
    {
        _edited = null;
        _error = null;
        ForgetTest();
        ShowOptions([]);
        OnPropertyChanged(string.Empty);
    }

    private void Remove(string id)
    {
        if (_edited?.Id == id)
            Close();
        var removed = _state.Current.Inputs.FirstOrDefault(i => i.Id == id);
        _state.Update(c => c.WithoutInput(id));
        if (removed is not null)
            _addins.DeleteSecrets(removed, null);
    }

    private void Review(string id)
    {
        if (_state.Current.Inputs.FirstOrDefault(i => i.Id == id) is { } input && _addins.Find(input) is { } addin)
            _review.ShowReview(addin);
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

        OnPropertyChanged(nameof(InputSetBanner));
        OnPropertyChanged(nameof(HasInputSetBanner));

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
                    Remove,
                    Review));
            }

            // The sonar hasn't looked since the switch was changed.
            var status = _state.IsHeld(input) ? new SonarInputStatus(input, SonarInputState.Held) : statuses.FirstOrDefault(s => s.Input.Id == input.Id && s.Input.IsOn == input.IsOn)
                ?? new SonarInputStatus(input, !input.IsOn ? SonarInputState.Off : configuration.IsOn ? SonarInputState.Connecting : SonarInputState.Ready);
            var isThere = _addins.Find(input) is not null;
            var problem = _addins.Problem(input);
            Items[i].Show(
                input,
                status with { Error = problem ?? status.Error },
                canReview: isThere && problem is not null,
                canRemove: input.Kind != SonarInputKind.Simulator && !isThere);
        }
    }
}

/// <summary>One sonar in the list.</summary>
internal sealed class SonarInputRow : ViewModelBase
{
    private readonly Action<string, bool> _switch;
    private SonarInput _input;
    private SonarInputStatus _status;
    private bool _canReview;
    private bool _canRemove;

    /// <summary>Creates a row.</summary>
    /// <param name="input">The sonar.</param>
    /// <param name="switchInput">Switches it on or off.</param>
    /// <param name="edit">Opens it in the editor.</param>
    /// <param name="remove">Removes it.</param>
    /// <param name="review">Asks whether its add-in may run.</param>
    public SonarInputRow(SonarInput input, Action<string, bool> switchInput, Action<string> edit, Action<string> remove, Action<string> review)
    {
        ArgumentNullException.ThrowIfNull(input);
        _input = input;
        _status = new SonarInputStatus(input, SonarInputState.Off);
        _switch = switchInput;
        EditCommand = new RelayCommand(() => edit(Id));
        RemoveCommand = new RelayCommand(() => remove(Id));
        ReviewCommand = new RelayCommand(() => review(Id));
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

    /// <summary>Whether an add-in or endpoint makes its pings up.</summary>
    public bool IsSimulated => _input.IsSimulated;

    /// <summary>Why it failed, or can't be used.</summary>
    public string? ErrorText => _status.Error;

    /// <summary>Whether it failed.</summary>
    public bool HasError => _status.Error is not null;

    /// <summary>Whether it can be removed: not the simulator, nor an add-in that's in the add-ins folder.</summary>
    public bool CanRemove => _canRemove;

    /// <summary>Whether the user has yet to allow its add-in.</summary>
    public bool CanReview => _canReview;

    /// <summary>The Review button for a screen reader.</summary>
    public string ReviewName => string.Format(CultureInfo.CurrentCulture, Strings.SonarInputs_ReviewName, Name);

    /// <summary>Asks whether its add-in may run.</summary>
    public ICommand ReviewCommand { get; }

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
    /// <param name="canReview">Whether the user has yet to allow its add-in.</param>
    /// <param name="canRemove">Whether it can be removed.</param>
    public void Show(SonarInput input, SonarInputStatus status, bool canReview, bool canRemove)
    {
        if (input == _input && canReview == _canReview && canRemove == _canRemove && status.State == _status.State && status.Error == _status.Error)
            return;
        _input = input;
        _status = status;
        _canReview = canReview;
        _canRemove = canRemove;
        OnPropertyChanged(string.Empty);
    }
}
