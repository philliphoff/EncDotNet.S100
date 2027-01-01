using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>What the user is told an AIS input is doing.</summary>
internal enum AisInputState
{
    /// <summary>Switched off.</summary>
    Off,

    /// <summary>On, but kept disconnected while an input set replaces the user's inputs.</summary>
    Held,

    /// <summary>On and ready, but AIS targets aren't on the map.</summary>
    NotOnMap,

    /// <summary>Connecting for the first time, or starting the add-in.</summary>
    Connecting,

    /// <summary>Waiting for a view narrow enough to ask a worldwide feed about.</summary>
    WaitingForZoom,

    /// <summary>Connected, with a message in the last minute.</summary>
    Receiving,

    /// <summary>Connected, with no message in the last minute.</summary>
    Quiet,

    /// <summary>The connection failed and is tried again.</summary>
    Retrying,

    /// <summary>The add-in exited and is being started again.</summary>
    Restarting,

    /// <summary>It gave up, or couldn't be started.</summary>
    Stopped,

    /// <summary>It has no key, or its key was refused.</summary>
    KeyNeeded,

    /// <summary>Something else it can't run without isn't set.</summary>
    NeedsSettings,

    /// <summary>Its address is unencrypted and on another computer, so it's never tried.</summary>
    NeedsHttps,

    /// <summary>A newly discovered local add-in that has not been reviewed and allowed yet.</summary>
    NeedsReview,

    /// <summary>A previously allowed local add-in whose files changed on disk and must be reviewed again.</summary>
    Changed,

    /// <summary>A local add-in the user explicitly chose not to run.</summary>
    Blocked,
}

/// <summary>An AIS input at one moment: how it's set up and how it's doing.</summary>
internal sealed record AisInput
{
    /// <summary>How it's saved.</summary>
    public required AisInputSettings Settings { get; init; }

    /// <summary>Its name as the user sees it.</summary>
    public required string Name { get; init; }

    /// <summary>What it's doing.</summary>
    public required AisInputState State { get; init; }

    /// <summary>What to do about its error, in the UI language, when that's more than the error's own text says.</summary>
    public string? Advice { get; init; }

    /// <summary>Its connection and messages; the name, rank and message count are the input's own.</summary>
    public required AisProviderStatus Status { get; init; }

    /// <summary>Since when it has been connected, if it is.</summary>
    public DateTimeOffset? ConnectedSince { get; init; }

    /// <summary>What the add-in or endpoint says about itself, once it has answered this session.</summary>
    public AddinManifest? Manifest { get; init; }

    /// <summary>Static discovery, fingerprint, and trust metadata for a local add-in, if present on disk.</summary>
    public DiscoveredAddin? Addin { get; init; }

    /// <summary>The address in use: the saved one, or the environment variable's.</summary>
    public string? Address { get; init; }

    /// <summary>Whether it can be removed. An add-in comes from its folder, so it's switched off instead.</summary>
    public bool CanRemove { get; init; } = true;

    /// <summary>The input's identifier, which is also its provider's.</summary>
    public string Id => Settings.Id;

    /// <summary>Where its messages come from.</summary>
    public AisInputKind Kind => Settings.Kind;

    /// <summary>Whether it's switched on.</summary>
    public bool IsOn => Settings.IsOn;
}
