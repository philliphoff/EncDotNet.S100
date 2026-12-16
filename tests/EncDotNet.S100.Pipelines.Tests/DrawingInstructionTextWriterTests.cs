using System.Globalization;
using System.Reflection;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Pipelines.Vector;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// <see cref="DrawingInstructionTextWriter"/>: one line per instruction, only
/// non-default fields, stable formatting, and every property of every
/// instruction type reaches the text (so a snapshot can't miss a change).
/// </summary>
public sealed class DrawingInstructionTextWriterTests
{
    [Fact]
    public void A_default_instruction_writes_only_its_kind_and_feature()
    {
        Assert.Equal("Point \"f1\"", DrawingInstructionTextWriter.Format(new PointInstruction { FeatureReference = "f1" }));
        Assert.Equal("Line \"f1\"", DrawingInstructionTextWriter.Format(new LineInstruction { FeatureReference = "f1" }));
        Assert.Equal("Area \"f1\"", DrawingInstructionTextWriter.Format(new AreaInstruction { FeatureReference = "f1" }));
        Assert.Equal("Text \"f1\" text=\"\"", DrawingInstructionTextWriter.Format(new TextInstruction { FeatureReference = "f1", Text = "" }));
    }

    [Fact]
    public void Fields_are_written_in_a_fixed_order_with_invariant_numbers()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var point = new PointInstruction
            {
                FeatureReference = "f1",
                ViewingGroup = 27010,
                AdditionalViewingGroups = [90020, 90021],
                DrawingPriority = 7,
                ScaleMinimum = 22000,
                SymbolReference = "BOYLAT01",
                Rotation = 45.5,
                CoordinateOverride = new GeoPosition(50.5, -1.25),
                AlertReference = new PortrayalAlertReference("ProhAre", 53023),
            };

            Assert.Equal(
                "Point \"f1\" vg=27010 vgMore=\"90020,90021\" priority=7 scaleMin=22000 alert=\"ProhAre\",53023, " +
                "symbol=\"BOYLAT01\" rotation=45.5 at=50.5,-1.25",
                DrawingInstructionTextWriter.Format(point));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void Numbers_differing_only_in_the_last_digit_write_the_same_text()
    {
        // Seen on Windows Arm64: a light-sector arc point one ulp away from x64.
        static string Write(double lat, double lon) => DrawingInstructionTextWriter.Format(
            new PointInstruction { FeatureReference = "f1", CoordinateOverride = new GeoPosition(lat, lon) });

        Assert.Equal(Write(36.92514543142512, -76.00621711470241), Write(36.925145431425115, -76.0062171147024));
        Assert.Equal("Point \"f1\" at=36.9251454314,-76.0062171147", Write(36.92514543142512, -76.00621711470241));
        Assert.Equal("Point \"f1\" at=0,0", Write(-1e-12, 0));
    }

    [Fact]
    public void Strings_are_quoted_and_escaped_on_one_line()
    {
        var text = new TextInstruction { FeatureReference = "a\"b", Text = "line1\nline2\t\\ \u0001" };

        Assert.Equal(
            "Text \"a\\\"b\" text=\"line1\\nline2\\t\\\\ \\u0001\"",
            DrawingInstructionTextWriter.Format(text));
    }

    [Fact]
    public void Time_intervals_are_written_with_their_bounds()
    {
        var area = new AreaInstruction
        {
            FeatureReference = "f1",
            TimeValid =
            [
                new PortrayalTimeInterval(PortrayalTimeKind.Date, "----03--", "----10--", TimeIntervalClosure.ClosedInterval),
                new PortrayalTimeInterval(PortrayalTimeKind.DateTime, null, "20131130T120000Z", TimeIntervalClosure.LtSemiInterval),
            ],
        };

        Assert.Equal(
            "Area \"f1\" time=[Date,ClosedInterval,\"----03--\",\"----10--\";DateTime,LtSemiInterval,,\"20131130T120000Z\"]",
            DrawingInstructionTextWriter.Format(area));
    }

    [Fact]
    public void Write_keeps_list_order_one_line_each()
    {
        DrawingInstruction[] list =
        [
            new LineInstruction { FeatureReference = "b", LineColor = "CHBLK", LineWidth = 0.32 },
            new AreaInstruction { FeatureReference = "a", FillColor = "DEPVS" },
        ];

        Assert.Equal(
            "Line \"b\" width=0.32 color=\"CHBLK\"\nArea \"a\" color=\"DEPVS\"\n",
            DrawingInstructionTextWriter.Write(list));
    }

    public static TheoryData<string, string> InstructionProperties
    {
        get
        {
            var data = new TheoryData<string, string>();
            foreach (var type in InstructionTypes)
            {
                foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
                {
                    if (property.Name != nameof(DrawingInstruction.FeatureReference))
                    {
                        data.Add(type.Name, property.Name);
                    }
                }
            }

            return data;
        }
    }

    /// <summary>
    /// Every public property changes the line when it is set away from its
    /// default, so a property added later without updating the writer fails here.
    /// </summary>
    [Theory]
    [MemberData(nameof(InstructionProperties))]
    public void Every_property_reaches_the_text(string typeName, string propertyName)
    {
        var type = InstructionTypes.Single(t => t.Name == typeName);
        var property = type.GetProperty(propertyName) ?? throw new InvalidOperationException(propertyName);

        var baseline = Create(type);
        var changed = Create(type);
        property.SetValue(changed, NonDefault(property, property.GetValue(changed)));

        Assert.NotEqual(DrawingInstructionTextWriter.Format(baseline), DrawingInstructionTextWriter.Format(changed));
    }

    private static readonly Type[] InstructionTypes =
        [typeof(PointInstruction), typeof(LineInstruction), typeof(AreaInstruction), typeof(TextInstruction)];

    private static DrawingInstruction Create(Type type)
    {
        var instance = (DrawingInstruction)(Activator.CreateInstance(type) ?? throw new InvalidOperationException(type.Name));
        type.GetProperty(nameof(DrawingInstruction.FeatureReference))?.SetValue(instance, "f1");
        type.GetProperty(nameof(TextInstruction.Text))?.SetValue(instance, "t");
        return instance;
    }

    private static object NonDefault(PropertyInfo property, object? current)
    {
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        if (type.IsEnum)
        {
            var values = Enum.GetValues(type);
            foreach (var value in values)
            {
                if (!value.Equals(current))
                {
                    return value;
                }
            }
        }

        return type switch
        {
            _ when type == typeof(string) => "X" + current,
            _ when type == typeof(int) => (current is int i ? i : 0) + 1,
            _ when type == typeof(double) => (current is double d ? d : 0) + 1.5,
            _ when type == typeof(bool) => !(current is bool b && b),
            _ when type == typeof(GeoPosition) => new GeoPosition(1, 2),
            _ when type == typeof(IReadOnlyList<int>) => new[] { 7 },
            _ when type == typeof(IReadOnlyList<GeoPosition>) => new[] { new GeoPosition(1, 2) },
            _ when type == typeof(IReadOnlyList<(double, double)>) => new[] { (1.0, 2.0) },
            _ when type == typeof(IReadOnlyList<PortrayalTimeInterval>) =>
                new[] { new PortrayalTimeInterval(PortrayalTimeKind.Date, "----03--", null, TimeIntervalClosure.GeSemiInterval) },
            _ when type == typeof(PortrayalAlertReference) => new PortrayalAlertReference("NavHazard"),
            _ => throw new InvalidOperationException(
                $"No sample value for {property.DeclaringType?.Name}.{property.Name} ({property.PropertyType}); add one here and to the writer."),
        };
    }
}
