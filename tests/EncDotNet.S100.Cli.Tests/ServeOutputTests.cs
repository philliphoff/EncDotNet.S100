using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using EncDotNet.S100.Cli.Infrastructure;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// Where the serve commands write their messages (#1942): over HTTP the
/// banner goes to standard output and only problems to standard error, which
/// container platforms log as errors; over the stdio MCP transport standard
/// output carries nothing but JSON-RPC.
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class ServeOutputTests
{
    private static string HostPath() =>
        Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "s100.exe" : "s100");

    private static string DatasetPath() =>
        Path.Combine(AppContext.BaseDirectory, "TestData", "S124", "navwarn_surface.gml");

    [Fact]
    public void Http_output_writes_information_to_stdout_and_problems_to_stderr()
    {
        var (stdout, stderr) = Capture(ServeOutput.ForHttp);

        Assert.Equal("serving" + Environment.NewLine, stdout);
        Assert.Equal("could not read" + Environment.NewLine, stderr);
    }

    [Fact]
    public void Stdio_protocol_output_writes_everything_to_stderr()
    {
        var (stdout, stderr) = Capture(ServeOutput.ForStdioProtocol);

        Assert.Empty(stdout);
        Assert.Equal("serving" + Environment.NewLine + "could not read" + Environment.NewLine, stderr);
    }

    [Fact]
    public async Task Mcp_serve_over_stdio_writes_only_json_rpc_to_stdout()
    {
        var host = HostPath();
        var dataset = DatasetPath();
        Assert.SkipUnless(File.Exists(host), $"CLI host not found: {host}");
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(60));
        var start = new ProcessStartInfo(host)
        {
            RedirectStandardInput = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        foreach (var argument in new[] { "mcp", "serve", dataset })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start)!;
        var stderrTask = process.StandardError.ReadToEndAsync(cts.Token);
        try
        {
            await process.StandardInput.WriteLineAsync(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"serve-output-test","version":"1.0"}}}""".AsMemory(),
                cts.Token);
            await process.StandardInput.FlushAsync(cts.Token);

            var response = await process.StandardOutput.ReadLineAsync(cts.Token);
            Assert.NotNull(response);

            // End of input ends the session; everything left on stdout must be JSON-RPC too.
            process.StandardInput.Close();
            var rest = await process.StandardOutput.ReadToEndAsync(cts.Token);
            await process.WaitForExitAsync(cts.Token);

            var lines = new[] { response }
                .Concat(rest.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            foreach (var line in lines)
            {
                using var json = JsonDocument.Parse(line);
                Assert.Equal("2.0", json.RootElement.GetProperty("jsonrpc").GetString());
            }

            using (var initialized = JsonDocument.Parse(response))
                Assert.Equal(1, initialized.RootElement.GetProperty("id").GetInt32());
            Assert.Contains("s100 mcp serve: serving 1 dataset(s)", await stderrTask, StringComparison.Ordinal);
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
            }
        }
    }

    [Fact]
    public async Task Mcp_serve_over_http_writes_its_banner_to_stdout()
    {
        var host = HostPath();
        var dataset = DatasetPath();
        Assert.SkipUnless(File.Exists(host), $"CLI host not found: {host}");
        Assert.SkipUnless(File.Exists(dataset), $"Fixture not found: {dataset}");

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(90));
        var start = new ProcessStartInfo(host)
        {
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        foreach (var argument in new[] { "mcp", "serve", dataset, "--transport", "http", "--port", FreePort().ToString(CultureInfo.InvariantCulture) })
            start.ArgumentList.Add(argument);

        var stdout = new List<string>();
        var stderr = new List<string>();
        var healthLine = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var process = Process.Start(start)!;
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null)
                return;
            lock (stdout)
                stdout.Add(e.Data);
            if (e.Data.StartsWith("Health check:", StringComparison.Ordinal))
                healthLine.TrySetResult();
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null)
                return;
            lock (stderr)
                stderr.Add(e.Data);
            // A banner on stderr is the failure under test: stop waiting at once.
            if (e.Data.StartsWith("Health check:", StringComparison.Ordinal))
                healthLine.TrySetResult();
        };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        try
        {
            await healthLine.Task.WaitAsync(cts.Token);

            string[] output;
            lock (stdout)
                output = [.. stdout];
            Assert.Contains(output, l => l.StartsWith("s100 mcp serve: serving 1 dataset(s)", StringComparison.Ordinal));
            Assert.Contains(output, l => l.StartsWith("Library data:", StringComparison.Ordinal));
            Assert.Contains(output, l => l.StartsWith("MCP endpoint: http://127.0.0.1:", StringComparison.Ordinal));
            Assert.Contains(output, l => l.StartsWith("No token:", StringComparison.Ordinal));
            lock (stderr)
                Assert.Empty(stderr);
        }
        finally
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
        }
    }

    /// <summary>Writes an information and a problem line through the output <paramref name="create"/> makes over captured console writers.</summary>
    private static (string Stdout, string Stderr) Capture(Func<ServeOutput> create)
    {
        var originalOut = Console.Out;
        var originalError = Console.Error;
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        Console.SetOut(stdout);
        Console.SetError(stderr);
        try
        {
            var output = create();
            output.Info("serving");
            output.Problem("could not read");
            return (stdout.ToString(), stderr.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
