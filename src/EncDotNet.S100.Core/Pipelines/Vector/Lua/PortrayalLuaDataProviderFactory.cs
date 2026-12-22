using EncDotNet.S100.Pipelines.Vector.Portrayal;

namespace EncDotNet.S100.Pipelines.Vector.Lua;

/// <summary>
/// Creates a render-scoped <see cref="PortrayalLuaDataProvider"/> over one
/// <see cref="IPortrayalDataView"/>, which every render of the dataset shares.
/// The factory any encoding uses once its data is behind a view (S-100 Part 9a
/// host functions, §9a-14).
/// </summary>
/// <param name="view">The dataset's data view, built once per dataset.</param>
/// <param name="types">The feature catalogue's type information.</param>
/// <param name="postLoadScripts">
/// Lua run after the catalogue's rules load and the standard shims, e.g. an
/// upstream-rule patch; <see langword="null"/> for none.
/// </param>
/// <param name="trace">
/// Receives the rules' trace output and host diagnostics; <see langword="null"/>
/// writes them to <see cref="System.Diagnostics.Trace"/>.
/// </param>
public sealed class PortrayalLuaDataProviderFactory(
    IPortrayalDataView view,
    ITypeInformationResolver types,
    IReadOnlyList<string>? postLoadScripts = null,
    Action<string>? trace = null) : ILuaDataProviderFactory
{
    private readonly IPortrayalDataView _view = view ?? throw new ArgumentNullException(nameof(view));
    private readonly ITypeInformationResolver _types = types ?? throw new ArgumentNullException(nameof(types));

    /// <inheritdoc/>
    public ILuaDataProvider Create(MarinerSettings mariner) =>
        new PortrayalLuaDataProvider(_view, _types, trace, postLoadScripts);
}
