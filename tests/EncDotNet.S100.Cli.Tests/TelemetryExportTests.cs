using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using EncDotNet.S100.Cli.Infrastructure;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// What <c>s100</c> sends to an OTLP collector (issue #2206): the command's
/// log, at the levels it's written to the console, and ASP.NET Core's request
/// metrics, neither with an access token. Runs the CLI as a process, because
/// the exporter reads the process's environment.
/// </summary>
public sealed class TelemetryExportTests : IDisposable
{
    private const string Token = "Secret-Token_42";
    private readonly string _root = Directory.CreateTempSubdirectory("telemetry-export-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task A_commands_warnings_are_exported_before_it_exits()
    {
        await using var collector = new Collector();
        var junk = Junk();

        using var process = Start(collector, ["identify", junk, "--lat", "0", "--lon", "0"]);
        await process.WaitForExitAsync(Timeout());

        Assert.Equal(2, process.ExitCode);
        var logs = collector.Received("/v1/logs");
        Assert.Contains("S100.Datasets", logs, StringComparison.Ordinal);
        Assert.Contains(junk, logs, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_hidden_warning_is_not_exported()
    {
        await using var collector = new Collector();

        using var process = Start(collector, ["identify", Junk(), "--lat", "0", "--lon", "0", "--log-level", "error"]);
        await process.WaitForExitAsync(Timeout());

        Assert.Equal(2, process.ExitCode);
        Assert.Equal(string.Empty, collector.Received("/v1/logs"));
        Assert.NotEqual(string.Empty, collector.Received("/v1/metrics"));
    }

    [Theory]
    [InlineData("tiles", "3/2/1.png", "{z}/{x}/{tile}", false)]
    [InlineData("feed", "feed.json", "feed.json", false)]
    [InlineData("feed", "feed.json", "feed.json", true)]
    public async Task A_servers_requests_are_exported_without_the_token(string command, string path, string route, bool addresses)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Stops the server with SIGTERM.");
        await using var collector = new Collector();
        var port = FreePort();
        string[] arguments =
        [
            command, "serve", TileSet(), "--port", port.ToString(System.Globalization.CultureInfo.InvariantCulture), "--token", Token,
            .. addresses ? ["--log-level", "S100.Http.ClientAddress=information"] : Array.Empty<string>(),
        ];
        using var process = Start(collector, arguments);
        try
        {
            using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
            await WaitHealthyAsync(client, Timeout());
            using var response = await client.GetAsync($"{Token}/{path}", Timeout());
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        finally
        {
            using var kill = Process.Start("kill", ["-TERM", process.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
            await kill.WaitForExitAsync(CancellationToken.None);
            await process.WaitForExitAsync(Timeout());
        }

        var logs = collector.Received("/v1/logs");
        Assert.Contains($"GET /***/{path} 200", logs, StringComparison.Ordinal);
        Assert.Equal(addresses, logs.Contains("127.0.0.1", StringComparison.Ordinal));

        var metrics = collector.Received("/v1/metrics");
        Assert.Contains("http.server.request.duration", metrics, StringComparison.Ordinal);
        Assert.Contains(route, metrics, StringComparison.Ordinal);
        Assert.DoesNotContain("127.0.0.1", metrics, StringComparison.Ordinal);

        Assert.DoesNotContain(Token, collector.Received(null), StringComparison.OrdinalIgnoreCase);
    }

    private static CancellationToken Timeout()
    {
        var source = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        source.CancelAfter(TimeSpan.FromSeconds(90));
        return source.Token;
    }

    private string Junk()
    {
        var path = Path.Combine(_root, "junk.bin");
        File.WriteAllText(path, "not a dataset");
        return path;
    }

    private string TileSet()
    {
        Directory.CreateDirectory(Path.Combine(_root, "3", "2"));
        File.WriteAllBytes(Path.Combine(_root, "3", "2", "1.png"), [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        File.WriteAllText(
            Path.Combine(_root, "tiles.json"),
            """{"tilejson":"3.0.0","tiles":["{z}/{x}/{y}.png"],"minzoom":3,"maxzoom":3,"bounds":[-180,-85,180,85]}""");
        return _root;
    }

    private static Process Start(Collector collector, string[] arguments)
    {
        var host = Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "s100.exe" : "s100");
        Assert.SkipUnless(File.Exists(host), $"CLI host not found: {host}");
        var start = new ProcessStartInfo(host, arguments)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        start.Environment["OTEL_EXPORTER_OTLP_ENDPOINT"] = collector.Endpoint;
        start.Environment["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf";
        start.Environment.Remove(LogLevelVariable);
        var process = Process.Start(start) ?? throw new InvalidOperationException("The CLI didn't start.");
        process.OutputDataReceived += static (_, _) => { };
        process.ErrorDataReceived += static (_, _) => { };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    private const string LogLevelVariable = Infrastructure.Logging.LogOptions.LevelVariable;

    private static async Task WaitHealthyAsync(HttpClient client, CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                using var response = await client.GetAsync(ServeHost.HealthPath, cancellationToken);
                if (response.IsSuccessStatusCode)
                    return;
            }
            catch (HttpRequestException)
            {
            }

            await Task.Delay(50, cancellationToken);
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>An OTLP/HTTP collector that keeps the bodies it's sent; protobuf strings are readable in them.</summary>
    private sealed class Collector : IAsyncDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly List<(string Path, string Body)> _received = [];
        private readonly Task _loop;

        public Collector()
        {
            Endpoint = $"http://localhost:{FreePort()}";
            _listener.Prefixes.Add(Endpoint + "/");
            _listener.Start();
            _loop = Task.Run(ReceiveAsync);
        }

        public string Endpoint { get; }

        /// <summary>What was sent to <paramref name="path"/>, or to any path.</summary>
        public string Received(string? path)
        {
            lock (_received)
                return string.Concat(_received.Where(r => path is null || r.Path == path).Select(r => r.Body));
        }

        public async ValueTask DisposeAsync()
        {
            _listener.Stop();
            await _loop;
            _listener.Close();
        }

        private async Task ReceiveAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch (Exception ex) when (ex is HttpListenerException or ObjectDisposedException)
                {
                    return;
                }

                using var body = new MemoryStream();
                await context.Request.InputStream.CopyToAsync(body);
                lock (_received)
                    _received.Add((context.Request.Url?.AbsolutePath ?? string.Empty, Encoding.UTF8.GetString(body.ToArray())));
                context.Response.Close();
            }
        }
    }
}
