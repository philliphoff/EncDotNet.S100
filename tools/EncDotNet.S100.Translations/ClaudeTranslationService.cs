using System.Text.Json;
using Anthropic;
using Anthropic.Models.Messages;
using Anthropic.Models.Messages.Batches;

namespace EncDotNet.S100.Translations;

/// <summary>
/// Translates with the Claude API. It uses message batches, which cost half as
/// much and usually finish within an hour.
/// </summary>
/// <remarks>
/// Batches can't fall back to another model, so what the model refuses isn't
/// translated and is reported. Claude Opus 5.6 needs 30 days of data retention;
/// everything sent is in this public repository.
/// </remarks>
internal sealed class ClaudeTranslationService : ITranslationService
{
    /// <summary>The model.</summary>
    public const string ModelId = "claude-opus-5-6";

    // US dollars per million tokens in a batch: https://platform.claude.com/docs/en/build-with-claude/batch-processing#pricing
    private const decimal InputPrice = 2m;
    private const decimal OutputPrice = 10m;

    // Room for the answer and for thinking about it, which counts too.
    private const int MaxTokens = 32000;

    private readonly IAnthropicClient _client;
    private readonly TimeSpan _wait;
    private readonly TimeSpan _pollInterval;
    private readonly Action<string> _log;

    /// <summary>Creates the service.</summary>
    /// <param name="client">The API client.</param>
    /// <param name="wait">How long to wait for each batch. After that it is canceled, and what was done by then is used.</param>
    /// <param name="pollInterval">How often to look whether a batch is done.</param>
    /// <param name="log">Gets a line about each batch.</param>
    public ClaudeTranslationService(IAnthropicClient client, TimeSpan wait, TimeSpan pollInterval, Action<string> log)
    {
        _client = client;
        _wait = wait;
        _pollInterval = pollInterval;
        _log = log;
    }

    /// <summary>What tokens cost in US dollars, at the prices when this was written.</summary>
    /// <param name="inputTokens">Tokens read.</param>
    /// <param name="outputTokens">Tokens written.</param>
    public static decimal Cost(long inputTokens, long outputTokens)
        => ((inputTokens * InputPrice) + (outputTokens * OutputPrice)) / 1_000_000m;

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<string, ServiceAnswer>> AskAsync(IReadOnlyList<ServiceRequest> requests, CancellationToken cancellationToken)
    {
        var batch = await _client.Messages.Batches.Create(
            new BatchCreateParams { Requests = [.. requests.Select(Request)] }, cancellationToken);
        _log($"Batch {batch.ID}: {requests.Count} requests.");

        var started = TimeProvider.System.GetTimestamp();
        var canceled = false;
        while (batch.ProcessingStatus != ProcessingStatus.Ended)
        {
            if (!canceled && TimeProvider.System.GetElapsedTime(started) >= _wait)
            {
                _log($"Batch {batch.ID} took too long. Canceling it and using what is done.");
                await _client.Messages.Batches.Cancel(batch.ID, cancellationToken: cancellationToken);
                canceled = true;
            }

            await Task.Delay(_pollInterval, cancellationToken);
            batch = await _client.Messages.Batches.Retrieve(batch.ID, cancellationToken: cancellationToken);
        }

        var answers = new Dictionary<string, ServiceAnswer>(StringComparer.Ordinal);
        await foreach (var item in _client.Messages.Batches.ResultsStreaming(batch.ID, cancellationToken: cancellationToken))
            answers[item.CustomID] = Answer(item.Result);
        _log($"Batch {batch.ID}: {answers.Values.Count(a => a.Text is not null)} answers.");
        return answers;
    }

    private static Request Request(ServiceRequest request) => new()
    {
        CustomID = request.Id,
        Params = new()
        {
            Model = ModelId,
            MaxTokens = MaxTokens,
            System = request.Instructions,
            Messages = [new UserMessageParam { Content = request.Content }],
            OutputConfig = new()
            {
                Effort = Effort.Medium,
                Format = new() { Schema = Schema() },
            },
        },
    };

    // The schema of ServiceTranslations.
    private static Dictionary<string, JsonElement> Schema()
    {
        using var schema = JsonDocument.Parse("""
            {
              "type": "object",
              "properties": {
                "translations": {
                  "type": "array",
                  "items": {
                    "type": "object",
                    "properties": { "id": { "type": "integer" }, "text": { "type": "string" } },
                    "required": ["id", "text"],
                    "additionalProperties": false
                  }
                }
              },
              "required": ["translations"],
              "additionalProperties": false
            }
            """);
        return schema.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone(), StringComparer.Ordinal);
    }

    private static ServiceAnswer Answer(MessageBatchResult result)
    {
        if (result.TryPickErrored(out var errored))
            return new(null, $"The API reported an error: {errored.Error.Error.Message}");
        if (!result.TryPickSucceeded(out var succeeded))
            return new(null, "It wasn't done in time.");

        var message = succeeded.Message;
        var stop = message.StopReason?.Raw();
        // A refusal, the token limit and schema_enforcement_failed all leave text that can't be used.
        return stop == "end_turn"
            ? new(string.Concat(message.Content.Select(b => b.Value).OfType<TextBlock>().Select(b => b.Text)), null, message.Usage.InputTokens, message.Usage.OutputTokens)
            : new(null, $"Claude stopped early ({stop}).", message.Usage.InputTokens, message.Usage.OutputTokens);
    }
}
