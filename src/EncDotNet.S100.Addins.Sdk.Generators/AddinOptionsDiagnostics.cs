using Microsoft.CodeAnalysis;

namespace EncDotNet.S100.Addins.Sdk.Generators;

/// <summary>The diagnostics the options generator reports.</summary>
internal static class AddinOptionsDiagnostics
{
    private const string Category = "EncDotNet.S100.Addins.Sdk";

    public static readonly DiagnosticDescriptor NotAPartialRecord = new(
        "S100ADDIN001",
        "Add-in options must be a top-level partial record",
        "'{0}' must be a top-level, non-generic, non-positional 'partial record' class that derives from no other record and has a parameterless constructor",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnsupportedType = new(
        "S100ADDIN002",
        "Unsupported add-in option type",
        "Option '{0}' has type '{1}'; an option is a string, bool, int, long, double, TimeSpan, Uri or enum, or a nullable one of these",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor InvalidSecret = new(
        "S100ADDIN003",
        "Invalid secret option",
        "Secret option '{0}' {1}",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NotSettable = new(
        "S100ADDIN004",
        "Add-in option isn't settable",
        "Option '{0}' must be a public instance property with a public 'init' or 'set' accessor",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor UnsupportedRange = new(
        "S100ADDIN005",
        "Unsupported [Range] on an add-in option",
        "The [Range] on option '{0}' isn't supported: use numeric bounds on an int, long or double option, or typeof(TimeSpan) and two durations on a TimeSpan option, or check it with IValidateOptions<T>",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor DuplicateName = new(
        "S100ADDIN006",
        "Duplicate add-in option name",
        "Option name '{0}' is used more than once; names are compared without regard to case",
        Category,
        DiagnosticSeverity.Error,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor NoOptions = new(
        "S100ADDIN007",
        "Add-in options type has no options",
        "'{0}' has no property marked with [AddinOption]",
        Category,
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);
}
