using System.Globalization;
using EncDotNet.S100.Tracking.Watch;

namespace EncDotNet.S100.Viewer.Services.Watch;

/// <summary>A watch area and the colour the map outlines it in.</summary>
/// <param name="Area">The area.</param>
/// <param name="Colour">Its colour.</param>
internal sealed record WatchAreaEntry(WatchArea Area, WatchAreaColour Colour);

/// <summary>What the watch holds at one moment; replaced, never changed.</summary>
internal sealed class WatchAreaSnapshot
{
    /// <summary>No areas.</summary>
    public static WatchAreaSnapshot Empty { get; } = new([], WatchSectorSelection.None, showOnMap: true, quietServicePairs: true, showSwingCircles: true);

    /// <summary>Creates a snapshot.</summary>
    /// <param name="entries">The areas, in the Areas tab's order.</param>
    /// <param name="mySectors">The ticked sectors.</param>
    /// <param name="showOnMap">Whether the map draws the areas.</param>
    /// <param name="quietServicePairs">Whether tugs, pilots and tows are quiet near other vessels.</param>
    /// <param name="showSwingCircles">Whether the map draws every anchored vessel's swing circle.</param>
    public WatchAreaSnapshot(
        IReadOnlyList<WatchAreaEntry> entries, WatchSectorSelection mySectors, bool showOnMap, bool quietServicePairs, bool showSwingCircles)
    {
        Entries = entries;
        Areas = new WatchAreaSet(entries.Select(e => e.Area));
        MySectors = mySectors;
        ShowOnMap = showOnMap;
        QuietServicePairs = quietServicePairs;
        ShowSwingCircles = showSwingCircles;
    }

    /// <summary>The areas and their colours, in the Areas tab's order.</summary>
    public IReadOnlyList<WatchAreaEntry> Entries { get; }

    /// <summary>The areas, for the <c>Tracking.Watch</c> queries.</summary>
    public WatchAreaSet Areas { get; }

    /// <summary>The sectors the operator covers (My sectors).</summary>
    public WatchSectorSelection MySectors { get; }

    /// <summary>Whether the map draws the areas.</summary>
    public bool ShowOnMap { get; }

    /// <summary>Whether a tug, pilot boat or tow close to another vessel is quiet, in every area.</summary>
    public bool QuietServicePairs { get; }

    /// <summary>Whether the map draws every anchored vessel's swing circle, not only those dragging and the selected one's.</summary>
    public bool ShowSwingCircles { get; }

    /// <summary>Whether anything is watched.</summary>
    public bool IsEmpty => Entries.Count == 0;

    /// <summary>An area's entry, or <see langword="null"/>.</summary>
    /// <param name="areaId">The area's id.</param>
    public WatchAreaEntry? Find(string areaId) => Entries.FirstOrDefault(e => e.Area.Id == areaId);

    /// <summary>The area made from a chart feature, or <see langword="null"/> when none is.</summary>
    /// <param name="featureId">The feature's id.</param>
    /// <param name="featureType">The feature type code.</param>
    /// <param name="datasetId">The dataset's id, or <see langword="null"/> to match any.</param>
    public WatchAreaEntry? FromFeature(string featureId, string featureType, string? datasetId = null) =>
        Entries.FirstOrDefault(e => e.Area.Source is { } source
            && source.FeatureId == featureId
            && source.FeatureType == featureType
            && (datasetId is null || source.DatasetId == datasetId));
}

/// <summary>
/// The user's watch areas, their sectors and My sectors (shore watch design
/// note P1), kept in <see cref="ViewerSettings.Watch"/> across restarts. It
/// holds what the user chose; the questions about the water (which area and
/// sector a position is in, whose it is) are the <c>Tracking.Watch</c> model's.
/// </summary>
internal sealed class WatchAreaState
{
    private readonly ViewerSettings _settings;
    private volatile WatchAreaSnapshot _current;

    /// <summary>Creates the state from the saved settings; areas the file can't describe are dropped.</summary>
    /// <param name="settings">SoundCharts' settings.</param>
    public WatchAreaState(ViewerSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        _current = Load(settings.Watch);
    }

