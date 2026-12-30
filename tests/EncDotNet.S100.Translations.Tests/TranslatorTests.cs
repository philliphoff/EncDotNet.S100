using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Anthropic;

namespace EncDotNet.S100.Translations.Tests;

/// <summary>The translate command (#2251), with made-up answers instead of the Claude API.</summary>
public sealed class TranslatorTests : IDisposable
{
    private const string Header = "  <resheader name=\"version\">\n    <value>2.0</value>\n  </resheader>\n";

    private readonly string _root = Directory.CreateTempSubdirectory("translator-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task A_new_language_gets_a_file_in_the_order_of_the_English()
    {
        Write("Strings.resx", Header, ("Close", "Close", null), ("Depth", "Depth: {0:0.0} m", "Safety: a depth."));

        var result = await Run(new FakeService(t => t.English.ToUpperInvariant()));

        Assert.Equal(Resx(Header, ("Close", "CLOSE", Machine("Close")), ("Depth", "DEPTH: {0:0.0} M", Machine("Depth: {0:0.0} m"))), Read("Strings.nb.resx"));
        Assert.Equal((2, 2, 2), (result.Languages[0].Waiting, result.Languages[0].Asked, result.Languages[0].Translated));
        Assert.Empty(CheckCommand.Run(_root, ResourceTable.Find(_root), annotate: false).Problems);
        Assert.False(result.Failed);
    }

    [Fact]
    public async Task Only_missing_and_outdated_strings_change()
    {
        Write("Strings.resx", "", ("First", "First", null), ("Kept", "Kept", null), ("New", "New", null), ("Old", "Old, changed", null), ("Last", "Last", null));
        Write("Strings.nb.resx", "",
            ("Kept", "Beholdt", Reviewed("Kept")), ("Old", "Gammel", Reviewed("Old")), ("Last", "Sist", Machine("Last")));
        var service = new FakeService(t => "ny " + t.Key);

        await Run(service);

        Assert.Equal(Resx("",
            ("First", "ny First", Machine("First")), ("Kept", "Beholdt", Reviewed("Kept")), ("New", "ny New", Machine("New")),
            ("Old", "ny Old", Machine("Old, changed")), ("Last", "Sist", Machine("Last"))), Read("Strings.nb.resx"));
        var question = Assert.Single(service.Questions);
        Assert.Equal([null, null, "Gammel"], question.Strings.Select(s => s.Previous));
        Assert.Equal([("Kept", "Beholdt"), ("Last", "Sist")], question.Nearby.Select(n => (n.Key, n.Translation)));
    }

    [Fact]
    public async Task Everything_translated_asks_nothing()
    {
        Write("Strings.resx", "", ("Close", "Close", null));
        Write("Strings.nb.resx", "", ("Close", "Lukk", Machine("Close")));
        var service = new FakeService(t => t.English);

        var result = await Run(service);

        Assert.Empty(service.Requests);
        Assert.False(result.Failed);
        Assert.Contains("already translated", Translator.Report(result));
    }

    [Fact]
    public async Task Translations_that_would_show_wrong_text_are_left_out_and_reported()
    {
        Write("Strings.resx", "", ("A", "{0} m", null), ("B", "Fine", null), ("C", "Gone", null), ("D", "Bell", null));

        var result = await Run(new FakeService(t => t.Key switch { "A" => "{1} m", "B" => "Fint", "D" => "\a", _ => null }));

        Assert.Equal(Resx("", ("B", "Fint", Machine("Fine"))), Read("Strings.nb.resx"));
        Assert.Equal(3, result.Languages[0].Failures.Count);
        var report = Translator.Report(result);
        Assert.Contains("| nb | 1 | 3 | 3 |", report);
        Assert.Contains("`A`: It lacks {0}. It has {1}", report);
        Assert.Contains("`C`: It wasn't in the answer.", report);
    }

    [Fact]
    public async Task Spaces_at_the_ends_stay_as_in_the_English()
    {
        Write("Strings.resx", "", ("Join", ", and ", null));

        await Run(new FakeService(_ => ", og"));

        Assert.Contains("<value>, og </value>", Read("Strings.nb.resx"));
    }

    [Theory]
    [InlineData("nb", "Laster inn…", "Laster inn …")]
    [InlineData("nb", "Laster inn …", "Laster inn …")]
    [InlineData("nb", "Laster inn {0}…", "Laster inn {0} …")]
    [InlineData("nb", "Laster inn {0} fra https://…/a.xml", "Laster inn {0} fra https://…/a.xml")]
    [InlineData("sv", "Ansluter…", "Ansluter …")]
    [InlineData("da", "Omdøb kort…", "Omdøb kort …")]
    [InlineData("fr", "Chargement de {0}…", "Chargement de {0}…")]
    [InlineData("fr", "Zones : {0} ; prêt ?", "Zones\u00A0: {0}\u00A0; prêt\u00A0?")]
    [InlineData("fr", "Ouvrir « {0}\u202F»", "Ouvrir «\u00A0{0}\u00A0»")]
    [InlineData("fr", "à 12:30, https://a", "à 12:30, https://a")]
    [InlineData("fr", "L'heure d'{0}", "L’heure d’{0}")]
    [InlineData("fr", "Le {0:d' de 'MMMM ; yyyy}", "Le {0:d' de 'MMMM ; yyyy}")]
    [InlineData("it", "Livello dell'acqua", "Livello dell’acqua")]
    [InlineData("it", "Pronto ?", "Pronto ?")]
    [InlineData("tr", "SoundCharts'ın S-104'ün", "SoundCharts’ın S-104’ün")]
    [InlineData("tr", "42'N {0:d' de 'MMMM}", "42'N {0:d' de 'MMMM}")]
    [InlineData("nl", "ETA's", "ETA's")]
    public async Task Punctuation_is_as_the_language_has_it(string language, string answer, string expected)
    {
        Write("Strings.resx", "", ("Loading", "Loading" + string.Concat(Regex.Matches(answer, @"\{.*?\}")), null));

        await Run(new FakeService(_ => answer), language);

        Assert.Contains($"<value>{expected}</value>", Read($"Strings.{language}.resx"));
    }

    [Fact]
    public async Task Plural_forms_are_asked_for_together_with_their_numbers()
    {
        Write("Strings.resx", "", ("Ships_one", "One ship", null), ("Ships_other", "{0} ships", null));
        var service = new FakeService(t => "{0} statki");

        await Run(service, "pl");

        Assert.Equal(["Ships_few", "Ships_many", "Ships_one"], Assert.Single(service.Questions).Strings.Select(s => s.Key).Order(StringComparer.Ordinal));
        Assert.Contains(service.Questions[0].Strings, s => s.Plural == "The \"few\" form, for numbers such as 2, 3, 4, 22, 23. It has to show the number: {0}.");
    }

    [Fact]
    public async Task Terms_are_chosen_once_and_before_the_strings()
    {
        Write("Strings.resx", "", ("Draft", "Draft", null), ("Close", "Close", null));
        WriteGlossary("""{ "terms": [{ "term": "draft", "meaning": "Depth." }, { "term": "bow", "meaning": "Front." }], "keep": [] }""");
        File.WriteAllText(GlossaryPath("glossary.nb.json"), """{ "bow": "baug" }""");
        var service = new FakeService(t => t.Key) { Term = t => t.Term == "draft" ? "dypgående" : null };

        var result = await Run(service);

        Assert.Equal("{\n  \"draft\": \"dypgående\",\n  \"bow\": \"baug\"\n}\n", File.ReadAllText(GlossaryPath("glossary.nb.json")));
        Assert.Equal(["terms_nb", "nb_0"], service.Requests.Select(r => r.Id));
        Assert.Equal(new ListedTerm("draft", "Depth.", "dypgående"), Assert.Single(service.Questions[0].Terms));
        Assert.Contains("- draft: dypgående", Translator.Report(result));
    }

    [Fact]
    public async Task Without_its_terms_a_language_is_not_translated()
    {
        Write("Strings.resx", "", ("Draft", "Draft", null));
        WriteGlossary("""{ "terms": [{ "term": "draft", "meaning": "Depth." }], "keep": [] }""");

        var result = await Run(new FakeService(t => t.Key) { Term = _ => null });

        Assert.True(result.Failed);
        Assert.False(File.Exists(Path.Combine(_root, "src", "Strings.nb.resx")));
        Assert.Contains("1 glossary terms have no translation", Translator.Report(result));
    }

    [Theory]
    [InlineData("de", true)]
    [InlineData("fr", false)]
    public async Task Every_question_says_how_to_write_the_language(string language, bool hasStyle)
    {
        Write("Strings.resx", "", [.. Enumerable.Range(0, Translator.StringsPerRequest + 1).Select(i => ($"Key{i}", $"Text {i}", (string?)null))]);
        WriteGlossary("""{ "terms": [], "keep": [], "styles": { "de": "Address the user as \"Sie\"." } }""");
        var service = new FakeService(t => t.Key);

        await Run(service, language);

        Assert.Equal(2, service.Requests.Count);
        Assert.All(service.Requests, r => Assert.Equal(hasStyle, r.Instructions.Contains("\n- Address the user as \"Sie\".")));
    }

    [Theory]
    [InlineData(10)]
    [InlineData(95)]
    [InlineData(1000)]
    public async Task A_limit_takes_a_sample_from_everywhere(int limit)
    {
        Write("Strings.resx", "", [.. Enumerable.Range(0, 200).Select(i => ($"Key{i:000}", $"Text {i}", (string?)null))]);
        var service = new FakeService(t => t.Key);

        var result = await Run(service, limit: limit);

        var keys = service.Questions.SelectMany(q => q.Strings).Select(s => int.Parse(s.Key[3..])).ToList();
        Assert.Equal(Math.Min(limit, 200), keys.Count);
        Assert.Equal(keys.Count, keys.Distinct().Count());
        Assert.InRange(keys.Max(), 170, 199);
        Assert.All(service.Questions, q => Assert.InRange(q.Strings.Count, 1, Translator.StringsPerRequest));
        Assert.Equal(200 - keys.Count, result.Languages[0].Waiting - result.Languages[0].Translated);
    }

    [Fact]
    public async Task Claude_gets_a_batch_and_its_answers_are_matched_by_id()
    {
        var api = new FakeApi(
            Succeeded("b", "end_turn", """{"translations":[{"id":0,"text":"Lukk"}]}"""),
            Succeeded("c", "refusal", "No"),
            """{"custom_id":"d","result":{"type":"errored","error":{"type":"error","request_id":"r","error":{"type":"invalid_request_error","message":"Bad schema"}}}}""",
            """{"custom_id":"e","result":{"type":"expired"}}""",
            Succeeded("a", "end_turn", """{"translations":[]}"""));

        var answers = await Ask(api, TimeSpan.FromMinutes(1), "a", "b", "c", "d", "e");

        Assert.Equal("""{"translations":[{"id":0,"text":"Lukk"}]}""", answers["b"].Text);
        Assert.Equal((11, 7), (answers["b"].InputTokens, answers["b"].OutputTokens));
        Assert.Contains("refusal", answers["c"].Error);
        Assert.Equal(11, answers["c"].InputTokens);
        Assert.Contains("Bad schema", answers["d"].Error);
        Assert.Contains("in time", answers["e"].Error);
        Assert.False(api.Canceled);

        using var sent = JsonDocument.Parse(api.Created ?? "");
        var first = sent.RootElement.GetProperty("requests")[0];
        Assert.Equal("a", first.GetProperty("custom_id").GetString());
        var parameters = first.GetProperty("params");
        Assert.Equal("claude-opus-5-6", parameters.GetProperty("model").GetString());
        Assert.Equal("How", parameters.GetProperty("system").GetString());
        Assert.Equal("What", parameters.GetProperty("messages")[0].GetProperty("content").GetString());
        Assert.Equal("medium", parameters.GetProperty("output_config").GetProperty("effort").GetString());
        var format = parameters.GetProperty("output_config").GetProperty("format");
        Assert.Equal("json_schema", format.GetProperty("type").GetString());
        Assert.False(format.GetProperty("schema").GetProperty("additionalProperties").GetBoolean());
    }

    [Fact]
    public async Task A_batch_that_takes_too_long_is_canceled_and_what_is_done_is_used()
    {
        var api = new FakeApi(Succeeded("a", "end_turn", "{}"), """{"custom_id":"b","result":{"type":"canceled"}}""");

        var answers = await Ask(api, TimeSpan.Zero, "a", "b");

        Assert.True(api.Canceled);
        Assert.Equal("{}", answers["a"].Text);
        Assert.NotNull(answers["b"].Error);
    }

    [Fact]
    public async Task A_GitHub_job_signs_in_with_its_identity_token_instead_of_a_key()
    {
        var api = new FakeApi(Succeeded("a", "end_turn", "{}"));
        using var http = new HttpClient(api);
        using var client = GitHubIdentityTokens.CreateClient(http, name => name switch
        {
            "ANTHROPIC_FEDERATION_RULE_ID" => "fdrl_1",
            "ANTHROPIC_ORGANIZATION_ID" => "00000000-0000-0000-0000-000000000001",
            "ACTIONS_ID_TOKEN_REQUEST_URL" => "https://github.test/token?api-version=2",
            "ACTIONS_ID_TOKEN_REQUEST_TOKEN" => "job",
            // A GitHub Actions variable nobody set.
            "ANTHROPIC_WORKSPACE_ID" => "",
            _ => null,
        });

        await new ClaudeTranslationService(client, TimeSpan.FromMinutes(1), TimeSpan.Zero, _ => { })
            .AskAsync([new("a", "How", "What")], TestContext.Current.CancellationToken);

        Assert.Equal("Bearer job https://github.test/token?api-version=2&audience=https%3A%2F%2Fapi.anthropic.com", api.IdentityRequest);
        Assert.Contains("\"assertion\":\"identity\"", api.Exchanged);
        Assert.Contains("\"federation_rule_id\":\"fdrl_1\"", api.Exchanged);
        Assert.DoesNotContain("workspace_id", api.Exchanged);
        Assert.Equal("Bearer sk-ant-oat01-test", api.Authorization);
    }

    private static async Task<IReadOnlyDictionary<string, ServiceAnswer>> Ask(FakeApi api, TimeSpan wait, params string[] ids)
    {
        using var http = new HttpClient(api);
        using var client = new AnthropicClient { ApiKey = "test", HttpClient = http, MaxRetries = 0 };
        return await new ClaudeTranslationService(client, wait, TimeSpan.Zero, _ => { })
            .AskAsync([.. ids.Select(i => new ServiceRequest(i, "How", "What"))], TestContext.Current.CancellationToken);
    }

    private static string Succeeded(string id, string stopReason, string text)
        => $$"""{"custom_id":"{{id}}","result":{"type":"succeeded","message":{"id":"m","type":"message","role":"assistant","model":"claude-opus-5-6","content":[{"type":"text","text":{{JsonSerializer.Serialize(text)}} }],"stop_reason":"{{stopReason}}","stop_sequence":null,"usage":{"input_tokens":11,"output_tokens":7} } } }""";

    private Task<TranslatorResult> Run(FakeService service, string language = "nb", int limit = 1000)
        => new Translator(_root, service).RunAsync([language], limit, TestContext.Current.CancellationToken);

    private static string Reviewed(string english) => $"reviewed {TranslationState.Hash(english)}";

    private static string Machine(string english) => $"machine {TranslationState.Hash(english)}";

    private static string Resx(string header, params (string Key, string Value, string? Comment)[] entries)
        => "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<root>\n" + header
            + string.Concat(entries.Select(e =>
                $"  <data name=\"{e.Key}\" xml:space=\"preserve\">\n    <value>{e.Value}</value>\n"
                + (e.Comment is null ? "" : $"    <comment>{e.Comment}</comment>\n")
                + "  </data>\n"))
            + "</root>";

    private void Write(string name, string header, params (string Key, string Value, string? Comment)[] entries)
    {
        Directory.CreateDirectory(Path.Combine(_root, "src"));
        File.WriteAllText(Path.Combine(_root, "src", name), Resx(header, entries));
    }

    private string Read(string name) => File.ReadAllText(Path.Combine(_root, "src", name)).TrimEnd('\n');

    private string GlossaryPath(string name) => Path.Combine(_root, "tools", "EncDotNet.S100.Translations", name);

    private void WriteGlossary(string json)
    {
        Directory.CreateDirectory(GlossaryPath(""));
        File.WriteAllText(GlossaryPath("glossary.json"), json);
    }

    /// <summary>Answers by a rule; <see langword="null"/> leaves a text out of the answer.</summary>
    private sealed class FakeService(Func<TextToTranslate, string?> translate) : ITranslationService
    {
        public Func<TermToTranslate, string?> Term { get; init; } = t => t.Term;

        public List<ServiceRequest> Requests { get; } = [];

        public List<StringQuestion> Questions { get; } = [];

        public Task<IReadOnlyDictionary<string, ServiceAnswer>> AskAsync(IReadOnlyList<ServiceRequest> requests, CancellationToken cancellationToken)
        {
            Requests.AddRange(requests);
            return Task.FromResult<IReadOnlyDictionary<string, ServiceAnswer>>(requests.ToDictionary(r => r.Id, Answer));
        }

        private ServiceAnswer Answer(ServiceRequest request)
        {
            IEnumerable<(int Id, string? Text)> texts;
            if (request.Id.StartsWith("terms_", StringComparison.Ordinal))
            {
                texts = (JsonSerializer.Deserialize(request.Content, ServiceJson.Default.IReadOnlyListTermToTranslate) ?? []).Select(t => (t.Id, Term(t)));
            }
            else
            {
                var question = JsonSerializer.Deserialize(request.Content, ServiceJson.Default.StringQuestion);
                Assert.NotNull(question);
                Questions.Add(question);
                texts = question.Strings.Select(t => (t.Id, translate(t)));
            }

            var answer = new ServiceTranslations([.. texts.Where(t => t.Text is not null).Select(t => new ServiceTranslation(t.Id, t.Text ?? ""))]);
            return new(JsonSerializer.Serialize(answer, ServiceJson.Default.ServiceTranslations), null, 1000, 100);
        }
    }

    /// <summary>The batch endpoints of the Claude API: a batch ends when it was looked at once.</summary>
    private sealed class FakeApi(params string[] results) : HttpMessageHandler
    {
        public string? Created { get; private set; }

        public bool Canceled { get; private set; }

        public string? IdentityRequest { get; private set; }

        public string? Exchanged { get; private set; }

        public string? Authorization { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.AbsolutePath ?? "";
            string body;
            if (request.RequestUri?.Host == "github.test")
            {
                IdentityRequest = $"{request.Headers.Authorization} {request.RequestUri.AbsoluteUri}";
                body = """{"value":"identity"}""";
            }
            else if (path.EndsWith("/oauth/token", StringComparison.Ordinal))
            {
                Exchanged = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
                body = """{"access_token":"sk-ant-oat01-test","token_type":"Bearer","expires_in":600,"scope":"workspace:developer"}""";
            }
            else if (path.EndsWith("/results", StringComparison.Ordinal))
            {
                body = string.Join('\n', results) + "\n";
            }
            else if (path.EndsWith("/cancel", StringComparison.Ordinal))
            {
                Canceled = true;
                body = Batch("canceling");
            }
            else if (request.Method == HttpMethod.Post)
            {
                Authorization = request.Headers.Authorization?.ToString();
                Created = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
                body = Batch("in_progress");
            }
            else
            {
                body = Batch("ended");
            }

            return new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json"), RequestMessage = request };
        }

        private static string Batch(string status) => $$"""
            {"id":"msgbatch_1","type":"message_batch","processing_status":"{{status}}",
             "request_counts":{"processing":0,"succeeded":0,"errored":0,"canceled":0,"expired":0},
             "ended_at":null,"created_at":"2026-12-28T00:00:00Z","expires_at":"2026-12-29T00:00:00Z",
             "archived_at":null,"cancel_initiated_at":null,"results_url":"https://api.anthropic.com/v1/messages/batches/msgbatch_1/results"}
            """;
    }
}
