using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using Spectre.Console;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// <c>s100 addin pack</c> publishes an add-in project with
/// <c>dotnet publish -p:AddinPack=true</c>, which writes a folder ready to copy
/// into an add-ins folder, with its <c>addin.json</c>, and optionally a zip of it.
/// </summary>
internal sealed class AddinPackCommand : AsyncCommand<AddinPackCommand.Settings>
{
    internal sealed class Settings : CliSettings
    {
        [CommandArgument(0, "[PROJECT]")]
        [Description("The add-in's project file, or a folder with one project file (default: the current folder).")]
        public string? Project { get; init; }

        [CommandOption("-c|--configuration <CONFIGURATION>")]
        [Description("The build configuration (default Release).")]
        public string Configuration { get; init; } = "Release";

        [CommandOption("-r|--runtime <RID>")]
        [Description("Publish for this runtime identifier, such as win-x64 or osx-arm64. Without it, the add-in runs on dotnet on any platform.")]
        public string? Runtime { get; init; }

        [CommandOption("--self-contained")]
        [Description("Include the .NET runtime, so the add-in runs on a computer without it. Needs --runtime.")]
        public bool SelfContained { get; init; }

        [CommandOption("--zip")]
        [Description("Also zip the add-in folder.")]
        public bool Zip { get; init; }

        [CommandOption("-o|--output <DIR>")]
        [Description("Write the add-in folder, in a <runtime or any> subfolder, and the zip under this folder instead of the project's bin/addin/.")]
        public string? Output { get; init; }

        public override ValidationResult Validate()
        {
            if (SelfContained && string.IsNullOrWhiteSpace(Runtime))
                return ValidationResult.Error("--self-contained needs --runtime.");
            if (Project is not null && !File.Exists(Project) && !Directory.Exists(Project))
                return ValidationResult.Error($"'{Project}' is neither a project file nor a folder.");
            return ValidationResult.Success();
        }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") is { Length: > 0 } hostPath ? hostPath : "dotnet";
        IReadOnlyList<string> properties = PackProperties(settings);

        // Evaluate first, to refuse a project that isn't an add-in before building it.
        var (exit, output) = await RunAsync(
            dotnet,
            ["msbuild", .. ProjectArgument(settings), "-restore", "-nologo", "-getProperty:AddinId", "-getProperty:AddinVersion", "-getProperty:PublishDir", "-getProperty:AddinPackZipFile", .. properties.Select(p => "-p:" + p)],
            captureOutput: true,
            cancellationToken).ConfigureAwait(false);
        if (exit != 0)
        {
            Console.Error.Write(output);
            Console.Error.WriteLine("Error: the project couldn't be read.");
            return 1;
        }

        var evaluated = ReadProperties(output);
        if (!evaluated.TryGetValue("AddinId", out var addinId) || addinId.Length == 0)
        {
            Console.Error.WriteLine("Error: this isn't an add-in project: it needs a PackageReference to EncDotNet.S100.Addins.Sdk and an AddinId property.");
            return 2;
        }

        var zipFile = evaluated.GetValueOrDefault("AddinPackZipFile");
        if (settings.Zip && !string.IsNullOrWhiteSpace(settings.Output))
        {
            zipFile = Path.Combine(Path.GetFullPath(settings.Output), $"{addinId}-{evaluated.GetValueOrDefault("AddinVersion")}-{RuntimeFolder(settings)}.zip");
            properties = [.. properties, $"AddinPackZipFile={zipFile}"];
        }

        (exit, _) = await RunAsync(
            dotnet,
            ["publish", .. ProjectArgument(settings), "-nologo", .. properties.Select(p => "-p:" + p)],
            captureOutput: false,
            cancellationToken).ConfigureAwait(false);
        if (exit != 0)
        {
            Console.Error.WriteLine($"Error: dotnet publish failed with exit code {exit}.");
            return 1;
        }

        Console.Out.WriteLine($"Add-in folder: {evaluated.GetValueOrDefault("PublishDir")}");
        if (settings.Zip)
            Console.Out.WriteLine($"Zip:           {zipFile}");
        return 0;
    }

    /// <summary>The MSBuild properties, as <c>Name=Value</c>, for a pack with <paramref name="settings"/>.</summary>
    internal static IReadOnlyList<string> PackProperties(Settings settings)
    {
        var properties = new List<string> { "AddinPack=true", $"Configuration={settings.Configuration}" };
        if (!string.IsNullOrWhiteSpace(settings.Runtime))
        {
            properties.Add($"RuntimeIdentifier={settings.Runtime}");
            properties.Add($"SelfContained={(settings.SelfContained ? "true" : "false")}");
        }

        if (settings.Zip)
            properties.Add("AddinPackZip=true");
        if (!string.IsNullOrWhiteSpace(settings.Output))
            properties.Add($"AddinPackDir={Path.Combine(Path.GetFullPath(settings.Output), RuntimeFolder(settings))}{Path.DirectorySeparatorChar}");
        return properties;
    }

    /// <summary>The subfolder for a runtime, as the SDK names it: the runtime identifier, or <c>any</c>.</summary>
    private static string RuntimeFolder(Settings settings) =>
        string.IsNullOrWhiteSpace(settings.Runtime) ? "any" : settings.Runtime;

    /// <summary>Reads the JSON that <c>dotnet msbuild -getProperty</c> writes for more than one property.</summary>
    internal static IReadOnlyDictionary<string, string> ReadProperties(string output)
    {
        var start = output.IndexOf('{', StringComparison.Ordinal);
        if (start < 0)
            return new Dictionary<string, string>();
        using var document = JsonDocument.Parse(output[start..]);
        return document.RootElement.TryGetProperty("Properties", out var values)
            ? values.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? string.Empty, StringComparer.Ordinal)
            : new Dictionary<string, string>();
    }

    private static string[] ProjectArgument(Settings settings) =>
        settings.Project is null ? [] : [settings.Project];

    private static async Task<(int Exit, string Output)> RunAsync(string fileName, IEnumerable<string> arguments, bool captureOutput, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = captureOutput,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new InvalidOperationException($"{fileName} didn't start.");
        var output = captureOutput ? process.StandardOutput.ReadToEndAsync(cancellationToken) : Task.FromResult(string.Empty);
        try
        {
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return (process.ExitCode, await output.ConfigureAwait(false));
    }
}
