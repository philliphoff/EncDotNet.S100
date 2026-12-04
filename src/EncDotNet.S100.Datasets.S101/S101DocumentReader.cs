using EncDotNet.Iso8211;
using S100Diag = EncDotNet.S100.Datasets.S101.Diagnostics;

namespace EncDotNet.S100.Datasets.S101;

/// <summary>
/// Reads an S-101 ISO 8211 encoded file into an <see cref="S101Document"/>.
/// </summary>
internal static class S101DocumentReader
{
    public static S101Document ReadFromFile(string path)
    {
        using var __activity = S100Diag.Telemetry.ActivitySource.StartActivity("s100.dataset.open");
        __activity?.SetTag("s100.product", "S-101");
        return Parse(File.ReadAllBytes(path));
    }

    public static S101Document ReadFromStream(Stream stream)
    {
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return Parse(buffer.TryGetBuffer(out var written) ? written.AsMemory() : buffer.ToArray());
    }

    // Reads the records one at a time rather than building the whole ISO 8211 document first:
    // each record's fields are decoded into the S-101 model and the record is then let go.
    private static S101Document Parse(ReadOnlyMemory<byte> data)
    {
        Iso8211DataDescriptiveRecord? ddr = null;

        S101DatasetIdentification? dsid = null;
        S101DatasetStructureInfo? dssi = null;
        var featureTypeCatalogue = new Dictionary<ushort, string>();
        var attributeTypeCatalogue = new Dictionary<ushort, string>();
        var informationTypeCatalogue = new Dictionary<ushort, string>();
        var informationAssociationCatalogue = new Dictionary<ushort, string>();
        var featureAssociationCatalogue = new Dictionary<ushort, string>();
        var roleCatalogue = new Dictionary<ushort, string>();
        var points = new Dictionary<uint, S101PointRecord>();
        var multiPoints = new Dictionary<uint, S101MultiPointRecord>();
        var curveSegments = new Dictionary<uint, S101CurveSegmentRecord>();
        var compositeCurves = new Dictionary<uint, S101CompositeCurveRecord>();
        var surfaces = new Dictionary<uint, S101SurfaceRecord>();
        var features = new List<S101FeatureRecord>();
        var informationTypes = new Dictionary<uint, S101InformationRecord>();
        IReadOnlyList<S101CoordinateReferenceSystem> crs = [];
        var recordCount = 0;
        long bytesRead = 0;

        foreach (var record in Iso8211DocumentReader.EnumerateRecords(data))
        {
            recordCount++;
            bytesRead += record.Leader.RecordLength;

            if (ddr is null)
            {
                ddr = record.IsDataDescriptiveRecord
                    ? Iso8211DataDescriptiveRecordReader.Read(record)
                    : throw NoDataDescriptiveRecord();
                continue;
            }

            if (record.IsDataDescriptiveRecord)
                continue;

            var firstTag = record.Fields.Count > 0 ? record.Fields[0].Tag : "";

            switch (firstTag)
            {
                case "DSID":
                    dsid = ParseDsid(record, ddr);
                    break;

                case "DSSI" when dsid is null:
                    // DSSI is on the same record as DSID; handled within DSID case.
                    break;

                case "CSID":
                    crs = ParseCoordinateReferenceSystems(record, ddr);
                    break;

                case "PRID":
                    var pt = ParsePoint(record, ddr);
                    if (pt is not null)
                        points[pt.RecordId] = pt;
                    break;

                case "MRID":
                    var mpt = ParseMultiPoint(record, ddr);
                    if (mpt is not null)
                        multiPoints[mpt.RecordId] = mpt;
                    break;

                case "CRID":
                    var cs = ParseCurveSegment(record, ddr);
                    if (cs is not null)
                        curveSegments[cs.RecordId] = cs;
                    break;

                case "CCID":
                    var cc = ParseCompositeCurve(record, ddr);
                    if (cc is not null)
                        compositeCurves[cc.RecordId] = cc;
                    break;

                case "SRID":
                    var sf = ParseSurface(record, ddr);
                    if (sf is not null)
                        surfaces[sf.RecordId] = sf;
                    break;

                case "FRID":
                    var feat = ParseFeature(record, ddr);
                    if (feat is not null)
                        features.Add(feat);
                    break;

                case "IRID":
                    var info = ParseInformationType(record, ddr);
                    if (info is not null)
                        informationTypes[info.RecordId] = info;
                    break;
            }

            // Check for DSSI, FTCS, ATCS on DSID record
            if (firstTag == "DSID")
            {
                dssi = ParseDssi(record, ddr);
                ParseCatalogue(record, ddr, "FTCS", "FTCD", "FTNC", featureTypeCatalogue);
                ParseCatalogue(record, ddr, "ATCS", "ATCD", "ANCD", attributeTypeCatalogue);
                ParseCatalogue(record, ddr, "ITCS", "ITCD", "ITNC", informationTypeCatalogue);
                ParseCatalogue(record, ddr, "IACS", "IACD", "IANC", informationAssociationCatalogue);
                ParseCatalogue(record, ddr, "FACS", "FACD", "FANC", featureAssociationCatalogue);
                ParseCatalogue(record, ddr, "ARCS", "ARCD", "ARNC", roleCatalogue);
            }
        }

        EnsureAllRecordsRead(data.Span, recordCount, bytesRead);

        if (ddr is null)
            throw NoDataDescriptiveRecord();

        return new S101Document
        {
            Identification = dsid ?? new S101DatasetIdentification(),
            StructureInfo = dssi ?? new S101DatasetStructureInfo(),
            CoordinateReferenceSystems = crs,
            FeatureTypeCatalogue = featureTypeCatalogue,
            AttributeTypeCatalogue = attributeTypeCatalogue,
            Points = points,
            MultiPoints = multiPoints,
            CurveSegments = curveSegments,
            CompositeCurves = compositeCurves,
            Surfaces = surfaces,
            Features = features,
            InformationTypes = informationTypes,
            InformationTypeCatalogue = informationTypeCatalogue,
            InformationAssociationCatalogue = informationAssociationCatalogue,
            FeatureAssociationCatalogue = featureAssociationCatalogue,
            RoleCatalogue = roleCatalogue,
        };
    }

