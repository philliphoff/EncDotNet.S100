using System.ComponentModel;

namespace EncDotNet.S100.Addins.Sdk;

/// <summary>
/// An add-in's options type. Don't implement it by hand: mark a
/// <c>partial record</c> with <see cref="AddinOptionsAttribute"/> and the SDK's
/// source generator implements it.
/// </summary>
/// <typeparam name="TSelf">The options type.</typeparam>
public interface IAddinOptions<TSelf>
    where TSelf : IAddinOptions<TSelf>
{
    /// <summary>The options, in declaration order.</summary>
    static abstract IReadOnlyList<AddinOptionDescriptor> Descriptors { get; }

    /// <summary>
    /// Reads options from the host's configuration map. Use
    /// <see cref="AddinOptionsBinder{TOptions}"/>, which also runs the
    /// registered validators.
    /// </summary>
    /// <param name="config">The configuration map.</param>
    /// <param name="errors">Receives one message for each value that's missing or wrong.</param>
    /// <returns>The options, or <c>null</c> when <paramref name="errors"/> received any.</returns>
    [EditorBrowsable(EditorBrowsableState.Never)]
    static abstract TSelf? Bind(IReadOnlyDictionary<string, string> config, ICollection<string> errors);
}