    /// <summary>The areas now. Safe to read from any thread.</summary>
    public WatchAreaSnapshot Current => _current;

    /// <summary>Raised after <see cref="Current"/> changes, on the thread that changed it.</summary>
    public event EventHandler? Changed;

    /// <summary>An id for a new area, not used by another.</summary>
    public string NewAreaId() => NewId("area-", id => _current.Find(id) is null);

    /// <summary>An id for a new sector of <paramref name="area"/>.</summary>
    /// <param name="area">The area.</param>
    public static string NewSectorId(WatchArea area)
    {
        ArgumentNullException.ThrowIfNull(area);
        return NewId("sector-", id => area.FindSector(id) is null);
    }

    /// <summary>The colour a new area gets: the first no area has, else the next in turn.</summary>
    public WatchAreaColour NextColour()
    {
        var colours = Enum.GetValues<WatchAreaColour>();
        var used = _current.Entries.Select(e => e.Colour).ToHashSet();
        return colours.FirstOrDefault(c => !used.Contains(c), colours[_current.Entries.Count % colours.Length]);
    }

    /// <summary>Adds an area, or replaces the one with its id, keeping its place. Call it on the UI thread.</summary>
    /// <param name="area">The area.</param>
    /// <param name="colour">Its colour.</param>
    public void Put(WatchArea area, WatchAreaColour colour)
    {
        ArgumentNullException.ThrowIfNull(area);
        var entry = new WatchAreaEntry(area, colour);
        var entries = _current.Entries.ToList();
        var index = entries.FindIndex(e => e.Area.Id == area.Id);
        if (index >= 0)
            entries[index] = entry;
        else
            entries.Add(entry);

        // A sector that went keeps no tick.
        var ticks = _current.MySectors.Ticked.Where(k => k.AreaId != area.Id || area.FindSector(k.SectorId) is not null);
        Set(new WatchAreaSnapshot(entries, new WatchSectorSelection(ticks), _current.ShowOnMap, _current.QuietServicePairs, _current.ShowSwingCircles));
    }

    /// <summary>An id for a line drawn in <paramref name="area"/>.</summary>
    /// <param name="area">The area.</param>
    public static string NewLineId(WatchArea area)
    {
        ArgumentNullException.ThrowIfNull(area);
        return NewId("line-", id => area.ReportingLines.All(l => l.Id != id));
    }

    /// <summary>Adds a reporting line to an area, or replaces the one with its id, keeping its place. Call it on the UI thread.</summary>
    /// <param name="areaId">The area's id.</param>
    /// <param name="line">The line.</param>
    public void PutLine(string areaId, ReportingLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        if (_current.Find(areaId) is not { } entry)
            return;
        var lines = entry.Area.ReportingLines.ToList();
        var index = lines.FindIndex(l => l.Id == line.Id);
        if (index >= 0)
            lines[index] = line;
        else
            lines.Add(line);
        Put(new WatchArea(entry.Area) { ReportingLines = lines }, entry.Colour);
    }

    /// <summary>Removes a reporting line from an area. Call it on the UI thread.</summary>
    /// <param name="areaId">The area's id.</param>
    /// <param name="lineId">The line's id.</param>
    public void RemoveLine(string areaId, string lineId)
    {
        if (_current.Find(areaId) is not { } entry || entry.Area.ReportingLines.All(l => l.Id != lineId))
            return;
        Put(new WatchArea(entry.Area) { ReportingLines = [.. entry.Area.ReportingLines.Where(l => l.Id != lineId)] }, entry.Colour);
    }

    /// <summary>Stops watching an area. Call it on the UI thread.</summary>
    /// <param name="areaId">The area's id.</param>
    public void Remove(string areaId)
    {
        ArgumentNullException.ThrowIfNull(areaId);
        if (_current.Find(areaId) is null)
            return;
        Set(new WatchAreaSnapshot(
            [.. _current.Entries.Where(e => e.Area.Id != areaId)],
            new WatchSectorSelection(_current.MySectors.Ticked.Where(k => k.AreaId != areaId)),
            _current.ShowOnMap, _current.QuietServicePairs, _current.ShowSwingCircles));
    }

