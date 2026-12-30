namespace EncDotNet.S100.Translations;

/// <summary>One question to a translation service.</summary>
/// <param name="Id">Names it in the answers: letters, digits, <c>-</c> and <c>_</c>, at most 64.</param>
/// <param name="Instructions">How to translate.</param>
/// <param name="Content">What to translate, as JSON.</param>
internal sealed record ServiceRequest(string Id, string Instructions, string Content);

/// <summary>The answer to a <see cref="ServiceRequest"/>.</summary>
/// <param name="Text">The JSON of a <see cref="ServiceTranslations"/>; <see langword="null"/> when there is no answer.</param>
/// <param name="Error">Why there is no answer.</param>
/// <param name="InputTokens">Tokens read, which cost something even without a usable answer.</param>
/// <param name="OutputTokens">Tokens written.</param>
internal sealed record ServiceAnswer(string? Text, string? Error, long InputTokens = 0, long OutputTokens = 0);

/// <summary>Translates text; the real one is <see cref="ClaudeTranslationService"/>.</summary>
internal interface ITranslationService
{
    /// <summary>Answers questions, each on its own.</summary>
    /// <param name="requests">The questions.</param>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <returns>The answers by <see cref="ServiceRequest.Id"/>. One may be missing.</returns>
    Task<IReadOnlyDictionary<string, ServiceAnswer>> AskAsync(IReadOnlyList<ServiceRequest> requests, CancellationToken cancellationToken);
}
