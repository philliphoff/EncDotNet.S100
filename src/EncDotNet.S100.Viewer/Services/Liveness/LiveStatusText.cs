using System.Globalization;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.Sonar;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Services.Liveness;

/// <summary>One reason the situation shown isn't happening now, in full.</summary>
/// <param name="Title">What isn't live, e.g. "AIS: Harbour recording".</param>
/// <param name="Text">How it isn't.</param>
internal sealed record NotLiveReason(string Title, string Text);

/// <summary>The words for what isn't live.</summary>
internal static class LiveStatusText
{
    /// <summary>The reasons in a few words each, e.g. "Clock stopped", "AIS simulated". A reason several inputs share is given once.</summary>
    /// <param name="status">The state.</param>
    public static IReadOnlyList<string> Short(LiveStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        var texts = new List<string>();
        if (!status.Clock.IsRealTime)
        {
            texts.Add(status.Clock.IsPaused
                ? Strings.NotLive_ClockStopped
                : status.Clock.Rate != 1
                    ? string.Format(CultureInfo.CurrentCulture, Strings.NotLive_ClockRateFormat, status.Clock.Rate)
                    : Strings.NotLive_ClockMoved);
        }

        texts.AddRange(status.NotLiveSources.Select(Short).Distinct());
        return texts;
    }

    /// <summary>The reasons in full, one for the clock and one for each source.</summary>
    /// <param name="status">The state.</param>
    /// <param name="format">How times are shown.</param>
    public static IReadOnlyList<NotLiveReason> Reasons(LiveStatus status, TimeFormat format)
    {
        ArgumentNullException.ThrowIfNull(status);
        var reasons = new List<NotLiveReason>();
        if (!status.Clock.IsRealTime)
            reasons.Add(new NotLiveReason(Strings.NotLive_ClockTitle, Clock(status.Clock, format)));
        reasons.AddRange(status.NotLiveSources.Select(static s => new NotLiveReason(Title(s), Description(s))));
        return reasons;
    }

    private static string Clock(LiveClock clock, TimeFormat format)
    {
        var culture = CultureInfo.CurrentCulture;
        if (clock.IsPaused)
            return string.Format(culture, Strings.NotLive_ClockStoppedFormat, TimeFormatting.Format(clock.Now.UtcDateTime, format));
        if (clock.Rate != 1)
            return string.Format(culture, Strings.NotLive_ClockRateDetailFormat, clock.Rate);
        return clock.Offset.Duration() < TimeSpan.FromMinutes(1)
            ? Strings.NotLive_ClockMovedSlightly
            : string.Format(culture, Strings.NotLive_ClockMovedFormat, MapTimeViewModel.FormatOffset(clock.Offset));
    }

    private static string Short(LiveSource source) => (source.Role, source.Kind) switch
    {
        (LiveSourceRole.Ais, DynamicSourceKind.Simulated) => Strings.NotLive_AisSimulated,
        (LiveSourceRole.Ais, _) => Strings.NotLive_AisReplayed,
        (LiveSourceRole.OwnShip, DynamicSourceKind.Simulated) => Strings.NotLive_OwnShipSimulated,
        (LiveSourceRole.OwnShip, _) => Strings.NotLive_OwnShipReplayed,
        (_, DynamicSourceKind.Simulated) => Strings.NotLive_SonarSimulated,
        _ => Strings.NotLive_SonarReplayed,
    };

    private static string Title(LiveSource source) => source.Name is not { } name
        ? Strings.NotLive_OwnShipTitle
        : string.Format(
            CultureInfo.CurrentCulture,
            source.Role switch
            {
                LiveSourceRole.Ais => Strings.NotLive_AisTitleFormat,
                LiveSourceRole.OwnShip => Strings.NotLive_OwnShipTitleFormat,
                _ => Strings.NotLive_SonarTitleFormat,
            },
            name);

    private static string Description(LiveSource source) => (source.Role switch
    {
        LiveSourceRole.Ais => InputKindText.AisDescription(source.Kind),
        LiveSourceRole.OwnShip => InputKindText.PositionDescription(source.Kind),
        _ => SonarText.NotLive(source.Kind),
    }) ?? string.Empty;
}
