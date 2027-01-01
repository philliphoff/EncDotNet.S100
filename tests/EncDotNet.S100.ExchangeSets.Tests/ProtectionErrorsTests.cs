using System.Globalization;
using System.Text.RegularExpressions;
using EncDotNet.S100.ExchangeSets.Protection;

namespace EncDotNet.S100.ExchangeSets.Tests;

/// <summary>The codes of <see cref="ProtectionErrors"/>, which are fixed, and their entries in docs/error-codes.md.</summary>
public class ProtectionErrorsTests
{
    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de");

    [Fact]
    public void Each_failure_keeps_its_code()
    {
        // People search for these, so a change here breaks their notes and links.
        Assert.Equal(
            new Dictionary<ProtectionFailure, string>
            {
                [ProtectionFailure.PermitMissing] = "SND2102",
                [ProtectionFailure.PermitInvalid] = "SND2103",
                [ProtectionFailure.PermitUntrusted] = "SND2104",
                [ProtectionFailure.PermitExpired] = "SND2105",
                [ProtectionFailure.PermitNotApplicable] = "SND2106",
                [ProtectionFailure.PermitForAnotherSystem] = "SND2107",
                [ProtectionFailure.WrongKey] = "SND2108",
                [ProtectionFailure.DataCorrupt] = "SND2109",
            },
            Enum.GetValues<ProtectionFailure>().ToDictionary(f => f, f => ProtectionErrors.Of(f).Id));
        Assert.Equal("SND2101", ProtectionErrors.HardwareIdMissing.Id);
        Assert.Equal(Enumerable.Range(2101, 9).Select(n => $"SND{n}"), ProtectionErrors.All.Select(c => c.Id));
    }

    [Fact]
    public void The_help_page_explains_every_code_with_its_text()
    {
        var page = File.ReadAllText(Path.Combine(RepositoryRoot(), "docs", "error-codes.md")).ReplaceLineEndings("\n");
        var entries = Regex.Matches(page, @"^### (SND2\d{3})\n\n\*\*(.+?)\*\*\n\n(.+?)(?=\n#|\z)", RegexOptions.Multiline | RegexOptions.Singleline)
            .Select(m => (Code: m.Groups[1].Value, Text: m.Groups[2].Value, Help: m.Groups[3].Value))
            .ToList();

        Assert.Equal(ProtectionErrors.All.Select(c => (c.Id, c.Message)), entries.Select(e => (e.Code, e.Text)));
        Assert.All(entries, e =>
        {
            Assert.Contains("**Cause:**", e.Help, StringComparison.Ordinal);
            Assert.Contains("**Fix", e.Help, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void The_text_is_English_unless_a_language_is_asked_for()
    {
        var before = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = German;
        try
        {
            Assert.Equal("There's no permit for this data.", ProtectionErrors.PermitMissing.Message);
            Assert.StartsWith(
                "SND2109: Protected dataset 'A.000' is damaged",
                new DatasetDecryptionException("A.000", ProtectionFailure.DataCorrupt, null).Message,
                StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }

        Assert.NotEqual(ProtectionErrors.PermitMissing.Message, ProtectionErrors.PermitMissing.GetMessage(German));
        // A language SoundCharts isn't translated to.
        Assert.Equal(ProtectionErrors.PermitMissing.Message, ProtectionErrors.PermitMissing.GetMessage(CultureInfo.GetCultureInfo("is")));
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "EncDotNet.S100.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("No EncDotNet.S100.slnx above the test output.");
    }
}
