#!/usr/bin/env dotnet
// Writes elliott-bay.nmea, the synthetic AIS replay for the site's Traffic shots
// (T1–T4, see ../../shot-list.md), and checks that every sentence decodes with the
// library's own decoder.
//
//   dotnet run site/capture/ais/generate.cs
//
// Every vessel is invented: names, call signs and MMSIs (MID 200, which no
// country is allocated, ITU-R M.585) belong to no real ship. Each vessel is one
// fixed report (type 5 static and voyage data, then a type 1 position report,
// ITU-R M.1371-5), so every loop of the replay puts it back where it was and a
// shot can be taken again. The viewer replays the file in a loop at 100 ms a line
// (NmeaInput.ReplayLineInterval).
#:project ../../../src/EncDotNet.S100.DynamicSources.Ais/EncDotNet.S100.DynamicSources.Ais.csproj
#:property PublishAot=false

using System.Globalization;
using System.Text;
using EncDotNet.S100.DynamicSources.Ais;

CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

var scriptDir = AppContext.GetData("EntryPointFileDirectoryPath") as string
    ?? Path.Combine(Directory.GetCurrentDirectory(), "site", "capture", "ais");
var output = Path.Combine(scriptDir, "elliott-bay.nmea");

// Own ship for T2/T3 (set by the capture recipe, not in the log): on leg 3 of
// the F4 route, Colman Dock round West Point to Shilshole, at 10 kn along it.
var ownShip = new Vessel(0, "OWN SHIP", "", 0, 10, 0, 0, 0, 0, 0, 47.6320, -122.4198, 323.2, 10.0, AisStatus.UnderWayUsingEngine, "");

// T3's close approach: a bulk carrier turning out of the southbound lane for
// Elliott Bay, placed so it passes 0.2 NM off own ship's port side 7 minutes on
// (inside the Standard limits, 0.5 NM within 15 minutes). On this side it stays in
// deep water, clear of the shoal off West Point.
// The viewer's figure comes out a little over cpaNm; at -0.2 it fell on a rounding
// edge, and T3's labels read 0.20 and 0.21 NM in the same shot.
var crossing = Converge(ownShip, cog: 135, sog: 11, cpaNm: -0.205, tcpaMinutes: 7);