    private static void ParseCatalogue(
        Iso8211Record record,
        Iso8211DataDescriptiveRecord ddr,
        string fieldTag,
        string nameSubfield,
        string codeSubfield,
        Dictionary<ushort, string> builder)
    {
        var field = record.GetFieldByTag(fieldTag);
        if (field is null) return;

        var fieldDef = ddr.GetFieldDefinition(fieldTag);
        if (fieldDef is null) return;

        var reader = new Iso8211FieldReader(fieldDef, field.Data);
        var nameOrdinal = Ordinal(reader, nameSubfield);
        var codeOrdinal = Ordinal(reader, codeSubfield);
        for (int g = 0, count = Repetitions(reader); g < count; g++)
        {
            var name = Required<string>(reader, g, nameOrdinal, nameSubfield);
            var codeStr = Required<string>(reader, g, codeOrdinal, codeSubfield);
            if (ushort.TryParse(codeStr, out var code))
            {
                builder[code] = name;
            }
        }
    }

    private static S101DatasetIdentification ParseDsid(Iso8211Record record, Iso8211DataDescriptiveRecord ddr)
    {
        var field = record.GetFieldByTag("DSID");
        if (field is null) return new S101DatasetIdentification();

        var fieldDef = ddr.GetFieldDefinition("DSID")!;
        var reader = new Iso8211FieldReader(fieldDef, field.Data);

        reader.TryGetSubfield<byte>("RCNM", out var rcnm);
        reader.TryGetSubfield<uint>("RCID", out var rcid);
        reader.TryGetSubfield<string>("ENSP", out var ensp);
        reader.TryGetSubfield<string>("ENED", out var ened);
        reader.TryGetSubfield<string>("PRSP", out var prsp);
        reader.TryGetSubfield<string>("PRED", out var pred);
        reader.TryGetSubfield<string>("PROF", out var prof);
        reader.TryGetSubfield<string>("DSNM", out var dsnm);
        reader.TryGetSubfield<string>("DSTL", out var dstl);
        reader.TryGetSubfield<string>("DSRD", out var dsrd);
        reader.TryGetSubfield<string>("DSLG", out var dslg);
        reader.TryGetSubfield<string>("DSAB", out var dsab);
        reader.TryGetSubfield<string>("DSED", out var dsed);

        return new S101DatasetIdentification
        {
            RecordName = rcnm,
            RecordId = rcid,
            EncodingSpecification = ensp ?? "",
            EncodingSpecificationEdition = ened ?? "",
            ProductSpecification = prsp ?? "",
            ProductSpecificationEdition = pred ?? "",
            ApplicationProfile = prof ?? "",
            DatasetName = dsnm ?? "",
            DatasetTitle = dstl ?? "",
            DatasetReferenceDate = dsrd ?? "",
            DatasetLanguage = dslg ?? "",
            DatasetAbstract = dsab ?? "",
            DatasetEdition = dsed ?? "",
            UpdateNumber = ParseUpdateNumber(dsnm),
        };
    }

    /// <summary>
    /// Derives the update number from the dataset file extension carried in
    /// DSID/DSNM (<c>….000</c> = base, <c>….001</c> = update 1, …). Returns
    /// <c>0</c> when no numeric three-digit extension is present.
    /// </summary>
    /// <remarks>S-100 Part 10a / S-101 dataset file naming.</remarks>
    private static int ParseUpdateNumber(string? datasetName)
    {
        if (string.IsNullOrEmpty(datasetName))
            return 0;

        var ext = Path.GetExtension(datasetName);
        if (ext.Length == 4 &&
            int.TryParse(ext.AsSpan(1), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var update))
        {
            return update;
        }

        return 0;
    }

    /// <summary>
    /// Reads the record update instruction (RUIN / SAUI / FAUI / IUIN / ATIN)
    /// from the supplied reader, mapping the ISO 8211 byte value to
    /// <see cref="S101UpdateInstruction"/>. Returns
    /// <see cref="S101UpdateInstruction.None"/> when absent. S-100 Part 10a.
    /// </summary>
    private static S101UpdateInstruction ReadUpdateInstruction(Iso8211FieldReader reader, string subfield)
    {
        if (reader.TryGetSubfield<byte>(subfield, out var value) &&
            Enum.IsDefined(typeof(S101UpdateInstruction), (S101UpdateInstruction)value))
        {
            return (S101UpdateInstruction)value;
        }

        return S101UpdateInstruction.None;
    }

