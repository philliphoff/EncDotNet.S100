using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Feeds;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using EncDotNet.S100.Cli.Infrastructure.Tiles;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// The serve commands' logging (issues #2205, #2206): levels by category,
/// a request log without client addresses unless their category is named, and
/// access tokens masked in every entry.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class ServeLoggingTests : IDisposable
{
    private const string Token = "Secret-Token_42";
    private readonly string _root = Directory.CreateTempSubdirectory("serve-logging-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static string? NoEnvironment(string name) => null;

    private static LogOptions Options(string[] levels, bool verbose = false, string? format = null, string? variable = null) =>
        LogOptions.Create(LogDestination.Server, levels, verbose, format, name => name == LogOptions.LevelVariable ? variable : null);

    /// <summary>A factory with the levels of <paramref name="options"/> whose entries go to <paramref name="entries"/>.</summary>
    private static CliLoggerFactory Capture(LogOptions options, EntryList entries) =>
        new(LoggerFactory.Create(builder =>
        {
            CliLoggerFactory.Filter(builder, options);
            builder.AddProvider(entries);
        }));

    private string TileSet()
    {
        var folder = Path.Combine(_root, "tiles");
        Directory.CreateDirectory(Path.Combine(folder, "3", "2"));
        File.WriteAllBytes(Path.Combine(folder, "3", "2", "1.png"), [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        File.WriteAllText(Path.Combine(folder, "tiles.json"), """{"tilejson":"3.0.0","tiles":["{z}/{x}/{y}.png"],"minzoom":3,"maxzoom":3,"bounds":[-180,-85,180,85]}""");
        return folder;
    }

    [Fact]
    public void Requests_are_on_and_client_addresses_off_by_default()
    {
        using var loggers = Capture(Options([]), new EntryList());

        Assert.True(loggers.CreateLogger(LogCategories.Requests).IsEnabled(LogLevel.Information));
        Assert.False(loggers.CreateLogger(LogCategories.ClientAddress).IsEnabled(LogLevel.Critical));
        Assert.False(loggers.CreateLogger("Microsoft.AspNetCore.Hosting.Diagnostics").IsEnabled(LogLevel.Information));
        Assert.True(loggers.CreateLogger("Microsoft.AspNetCore.Server.Kestrel").IsEnabled(LogLevel.Warning));
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "trace")]
    [InlineData(false, "S100=trace")]
    [InlineData(false, "S100.Http=trace")]
    public void No_general_level_turns_client_addresses_on(bool verbose, string? level)
    {
        using var loggers = Capture(Options(level is null ? [] : [level], verbose), new EntryList());

        Assert.True(loggers.CreateLogger(LogCategories.Requests).IsEnabled(LogLevel.Debug));
        Assert.False(loggers.CreateLogger(LogCategories.ClientAddress).IsEnabled(LogLevel.Critical));
    }

    [Fact]
    public void The_option_wins_over_verbose_and_the_environment()
    {
        var options = Options(["S100.Tiles=error"], verbose: true, variable: "warning, S100.Tiles=trace,s100.http.requests=none");

        Assert.Equal(LogLevel.Debug, options.Levels[string.Empty]);
        Assert.Equal(LogLevel.Error, options.Levels[LogCategories.Tiles]);
        Assert.Equal(LogLevel.None, options.Levels[LogCategories.Requests]);
    }

    [Theory]
    [InlineData("loud")]
    [InlineData("3")]
    [InlineData("=debug")]
    [InlineData("S100.Tiles=")]
    [InlineData("S100.*.*=debug")]
    public void A_bad_level_is_refused_naming_where_it_came_from(string value)
    {
        var option = Assert.Throws<FormatException>(() => Options([value]));
        Assert.StartsWith("--log-level:", option.Message, StringComparison.Ordinal);

        var variable = Assert.Throws<FormatException>(() => Options([], variable: value));
        Assert.StartsWith("S100_LOG_LEVEL:", variable.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_format_is_text_or_json_from_the_option_or_the_environment()
    {
        string? Json(string name) => name == LogOptions.FormatVariable ? "json" : null;

        Assert.False(LogOptions.Create(LogDestination.Server, [], false, null, NoEnvironment).Json);
        Assert.True(LogOptions.Create(LogDestination.Server, [], false, null, Json).Json);
        Assert.False(LogOptions.Create(LogDestination.Server, [], false, "TEXT", Json).Json);
        Assert.Throws<FormatException>(() => Options([], format: "xml"));
    }

    [Theory]
    [InlineData("/secret/3/2/1.png", true, "/***/3/2/1.png")]
    [InlineData("/secret", true, "/***")]
    [InlineData("/", true, "/")]
    [InlineData("/3/2/1.png", false, "/3/2/1.png")]
    [InlineData("/a\nfake entry\u001b[31m", false, "/a%0Afake%20entry%1B%5B31m")]
    public void A_logged_path_masks_the_token_segment_and_cannot_break_a_line(string path, bool tokenInPath, string expected) =>
        Assert.Equal(expected, RequestLogging.DisplayPath(new PathString(path), tokenInPath));

    [Fact]
    public void An_ipv4_client_of_an_ipv6_socket_shows_as_ipv4()
    {
        Assert.Equal("192.168.1.105", RequestLogging.DisplayAddress(IPAddress.Parse("::ffff:192.168.1.105")));
        Assert.Equal("::1", RequestLogging.DisplayAddress(IPAddress.IPv6Loopback));
    }

    [Fact]
    public void A_secret_is_masked_in_messages_fields_exceptions_and_scopes()
    {
        var entries = new EntryList();
        using var loggers = Capture(Options([]), entries);
        loggers.Redact(Token);
        var logger = loggers.CreateLogger("Any");

        using (logger.BeginScope(new Dictionary<string, object?> { ["RequestPath"] = new PathString("/" + Token + "/x") }))
        {
            // ASP.NET Core matches the token without regard to case.
            logger.LogWarning(
                new InvalidOperationException("outer", new IOException("at /" + Token)),
                "Failed {Path}", "/" + Token.ToUpperInvariant() + "/3");
        }

        var entry = Assert.Single(entries.All);
        Assert.Contains("Failed /***/3", entry, StringComparison.Ordinal);
        Assert.Contains("Path=/***/3", entry, StringComparison.Ordinal);
        Assert.Contains("RequestPath=/***/x", entry, StringComparison.Ordinal);
        Assert.Contains("at /***", entry, StringComparison.Ordinal);
        Assert.DoesNotContain(Token, entry, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void A_short_secret_is_masked_only_where_it_stands_alone()
    {
        var redactor = new SecretRedactor();
        redactor.Add("a1");

        Assert.Equal("/***/data1", redactor.Redact("/a1/data1"));
    }

    [Fact]
    public async Task Tiles_requests_are_logged_without_the_token_or_the_client()
    {
        var ct = TestContext.Current.CancellationToken;
        var entries = new EntryList();
        using (var loggers = Capture(Options(["trace", "Microsoft=trace"]), entries))
        {
            loggers.Redact(Token);
            await using var server = await TileServer.StartAsync(
                TileSource.Open(TileSet()), IPAddress.Loopback, 0, Token, cancellationToken: ct, loggers: loggers);
            using var http = new HttpClient();
            await http.GetAsync(new Uri(server.BaseUri, "3/2/1.png"), ct);
            await http.GetAsync(new Uri($"http://127.0.0.1:{server.Port}/{Token.ToLowerInvariant()}x/3/2/1.png"), ct);
            await http.GetAsync(new Uri($"http://127.0.0.1:{server.Port}/healthz"), ct);
            await entries.WaitForAsync(l => l.Contains("GET /healthz 200", StringComparison.Ordinal), ct);
        }

        var requests = entries.All.Where(l => l.Contains(LogCategories.Requests, StringComparison.Ordinal)).ToArray();
        Assert.Contains(requests, l => l.StartsWith("Information S100.Http.Requests GET /***/3/2/1.png 200 ", StringComparison.Ordinal));
        Assert.Contains(requests, l => l.StartsWith("Information S100.Http.Requests GET /***/3/2/1.png 404 ", StringComparison.Ordinal));
        Assert.Contains(requests, l => l.StartsWith("Debug S100.Http.Requests GET /healthz 200 ", StringComparison.Ordinal));
        Assert.DoesNotContain(requests, l => l.Contains("127.0.0.1", StringComparison.Ordinal));

        // ASP.NET Core's own entries carry the full URL; the token is masked there too.
        Assert.Contains(entries.All, l => l.Contains("Microsoft.AspNetCore.Hosting.Diagnostics", StringComparison.Ordinal) && l.Contains("/***/3/2/1.png", StringComparison.Ordinal));
        Assert.DoesNotContain(entries.All, l => l.Contains(Token, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Feed_requests_include_the_client_when_its_category_is_named()
    {
        var ct = TestContext.Current.CancellationToken;
        File.Copy(Path.Combine(AppContext.BaseDirectory, "TestData", "US5MA1BO.000"), Path.Combine(_root, "US5MA1BO.000"));
        var entries = new EntryList();
        using var loggers = Capture(Options(["S100.Http.ClientAddress=information"]), entries);
        loggers.Redact(Token);
        await using var server = await FeedServer.StartAsync(
            new FeedPublisher(_root, TimeProvider.System), IPAddress.Loopback, 0, Token, loggers, ct);
        using var http = new HttpClient();

        await http.GetAsync(server.FeedUri, ct);

        var entry = await entries.WaitForAsync(l => l.Contains("feed.json", StringComparison.Ordinal), ct);
        Assert.StartsWith("Information S100.Http.Requests GET /***/feed.json 200 ", entry, StringComparison.Ordinal);
        Assert.Contains("ClientAddress=127.0.0.1", entry, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Mcp_requests_are_logged_with_a_refused_status()
    {
        var ct = TestContext.Current.CancellationToken;
        var entries = new EntryList();
        using var loggers = Capture(Options([]), entries);
        await using var server = await McpHttpServer.StartAsync([], IPAddress.Loopback, 0, Token, ct, loggers);
        using var http = new HttpClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "wrong");

        await http.PostAsync(server.Endpoint, new StringContent("{}"), ct);

        var entry = await entries.WaitForAsync(l => l.Contains("/mcp", StringComparison.Ordinal), ct);
        Assert.StartsWith("Information S100.Http.Requests POST /mcp 401 ", entry, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Only_warnings_go_to_stderr_unless_stdout_carries_a_protocol(bool standardErrorOnly)
    {
        var (stdout, stderr) = WriteToConsole("json", standardErrorOnly);

        Assert.Equal(standardErrorOnly ? 0 : 1, stdout.Length);
        Assert.Equal(standardErrorOnly ? 2 : 1, stderr.Length);
        using var json = JsonDocument.Parse(stdout.Concat(stderr).First());
        Assert.Equal("S100.Tiles", json.RootElement.GetProperty("Category").GetString());
        Assert.Equal("one", json.RootElement.GetProperty("State").GetProperty("Name").GetString());
    }

    [Fact]
    public void Text_entries_take_one_line_each_with_a_utc_time()
    {
        var (stdout, _) = WriteToConsole("text", standardErrorOnly: false);

        Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z info: S100\.Tiles\[0\] Serving one$", Assert.Single(stdout));
    }

    [Theory]
    [InlineData(null, "http://10.0.0.1:8200/abc/3/")]
    [InlineData("abc", "http://10.0.0.1:8200/***/3/")]
    public void Startup_urls_show_a_generated_token_but_not_a_given_one(string? given, string expected) =>
        Assert.Equal(expected, ServeHost.DisplayUrl("http://10.0.0.1:8200/abc/3/", given));

    private static (string[] Stdout, string[] Stderr) WriteToConsole(string format, bool standardErrorOnly)
    {
        var (originalOut, originalError) = (Console.Out, Console.Error);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        Console.SetOut(stdout);
        Console.SetError(stderr);
        try
        {
            using (var loggers = CliLoggerFactory.Create(Options([], format: format), standardErrorOnly ? LogDestination.ProtocolServer : LogDestination.Server))
            {
                var logger = loggers.CreateLogger(LogCategories.Tiles);
                logger.LogInformation("Serving {Name}", "one");
                logger.LogWarning("Not serving {Name}", "two");
            }
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }

        static string[] Lines(StringWriter writer) => writer.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        return (Lines(stdout), Lines(stderr));
    }

    /// <summary>Keeps entries as text: level, category, message, fields, exception and scopes.</summary>
    private sealed class EntryList : ILoggerProvider, ISupportExternalScope
    {
        private readonly List<string> _entries = [];
        private IExternalScopeProvider _scopes = new LoggerExternalScopeProvider();

        public IReadOnlyList<string> All
        {
            get
            {
                lock (_entries)
                    return [.. _entries];
            }
        }

        public ILogger CreateLogger(string categoryName) => new Entry(this, categoryName);

        public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

        /// <summary>Waits for an entry: a request is logged just after its response is sent.</summary>
        public async Task<string> WaitForAsync(Func<string, bool> match, CancellationToken cancellationToken)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            while (true)
            {
                if (All.FirstOrDefault(match) is { } found)
                    return found;
                await Task.Delay(10, timeout.Token);
            }
        }

        public void Dispose()
        {
        }

        private sealed class Entry(EntryList owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => owner._scopes.Push(state);

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                var text = new System.Text.StringBuilder($"{logLevel} {category} {formatter(state, exception)}");
                Append(text, state);
                owner._scopes.ForEachScope((scope, builder) => Append(builder, scope), text);
                text.Append(' ').Append(exception);
                lock (owner._entries)
                    owner._entries.Add(text.ToString());
            }

            private static void Append(System.Text.StringBuilder text, object? state)
            {
                if (state is IEnumerable<KeyValuePair<string, object?>> fields)
                    text.AppendJoin(' ', fields.Select(f => $" {f.Key}={f.Value}"));
                else
                    text.Append(' ').Append(state);
            }
        }
    }
}
