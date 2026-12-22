namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// Loads embedded agent guidance that supplements generated command metadata.
/// </summary>
internal static class SkillContent
{
    private const string ResourcePrefix = "EncDotNet.S100.Cli.Skill.";

    private static readonly IReadOnlyDictionary<string, string> CommandResources =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["render"] = "Commands.Render.md",
            ["tiles export"] = "Commands.TilesExport.md",
            ["tiles serve"] = "Commands.TilesServe.md",
            ["validate"] = "Commands.Validate.md",
            ["info"] = "Commands.Info.md",
            ["identify"] = "Commands.Identify.md",
            ["list-specs"] = "Commands.ListSpecs.md",
            ["s57 convert"] = "Commands.S57Convert.md",
            ["s101 convert"] = "Commands.S101Convert.md",
            ["s102 convert"] = "Commands.S102Convert.md",
            ["s104 convert"] = "Commands.S104Convert.md",
            ["s111 convert"] = "Commands.S111Convert.md",
            ["nis convert"] = "Commands.NisConvert.md",
            ["mcp serve"] = "Commands.McpServe.md",
            ["route check"] = "Commands.RouteCheck.md",
            ["fleet status"] = "Commands.FleetStatus.md",
            ["fleet check"] = "Commands.FleetCheck.md",
            ["tides stations"] = "Commands.TidesStations.md",
            ["tides predict"] = "Commands.TidesPredict.md",
            ["tides update"] = "Commands.TidesUpdate.md",
            ["tides publish"] = "Commands.TidesPublish.md",
            ["tides currents stations"] = "Commands.TidesCurrentStations.md",
            ["tides currents predict"] = "Commands.TidesCurrentPredict.md",
            ["addin validate"] = "Commands.AddinValidate.md",
            ["addin probe"] = "Commands.AddinProbe.md",
            ["addin pack"] = "Commands.AddinPack.md",
        };

    public static IReadOnlyCollection<string> GuidedCommandPaths { get; } =
        CommandResources.Keys.ToArray();

    public static string Read(string resourceName)
    {
        var assembly = typeof(SkillContent).Assembly;
        var fullName = ResourcePrefix + resourceName;
        using var stream = assembly.GetManifestResourceStream(fullName)
            ?? throw new InvalidOperationException($"Embedded skill resource not found: {fullName}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    public static bool TryReadCommand(string commandPath, out string guidance)
    {
        if (CommandResources.TryGetValue(commandPath, out var resourceName))
        {
            guidance = Read(resourceName);
            return true;
        }

        guidance = string.Empty;
        return false;
    }
}
