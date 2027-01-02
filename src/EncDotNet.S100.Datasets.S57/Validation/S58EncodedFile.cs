using System.Buffers.Binary;
using EncDotNet.Iso8211;
using EncDotNet.S100.Validation;
using EncDotNet.S57;

namespace EncDotNet.S100.Datasets.S57.Validation;

/// <summary>
/// The ISO 8211 encoding of an S-57 data set file, as the S-58 checks on the
/// encoding itself see it: the field tags of each data record, the field
/// descriptions of the data descriptive record (DDR), the record counts the
/// DSSI field declares and the file holds, and the subfields that break
/// S-57's formatting rules. The parsed <see cref="S57Document"/> keeps none
/// of this.
/// </summary>
/// <remarks>
/// <see cref="Read"/> checks each subfield against S-57 Part 3 as it walks the
/// records, and keeps only the problems it finds, so the memory it holds
/// doesn't grow with the subfields. Only exchange-set validation reads it;
/// loading a cell doesn't.
/// </remarks>
public sealed class S58EncodedFile
{
    private S58EncodedFile(
        string name, bool isUpdate, IReadOnlyList<S58EncodedRecord> records, IReadOnlyList<S58FieldDescription> fields,
        S58RecordCounts? declaredCounts, S58RecordCounts counts, IReadOnlyList<S58EncodingProblem> problems)
    {
        Name = name;
        IsUpdate = isUpdate;
        Records = records;
        Fields = fields;
        DeclaredCounts = declaredCounts;
        Counts = counts;
        Problems = problems;
    }

    /// <summary>The file name, used as the findings' dataset id.</summary>
    public string Name { get; }

    /// <summary><see langword="true"/> for an update file (extension other than <c>.000</c>).</summary>
    public bool IsUpdate { get; }

    /// <summary>The data records (the data descriptive record is left out), in file order.</summary>
    public IReadOnlyList<S58EncodedRecord> Records { get; }

    /// <summary>The fields the data descriptive record describes, in its order; empty when the file has none.</summary>
    public IReadOnlyList<S58FieldDescription> Fields { get; }

    /// <summary>The record counts the DSSI field declares (S-57 Part 3 §7.3.1.2), or <see langword="null"/> when there is no DSSI field.</summary>
    public S58RecordCounts? DeclaredCounts { get; }

    /// <summary>The records the file holds, counted as DSSI counts them.</summary>
    public S58RecordCounts Counts { get; }

    /// <summary>The subfields and terminators that break S-57 Part 3's encoding rules, in file order.</summary>
    public IReadOnlyList<S58EncodingProblem> Problems { get; }

    /// <summary>Reads <paramref name="content"/>, an S-57 data set file, and checks its subfields.</summary>
    /// <param name="name">The file name.</param>
    /// <param name="isUpdate">Whether the file is an update file.</param>
    /// <param name="content">The file's ISO 8211 encoding.</param>
    /// <exception cref="Exception">The content isn't ISO 8211.</exception>
    public static S58EncodedFile Read(string name, bool isUpdate, byte[] content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(content);
        var scanner = new Scanner();
        var records = new List<S58EncodedRecord>();
        var number = 0;
        foreach (var record in Iso8211DocumentReader.EnumerateRecords(content))
        {
            if (record.IsDataDescriptiveRecord)
            {
                scanner.Describe(Iso8211DataDescriptiveRecordReader.Read(record));
                continue;
            }
            number++;
            var tags = new string[record.Fields.Count];
            for (var i = 0; i < tags.Length; i++)
            {
                var field = record.Fields[i];
                tags[i] = scanner.Intern(field.Tag);
                scanner.Check(number, tags[i], field.Data);
            }
            records.Add(new S58EncodedRecord(number, tags));
        }
        return new S58EncodedFile(name, isUpdate, records, scanner.Fields, scanner.Declared, scanner.Counts, scanner.Finish());
    }

