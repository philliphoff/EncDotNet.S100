using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Translations;

/// <summary>What every command takes.</summary>
internal abstract class TranslationSettings : CommandSettings
{
    [CommandOption("--root <PATH>")]
    [Description("The repository. Default: the one the current folder is in.")]
    public string? Root { get; set; }

    /// <inheritdoc />
    public override ValidationResult Validate()
    {
        Root ??= ResourceTable.FindRoot(Directory.GetCurrentDirectory());
        return Root is not null && Directory.Exists(Path.Combine(Root, "src"))
            ? ValidationResult.Success()
            : ValidationResult.Error("Run this in the repository, or pass --root.");
    }

    /// <summary>The tables of the repository.</summary>
    public IReadOnlyList<ResourceTable> Tables() => Root is null ? [] : ResourceTable.Find(Root);
}

/// <summary>What the commands about one language take.</summary>
internal abstract class LanguageSettings : TranslationSettings
{
    [CommandOption("-l|--language <TAG>", isRequired: true)]
    [Description("The language, as in the file name: fr, pt-BR.")]
    public string Language { get; set; } = "";

    /// <inheritdoc />
    public override ValidationResult Validate()
        => ResourceTable.Language(Language) is null
            ? ValidationResult.Error($"'{Language}' isn't a language tag .NET knows, or isn't written as .NET writes it.")
            : base.Validate();
}
