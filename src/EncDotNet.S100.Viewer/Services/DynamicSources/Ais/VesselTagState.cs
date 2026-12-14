using System.Globalization;
using EncDotNet.S100.Portrayals.Application;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>
/// The user's tags and notes on vessels (shore watch design note P6), kept by
/// MMSI in <see cref="ViewerSettings.VesselTags"/> across restarts. Expired
/// entries are dropped when it loads and whenever it saves.
/// </summary>
internal sealed class VesselTagState
{
    private readonly ViewerSettings _settings;
    private readonly TimeProvider _time;
    private readonly TimeZoneInfo _zone;
    private volatile VesselTagSnapshot _current;

    /// <summary>Creates the state from the saved settings.</summary>
    /// <param name="settings">SoundCharts' settings.</param>
    /// <param name="time">The clock.</param>
    /// <param name="zone">The local time zone, for the shift change; the system's by default.</param>
    public VesselTagState(ViewerSettings settings, TimeProvider? time = null, TimeZoneInfo? zone = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        _time = time ?? TimeProvider.System;
        _zone = zone ?? _time.LocalTimeZone;
        var saved = settings.VesselTags ?? new VesselTagSettings();
        _current = new VesselTagSnapshot(Pruned(saved));
    }

    /// <summary>The tags and notes now.</summary>
    public VesselTagSnapshot Current => _current;

    /// <summary>The clock the state reads.</summary>
    public TimeProvider Time => _time;

    /// <summary>Raised after <see cref="Current"/> changes, on the thread that changed it.</summary>
    public event EventHandler? Changed;

    /// <summary>The tags a vessel carries now.</summary>
    /// <param name="mmsi">The vessel.</param>
    /// <param name="facts">What AIS says about it.</param>
    public IReadOnlyList<VesselTag> TagsOf(uint? mmsi, VesselTagFacts facts) => _current.TagsOf(mmsi, facts, _time.GetUtcNow());

    /// <summary>A vessel's entry, or <see langword="null"/>.</summary>
    /// <param name="mmsi">The vessel.</param>
    public VesselTagEntry? Entry(uint mmsi) => _current.Entry(mmsi, _time.GetUtcNow());

    /// <summary>Saves a vessel's tags and note, or forgets it when they say nothing. Call it on the UI thread.</summary>
    /// <param name="mmsi">The vessel.</param>
    /// <param name="tags">The ids of the tags the user gave it.</param>
    /// <param name="automaticOff">The ids of the automatic tags the user turned off for it.</param>
    /// <param name="note">The note.</param>
    /// <param name="expiry">When it's forgotten.</param>
    public void SetVessel(uint mmsi, IEnumerable<string> tags, IEnumerable<string> automaticOff, string? note, VesselTagExpiry expiry)
    {
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(automaticOff);
        var settings = _current.Settings;
        var entry = new VesselTagEntry
        {
            Mmsi = mmsi,
            Tags = [.. tags.Distinct(StringComparer.Ordinal)],
            AutomaticOff = [.. automaticOff.Distinct(StringComparer.Ordinal)],
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            Expiry = expiry,
            ExpiresAt = settings.ExpiresAt(expiry, _time.GetUtcNow(), _zone),
        };
        var others = settings.Vessels.Where(v => v.Mmsi != mmsi);
        Update(s => s with { Vessels = entry.IsEmpty ? [.. others] : [.. others, entry] });
    }

    /// <summary>Forgets a vessel's tags and note.</summary>
    /// <param name="mmsi">The vessel.</param>
    public void ClearVessel(uint mmsi) => Update(s => s with { Vessels = [.. s.Vessels.Where(v => v.Mmsi != mmsi)] });

    /// <summary>Makes a tag of the user's own, or returns the one with that name.</summary>
    /// <param name="name">Its name.</param>
    /// <returns>The tag.</returns>
    public VesselTagDefinition AddCustomTag(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmed = name.Trim();
        if (_current.Definitions.FirstOrDefault(d => string.Equals(d.Name, trimmed, StringComparison.CurrentCultureIgnoreCase)) is { } existing)
            return existing;

        // Custom tags take the colours the built-in ones leave, in turn.
        VesselMarkColour[] colours = [VesselMarkColour.Sky, VesselMarkColour.Olive, VesselMarkColour.Blue, VesselMarkColour.Violet, VesselMarkColour.Teal, VesselMarkColour.Slate];
        var custom = _current.Settings.CustomTags;
        var tag = new CustomVesselTag
        {
            Id = "custom:" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)[..8],
            Name = trimmed,
            Colour = colours[custom.Count % colours.Length],
        };
        Update(s => s with { CustomTags = [.. s.CustomTags, tag] });
        return _current.Definition(tag.Id) ?? throw new InvalidOperationException("The new tag wasn't kept.");
    }

    /// <summary>Changes the settings and saves them. Call it on the UI thread.</summary>
    /// <param name="change">Returns the changed copy.</param>
    public void Update(Func<VesselTagSettings, VesselTagSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var next = Pruned(change(_current.Settings));
        if (next == _current.Settings)
            return;
        _current = new VesselTagSnapshot(next);
        _settings.VesselTags = next;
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

    private VesselTagSettings Pruned(VesselTagSettings settings)
    {
        var now = _time.GetUtcNow();
        return settings.Vessels.Any(v => v.HasExpired(now))
            ? settings with { Vessels = [.. settings.Vessels.Where(v => !v.HasExpired(now))] }
            : settings;
    }
}
