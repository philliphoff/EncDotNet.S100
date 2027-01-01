using System.Collections;
using System.Diagnostics;
using System.Globalization;
using EncDotNet.S100.Addins.Host.HostServices;
using EncDotNet.S100.Addins.Protocol;
using EncDotNet.S100.Addins.Protocol.V1;
using EncDotNet.S100.Core;
using EncDotNet.S100.Datasets.Pipelines;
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
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<OutOfProcAddinHost> _logger;
    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);

    private Process? _process;
    private GrpcChannel? _channel;
    private AddinManifest? _runtimeManifest;
    private string? _socketPath;
    private AddinHostServicesEndpoint? _hostServices;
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
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _logger = _loggerFactory.CreateLogger<OutOfProcAddinHost>();
    }

    /// <summary>Static drop-in manifest metadata.</summary>
    public AddinManifestFile ManifestFile => _manifestFile;

    /// <summary>Runtime manifest returned by <c>AddinHost.GetManifest</c> after startup.</summary>
    public AddinManifest? RuntimeManifest => _runtimeManifest;

    /// <summary>Active gRPC channel connected to the add-in over Unix Domain Socket, when running.</summary>
    public GrpcChannel? Channel => _channel;

    /// <summary>Unix Domain Socket path currently bound by the child process, when running.</summary>
    public string? SocketPath => _socketPath;

    /// <summary>
    /// The socket on which the host serves the host-context services to the
    /// running add-in, or <see langword="null"/> when it serves it none.
    /// </summary>
    public string? HostServicesSocketPath => _hostServices?.SocketPath;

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
                SetStatus(new OutOfProcAddinStatus { State = OutOfProcAddinState.Faulted, Error = AddinErrors.FromStart(ex) });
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

        // The add-in's host services are served before it starts, so it can call them at once.
        AddinHostServicesEndpoint? hostServices = null;
        if (_options.HostServices is { } catalog && _manifestFile.HostServices.Count > 0)
        {
            hostServices = await AddinHostServicesEndpoint.StartAsync(
                catalog, _manifestFile, socketDir, _loggerFactory, cancellationToken).ConfigureAwait(false);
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

        bool started;
        try
        {
            ConfigureChildEnvironment(startInfo, socketPath, hostServices);
            started = process.Start();
        }
        catch
        {
            process.Dispose();
            await DisposeHostServicesAsync(hostServices).ConfigureAwait(false);
            throw;
        }

        if (!started)
        {
            process.Dispose();
            await DisposeHostServicesAsync(hostServices).ConfigureAwait(false);
            throw new CodedException(new CodedError(AddinErrors.NotStarted).WithDetail(
                $"Failed to start add-in process '{_manifestFile.Id}' ({startInfo.FileName})."));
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

            ValidateRuntimeManifest(_manifestFile, manifest);

            _process = process;
            _channel = channel;
            _socketPath = socketPath;
            _hostServices = hostServices;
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
            await DisposeHostServicesAsync(hostServices).ConfigureAwait(false);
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
        CodedError? restartError = null;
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
                    Error = restartError ?? new CodedError(AddinErrors.Stopped).WithDetail(ex.Message),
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

            restartError ??= new CodedError(AddinErrors.Stopped).WithDetail(
                string.Create(CultureInfo.InvariantCulture, $"The add-in exited with code {exitCode}."));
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

                await CleanupProcessAndChannelLockedAsync().ConfigureAwait(false);
                await LaunchAndHandshakeCoreAsync(ct).ConfigureAwait(false);
                newChannel = _channel;
                restartError = null;
                SetStatus(new OutOfProcAddinStatus { State = OutOfProcAddinState.Running });
            }
            catch (Exception ex) when (ex is not OutOfMemoryException && !ct.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Restart attempt {Attempt} for add-in {Id} failed.", attempt, _manifestFile.Id);
                restartError = AddinErrors.FromStart(ex);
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

        await CleanupProcessAndChannelLockedAsync().ConfigureAwait(false);
    }

    private async Task CleanupProcessAndChannelLockedAsync()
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

        var hostServices = _hostServices;
        _hostServices = null;
        await DisposeHostServicesAsync(hostServices).ConfigureAwait(false);
    }

    private async Task DisposeHostServicesAsync(AddinHostServicesEndpoint? hostServices)
    {
        if (hostServices is null)
        {
            return;
        }

        try
        {
            await hostServices.DisposeAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _logger.LogDebug(ex, "Stopping the host services of add-in {Id} didn't complete cleanly.", _manifestFile.Id);
        }
    }

    private static readonly TimeSpan KilledProcessExitTimeout = TimeSpan.FromSeconds(5);

    private static void SafeKillProcess(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);

                // Kill only asks the operating system to end the process. Wait for it, so
                // that the add-in's files are free once the host has stopped: on Windows a
                // running process keeps its working folder from being deleted.
                process.WaitForExit(KilledProcessExitTimeout);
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

    private static readonly HashSet<string> SafeParentEnvironmentVariables = new(StringComparer.OrdinalIgnoreCase)
    {
        // Universal OS / locale / proxy
        "PATH",
        "LANG",
        "LC_ALL",
        "LC_CTYPE",
        "TZ",
        "HTTP_PROXY",
        "HTTPS_PROXY",
        "NO_PROXY",
        "ALL_PROXY",
        // POSIX / macOS / Linux essentials
        "HOME",
        "USER",
        "LOGNAME",
        "TMPDIR",
        "XDG_CONFIG_HOME",
        "XDG_CACHE_HOME",
        "XDG_RUNTIME_DIR",
        "SSL_CERT_FILE",
        "SSL_CERT_DIR",
        "DYLD_FALLBACK_LIBRARY_PATH",
        "LD_LIBRARY_PATH",
        // Windows essentials
        "SYSTEMROOT",
        "WINDIR",
        "COMSPEC",
        "PATHEXT",
        "TEMP",
        "TMP",
        "USERPROFILE",
        "APPDATA",
        "LOCALAPPDATA",
        "PROGRAMFILES",
        "PROGRAMFILES(X86)",
        "COMMONPROGRAMFILES",
        "HOMEDRIVE",
        "HOMEPATH",
        // Common language runtimes (.NET, Python, Node)
        "DOTNET_ROOT",
        "DOTNET_HOST_PATH",
        "DOTNET_MULTILEVEL_LOOKUP",
        "DOTNET_SYSTEM_GLOBALIZATION_INVARIANT",
        "DOTNET_CLI_HOME",
        "PYTHONHOME",
        "VIRTUAL_ENV",
    };

    private void ConfigureChildEnvironment(ProcessStartInfo startInfo, string socketPath, AddinHostServicesEndpoint? hostServices)
    {
        if (!_options.InheritEnvironment)
        {
            startInfo.Environment.Clear();
            var extraAllowed = _options.AllowedParentEnvironmentVariables.Count > 0
                ? new HashSet<string>(_options.AllowedParentEnvironmentVariables, StringComparer.OrdinalIgnoreCase)
                : null;

            foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
            {
                if (entry.Key is string key
                    && entry.Value is string value
                    && (SafeParentEnvironmentVariables.Contains(key) || extraAllowed?.Contains(key) == true))
                {
                    startInfo.Environment[key] = value;
                }
            }
        }

        foreach (var (key, value) in _manifestFile.Environment)
        {
            if (!AddinManifestFile.IsReservedHostEnvironmentVariable(key))
            {
                startInfo.Environment[key] = value;
            }
        }

        startInfo.Environment[AddinCapabilities.UnixSocketEnvironmentVariable] = socketPath;
        if (hostServices is not null)
        {
            foreach (var (name, value) in hostServices.EnvironmentVariables)
            {
                startInfo.Environment[name] = value;
            }
        }

        if (!string.IsNullOrWhiteSpace(_options.DataDirectory))
        {
            Directory.CreateDirectory(_options.DataDirectory);
            startInfo.Environment[AddinCapabilities.DataDirectoryEnvironmentVariable] = _options.DataDirectory;
        }
    }

    /// <summary>
    /// Verifies that the runtime manifest returned by <c>AddinHost.GetManifest</c>
    /// matches the static <c>addin.json</c> manifest: it does not escalate
    /// capabilities, lists the same host services, and does not introduce
    /// undeclared secret options.
    /// </summary>
    /// <param name="staticManifest">The static drop-in manifest approved by the user.</param>
    /// <param name="runtimeManifest">The runtime manifest returned by the add-in process.</param>
    public static void ValidateRuntimeManifest(AddinManifestFile staticManifest, AddinManifest runtimeManifest)
    {
        ArgumentNullException.ThrowIfNull(staticManifest);
        ArgumentNullException.ThrowIfNull(runtimeManifest);
        if (runtimeManifest.ProtocolVersion != AddinCapabilities.CurrentProtocolVersion)
        {
            throw new CodedException(new CodedError(AddinErrors.Mismatch).WithDetail(
                $"Add-in '{staticManifest.Id}' reported protocol version {runtimeManifest.ProtocolVersion}, expected {AddinCapabilities.CurrentProtocolVersion}."));
        }

        if (!string.IsNullOrWhiteSpace(runtimeManifest.Id)
            && !string.Equals(runtimeManifest.Id.Trim(), staticManifest.Id, StringComparison.OrdinalIgnoreCase))
        {
            throw new CodedException(new CodedError(AddinErrors.Mismatch).WithDetail(
                $"Add-in '{staticManifest.Id}' reported mismatched runtime id '{runtimeManifest.Id}'."));
        }

        if (staticManifest.Capabilities.Count > 0)
        {
            foreach (var cap in runtimeManifest.Capabilities)
            {
                if (!staticManifest.SupportsCapability(cap))
                {
                    throw new CodedException(new CodedError(AddinErrors.Mismatch).WithDetail(
                        $"Add-in '{staticManifest.Id}' reported undeclared capability '{cap}' at runtime."));
                }
            }

            if (runtimeManifest.Capabilities.Count == 0)
            {
                throw new CodedException(new CodedError(AddinErrors.Mismatch).WithDetail(
                    $"Add-in '{staticManifest.Id}' reported no capabilities at runtime."));
            }
        }

        // Host services are permissions, so the add-in reports exactly the ones the user granted.
        foreach (var service in runtimeManifest.HostServices)
        {
            if (!staticManifest.HostServices.Contains(service, StringComparer.Ordinal))
            {
                throw new CodedException(new CodedError(AddinErrors.Mismatch).WithDetail(
                    $"Add-in '{staticManifest.Id}' reported host service '{service}' at runtime, which addin.json doesn't declare."));
            }
        }

        foreach (var service in staticManifest.HostServices)
        {
            if (!runtimeManifest.HostServices.Contains(service, StringComparer.Ordinal))
            {
                throw new CodedException(new CodedError(AddinErrors.Mismatch).WithDetail(
                    $"Add-in '{staticManifest.Id}' declares host service '{service}' in addin.json, but didn't report it at runtime."));
            }
        }

        var declaredOptions = staticManifest.Options.ToDictionary(o => o.Name, StringComparer.Ordinal);
        foreach (var option in runtimeManifest.Options)
        {
            if (AddinOptionSchemaMapper.MapKind(option.Kind) != SourceOptionKind.Secret)
            {
                continue;
            }

            if (!declaredOptions.TryGetValue(option.Name, out var declared) || declared.Kind != SourceOptionKind.Secret)
            {
                throw new CodedException(new CodedError(AddinErrors.Mismatch).WithDetail(
                    $"Add-in '{staticManifest.Id}' requested undeclared secret option '{option.Name}' at runtime."));
            }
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
