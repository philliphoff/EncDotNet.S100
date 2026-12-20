using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace EncDotNet.S100.Addins.Sdk.Generators;

/// <summary>
/// Implements <c>IAddinOptions&lt;TSelf&gt;</c> on each <c>partial record</c>
/// marked with <c>[AddinOptions]</c>: the option descriptors and defaults, a
/// binder from the host's configuration map with <c>[Range]</c> checks, and,
/// when the record has a secret, a <c>ToString</c> that hides it.
/// </summary>
[Generator(LanguageNames.CSharp)]
internal sealed class AddinOptionsGenerator : IIncrementalGenerator
{
    private const string OptionsAttributeName = "EncDotNet.S100.Addins.Sdk.AddinOptionsAttribute";
    private const string OptionAttributeName = "EncDotNet.S100.Addins.Sdk.AddinOptionAttribute";
    private const string RangeAttributeName = "System.ComponentModel.DataAnnotations.RangeAttribute";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var results = context.SyntaxProvider.ForAttributeWithMetadataName(
            OptionsAttributeName,
            static (node, _) => node is TypeDeclarationSyntax,
            static (syntaxContext, cancellationToken) => Analyze(syntaxContext, cancellationToken));

        context.RegisterSourceOutput(results, static (production, result) =>
        {
            foreach (var diagnostic in result.Diagnostics)
            {
                production.ReportDiagnostic(diagnostic);
            }

            if (result.Model is not null)
            {
                production.AddSource(result.HintName, AddinOptionsEmitter.Emit(result.Model));
            }
        });
    }

    private static AnalysisResult Analyze(GeneratorAttributeSyntaxContext context, CancellationToken cancellationToken)
    {
        var type = (INamedTypeSymbol)context.TargetSymbol;
        var diagnostics = ImmutableArray.CreateBuilder<Diagnostic>();
        var location = type.Locations.FirstOrDefault();

        if (!IsSupportedRecord(type, cancellationToken))
        {
            diagnostics.Add(Diagnostic.Create(AddinOptionsDiagnostics.NotAPartialRecord, location, type.Name));
            return new AnalysisResult(null, "", diagnostics.ToImmutable());
        }

        var model = new OptionsTypeModel
        {
            Namespace = type.ContainingNamespace.IsGlobalNamespace ? null : type.ContainingNamespace.ToDisplayString(),
            Name = type.Name,
            FullyQualifiedName = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            IsSealed = type.IsSealed,
        };

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var secrets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in type.GetMembers().OfType<IPropertySymbol>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var attribute = property.GetAttributes().FirstOrDefault(a =>
                a.AttributeClass?.ToDisplayString() == OptionAttributeName);
            if (attribute is null)
            {
                continue;
            }

            var option = AnalyzeOption(property, attribute, diagnostics, cancellationToken);
            if (option is null)
            {
                continue;
            }

            if (!names.Add(option.OptionName))
            {
                diagnostics.Add(Diagnostic.Create(AddinOptionsDiagnostics.DuplicateName, property.Locations.FirstOrDefault(), option.OptionName));
                continue;
            }

            if (option.Secret)
            {
                secrets.Add(option.PropertyName);
            }

            model.Options.Add(option);
        }

        if (model.Options.Count == 0 && !diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            diagnostics.Add(Diagnostic.Create(AddinOptionsDiagnostics.NoOptions, location, type.Name));
        }

        if (diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            return new AnalysisResult(null, "", diagnostics.ToImmutable());
        }

        // The members a record's ToString prints: public instance fields and readable properties.
        foreach (var member in type.GetMembers())
        {
            if (member.IsStatic || member.DeclaredAccessibility != Accessibility.Public || member.IsImplicitlyDeclared)
            {
                continue;
            }

            if (member is IPropertySymbol { IsIndexer: false, GetMethod: not null } || member is IFieldSymbol)
            {
                model.PrintedMembers.Add(new PrintedMember { Name = member.Name, Secret = secrets.Contains(member.Name) });
            }
        }

        var hintName = (model.Namespace is null ? "" : model.Namespace + ".") + model.Name + ".AddinOptions.g.cs";
        return new AnalysisResult(model, hintName, diagnostics.ToImmutable());
    }

    private static bool IsSupportedRecord(INamedTypeSymbol type, CancellationToken cancellationToken)
    {
        if (!type.IsRecord || type.TypeKind != TypeKind.Class || type.ContainingType is not null
            || type.TypeParameters.Length > 0 || type.BaseType?.SpecialType != SpecialType.System_Object)
        {
            return false;
        }

        foreach (var reference in type.DeclaringSyntaxReferences)
        {
            if (reference.GetSyntax(cancellationToken) is not RecordDeclarationSyntax declaration
                || declaration.ParameterList is not null
                || !declaration.Modifiers.Any(m => m.ValueText == "partial"))
            {
                return false;
            }
        }

        return type.InstanceConstructors.Any(c => c.Parameters.Length == 0 && c.DeclaredAccessibility != Accessibility.Private);
    }

    private static OptionModel? AnalyzeOption(
        IPropertySymbol property,
        AttributeData attribute,
        ImmutableArray<Diagnostic>.Builder diagnostics,
        CancellationToken cancellationToken)
    {
        var location = property.Locations.FirstOrDefault();
        if (property.IsStatic || property.DeclaredAccessibility != Accessibility.Public
            || property.SetMethod is null || property.SetMethod.DeclaredAccessibility != Accessibility.Public)
        {
            diagnostics.Add(Diagnostic.Create(AddinOptionsDiagnostics.NotSettable, location, property.Name));
            return null;
        }

        var type = property.Type;
        var isNullableValue = false;
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
        {
            type = nullable.TypeArguments[0];
            isNullableValue = true;
        }

        var valueKind = ValueKindOf(type);
        if (valueKind is null)
        {
            diagnostics.Add(Diagnostic.Create(
                AddinOptionsDiagnostics.UnsupportedType,
                location,
                property.Name,
                property.Type.ToDisplayString()));
            return null;
        }

        var option = new OptionModel
        {
            PropertyName = property.Name,
            OptionName = property.Name,
            Label = attribute.ConstructorArguments.Length > 0 ? attribute.ConstructorArguments[0].Value as string ?? "" : "",
            Required = property.IsRequired,
            ValueKind = valueKind.Value,
            ValueType = type.WithNullableAnnotation(NullableAnnotation.NotAnnotated).ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            IsValueType = type.IsValueType,
            PropertyCanBeNull = isNullableValue || !type.IsValueType,
        };

        foreach (var argument in attribute.NamedArguments)
        {
            switch (argument.Key)
            {
                case "Description":
                    option.Description = argument.Value.Value as string;
                    break;
                case "Name" when argument.Value.Value is string name && name.Length > 0:
                    option.OptionName = name;
                    break;
                case "Secret":
                    option.Secret = argument.Value.Value is true;
                    break;
                case "EnvironmentVariable":
                    option.EnvironmentVariable = argument.Value.Value as string;
                    break;
            }
        }

        if (option.Secret)
        {
            if (option.ValueKind != OptionValueKind.String)
            {
                diagnostics.Add(Diagnostic.Create(AddinOptionsDiagnostics.InvalidSecret, location, property.Name, "must be a string"));
                return null;
            }

            if (HasInitializer(property, cancellationToken))
            {
                diagnostics.Add(Diagnostic.Create(AddinOptionsDiagnostics.InvalidSecret, location, property.Name, "can't have a default value"));
                return null;
            }
        }

        var range = property.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == RangeAttributeName);
        if (range is not null)
        {
            option.Range = RangeOf(range, option.ValueKind);
            if (option.Range is null)
            {
                diagnostics.Add(Diagnostic.Create(AddinOptionsDiagnostics.UnsupportedRange, location, property.Name));
                return null;
            }
        }

        return option;
    }

    private static OptionValueKind? ValueKindOf(ITypeSymbol type)
    {
        switch (type.SpecialType)
        {
            case SpecialType.System_String:
                return OptionValueKind.String;
            case SpecialType.System_Boolean:
                return OptionValueKind.Boolean;
            case SpecialType.System_Int32:
                return OptionValueKind.Int32;
            case SpecialType.System_Int64:
                return OptionValueKind.Int64;
            case SpecialType.System_Double:
                return OptionValueKind.Double;
        }

        if (type.TypeKind == TypeKind.Enum)
        {
            return OptionValueKind.Enum;
        }

        if (type.ContainingNamespace is { Name: "System", ContainingNamespace.IsGlobalNamespace: true })
        {
            switch (type.MetadataName)
            {
                case "TimeSpan":
                    return OptionValueKind.TimeSpan;
                case "Uri":
                    return OptionValueKind.Uri;
            }
        }

        return null;
    }

    private static bool HasInitializer(IPropertySymbol property, CancellationToken cancellationToken) =>
        property.DeclaringSyntaxReferences
            .Select(reference => reference.GetSyntax(cancellationToken))
            .OfType<PropertyDeclarationSyntax>()
            .Any(declaration => declaration.Initializer is not null);

    private static RangeModel? RangeOf(AttributeData range, OptionValueKind kind)
    {
        RangeModel? model = null;
        var arguments = range.ConstructorArguments;
        if (arguments.Length == 2 && kind is OptionValueKind.Int32 or OptionValueKind.Int64 or OptionValueKind.Double)
        {
            if (arguments[0].Value is int minimumInt && arguments[1].Value is int maximumInt)
            {
                model = Numeric(minimumInt, maximumInt, kind);
            }
            else if (arguments[0].Value is double minimumDouble && arguments[1].Value is double maximumDouble
                && kind == OptionValueKind.Double)
            {
                model = new RangeModel
                {
                    Minimum = Literal(minimumDouble),
                    Maximum = Literal(maximumDouble),
                    MinimumText = minimumDouble.ToString("R", CultureInfo.InvariantCulture),
                    MaximumText = maximumDouble.ToString("R", CultureInfo.InvariantCulture),
                };
            }
        }
        else if (arguments.Length == 3 && kind == OptionValueKind.TimeSpan
            && arguments[0].Value is ITypeSymbol rangeType && ValueKindOf(rangeType) == OptionValueKind.TimeSpan
            && arguments[1].Value is string minimumText && arguments[2].Value is string maximumText
            && TimeSpan.TryParse(minimumText, CultureInfo.InvariantCulture, out var minimum)
            && TimeSpan.TryParse(maximumText, CultureInfo.InvariantCulture, out var maximum))
        {
            model = new RangeModel
            {
                Minimum = "global::System.TimeSpan.FromTicks(" + minimum.Ticks.ToString(CultureInfo.InvariantCulture) + "L)",
                Maximum = "global::System.TimeSpan.FromTicks(" + maximum.Ticks.ToString(CultureInfo.InvariantCulture) + "L)",
                MinimumText = minimum.ToString("c", CultureInfo.InvariantCulture),
                MaximumText = maximum.ToString("c", CultureInfo.InvariantCulture),
            };
        }

        if (model is null)
        {
            return null;
        }

        foreach (var argument in range.NamedArguments)
        {
            if (argument.Key == "MinimumIsExclusive")
            {
                model.MinimumIsExclusive = argument.Value.Value is true;
            }
            else if (argument.Key == "MaximumIsExclusive")
            {
                model.MaximumIsExclusive = argument.Value.Value is true;
            }
        }

        return model;
    }

    private static RangeModel Numeric(int minimum, int maximum, OptionValueKind kind)
    {
        var suffix = kind == OptionValueKind.Int64 ? "L" : kind == OptionValueKind.Double ? "d" : "";
        return new RangeModel
        {
            Minimum = minimum.ToString(CultureInfo.InvariantCulture) + suffix,
            Maximum = maximum.ToString(CultureInfo.InvariantCulture) + suffix,
            MinimumText = minimum.ToString(CultureInfo.InvariantCulture),
            MaximumText = maximum.ToString(CultureInfo.InvariantCulture),
        };
    }

    private static string Literal(double value)
    {
        if (double.IsPositiveInfinity(value))
        {
            return "double.PositiveInfinity";
        }

        if (double.IsNegativeInfinity(value))
        {
            return "double.NegativeInfinity";
        }

        return value.ToString("R", CultureInfo.InvariantCulture) + "d";
    }

    private sealed class AnalysisResult
    {
        public AnalysisResult(OptionsTypeModel? model, string hintName, ImmutableArray<Diagnostic> diagnostics)
        {
            Model = model;
            HintName = hintName;
            Diagnostics = diagnostics;
        }

        public OptionsTypeModel? Model { get; }

        public string HintName { get; }

        public ImmutableArray<Diagnostic> Diagnostics { get; }
    }
}
