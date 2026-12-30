using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Sonar;
using EncDotNet.S100.Viewer.Services.InputSets;

namespace EncDotNet.S100.Viewer.Services.Sonar;

/// <summary>What the swath on the map shows.</summary>
internal enum SonarSwathMode
{
    /// <summary>The observed depths, in the chart's depth colours.</summary>
    Depth,

    /// <summary>How the observed depths differ from the charted ones.</summary>
    Difference,

    /// <summary>No swath. The sonar still runs, and the water ahead is still checked.</summary>
    Off,
}

/// <summary>How the forward-looking sonar is set up; replaced, never changed. Lengths are in metres.</summary>
internal sealed record SonarConfiguration
{
    /// <summary>The set-up before the user changes anything: off.</summary>
    public static SonarConfiguration Default { get; } = new();

    /// <summary>Whether the sonar runs.</summary>
    public bool IsOn { get; init; }

    /// <summary>
    /// The sonars, the simulator first. At most one that's simulated or a
    /// recording is on, and then no live sonar is.
    /// </summary>
    public IReadOnlyList<SonarInput> Inputs { get; init; } = [SonarInput.Simulator];

    /// <summary>The inputs that are switched on.</summary>
    public IEnumerable<SonarInput> InputsOn => Inputs.Where(static i => i.IsOn);

    /// <summary>Whether depths are measured now, made up by the simulator or played back.</summary>
    public DynamicSourceKind SourceKind => InputsOn.FirstOrDefault()?.SourceKind ?? DynamicSourceKind.Live;

    /// <summary>
    /// Whether depths are where they were when they were recorded, instead of
    /// where own ship is. A replayed source of an input set is placed at own ship.
    /// </summary>
    public bool HasRecordedPositions => InputsOn.Any(static i => i.Kind == SonarInputKind.Recording);

    /// <summary>What the swath shows.</summary>
    public SonarSwathMode Swath { get; init; }

    /// <summary>The swath's opacity, from 0.1 to 1.</summary>
    public double Opacity { get; init; } = 0.85;

    /// <summary>The age in minutes at which old soundings are faintest; 0 for no fade.</summary>
    public double FadeMinutes { get; init; } = 10;

    /// <summary>What depths are measured from.</summary>
    public SonarVerticalReductionMode Vertical { get; init; }

    /// <summary>The vessel's draught.</summary>
    public double Draught { get; init; } = 3;

    /// <summary>The required under-keel clearance.</summary>
    public double RequiredUkc { get; init; } = 1;

    /// <summary>Reads saved settings; a value that's missing or out of range becomes the default.</summary>
    /// <param name="saved">The saved settings, or <see langword="null"/>.</param>
    /// <returns>The configuration.</returns>
    public static SonarConfiguration From(SonarSettings? saved)
    {
        if (saved is null)
            return Default;
        return new SonarConfiguration
        {
            IsOn = saved.IsOn,
            Inputs = Saved(saved),
            Swath = Name(saved.Swath, Default.Swath),
            Opacity = Within(saved.Opacity, 0.1, 1, Default.Opacity),
            FadeMinutes = Within(saved.FadeMinutes, 0, 120, Default.FadeMinutes),
            Vertical = saved.ReduceToChartDatum ? SonarVerticalReductionMode.ReduceToChartDatum : SonarVerticalReductionMode.InstantaneousWaterline,
            Draught = Within(saved.DraughtMetres, 0.1, 30, Default.Draught),
            RequiredUkc = Within(saved.RequiredUkcMetres, 0, 20, Default.RequiredUkc),
        };
    }

    /// <summary>The settings to save.</summary>
    /// <returns>The settings.</returns>
    public SonarSettings ToSaved() => new()
    {
        IsOn = IsOn,
        Inputs = [.. Inputs.Select(ToSaved)],
        Swath = Swath.ToString(),
        Opacity = Opacity,
        FadeMinutes = FadeMinutes,
        ReduceToChartDatum = Vertical == SonarVerticalReductionMode.ReduceToChartDatum,
        DraughtMetres = Draught,
        RequiredUkcMetres = RequiredUkc,
    };

    /// <summary>Switches an input on or off, and switches off what it can't be mixed with.</summary>
    /// <param name="id">The input.</param>
    /// <param name="isOn">Whether to use it.</param>
    /// <returns>The new set-up.</returns>
    public SonarConfiguration WithInputOn(string id, bool isOn)
    {
        var index = IndexOf(id);
        if (index < 0 || Inputs[index].IsOn == isOn)
            return this;
        var changed = Inputs[index] with { IsOn = isOn };
        return this with { Inputs = [.. Inputs.Select((input, i) => i == index ? changed : isOn && !CanMix(input, changed) ? input with { IsOn = false } : input)] };
    }

