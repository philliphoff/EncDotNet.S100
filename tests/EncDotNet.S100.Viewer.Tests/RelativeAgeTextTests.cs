using System.Globalization;
using EncDotNet.S100.Viewer.Services.Sources;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>Ages say "ago" once: a live feed's sentence adds it, the About dialog's doesn't.</summary>
public sealed class RelativeAgeTextTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 27, 12, 0, 0, TimeSpan.Zero);
    private readonly CultureInfo _culture = CultureInfo.CurrentCulture;

    public RelativeAgeTextTests() => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");

    public void Dispose() => CultureInfo.CurrentCulture = _culture;

    [Theory]
    [InlineData(4, "Live · updated 4 min ago")]
    [InlineData(180, "Live · updated 3 h ago")]
    [InlineData(2880, "Live · updated 2 d ago")]
    public void LiveFeed_SaysAgoOnce(int minutes, string expected) =>
        Assert.Equal(expected, SourceStatus.Evaluate(SourceRunState.Running, null, Now.AddMinutes(-minutes), null, Now).Text);

    [Theory]
    [InlineData(1, "1 minute ago")]
    [InlineData(180, "3 h ago")]
    [InlineData(2880, "2 days ago")]
    public void About_SaysAgo(int minutes, string expected) =>
        Assert.Equal(expected, AboutDialogViewModel.RelativeTime(TimeSpan.FromMinutes(minutes)));
}