Vessel[] vessels =
[
    // Ferries on the Bainbridge and Bremerton runs (passenger, 60).
    new(200000101, "GUILLEMOT", "WDZ0101", 60, 110, 25, 13, 13, 52, 0, 47.6080, -122.3950, 285, 17.0, AisStatus.UnderWayUsingEngine, "BAINBRIDGE IS"),
    new(200000102, "MURRELET", "WDZ0102", 60, 110, 25, 13, 13, 52, 0, 47.6160, -122.4600, 100, 16.5, AisStatus.UnderWayUsingEngine, "SEATTLE"),
    new(200000103, "SURF SCOTER", "WDZ0103", 60, 100, 22, 12, 12, 50, 0, 47.5900, -122.4250, 250, 15.0, AisStatus.UnderWayUsingEngine, "BREMERTON"),
    // A harbour excursion boat off the waterfront.
    new(200000104, "HARBOR LIGHT", "WDZ0104", 60, 30, 8, 5, 5, 25, 0, 47.6050, -122.3520, 320, 6.0, AisStatus.UnderWayUsingEngine, "SEATTLE"),

    // Inbound container ship, deep draught (cargo, 70): tagged Deep draught.
    new(200000201, "NORTHWIND TRADER", "9HZA201", 70, 250, 50, 24, 24, 135, 9800201, 47.6450, -122.4620, 165, 11.0, AisStatus.UnderWayUsingEngine, "SEATTLE T5"),
    // T3's crossing bulk carrier.
    crossing with { Mmsi = 200000202, Name = "KESTREL BAY", CallSign = "9HZA202", Type = 70, ToBow = 150, ToStern = 30, ToPort = 14, ToStarboard = 14, DraughtTenths = 105, Imo = 9800202, Destination = "SEATTLE" },
    // An outbound ro-ro south of Alki.
    new(200000203, "CASCADE RORO", "9HZA203", 70, 160, 30, 15, 15, 85, 9800203, 47.5700, -122.4450, 200, 12.5, AisStatus.UnderWayUsingEngine, "ANCHORAGE"),

    // Tankers and cargo ships at anchor in Elliott Bay. The tankers carry
    // category A and B cargo (81, 82): tagged Dangerous cargo.
    new(200000301, "MERIDIAN STAR", "9HZA301", 81, 150, 33, 16, 16, 110, 9800301, 47.6070, -122.3650, 40, 0.0, AisStatus.AtAnchor, "SEATTLE"),
    new(200000302, "COASTAL PRIDE", "9HZA302", 82, 120, 25, 12, 12, 85, 9800302, 47.6130, -122.3850, 310, 0.0, AisStatus.AtAnchor, "SEATTLE"),
    new(200000303, "ORCA SOUND", "9HZA303", 70, 160, 30, 16, 16, 95, 9800303, 47.6020, -122.3800, 180, 0.0, AisStatus.AtAnchor, "SEATTLE"),
    new(200000304, "PACIFIC ALDER", "9HZA304", 70, 140, 30, 15, 15, 90, 9800304, 47.6170, -122.3700, 225, 0.0, AisStatus.AtAnchor, "SEATTLE"),

    // A tug with a barge in tow (towing, 31): tagged Tow.
    new(200000401, "GRIZZLY POINT", "WDZ0401", 31, 25, 15, 6, 6, 45, 0, 47.5800, -122.4400, 350, 6.0, AisStatus.UnderWayUsingEngine, "EVERETT"),
    // Harbour tugs (52) and a pilot boat (50).
    new(200000402, "BULLHEAD", "WDZ0402", 52, 20, 10, 6, 6, 40, 0, 47.5960, -122.3560, 290, 4.0, AisStatus.UnderWayUsingEngine, "SEATTLE"),
    new(200000403, "SCULPIN", "WDZ0403", 52, 20, 10, 6, 6, 40, 0, 47.6000, -122.3620, 120, 3.0, AisStatus.UnderWayUsingEngine, "SEATTLE"),
    new(200000404, "PILOT TWO", "WDZ0404", 50, 15, 5, 3, 3, 20, 0, 47.6250, -122.4000, 230, 12.0, AisStatus.UnderWayUsingEngine, "SEATTLE"),
    // A patrol boat (law enforcement, 55).
    new(200000405, "HARBOR PATROL 3", "WDZ0405", 55, 10, 4, 2, 2, 10, 0, 47.6080, -122.3780, 230, 8.0, AisStatus.UnderWayUsingEngine, "SEATTLE"),

    // Fishing boats off Alki (fishing, 30; engaged in fishing).
    new(200000501, "NORTHERN BELLE", "WDZ0501", 30, 18, 6, 4, 4, 30, 0, 47.5880, -122.4320, 160, 3.0, AisStatus.EngagedInFishing, "SEATTLE"),
    new(200000502, "SILVER TIDE", "WDZ0502", 30, 16, 6, 3, 3, 28, 0, 47.5950, -122.4450, 140, 2.5, AisStatus.EngagedInFishing, "SEATTLE"),
    new(200000503, "LUCKY STRIKE", "WDZ0503", 30, 20, 7, 4, 4, 32, 0, 47.6020, -122.4500, 20, 3.5, AisStatus.EngagedInFishing, "SEATTLE"),

    // Sailing (36) and pleasure craft (37) off Shilshole.
    new(200000601, "WIND DANCER", "WDZ0601", 36, 9, 3, 2, 2, 18, 0, 47.6700, -122.4300, 20, 5.5, AisStatus.UnderWaySailing, "SHILSHOLE"),
    new(200000602, "SEA SPARROW", "WDZ0602", 36, 8, 3, 2, 2, 16, 0, 47.6720, -122.4180, 340, 4.5, AisStatus.UnderWaySailing, "SHILSHOLE"),
    new(200000603, "BLUE HERON", "WDZ0603", 37, 10, 3, 2, 2, 12, 0, 47.6760, -122.4280, 330, 9.0, AisStatus.UnderWayUsingEngine, "SHILSHOLE"),
    new(200000604, "SALTY DOG", "WDZ0604", 37, 9, 3, 2, 2, 10, 0, 47.6210, -122.3780, 250, 7.0, AisStatus.UnderWayUsingEngine, "SEATTLE"),
    new(200000605, "OTTER", "WDZ0605", 36, 8, 3, 2, 2, 15, 0, 47.6400, -122.4720, 330, 5.0, AisStatus.UnderWaySailing, "PORT MADISON"),
];

var lines = new List<string>
{
    "# Synthetic AIS replay for the soundcharts.app Traffic shots (T1-T4).",
    "# Generated by generate.cs; edit that, not this file. Every vessel is invented:",
    "# MMSIs use MID 200, which no country is allocated. Not for navigation.",
    "# One fixed report per vessel, so each loop of the replay puts them back.",
    $"# Own ship for T2/T3 (not in the log): {ownShip.Lat:0.0000}, {ownShip.Lon:0.0000}, COG {ownShip.Cog:0.0}, {ownShip.Sog:0.0} kn.",
};
// One line per vessel, which the capture recipes read to find them by name.
foreach (var v in vessels)
    lines.Add($"# vessel {v.Mmsi} {v.Lat:0.0000} {v.Lon:0.0000} {v.Name}");
