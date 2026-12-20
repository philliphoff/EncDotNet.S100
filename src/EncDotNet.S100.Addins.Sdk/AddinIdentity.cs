using System.Reflection;
using EncDotNet.S100.Addins.Protocol;

namespace EncDotNet.S100.Addins.Sdk;

/// <summary>
/// Who an add-in is: the identity it reports in <c>GetManifest</c>, which the
/// host checks against <c>addin.json</c>.
/// </summary>
/// <param name="Id">The add-in identifier; see <see cref="AddinIdentifiers.IsValid"/>.</param>
/// <param name="Version">The add-in's version, shown when the user reviews it.</param>
public sealed record AddinIdentity(string Id, string Version)
{
    /// <summary>The <see cref="AssemblyMetadataAttribute"/> key of <see cref="Id"/>.</summary>
    public const string IdMetadataKey = "EncDotNet.S100.AddinId";

    /// <summary>The <see cref="AssemblyMetadataAttribute"/> key of <see cref="Version"/>.</summary>
    public const string VersionMetadataKey = "EncDotNet.S100.AddinVersion";

    /// <summary>The <see cref="AssemblyMetadataAttribute"/> key of <see cref="DisplayName"/>.</summary>
    public const string DisplayNameMetadataKey = "EncDotNet.S100.AddinDisplayName";

    /// <summary>The <see cref="AssemblyMetadataAttribute"/> key of <see cref="Description"/>.</summary>
    public const string DescriptionMetadataKey = "EncDotNet.S100.AddinDescription";

    /// <summary>The <see cref="AssemblyMetadataAttribute"/> key of <see cref="Publisher"/>.</summary>
    public const string PublisherMetadataKey = "EncDotNet.S100.AddinPublisher";

    /// <summary>The name the host shows; the host shows <see cref="Id"/> when it's <c>null</c>.</summary>
    public string? DisplayName { get; init; }

    /// <summary>A one-line description.</summary>
    public string? Description { get; init; }

    /// <summary>
    /// The publisher. The host reads the publisher from <c>addin.json</c>, not from
    /// <c>GetManifest</c>; the SDK's build writes it there.
    /// </summary>
    public string? Publisher { get; init; }

    /// <summary>
    /// Reads the identity that the SDK's MSBuild targets write into
    /// <paramref name="assembly"/> from the project's <c>AddinId</c>,
    /// <c>AddinVersion</c> (by default <c>Version</c>), <c>AddinDisplayName</c>,
    /// <c>AddinDescription</c> and <c>AddinPublisher</c> properties.
    /// </summary>
    /// <param name="assembly">The add-in's assembly.</param>
    /// <returns>The identity.</returns>
    /// <exception cref="InvalidOperationException">The assembly has no add-in identity.</exception>
    public static AddinIdentity FromAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var metadata = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var attribute in assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            metadata[attribute.Key] = attribute.Value;
        }

        var id = Value(IdMetadataKey);
        var version = Value(VersionMetadataKey);
        if (id is null || version is null)
        {
            throw new InvalidOperationException(
                $"Assembly '{assembly.GetName().Name}' has no add-in identity. Set the AddinId property in the project and import EncDotNet.S100.Addins.Sdk.targets, or pass an {nameof(AddinIdentity)} to {nameof(AddinApplication)}.{nameof(AddinApplication.CreateBuilder)}.");
        }

        return new AddinIdentity(id, version)
        {
            DisplayName = Value(DisplayNameMetadataKey),
            Description = Value(DescriptionMetadataKey),
            Publisher = Value(PublisherMetadataKey),
        };

        string? Value(string key) =>
            metadata.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value : null;
    }

    /// <summary>Checks that <see cref="Id"/> and <see cref="Version"/> are valid.</summary>
    /// <exception cref="InvalidOperationException">They aren't.</exception>
    public void Validate()
    {
        if (!AddinIdentifiers.IsValid(Id))
        {
            throw new InvalidOperationException(
                $"'{Id}' isn't a valid add-in identifier: use 1 to {AddinIdentifiers.MaxLength} ASCII letters, digits, '.', '-' and '_', starting with a letter or digit, with no '..'.");
        }

        if (string.IsNullOrWhiteSpace(Version))
        {
            throw new InvalidOperationException($"Add-in '{Id}' has no version.");
        }
    }
}
