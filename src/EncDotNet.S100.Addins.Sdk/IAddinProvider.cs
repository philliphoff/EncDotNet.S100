namespace EncDotNet.S100.Addins.Sdk;

/// <summary>
/// Implemented by the provider base classes of the capability packages, such
/// as <c>AisProvider&lt;TOptions&gt;</c>, so that registering a provider also
/// registers its options type. A provider doesn't implement it itself.
/// </summary>
public interface IAddinProvider
{
    /// <summary>Registers the provider's options type with <see cref="AddinApplicationBuilder.AddOptions{TOptions}"/>.</summary>
    /// <param name="builder">The add-in's builder.</param>
    static abstract void AddOptionsTo(AddinApplicationBuilder builder);
}
