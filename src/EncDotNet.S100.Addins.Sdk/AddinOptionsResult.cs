using System.Diagnostics.CodeAnalysis;

namespace EncDotNet.S100.Addins.Sdk;

/// <summary>The result of binding and validating an add-in's options.</summary>
/// <typeparam name="TOptions">The options type.</typeparam>
public sealed class AddinOptionsResult<TOptions>
    where TOptions : class
{
    internal AddinOptionsResult(TOptions? value, IReadOnlyList<string> errors)
    {
        Value = errors.Count == 0 ? value : null;
        Errors = errors;
    }

    /// <summary>Whether the options are valid.</summary>
    [MemberNotNullWhen(true, nameof(Value))]
    public bool IsValid => Value is not null;

    /// <summary>The options, when they're valid.</summary>
    public TOptions? Value { get; }

    /// <summary>One message for each problem; empty when the options are valid.</summary>
    public IReadOnlyList<string> Errors { get; }
}