    /// <summary>Adds an input, or replaces the one with its id.</summary>
    /// <param name="input">The input.</param>
    /// <returns>The new set-up.</returns>
    public SonarConfiguration WithInput(SonarInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var index = IndexOf(input.Id);
        var off = input with { IsOn = false };
        var replaced = this with { Inputs = index < 0 ? [.. Inputs, off] : [.. Inputs.Select((i, at) => at == index ? off : i)] };
        return replaced.WithInputOn(input.Id, input.IsOn);
    }

    /// <summary>Removes an input. The simulator stays.</summary>
    /// <param name="id">The input.</param>
    /// <returns>The new set-up.</returns>
    public SonarConfiguration WithoutInput(string id) =>
        id == SonarInput.SimulatorId ? this : this with { Inputs = [.. Inputs.Where(i => i.Id != id)] };

    private int IndexOf(string id)
    {
        for (var i = 0; i < Inputs.Count; i++)
        {
            if (Inputs[i].Id == id)
                return i;
        }

        return -1;
    }

    // Made-up and recorded depths must never be taken for live ones.
    private static bool CanMix(SonarInput one, SonarInput other) =>
        one.SourceKind == DynamicSourceKind.Live && other.SourceKind == DynamicSourceKind.Live;

    private static IReadOnlyList<SonarInput> Saved(SonarSettings saved)
    {
        var simulator = SonarInput.Simulator;
        if (saved.Inputs is null)
        {
            // Before there was a list: one input, and one transducer position for both kinds.
            var usesNetwork = "Network".Equals(saved.Input, StringComparison.OrdinalIgnoreCase);
            simulator = Placed(simulator, saved.TransducerAftOfBowMetres, saved.TransducerStarboardMetres, saved.TransducerDepthMetres);
            var port = saved.UdpPort is >= 1 and <= 65535 ? saved.UdpPort.Value : 10120;
            return usesNetwork
                ? [simulator with { IsOn = false }, simulator with { Id = "network", Kind = SonarInputKind.PingFrames, Address = FormattableString.Invariant($"udp:{port}") }]
                : [simulator];
        }

        var read = new SonarConfiguration { Inputs = [simulator with { IsOn = false }] };
        foreach (var input in saved.Inputs)
        {
            if (input is null || string.IsNullOrWhiteSpace(input.Id) || !Enum.TryParse<SonarInputKind>(input.Kind, ignoreCase: true, out var kind)
                || !Enum.IsDefined(kind) || kind == SonarInputKind.InputSet || (kind == SonarInputKind.Simulator) != (input.Id == SonarInput.SimulatorId))
            {
                continue;
            }

            var clock = Within(input.ClockCorrectionSeconds, -SonarInput.MaximumClockCorrection, SonarInput.MaximumClockCorrection, 0);
            var next = new SonarInput
            {
                Id = input.Id,
                Kind = kind,
                Name = string.IsNullOrWhiteSpace(input.Name) ? null : input.Name,
                Address = input.Address ?? string.Empty,
                ClockCorrection = clock,
                Options = input.Options is { Count: > 0 } options ? options : null,
                IsSimulated = input.IsSimulated,
            };
            read = read.WithInput(Placed(next, input.TransducerAftOfBowMetres, input.TransducerStarboardMetres, input.TransducerDepthMetres) with { IsOn = input.IsOn });
        }

        return read.Inputs;
    }

    private static SonarInput Placed(SonarInput input, double? aft, double? starboard, double? depth) => input with
    {
        TransducerAftOfBow = Within(aft, 0, 500, input.TransducerAftOfBow),
        TransducerStarboard = Within(starboard, -50, 50, input.TransducerStarboard),
        TransducerDepth = Within(depth, 0, 30, input.TransducerDepth),
    };

    private static SonarInputSettings ToSaved(SonarInput input) => new()
    {
        Id = input.Id,
        Kind = input.Kind.ToString(),
        Name = input.Name,
        Address = input.Address.Length == 0 ? null : input.Address,
        IsOn = input.IsOn,
        Options = input.Options is { Count: > 0 } options ? new(options) : null,
        IsSimulated = input.IsSimulated,
        TransducerAftOfBowMetres = input.TransducerAftOfBow,
        TransducerStarboardMetres = input.TransducerStarboard,
        TransducerDepthMetres = input.TransducerDepth,
        ClockCorrectionSeconds = input.ClockCorrection,
    };

    private static T Name<T>(string? name, T fallback)
        where T : struct, Enum =>
        Enum.TryParse<T>(name, ignoreCase: true, out var value) && Enum.IsDefined(value) ? value : fallback;

    private static double Within(double? value, double minimum, double maximum, double fallback) =>
        value is { } v && v >= minimum && v <= maximum ? v : fallback;
}

/// <summary>The sonar's set-up, kept in <see cref="ViewerSettings.Sonar"/> across restarts.</summary>
internal sealed class SonarState
{
    private readonly ViewerSettings _settings;
    private SonarConfiguration? _beforeStartupInput;
    private readonly Lock _gate = new();
    private volatile SonarConfiguration _current;
    private volatile SonarConfiguration _inUse;
    private volatile InputSet? _set;
    private Func<SonarConfiguration, SonarConfiguration>? _setInputs;

