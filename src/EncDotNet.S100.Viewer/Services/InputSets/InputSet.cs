using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.DynamicSources.Position;
using EncDotNet.S100.DynamicSources.Sonar;

namespace EncDotNet.S100.Viewer.Services.InputSets;

/// <summary>What happens to the user's own inputs while an <see cref="InputSet"/> is applied.</summary>
internal enum InputSetMode
{
    /// <summary>They stay connected, and win when both report the same vessel or own ship's position.</summary>
    Add,

    /// <summary>All of them, of every kind, are disconnected and can't be connected.</summary>
    Replace,
}

/// <summary>
/// AIS, position and sonar sources that are used together for a while, such as
/// those of a recording: <see cref="InputSetService"/> applies them as a whole
/// and puts the user's inputs back. The sources belong to whoever made the set.
/// </summary>
internal sealed record InputSet
{
    /// <summary>What applies it, as the user sees it in the lists of inputs.</summary>
    public required string Name { get; init; }

    /// <summary>What happens to the user's own inputs.</summary>
    public required InputSetMode Mode { get; init; }

    /// <summary>The AIS sources, highest first.</summary>
    public IReadOnlyList<InputSetAisSource> Ais { get; init; } = [];

    /// <summary>The sources of own ship's position, highest first.</summary>
    public IReadOnlyList<InputSetPositionSource> Positions { get; init; } = [];

    /// <summary>The sonars: any number of live ones, or a single one that's simulated or a recording.</summary>
    public IReadOnlyList<InputSetSonar> Sonars { get; init; } = [];

    /// <summary>Whether the user's own inputs are disconnected.</summary>
    public bool Replaces => Mode == InputSetMode.Replace;

    /// <summary>The id a source goes by among the user's inputs, whose ids never start like this.</summary>
    /// <param name="id">The source's id in the set.</param>
    public static string ProviderId(string id) => "input-set:" + id;

    /// <summary>The rank of a source: below every input of the user's, which start at 1.</summary>
    /// <param name="index">The source's place in its list.</param>
    public static int Priority(int index) => -1 - index;
}

/// <summary>An AIS source in an <see cref="InputSet"/>.</summary>
/// <param name="Id">Its id, unique among the set's AIS sources.</param>
/// <param name="Source">The source.</param>
/// <param name="AreaUse">What it does with the area in view.</param>
internal sealed record InputSetAisSource(string Id, IAisMessageSource Source, AisAreaUse AreaUse);

/// <summary>A source of own ship's position in an <see cref="InputSet"/>.</summary>
/// <param name="Id">Its id, unique among the set's position sources.</param>
/// <param name="Source">The source.</param>
/// <param name="StandbyMode">Whether it runs while a higher one is used.</param>
internal sealed record InputSetPositionSource(string Id, IPositionSource Source, PositionStandbyMode StandbyMode);

/// <summary>
/// A sonar in an <see cref="InputSet"/>. Its pings are placed with own ship's
/// position. It goes by the id in its <see cref="SonarSourceMetadata"/>.
/// </summary>
/// <param name="Source">The source.</param>
internal sealed record InputSetSonar(ISonarSource Source)
{
    /// <summary>How far the transducer is behind the bow, in metres.</summary>
    public double TransducerAftOfBow { get; init; }

    /// <summary>How far the transducer is to starboard of the centreline, in metres; negative to port.</summary>
    public double TransducerStarboard { get; init; }

    /// <summary>How deep the transducer is below the waterline, in metres.</summary>
    public double TransducerDepth { get; init; }
}
