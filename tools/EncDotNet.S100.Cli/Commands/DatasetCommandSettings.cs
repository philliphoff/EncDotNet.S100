using System.ComponentModel;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// Shared options for commands that read a dataset: the dataset path, which
/// a derived class declares as a required or optional argument, and the
/// options for reading it.
/// </summary>
internal abstract class DatasetOptionsSettings : CliSettings, IDebugSettings
{
    /// <summary>The dataset path; the derived class declares its argument.</summary>
    public abstract string DatasetPath { get; init; }

    /// <summary>Backing store for <see cref="DatasetPath"/>, which <see cref="ResolveNisCellPath"/> rewrites.</summary>
    protected string DatasetPathValue { get; set; } = string.Empty;

    [CommandOption("--debug")]
    [Description("Show full stack traces on error, and log at debug, as --verbose does.")]
    public bool Debug { get; init; }

    [CommandOption("--no-updates")]
    [Description("Do not apply sibling S-101 sequential updates (.001, .002, …) found alongside an .000 base cell. By default they are applied best-effort.")]
    [DefaultValue(false)]
    public bool NoUpdates { get; init; }

    [CommandOption(Infrastructure.CatalogueVersionOption.Template)]
    [Description(Infrastructure.CatalogueVersionOption.Description)]
    [DefaultValue(Infrastructure.CatalogueVersionOption.Default)]
    public string CatalogueVersion { get; init; } = Infrastructure.CatalogueVersionOption.Default;

    /// <summary>
    /// Replaces a cell path of an NIS file geodatabase (<c>&lt;path&gt;.gdb/&lt;DSNM&gt;</c>)
    /// in <see cref="DatasetPath"/> with its translated S-57 cell (#1777).
    /// </summary>
    /// <returns>The path as given, for <see cref="Infrastructure.NisCells.ErrorFor"/>.</returns>
    protected string ResolveNisCellPath()
    {
        var original = DatasetPathValue;
        DatasetPathValue = Infrastructure.NisCells.ResolveArgument(DatasetPathValue) ?? DatasetPathValue;
        return original;
    }
}

/// <summary>
/// Shared settings for commands that take a dataset path as their first
/// argument. Validates that the dataset file exists before the command runs.
/// </summary>
internal class DatasetCommandSettings : DatasetOptionsSettings
{
    [CommandArgument(0, "<dataset>")]
    [Description("Path to the S-100 dataset file (.h5, .000, or .gml), or a cell of an NIS file geodatabase (<path>.gdb/<DSNM>).")]
    public override string DatasetPath { get => DatasetPathValue; init => DatasetPathValue = value; }

    public override Spectre.Console.ValidationResult Validate()
    {
        if (string.IsNullOrWhiteSpace(DatasetPath))
            return Spectre.Console.ValidationResult.Error("A dataset path is required.");
        if (Infrastructure.CatalogueVersionOption.Validate(CatalogueVersion) is { Successful: false } catalogueVersionError)
            return catalogueVersionError;

        var original = ResolveNisCellPath();
        if (!File.Exists(DatasetPath))
            return Spectre.Console.ValidationResult.Error(Infrastructure.NisCells.ErrorFor(original) ?? $"Dataset file not found: {DatasetPath}");

        return Spectre.Console.ValidationResult.Success();
    }
}
