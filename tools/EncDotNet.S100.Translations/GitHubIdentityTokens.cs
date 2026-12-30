using System.Net.Http.Headers;
using System.Text.Json;
using Anthropic;
using Anthropic.Core;
using Anthropic.Credentials;

namespace EncDotNet.S100.Translations;

/// <summary>
/// Identity tokens of the GitHub Actions job this runs in. The Claude API
/// exchanges one for an access token of a few minutes, so that no API key has to
/// be stored: https://platform.claude.com/docs/en/manage-claude/wif-providers/github-actions
/// </summary>
/// <remarks>
/// Each token can be exchanged once and access tokens expire during a run, so
/// this asks GitHub for a new one every time instead of reading a file.
/// </remarks>
internal sealed class GitHubIdentityTokens : IIdentityTokenProvider
{
    private const string Audience = "https://api.anthropic.com";

    // A batch that was paid for shouldn't be lost to a short outage.
    private const int MaxRetries = 8;

    private readonly HttpClient _http;
    private readonly string _requestUrl;
    private readonly string _requestToken;

    /// <summary>Creates the provider.</summary>
    /// <param name="http">Sends the requests.</param>
    /// <param name="requestUrl">The job's <c>ACTIONS_ID_TOKEN_REQUEST_URL</c>.</param>
    /// <param name="requestToken">The job's <c>ACTIONS_ID_TOKEN_REQUEST_TOKEN</c>.</param>
    public GitHubIdentityTokens(HttpClient http, string requestUrl, string requestToken)
    {
        _http = http;
        _requestUrl = requestUrl;
        _requestToken = requestToken;
    }

    /// <summary>
    /// Creates a Claude client that signs in as the GitHub Actions job when the
    /// job is set up for it, and otherwise with an API key or the sign-in of
    /// <c>ant auth login</c>.
    /// </summary>
    /// <param name="http">Sends the requests.</param>
    /// <param name="environment">Reads an environment variable.</param>
    public static AnthropicClient CreateClient(HttpClient http, Func<string, string?> environment)
    {
        if (Value("ANTHROPIC_FEDERATION_RULE_ID") is { } rule
            && Value("ANTHROPIC_ORGANIZATION_ID") is { } organization
            && Value("ACTIONS_ID_TOKEN_REQUEST_URL") is { } url
            && Value("ACTIONS_ID_TOKEN_REQUEST_TOKEN") is { } token)
        {
            return new(new ClientOptions
            {
                HttpClient = http,
                MaxRetries = MaxRetries,
                Credentials = new WorkloadIdentityCredentials(new WorkloadIdentityOptions
                {
                    FederationRuleId = rule,
                    OrganizationId = organization,
                    ServiceAccountId = Value("ANTHROPIC_SERVICE_ACCOUNT_ID"),
                    WorkspaceId = Value("ANTHROPIC_WORKSPACE_ID"),
                    IdentityTokenProvider = new GitHubIdentityTokens(http, url, token),
                    HttpClient = http,
                }),
            });
        }

        return new() { HttpClient = http, MaxRetries = MaxRetries };

        // A GitHub Actions variable that doesn't exist is an empty string.
        string? Value(string name) => environment(name) is { Length: > 0 } value ? value : null;
    }

    /// <inheritdoc />
    public async Task<string> GetIdentityTokenAsync(CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{_requestUrl}&audience={Uri.EscapeDataString(Audience)}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _requestToken);
        using var response = await _http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        return json.RootElement.GetProperty("value").GetString()
            ?? throw new InvalidDataException("GitHub answered without an identity token.");
    }
}
