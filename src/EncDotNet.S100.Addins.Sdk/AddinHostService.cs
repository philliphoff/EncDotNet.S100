using EncDotNet.S100.Addins.Protocol.V1;
using Grpc.Core;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using HealthCheckStatus = Microsoft.Extensions.Diagnostics.HealthChecks.HealthStatus;
using HealthStatus = EncDotNet.S100.Addins.Protocol.V1.HealthStatus;

namespace EncDotNet.S100.Addins.Sdk;

/// <summary>The <c>AddinHost</c> lifecycle service every add-in serves.</summary>
internal sealed class AddinHostService(
    AddinManifest manifest,
    AddinConfigValidator configValidator,
    HealthCheckService healthChecks,
    IHostApplicationLifetime lifetime) : AddinHost.AddinHostBase
{
    public override Task<AddinManifest> GetManifest(GetManifestRequest request, ServerCallContext context) =>
        Task.FromResult(manifest);

    public override Task<ValidateConfigResponse> ValidateConfig(ValidateConfigRequest request, ServerCallContext context)
    {
        var errors = configValidator.Validate(request.Config);
        var response = new ValidateConfigResponse { IsValid = errors.Count == 0 };
        response.Errors.AddRange(errors);
        return Task.FromResult(response);
    }

    public override async Task<HealthStatus> CheckHealth(CheckHealthRequest request, ServerCallContext context)
    {
        var report = await healthChecks.CheckHealthAsync(context.CancellationToken).ConfigureAwait(false);
        return new HealthStatus
        {
            Status = report.Status switch
            {
                HealthCheckStatus.Healthy => ServingStatus.Serving,
                HealthCheckStatus.Degraded => ServingStatus.Degraded,
                _ => ServingStatus.NotServing,
            },
            Message = MessageOf(report),
        };
    }

    public override Task<ShutdownResponse> Shutdown(ShutdownRequest request, ServerCallContext context)
    {
        // Answer first: stopping closes the connection, and the answer could be lost with it.
        context.GetHttpContext().Response.OnCompleted(() =>
        {
            lifetime.StopApplication();
            return Task.CompletedTask;
        });
        return Task.FromResult(new ShutdownResponse());
    }

    // The description of the worst check, or OK when every check is healthy.
    private static string MessageOf(HealthReport report)
    {
        if (report.Status == HealthCheckStatus.Healthy)
        {
            return "OK";
        }

        var worst = report.Entries
            .Where(entry => entry.Value.Status == report.Status)
            .Select(entry => entry.Value.Description ?? entry.Value.Exception?.Message ?? entry.Key)
            .FirstOrDefault();
        return worst ?? report.Status.ToString();
    }
}