var sequence = 0;
foreach (var v in vessels)
{
    var (first, second) = Type5(v, sequence);
    sequence = (sequence + 1) % 10;
    lines.Add(first);
    lines.Add(second);
    lines.Add(Type1(v));
}
await File.WriteAllLinesAsync(output, lines);

// Check: every sentence decodes, and gives back what was encoded.
var decoder = new NmeaAisDecoder();
var now = DateTimeOffset.UtcNow;
var positions = new Dictionary<uint, AisPositionReport>();
var statics = new Dictionary<uint, AisStaticVoyageData>();
foreach (var line in lines.Where(l => !l.StartsWith('#')))
{
    if (!decoder.TryFeedLine(line, now, out var message)) continue;
    switch (message)
    {
        case AisPositionReport p: positions[p.Mmsi] = p; break;
        case AisStaticVoyageData s: statics[s.Mmsi] = s; break;
    }
}
var problems = 0;
foreach (var v in vessels)
{
    if (!positions.TryGetValue(v.Mmsi, out var p) || Math.Abs(p.Latitude - v.Lat) > 1e-5 || Math.Abs(p.Longitude - v.Lon) > 1e-5)
    {
        Console.Error.WriteLine($"{v.Mmsi} {v.Name}: position doesn't round-trip");
        problems++;
    }
    if (!statics.TryGetValue(v.Mmsi, out var s) || s.VesselName != v.Name || s.Destination != v.Destination)
    {
        Console.Error.WriteLine($"{v.Mmsi} {v.Name}: static data doesn't round-trip");
        problems++;
    }
}

// Close approaches to own ship, as straight-line CPA/TCPA: only T3's crossing
// ship should be inside the Standard limits.
Console.WriteLine($"{lines.Count(l => !l.StartsWith('#'))} sentences, {vessels.Length} vessels → {Path.GetRelativePath(Directory.GetCurrentDirectory(), output)}");
Console.WriteLine("Close approaches to own ship (Standard: 0.5 NM within 15 min):");
foreach (var v in vessels)
{
    var (cpa, tcpa) = Cpa(ownShip, v);
    var alert = cpa <= 0.5 && tcpa is >= 0 and <= 15;
    if (alert || (cpa < 1.0 && tcpa is >= 0 and <= 30))
        Console.WriteLine($"  {(alert ? "ALERT" : "     ")} {v.Name,-18} CPA {cpa:0.00} NM in {tcpa:0.0} min");
    if (alert && v.Mmsi != 200000202)
    {
        Console.Error.WriteLine($"{v.Name} would also alert; move it.");
        problems++;
    }
}
return problems == 0 ? 0 : 1;

// ── Encoding (ITU-R M.1371-5) ──────────────────────────────────────────

// A Class A position report (message 1): 168 bits, no fill.
static string Type1(Vessel v)
{
    var bits = new Bits(168);
    bits.UInt(6, 1);
    bits.UInt(2, 0);
    bits.UInt(30, v.Mmsi);
    bits.UInt(4, (uint)v.Status);
    bits.Int(8, v.Sog > 0.1 ? 0 : -128);                 // rate of turn: 0 under way, else not available
    bits.UInt(10, (uint)Math.Round(v.Sog * 10));
    bits.UInt(1, 1);                                       // position accuracy: high
    bits.Int(28, (int)Math.Round(v.Lon * 600000));
    bits.Int(27, (int)Math.Round(v.Lat * 600000));
    bits.UInt(12, (uint)Math.Round(v.Cog * 10) % 3600);
    bits.UInt(9, (uint)Math.Round(v.Cog) % 360);           // true heading = COG
    bits.UInt(6, 0);                                       // UTC second
    bits.UInt(2, 0);
    bits.UInt(3, 0);
    bits.UInt(1, 0);
    bits.UInt(19, 0);
    return Sentence(1, 1, null, bits.Armour(), 0);
}

// Static and voyage data (message 5): 424 bits and 2 fill bits, in two sentences.
static (string, string) Type5(Vessel v, int sequence)
{
    var bits = new Bits(426);
    bits.UInt(6, 5);
    bits.UInt(2, 0);
    bits.UInt(30, v.Mmsi);
    bits.UInt(2, 0);                                       // AIS version
    bits.UInt(30, v.Imo);
    bits.Text(42, v.CallSign);
    bits.Text(120, v.Name);
    bits.UInt(8, (uint)v.Type);
    bits.UInt(9, (uint)v.ToBow);
    bits.UInt(9, (uint)v.ToStern);
    bits.UInt(6, (uint)v.ToPort);
    bits.UInt(6, (uint)v.ToStarboard);
    bits.UInt(4, 1);                                       // EPFS: GPS
    bits.UInt(20, 0);                                      // ETA: not available
    bits.UInt(8, (uint)v.DraughtTenths);
    bits.Text(120, v.Destination);
    bits.UInt(1, 0);                                       // DTE ready
    bits.UInt(1, 0);
    var payload = bits.Armour();
    var id = sequence.ToString(CultureInfo.InvariantCulture);
    return (Sentence(2, 1, id, payload[..60], 0), Sentence(2, 2, id, payload[60..], 2));
}

