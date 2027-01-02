using Avalonia.Controls;

namespace EncDotNet.S100.Viewer.Services;

/// <summary>
/// Wraps Avalonia's <see cref="Avalonia.Platform.Storage.IStorageProvider"/>
/// with the file-type presets used across the viewer (datasets, feature
/// catalogues, portrayal catalogue folders). Returns local paths so
/// callers don't have to round-trip through <c>IStorageFile</c>.
/// </summary>
internal interface IFileDialogService
{
    /// <summary>
    /// Prompts for one or more S-100 dataset files (ISO 8211 / HDF5 / GML).
    /// Returns the local paths the user chose, or an empty list when the
    /// dialog was cancelled or no <see cref="TopLevel"/> was available.
    /// </summary>
    Task<IReadOnlyList<string>> OpenDatasetsAsync(TopLevel? topLevel, bool allowMultiple);

    /// <summary>
    /// Prompts for one catalogue (design note <c>catalogue-panels.md</c> D5):
    /// a feature catalogue XML file, a portrayal catalogue's
    /// <c>portrayal_catalogue.xml</c> (which stands for its folder), or a
    /// portrayal catalogue ZIP package.
    /// </summary>
    Task<string?> OpenCatalogueAsync(TopLevel? topLevel);

    /// <summary>
    /// Prompts for a single folder containing an S-100 exchange set
    /// (must include a <c>CATALOG.XML</c> at the root).
    /// </summary>
    Task<string?> OpenExchangeSetFolderAsync(TopLevel? topLevel);

    /// <summary>
    /// Prompts for a single <c>.zip</c> archive containing an S-100
    /// exchange set (a <c>CATALOG.XML</c> at the root of the archive).
    /// </summary>
    Task<string?> OpenExchangeSetZipAsync(TopLevel? topLevel);

    /// <summary>
    /// Opens a folder picker for adding a folder of exchange sets and
    /// datasets to the library (issue #655).
    /// </summary>
    Task<string?> OpenLibraryFolderAsync(TopLevel? topLevel);

    /// <summary>Opens a file picker for an S-128 Catalogue of Nautical Products dataset.</summary>
    Task<string?> OpenS128CatalogueAsync(TopLevel? topLevel);

    /// <summary>Opens a file picker for a collection manifest (<c>*.s100collection.json</c>).</summary>
    Task<string?> OpenCollectionManifestAsync(TopLevel? topLevel);

    /// <summary>Opens a file picker for an MCP identity: a PKCS#12 (<c>.p12</c>, <c>.pfx</c>) or PEM file (#845).</summary>
    Task<string?> OpenSecomIdentityAsync(TopLevel? topLevel);

    /// <summary>Opens a file picker for PEM certificates, e.g. a trust anchor (#845).</summary>
    Task<string?> OpenCertificateAsync(TopLevel? topLevel);

    /// <summary>Opens a file picker for an S-100 Part 15 permit or its signature (#518).</summary>
    /// <param name="topLevel">The window.</param>
    Task<string?> OpenPermitAsync(TopLevel? topLevel) => Task.FromResult<string?>(null);

    /// <summary>Picks a route file for Import route… (#960), filtered to <paramref name="patterns"/>.</summary>
    Task<string?> OpenRouteAsync(TopLevel? topLevel, IReadOnlyList<string> patterns);

    /// <summary>Opens a file picker for a recording of sonar pings (#2161).</summary>
    Task<string?> OpenSonarRecordingAsync(TopLevel? topLevel);

    /// <summary>Picks where Export… writes a route, suggesting <paramref name="suggestedName"/> (#960).</summary>
    /// <param name="topLevel">The window.</param>
    /// <param name="suggestedName">The suggested file name, with its extension.</param>
    /// <param name="formatName">The format, for the file type's label.</param>
    /// <param name="extension">The extension, with its dot.</param>
    Task<string?> SaveRouteAsync(TopLevel? topLevel, string suggestedName, string formatName, string extension);

    /// <summary>Picks where the Watch panel's Export CSV… writes the traffic log (#2047).</summary>
    /// <param name="topLevel">The window.</param>
    /// <param name="suggestedName">The suggested file name, with its extension.</param>
    Task<string?> SaveTrafficLogAsync(TopLevel? topLevel, string suggestedName);

    /// <summary>Picks a JSON or CSV fleet file to import (#2149).</summary>
    /// <param name="topLevel">The window.</param>
    Task<string?> OpenFleetFileAsync(TopLevel? topLevel) => Task.FromResult<string?>(null);

    /// <summary>Picks where to save an exported JSON fleet manifest (#2149).</summary>
    /// <param name="topLevel">The window.</param>
    /// <param name="suggestedName">The suggested file name, with its extension.</param>
    Task<string?> SaveFleetJsonAsync(TopLevel? topLevel, string suggestedName) => Task.FromResult<string?>(null);

    /// <summary>Picks where to save an exported CSV fleet table (#2149).</summary>
    /// <param name="topLevel">The window.</param>
    /// <param name="suggestedName">The suggested file name, with its extension.</param>
    Task<string?> SaveFleetCsvAsync(TopLevel? topLevel, string suggestedName) => Task.FromResult<string?>(null);

    /// <summary>Picks where the Report Feedback dialog saves its report, a text file.</summary>
    /// <param name="topLevel">The window.</param>
    /// <param name="suggestedName">The suggested file name, with its extension.</param>
    Task<string?> SaveFeedbackAsync(TopLevel? topLevel, string suggestedName) => Task.FromResult<string?>(null);

    /// <summary>Picks where Export Chart Sheet saves its PDF or PNG output.</summary>
    /// <param name="topLevel">The window.</param>
    /// <param name="suggestedName">The suggested file name, with its extension.</param>
    /// <param name="extension">The preferred extension (<c>.pdf</c> or <c>.png</c>).</param>
    Task<string?> SaveChartSheetAsync(TopLevel? topLevel, string suggestedName, string extension) => Task.FromResult<string?>(null);
}
