using System.Globalization;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Updates;
using EncDotNet.S100.Core.Scheduling;

// The CLI is a batch host: chart portrayal and raster jobs may use every core.
WorkScheduler.ConfigureShared(WorkSchedulerOptions.ForBatch());

// For threads that don't take the command's culture, such as `s100 mcp serve`'s.
CultureInfo.DefaultThreadCurrentUICulture = CliRunner.OutputLanguage;

var version = CliVersionInfo.FromAssembly(typeof(CliApp).Assembly);
using var httpClient = new HttpClient
{
    Timeout = TimeSpan.FromSeconds(3),
};
ICliUpdateChecker updateChecker = DisabledCliUpdateChecker.IsDisabledBy(
        Environment.GetEnvironmentVariable(DisabledCliUpdateChecker.EnvironmentVariable))
    ? DisabledCliUpdateChecker.Instance
    : new CliUpdateChecker(
        version,
        new GitHubReleaseClient(httpClient),
        new JsonCliUpdateCache(JsonCliUpdateCache.DefaultPath),
        TimeProvider.System);

return await CliRunner.RunAsync(args, version, updateChecker, Console.Error);
