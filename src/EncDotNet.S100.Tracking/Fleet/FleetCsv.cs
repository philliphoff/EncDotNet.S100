using System.Globalization;
using System.Text;
using EncDotNet.S100.Quantities;

namespace EncDotNet.S100.Tracking.Fleet;

/// <summary>
/// RFC-4180 CSV serializer and deserializer for <see cref="FleetDefinition"/>
/// vessel tables.
/// </summary>
public static class FleetCsv
{
    private const string HeaderLine =
        "imo,mmsi,name,callSign,lengthM,beamM,draftM,squatM,requiredUkcM,airDraftM,requiredAirGapM,maxWindKn,maxWaveM,notes";

    /// <summary>Serializes the vessels of <paramref name="fleet"/> to an RFC-4180 CSV document.</summary>
    /// <param name="fleet">The fleet definition to export.</param>
    /// <returns>The CSV text with a header row and one row per vessel.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="fleet"/> is <see langword="null"/>.</exception>
    public static string Serialize(FleetDefinition fleet)
    {
        ArgumentNullException.ThrowIfNull(fleet);

        var sb = new StringBuilder();
        sb.Append(HeaderLine);
        sb.Append('\n');

        foreach (var vessel in fleet.Vessels)
        {
            AppendField(sb, vessel.Imo?.ToString());
            sb.Append(',');
            AppendField(sb, vessel.BoundMmsi?.ToString(CultureInfo.InvariantCulture));
            sb.Append(',');
            AppendField(sb, vessel.Name);
            sb.Append(',');
            AppendField(sb, vessel.CallSign);
            sb.Append(',');
            AppendField(sb, FormatDouble(vessel.Length?.TotalMetres));
            sb.Append(',');
            AppendField(sb, FormatDouble(vessel.Beam?.TotalMetres));
            sb.Append(',');
            AppendField(sb, FormatDouble(vessel.Draft?.TotalMetres));
            sb.Append(',');
            AppendField(sb, FormatDouble(vessel.Squat?.TotalMetres));
            sb.Append(',');
            AppendField(sb, FormatDouble(vessel.RequiredUkc?.TotalMetres));
            sb.Append(',');
            AppendField(sb, FormatDouble(vessel.AirDraft?.TotalMetres));
            sb.Append(',');
            AppendField(sb, FormatDouble(vessel.RequiredAirGap?.TotalMetres));
            sb.Append(',');
            AppendField(sb, FormatDouble(vessel.MaxWindSpeed?.TotalKnots));
            sb.Append(',');
            AppendField(sb, FormatDouble(vessel.MaxWaveHeight?.TotalMetres));
            sb.Append(',');
            AppendField(sb, vessel.Notes);
            sb.Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>
    /// Deserializes an RFC-4180 CSV vessel table into a <see cref="FleetDefinition"/>.
    /// </summary>
    /// <remarks>
    /// Column headers are matched case-insensitively in any order. At least one of
    /// <c>imo</c> or <c>mmsi</c> must appear in the header; all other columns are
    /// optional and omitted columns produce <see langword="null"/> properties.
    /// </remarks>
    /// <param name="csv">The CSV text to parse.</param>
    /// <param name="fleetId">The identifier to assign to the resulting fleet.</param>
    /// <param name="fleetName">The display name to assign to the resulting fleet.</param>
    /// <returns>The parsed <see cref="FleetDefinition"/>.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="csv"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="fleetId"/> or <paramref name="fleetName"/> is null, empty, or whitespace.
    /// </exception>
    /// <exception cref="FormatException">
    /// Thrown when the CSV syntax, header, vessel identity, or numeric measurements are invalid.
    /// </exception>
    public static FleetDefinition Deserialize(string csv, string fleetId, string fleetName)
    {
        ArgumentNullException.ThrowIfNull(csv);
        ArgumentException.ThrowIfNullOrWhiteSpace(fleetId);
        ArgumentException.ThrowIfNullOrWhiteSpace(fleetName);

        var rows = ParseRecords(csv);
        if (rows.Count == 0)
        {
            throw new FormatException("CSV content is empty and missing a header row.");
        }

        var headerRow = rows[0].Fields;
        var columns = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < headerRow.Count; i++)
        {
            var header = headerRow[i].Trim();
            if (header.Length == 0)
            {
                continue;
            }

            if (!columns.TryAdd(header, i))
            {
                throw new FormatException($"Duplicate CSV column header '{header}'.");
            }
        }

        var imoIdx = GetColumnIndex(columns, "imo");
        var mmsiIdx = GetColumnIndex(columns, "mmsi");
        if (imoIdx < 0 && mmsiIdx < 0)
        {
            throw new FormatException("CSV header must contain at least one identity column ('imo' or 'mmsi').");
        }

        var nameIdx = GetColumnIndex(columns, "name");
        var callSignIdx = GetColumnIndex(columns, "callSign");
        var lengthIdx = GetColumnIndex(columns, "lengthM");
        var beamIdx = GetColumnIndex(columns, "beamM");
        var draftIdx = GetColumnIndex(columns, "draftM");
        var squatIdx = GetColumnIndex(columns, "squatM");
        var ukcIdx = GetColumnIndex(columns, "requiredUkcM");
        var airDraftIdx = GetColumnIndex(columns, "airDraftM");
        var airGapIdx = GetColumnIndex(columns, "requiredAirGapM");
        var maxWindIdx = GetColumnIndex(columns, "maxWindKn");
        var maxWaveIdx = GetColumnIndex(columns, "maxWaveM");
        var notesIdx = GetColumnIndex(columns, "notes");

        var vessels = new List<VesselProfile>(Math.Max(0, rows.Count - 1));
        for (var i = 1; i < rows.Count; i++)
        {
            var record = rows[i];
            var fields = record.Fields;
            var lineNumber = record.LineNumber;

            ImoNumber? imo = null;
            var rawImo = GetCell(fields, imoIdx);
            if (!string.IsNullOrWhiteSpace(rawImo))
            {
                if (!ImoNumber.TryParse(rawImo, out var parsedImo))
                {
                    throw new FormatException($"Line {lineNumber}: invalid IMO number '{rawImo}'.");
                }

                imo = parsedImo;
            }

            uint? mmsi = null;
            var rawMmsi = GetCell(fields, mmsiIdx);
            if (!string.IsNullOrWhiteSpace(rawMmsi))
            {
                if (!uint.TryParse(rawMmsi.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsedMmsi)
                    || parsedMmsi == 0)
                {
                    throw new FormatException($"Line {lineNumber}: invalid MMSI '{rawMmsi}'.");
                }

                mmsi = parsedMmsi;
            }

            if (imo is null && mmsi is null)
            {
                throw new FormatException(
                    $"Line {lineNumber}: vessel row must provide either an IMO number or an MMSI.");
            }

            var rawName = GetCell(fields, nameIdx);
            var rawCallSign = GetCell(fields, callSignIdx);
            var rawNotes = GetCell(fields, notesIdx);

            vessels.Add(new VesselProfile
            {
                Key = VesselKey.FromIdentity(imo, mmsi),
                Imo = imo,
                BoundMmsi = mmsi,
                Name = string.IsNullOrWhiteSpace(rawName) ? null : rawName.Trim(),
                CallSign = string.IsNullOrWhiteSpace(rawCallSign) ? null : rawCallSign.Trim(),
                Length = ParseOptionalLength(GetCell(fields, lengthIdx), "lengthM", lineNumber),
                Beam = ParseOptionalLength(GetCell(fields, beamIdx), "beamM", lineNumber),
                Draft = ParseOptionalDepth(GetCell(fields, draftIdx), "draftM", lineNumber),
                Squat = ParseOptionalDepth(GetCell(fields, squatIdx), "squatM", lineNumber),
                RequiredUkc = ParseOptionalDepth(GetCell(fields, ukcIdx), "requiredUkcM", lineNumber),
                AirDraft = ParseOptionalLength(GetCell(fields, airDraftIdx), "airDraftM", lineNumber),
                RequiredAirGap = ParseOptionalLength(GetCell(fields, airGapIdx), "requiredAirGapM", lineNumber),
                MaxWindSpeed = ParseOptionalSpeedKnots(GetCell(fields, maxWindIdx), "maxWindKn", lineNumber),
                MaxWaveHeight = ParseOptionalLength(GetCell(fields, maxWaveIdx), "maxWaveM", lineNumber),
                Notes = string.IsNullOrEmpty(rawNotes) ? null : rawNotes,
            });
        }

        return new FleetDefinition
        {
            Id = fleetId,
            Name = fleetName,
            Vessels = vessels,
        };
    }

    private static int GetColumnIndex(Dictionary<string, int> columns, string name) =>
        columns.TryGetValue(name, out var idx) ? idx : -1;

    private static string? GetCell(List<string> fields, int index) =>
        index >= 0 && index < fields.Count ? fields[index] : null;

    private static Length? ParseOptionalLength(string? raw, string column, int lineNumber)
    {
        var value = ParseOptionalNonNegativeDouble(raw, column, lineNumber);
        return value is { } metres ? Length.FromMetres(metres) : null;
    }

    private static Depth? ParseOptionalDepth(string? raw, string column, int lineNumber)
    {
        var value = ParseOptionalNonNegativeDouble(raw, column, lineNumber);
        return value is { } metres ? Depth.FromMetres(metres) : null;
    }

    private static Speed? ParseOptionalSpeedKnots(string? raw, string column, int lineNumber)
    {
        var value = ParseOptionalNonNegativeDouble(raw, column, lineNumber);
        return value is { } knots ? Speed.FromKnots(knots) : null;
    }

    private static double? ParseOptionalNonNegativeDouble(string? raw, string column, int lineNumber)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        if (!double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            || !double.IsFinite(value)
            || value < 0.0)
        {
            throw new FormatException(
                $"Line {lineNumber}: invalid value '{raw}' for column '{column}'.");
        }

        return value;
    }

