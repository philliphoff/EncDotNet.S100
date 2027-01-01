using System.Collections.Frozen;
using System.Globalization;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Collections.Weather;

namespace EncDotNet.S100.Collections.KnownSources;

/// <summary>
/// The words of the built-in online catalogues
/// (<see cref="KnownCatalogueSources.All"/>) in the language they're shown in
/// (#2253): names, notes, regions, forecast models, parameters and datasets.
/// </summary>
/// <remarks>
/// The list itself is English, and so is what is saved from it: a source's
/// name, its service and its items' titles. Text is therefore looked up by its
/// English, when it's shown, in <see cref="CultureInfo.CurrentUICulture"/>.
/// Anything the list doesn't say is given back as it is: a catalogue the user
/// added, a service from the SECOM registry, a provider's own title.
/// </remarks>
public static class KnownSourceText
{
    private const string KeyPrefix = "KnownSource_";

    private static readonly Lazy<FrozenDictionary<string, string>> Keys = new(() =>
        LibraryText.EnglishEntries(KeyPrefix).ToFrozenDictionary(e => e.Value, e => e.Key, StringComparer.Ordinal));

    /// <summary>
    /// A text of the built-in list, such as a region or a forecast model's
    /// name, or <paramref name="text"/> itself when the list doesn't have it.
    /// </summary>
    /// <param name="text">The text in English.</param>
    public static string Of(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Keys.Value.TryGetValue(text, out var key) ? LibraryText.Get(key) : text;
    }

    /// <summary>A catalogue's name: a built-in one's as shown, any other's as it is.</summary>
    /// <param name="source">The catalogue.</param>
    public static string Name(KnownCatalogueSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return IsBuiltIn(source) ? Of(source.Name) : source.Name;
    }

    /// <summary>A catalogue's provider. An organisation's name stays as it is.</summary>
    /// <param name="source">The catalogue.</param>
    public static string Provider(KnownCatalogueSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return IsBuiltIn(source) ? Of(source.Provider) : source.Provider;
    }

    /// <summary>A catalogue's note, or <see langword="null"/> when it has none.</summary>
    /// <param name="source">The catalogue.</param>
    public static string? Note(KnownCatalogueSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.Note is { } note && IsBuiltIn(source) ? Of(note) : source.Note;
    }

    /// <summary>
    /// The title of an item of <paramref name="source"/>: for a forecast or
    /// weather source, the model's or dataset's name as shown; any other
    /// item's title is its provider's and stays as it is.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="source">The source that lists it.</param>
    public static string? ItemTitle(CollectionItem item, CollectionSource source)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(source);
        if (item.Title is not { } title)
            return null;
        switch (source)
        {
            case S100ForecastFeedSource:
                return Of(title);
            case WeatherFeedSource { Service: var service }:
                if (title.EndsWith(WeatherFeedIndexer.WestTitleSuffix, StringComparison.Ordinal))
                    return Side("KnownSourceFormat_West", title, WeatherFeedIndexer.WestTitleSuffix);
                if (title.EndsWith(WeatherFeedIndexer.EastTitleSuffix, StringComparison.Ordinal))
                    return Side("KnownSourceFormat_East", title, WeatherFeedIndexer.EastTitleSuffix);
                // A kept run is titled by the model and the run.
                return service.ModelName is { } model && title.StartsWith(model + " ", StringComparison.Ordinal)
                    && item.Properties.ContainsKey(WeatherRuns.PinnedProperty)
                        ? Of(model) + title[model.Length..]
                        : Of(title);
            default:
                return title;
        }
    }

    private static string Side(string key, string title, string suffix) =>
        string.Format(CultureInfo.CurrentCulture, LibraryText.Get(key), Of(title[..^suffix.Length]));

    private static bool IsBuiltIn(KnownCatalogueSource source) =>
        KnownCatalogueSources.Find(source.Id) is { } known && known.CatalogUri == source.CatalogUri;
}
