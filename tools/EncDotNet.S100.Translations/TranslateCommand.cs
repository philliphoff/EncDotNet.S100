using System.ComponentModel;
using Spectre.Console;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Translations;

/// <summary>The <c>translate</c> command: translates missing and outdated strings with the Claude API.</summary>
internal sealed class TranslateCommand : AsyncCommand<TranslateCommand.Settings>
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(30);

    /// <summary>The options.</summary>
    internal sealed class Settings : TranslationSettings
    {
        [CommandOption("-l|--language <TAG>", isRequired: true)]
        [Description("The language, as in the file name: nb, pt-BR. Repeat it for more.")]
        public string[] Languages { get; set; } = [];

        [CommandOption("--limit <COUNT>")]
        [Description("The most strings to translate in each language. A small number gives a sample from all parts of the program. Default: 1000.")]
        [DefaultValue(1000)]
        public int Limit { get; set; }

        [CommandOption("--wait <MINUTES>")]
        [Description("How long to wait for each batch before using only what is done. Default: 150.")]
        [DefaultValue(150)]
        public int Wait { get; set; }

        [CommandOption("--summary <PATH>")]
        [Description("Also append the report to this Markdown file, such as $GITHUB_STEP_SUMMARY.")]
        public string? Summary { get; set; }

        /// <inheritdoc />
        public override ValidationResult Validate()
        {
            if (Languages.FirstOrDefault(l => ResourceTable.Language(l) is null) is { } unknown)
                return ValidationResult.Error($"'{unknown}' isn't a language tag .NET knows, or isn't written as .NET writes it.");
            if (Languages.Any(l => l == "en" || l.StartsWith("en-", StringComparison.Ordinal)))
                return ValidationResult.Error("The strings are already in English.");
            return Limit < 1 || Wait < 1 ? ValidationResult.Error("--limit and --wait have to be at least 1.") : base.Validate();
        }
    }

    /// <inheritdoc />
    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        using var http = new HttpClient();
        using var client = GitHubIdentityTokens.CreateClient(http, Environment.GetEnvironmentVariable);
        var service = new ClaudeTranslationService(client, TimeSpan.FromMinutes(settings.Wait), PollInterval, Console.WriteLine);
        var result = await new Translator(settings.Root ?? "", service)
            .RunAsync([.. settings.Languages.Distinct(StringComparer.Ordinal)], settings.Limit, cancellationToken);

        var report = Translator.Report(result);
        Console.Write(report);
        if (settings.Summary is { } path)
            File.AppendAllText(path, report);
        return result.Failed ? 1 : 0;
    }
}
