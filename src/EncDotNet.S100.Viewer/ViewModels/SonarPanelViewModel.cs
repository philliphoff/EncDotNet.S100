using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.Navigation;
using EncDotNet.S100.Pipelines;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Sonar;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// The Sonar panel (#2139): turns the forward-looking sonar on, sets how it's
/// drawn and fitted, and says what it found in the water ahead.
/// </summary>
internal sealed class SonarPanelViewModel : ViewModelBase, IDisposable
{
    private readonly SonarState _state;
    private readonly SonarService _sonar;
    private readonly IMarinerSettingsProvider _mariner;
    private readonly Action<GeoPosition> _centreOn;
    private readonly Action<Action> _post;
    private readonly RelayCommand _addShoal;
    private readonly RelayCommand _clearShoals;
    private readonly RelayCommand _clearSwath;
    private int _refreshPending;
    private bool _disposed;

    /// <summary>Creates the panel.</summary>
    /// <param name="state">The sonar's set-up.</param>
    /// <param name="sonar">The sonar.</param>
    /// <param name="mariner">The depth unit.</param>
    /// <param name="centreOn">Centres the active map on a place.</param>
    /// <param name="post">Runs work on the UI thread.</param>
    public SonarPanelViewModel(
        SonarState state,
        SonarService sonar,
        IMarinerSettingsProvider mariner,
        Action<GeoPosition> centreOn,
        Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(sonar);
        ArgumentNullException.ThrowIfNull(mariner);
        ArgumentNullException.ThrowIfNull(centreOn);
        ArgumentNullException.ThrowIfNull(post);
        _state = state;
        _sonar = sonar;
        _mariner = mariner;
        _centreOn = centreOn;
        _post = post;
        _addShoal = new RelayCommand(() => _sonar.AddSimulatedShoal(), () => _sonar.Current is { IsSimulated: true, Status: SonarStatus.Running });
        _clearShoals = new RelayCommand(_sonar.ClearSimulatedShoals, () => _sonar.Current.SimulatedShoals > 0);
        _clearSwath = new RelayCommand(_sonar.ClearSwath, () => IsOn);
        _state.Changed += OnStateChanged;
        _sonar.Changed += OnSonarChanged;
        Refresh();
    }

    private SonarConfiguration Configuration => _state.Current;

    /// <summary>Whether the sonar is on.</summary>
    public bool IsOn
    {
        get => Configuration.IsOn;
        set => _state.Update(c => c with { IsOn = value });
    }

    /// <summary>Whether the sonar works, or why not.</summary>
    public string StatusText => SonarText.Status(_sonar.Current);

    /// <summary>Whether what's shown is made up by the simulator.</summary>
    public bool ShowsSimulated => IsOn && IsSimulator;

    /// <summary>The swath's mode: the index of Depth, Difference and Off.</summary>
    public int SwathIndex
    {
        get => (int)Configuration.Swath;
        set
        {
            if (Enum.IsDefined((SonarSwathMode)value))
                _state.Update(c => c with { Swath = (SonarSwathMode)value });
        }
    }

    /// <summary>Whether the swath shows differences, so its colours are explained.</summary>
    public bool ShowsDifferenceKey => Configuration.Swath == SonarSwathMode.Difference;

    /// <summary>What the difference colours mean.</summary>
    public string DifferenceKey => string.Format(
        CultureInfo.CurrentCulture, Strings.Sonar_Swath_DifferenceKey, SonarText.Depth(SonarOverlayController.DifferenceThreshold, Unit));

    /// <summary>The swath's opacity, from 0.1 to 1.</summary>
    public double Opacity
    {
        get => Configuration.Opacity;
        set => _state.Update(c => c with { Opacity = Math.Clamp(Math.Round(value, 2), 0.1, 1) });
    }

    /// <summary>The swath's opacity as a percentage.</summary>
    public string OpacityText => SonarText.Percent(Opacity);

