using EncDotNet.S100.DataModel;

namespace EncDotNet.S100.Viewer.Tools;

/// <summary>
/// The Cross section tool's line (cross-section design note D1–D3): end A, end
/// B, which of them is being placed, and the point the cursor marks. One line
/// at a time, kept until it's closed, whatever tool is on. Free of Avalonia,
/// and shared by the map tool, the tab and the MCP tools.
/// </summary>
/// <remarks>Used on the UI thread only.</remarks>
internal sealed class CrossSectionState
{
    /// <summary>Highest latitude an end can be moved to, so it stays on the chart.</summary>
    private const double MaxLatitude = 89.0;

    private (GeoPosition A, GeoPosition B)? _replaced;
    private bool _isToolActive;

    /// <summary>What the next click does.</summary>
    public enum CrossSectionPhase
    {
        /// <summary>The next click places A.</summary>
        PlacingA,

        /// <summary>B follows the pointer; the next click places it.</summary>
        PlacingB,

        /// <summary>Both ends are placed; a click starts a new line.</summary>
        Placed,
    }

    /// <summary>Raised when the line or the phase changes.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised when <see cref="Cursor"/> changes.</summary>
    public event EventHandler? CursorChanged;

    /// <summary>Raised when <see cref="IsToolActive"/> changes.</summary>
    public event EventHandler? ToolActiveChanged;

    /// <summary>Raised when B is placed, by a click or by <see cref="SetLine"/>: the tab opens (D4).</summary>
    public event EventHandler? Placed;

