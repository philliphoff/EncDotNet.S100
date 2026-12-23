namespace EncDotNet.S100.Addins.Sdk.Testing;

/// <summary>How a capability's conformance suite talks to the add-in.</summary>
public sealed record AddinConformanceOptions
{
    /// <summary>The options to subscribe with, as the host would send them; empty for none.</summary>
    public IReadOnlyDictionary<string, string> Config { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// How long to wait for an answer to a call or command, for the first report,
    /// or for a command to take effect, before a check fails. An add-in that
    /// answers sooner isn't kept waiting, so a long time suits a busy computer.
    /// </summary>
    public TimeSpan ResponseTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// How long to watch a subscription for a check; set <see cref="Config"/> so
    /// the add-in reports often. When nothing it must report has arrived by then,
    /// the check waits up to <see cref="ResponseTimeout"/> more.
    /// </summary>
    public TimeSpan ObserveFor { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// How long to let a command take effect before first checking that it did.
    /// What the add-in wrote before it read the command is ignored: while such
    /// reports still arrive, the check repeats for up to <see cref="ResponseTimeout"/>.
    /// </summary>
    public TimeSpan SettleTime { get; init; } = TimeSpan.FromSeconds(1);
}