    private static S101UpdateInstruction ReadUpdateInstruction(Iso8211FieldReader reader, int group, int ordinal)
    {
        return TryRead<byte>(reader, group, ordinal, out var value) &&
            Enum.IsDefined(typeof(S101UpdateInstruction), (S101UpdateInstruction)value)
                ? (S101UpdateInstruction)value
                : S101UpdateInstruction.None;
    }

    // ISO 8211 leader: 24 bytes, the first five the record length in ASCII digits.
    private const int LeaderLength = 24;
    private const int RecordLengthDigits = 5;

    /// <summary>
    /// Throws when the ISO 8211 reader stopped before the end of <paramref name="data"/>.
    /// The reader ends quietly at a record it can't read, so a file cut part-way through a
    /// record (a partial download or copy) would otherwise load as the records before the cut.
    /// </summary>
    private static void EnsureAllRecordsRead(ReadOnlySpan<byte> data, int recordCount, long bytesRead)
    {
        if (bytesRead == data.Length)
            return;

        var remaining = data[(int)Math.Min(bytesRead, data.Length)..];
        var recordNumber = recordCount + 1;

        if (remaining.Length < LeaderLength)
        {
            throw new EndOfStreamException(
                $"S-101 dataset ends part-way through the leader of record {recordNumber}: " +
                $"{remaining.Length} of {LeaderLength} leader bytes present at byte {bytesRead}");
        }

        if (TryParseRecordLength(remaining[..RecordLengthDigits], out var declaredLength)
            && declaredLength > remaining.Length)
        {
            throw new EndOfStreamException(
                $"S-101 dataset ends part-way through record {recordNumber}: " +
                $"{remaining.Length} of {declaredLength} record bytes present at byte {bytesRead}");
        }

        throw new InvalidDataException(
            $"S-101 dataset has {remaining.Length} unreadable bytes after record {recordCount}, at byte {bytesRead}");
    }

    private static bool TryParseRecordLength(ReadOnlySpan<byte> digits, out int length)
    {
        length = 0;
        foreach (var b in digits)
        {
            if (b is < (byte)'0' or > (byte)'9')
                return false;
            length = (length * 10) + (b - '0');
        }
        return true;
    }

    private static InvalidOperationException NoDataDescriptiveRecord() =>
        new("ISO 8211 document has no Data Descriptive Record.");

    /// <summary>
    /// Counts the repetitions of a field's subfield group as
    /// <see cref="Iso8211FieldReader.GetSubfieldGroups"/> does, including a final repetition
    /// cut short by the end of the field data, so the ordinal-based loops below read exactly
    /// the groups the group-object loops did.
    /// </summary>
    private static int Repetitions(Iso8211FieldReader reader)
    {
        var definition = reader.FieldDefinition;
        if (!definition.HasRepeatingGroup)
            return 1;

        var start = definition.RepeatingSubfieldStartIndex;
        var size = definition.SubfieldDefinitions.Count - start;
        var remaining = reader.SubfieldCount - start;
        return size <= 0 || remaining <= 0 ? 0 : (remaining + size - 1) / size;
    }

    /// <summary>
    /// Counts the associations in one FASC or INAS field. S-101 2.0 writes one association
    /// per field, its subfields up to <paramref name="lastOrdinal"/> followed by a repeating
    /// group of association attributes (<c>RRNM!…!FAUI\\*NATC!…</c>); older producers
    /// repeat the association subfields themselves (<c>*RRNM!…!FAUI</c>).
    /// </summary>
    private static int Associations(Iso8211FieldReader reader, int lastOrdinal)
    {
        var definition = reader.FieldDefinition;
        return definition.HasRepeatingGroup && lastOrdinal >= 0 && definition.RepeatingSubfieldStartIndex > lastOrdinal
            ? 1
            : Repetitions(reader);
    }

    /// <summary>
    /// Finds a subfield's ordinal in the field definition, or <c>-1</c> when the definition
    /// has none, in which case every read of it finds nothing.
    /// </summary>
    private static int Ordinal(Iso8211FieldReader reader, string name)
    {
        var subfields = reader.FieldDefinition.SubfieldDefinitions;
        for (var i = 0; i < subfields.Count; i++)
        {
            if (string.Equals(subfields[i].Name, name, StringComparison.Ordinal))
                return i;
        }

        return -1;
    }

    /// <summary>
    /// Reads a subfield every repetition must have, throwing the
    /// <see cref="KeyNotFoundException"/> a group lookup throws when it is missing.
    /// </summary>
    private static T Required<T>(Iso8211FieldReader reader, int group, int ordinal, string name) =>
        TryRead<T>(reader, group, ordinal, out var value)
            ? value
            : throw new KeyNotFoundException($"Subfield '{name}' not found in group {group}.");

    private static T Optional<T>(Iso8211FieldReader reader, int group, int ordinal, T fallback) =>
        TryRead<T>(reader, group, ordinal, out var value) ? value : fallback;