    /// <summary>Minutes until old soundings are faintest.</summary>
    public decimal? FadeMinutes
    {
        get => (decimal)Configuration.FadeMinutes;
        set => Set(value, (c, v) => c with { FadeMinutes = v });
    }

    /// <summary>The vessel's draught.</summary>
    public decimal? Draught
    {
        get => (decimal)Configuration.Draught;
        set => Set(value, (c, v) => c with { Draught = v });
    }

    /// <summary>The required under-keel clearance.</summary>
    public decimal? RequiredUkc
    {
        get => (decimal)Configuration.RequiredUkc;
        set => Set(value, (c, v) => c with { RequiredUkc = v });
    }

    /// <summary>How far the transducer is behind the bow.</summary>
    public decimal? TransducerAftOfBow
    {
        get => (decimal)Configuration.TransducerAftOfBow;
        set => Set(value, (c, v) => c with { TransducerAftOfBow = v });
    }

    /// <summary>How far the transducer is to starboard of the centreline.</summary>
    public decimal? TransducerStarboard
    {
        get => (decimal)Configuration.TransducerStarboard;
        set => Set(value, (c, v) => c with { TransducerStarboard = v });
    }

    /// <summary>How deep the transducer is below the waterline.</summary>
    public decimal? TransducerDepth
    {
        get => (decimal)Configuration.TransducerDepth;
        set => Set(value, (c, v) => c with { TransducerDepth = v });
    }

    /// <summary>What depths are measured from: the index of Waterline now and Chart datum.</summary>
    public int VerticalIndex
    {
        get => Configuration.Vertical == SonarVerticalReductionMode.ReduceToChartDatum ? 1 : 0;
        set
        {
            if (value is 0 or 1)
            {
                _state.Update(c => c with
                {
                    Vertical = value == 1 ? SonarVerticalReductionMode.ReduceToChartDatum : SonarVerticalReductionMode.InstantaneousWaterline,
                });
            }
        }
    }

    /// <summary>Where pings come from: the index of Simulator and Network.</summary>
    public int InputIndex
    {
        get => (int)Configuration.Input;
        set
        {
            if (Enum.IsDefined((SonarInput)value))
                _state.Update(c => c with { Input = (SonarInput)value });
        }
    }

    /// <summary>Whether pings come from the simulator.</summary>
    public bool IsSimulator => Configuration.Input == SonarInput.Simulator;

    /// <summary>Whether pings come from the network.</summary>
    public bool IsNetwork => Configuration.Input == SonarInput.Network;

    /// <summary>The UDP port.</summary>
    public decimal? UdpPort
    {
        get => Configuration.UdpPort;
        set => Set(value, (c, v) => c with { UdpPort = (int)v });
    }

    /// <summary>Whether the water ahead is being checked.</summary>
    public bool ShowsAhead => _sonar.Current.Report is not null;

    /// <summary>How much of the water ahead the sonar has confirmed.</summary>
    public string CoverageText { get; private set; } = string.Empty;

    /// <summary>The least clearance seen, that depths can't be compared, or that nothing was found.</summary>
    public string SummaryText { get; private set; } = string.Empty;

    /// <summary>Whether <see cref="SummaryText"/> has anything to say.</summary>
    public bool HasSummary => SummaryText.Length > 0;

    /// <summary>What was found, worst first.</summary>
    public ObservableCollection<SonarFindingRow> Findings { get; } = [];

    /// <summary>Puts a simulated shoal ahead of own ship.</summary>
    public ICommand AddShoalCommand => _addShoal;

    /// <summary>Takes the simulated shoals away.</summary>
    public ICommand ClearShoalsCommand => _clearShoals;

    /// <summary>Forgets every sounding.</summary>
    public ICommand ClearSwathCommand => _clearSwath;

