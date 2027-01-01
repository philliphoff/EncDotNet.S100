using System.Globalization;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using EncDotNet.S100.Cli.Infrastructure.Updates;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// Runs the command application and appends a bounded update notification.
/// </summary>
internal static class CliRunner
{
    internal static readonly TimeSpan UpdateCompletionGracePeriod = TimeSpan.FromSeconds(1);

    /// <summary>The language of everything the CLI prints, on any system.</summary>
    internal static CultureInfo OutputLanguage { get; } = CultureInfo.GetCultureInfo("en");

    public static async Task<int> RunAsync(
        string[] args,
        CliVersionInfo version,
        ICliUpdateChecker updateChecker,
        TextWriter standardError,
        IAnsiConsole? commandConsole = null,
        TimeSpan? updateCompletionGracePeriod = null,
        TextWriter? standardOutput = null,
        Func<string, string?>? getEnvironmentVariable = null)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(updateChecker);
        ArgumentNullException.ThrowIfNull(standardError);

        // The libraries' translated text follows the UI culture, and the CLI's
        // output is always in English. It lasts only for this call.
        CultureInfo.CurrentUICulture = OutputLanguage;

        if (args is ["--skill"])
        {
            return await WriteSkillAsync(
                    version,
                    standardOutput ?? Console.Out,
                    standardError,
                    commandConsole)
                .ConfigureAwait(false);
        }

        var updateTask = updateChecker.CheckAsync();
        var exitCode = args is ["--version"] or ["-v"]
            ? WriteVersion(version, commandConsole, standardOutput)
            : RunCommand(args, version, commandConsole, getEnvironmentVariable ?? Environment.GetEnvironmentVariable, standardError);

        try
        {
            var notice = await updateTask
                .WaitAsync(updateCompletionGracePeriod ?? UpdateCompletionGracePeriod)
                .ConfigureAwait(false);
            if (notice is not null)
            {
                try
                {
                    await standardError.WriteLineAsync(notice.Message).ConfigureAwait(false);
                }
                catch (IOException)
                {
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }
        catch (TimeoutException)
        {
            _ = updateTask.ContinueWith(
                static task => _ = task.Exception,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
        catch (OperationCanceledException)
        {
            // A timed-out or cancelled update check is intentionally silent.
        }

        return exitCode;
    }

    /// <summary>
    /// Runs a command under its root span (issue #1909) and flushes the
    /// telemetry before returning, whatever the exit code.
    /// </summary>
    private static int RunCommand(
        string[] args,
        CliVersionInfo version,
        IAnsiConsole? commandConsole,
        Func<string, string?> getEnvironmentVariable,
        TextWriter standardError)
    {
        using var telemetry = CliTelemetry.Start(version.InformationalVersion, getEnvironmentVariable, standardError);
        using var command = telemetry.StartCommand(args);
        var logging = new LoggingInterceptor(telemetry.IsEnabled ? command : null, getEnvironmentVariable, telemetry);
        var exitCode = -1;
        try
        {
            var unknown = FindUnknownOptions(args, version, commandConsole);
            if (unknown.Count > 0)
            {
                foreach (var message in unknown)
                    standardError.WriteLine($"Error: {message}");
                return exitCode;
            }

            exitCode = CliApp
                .Build(version.DisplayVersion, commandConsole, logging: logging)
                .Run(args);
            return exitCode;
        }
        finally
        {
            command.Complete(exitCode);
        }
    }

    private static IReadOnlyList<string> FindUnknownOptions(string[] args, CliVersionInfo version, IAnsiConsole? commandConsole)
    {
        if (!args.Any(a => a.StartsWith('-')))
            return [];

        var capture = new SkillModelCaptureHelpProvider();
        CliApp.Build(version.DisplayVersion, commandConsole, capture).Run(["--help"]);
        return capture.Model is { } model ? UnknownOptions.Find(model, args) : [];
    }

    /// <summary>
    /// Writes the version as one plain line. Spectre.Console's own version
    /// option wraps it at the console's width, 80 columns when the output is
    /// redirected, which split a nightly's version over two lines and broke
    /// scripts that read it.
    /// </summary>
    private static int WriteVersion(CliVersionInfo version, IAnsiConsole? commandConsole, TextWriter? standardOutput)
    {
        var writer = commandConsole?.Profile.Out.Writer ?? standardOutput ?? Console.Out;
        writer.WriteLine(version.DisplayVersion);
        writer.Flush();
        return 0;
    }

    private static async Task<int> WriteSkillAsync(
        CliVersionInfo version,
        TextWriter standardOutput,
        TextWriter standardError,
        IAnsiConsole? commandConsole)
    {
        var capture = new SkillModelCaptureHelpProvider();
        var exitCode = CliApp
            .Build(version.DisplayVersion, commandConsole, capture)
            .Run(["--help"]);

        if (exitCode != 0)
        {
            return exitCode;
        }

        if (capture.Model is null)
        {
            await standardError
                .WriteLineAsync("Could not build the s100 command model.")
                .ConfigureAwait(false);
            return 1;
        }

        await standardOutput
            .WriteAsync(SkillDocumentRenderer.Render(capture.Model))
            .ConfigureAwait(false);
        return 0;
    }
}