    /// <summary>
    /// A SPAS <c>SMIN</c> or <c>SMAX</c> value, or <see langword="null"/> when it
    /// isn't encoded: zero, or all bits set (the ISO 8211 binary null).
    /// </summary>
    private static uint? ScaleValue(uint value) => value is 0 or uint.MaxValue ? null : value;

    /// <summary>
    /// Reads a subfield by group and ordinal. A subfield before the field's repeating group
    /// occurs once, so it's read by its position in the field whatever the group.
    /// </summary>
    private static bool TryRead<T>(Iso8211FieldReader reader, int group, int ordinal, out T value)
    {
        var definition = reader.FieldDefinition;
        if (ordinal >= 0 && definition.HasRepeatingGroup && ordinal < definition.RepeatingSubfieldStartIndex)
        {
            if (ordinal < reader.SubfieldCount)
            {
                try
                {
                    value = reader.GetSubfieldAt<T>(ordinal);
                    return true;
                }
                catch (Exception ex) when (ex is FormatException or InvalidCastException or ArgumentException or OverflowException)
                {
                }
            }

            value = default!;
            return false;
        }

        return reader.TryGetSubfield(group, ordinal, out value);
    }

    private static S101DatasetStructureInfo ParseDssi(Iso8211Record record, Iso8211DataDescriptiveRecord ddr)
    {
        var field = record.GetFieldByTag("DSSI");
        if (field is null) return new S101DatasetStructureInfo();

        var fieldDef = ddr.GetFieldDefinition("DSSI")!;
        var reader = new Iso8211FieldReader(fieldDef, field.Data);

        reader.TryGetSubfield<uint>("CMFX", out var cmfx);
        reader.TryGetSubfield<uint>("CMFY", out var cmfy);
        reader.TryGetSubfield<uint>("CMFZ", out var cmfz);

        return new S101DatasetStructureInfo
        {
            CoordinateMultiplicationFactorX = cmfx,
            CoordinateMultiplicationFactorY = cmfy,
            CoordinateMultiplicationFactorZ = cmfz,
        };
    }

    /// <summary>
    /// Parses the CSID record (S-101 Annex B-5.1.9 to B-5.1.12): one CRSH
    /// field per CRS component, each vertical one followed by its CSAX and
    /// VDAT fields.
    /// </summary>
    private static IReadOnlyList<S101CoordinateReferenceSystem> ParseCoordinateReferenceSystems(
        Iso8211Record record, Iso8211DataDescriptiveRecord ddr)
    {
        var result = new List<S101CoordinateReferenceSystem>();
        S101CoordinateReferenceSystem? current = null;
        foreach (var field in record.Fields)
        {
            if (field.Tag is not ("CRSH" or "CSAX" or "VDAT") || ddr.GetFieldDefinition(field.Tag) is not { } definition)
                continue;

            var reader = new Iso8211FieldReader(definition, field.Data);
            switch (field.Tag)
            {
                case "CRSH":
                    if (current is not null) result.Add(current);
                    reader.TryGetSubfield<byte>("CRIX", out var crix);
                    reader.TryGetSubfield<byte>("CRST", out var crst);
                    reader.TryGetSubfield<byte>("CSTY", out var csty);
                    reader.TryGetSubfield<string>("CRNM", out var crnm);
                    reader.TryGetSubfield<string>("CRSI", out var crsi);
                    reader.TryGetSubfield<byte>("CRSS", out var crss);
                    reader.TryGetSubfield<string>("SCRI", out var scri);
                    current = new S101CoordinateReferenceSystem
                    {
                        Index = crix,
                        Type = crst,
                        CoordinateSystemType = csty,
                        Name = crnm ?? "",
                        Identifier = crsi ?? "",
                        Source = crss,
                        SourceInformation = scri ?? "",
                    };
                    break;

                case "CSAX" when current is not null:
                    var axisType = Ordinal(reader, "AXTY");
                    var unit = Ordinal(reader, "AXUM");
                    var axes = new List<S101CoordinateAxis>();
                    for (int g = 0, count = Repetitions(reader); g < count; g++)
                        axes.Add(new S101CoordinateAxis(Optional<byte>(reader, g, axisType, 0), Optional<byte>(reader, g, unit, 0)));
                    current = current with { Axes = axes };
                    break;

                case "VDAT" when current is not null:
                    reader.TryGetSubfield<string>("DTNM", out var dtnm);
                    reader.TryGetSubfield<string>("DTID", out var dtid);
                    reader.TryGetSubfield<byte>("DTSR", out var dtsr);
                    reader.TryGetSubfield<string>("SCRI", out var datumScri);
                    current = current with
                    {
                        VerticalDatum = new S101VerticalDatum
                        {
                            Name = dtnm ?? "",
                            Identifier = dtid ?? "",
                            Source = dtsr,
                            SourceInformation = datumScri ?? "",
                        },
                    };
                    break;
            }
        }

        if (current is not null) result.Add(current);
        return result;
    }