    private static string? FormatDouble(double? value) =>
        value is { } d ? d.ToString("G15", CultureInfo.InvariantCulture) : null;

    private static void AppendField(StringBuilder sb, string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        var needsQuoting = value.AsSpan().IndexOfAny(",\"\r\n") >= 0;
        if (!needsQuoting)
        {
            sb.Append(value);
            return;
        }

        sb.Append('"');
        foreach (var ch in value)
        {
            if (ch == '"')
            {
                sb.Append("\"\"");
            }
            else
            {
                sb.Append(ch);
            }
        }

        sb.Append('"');
    }

    private static List<CsvRecord> ParseRecords(string csv)
    {
        var records = new List<CsvRecord>();
        var index = csv.Length > 0 && csv[0] == '\uFEFF' ? 1 : 0;
        var lineNumber = 1;

        while (index < csv.Length)
        {
            // Skip blank lines between records.
            if (csv[index] == '\r')
            {
                index++;
                if (index < csv.Length && csv[index] == '\n')
                {
                    index++;
                }

                lineNumber++;
                continue;
            }

            if (csv[index] == '\n')
            {
                index++;
                lineNumber++;
                continue;
            }

            var recordStartLine = lineNumber;
            var fields = new List<string>();
            var field = new StringBuilder();

            while (true)
            {
                field.Clear();
                if (index < csv.Length && csv[index] == '"')
                {
                    index++; // consume opening quote
                    var closed = false;
                    while (index < csv.Length)
                    {
                        var ch = csv[index++];
                        if (ch == '"')
                        {
                            if (index < csv.Length && csv[index] == '"')
                            {
                                field.Append('"');
                                index++;
                            }
                            else
                            {
                                closed = true;
                                break;
                            }
                        }
                        else
                        {
                            if (ch == '\r')
                            {
                                if (index < csv.Length && csv[index] == '\n')
                                {
                                    field.Append("\r\n");
                                    index++;
                                }
                                else
                                {
                                    field.Append('\r');
                                }

                                lineNumber++;
                            }
                            else
                            {
                                if (ch == '\n')
                                {
                                    lineNumber++;
                                }

                                field.Append(ch);
                            }
                        }
                    }

                    if (!closed)
                    {
                        throw new FormatException(
                            $"Line {recordStartLine}: unterminated quoted field in CSV.");
                    }

                    // After a closing quote, only comma, newline, or EOF is valid per RFC-4180.
                    if (index < csv.Length && csv[index] is not (',' or '\r' or '\n'))
                    {
                        throw new FormatException(
                            $"Line {lineNumber}: unexpected character '{csv[index]}' after closing quote.");
                    }
                }
                else
                {
                    while (index < csv.Length && csv[index] is not (',' or '\r' or '\n'))
                    {
                        if (csv[index] == '"')
                        {
                            throw new FormatException(
                                $"Line {lineNumber}: unescaped quote character inside unquoted CSV field.");
                        }

                        field.Append(csv[index++]);
                    }
                }

                fields.Add(field.ToString());

                if (index >= csv.Length)
                {
                    break;
                }

                if (csv[index] == ',')
                {
                    index++;
                    continue;
                }

                if (csv[index] == '\r')
                {
                    index++;
                    if (index < csv.Length && csv[index] == '\n')
                    {
                        index++;
                    }

                    lineNumber++;
                    break;
                }

                if (csv[index] == '\n')
                {
                    index++;
                    lineNumber++;
                    break;
                }
            }

            if (fields.Count > 1 || !string.IsNullOrWhiteSpace(fields[0]))
            {
                records.Add(new CsvRecord(recordStartLine, fields));
            }
        }

        return records;
    }

    private readonly record struct CsvRecord(int LineNumber, List<string> Fields);
}
