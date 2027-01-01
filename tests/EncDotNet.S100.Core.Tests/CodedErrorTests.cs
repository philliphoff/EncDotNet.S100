using System.Globalization;
using System.Reflection;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Tests.Shared;

namespace EncDotNet.S100.Core.Tests;

/// <summary>The codes of <see cref="FileErrors"/>, which are fixed, their help entries, and which one an exception gets.</summary>
public class CodedErrorTests
{
    [Fact]
    public void The_codes_keep_their_numbers()
    {
        // People search for these, so a change here breaks their notes and links.
        Assert.Equal(
            [.. Enumerable.Range(1001, 13).Select(n => $"SND{n}"), "SND9001"],
            FileErrors.All.Select(c => c.Id));
        Assert.Equal(
            ["SND1001", "SND1002", "SND1003", "SND1004", "SND1005", "SND1006", "SND1007", "SND1008", "SND1009", "SND1010", "SND1011", "SND1012", "SND1013", "SND9001"],
            new[]
            {
                FileErrors.NotFound, FileErrors.AccessDenied, FileErrors.ReadWriteFailed, FileErrors.Damaged, FileErrors.SchemaInvalid,
                FileErrors.FeatureNotSupported, FileErrors.NotSupported, FileErrors.TypeUnrecognized, FileErrors.CatalogueMissing,
                FileErrors.NoDatasets, FileErrors.RouteUnrecognized, FileErrors.RouteVersionNotSupported, FileErrors.RouteTooShort,
                FileErrors.Unexpected,
            }.Select(c => c.Id));
    }

    [Fact]
    public void The_help_page_explains_every_code_with_its_text()
    {
        HelpPage.AssertExplains("SND1", FileErrors.All.Where(c => c != FileErrors.Unexpected));
        HelpPage.AssertExplains("SND9", [FileErrors.Unexpected]);
    }

    [Theory]
    [InlineData(typeof(FileNotFoundException), "SND1001")]
    [InlineData(typeof(DirectoryNotFoundException), "SND1001")]
    [InlineData(typeof(UnauthorizedAccessException), "SND1002")]
    [InlineData(typeof(IOException), "SND1003")]
    [InlineData(typeof(InvalidDataException), "SND1004")]
    [InlineData(typeof(EndOfStreamException), "SND1004")]
    [InlineData(typeof(FormatException), "SND1004")]
    [InlineData(typeof(NotSupportedException), "SND1007")]
    [InlineData(typeof(InvalidOperationException), "SND9001")]
    public void The_kind_of_exception_gives_the_code(Type type, string code)
    {
        var exception = (Exception)Activator.CreateInstance(type, "the reason")!;

        var error = CodedError.From(new TargetInvocationException(exception));

        Assert.Equal(code, error.Code.Id);
        if (code != "SND9001")
            Assert.Equal("the reason", error.Detail);
    }

    [Fact]
    public void The_innermost_coded_exception_wins()
    {
        var schema = new S100DatasetSchemaException("S-104", "test.h5", "/Group_F", "code", specReference: null, "missing", new InvalidDataException("bad bytes"));
        var outer = new S100DatasetNotSupportedException("S-104", "test.h5", "feature", specReference: null, "not supported", schema);

        var error = CodedError.From(new InvalidOperationException("load failed", outer));

        Assert.Same(FileErrors.SchemaInvalid, error.Code);
        Assert.Equal("This S-104 file is missing or has an invalid 'code' at '/Group_F'.", error.Message);
        Assert.Equal("SND1005: missing", error.ToString());
        Assert.Null(error.Detail);
    }

    [Fact]
    public void The_English_line_starts_with_the_code_and_cant_be_broken_by_a_damaged_file()
    {
        // A random file named .000 fails in the ISO 8211 reader like this.
        var damaged = new InvalidDataException("Invalid numeric character '\u000B' at position 0.");

        Assert.Equal(
            "SND1004: The file is damaged or isn't in the format its name suggests. (Invalid numeric character 'U+000B' at position 0.)",
            CodedError.From(damaged).ToString());
        Assert.Equal("SND1003: disk on fire", CodedError.From(new IOException("disk on fire")).ToString());
        Assert.Equal("SND9001: boom", CodedError.From(new InvalidOperationException("boom")).ToString());
        Assert.Equal("SND1008: Unrecognized file type: .xyz", new CodedError(FileErrors.TypeUnrecognized, ".xyz").ToString());
    }

    [Fact]
    public void The_text_is_English_unless_a_language_is_asked_for()
    {
        var error = CodedError.From(new S100DatasetNotSupportedException("S-104", file: null, "data coding format 8", specReference: null, "not supported"));
        var before = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de");
        try
        {
            Assert.Equal("S-104 dataset uses data coding format 8, which is not yet supported.", error.Message);
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }

        var german = error.GetMessage(CultureInfo.GetCultureInfo("de"));
        Assert.NotEqual(error.Message, german);
        Assert.Contains("data coding format 8", german, StringComparison.Ordinal);
    }
}