    private static S101PointRecord? ParsePoint(Iso8211Record record, Iso8211DataDescriptiveRecord ddr)
    {
        var pridField = record.GetFieldByTag("PRID");
        if (pridField is null) return null;

        var pridDef = ddr.GetFieldDefinition("PRID")!;
        var pridReader = new Iso8211FieldReader(pridDef, pridField.Data);
        var rcid = pridReader.GetSubfield<uint>("RCID");
        pridReader.TryGetSubfield<ushort>("RVER", out var rver);
        var ruin = ReadUpdateInstruction(pridReader, "RUIN");

        int y = 0, x = 0;
        int? z = null;
        var c2it = record.GetFieldByTag("C2IT");
        if (c2it is not null)
        {
            var c2itDef = ddr.GetFieldDefinition("C2IT")!;
            var c2itReader = new Iso8211FieldReader(c2itDef, c2it.Data);
            y = c2itReader.GetSubfield<int>("YCOO");
            x = c2itReader.GetSubfield<int>("XCOO");
        }
        else if (record.GetFieldByTag("C3IT") is { } c3it && ddr.GetFieldDefinition("C3IT") is { } c3itDef)
        {
            // A 3-D point, for example a Sounding (S-100 Part 10a §10a-5.5; S-101 Annex B §6.1.14).
            var c3itReader = new Iso8211FieldReader(c3itDef, c3it.Data);
            y = c3itReader.GetSubfield<int>("YCOO");
            x = c3itReader.GetSubfield<int>("XCOO");
            z = c3itReader.GetSubfield<int>("ZCOO");
        }

        return new S101PointRecord { RecordId = rcid, Y = y, X = x, Z = z, RecordVersion = rver, UpdateInstruction = ruin, InformationAssociations = ReadInformationAssociations(record, ddr) };
    }

    /// <summary>
    /// Parses an MRID (MultiPoint Record IDentifier) record containing 3D
    /// sounding coordinates (S-100 Part 10a §10a-5.6).
    /// </summary>
    /// <remarks>
    /// The C3IL field uses concatenated array descriptor <c>VCID*YCOO!XCOO!ZCOO</c>
    /// with format <c>(b11,3b24)</c>: a 1-byte VCID leader followed by repeating
    /// groups of three 4-byte signed integers (YCOO, XCOO, ZCOO) per sounding point.
    /// </remarks>
    private static S101MultiPointRecord? ParseMultiPoint(Iso8211Record record, Iso8211DataDescriptiveRecord ddr)
    {
        var mridField = record.GetFieldByTag("MRID");
        if (mridField is null) return null;

        var mridDef = ddr.GetFieldDefinition("MRID")!;
        var mridReader = new Iso8211FieldReader(mridDef, mridField.Data);
        var rcid = mridReader.GetSubfield<uint>("RCID");
        mridReader.TryGetSubfield<ushort>("RVER", out var rver);
        var ruin = ReadUpdateInstruction(mridReader, "RUIN");

        List<(int Y, int X, int Z)> coords;
        var c3ilField = record.GetFieldByTag("C3IL");
        if (c3ilField is not null)
        {
            var c3ilDef = ddr.GetFieldDefinition("C3IL")!;
            var c3ilReader = new Iso8211FieldReader(c3ilDef, c3ilField.Data);
            var count = Repetitions(c3ilReader);
            var (y, x, z) = (Ordinal(c3ilReader, "YCOO"), Ordinal(c3ilReader, "XCOO"), Ordinal(c3ilReader, "ZCOO"));
            coords = new List<(int Y, int X, int Z)>(count);
            for (var g = 0; g < count; g++)
            {
                var cy = Required<int>(c3ilReader, g, y, "YCOO");
                var cx = Required<int>(c3ilReader, g, x, "XCOO");
                var cz = Required<int>(c3ilReader, g, z, "ZCOO");
                coords.Add((cy, cx, cz));
            }
        }
        else
        {
            coords = [];
        }

        return new S101MultiPointRecord
        {
            RecordId = rcid,
            InformationAssociations = ReadInformationAssociations(record, ddr),
            Points = coords,
            RecordVersion = rver,
            UpdateInstruction = ruin,
        };
    }

    /// <summary>
    /// The INAS information associations of a feature or spatial record
    /// (S-100 Part 10a; S-101 Annex B).
    /// </summary>
    private static List<S101InformationAssociation> ReadInformationAssociations(Iso8211Record record, Iso8211DataDescriptiveRecord ddr)
    {
        var informationAssociations = new List<S101InformationAssociation>();
        foreach (var inasField in record.GetFieldsByTag("INAS"))
        {
            var inasDef = ddr.GetFieldDefinition("INAS");
            if (inasDef is null) break;
            var inasReader = new Iso8211FieldReader(inasDef, inasField.Data);
            var (niacAt, rridAt, narcAt, iuinAt) =
                (Ordinal(inasReader, "NIAC"), Ordinal(inasReader, "RRID"), Ordinal(inasReader, "NARC"), Ordinal(inasReader, "IUIN"));
            for (int g = 0, count = Associations(inasReader, iuinAt); g < count; g++)
            {
                var niac = Required<ushort>(inasReader, g, niacAt, "NIAC");
                var rrid = Required<uint>(inasReader, g, rridAt, "RRID");
                var narc = Optional<ushort>(inasReader, g, narcAt, 0);
                var iuin = ReadUpdateInstruction(inasReader, g, iuinAt);
                informationAssociations.Add(new S101InformationAssociation(niac, rrid, narc, iuin));
            }
        }
        return informationAssociations;
    }

