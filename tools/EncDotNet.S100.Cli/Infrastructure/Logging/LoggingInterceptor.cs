using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Infrastructure.Logging;

/// <summary>
/// Creates each command's loggers from its <see cref="CliSettings"/> before
/// it runs, then calls the inner interceptor. A bad level or format ends the
/// run with an error, as a failed settings validation does.
/// </summary>
/// <param name="inner">The next interceptor, if any.</param>
/// <param name="environment">Reads an environment variable; <see langword="null"/> for the process's.</param>
/// <param name="telemetry">Exports the log too, when the environment asks for it.</param>
internal sealed class LoggingInterceptor(
    ICommandInterceptor? inner = null,
    Func<string, string?>? environment = null,
    CliTelemetry? telemetry = null) : ICommandInterceptor
{
    /// <inheritdoc/>
    public void Intercept(CommandContext context, CommandSettings settings)
    {
        if (settings is CliSettings cli)
        {
            var options = LogOptions.Create(
                cli.LogDestination,
                cli.LogLevels,
                cli.Verbose || cli is IDebugSettings { Debug: true },
                cli.LogFormat,
                environment);
            var loggers = CliLoggerFactory.Create(
                options, cli.LogDestination, telemetry is { ExportsLogs: true } ? telemetry.AddLogExport : null);
            telemetry?.FlushOnDispose(loggers);
            CliLog.Use(loggers);
        }

        inner?.Intercept(context, settings);
    }

    /// <inheritdoc/>
    public void InterceptResult(CommandContext context, CommandSettings settings, ref int result) =>
        inner?.InterceptResult(context, settings, ref result);
}