    /// <summary>A file built from field tags, for tests and hosts that read the encoding themselves. It has no DDR, counts or problems.</summary>
    public static S58EncodedFile FromRecords(string name, bool isUpdate, IEnumerable<IReadOnlyList<string>> records)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(records);
        return new S58EncodedFile(name, isUpdate, [.. records.Select((tags, i) => new S58EncodedRecord(i + 1, tags))], [], null, new S58RecordCounts(), []);
    }

    // Walks the data records with the DDR's field definitions. Each field is
    // split into subfields by EncDotNet.Iso8211; the scanner checks the split
    // covers the field's bytes and each subfield's value, and keeps counts.
    private sealed class Scanner
    {
        private readonly Dictionary<string, string> _tags = new(StringComparer.Ordinal);
        private readonly Dictionary<string, FieldPlan> _plans = new(StringComparer.Ordinal);
        private readonly Dictionary<(S58EncodingProblemKind, string, string?), (int Count, int LastRecord)> _repeats = [];
        private S57ObjectCatalogue _catalogue = S57ObjectCatalogue.Iho;
        private int _attfLevel;
        private int _natfLevel;
        private S58RecordCounts _counts = new();

        public List<S58FieldDescription> Fields { get; } = [];
        public List<S58EncodingProblem> Problems { get; } = [];
        public S58RecordCounts? Declared { get; private set; }
        public S58RecordCounts Counts => _counts;

        public string Intern(string tag)
        {
            if (_tags.TryGetValue(tag, out var interned)) return interned;
            _tags[tag] = tag;
            return tag;
        }

        public void Describe(Iso8211DataDescriptiveRecord ddr)
        {
            foreach (var definition in ddr.FieldDefinitions)
            {
                var description = S58FieldDescription.From(definition);
                Fields.Add(description);
                // Fields an ENC doesn't use are check 540b's.
                if (definition.SubfieldDefinitions.Count == 0 || !S58EncodingSpec.FieldFormats.ContainsKey(definition.Tag)) continue;
                var conforms = S58EncodingSpec.FieldFormats.TryGetValue(definition.Tag, out var expected)
                    && description.Subfields.Select(s => $"{s.Label}:{s.Format}").SequenceEqual(expected, StringComparer.Ordinal);
                _plans[Intern(definition.Tag)] = new FieldPlan(definition, conforms);
            }
        }

        public void Check(int record, string tag, ReadOnlyMemory<byte> data)
        {
            if (!_plans.TryGetValue(tag, out var plan)) return;
            var level = tag switch { "ATTF" => _attfLevel, "NATF" => _natfLevel, _ => 0 };
            if (plan.IsFixed)
            {
                // Fixed-width subfields sit at the offsets the DDR's formats
                // give, so there is nothing to split.
                if (data.Length == 0 || (plan.IsArray ? data.Length % plan.FixedSize != 0 : data.Length != plan.FixedSize))
                {
                    Problem(S58EncodingProblemKind.Framing, record, tag, null, $"Record {record}: {tag} holds {data.Length} bytes, which isn't a whole number of {plan.FixedSize}-byte entries.");
                    return;
                }
                if (!plan.NeedsValues) return;
                var fixedSpan = data.Span;
                for (var start = 0; start < fixedSpan.Length; start += plan.FixedSize)
                {
                    for (var o = 0; o < plan.Subfields.Length; o++)
                    {
                        if (plan.Checks[o].Kind != ValueKind.None)
                            CheckValue(record, tag, plan, o, fixedSpan.Slice(start + plan.Offsets[o], plan.Subfields[o].ByteSize));
                    }
                }
                return;
            }

            var span = data.Span;
            var width = level == 2 ? 2 : 1;
            var isText = tag is "ATTF" or "NATF";
            if (isText && !CheckTerminators(record, tag, span, level)) return;
            if (Split(plan.Definition, data, level, width) is not { } reader || Consumed(reader, plan, width) != Expected(span, width))
            {
                var other = 3 - width;
                if (isText && Split(plan.Definition, data, other == 2 ? 2 : 1, other) is { } alternative
                    && Consumed(alternative, plan, other) == Expected(span, other))
                    Problem(S58EncodingProblemKind.Terminator, record, tag, "ATVL", $"Record {record}: {tag} ATVL ends its values with {other}-byte unit terminators; lexical level {level} takes {width}-byte ones.");
                else
                    Problem(S58EncodingProblemKind.Framing, record, tag, null, $"Record {record}: {tag} doesn't split into the subfields its DDR description gives ({span.Length} bytes).");
                return;
            }
            if (plan.NeedsValues) CheckValues(record, tag, plan, reader);
            if (tag == "DSID") _catalogue = Catalogue(plan, reader);
        }

        // Checks a value field's last unit terminator and its field
        // terminator against the field's lexical level (S-57 Part 3 §2.5).
        // EncDotNet.Iso8211 drops the field's last byte, so a two-byte field
        // terminator leaves its 0x1E in the data.
        private bool CheckTerminators(int record, string tag, ReadOnlySpan<byte> span, int level)
        {
            const byte ut = S58EncodingSpec.UnitTerminator;
            var twoByteEnd = span.Length >= 3 && span[^1] == S58EncodingSpec.FieldTerminator && span[^2] == 0 && span[^3] == ut;
            ValidationMessage? problem = null;
            if (level == 2 && !twoByteEnd)
            {
                if (span.Length >= 2 && span[^1] == 0 && span[^2] == ut) problem = $"Record {record}: {tag} ends with a 1-byte field terminator; lexical level 2 takes a 2-byte one.";
                else if (span.Length >= 1 && span[^1] == ut) problem = $"Record {record}: {tag} ends with 1-byte terminators; lexical level 2 takes 2-byte ones.";
            }
            else if (level != 2 && twoByteEnd)
            {
                problem = $"Record {record}: {tag} ends with 2-byte terminators; lexical level {level} takes 1-byte ones.";
            }
            if (problem is null) return true;
            Problem(S58EncodingProblemKind.Terminator, record, tag, null, problem);
            return false;
        }

        // The bytes the subfields should account for: a two-byte field
        // terminator leaves its 0x1E behind.
        private static int Expected(ReadOnlySpan<byte> span, int width)
            => width == 2 && span.Length > 0 && span[^1] == S58EncodingSpec.FieldTerminator ? span.Length - 1 : span.Length;

        private static Iso8211FieldReader? Split(Iso8211FieldDefinition definition, ReadOnlyMemory<byte> data, int level, int width)
        {
            try
            {
                return new Iso8211FieldReader(definition, data, width == 2 ? 2 : Math.Min(level, 1));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IndexOutOfRangeException or FormatException)
            {
                return null;
            }
        }

        // The bytes the reader's subfields account for, with a unit
        // terminator after each variable-length one.
        private static int Consumed(Iso8211FieldReader reader, FieldPlan plan, int width)
        {
            try
            {
                var total = 0;
                var count = plan.Subfields.Length;
                for (var g = 0; g < reader.GroupCount; g++)
                {
                    for (var o = 0; o < count; o++)
                        total += reader.GetSubfieldBytes(g, o).Length + (plan.Subfields[o].IsVariableLength ? width : 0);
                }
                return reader.GroupCount == 0 ? -1 : total;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IndexOutOfRangeException)
            {
                return -1;
            }
        }

        private void CheckValues(int record, string tag, FieldPlan plan, Iso8211FieldReader reader)
        {
            for (var g = 0; g < reader.GroupCount; g++)
            {
                for (var o = 0; o < plan.Subfields.Length; o++)
                {
                    if (plan.Checks[o].Kind != ValueKind.None)
                        CheckValue(record, tag, plan, o, reader.GetSubfieldBytes(g, o));
                }
            }
        }

        private void CheckValue(int record, string tag, FieldPlan plan, int ordinal, ReadOnlySpan<byte> bytes)
        {
            var check = plan.Checks[ordinal];
            var label = plan.Names[ordinal];
            switch (check.Kind)
            {
                case ValueKind.Coded when plan.Conforms && !check.Codes.Contains((int)Unsigned(bytes)):
                    Problem(S58EncodingProblemKind.OutOfRange, record, tag, label, $"Record {record}: {tag} {label} is {Unsigned(bytes)}; S-57 allows {string.Join(", ", check.Codes)}.");
                    break;
                case ValueKind.Ranged when plan.Conforms && Unsigned(bytes) is var v && (v < check.Min || v > check.Max):
                    Problem(S58EncodingProblemKind.OutOfRange, record, tag, label, $"Record {record}: {tag} {label} is {v}; S-57 allows {check.Min} to {check.Max}.");
                    break;
                case ValueKind.Text when plan.Conforms && TextProblem(record, bytes, check.Domain, tag, label) is { } problem:
                    Problem(problem.Kind, record, tag, label, problem.Message);
                    break;
                case ValueKind.Count:
                    Count(tag, label, Unsigned(bytes));
                    break;
                case ValueKind.Declared:
                    Declare(label, Unsigned(bytes));
                    if (plan.Conforms && check.Codes.Length > 0 && !check.Codes.Contains((int)Unsigned(bytes)))
                        Problem(S58EncodingProblemKind.OutOfRange, record, tag, label, $"Record {record}: {tag} {label} is {Unsigned(bytes)}; an ENC takes {string.Join(", ", check.Codes)}.");
                    break;
                default:
                    break;
            }
        }

        private void Count(string tag, string label, long value)
        {
            if (tag == "VRID" && label == "RCNM")
            {
                _counts = value switch
                {
                    S58Cell.RcnmIsolatedNode => _counts with { IsolatedNodes = _counts.IsolatedNodes + 1 },
                    S58Cell.RcnmConnectedNode => _counts with { ConnectedNodes = _counts.ConnectedNodes + 1 },
                    S58Cell.RcnmEdge => _counts with { Edges = _counts.Edges + 1 },
                    140 => _counts with { Faces = _counts.Faces + 1 },
                    _ => _counts,
                };
            }
            else if (tag == "FRID" && label == "OBJL")
            {
                _counts = Category((int)value) switch
                {
                    S57ObjectClassCategory.Meta => _counts with { Meta = _counts.Meta + 1 },
                    S57ObjectClassCategory.Cartographic => _counts with { Cartographic = _counts.Cartographic + 1 },
                    S57ObjectClassCategory.Collection => _counts with { Collection = _counts.Collection + 1 },
                    _ => _counts with { Geo = _counts.Geo + 1 },
                };
            }
        }

        private void Declare(string label, long value)
        {
            var declared = Declared ?? new S58RecordCounts();
            Declared = label switch
            {
                "AALL" => Level(ref _attfLevel, value, declared),
                "NALL" => Level(ref _natfLevel, value, declared),
                "NOMR" => declared with { Meta = value },
                "NOCR" => declared with { Cartographic = value },
                "NOGR" => declared with { Geo = value },
                "NOLR" => declared with { Collection = value },
                "NOIN" => declared with { IsolatedNodes = value },
                "NOCN" => declared with { ConnectedNodes = value },
                "NOED" => declared with { Edges = value },
                "NOFA" => declared with { Faces = value },
                _ => declared,
            };

            static S58RecordCounts Level(ref int level, long value, S58RecordCounts declared)
            {
                level = (int)Math.Clamp(value, 0, 2);
                return declared;
            }
        }

        // The object catalogue of the file's product specification (DSID
        // PRSP, PSDN, PRED): IHO, inland ENC or AML.
        private static S57ObjectCatalogue Catalogue(FieldPlan plan, Iso8211FieldReader reader)
        {
            try
            {
                string Text(string label) => Array.IndexOf(plan.Names, label) is >= 0 and var i ? Ascii(reader.GetSubfieldBytes(0, i)) : string.Empty;
                long Number(string label) => Array.IndexOf(plan.Names, label) is >= 0 and var i ? Unsigned(reader.GetSubfieldBytes(0, i)) : 0;
                return S57ObjectCatalogue.For(new S57DataSetIdentification
                {
                    ProductSpecification = (int)Number("PRSP"),
                    ProductSpecificationDescription = Text("PSDN"),
                    ProductSpecificationEdition = Text("PRED"),
                    ApplicationProfile = (int)Number("PROF"),
                });
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IndexOutOfRangeException)
            {
                return S57ObjectCatalogue.Iho;
            }
        }

        // The object class's category: by its acronym's prefix (M_, C_, $;
        // the inland catalogue in EncDotNet.S57 files its lower-case m_nsys
        // as geo), else the catalogue's, else by its code's range (meta
        // 300–399, collections 400–499, cartographic 500–599).
        private S57ObjectClassCategory Category(int code)
        {
            if (_catalogue.TryGetObjectClass(code, out var objectClass))
            {
                var acronym = objectClass.Acronym;
                if (acronym.StartsWith("M_", StringComparison.OrdinalIgnoreCase)) return S57ObjectClassCategory.Meta;
                if (acronym.StartsWith("C_", StringComparison.OrdinalIgnoreCase)) return S57ObjectClassCategory.Collection;
                if (acronym.StartsWith('$')) return S57ObjectClassCategory.Cartographic;
                if (objectClass.Category != S57ObjectClassCategory.Unknown) return objectClass.Category;
            }
            return code switch
            {
                >= 300 and < 400 => S57ObjectClassCategory.Meta,
                >= 400 and < 500 => S57ObjectClassCategory.Collection,
                >= 500 and < 600 => S57ObjectClassCategory.Cartographic,
                _ => S57ObjectClassCategory.Geo,
            };
        }

        private static (S58EncodingProblemKind Kind, ValidationMessage Message)? TextProblem(int record, ReadOnlySpan<byte> bytes, S58TextDomain domain, string tag, string label)
        {
            switch (domain)
            {
                case S58TextDomain.BasicText:
                    // ATTV values may carry the delete character of an update.
                    var allowDelete = tag == "ATTV";
                    foreach (var b in bytes)
                    {
                        if (b is < 0x20 or > 0x7E && !(allowDelete && b == 0x7F))
                            return (S58EncodingProblemKind.Format, $"Record {record}: {tag} {label} holds byte 0x{b:X2}, which isn't basic text (lexical level 0).");
                    }
                    return null;
                case S58TextDomain.Date:
                    if (IsBlank(bytes)) return null;
                    if (bytes.Length != 8 || !IsDigits(bytes) || !IsDate(bytes))
                        return (S58EncodingProblemKind.Format, $"Record {record}: {tag} {label} is \"{Ascii(bytes)}\", which isn't a YYYYMMDD date.");
                    return null;
                case S58TextDomain.Real:
                    if (label == "STED" && IsBlank(bytes))
                        return (S58EncodingProblemKind.OutOfRange, $"Record {record}: {tag} {label} is blank; S-57 Ed 3.1 takes \"{S58EncodingSpec.S57Edition}\".");
                    if (!IsReal(bytes))
                        return (S58EncodingProblemKind.Format, $"Record {record}: {tag} {label} is \"{Ascii(bytes)}\", which isn't a real number.");
                    if (label == "STED" && Ascii(bytes).Trim() != S58EncodingSpec.S57Edition)
                        return (S58EncodingProblemKind.OutOfRange, $"Record {record}: {tag} {label} is \"{Ascii(bytes)}\"; S-57 Ed 3.1 takes \"{S58EncodingSpec.S57Edition}\".");
                    return null;
                default:
                    return null;
            }
        }

        private static bool IsBlank(ReadOnlySpan<byte> bytes)
        {
            foreach (var b in bytes)
            {
                if (b != 0x20) return false;
            }
            return true;
        }

        private static bool IsDigits(ReadOnlySpan<byte> bytes)
        {
            foreach (var b in bytes)
            {
                if (b is < (byte)'0' or > (byte)'9') return false;
            }
            return true;
        }

        private static bool IsDate(ReadOnlySpan<byte> bytes)
        {
            var month = (bytes[4] - '0') * 10 + bytes[5] - '0';
            var day = (bytes[6] - '0') * 10 + bytes[7] - '0';
            return month is >= 1 and <= 12 && day is >= 1 and <= 31;
        }

        // ISO 6093 NR2: optional spaces, an optional sign, digits with at
        // most one decimal point.
        private static bool IsReal(ReadOnlySpan<byte> bytes)
        {
            var digits = 0;
            var points = 0;
            var i = 0;
            while (i < bytes.Length && bytes[i] == ' ') i++;
            if (i < bytes.Length && bytes[i] is (byte)'+' or (byte)'-') i++;
            for (; i < bytes.Length; i++)
            {
                if (bytes[i] is >= (byte)'0' and <= (byte)'9') digits++;
                else if (bytes[i] == '.') points++;
                else return false;
            }
            return digits > 0 && points <= 1;
        }

        private static string Ascii(ReadOnlySpan<byte> bytes) => System.Text.Encoding.Latin1.GetString(bytes);

        private static long Unsigned(ReadOnlySpan<byte> bytes) => bytes.Length switch
        {
            1 => bytes[0],
            2 => BinaryPrimitives.ReadUInt16LittleEndian(bytes),
            4 => BinaryPrimitives.ReadUInt32LittleEndian(bytes),
            _ => -1,
        };

        // A systematic problem would repeat on every record: keep the first
        // few of each kind per subfield and count the rest.
        private const int RepeatLimit = 20;

        private void Problem(S58EncodingProblemKind kind, int record, string tag, string? label, ValidationMessage message)
        {
            var key = (kind, tag, label);
            _repeats.TryGetValue(key, out var seen);
            _repeats[key] = (seen.Count + 1, record);
            if (seen.Count < RepeatLimit) Problems.Add(new S58EncodingProblem(kind, record, tag, label, message));
        }

        public List<S58EncodingProblem> Finish()
        {
            foreach (var ((kind, tag, label), (count, last)) in _repeats.Where(r => r.Value.Count > RepeatLimit))
                Problems.Add(new S58EncodingProblem(kind, last, tag, label, label is null
                    ? (ValidationMessage)$"Record {last}: {tag} has the same problem in {count - RepeatLimit} more records, this one the last."
                    : $"Record {last}: {tag} {label} has the same problem in {count - RepeatLimit} more records, this one the last."));
            return Problems;
        }
    }

    private enum ValueKind { None, Coded, Ranged, Text, Count, Declared }

    private readonly record struct ValueCheck(ValueKind Kind, int[] Codes, long Min, long Max, S58TextDomain Domain)
    {
        public static ValueCheck For(string tag, string label)
        {
            var key = $"{tag}.{label}";
            if (tag == "DSSI") return new(ValueKind.Declared, S58EncodingSpec.CodedValues.GetValueOrDefault(key) ?? [], 0, 0, default);
            if (S58EncodingSpec.CodedValues.TryGetValue(key, out var codes)) return new(ValueKind.Coded, codes, 0, 0, default);
            if (S58EncodingSpec.Ranges.TryGetValue(key, out var range)) return new(ValueKind.Ranged, [], range.Min, range.Max, default);
            if (S58EncodingSpec.TextDomains.TryGetValue(key, out var domain)) return new(ValueKind.Text, [], 0, 0, domain);
            if (key is "VRID.RCNM" or "FRID.OBJL") return new(ValueKind.Count, [], 0, 0, default);
            return default;
        }
    }

    // How to check one field: its definition, whether its description
    // matches S-57's, and which subfields carry a value to check.
    private sealed class FieldPlan
    {
        public FieldPlan(Iso8211FieldDefinition definition, bool conforms)
        {
            Definition = definition;
            Conforms = conforms;
            Subfields = [.. definition.SubfieldDefinitions.Select(s => s.Format)];
            Names = [.. definition.SubfieldDefinitions.Select(s => s.Name)];
            Checks = [.. Names.Select(n => ValueCheck.For(definition.Tag, n))];
            NeedsValues = Checks.Any(c => c.Kind != ValueKind.None);
            IsFixed = Subfields.All(s => s.IsFixedWidth && s.ByteSize > 0);
            FixedSize = IsFixed ? Subfields.Sum(s => s.ByteSize) : 0;
            Offsets = new int[Subfields.Length];
            for (var i = 1; i < Subfields.Length; i++) Offsets[i] = Offsets[i - 1] + Subfields[i - 1].ByteSize;
            IsArray = definition.DataStructureCode is Iso8211DataStructureCode.Array or Iso8211DataStructureCode.ConcatenatedArray;
        }

        public Iso8211FieldDefinition Definition { get; }
        public bool Conforms { get; }
        public Iso8211SubfieldFormat[] Subfields { get; }
        public string[] Names { get; }
        public ValueCheck[] Checks { get; }
        public bool NeedsValues { get; }
        public bool IsFixed { get; }
        public int FixedSize { get; }
        public int[] Offsets { get; }
        public bool IsArray { get; }
    }
}

