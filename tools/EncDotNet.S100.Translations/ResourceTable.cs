using System.Globalization;

namespace EncDotNet.S100.Translations;

/// <summary>A <c>.resx</c> file of English text and its translations.</summary>
/// <param name="Name">The file name without <c>.resx</c>, such as <c>Strings</c>.</param>
/// <param name="Path">The English file.</param>
/// <param name="Translations">The translated files by their language tag, as written in the file name.</param>
internal sealed record ResourceTable(string Name, string Path, IReadOnlyDictionary<string, string> Translations)
{
    private const string Extension = ".resx";

    /// <summary>Finds the tables in the <c>src</c> folder of a repository.</summary>
    /// <param name="root">The repository's folder.</param>
    public static IReadOnlyList<ResourceTable> Find(string root)
    {
        var files = Directory.EnumerateFiles(System.IO.Path.Combine(root, "src"), "*" + Extension, SearchOption.AllDirectories)
            .Where(f => !System.IO.Path.GetRelativePath(root, f).Split(System.IO.Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj"))
            .Order(StringComparer.Ordinal)
            .ToHashSet(StringComparer.Ordinal);
        // Strings.fr.resx is a translation because Strings.resx is beside it.
        var byEnglish = files.ToLookup(f => English(f) is { } english && files.Contains(english) ? english : null);
        return
        [
            .. byEnglish[null].Select(f => new ResourceTable(
                System.IO.Path.GetFileNameWithoutExtension(f),
                f,
                byEnglish[f].ToDictionary(t => System.IO.Path.GetExtension(System.IO.Path.GetFileNameWithoutExtension(t))[1..], StringComparer.Ordinal))),
        ];
    }

    /// <summary>The repository <paramref name="folder"/> is in, or <see langword="null"/>.</summary>
    /// <param name="folder">The folder to start from.</param>
    public static string? FindRoot(string folder)
    {
        for (var directory = new DirectoryInfo(folder); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(System.IO.Path.Combine(directory.FullName, "EncDotNet.S100.slnx")))
                return directory.FullName;
        }

        return null;
    }

    /// <summary>The language of a tag; <see langword="null"/> when .NET wouldn't look for a file named by it.</summary>
    /// <param name="tag">The language tag, such as <c>pt-BR</c>.</param>
    public static CultureInfo? Language(string tag)
    {
        try
        {
            // The name has to match exactly where file names are case-sensitive.
            var culture = CultureInfo.GetCultureInfo(tag, predefinedOnly: true);
            return culture.Name == tag ? culture : null;
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    private static string? English(string file)
    {
        var name = System.IO.Path.GetFileNameWithoutExtension(file);
        return System.IO.Path.HasExtension(name)
            ? System.IO.Path.Combine(System.IO.Path.GetDirectoryName(file) ?? "", System.IO.Path.GetFileNameWithoutExtension(name) + Extension)
            : null;
    }
}