    /// <summary>Creates the state from the saved settings.</summary>
    /// <param name="settings">SoundCharts' settings.</param>
    public SonarState(ViewerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        _inUse = _current = SonarConfiguration.From(settings.Sonar);
    }

    /// <summary>The user's set-up now. Safe to read from any thread.</summary>
    public SonarConfiguration Current => _current;

    /// <summary>
    /// <see cref="Current"/> with the inputs of an applied input set beside or
    /// in place of the user's: what the sonar runs with. Safe to read from any thread.
    /// </summary>
    public SonarConfiguration InUse => _inUse;

    /// <summary>The applied input set, or <see langword="null"/>.</summary>
    public InputSet? AppliedSet => _set;

    /// <summary>Whether a sonar is switched on but an input set keeps it off.</summary>
    /// <param name="input">One of the user's inputs.</param>
    public bool IsHeld(SonarInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input.IsOn && _set is not null && !_inUse.InputsOn.Any(i => i.Id == input.Id);
    }

    /// <summary>Raised after <see cref="InUse"/> changes, on any thread.</summary>
    public event EventHandler? InUseChanged;

    /// <summary>Raised after <see cref="Current"/> changes, on the thread that changed it.</summary>
    public event EventHandler? Changed;

    /// <summary>Changes the set-up and saves it. Call it on the UI thread.</summary>
    /// <param name="change">Makes the new set-up from the present one.</param>
    public void Update(Func<SonarConfiguration, SonarConfiguration> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var next = change(_current);
        if (next == _current)
            return;
        SetCurrent(next);
        _settings.Sonar = ToKeep(next).ToSaved();
        try
        {
            _settings.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The change still applies to this session.
        }

        RaiseChanged();
    }

    /// <summary>
    /// Uses an input set's sonars beside or in place of the user's, or only the
    /// user's again. Nothing is saved, and <see cref="Current"/> stays. A set
    /// that adds a sonar whose soundings can't be mixed with the user's keeps
    /// theirs off, as switching it on would.
    /// </summary>
    /// <param name="set">The applied set, or <see langword="null"/> for none.</param>
    /// <param name="isConnected">Whether to use the set's own sonars yet.</param>
    public void UseSet(InputSet? set, bool isConnected)
    {
        SonarInput[] sonars = set is null || !isConnected ? [] : [.. set.Sonars.Select(ToInput)];
        lock (_gate)
        {
            _set = set;
            _setInputs = set switch
            {
                null => null,
                { Replaces: true } => c => c with { Inputs = sonars },
                _ => c => sonars.Aggregate(c, static (now, sonar) => now.WithInput(sonar)),
            };
            _inUse = _setInputs?.Invoke(_current) ?? _current;
        }

        InUseChanged?.Invoke(this, EventArgs.Empty);
    }

    private static SonarInput ToInput(InputSetSonar sonar) => new()
    {
        Id = InputSet.ProviderId(sonar.Source.Metadata.Id),
        Kind = SonarInputKind.InputSet,
        Name = sonar.Source.Metadata.DisplayName,
        Source = sonar.Source,
        IsOn = true,
        TransducerAftOfBow = sonar.TransducerAftOfBow,
        TransducerStarboard = sonar.TransducerStarboard,
        TransducerDepth = sonar.TransducerDepth,
    };

    private void SetCurrent(SonarConfiguration next)
    {
        lock (_gate)
        {
            _current = next;
            _inUse = _setInputs?.Invoke(next) ?? next;
        }
    }

    private void RaiseChanged()
    {
        Changed?.Invoke(this, EventArgs.Empty);
        InUseChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Turns the sonar on with an input for this run only
    /// (<c>--sonar-input</c>). Nothing is saved, and until the next start
    /// neither are the switches of the sonar and its inputs.
    /// </summary>
    /// <param name="input">The input, switched on.</param>
    public void UseForThisRun(SonarInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        _beforeStartupInput ??= _current;

        // The simulator keeps the transducer it has.
        var next = input.Kind == SonarInputKind.Simulator ? _current.WithInputOn(input.Id, true) : _current.WithInput(input);
        SetCurrent(next with { IsOn = true });
        RaiseChanged();
    }

    private SonarConfiguration ToKeep(SonarConfiguration now)
    {
        if (_beforeStartupInput is not { } before)
            return now;
        return now with
        {
            IsOn = before.IsOn,
            Inputs =
            [
                .. now.Inputs.Where(static i => i.Id != SonarInput.StartupId)
                    .Select(i => i with { IsOn = before.Inputs.FirstOrDefault(b => b.Id == i.Id)?.IsOn ?? false }),
            ],
        };
    }
}
