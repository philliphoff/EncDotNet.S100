using System.Globalization;

namespace EncDotNet.S100.Datasets.S101.Validation;

/// <summary>
/// The files an S-101 dataset was read from, and what its exchange set says
/// about them: the base cell, its update files, the catalogue's extent for
/// each and the exchange set's support files.
/// </summary>
/// <remarks>
/// <para>
/// The S-158:101 checks that compare a file with another (an update with its
/// base cell, a cell with its exchange catalogue) or that look at the ISO 8211
/// encoding of an update read this through
/// <see cref="EncDotNet.S100.Validation.ValidationContext.Services"/>:
/// it is its own <see cref="IServiceProvider"/>, so
/// <c>new ValidationContext { Services = files }</c> hands it to
/// <see cref="S101DatasetRules.Default"/>. Without it those checks find nothing.
/// </para>
/// <para>
/// S-158:101 Ed 1.1.0 §6 also names inter-dataset checks between adjacent or
/// intersecting cells (order 4), but its check list defines none yet. A host
/// that adds them can provide its sibling datasets the same way.
/// </para>
/// </remarks>
public sealed class S101DatasetFiles : IServiceProvider
{
    /// <summary>The base cell (<c>.000</c>).</summary>
    public required S101DatasetFile Base { get; init; }

    /// <summary>The update files, in update-number order.</summary>
    public IReadOnlyList<S101DatasetFile> Updates { get; init; } = [];

    /// <summary>
    /// The exchange set's support files (text and pictures), or an empty list
    /// when the dataset wasn't read from an exchange set.
    /// </summary>
    public IReadOnlyList<S101SupportFile> SupportFiles { get; init; } = [];

    /// <inheritdoc/>
    public object? GetService(Type serviceType)
        => serviceType == typeof(S101DatasetFiles) ? this : null;

    /// <summary>The <see cref="S101DatasetFiles"/> a validation context carries, or <see langword="null"/>.</summary>
    public static S101DatasetFiles? From(EncDotNet.S100.Validation.ValidationContext? context)
        => context?.Services?.GetService(typeof(S101DatasetFiles)) as S101DatasetFiles;
}

/// <summary>A dataset file (base cell or update) and the exchange catalogue's metadata for it.</summary>
public sealed class S101DatasetFile
{
    private S101Document? _document;
    private string? _readError;
    private bool _parsed;

    /// <summary>A dataset file with its encoded <paramref name="content"/>.</summary>
    /// <param name="name">The file name, such as <c>101AA00DS0001.001</c>.</param>
    /// <param name="content">The file's ISO 8211 encoding.</param>
    public S101DatasetFile(string name, byte[] content)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(content);
        Name = name;
        Content = content;
    }

    /// <summary>The file name.</summary>
    public string Name { get; }

    /// <summary>The file's ISO 8211 encoding.</summary>
    public byte[] Content { get; }

    /// <summary>
    /// The update number the extension gives (0 for <c>.000</c>), or
    /// <see langword="null"/> when the extension isn't three digits.
    /// </summary>
    public int? ExtensionNumber
    {
        get
        {
            var extension = Path.GetExtension(Name).TrimStart('.');
            return extension.Length == 3 && int.TryParse(extension, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
        }
    }

    /// <summary>
    /// The exchange catalogue's extent for the file (its
    /// <c>S100_DatasetDiscoveryMetadata</c> bounding box and polygons), or
    /// <see langword="null"/> when there's no catalogue entry.
    /// </summary>
    public S101CatalogueExtent? CatalogueExtent { get; init; }

    /// <summary>
    /// The exchange catalogue's <c>updateNumber</c> for the file, or
    /// <see langword="null"/> when there's no catalogue entry.
    /// </summary>
    public int? CatalogueUpdateNumber { get; init; }

    /// <summary>The file parsed, or <see langword="null"/> when it can't be read (<see cref="ReadError"/> says why).</summary>
    public S101Document? Document
    {
        get
        {
            Parse();
            return _document;
        }
    }

    /// <summary>Why the file couldn't be read, or <see langword="null"/>.</summary>
    public string? ReadError
    {
        get
        {
            Parse();
            return _readError;
        }
    }

    private void Parse()
    {
        if (_parsed) return;
        _parsed = true;
        try
        {
            _document = S101DocumentReader.ReadFromStream(new MemoryStream(Content, writable: false));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _readError = ex.Message;
        }
    }
}

/// <summary>
/// The extent the exchange catalogue gives a dataset (S-100 Part 17
/// <c>S100_DatasetDiscoveryMetadata</c> <c>boundingBox</c> and the
/// <c>boundingPolygon</c>s of its data coverages), in degrees.
/// </summary>
/// <param name="South">The southernmost latitude.</param>
/// <param name="West">The westernmost longitude.</param>
/// <param name="North">The northernmost latitude.</param>
/// <param name="East">The easternmost longitude.</param>
public sealed record S101CatalogueExtent(double South, double West, double North, double East)
{
    /// <summary>
    /// The bounding polygons, each a ring of (latitude, longitude) positions
    /// as the catalogue writes them. Some catalogues put longitude first.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<(double Latitude, double Longitude)>> BoundingPolygons { get; init; } = [];
}

/// <summary>A support file of the exchange set (S-100 Part 17 <c>S100_SupportFileDiscoveryMetadata</c>).</summary>
/// <param name="Name">The file name.</param>
/// <param name="Read">Reads the file's content; returns <see langword="null"/> when it is missing.</param>
public sealed record S101SupportFile(string Name, Func<byte[]?> Read);