    private static S101CurveSegmentRecord? ParseCurveSegment(Iso8211Record record, Iso8211DataDescriptiveRecord ddr)
    {
        var cridField = record.GetFieldByTag("CRID");
        if (cridField is null) return null;

        var cridDef = ddr.GetFieldDefinition("CRID")!;
        var cridReader = new Iso8211FieldReader(cridDef, cridField.Data);
        var rcid = cridReader.GetSubfield<uint>("RCID");
        cridReader.TryGetSubfield<ushort>("RVER", out var rver);
        var ruin = ReadUpdateInstruction(cridReader, "RUIN");

        // PTAS — point topology associations (start/end)
        var ptas = new List<S101PointAssociation>();
        foreach (var ptasField in record.GetFieldsByTag("PTAS"))
        {
            var ptasDef = ddr.GetFieldDefinition("PTAS")!;
            var ptasReader = new Iso8211FieldReader(ptasDef, ptasField.Data);
            var (rrnmAt, rridAt, topiAt) = (Ordinal(ptasReader, "RRNM"), Ordinal(ptasReader, "RRID"), Ordinal(ptasReader, "TOPI"));
            for (int g = 0, count = Repetitions(ptasReader); g < count; g++)
            {
                var rrnm = Required<byte>(ptasReader, g, rrnmAt, "RRNM");
                var rrid = Required<uint>(ptasReader, g, rridAt, "RRID");
                var topi = Required<byte>(ptasReader, g, topiAt, "TOPI");
                ptas.Add(new S101PointAssociation(rrnm, rrid, topi));
            }
        }

        // SEGH — segment header; S-101 has one segment per curve (S-100 Part 10a §10a-5.7.2).
        byte interpolation = 0;
        if (record.GetFieldByTag("SEGH") is { } seghField && ddr.GetFieldDefinition("SEGH") is { } seghDef)
            new Iso8211FieldReader(seghDef, seghField.Data).TryGetSubfield("INTP", out interpolation);

        // C2IL — intermediate 2D coordinates
        var coords = new List<(int Y, int X)>();
        foreach (var c2ilField in record.GetFieldsByTag("C2IL"))
        {
            var c2ilDef = ddr.GetFieldDefinition("C2IL")!;
            var c2ilReader = new Iso8211FieldReader(c2ilDef, c2ilField.Data);
            var count = Repetitions(c2ilReader);
            var (y, x) = (Ordinal(c2ilReader, "YCOO"), Ordinal(c2ilReader, "XCOO"));
            coords.EnsureCapacity(coords.Count + count);
            for (var g = 0; g < count; g++)
            {
                var cy = Required<int>(c2ilReader, g, y, "YCOO");
                var cx = Required<int>(c2ilReader, g, x, "XCOO");
                coords.Add((cy, cx));
            }
        }

        return new S101CurveSegmentRecord
        {
            RecordId = rcid,
            InformationAssociations = ReadInformationAssociations(record, ddr),
            PointAssociations = ptas,
            IntermediateCoordinates = coords,
            Interpolation = interpolation,
            RecordVersion = rver,
            UpdateInstruction = ruin,
        };
    }

    private static S101CompositeCurveRecord? ParseCompositeCurve(Iso8211Record record, Iso8211DataDescriptiveRecord ddr)
    {
        var ccidField = record.GetFieldByTag("CCID");
        if (ccidField is null) return null;

        var ccidDef = ddr.GetFieldDefinition("CCID")!;
        var ccidReader = new Iso8211FieldReader(ccidDef, ccidField.Data);
        var rcid = ccidReader.GetSubfield<uint>("RCID");
        ccidReader.TryGetSubfield<ushort>("RVER", out var rver);
        var ruin = ReadUpdateInstruction(ccidReader, "RUIN");

        var components = new List<S101CurveUsage>();
        foreach (var cucoField in record.GetFieldsByTag("CUCO"))
        {
            var cucoDef = ddr.GetFieldDefinition("CUCO")!;
            var cucoReader = new Iso8211FieldReader(cucoDef, cucoField.Data);
            var (rrnmAt, rridAt, orntAt) = (Ordinal(cucoReader, "RRNM"), Ordinal(cucoReader, "RRID"), Ordinal(cucoReader, "ORNT"));
            for (int g = 0, count = Repetitions(cucoReader); g < count; g++)
            {
                var rrnm = Required<byte>(cucoReader, g, rrnmAt, "RRNM");
                var rrid = Required<uint>(cucoReader, g, rridAt, "RRID");
                var ornt = Required<byte>(cucoReader, g, orntAt, "ORNT");
                components.Add(new S101CurveUsage(rrnm, rrid, ornt));
            }
        }

        return new S101CompositeCurveRecord
        {
            RecordId = rcid,
            InformationAssociations = ReadInformationAssociations(record, ddr),
            CurveComponents = components,
            RecordVersion = rver,
            UpdateInstruction = ruin,
        };
    }

