using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.DynamicSources.Position;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Position;

/// <summary>Snapshot of one configured own-ship position input and its live status.</summary>
internal sealed record PositionInput
{
    public required PositionInputSettings Settings { get; init; }
    public required string Name { get; init; }
    public required PositionInputState State { get; init; }
    public required PositionProviderStatus Status { get; init; }
    public string? Advice { get; init; }
    public AddinManifest? Manifest { get; init; }
    public DiscoveredAddin? Addin { get; init; }
    public string? Address { get; init; }
    public bool CanRemove { get; init; } = true;
    public string Id => Settings.Id;
    public PositionInputKind Kind => Settings.Kind;
    public bool IsOn => Settings.IsOn;
}
