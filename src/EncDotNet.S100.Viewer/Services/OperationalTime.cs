using EncDotNet.S100.Timing;
using Microsoft.Extensions.DependencyInjection;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>SoundCharts' two kinds of time, and how a service gets the right one.</summary>
/// <remarks>
/// <para>
/// <b>Operational time</b> is when the situation shown is happening: vessels,
/// alerts, own ship, routes, forecasts and warnings in force. It can be moved,
/// paused and run faster through <see cref="AdjustableTimeProvider"/>. Get it
/// with <see cref="GetOperationalTime"/>.
/// </para>
/// <para>
/// <b>Real time</b> is the registered <see cref="TimeProvider"/>. Use it for
/// certificates and keys, downloads and updates, logs, notifications and UI
/// delays: moving the operational clock must never make an expired certificate
/// look valid.
/// </para>
/// <para>The Timeline's view time is neither: it's the time the map shows, not now.</para>
/// </remarks>
internal static class OperationalTime
{
    /// <summary>Registers both clocks. Operational time is the real time until something adjusts it.</summary>
    /// <param name="services">SoundCharts' services.</param>
    public static IServiceCollection AddClocks(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton(sp => new AdjustableTimeProvider(sp.GetRequiredService<TimeProvider>()));
        return services;
    }

    /// <summary>The clock for what follows the situation shown.</summary>
    /// <param name="services">SoundCharts' services.</param>
    public static TimeProvider GetOperationalTime(this IServiceProvider services) =>
        services.GetRequiredService<AdjustableTimeProvider>();
}
