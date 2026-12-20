using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Logs the add-in's process ID, then takes 30 seconds to stop, whatever it's
/// told: an add-in the host has to end itself.
/// </summary>
internal sealed class SlowStop(ILogger<SlowStop> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Sample add-in process {ProcessId}, slow to stop.", Environment.ProcessId);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.Delay(TimeSpan.FromSeconds(30), CancellationToken.None);
}
