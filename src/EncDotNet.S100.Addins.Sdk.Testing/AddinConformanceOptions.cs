namespace EncDotNet.S100.Addins.Sdk.Testing;

/// <summary>How a capability's conformance suite talks to the add-in.</summary>
public sealed record AddinConformanceOptions
{
    /// <summary>The options to subscribe with, as the host would send them; empty for none.</summary>
    public IReadOnlyDictionary<string, string> Config { get; init; } = new Dictionary<string, string>();

    /// <summary>How long to wait for an answer to a call or command before a check fails.</summary>
    public TimeSpan ResponseTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long to watch a subscription for a check. The add-in must report
    /// something in this time; set <see cref="Config"/> so it reports often.
    /// </summary>
    public TimeSpan ObserveFor { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long to let a command take effect before checking that it did.
    /// What the add-in wrote before it read the command is ignored.
    /// </summary>
    public TimeSpan SettleTime { get; init; } = TimeSpan.FromSeconds(1);
}