    /// <summary>Whether the Cross section map tool is on. The line stays when it goes off.</summary>
    public bool IsToolActive
    {
        get => _isToolActive;
        set
        {
            if (_isToolActive == value)
                return;
            _isToolActive = value;
            if (!value)
                EndPlacing();
            ToolActiveChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>What the next click does.</summary>
    public CrossSectionPhase Phase { get; private set; } = CrossSectionPhase.PlacingA;

    /// <summary>End A, on the left of the section, or <c>null</c> before it's placed.</summary>
    public GeoPosition? A { get; private set; }

    /// <summary>End B, on the right of the section; while it's being placed, the pointer's position.</summary>
    public GeoPosition? B { get; private set; }

    /// <summary>The line, or <c>null</c> until both ends are known and differ.</summary>
    public (GeoPosition A, GeoPosition B)? Line => A is { } a && B is { } b && a != b ? (a, b) : null;

    /// <summary>
    /// Whether there's a section to show: a line, or one being redrawn in the
    /// place of an earlier one (so the tab doesn't close between the clicks).
    /// </summary>
    public bool HasSection => Line is not null || _replaced is not null;

    /// <summary>The marked point's distance from A in metres, or <c>null</c> for none.</summary>
    public double? Cursor { get; private set; }

    /// <summary>The pointer moved over the map: B follows it while it's being placed.</summary>
    /// <returns><c>true</c> when the line changed.</returns>
    public bool Hover(GeoPosition? pointer)
    {
        if (Phase != CrossSectionPhase.PlacingB || pointer is not { } p || p == B)
            return false;
        B = p;
        RaiseChanged();
        return true;
    }

    /// <summary>A click: places A, then B, then starts a new line at A.</summary>
    public void Click(GeoPosition position)
    {
        switch (Phase)
        {
            case CrossSectionPhase.PlacingB when position == A:
                return; // a double click: B can't be A
            case CrossSectionPhase.PlacingB:
                B = position;
                Place();
                return;
            case CrossSectionPhase.Placed:
                _replaced = Line;
                break;
        }

        A = position;
        B = null;
        Phase = CrossSectionPhase.PlacingB;
        SetCursor(null);
        RaiseChanged();
    }

    /// <summary>Enter or a right click: places B where the pointer is.</summary>
    /// <returns><c>true</c> when it did.</returns>
    public bool Commit()
    {
        if (Phase != CrossSectionPhase.PlacingB || Line is null)
            return false;
        Place();
        return true;
    }

    /// <summary>Backspace: removes the last point. B follows the pointer again, then A goes.</summary>
    /// <returns><c>true</c> when there was a point to remove.</returns>
    public bool Backstep()
    {
        switch (Phase)
        {
            case CrossSectionPhase.Placed:
                _replaced = Line;
                Phase = CrossSectionPhase.PlacingB;
                RaiseChanged();
                return true;
            case CrossSectionPhase.PlacingB:
                Close();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Closes the section: no line, no tab (D3, D4).</summary>
    public void Close()
    {
        var had = A is not null || _replaced is not null;
        A = null;
        B = null;
        _replaced = null;
        Phase = CrossSectionPhase.PlacingA;
        SetCursor(null);
        if (had)
            RaiseChanged();
    }

    /// <summary>Sets both ends, as an agent does. Opens the tab like placing B.</summary>
    /// <exception cref="ArgumentException">The ends are the same point.</exception>
    public void SetLine(GeoPosition a, GeoPosition b)
    {
        if (a == b)
            throw new ArgumentException("The ends are the same point.", nameof(b));
        A = a;
        B = b;
        Place();
    }

    /// <summary>Moves one end of a placed line: a drag or a typed position (D2).</summary>
    /// <param name="first"><c>true</c> for A, <c>false</c> for B.</param>
    /// <param name="position">Where it goes.</param>
    /// <returns><c>false</c> when there's no placed line, or the ends would be the same point.</returns>
    public bool SetEnd(bool first, GeoPosition position)
    {
        if (Phase != CrossSectionPhase.Placed || position == (first ? B : A))
            return false;
        if (position == (first ? A : B))
            return true;
        if (first)
            A = position;
        else
            B = position;
        RaiseChanged();
        return true;
    }

    /// <summary>
    /// Moves a whole line by <paramref name="from"/> → <paramref name="to"/>:
    /// the drag of its middle (D2). The ends are the ones the drag started with.
    /// </summary>
    public void MoveLine((GeoPosition A, GeoPosition B) line, GeoPosition from, GeoPosition to)
    {
        if (Phase != CrossSectionPhase.Placed)
            return;
        var north = to.Latitude - from.Latitude;
        var east = to.Longitude - from.Longitude;
        var highest = Math.Max(line.A.Latitude, line.B.Latitude) + north;
        var lowest = Math.Min(line.A.Latitude, line.B.Latitude) + north;
        if (highest > MaxLatitude || lowest < -MaxLatitude)
            return;
        A = Shift(line.A);
        B = Shift(line.B);
        RaiseChanged();

        GeoPosition Shift(GeoPosition p) => new(p.Latitude + north, Wrap(p.Longitude + east));
    }

    /// <summary>Swap ends: mirrors the section (D2). The marked point stays where it is on the map.</summary>
    /// <param name="lengthMetres">The line's length, to keep the marked point; <c>null</c> drops it.</param>
    public void Swap(double? lengthMetres = null)
    {
        if (Phase != CrossSectionPhase.Placed)
            return;
        (A, B) = (B, A);
        SetCursor(Cursor is { } c && lengthMetres is { } length ? Math.Clamp(length - c, 0, length) : null);
        RaiseChanged();
    }

    /// <summary>Marks a point on the line at a distance from A, or none.</summary>
    public void SetCursor(double? metres)
    {
        if (metres is { } m && (!double.IsFinite(m) || m < 0 || Line is null))
            metres = null;
        if (Cursor == metres)
            return;
        Cursor = metres;
        CursorChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Place()
    {
        _replaced = null;
        Phase = CrossSectionPhase.Placed;
        RaiseChanged();
        Placed?.Invoke(this, EventArgs.Empty);
    }

    // The tool went off with B still to place: the line it was replacing
    // comes back, and an unfinished first line goes.
    private void EndPlacing()
    {
        if (Phase != CrossSectionPhase.PlacingB)
            return;
        if (_replaced is { } line)
        {
            (A, B) = line;
            _replaced = null;
            Phase = CrossSectionPhase.Placed;
            RaiseChanged();
        }
        else
        {
            Close();
        }
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);

    private static double Wrap(double longitude) => longitude switch
    {
        > 180 => longitude - 360,
        < -180 => longitude + 360,
        _ => longitude,
    };
}
