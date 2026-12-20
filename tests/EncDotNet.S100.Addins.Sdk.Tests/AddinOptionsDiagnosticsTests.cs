using EncDotNet.S100.Addins.Sdk.Generators;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace EncDotNet.S100.Addins.Sdk.Tests;

public sealed class AddinOptionsDiagnosticsTests
{
    [Theory]
    [InlineData("[AddinOptions] public sealed record O { [AddinOption(\"A\")] public int A { get; init; } }", "S100ADDIN001")]
    [InlineData("[AddinOptions] public sealed partial class O { [AddinOption(\"A\")] public int A { get; init; } }", "S100ADDIN001")]
    [InlineData("[AddinOptions] public sealed partial record O(int B) { [AddinOption(\"A\")] public int A { get; init; } }", "S100ADDIN001")]
    [InlineData("[AddinOptions] public sealed partial record O<T> { [AddinOption(\"A\")] public int A { get; init; } }", "S100ADDIN001")]
    [InlineData("[AddinOptions] public sealed partial record O { [AddinOption(\"A\")] public System.DateTime A { get; init; } }", "S100ADDIN002")]
    [InlineData("[AddinOptions] public sealed partial record O { [AddinOption(\"A\", Secret = true)] public int A { get; init; } }", "S100ADDIN003")]
    [InlineData("[AddinOptions] public sealed partial record O { [AddinOption(\"A\", Secret = true)] public string A { get; init; } = \"x\"; }", "S100ADDIN003")]
    [InlineData("[AddinOptions] public sealed partial record O { [AddinOption(\"A\")] public int A { get; private set; } }", "S100ADDIN004")]
    [InlineData("[AddinOptions] public sealed partial record O { [AddinOption(\"A\")] public int A { get; } }", "S100ADDIN004")]
    [InlineData("[AddinOptions] public sealed partial record O { [AddinOption(\"A\")] [System.ComponentModel.DataAnnotations.Range(1, 2)] public string? A { get; init; } }", "S100ADDIN005")]
    [InlineData("[AddinOptions] public sealed partial record O { [AddinOption(\"A\")] public int A { get; init; } [AddinOption(\"B\", Name = \"a\")] public int B { get; init; } }", "S100ADDIN006")]
    [InlineData("[AddinOptions] public sealed partial record O { public int A { get; init; } }", "S100ADDIN007")]
    public void An_unsupported_declaration_is_reported(string declaration, string id)
    {
        var (diagnostics, generated) = Run(declaration);

        Assert.Contains(diagnostics, d => d.Id == id);
        if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            Assert.Empty(generated);
        }
    }

    [Fact]
    public void A_supported_record_compiles_without_diagnostics()
    {
        var (diagnostics, generated) = Run(
            "[AddinOptions] public sealed partial record O { [AddinOption(\"A\")] public required int A { get; init; } [AddinOption(\"B\", Secret = true)] public string? B { get; set; } }");

        Assert.Empty(diagnostics);
        var tree = Assert.Single(generated);
        Assert.Contains("IAddinOptions<global::Test.O>", tree.ToString(), StringComparison.Ordinal);
    }

    private static (IReadOnlyList<Diagnostic> Diagnostics, IReadOnlyList<SyntaxTree> Generated) Run(string declaration)
    {
        var source = "using EncDotNet.S100.Addins.Sdk;\nnamespace Test;\n" + declaration;
        var references = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(AddinOptionsAttribute).Assembly.Location));
        var compilation = CSharpCompilation.Create(
            "Test",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var driver = CSharpGeneratorDriver.Create(new AddinOptionsGenerator())
            .WithUpdatedParseOptions(new CSharpParseOptions(LanguageVersion.Preview));
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var generatorDiagnostics, TestContext.Current.CancellationToken);
        var generated = output.SyntaxTrees.Skip(1).ToList();

        // A record the generator accepts must also compile with its output.
        var compileErrors = generatorDiagnostics.Any(d => d.Severity == DiagnosticSeverity.Error)
            ? []
            : output.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        return ([.. generatorDiagnostics, .. compileErrors], generated);
    }
}