    /// <summary>Ticks or clears a sector in My sectors. Call it on the UI thread.</summary>
    /// <param name="key">The sector.</param>
    /// <param name="ticked">Whether the operator covers it.</param>
    public void SetMine(WatchSectorKey key, bool ticked)
    {
        if (_current.Find(key.AreaId)?.Area.FindSector(key.SectorId) is null
            || _current.MySectors.Ticked.Contains(key) == ticked)
        {
            return;
        }

        Set(new WatchAreaSnapshot(_current.Entries, _current.MySectors.With(key, ticked), _current.ShowOnMap, _current.QuietServicePairs, _current.ShowSwingCircles));
    }

    /// <summary>Turns the areas on the map on or off. Call it on the UI thread.</summary>
    /// <param name="show">Whether the map draws them.</param>
    public void SetShowOnMap(bool show)
    {
        if (_current.ShowOnMap == show)
            return;
        Set(new WatchAreaSnapshot(_current.Entries, _current.MySectors, show, _current.QuietServicePairs, _current.ShowSwingCircles));
    }

    /// <summary>Makes tugs, pilots and tows quiet near other vessels, or not. Call it on the UI thread.</summary>
    /// <param name="quiet">Whether they're quiet.</param>
    public void SetQuietServicePairs(bool quiet)
    {
        if (_current.QuietServicePairs == quiet)
            return;
        Set(new WatchAreaSnapshot(_current.Entries, _current.MySectors, _current.ShowOnMap, quiet, _current.ShowSwingCircles));
    }

    /// <summary>Draws every anchored vessel's swing circle on the map, or not. Call it on the UI thread.</summary>
    /// <param name="show">Whether they're drawn.</param>
    public void SetShowSwingCircles(bool show)
    {
        if (_current.ShowSwingCircles == show)
            return;
        Set(new WatchAreaSnapshot(_current.Entries, _current.MySectors, _current.ShowOnMap, _current.QuietServicePairs, show));
    }

    private void Set(WatchAreaSnapshot next)
    {
        _current = next;
        _settings.Watch = new WatchAreaSettings
        {
            Areas = [.. next.Entries.Select(e => WatchAreaSettingsMapping.ToSaved(e.Area, e.Colour))],
            MySectors = [.. next.MySectors.Ticked
                .OrderBy(k => k.AreaId, StringComparer.Ordinal)
                .ThenBy(k => k.SectorId, StringComparer.Ordinal)
                .Select(k => new SavedWatchSectorKey { AreaId = k.AreaId, SectorId = k.SectorId })],
            ShowOnMap = next.ShowOnMap,
            QuietServicePairs = next.QuietServicePairs,
            ShowSwingCircles = next.ShowSwingCircles,
        };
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

    private static WatchAreaSnapshot Load(WatchAreaSettings? saved)
    {
        if (saved is null)
            return WatchAreaSnapshot.Empty;

        var entries = new List<WatchAreaEntry>();
        foreach (var area in saved.Areas ?? [])
        {
            if (area is not null && WatchAreaSettingsMapping.ToArea(area) is { } watch && entries.All(e => e.Area.Id != watch.Id))
                entries.Add(new WatchAreaEntry(watch, Enum.IsDefined(area.Colour) ? area.Colour : WatchAreaColour.Indigo));
        }

        var ticks = (saved.MySectors ?? [])
            .Where(k => k is not null && entries.Any(e => e.Area.Id == k.AreaId && e.Area.FindSector(k.SectorId ?? string.Empty) is not null))
            .Select(k => new WatchSectorKey(k.AreaId, k.SectorId));
        return new WatchAreaSnapshot(entries, new WatchSectorSelection(ticks), saved.ShowOnMap, saved.QuietServicePairs, saved.ShowSwingCircles);
    }

    private static string NewId(string prefix, Func<string, bool> isFree)
    {
        for (var n = 1; ; n++)
        {
            var id = prefix + n.ToString(CultureInfo.InvariantCulture);
            if (isFree(id))
                return id;
        }
    }
}