/// <summary>A data record of an <see cref="S58EncodedFile"/>.</summary>
/// <param name="Number">The record's position among the file's data records, from 1.</param>
/// <param name="Tags">The record's field tags in order, starting with the record identifier field <c>0001</c>.</param>
public sealed record S58EncodedRecord(int Number, IReadOnlyList<string> Tags)
{
    /// <summary>The record's first field after <c>0001</c>, which says what the record is (DSID, DSPM, VRID or FRID).</summary>
    public string? Kind => Tags.FirstOrDefault(t => t != "0001");
}

/// <summary>A field the data descriptive record of an <see cref="S58EncodedFile"/> describes.</summary>
/// <param name="Tag">The field tag.</param>
/// <param name="Subfields">The field's subfields with their formats; empty for an elementary field such as <c>0001</c>.</param>
public sealed record S58FieldDescription(string Tag, IReadOnlyList<S58SubfieldDescription> Subfields)
{
    /// <summary>Describes an ISO 8211 field definition.</summary>
    internal static S58FieldDescription From(Iso8211FieldDefinition definition)
        => new(definition.Tag, [.. definition.SubfieldDefinitions.Select(s => new S58SubfieldDescription(s.Name, Format(s.Format)))]);

    /// <summary>
    /// Writes an ISO 8211 subfield format the way S-57 Part 3 §7.2.2.1 does:
    /// <c>A</c>, <c>A(8)</c>, <c>I(5)</c>, <c>R(4)</c>, <c>B(40)</c>, or
    /// <c>b</c> plus the type (1 unsigned, 2 signed) and byte width.
    /// </summary>
    internal static string Format(Iso8211SubfieldFormat format) => format.FormatType switch
    {
        Iso8211SubfieldFormatType.CharacterData => Extent("A", format),
        Iso8211SubfieldFormatType.Integer => Extent("I", format),
        Iso8211SubfieldFormatType.Real => Extent("R", format),
        Iso8211SubfieldFormatType.BitString => $"B({format.ByteSize * 8})",
        Iso8211SubfieldFormatType.UnsignedInteger => $"b1{format.ByteSize}",
        Iso8211SubfieldFormatType.SignedInteger => $"b2{format.ByteSize}",
        Iso8211SubfieldFormatType.FloatingPoint => $"b4{format.ByteSize}",
        _ => format.ToString(),
    };