    private static S101SurfaceRecord? ParseSurface(Iso8211Record record, Iso8211DataDescriptiveRecord ddr)
    {
        var sridField = record.GetFieldByTag("SRID");
        if (sridField is null) return null;

        var sridDef = ddr.GetFieldDefinition("SRID")!;
        var sridReader = new Iso8211FieldReader(sridDef, sridField.Data);
        var rcid = sridReader.GetSubfield<uint>("RCID");
        sridReader.TryGetSubfield<ushort>("RVER", out var rver);
        var ruin = ReadUpdateInstruction(sridReader, "RUIN");

        var rings = new List<S101RingAssociation>();
        foreach (var riasField in record.GetFieldsByTag("RIAS"))
        {
            var riasDef = ddr.GetFieldDefinition("RIAS")!;
            var riasReader = new Iso8211FieldReader(riasDef, riasField.Data);
            var (rrnmAt, rridAt, orntAt, usagAt) =
                (Ordinal(riasReader, "RRNM"), Ordinal(riasReader, "RRID"), Ordinal(riasReader, "ORNT"), Ordinal(riasReader, "USAG"));
            for (int g = 0, count = Repetitions(riasReader); g < count; g++)
            {
                var rrnm = Required<byte>(riasReader, g, rrnmAt, "RRNM");
                var rrid = Required<uint>(riasReader, g, rridAt, "RRID");
                var ornt = Required<byte>(riasReader, g, orntAt, "ORNT");
                var usag = Required<byte>(riasReader, g, usagAt, "USAG");
                rings.Add(new S101RingAssociation(rrnm, rrid, ornt, usag));
            }
        }

        return new S101SurfaceRecord
        {
            RecordId = rcid,
            InformationAssociations = ReadInformationAssociations(record, ddr),
            RingAssociations = rings,
            RecordVersion = rver,
            UpdateInstruction = ruin,
        };
    }

    private static S101FeatureRecord? ParseFeature(Iso8211Record record, Iso8211DataDescriptiveRecord ddr)
    {
        var fridField = record.GetFieldByTag("FRID");
        if (fridField is null) return null;

        var fridDef = ddr.GetFieldDefinition("FRID")!;
        var fridReader = new Iso8211FieldReader(fridDef, fridField.Data);
        var rcid = fridReader.GetSubfield<uint>("RCID");
        fridReader.TryGetSubfield<ushort>("NFTC", out var nftc);
        fridReader.TryGetSubfield<ushort>("RVER", out var rver);
        var ruin = ReadUpdateInstruction(fridReader, "RUIN");

        // FOID
        ushort agen = 0;
        uint fidn = 0;
        ushort fids = 0;
        var foidField = record.GetFieldByTag("FOID");
        if (foidField is not null)
        {
            var foidDef = ddr.GetFieldDefinition("FOID")!;
            var foidReader = new Iso8211FieldReader(foidDef, foidField.Data);
            agen = foidReader.GetSubfield<ushort>("AGEN");
            fidn = foidReader.GetSubfield<uint>("FIDN");
            fids = foidReader.GetSubfield<ushort>("FIDS");
        }

        // ATTR
        var attributes = new List<S101Attribute>();
        foreach (var attrField in record.GetFieldsByTag("ATTR"))
        {
            var attrDef = ddr.GetFieldDefinition("ATTR")!;
            ReadAttributes(new Iso8211FieldReader(attrDef, attrField.Data), attributes);
        }

        // SPAS
        var spatials = new List<S101SpatialAssociation>();
        foreach (var spasField in record.GetFieldsByTag("SPAS"))
        {
            var spasDef = ddr.GetFieldDefinition("SPAS")!;
            var spasReader = new Iso8211FieldReader(spasDef, spasField.Data);
            var (rrnmAt, rridAt, orntAt, sauiAt) =
                (Ordinal(spasReader, "RRNM"), Ordinal(spasReader, "RRID"), Ordinal(spasReader, "ORNT"), Ordinal(spasReader, "SAUI"));
            var (sminAt, smaxAt) = (Ordinal(spasReader, "SMIN"), Ordinal(spasReader, "SMAX"));
            for (int g = 0, count = Repetitions(spasReader); g < count; g++)
            {
                var rrnm = Required<byte>(spasReader, g, rrnmAt, "RRNM");
                var rrid = Required<uint>(spasReader, g, rridAt, "RRID");
                var ornt = Required<byte>(spasReader, g, orntAt, "ORNT");
                var saui = ReadUpdateInstruction(spasReader, g, sauiAt);
                var smin = ScaleValue(Optional<uint>(spasReader, g, sminAt, 0));
                var smax = ScaleValue(Optional<uint>(spasReader, g, smaxAt, 0));
                spatials.Add(new S101SpatialAssociation(rrnm, rrid, ornt, saui, smin, smax));
            }
        }

        // FASC — Feature associations
        var featureAssociations = new List<S101FeatureAssociation>();
        foreach (var facsField in record.GetFieldsByTag("FASC"))
        {
            var facsDef = ddr.GetFieldDefinition("FASC");
            if (facsDef is null) break;
            var facsReader = new Iso8211FieldReader(facsDef, facsField.Data);
            var (nfacAt, rridAt, narcAt, fauiAt) =
                (Ordinal(facsReader, "NFAC"), Ordinal(facsReader, "RRID"), Ordinal(facsReader, "NARC"), Ordinal(facsReader, "FAUI"));
            for (int g = 0, count = Associations(facsReader, fauiAt); g < count; g++)
            {
                var nfac = Required<ushort>(facsReader, g, nfacAt, "NFAC");
                var rrid = Required<uint>(facsReader, g, rridAt, "RRID");
                var narc = Optional<ushort>(facsReader, g, narcAt, 0);
                var faui = ReadUpdateInstruction(facsReader, g, fauiAt);
                featureAssociations.Add(new S101FeatureAssociation(nfac, rrid, narc, faui));
            }
        }

        var informationAssociations = ReadInformationAssociations(record, ddr);
        var masks = ReadMasks(record, ddr);

        return new S101FeatureRecord
        {
            RecordId = rcid,
            FeatureTypeCode = nftc,
            ProducingAgency = agen,
            FeatureIdentificationNumber = fidn,
            FeatureIdentificationSubdivision = fids,
            Attributes = attributes,
            SpatialAssociations = spatials,
            FeatureAssociations = featureAssociations,
            InformationAssociations = informationAssociations,
            Masks = masks,
            RecordVersion = rver,
            UpdateInstruction = ruin,
        };
    }

