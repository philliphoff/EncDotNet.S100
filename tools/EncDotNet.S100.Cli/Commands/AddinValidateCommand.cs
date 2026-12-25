using System.ComponentModel;
using System.Text.Json;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using Spectre.Console;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// <c>s100 addin validate</c> checks an add-in folder the way SoundCharts would:
/// it reads <c>addin.json</c>, starts the add-in with <see cref="OutOfProcAddinHost"/>,
/// completes the handshake and compares what the add-in says about itself with
/// <c>addin.json</c>.
/// </summary>
internal sealed class AddinValidateCommand : AsyncCommand<AddinValidateCommand.Settings>
{
    /// <summary>Exit code when an add-in has an error.</summary>
    internal const int AddinFailedExitCode = 11;

    internal sealed class Settings : CliSettings
    {
        [CommandArgument(0, "<FOLDER>")]
        [Description("An add-in folder (one with an addin.json), or a folder of add-in folders.")]
        public string Folder { get; init; } = string.Empty;

        [CommandOption("--timeout <SECONDS>")]
        [Description("How long each add-in may take to start, in seconds (default 30).")]
        public int TimeoutSeconds { get; init; } = 30;

        [CommandOption("--format <FORMAT>")]
        [Description("Output format: text (default) or json.")]
        public string Format { get; init; } = "text";

        public override ValidationResult Validate()
        {
            if (TimeoutSeconds < 1)
                return ValidationResult.Error("--timeout must be at least 1.");
            if (Format is not ("text" or "json"))
                return ValidationResult.Error("--format must be text or json.");
            return ValidationResult.Success();
        }
    }

    /// <summary>What <c>validate</c> found for one <c>addin.json</c>.</summary>
    internal sealed record Result(
        string ManifestPath,
        string? Id,
        string? Version,
        string? Fingerprint,
        IReadOnlyList<string> Capabilities,
        IReadOnlyList<string> HostServices,
        string? Health,
        IReadOnlyList<string> Errors,
        IReadOnlyList<string> Warnings)
    {
        public bool IsValid => Errors.Count == 0;
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(settings.Folder))
        {
            Console.Error.WriteLine($"Error: folder '{settings.Folder}' doesn't exist.");
            return 2;
        }

        var found = AddinRunner.Discover(settings.Folder);
        if (found.Count == 0)
        {
            Console.Error.WriteLine($"Error: there's no addin.json in '{settings.Folder}' or its subfolders.");
            return 2;
        }

        var results = new List<Result>();
        foreach (var addin in found)
            results.Add(await ValidateAsync(addin, TimeSpan.FromSeconds(settings.TimeoutSeconds), cancellationToken).ConfigureAwait(false));

        if (settings.Format == "json")
            WriteJson(Console.Out, results);
        else
            WriteText(Console.Out, results);

        return results.All(r => r.IsValid) ? 0 : AddinFailedExitCode;
    }

    internal static async Task<Result> ValidateAsync(DiscoveredAddinManifest found, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (found.Manifest is not { } manifest || found.Error is not null)
            return new Result(found.ManifestPath, null, null, null, [], [], null, [found.Error ?? "addin.json isn't valid."], []);

        var errors = new List<string>();
        var warnings = new List<string>();
        string? fingerprint = null;
        try
        {
            fingerprint = AddinFingerprint.Compute(manifest);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            errors.Add($"The add-in's files can't be read for its fingerprint: {ex.Message}");
        }

        string? health = null;
        var start = await AddinRunner.StartAsync(manifest, timeout, cancellationToken).ConfigureAwait(false);
        if (start is { Host: { } host, Runtime: { } runtime })
        {
            await using (host.ConfigureAwait(false))
            {
                warnings.AddRange(AddinRunner.CompareManifests(manifest, runtime));
                try
                {
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    deadline.CancelAfter(timeout);
                    var status = await host.CheckHealthAsync(deadline.Token).ConfigureAwait(false);
                    health = status.Status switch
                    {
                        ServingStatus.Serving => "serving",
                        ServingStatus.Degraded => "degraded",
                        ServingStatus.NotServing => "not serving",
                        _ => "unknown",
                    };
                    if (status.Status != ServingStatus.Serving)
                        warnings.Add($"The add-in's health is {health}{(string.IsNullOrEmpty(status.Message) ? "." : ": " + status.Message)}");
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    errors.Add($"The add-in didn't answer the health check: {ex.Message}");
                }
            }
        }
        else
        {
            errors.Add(start.Error ?? "The add-in didn't start.");
        }

        return new Result(found.ManifestPath, manifest.Id, manifest.Version, fingerprint, manifest.Capabilities, manifest.HostServices, health, errors, warnings);
    }

    internal static void WriteText(TextWriter output, IReadOnlyList<Result> results)
    {
        foreach (var result in results)
        {
            output.WriteLine($"{result.Id ?? "(unreadable)"} {result.Version} at {result.ManifestPath}");
            if (result.Capabilities.Count > 0)
                output.WriteLine($"  Capabilities: {string.Join(", ", result.Capabilities)}");
            if (result.HostServices.Count > 0)
                output.WriteLine($"  Reads:        {string.Join(", ", result.HostServices)}");
            if (result.Fingerprint is not null)
                output.WriteLine($"  Fingerprint:  {result.Fingerprint}");
            if (result.Health is not null)
                output.WriteLine($"  Health:       {result.Health}");
            foreach (var error in result.Errors)
                output.WriteLine($"  Error: {Indent(error)}");
            foreach (var warning in result.Warnings)
                output.WriteLine($"  Warning: {Indent(warning)}");
            output.WriteLine(result.IsValid ? "  Valid." : "  Not valid.");
        }

        static string Indent(string text) => text.ReplaceLineEndings(Environment.NewLine + "    ");
    }

    internal static void WriteJson(TextWriter output, IReadOnlyList<Result> results)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteBoolean("valid", results.All(r => r.IsValid));
            json.WriteStartArray("addins");
            foreach (var result in results)
            {
                json.WriteStartObject();
                json.WriteString("manifestPath", result.ManifestPath);
                json.WriteString("id", result.Id);
                json.WriteString("version", result.Version);
                json.WriteBoolean("valid", result.IsValid);
                json.WriteString("fingerprint", result.Fingerprint);
                json.WriteString("health", result.Health);
                WriteArray(json, "capabilities", result.Capabilities);
                WriteArray(json, "hostServices", result.HostServices);
                WriteArray(json, "errors", result.Errors);
                WriteArray(json, "warnings", result.Warnings);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        output.WriteLine(System.Text.Encoding.UTF8.GetString(stream.ToArray()).ReplaceLineEndings("\n"));

        static void WriteArray(Utf8JsonWriter json, string name, IReadOnlyList<string> values)
        {
            json.WriteStartArray(name);
            foreach (var value in values)
                json.WriteStringValue(value);
            json.WriteEndArray();
        }
    }
}
