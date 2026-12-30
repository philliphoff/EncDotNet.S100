namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>A choice in Settings → General's Language list (#2248).</summary>
/// <param name="Tag">The language tag, or <see langword="null"/> for the system's language.</param>
/// <param name="Name">What the list shows: the language's own name, or the system choice.</param>
internal sealed record UiLanguageOption(string? Tag, string Name)
{
    /// <inheritdoc />
    public override string ToString() => Name;
}