    /// <summary>
    /// The MASK masked spatial types of a feature record (S-100 Part 10a). A record without
    /// the field gets the shared empty array, so it costs one reference.
    /// </summary>
    private static IReadOnlyList<S101MaskedSpatialType> ReadMasks(Iso8211Record record, Iso8211DataDescriptiveRecord ddr)
    {
        // A cell whose DDR doesn't define MASK has none to find. Otherwise an indexed loop,
        // since GetFieldsByTag allocates for every record.
        if (ddr.GetFieldDefinition("MASK") is not { } maskDef) return [];
        List<S101MaskedSpatialType>? masks = null;
        var fields = record.Fields;
        for (var i = 0; i < fields.Count; i++)
        {
            var maskField = fields[i];
            if (!string.Equals(maskField.Tag, "MASK", StringComparison.Ordinal)) continue;
            var maskReader = new Iso8211FieldReader(maskDef, maskField.Data);
            var (rrnmAt, rridAt, mindAt, muinAt) =
                (Ordinal(maskReader, "RRNM"), Ordinal(maskReader, "RRID"), Ordinal(maskReader, "MIND"), Ordinal(maskReader, "MUIN"));
            for (int g = 0, count = Repetitions(maskReader); g < count; g++)
            {
                var rrnm = Required<byte>(maskReader, g, rrnmAt, "RRNM");
                var rrid = Required<uint>(maskReader, g, rridAt, "RRID");
                var mind = Optional<byte>(maskReader, g, mindAt, 0);
                var muin = ReadUpdateInstruction(maskReader, g, muinAt);
                var indicator = mind is 1 or 2 ? (S101MaskIndicator)mind : S101MaskIndicator.None;
                (masks ??= []).Add(new S101MaskedSpatialType(rrnm, rrid, indicator, muin));
            }
        }

        return masks is null ? [] : masks.ToArray();
    }

    private static S101InformationRecord? ParseInformationType(Iso8211Record record, Iso8211DataDescriptiveRecord ddr)
    {
        var iridField = record.GetFieldByTag("IRID");
        if (iridField is null) return null;

        var iridDef = ddr.GetFieldDefinition("IRID")!;
        var iridReader = new Iso8211FieldReader(iridDef, iridField.Data);
        var rcid = iridReader.GetSubfield<uint>("RCID");
        iridReader.TryGetSubfield<ushort>("NITC", out var nitc);
        iridReader.TryGetSubfield<ushort>("RVER", out var rver);
        var ruin = ReadUpdateInstruction(iridReader, "RUIN");

        var attributes = new List<S101Attribute>();
        foreach (var attrField in record.GetFieldsByTag("ATTR"))
        {
            var attrDef = ddr.GetFieldDefinition("ATTR")!;
            ReadAttributes(new Iso8211FieldReader(attrDef, attrField.Data), attributes);
        }

        return new S101InformationRecord
        {
            RecordId = rcid,
            InformationTypeCode = nitc,
            Attributes = attributes,
            RecordVersion = rver,
            UpdateInstruction = ruin,
        };
    }

    /// <summary>
    /// Reads an ATTR field's repetitions: NATC and ATIX are required; PAIX, ATIN and ATVL
    /// default to 0, <see cref="S101UpdateInstruction.None"/> and an empty string.
    /// </summary>
    private static void ReadAttributes(Iso8211FieldReader reader, List<S101Attribute> attributes)
    {
        var (natcAt, atixAt, paixAt, atinAt, atvlAt) = (
            Ordinal(reader, "NATC"), Ordinal(reader, "ATIX"), Ordinal(reader, "PAIX"),
            Ordinal(reader, "ATIN"), Ordinal(reader, "ATVL"));
        for (int g = 0, count = Repetitions(reader); g < count; g++)
        {
            var natc = Required<ushort>(reader, g, natcAt, "NATC");
            var atix = Required<ushort>(reader, g, atixAt, "ATIX");
            var paix = Optional<ushort>(reader, g, paixAt, 0);
            var atin = ReadUpdateInstruction(reader, g, atinAt);
            var atvl = Optional(reader, g, atvlAt, "");
            attributes.Add(new S101Attribute(natc, atix, atvl, paix, atin));
        }
    }
}
