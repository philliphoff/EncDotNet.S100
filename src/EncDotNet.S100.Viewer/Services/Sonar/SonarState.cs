using EncDotNet.S100.DynamicSources.Sonar;

namespace EncDotNet.S100.Viewer.Services.Sonar;

/// <summary>Where the sonar's pings come from.</summary>
internal enum SonarInput
{
    /// <summary>Made up from the loaded charts at own ship's position, for demonstration and testing.</summary>
    Simulator,

    /// <summary>A sonar, or a bridge to one, sending ping messages to a UDP port.</summary>
    Network,
}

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

    /// <summary>Where pings come from.</summary>
    public SonarInput Input { get; init; }

    /// <summary>The UDP port a network sonar sends to.</summary>
    public int UdpPort { get; init; } = 10120;

    /// <summary>What the swath shows.</summary>
    public SonarSwathMode Swath { get; init; }

    /// <summary>The swath's opacity, from 0.1 to 1.</summary>
    public double Opacity { get; init; } = 0.85;

    /// <summary>The age in minutes at which old soundings are faintest; 0 for no fade.</summary>
    public double FadeMinutes { get; init; } = 10;

    /// <summary>How far the transducer is behind the bow.</summary>
    public double TransducerAftOfBow { get; init; } = 2;

    /// <summary>How far the transducer is to starboard of the centreline; negative to port.</summary>
    public double TransducerStarboard { get; init; }

    /// <summary>How deep the transducer is below the waterline.</summary>
    public double TransducerDepth { get; init; } = 2;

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
            Input = Name(saved.Input, Default.Input),
            UdpPort = saved.UdpPort is >= 1 and <= 65535 ? saved.UdpPort.Value : Default.UdpPort,
            Swath = Name(saved.Swath, Default.Swath),
            Opacity = Within(saved.Opacity, 0.1, 1, Default.Opacity),
            FadeMinutes = Within(saved.FadeMinutes, 0, 120, Default.FadeMinutes),
            TransducerAftOfBow = Within(saved.TransducerAftOfBowMetres, 0, 500, Default.TransducerAftOfBow),
            TransducerStarboard = Within(saved.TransducerStarboardMetres, -50, 50, Default.TransducerStarboard),
            TransducerDepth = Within(saved.TransducerDepthMetres, 0, 30, Default.TransducerDepth),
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
        Input = Input.ToString(),
        UdpPort = UdpPort,
        Swath = Swath.ToString(),
        Opacity = Opacity,
        FadeMinutes = FadeMinutes,
        TransducerAftOfBowMetres = TransducerAftOfBow,
        TransducerStarboardMetres = TransducerStarboard,
        TransducerDepthMetres = TransducerDepth,
        ReduceToChartDatum = Vertical == SonarVerticalReductionMode.ReduceToChartDatum,
        DraughtMetres = Draught,
        RequiredUkcMetres = RequiredUkc,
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
    private volatile SonarConfiguration _current;

    /// <summary>Creates the state from the saved settings.</summary>
    /// <param name="settings">SoundCharts' settings.</param>
    public SonarState(ViewerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        _current = SonarConfiguration.From(settings.Sonar);
    }

    /// <summary>The set-up now. Safe to read from any thread.</summary>
    public SonarConfiguration Current => _current;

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
        _current = next;
        _settings.Sonar = next.ToSaved();
        try
        {
            _settings.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The change still applies to this session.
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
