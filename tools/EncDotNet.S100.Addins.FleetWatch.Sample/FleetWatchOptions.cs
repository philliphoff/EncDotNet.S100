using System.ComponentModel.DataAnnotations;
using EncDotNet.S100.Addins.Sdk;

/// <summary>The fleet watch sample's options. The SDK's generator writes their schema and binder.</summary>
[AddinOptions]
internal sealed partial record FleetWatchOptions
{
    /// <summary>Optional HTTP or HTTPS webhook endpoint receiving JSON alert payloads.</summary>
    [AddinOption("Webhook URL", Description = "Optional HTTP or HTTPS URL that receives JSON payloads when fleet alerts are raised or cleared.")]
    public Uri? WebhookUrl { get; init; }

    /// <summary>Whether to raise a warning when a vessel goes off track on its assigned voyage.</summary>
    [AddinOption("Alert on off-track", Description = "Raise a warning when a managed vessel drifts outside its cross-track corridor.")]
    public bool AlertOnOffTrack { get; init; } = true;

    /// <summary>Whether to raise an alert when a voyage has new or must-review passage risks.</summary>
    [AddinOption("Alert on passage risk", Description = "Raise an alert when underway passage checks find new or must-review hazards.")]
    public bool AlertOnRisk { get; init; } = true;

    /// <summary>Minimum interval between fleet state updates from the host, in milliseconds.</summary>
    [AddinOption("Watch interval (ms)", Description = "Shortest time between host fleet updates, in milliseconds.")]
    [Range(250, 60_000)]
    public int MinIntervalMs { get; init; } = 1000;
}
