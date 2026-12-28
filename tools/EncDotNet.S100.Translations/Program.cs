using System.Text;
using EncDotNet.S100.Translations;
using Spectre.Console.Cli;

Console.OutputEncoding = Encoding.UTF8;
var app = new CommandApp();
app.Configure(config =>
{
    config.SetApplicationName("translations");

    config.AddCommand<CheckCommand>("check")
        .WithDescription("Fail on translations that would show wrong text, and report how much is translated.");

    config.AddCommand<ListCommand>("list")
        .WithDescription("List a language's strings that need translating or reviewing.");

    config.AddCommand<TranslateCommand>("translate")
        .WithDescription("Translate missing and outdated strings with the Claude API.");

    config.AddCommand<MarkCommand>("mark")
        .WithDescription("Record that translations match today's English, and whether a person approved them.");

    config.AddCommand<PruneCommand>("prune")
        .WithDescription("Remove translations that a change to the English broke, so English is shown instead.");
});

return await app.RunAsync(args);