static string Sentence(int count, int number, string? id, string payload, int fill)
{
    var body = $"AIVDM,{count},{number},{id},A,{payload},{fill}";
    var checksum = 0;
    foreach (var c in body) checksum ^= c;
    return $"!{body}*{checksum:X2}";
}

// ── Geometry ───────────────────────────────────────────────────────────

// Straight-line CPA (NM) and TCPA (minutes) of b from a, on a local flat plane.
static (double Cpa, double Tcpa) Cpa(Vessel a, Vessel b)
{
    var (dx, dy) = Offset(a.Lat, a.Lon, b.Lat, b.Lon);
    var (avx, avy) = Velocity(a.Cog, a.Sog);
    var (bvx, bvy) = Velocity(b.Cog, b.Sog);
    double rvx = bvx - avx, rvy = bvy - avy;
    var speed2 = rvx * rvx + rvy * rvy;
    var t = speed2 < 1e-9 ? 0 : -(dx * rvx + dy * rvy) / speed2;
    var cx = dx + rvx * t;
    var cy = dy + rvy * t;
    return (Math.Sqrt(cx * cx + cy * cy), t * 60);
}

// A vessel on course cog at sog that passes own ship cpaNm away tcpaMinutes on, on the side cpaNm's sign picks.
static Vessel Converge(Vessel own, double cog, double sog, double cpaNm, double tcpaMinutes)
{
    var hours = tcpaMinutes / 60;
    var (ovx, ovy) = Velocity(own.Cog, own.Sog);
    var (vx, vy) = Velocity(cog, sog);
    double rvx = vx - ovx, rvy = vy - ovy;
    var length = Math.Sqrt(rvx * rvx + rvy * rvy);
    // Relative position at TCPA: perpendicular to the relative velocity, cpaNm long.
    double px = -rvy / length * cpaNm, py = rvx / length * cpaNm;
    // Back along the relative track to now.
    double nx = px - rvx * hours, ny = py - rvy * hours;
    var lat = own.Lat + ny / 60;
    var lon = own.Lon + nx / (60 * Math.Cos(own.Lat * Math.PI / 180));
    return own with { Lat = Math.Round(lat, 4), Lon = Math.Round(lon, 4), Cog = cog, Sog = sog };
}

// East and north offsets in NM.
static (double X, double Y) Offset(double lat1, double lon1, double lat2, double lon2) =>
    ((lon2 - lon1) * 60 * Math.Cos((lat1 + lat2) / 2 * Math.PI / 180), (lat2 - lat1) * 60);

static (double X, double Y) Velocity(double cog, double knots) =>
    (knots * Math.Sin(cog * Math.PI / 180), knots * Math.Cos(cog * Math.PI / 180));

// ── Types ──────────────────────────────────────────────────────────────

record Vessel(
    uint Mmsi, string Name, string CallSign, int Type, int ToBow, int ToStern, int ToPort, int ToStarboard,
    int DraughtTenths, uint Imo, double Lat, double Lon, double Cog, double Sog, AisStatus Status, string Destination);

// Navigation status (ITU-R M.1371-5 Table 45), the values used here.
enum AisStatus { UnderWayUsingEngine = 0, AtAnchor = 1, EngagedInFishing = 7, UnderWaySailing = 8 }

sealed class Bits(int length)
{
    private readonly bool[] _bits = new bool[length];
    private int _at;

    public void UInt(int width, uint value)
    {
        for (var i = 0; i < width; i++)
            _bits[_at + width - 1 - i] = ((value >> i) & 1) != 0;
        _at += width;
    }

    public void Int(int width, int value) => UInt(width, (uint)value & (width == 32 ? uint.MaxValue : (1u << width) - 1));

    // Six-bit ASCII (Table 47), padded with '@'.
    public void Text(int width, string text)
    {
        for (var i = 0; i < width / 6; i++)
        {
            var c = i < text.Length ? char.ToUpperInvariant(text[i]) : '@';
            UInt(6, (uint)((c >= 64 ? c - 64 : c) & 0x3F));
        }
    }

    // Payload armouring: six bits to a character.
    public string Armour()
    {
        var text = new StringBuilder(_bits.Length / 6);
        for (var i = 0; i < _bits.Length; i += 6)
        {
            var v = 0;
            for (var b = 0; b < 6; b++) v = (v << 1) | (_bits[i + b] ? 1 : 0);
            text.Append((char)(v < 40 ? v + 48 : v + 56));
        }
        return text.ToString();
    }
}