    private static string Extent(string letter, Iso8211SubfieldFormat format)
        => format.IsVariableLength ? letter : $"{letter}({format.Width})";
}

/// <summary>A subfield of an <see cref="S58FieldDescription"/>.</summary>
/// <param name="Label">The subfield label, such as <c>RCNM</c>.</param>
/// <param name="Format">The format, written as S-57 Part 3 §7.2.2.1 does (<c>b11</c>, <c>A</c>, <c>A(8)</c>).</param>
public sealed record S58SubfieldDescription(string Label, string Format);

/// <summary>
/// The number of records of each kind in an S-57 data set file, as the DSSI
/// field counts them (S-57 Part 3 §7.3.1.2).
/// </summary>
public sealed record S58RecordCounts
{
    /// <summary>Meta feature records (<c>NOMR</c>).</summary>
    public long Meta { get; init; }

    /// <summary>Cartographic feature records (<c>NOCR</c>).</summary>
    public long Cartographic { get; init; }

    /// <summary>Geo feature records (<c>NOGR</c>).</summary>
    public long Geo { get; init; }

    /// <summary>Collection feature records (<c>NOLR</c>).</summary>
    public long Collection { get; init; }

    /// <summary>Isolated node records (<c>NOIN</c>).</summary>
    public long IsolatedNodes { get; init; }

