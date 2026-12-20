namespace EncDotNet.S100.Addins.Sdk;

/// <summary>Answers <c>ValidateConfig</c> with the registered options type's binder, if any.</summary>
internal sealed class AddinConfigValidator(Func<IReadOnlyDictionary<string, string>, IReadOnlyList<string>>? validate)
{
    public IReadOnlyList<string> Validate(IReadOnlyDictionary<string, string> config) =>
        validate is null ? [] : validate(config);
}
