using System.Text.RegularExpressions;
using EncDotNet.S100.Core;

namespace EncDotNet.S100.Tests.Shared;

/// <summary>Checks that <c>docs/error-codes.md</c> explains a library's codes. Shared by the test projects that have codes.</summary>
internal static class HelpPage
{
    /// <summary>Asserts that the page's entries whose code starts with <paramref name="prefix"/> are exactly <paramref name="codes"/>, in order.</summary>
    /// <param name="prefix">Such as <c>SND30</c>.</param>
    /// <param name="codes">The codes.</param>
    public static void AssertExplains(string prefix, IEnumerable<ErrorCode> codes)
    {
        var page = File.ReadAllText(Path.Combine(RepositoryRoot(), "docs", "error-codes.md")).ReplaceLineEndings("\n");
        var entries = Regex.Matches(page, @"^### (SND\d{4})\n\n\*\*(.+?)\*\*\n\n(.+?)(?=\n#|\z)", RegexOptions.Multiline | RegexOptions.Singleline)
            .Select(m => (Code: m.Groups[1].Value, Text: m.Groups[2].Value.Replace('\n', ' '), Help: m.Groups[3].Value))
            .Where(e => e.Code.StartsWith(prefix, StringComparison.Ordinal))
            .ToList();
        var expected = codes.ToList();

        Assert.Equal(expected.Select(c => c.Id), entries.Select(e => e.Code));
        foreach (var (code, entry) in expected.Zip(entries))
        {
            // The page has an example in place of each {0}.
            Assert.Matches("^" + Regex.Replace(Regex.Escape(code.Message), @"\\\{\d}", ".+") + "$", entry.Text);
            Assert.Contains("**Cause:**", entry.Help, StringComparison.Ordinal);
            Assert.Contains("**Fix", entry.Help, StringComparison.Ordinal);
        }
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "EncDotNet.S100.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("No EncDotNet.S100.slnx above the test output.");
    }
}
