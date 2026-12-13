using System.Diagnostics;
using System.Globalization;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.V1;
using Grpc.Net.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Addins.Host;

/// <summary>
/// Supervises one local out-of-process gRPC add-in executable over a dedicated
/// Unix Domain Socket: handles launch, <c>READY</c> handshake, protocol
/// version verification, stderr-to-<see cref="ILogger"/> forwarding,
/// cross-platform orphan prevention via stdin EOF, crash recovery with
/// exponential backoff and circuit breaker, and graceful shutdown.
/// </summary>
public sealed class OutOfProcAddinHost : IAsyncDisposable
{
    private readonly AddinManifestFile _manifestFile;
    private readonly OutOfProcAddinOptions _options;
    private readonly ILogger<OutOfProcAddinHost> _logger;
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

    private Process? _process;
    private GrpcChannel? _channel;
    private AddinManifest? _runtimeManifest;
    private string? _socketPath;
    private CancellationTokenSource? _supervisionCts;
    private Task? _supervisionTask;
    private int _consecutiveRestarts;
    private bool _disposed;
    private volatile OutOfProcAddinStatus _status = new() { State = OutOfProcAddinState.Stopped };

    /// <summary>Creates a host supervising the add-in described by <paramref name="manifestFile"/>.</summary>
    /// <param name="manifestFile">The drop-in manifest describing how to launch the add-in.</param>
    /// <param name="options">Optional startup/restart options.</param>
    /// <param name="loggerFactory">Optional logger factory for forwarding child stderr and lifecycle events.</param>
    public OutOfProcAddinHost(
        AddinManifestFile manifestFile,
        OutOfProcAddinOptions? options = null,
        ILoggerFactory? loggerFactory = null)
    {
        ArgumentNullException.ThrowIfNull(manifestFile);
        _manifestFile = manifestFile;
        _options = options ?? OutOfProcAddinOptions.Default;
        _logger = (loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<OutOfProcAddinHost>();
    }

    /// <summary>Static drop-in manifest metadata.</summary>
    public AddinManifestFile ManifestFile => _manifestFile;

    /// <summary>Runtime manifest returned by <c>AddinHost.GetManifest</c> after startup.</summary>
    public AddinManifest? RuntimeManifest => _runtimeManifest;

    /// <summary>Active gRPC channel connected to the add-in over Unix Domain Socket, when running.</summary>
    public GrpcChannel? Channel => _channel;

    /// <summary>Unix Domain Socket path currently bound by the child process, when running.</summary>
    public string? SocketPath => _socketPath;

    /// <summary>Whether the child process is currently alive and connected.</summary>
    public bool IsRunning => _process is { HasExited: false } && _channel is not null;

    /// <summary>
    /// Number of automatic restarts since the last start, or since the add-in
    /// last ran for <see cref="OutOfProcAddinOptions.StableAfter"/>.
    /// </summary>
    public int ConsecutiveRestarts => Volatile.Read(ref _consecutiveRestarts);

    /// <summary>What the child process is doing.</summary>
    public OutOfProcAddinStatus Status => _status;

    /// <summary>Raised after <see cref="Status"/> changes, on any thread. Don't call back into the host from a handler.</summary>
    public event EventHandler? StatusChanged;

    /// <summary>Raised after the add-in restarts automatically and establishes a fresh gRPC channel.</summary>
    public event EventHandler<GrpcChannel>? Restarted;

    /// <summary>Raised when the add-in crashes and exceeds <see cref="OutOfProcAddinOptions.MaxConsecutiveRestarts"/>.</summary>
    public event EventHandler<Exception>? Faulted;

    /// <summary>
    /// Starts the add-in child process, waits for the <c>READY</c> handshake,
    /// verifies the protocol version via <c>GetManifest</c>, and begins crash
    /// supervision.
    /// </summary>
    public async Task<AddinManifest> StartAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (IsRunning && _runtimeManifest is not null)
            {
                return _runtimeManifest;
            }

            Volatile.Write(ref _consecutiveRestarts, 0);
            SetStatus(new OutOfProcAddinStatus { State = OutOfProcAddinState.Starting });
            AddinManifest manifest;
            try
            {
                manifest = await LaunchAndHandshakeCoreAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                SetStatus(new OutOfProcAddinStatus { State = OutOfProcAddinState.Stopped });
                throw;
            }
            catch (Exception ex)
            {
                SetStatus(new OutOfProcAddinStatus { State = OutOfProcAddinState.Faulted, Error = ex.Message });
                throw;
            }

            StartSupervisionLocked();
            SetStatus(new OutOfProcAddinStatus { State = OutOfProcAddinState.Running });
            return manifest;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <summary>Probes add-in health via <c>AddinHost.CheckHealth</c>.</summary>
    public async Task<HealthStatus> CheckHealthAsync(CancellationToken cancellationToken = default)
    {
        var channel = _channel;
        if (channel is null || !IsRunning)
        {
            return new HealthStatus
            {
                Status = ServingStatus.NotServing,
                Message = "Add-in process is not running.",
            };
        }

        var client = new AddinHost.AddinHostClient(channel);
        return await client.CheckHealthAsync(new CheckHealthRequest(), cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Validates user configuration via <c>AddinHost.ValidateConfig</c>.</summary>
    public async Task<ValidateConfigResponse> ValidateConfigAsync(
        IReadOnlyDictionary<string, string> config,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        var channel = _channel ?? throw new InvalidOperationException($"Add-in '{_manifestFile.Id}' is not running.");
        var client = new AddinHost.AddinHostClient(channel);
        var request = new ValidateConfigRequest();
        foreach (var (k, v) in config)
        {
            request.Config[k] = v;
        }

        return await client.ValidateConfigAsync(request, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Gracefully stops the add-in process and cleans up its socket file.</summary>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        CancelSupervision();
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
            SetStatus(new OutOfProcAddinStatus { State = OutOfProcAddinState.Stopped });
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        CancelSupervision();
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            await StopCoreAsync().ConfigureAwait(false);
            SetStatus(new OutOfProcAddinStatus { State = OutOfProcAddinState.Stopped });
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    /// <summary>Ends a restart in progress, so stopping doesn't wait for an add-in that won't answer.</summary>
    private void CancelSupervision()
    {
        try
        {
            _supervisionCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Stopped meanwhile.
        }
    }

    private async Task<AddinManifest> LaunchAndHandshakeCoreAsync(CancellationToken cancellationToken)
    {
        var socketDir = string.IsNullOrWhiteSpace(_options.SocketDirectory)
            ? Path.GetTempPath()
            : _options.SocketDirectory;
        Directory.CreateDirectory(socketDir);

        // Short, without the add-in's id: macOS limits a socket path to 104 bytes
        // and its temporary directory takes about 50.
        var socketPath = Path.Combine(socketDir, $"s100-{Guid.NewGuid().ToString("N")[..16]}.sock");
        TryDeleteFile(socketPath);

        var startInfo = new ProcessStartInfo
        {
            FileName = _manifestFile.ResolveExecutablePath(),
            WorkingDirectory = _manifestFile.ResolveWorkingDirectory(),
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        foreach (var arg in _manifestFile.Arguments)
        {
            startInfo.ArgumentList.Add(arg);
        }

        startInfo.ArgumentList.Add("--uds");
        startInfo.ArgumentList.Add(socketPath);
        startInfo.Environment[AddinCapabilities.UnixSocketEnvironmentVariable] = socketPath;

        foreach (var (key, value) in _manifestFile.Environment)
        {
            startInfo.Environment[key] = value;
        }

        var process = new Process
        {
            StartInfo = startInfo,
            EnableRaisingEvents = true,
        };

        var readyTcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null)
            {
                readyTcs.TrySetException(new InvalidOperationException($"Add-in '{_manifestFile.Id}' exited stdout before signaling READY."));
                return;
            }

            if (e.Data.StartsWith(AddinCapabilities.ReadyPrefix, StringComparison.Ordinal))
            {
                readyTcs.TrySetResult(e.Data);
            }
            else
            {
                _logger.LogDebug("[addin:{Id}:stdout] {Line}", _manifestFile.Id, e.Data);
            }
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is not null)
            {
                _logger.LogInformation("[addin:{Id}] {Line}", _manifestFile.Id, e.Data);
            }
        };

        if (!process.Start())
        {
            process.Dispose();
            throw new InvalidOperationException($"Failed to start add-in process '{_manifestFile.Id}' ({startInfo.FileName}).");
        }

        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        GrpcChannel? channel = null;
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(_options.StartupTimeout);

            await readyTcs.Task.WaitAsync(timeoutCts.Token).ConfigureAwait(false);

            channel = AddinChannelFactory.CreateUnixSocketChannel(socketPath);
            var hostClient = new AddinHost.AddinHostClient(channel);
            var manifest = await hostClient.GetManifestAsync(
                new GetManifestRequest(),
                deadline: DateTime.UtcNow + _options.StartupTimeout,
                cancellationToken: timeoutCts.Token).ConfigureAwait(false);

            if (manifest.ProtocolVersion != AddinCapabilities.CurrentProtocolVersion)
            {
                throw new InvalidOperationException(
                    $"Add-in '{_manifestFile.Id}' reported protocol version {manifest.ProtocolVersion}, expected {AddinCapabilities.CurrentProtocolVersion}.");
            }

            _process = process;
            _channel = channel;
            _socketPath = socketPath;
            _runtimeManifest = manifest;

            _logger.LogInformation(
                "Started out-of-proc add-in {Id} ({DisplayName} v{Version}) on {SocketPath}.",
                manifest.Id,
                manifest.DisplayName,
                manifest.Version,
                socketPath);

            return manifest;
        }
        catch (Exception ex)
        {
            channel?.Dispose();
            SafeKillProcess(process);
            TryDeleteFile(socketPath);
            if (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException(
                    string.Create(CultureInfo.InvariantCulture, $"Add-in '{_manifestFile.Id}' wasn't ready within {_options.StartupTimeout.TotalSeconds:0} seconds."),
                    ex);
            }

            throw;
        }
    }

    private void StartSupervisionLocked()
    {
        _supervisionCts?.Cancel();
        _supervisionCts?.Dispose();
        _supervisionCts = new CancellationTokenSource();
        var ct = _supervisionCts.Token;
        _supervisionTask = Task.Run(() => SuperviseLoopAsync(ct), ct);
    }

    private async Task SuperviseLoopAsync(CancellationToken ct)
    {
        string? restartError = null;
        while (!ct.IsCancellationRequested)
        {
            // There's no process after a restart that failed: that counts as another exit.
            int? exitCode = null;
            if (_process is { } proc)
            {
                var runningSince = Stopwatch.GetTimestamp();
                try
                {
                    await proc.WaitForExitAsync(ct).ConfigureAwait(false);
                    exitCode = proc.ExitCode;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }

                if (Stopwatch.GetElapsedTime(runningSince) >= _options.StableAfter)
                {
                    Volatile.Write(ref _consecutiveRestarts, 0);
                }
            }

            if (ct.IsCancellationRequested)
            {
                return;
            }

            var attempt = Interlocked.Increment(ref _consecutiveRestarts);
            if (attempt > _options.MaxConsecutiveRestarts)
            {
                var ex = new InvalidOperationException(
                    $"Add-in '{_manifestFile.Id}' crashed repeatedly ({_options.MaxConsecutiveRestarts} consecutive restarts exceeded).");
                _logger.LogError(ex, "Circuit breaker tripped for add-in {Id}.", _manifestFile.Id);
                SetStatus(new OutOfProcAddinStatus
                {
                    State = OutOfProcAddinState.Faulted,
                    RestartAttempt = _options.MaxConsecutiveRestarts,
                    MaxRestartAttempts = _options.MaxConsecutiveRestarts,
                    Error = restartError ?? ex.Message,
                });
                Faulted?.Invoke(this, ex);
                return;
            }

            var backoffMs = Math.Min(
                _options.MaxRestartBackoff.TotalMilliseconds,
                _options.InitialRestartBackoff.TotalMilliseconds * Math.Pow(2, attempt - 1));
            var delay = TimeSpan.FromMilliseconds(backoffMs);
            _logger.LogWarning(
                "Add-in {Id} exited unexpectedly (code {ExitCode}); restarting in {Delay} (attempt {Attempt}/{Max}).",
                _manifestFile.Id,
                exitCode,
                delay,
                attempt,
                _options.MaxConsecutiveRestarts);

            restartError ??= string.Create(CultureInfo.InvariantCulture, $"The add-in exited with code {exitCode}.");
            SetStatus(new OutOfProcAddinStatus
            {
                State = OutOfProcAddinState.Restarting,
                RestartAttempt = attempt,
                MaxRestartAttempts = _options.MaxConsecutiveRestarts,
                Error = restartError,
            });

            try
            {
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            GrpcChannel? newChannel = null;
            try
            {
                await _lifecycleGate.WaitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            try
            {
                if (_disposed || ct.IsCancellationRequested)
                {
                    return;
                }

                CleanupProcessAndChannelLocked();
                await LaunchAndHandshakeCoreAsync(ct).ConfigureAwait(false);
                newChannel = _channel;
                restartError = null;
                SetStatus(new OutOfProcAddinStatus { State = OutOfProcAddinState.Running });
            }
            catch (Exception ex) when (ex is not OutOfMemoryException && !ct.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Restart attempt {Attempt} for add-in {Id} failed.", attempt, _manifestFile.Id);
                restartError = ex.Message;
                continue;
            }
            finally
            {
                _lifecycleGate.Release();
            }

            if (newChannel is not null)
            {
                Restarted?.Invoke(this, newChannel);
            }
        }
    }

    private void SetStatus(OutOfProcAddinStatus status)
    {
        if (_status == status)
        {
            return;
        }

        _status = status;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task StopCoreAsync()
    {
        if (_supervisionCts is not null)
        {
            await _supervisionCts.CancelAsync().ConfigureAwait(false);
            _supervisionCts.Dispose();
            _supervisionCts = null;
        }

        if (_supervisionTask is not null)
        {
            try
            {
                await _supervisionTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Expected during shutdown.
            }

            _supervisionTask = null;
        }

        if (_channel is not null && _process is { HasExited: false })
        {
            try
            {
                var client = new AddinHost.AddinHostClient(_channel);
                await client.ShutdownAsync(
                    new ShutdownRequest(),
                    deadline: DateTime.UtcNow + _options.ShutdownTimeout).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _logger.LogDebug(ex, "Graceful Shutdown RPC for add-in {Id} did not complete cleanly.", _manifestFile.Id);
            }
        }

        if (_process is { HasExited: false } proc)
        {
            try
            {
                // Closing stdin signals EOF to child processes watching parent liveness.
                proc.StandardInput.Close();
            }
            catch (InvalidOperationException)
            {
                // Already closed.
            }

            using var waitCts = new CancellationTokenSource(_options.ShutdownTimeout);
            try
            {
                await proc.WaitForExitAsync(waitCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                SafeKillProcess(proc);
            }
        }

        CleanupProcessAndChannelLocked();
    }

    private void CleanupProcessAndChannelLocked()
    {
        _channel?.Dispose();
        _channel = null;

        if (_process is not null)
        {
            SafeKillProcess(_process);
            _process = null;
        }

        if (_socketPath is not null)
        {
            TryDeleteFile(_socketPath);
            _socketPath = null;
        }
    }

    private static void SafeKillProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception)
        {
            // Best-effort cleanup if process already exited.
        }
        finally
        {
            process.Dispose();
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Ignore race with OS cleanup.
        }
    }
}
