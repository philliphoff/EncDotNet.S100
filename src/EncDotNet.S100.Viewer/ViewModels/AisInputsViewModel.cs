using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Addins.Ais;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Timing;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.InputSets;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// The AIS inputs in the Library, under Live feeds › AIS targets: the list in
/// order, the selected input's details, and where to get AIS data from while
/// there are none.
/// </summary>
internal sealed class AisInputsViewModel : ViewModelBase, IDisposable
{
    private readonly AisInputService _service;
    private readonly IAisInputsShell _shell;
    private readonly Action<Action> _dispatch;
    private readonly IUrlOpener _urls;
    private readonly TimeProvider _time;
    private readonly ITimeFormatProvider? _timeFormat;
    private readonly Func<Uri, CancellationToken, Task<AisEndpointProbeResult>> _probe;
    private AisInputItemViewModel? _selected;
    private (string Text, LibraryNodeStatusKind Kind) _summary;
    private string? _notice;
    private int _syncPosted;

    /// <summary>Creates the list.</summary>
    /// <param name="service">The inputs.</param>
    /// <param name="shell">The dialogs, Logs and the map.</param>
    /// <param name="dispatch">Runs an action on the UI thread.</param>
    /// <param name="urls">Opens the help page for a problem's code.</param>
    /// <param name="timeProvider">The clock.</param>
    /// <param name="timeFormat">How times are shown.</param>
    /// <param name="probe">Tries an endpoint; <see langword="null"/> for <see cref="AisEndpointProbe"/>.</param>
    public AisInputsViewModel(
        AisInputService service,
        IAisInputsShell shell,
        Action<Action> dispatch,
        IUrlOpener urls,
        TimeProvider? timeProvider = null,
        ITimeFormatProvider? timeFormat = null,
        Func<Uri, CancellationToken, Task<AisEndpointProbeResult>>? probe = null)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(dispatch);
        ArgumentNullException.ThrowIfNull(urls);
        _service = service;
        _shell = shell;
        _dispatch = dispatch;
        _urls = urls;
        _time = timeProvider ?? TimeProvider.System;
        _timeFormat = timeFormat;
        _probe = probe ?? (static (address, cancellation) => AisEndpointProbe.TryAsync(address, cancellationToken: cancellation));

        AddReceiverCommand = new RelayCommand(() => ShowDialog(AisInputKind.Receiver, null));
        AddAisStreamCommand = new RelayCommand(() => AddSingle(AisInputKind.AisStream));
        AddOpenWatersCommand = new RelayCommand(() => AddSingle(AisInputKind.OpenWaters));
        AddRemoteCommand = new RelayCommand(() => ShowDialog(AisInputKind.Remote, null));
        AddAddinCommand = new RelayCommand(AddAddin);
        ShowFolderCommand = new RelayCommand(() => _shell.OpenFolder(_service.AddinsDirectory));
        MoveUpCommand = new RelayCommand(() => MoveSelected(-1), () => CanMoveSelected(-1));
        MoveDownCommand = new RelayCommand(() => MoveSelected(1), () => CanMoveSelected(1));
        EditCommand = new RelayCommand(
            () => ShowDialog(_selected!.Input.Kind, _selected.Input), () => _selected?.CanEdit == true);
        RemoveCommand = new RelayCommand(RemoveSelected, () => _selected?.CanRemove == true);
        RetryCommand = new RelayCommand(() => WithSelected(_service.Retry));
        ReviewCommand = new RelayCommand(ReviewSelected, () => _selected?.CanReview == true);
        SwitchOnCommand = new RelayCommand(() => WithSelected(id => _service.SetOn(id, true)));
        ShowLogsCommand = new RelayCommand(_shell.ShowLogs);
        ZoomToOwnShipCommand = new RelayCommand(_shell.ZoomToOwnShip);

