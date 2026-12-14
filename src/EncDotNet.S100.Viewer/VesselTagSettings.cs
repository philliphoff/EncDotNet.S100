using System.Text.Json.Serialization;
using EncDotNet.S100.Portrayals.Application;

namespace EncDotNet.S100.Viewer;

/// <summary>When a vessel's tags and note are forgotten (shore watch design note P6).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<VesselTagExpiry>))]
internal enum VesselTagExpiry
{
    /// <summary>At the next shift change (<see cref="VesselTagSettings.ShiftChangeHour"/>).</summary>
    EndOfShift,

    /// <summary>Twelve hours after they were saved.</summary>
    TwelveHours,

    /// <summary>Kept until the user clears them.</summary>
    Never,
}

/// <summary>A tag the user made.</summary>
internal sealed record CustomVesselTag
{
    /// <summary>The tag's id, <c>custom:…</c>; stays when the name changes.</summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>The name the user gave it, also its chip and map label.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Its colour.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter<VesselMarkColour>))]
    public VesselMarkColour Colour { get; set; } = VesselMarkColour.Sky;
}

/// <summary>One vessel's tags and note, kept by MMSI.</summary>
internal sealed record VesselTagEntry
{
    /// <summary>The vessel's MMSI.</summary>
    public uint Mmsi { get; set; }

    /// <summary>The ids of the tags the user gave it.</summary>
    public IReadOnlyList<string> Tags { get; set; } = [];

    /// <summary>The ids of the automatic tags the user turned off for it.</summary>
    public IReadOnlyList<string> AutomaticOff { get; set; } = [];

    /// <summary>The user's note, if any.</summary>
    public string? Note { get; set; }

    /// <summary>When the entry is forgotten.</summary>
    public VesselTagExpiry Expiry { get; set; } = VesselTagExpiry.EndOfShift;

    /// <summary>The time <see cref="Expiry"/> gave when the entry was saved; <see langword="null"/> for never.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }

    /// <summary>Whether the entry says nothing, so it needn't be kept.</summary>
    [JsonIgnore]
    public bool IsEmpty => Tags.Count == 0 && AutomaticOff.Count == 0 && string.IsNullOrWhiteSpace(Note);

    /// <summary>Whether the entry has expired at <paramref name="now"/>.</summary>
    /// <param name="now">The time.</param>
    public bool HasExpired(DateTimeOffset now) => ExpiresAt is { } at && at <= now;
}

/// <summary>
/// Tags and notes on vessels and which tags are automatic (shore watch design
/// note P6, <c>docs/design/vts-watch-ux.md</c>). Persisted under
/// <see cref="ViewerSettings.VesselTags"/>; read and change it through
/// <see cref="Services.DynamicSources.Ais.VesselTagState"/>.
/// </summary>
/// <remarks>The properties have setters, not <c>init</c>: source-generated JSON would otherwise drop their defaults.</remarks>
internal sealed record VesselTagSettings
{
    /// <summary>The shallowest deep-draught setting, in metres.</summary>
    public const double MinDeepDraughtMetres = 1;

    /// <summary>The deepest deep-draught setting, in metres.</summary>
    public const double MaxDeepDraughtMetres = 30;

    /// <summary>Whether a ship type with a hazard category tags the vessel Dangerous cargo.</summary>
    public bool AutomaticDangerousCargo { get; set; } = true;

    /// <summary>Whether a draught of at least <see cref="DeepDraughtMetres"/> tags the vessel Deep draught.</summary>
    public bool AutomaticDeepDraught { get; set; } = true;

    /// <summary>Whether a towing ship type or navigation status tags the vessel Tow.</summary>
    public bool AutomaticTow { get; set; } = true;

    /// <summary>The draught from which a vessel is deep, in metres.</summary>
    public double DeepDraughtMetres { get; set; } = 12;

    /// <summary>The local hour a shift changes, 0–23; shifts are twelve hours, so this and twelve hours later.</summary>
    public int ShiftChangeHour { get; set; } = 6;

    /// <summary>The tags the user made.</summary>
    public IReadOnlyList<CustomVesselTag> CustomTags { get; set; } = [];

    /// <summary>The vessels with tags, automatic tags turned off, or a note.</summary>
    public IReadOnlyList<VesselTagEntry> Vessels { get; set; } = [];

    /// <summary><see cref="DeepDraughtMetres"/> within its limits; a hand-edited file can hold anything.</summary>
    [JsonIgnore]
    public double DeepDraught => double.IsFinite(DeepDraughtMetres)
        ? Math.Clamp(DeepDraughtMetres, MinDeepDraughtMetres, MaxDeepDraughtMetres)
        : 12;

    /// <summary>When an entry saved at <paramref name="now"/> with <paramref name="expiry"/> is forgotten.</summary>
    /// <param name="expiry">The choice.</param>
    /// <param name="now">The time it's saved.</param>
    /// <param name="zone">The local time zone, for the shift change.</param>
    public DateTimeOffset? ExpiresAt(VesselTagExpiry expiry, DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        switch (expiry)
        {
            case VesselTagExpiry.TwelveHours:
                return now.AddHours(12);
            case VesselTagExpiry.Never:
                return null;
        }

        var local = TimeZoneInfo.ConvertTime(now, zone);
        var hour = Math.Clamp(ShiftChangeHour, 0, 23) % 12;
        var change = new DateTimeOffset(local.Date.AddHours(hour), local.Offset);
        while (change <= local)
            change = change.AddHours(12);
        return change.ToUniversalTime();
    }
}