    private DepthUnit Unit => _mariner.Current.DepthUnit;

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _state.Changed -= OnStateChanged;
        _sonar.Changed -= OnSonarChanged;
    }

    private void Set(decimal? value, Func<SonarConfiguration, double, SonarConfiguration> change)
    {
        // An emptied box keeps the last value.
        if (value is { } v)
            _state.Update(c => change(c, (double)v));
    }

    private void OnStateChanged(object? sender, EventArgs e) => OnPropertyChanged(string.Empty);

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
        var sonar = _sonar.Current;
        var report = sonar.Report;
        CoverageText = report is null ? string.Empty : SonarText.Coverage(report);
        SummaryText = Summary(report);

        // Rows stay as they change, so focus and a screen reader's place do too.
        var findings = report?.Findings ?? [];
        for (var i = 0; i < findings.Count; i++)
        {
            if (i == Findings.Count)
                Findings.Add(new SonarFindingRow(_centreOn));
            Findings[i].Show(findings[i], sonar.Configuration.RequiredUkc, Unit);
        }

        while (Findings.Count > findings.Count)
            Findings.RemoveAt(Findings.Count - 1);

        OnPropertyChanged(nameof(StatusText));
        OnPropertyChanged(nameof(ShowsAhead));
        OnPropertyChanged(nameof(CoverageText));
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(HasSummary));
        _addShoal.NotifyCanExecuteChanged();
        _clearShoals.NotifyCanExecuteChanged();
        _clearSwath.NotifyCanExecuteChanged();
    }

    private string Summary(LookAheadReport? report)
    {
        if (report is not { HasLiveData: true })
            return string.Empty;
        var lines = new List<string>();
        if (report.MinimumClearance is { } clearance)
        {
            lines.Add(string.Format(
                CultureInfo.CurrentCulture, Strings.Sonar_Ahead_MinimumClearance, SonarText.Depth(clearance.TotalMetres, Unit)));
        }

        if (report.ComparedPoints == 0)
            lines.Add(Strings.Sonar_Ahead_NotCompared);
        else if (report.Findings.Count == 0)
            lines.Add(Strings.Sonar_Ahead_NoFindings);
        return string.Join(Environment.NewLine, lines);
    }
}

/// <summary>One place found in the water ahead.</summary>
internal sealed class SonarFindingRow : ViewModelBase
{
    private string _title = string.Empty;
    private string _detail = string.Empty;
    private bool _isBreach;
    private GeoPosition _position;

    /// <summary>Creates a row.</summary>
    /// <param name="centreOn">Centres the active map on a place.</param>
    public SonarFindingRow(Action<GeoPosition> centreOn) => ShowCommand = new RelayCommand(() => centreOn(_position));

    /// <summary>The finding in a few words.</summary>
    public string Title
    {
        get => _title;
        private set
        {
            if (SetProperty(ref _title, value))
                OnPropertyChanged(nameof(AccessibleName));
        }
    }

    /// <summary>Where it is and what the sonar and the chart say.</summary>
    public string Detail
    {
        get => _detail;
        private set
        {
            if (SetProperty(ref _detail, value))
                OnPropertyChanged(nameof(AccessibleName));
        }
    }

    /// <summary>Whether there's too little water.</summary>
    public bool IsBreach
    {
        get => _isBreach;
        private set => SetProperty(ref _isBreach, value);
    }

    /// <summary>The row for a screen reader.</summary>
    public string AccessibleName => Title + ". " + Detail;

    /// <summary>Centres the map on it.</summary>
    public ICommand ShowCommand { get; }

    /// <summary>Shows a finding.</summary>
    /// <param name="finding">The finding.</param>
    /// <param name="requiredUkc">The required under-keel clearance in metres.</param>
    /// <param name="unit">The mariner's depth unit.</param>
    public void Show(LookAheadFinding finding, double requiredUkc, DepthUnit unit)
    {
        ArgumentNullException.ThrowIfNull(finding);
        _position = finding.Position;
        IsBreach = finding.Kind == LookAheadFindingKind.UkcBreach;
        Title = SonarText.Title(finding, unit);
        Detail = SonarText.Detail(finding, requiredUkc, unit);
    }
}