        Sync();
        _service.Changed += OnServiceChanged;
    }

    /// <summary>Raised after <see cref="Summary"/> changes, on the UI thread.</summary>
    public event EventHandler? SummaryChanged;

    /// <summary>The inputs, highest first.</summary>
    public ObservableCollection<AisInputItemViewModel> Items { get; } = [];

    /// <summary>Whether there are any; without them the choice of a first one is shown.</summary>
    public bool HasItems => Items.Count > 0;

    /// <summary>What an applied input set does to these inputs, or <see langword="null"/>.</summary>
    public string? InputSetBanner => InputSetText.Banner(_service.AppliedSet, _service.AppliedSet?.Ais.Count ?? 0);

    /// <summary>Whether there's an <see cref="InputSetBanner"/>.</summary>
    public bool HasInputSetBanner => InputSetBanner is not null;

    /// <summary>The input whose details are shown.</summary>
    public AisInputItemViewModel? Selected
    {
        get => _selected;
        set
        {
            if (SetProperty(ref _selected, value))
            {
                OnPropertyChanged(nameof(HasSelected));
                OnPropertyChanged(nameof(ShowsZoomToOwnShip));
                NotifyCommands();
            }
        }
    }

    /// <summary>Whether an input is selected.</summary>
    public bool HasSelected => _selected is not null;

    /// <summary>Such as "5 of 7 on".</summary>
    public string OnCount => Format(Strings.AisInputs_OnCountFormat, Items.Count(i => i.IsOn), Items.Count);

    /// <summary>One line for all inputs, for the tree.</summary>
    public (string Text, LibraryNodeStatusKind Kind) Summary => _summary;

    /// <summary>The result of looking for add-ins when there was none, or <see langword="null"/>.</summary>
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

    /// <summary>Whether there's a <see cref="Notice"/>.</summary>
    public bool HasNotice => _notice is not null;

    /// <summary>Whether the selected input waits for a narrower view, and own ship gives one.</summary>
    public bool ShowsZoomToOwnShip => _selected?.IsWaitingForZoom == true && _shell.HasOwnShip;

    /// <summary>Adds a receiver.</summary>
    public RelayCommand AddReceiverCommand { get; }

    /// <summary>Adds aisstream.io, or edits it when it's there.</summary>
    public RelayCommand AddAisStreamCommand { get; }

    /// <summary>Adds Open Waters, or edits it when it's there.</summary>
    public RelayCommand AddOpenWatersCommand { get; }

    /// <summary>Adds a remote endpoint.</summary>
    public RelayCommand AddRemoteCommand { get; }

    /// <summary>Looks for new add-ins.</summary>
    public RelayCommand AddAddinCommand { get; }

    /// <summary>Opens the add-ins folder.</summary>
    public RelayCommand ShowFolderCommand { get; }

    /// <summary>Moves the selected input up.</summary>
    public RelayCommand MoveUpCommand { get; }

    /// <summary>Moves the selected input down.</summary>
    public RelayCommand MoveDownCommand { get; }

    /// <summary>Edits the selected input.</summary>
    public RelayCommand EditCommand { get; }

    /// <summary>Removes the selected input, after asking.</summary>
    public RelayCommand RemoveCommand { get; }

    /// <summary>Connects the selected input again at once, or starts its add-in again.</summary>
    public RelayCommand RetryCommand { get; }

    /// <summary>Opens the consent review dialog for the selected local add-in.</summary>
    public RelayCommand ReviewCommand { get; }

    /// <summary>Switches the selected input on.</summary>
    public RelayCommand SwitchOnCommand { get; }

    /// <summary>Opens Logs on what the inputs wrote.</summary>
    public RelayCommand ShowLogsCommand { get; }

    /// <summary>Brings own ship into view.</summary>
    public RelayCommand ZoomToOwnShipCommand { get; }

    /// <summary>Selects an input.</summary>
    /// <param name="id">The input's id; an unknown one, or <see langword="null"/>, leaves the selection.</param>
    public void Select(string? id)
    {
        if (Items.FirstOrDefault(i => i.Id == id) is { } item)
        {
            Selected = item;
        }
    }

    /// <summary>Puts an input at a place in the list, as dropping it does.</summary>
    /// <param name="item">The input.</param>
    /// <param name="index">Its new place, from 0 for the highest.</param>
    public void MoveTo(AisInputItemViewModel item, int index)
    {
        ArgumentNullException.ThrowIfNull(item);
        _service.Move(item.Id, index);
        Sync();
    }

    /// <summary>Brings the ages and countdowns up to date; the view calls it once a second while it's shown.</summary>
    public void Tick()
    {
        var now = _time.GetUtcNow();
        var realNow = _time.GetRealTime().GetUtcNow();
        foreach (var item in Items)
        {
            item.Update(item.Input, now, realNow, TimeFormat);
        }

        OnPropertyChanged(nameof(ShowsZoomToOwnShip));
    }

    /// <inheritdoc />
    public void Dispose() => _service.Changed -= OnServiceChanged;

    private TimeFormat TimeFormat => _timeFormat?.Current ?? TimeFormat.Utc;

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
        var now = _time.GetUtcNow();
        var realNow = _time.GetRealTime().GetUtcNow();
        var selected = _selected;
        var selectedIndex = selected is null ? -1 : Items.IndexOf(selected);
        for (var i = Items.Count - 1; i >= 0; i--)
        {
            if (!inputs.Any(input => input.Id == Items[i].Id))
            {
                Items.RemoveAt(i);
            }
        }

        for (var i = 0; i < inputs.Count; i++)
        {
            var item = Items.FirstOrDefault(x => x.Id == inputs[i].Id);
            if (item is null)
            {
                Items.Insert(i, new AisInputItemViewModel(inputs[i], now, realNow, TimeFormat, _service.SetOn, _urls, ReviewAddin));
                continue;
            }

            item.Update(inputs[i], now, realNow, TimeFormat);
            if (Items.IndexOf(item) is var at && at != i)
            {
                Items.Move(at, i);
            }
        }

        // The list lets go of a row that moves or leaves.
        Selected = selected is not null && Items.Contains(selected) ? selected
            : Items.Count == 0 ? null
            : Items[Math.Clamp(selectedIndex, 0, Items.Count - 1)];

        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(InputSetBanner));
        OnPropertyChanged(nameof(HasInputSetBanner));
        OnPropertyChanged(nameof(OnCount));
        OnPropertyChanged(nameof(ShowsZoomToOwnShip));
        NotifyCommands();

        var summary = AisInputText.Summary(inputs, _service.AppliedSet);
        if (summary != _summary)
        {
            _summary = summary;
            OnPropertyChanged(nameof(Summary));
            SummaryChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void NotifyCommands()
    {
        MoveUpCommand.NotifyCanExecuteChanged();
        MoveDownCommand.NotifyCanExecuteChanged();
        EditCommand.NotifyCanExecuteChanged();
        RemoveCommand.NotifyCanExecuteChanged();
        ReviewCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Adds an input there's only one of, or edits it when it's there.</summary>
    private void AddSingle(AisInputKind kind) =>
        ShowDialog(kind, _service.Inputs.FirstOrDefault(i => i.Kind == kind));

    private void AddAddin()
    {
        var added = _service.FindAddins();
        Sync();
        Notice = added.Count == 0 ? Format(Strings.AisInputs_NoNewAddinsFormat, _service.AddinsDirectory) : null;
        Select(added.FirstOrDefault());
    }

    private void ShowDialog(AisInputKind kind, AisInput? input)
    {
        Notice = null;
        var dialog = new AisInputDialogViewModel(_service, kind, input, _probe);
        dialog.Saved += (_, id) =>
        {
            Sync();
            Select(id);
        };
        _shell.Show(dialog);
    }

    private bool CanMoveSelected(int by) =>
        _selected is not null && Items.IndexOf(_selected) + by is var to && to >= 0 && to < Items.Count;

    private void MoveSelected(int by)
    {
        if (_selected is { } item && CanMoveSelected(by))
        {
            MoveTo(item, Items.IndexOf(item) + by);
        }
    }

    private void RemoveSelected()
    {
        if (_selected is { CanRemove: true } item)
        {
            _shell.ConfirmRemove(item.Name, () =>
            {
                _service.Remove(item.Id);
                Sync();
            });
        }
    }

    private void WithSelected(Action<string> action)
    {
        if (_selected is { } item)
        {
            action(item.Id);
            Sync();
        }
    }

    private void ReviewSelected()
    {
        if (_selected is { CanReview: true } item)
        {
            ReviewAddin(item.Input);
        }
    }

    private void ReviewAddin(AisInput input)
    {
        if (input.Addin is not { Manifest: not null } addin)
        {
            return;
        }

        _shell.ShowAddinReview(addin, decision =>
        {
            if (decision == AddinTrustDecision.Allowed)
            {
                _service.SetOn(addin.Id, true);
            }

            Sync();
        });
    }

    private static string Format(string format, params object?[] values) => string.Format(CultureInfo.CurrentCulture, format, values);
}