    /// <summary>Connected node records (<c>NOCN</c>).</summary>
    public long ConnectedNodes { get; init; }

    /// <summary>Edge records (<c>NOED</c>).</summary>
    public long Edges { get; init; }

    /// <summary>Face records (<c>NOFA</c>).</summary>
    public long Faces { get; init; }
}

/// <summary>What an <see cref="S58EncodingProblem"/> is about.</summary>
public enum S58EncodingProblemKind
{
    /// <summary>A coded subfield holds a value S-57 Part 3 doesn't allow (S-58 check 26a).</summary>
    OutOfRange,

    /// <summary>A character subfield's content isn't in its S-57 domain (S-58 check 27).</summary>
    Format,

    /// <summary>A field's bytes don't split into the subfields its DDR description gives (S-58 check 27).</summary>
    Framing,

    /// <summary>A unit or field terminator isn't at the field's lexical level (S-58 check 520f).</summary>
    Terminator,
}

/// <summary>A subfield or terminator of an <see cref="S58EncodedFile"/> that breaks S-57 Part 3's encoding rules.</summary>
/// <param name="Kind">What is wrong.</param>
/// <param name="Record">The data record's number, from 1.</param>
/// <param name="Tag">The field tag.</param>
/// <param name="Label">The subfield label, or <see langword="null"/> for the whole field.</param>
/// <param name="Message">What is wrong, as a whole sentence that names the record and the subfield.</param>
public sealed record S58EncodingProblem(S58EncodingProblemKind Kind, int Record, string Tag, string? Label, ValidationMessage Message);
