using System.Runtime.Versioning;
using EncDotNet.S100.DynamicSources.Position;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Tmds.DBus.Protocol;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Position.DeviceLocation;

/// <summary>
/// In-proc Linux location backend speaking the <c>org.freedesktop.GeoClue2</c>
/// D-Bus protocol over the system bus via <see cref="DBusConnection"/>.
/// Reports <see cref="PlatformLocationStatus.Unavailable"/> when GeoClue2 is not
/// installed or running, and <see cref="PlatformLocationStatus.PermissionDenied"/>
/// when access is refused.
/// </summary>
[SupportedOSPlatform("linux")]
internal sealed class LinuxGeoClue2Backend : IPlatformLocationBackend
{
    private const string GeoClueService = "org.freedesktop.GeoClue2";
    private const string ManagerPath = "/org/freedesktop/GeoClue2/Manager";
    private const string ManagerInterface = "org.freedesktop.GeoClue2.Manager";
    private const string ClientInterface = "org.freedesktop.GeoClue2.Client";
    private const string LocationInterface = "org.freedesktop.GeoClue2.Location";
    private const string PropertiesInterface = "org.freedesktop.DBus.Properties";
    private const string DesktopId = "soundcharts";

    // GClueAccuracyLevel values.
    private const uint AccuracyNeighborhood = 5;
    private const uint AccuracyStreet = 6;
    private const uint AccuracyExact = 8;

    private readonly ILogger _logger;

    public LinuxGeoClue2Backend(ILoggerFactory? loggerFactory = null)
    {
        _logger = (loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<LinuxGeoClue2Backend>();
    }

    /// <inheritdoc />
    public string DisplayName => "Linux GeoClue2";

    /// <inheritdoc />
    public async ValueTask<IAsyncDisposable> StartAsync(
        PositionSubscriptionRequest request,
        Action<PlatformLocationReading> onReading,
        Action<PlatformLocationStatus, string?> onStatus,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(onReading);
        ArgumentNullException.ThrowIfNull(onStatus);
        cancellationToken.ThrowIfCancellationRequested();

        var systemBusAddress = DBusAddress.System;
        if (string.IsNullOrWhiteSpace(systemBusAddress))
        {
            onStatus(PlatformLocationStatus.Unavailable, null);
            return NoOpDisposable.Instance;
        }

        var session = new GeoClue2Session(systemBusAddress, request, onReading, onStatus, _logger);
        await session.StartAsync(cancellationToken).ConfigureAwait(false);
        return session;
    }

    /// <summary>Maps a D-Bus error name returned by GeoClue2 into <see cref="PlatformLocationStatus"/>.</summary>
    internal static PlatformLocationStatus MapDBusError(string? errorName)
    {
        if (string.IsNullOrWhiteSpace(errorName))
        {
            return PlatformLocationStatus.Error;
        }

        if (errorName.Contains("AccessDenied", StringComparison.OrdinalIgnoreCase)
            || errorName.Contains("NotAuthorized", StringComparison.OrdinalIgnoreCase)
            || errorName.Contains("PermissionDenied", StringComparison.OrdinalIgnoreCase))
        {
            return PlatformLocationStatus.PermissionDenied;
        }

        if (errorName.Contains("ServiceUnknown", StringComparison.OrdinalIgnoreCase)
            || errorName.Contains("NameHasNoOwner", StringComparison.OrdinalIgnoreCase)
            || errorName.Contains("NoReply", StringComparison.OrdinalIgnoreCase)
            || errorName.Contains("Disconnected", StringComparison.OrdinalIgnoreCase)
            || errorName.Contains("FileNotFound", StringComparison.OrdinalIgnoreCase))
        {
            return PlatformLocationStatus.Unavailable;
        }

        return PlatformLocationStatus.Error;
    }

    /// <summary>
    /// Converts raw GeoClue2 <c>org.freedesktop.GeoClue2.Location</c> property values into a
    /// <see cref="PlatformLocationReading"/>, normalizing unknown sentinel values
    /// (<c>-double.MaxValue</c> altitude and negative speed/heading).
    /// </summary>
    internal static PlatformLocationReading? CreateReading(
        double latitude,
        double longitude,
        double? accuracyMetres,
        double? altitudeMetres,
        double? speedMetresPerSecond,
        double? headingDegrees,
        ulong? timestampSeconds,
        ulong? timestampMicroseconds)
    {
        if (!double.IsFinite(latitude) || latitude is < -90.0 or > 90.0
            || !double.IsFinite(longitude) || longitude is < -180.0 or > 180.0)
        {
            return null;
        }

        // GeoClue2 uses -G_MAXDOUBLE (~ -1.79e308) when altitude is unknown.
        double? altitude = altitudeMetres is { } rawAlt && double.IsFinite(rawAlt) && rawAlt > -100_000.0
            ? rawAlt
            : null;

        double? accuracy = accuracyMetres is { } rawAcc && double.IsFinite(rawAcc) && rawAcc >= 0.0
            ? rawAcc
            : null;

        double? speed = speedMetresPerSecond is { } rawSpd && double.IsFinite(rawSpd) && rawSpd >= 0.0
            ? rawSpd
            : null;

        double? heading = headingDegrees is { } rawHdg && double.IsFinite(rawHdg) && rawHdg >= 0.0
            ? rawHdg
            : null;

        var timestamp = DateTimeOffset.UtcNow;
        if (timestampSeconds is > 0 and var sec && sec <= (ulong)long.MaxValue)
        {
            var millis = (long)sec * 1000L + (long)((timestampMicroseconds ?? 0UL) / 1000UL);
            timestamp = DateTimeOffset.FromUnixTimeMilliseconds(millis);
        }

        return new PlatformLocationReading
        {
            Latitude = latitude,
            Longitude = longitude,
            Timestamp = timestamp,
            HorizontalAccuracyMetres = accuracy,
            AltitudeMetres = altitude,
            SpeedMetresPerSecond = speed,
            HeadingDegrees = heading,
        };
    }

    private static uint MapAccuracyLevel(PositionAccuracyPreference preference) =>
        preference switch
        {
            PositionAccuracyPreference.Coarse => AccuracyNeighborhood,
            PositionAccuracyPreference.Balanced => AccuracyStreet,
            _ => AccuracyExact,
        };

    private sealed class GeoClue2Session(
        string busAddress,
        PositionSubscriptionRequest request,
        Action<PlatformLocationReading> onReading,
        Action<PlatformLocationStatus, string?> onStatus,
        ILogger logger) : IAsyncDisposable
    {
        private readonly CancellationTokenSource _cts = new();
        private DBusConnection? _connection;
        private IDisposable? _signalWatcher;
        private string? _clientPath;
        private int _disposed;

        public async Task StartAsync(CancellationToken ct)
        {
            try
            {
                _connection = new DBusConnection(busAddress);
                await _connection.ConnectAsync().ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();

                _clientPath = await GetClientAsync(_connection).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();

                await SetClientPropertyAsync(_connection, _clientPath, "DesktopId", VariantValue.String(DesktopId)).ConfigureAwait(false);
                await SetClientPropertyAsync(
                    _connection,
                    _clientPath,
                    "RequestedAccuracyLevel",
                    VariantValue.UInt32(MapAccuracyLevel(request.DesiredAccuracy))).ConfigureAwait(false);

                if (request.MinDistanceMetres is >= 0.0 and var distance)
                {
                    await SetClientPropertyAsync(
                        _connection,
                        _clientPath,
                        "DistanceThreshold",
                        VariantValue.UInt32((uint)Math.Clamp(Math.Round(distance), 0.0, uint.MaxValue))).ConfigureAwait(false);
                }

                if (request.MinUpdateInterval is { } interval && interval > TimeSpan.Zero)
                {
                    await SetClientPropertyAsync(
                        _connection,
                        _clientPath,
                        "TimeThreshold",
                        VariantValue.UInt32((uint)Math.Clamp(Math.Round(interval.TotalSeconds), 0.0, uint.MaxValue))).ConfigureAwait(false);
                }

                var rule = new MatchRule
                {
                    Type = MessageType.Signal,
                    Sender = GeoClueService,
                    Path = _clientPath,
                    Interface = ClientInterface,
                    Member = "LocationUpdated",
                };

                _signalWatcher = await _connection.AddMatchAsync(
                    rule,
                    static (Message message, object? _) =>
                    {
                        var reader = message.GetBodyReader();
                        _ = reader.ReadObjectPathAsString();
                        return reader.ReadObjectPathAsString();
                    },
                    OnLocationUpdatedSignal,
                    emitOnCapturedContext: false,
                    flags: ObserverFlags.None).ConfigureAwait(false);

                await CallSimpleMethodAsync(_connection, _clientPath, ClientInterface, "Start").ConfigureAwait(false);
                ReportStatus(PlatformLocationStatus.Acquiring, null);

                var initialLocation = await GetCurrentLocationPathAsync(_connection, _clientPath).ConfigureAwait(false);
                if (!string.IsNullOrEmpty(initialLocation) && !string.Equals(initialLocation, "/", StringComparison.Ordinal))
                {
                    await ReadAndPublishLocationAsync(_connection, initialLocation).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                await DisposeAsync().ConfigureAwait(false);
                throw;
            }
            catch (DBusErrorReplyException ex)
            {
                var status = MapDBusError(ex.ErrorName);
                logger.LogDebug(ex, "GeoClue2 D-Bus error '{ErrorName}': {Message}", ex.ErrorName, ex.ErrorMessage);
                ReportStatus(status, status == PlatformLocationStatus.Error ? ex.ErrorMessage : null);
            }
            catch (DBusConnectionException ex)
            {
                logger.LogDebug(ex, "Could not connect to Linux system D-Bus for GeoClue2.");
                ReportStatus(PlatformLocationStatus.Unavailable, null);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                logger.LogWarning(ex, "Linux GeoClue2 location backend failed to start.");
                ReportStatus(PlatformLocationStatus.Unavailable, ex.Message);
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            await _cts.CancelAsync().ConfigureAwait(false);
            _signalWatcher?.Dispose();
            _signalWatcher = null;

            var connection = _connection;
            var clientPath = _clientPath;
            _connection = null;
            _clientPath = null;

            if (connection is not null)
            {
                if (!string.IsNullOrEmpty(clientPath))
                {
                    try
                    {
                        await CallSimpleMethodAsync(connection, clientPath, ClientInterface, "Stop").ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        logger.LogDebug(ex, "Best-effort GeoClue2 Client.Stop failed.");
                    }

                    try
                    {
                        await DeleteClientAsync(connection, clientPath).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        logger.LogDebug(ex, "Best-effort GeoClue2 Manager.DeleteClient failed.");
                    }
                }

                connection.Dispose();
            }

            _cts.Dispose();
        }

        private void OnLocationUpdatedSignal(Notification<string> notification)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            if (notification.HasValue
                && !string.IsNullOrEmpty(notification.Value)
                && !string.Equals(notification.Value, "/", StringComparison.Ordinal)
                && _connection is { } connection)
            {
                var locationPath = notification.Value;
                _ = Task.Run(() => ReadAndPublishLocationAsync(connection, locationPath));
            }
            else if (notification.Exception is not null)
            {
                ReportStatus(PlatformLocationStatus.Unavailable, notification.Exception.Message);
            }
        }

        private async Task ReadAndPublishLocationAsync(DBusConnection connection, string locationPath)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            try
            {
                var properties = await GetAllPropertiesAsync(connection, locationPath, LocationInterface).ConfigureAwait(false);
                if (!TryGetDouble(properties, "Latitude", out var lat)
                    || !TryGetDouble(properties, "Longitude", out var lon))
                {
                    return;
                }

                double? accuracy = TryGetDouble(properties, "Accuracy", out var acc) ? acc : null;
                double? altitude = TryGetDouble(properties, "Altitude", out var alt) ? alt : null;
                double? speed = TryGetDouble(properties, "Speed", out var spd) ? spd : null;
                double? heading = TryGetDouble(properties, "Heading", out var hdg) ? hdg : null;
                (ulong? sec, ulong? usec) = TryGetTimestamp(properties);

                var reading = CreateReading(lat, lon, accuracy, altitude, speed, heading, sec, usec);
                if (reading is not null && Volatile.Read(ref _disposed) == 0)
                {
                    onReading(reading);
                }
            }
            catch (DBusErrorReplyException ex)
            {
                var status = MapDBusError(ex.ErrorName);
                ReportStatus(status, status == PlatformLocationStatus.Error ? ex.ErrorMessage : null);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                logger.LogDebug(ex, "Failed to read GeoClue2 location properties at '{Path}'.", locationPath);
            }
        }

        private void ReportStatus(PlatformLocationStatus status, string? detail)
        {
            if (Volatile.Read(ref _disposed) == 0)
            {
                onStatus(status, detail);
            }
        }

        private static Task<string> GetClientAsync(DBusConnection connection)
        {
            using var writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader(
                destination: GeoClueService,
                path: ManagerPath,
                @interface: ManagerInterface,
                member: "GetClient");
            return connection.CallMethodAsync(
                writer.CreateMessage(),
                static (Message message, object? _) => message.GetBodyReader().ReadObjectPathAsString());
        }

        private static Task DeleteClientAsync(DBusConnection connection, string clientPath)
        {
            using var writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader(
                destination: GeoClueService,
                path: ManagerPath,
                @interface: ManagerInterface,
                signature: "o",
                member: "DeleteClient");
            writer.WriteObjectPath(clientPath);
            return connection.CallMethodAsync(writer.CreateMessage());
        }

        private static Task SetClientPropertyAsync(
            DBusConnection connection,
            string clientPath,
            string propertyName,
            VariantValue value)
        {
            using var writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader(
                destination: GeoClueService,
                path: clientPath,
                @interface: PropertiesInterface,
                signature: "ssv",
                member: "Set");
            writer.WriteString(ClientInterface);
            writer.WriteString(propertyName);
            writer.WriteVariant(value);
            return connection.CallMethodAsync(writer.CreateMessage());
        }

        private static Task CallSimpleMethodAsync(
            DBusConnection connection,
            string path,
            string @interface,
            string member)
        {
            using var writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader(
                destination: GeoClueService,
                path: path,
                @interface: @interface,
                member: member);
            return connection.CallMethodAsync(writer.CreateMessage());
        }

        private static Task<string> GetCurrentLocationPathAsync(DBusConnection connection, string clientPath)
        {
            using var writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader(
                destination: GeoClueService,
                path: clientPath,
                @interface: PropertiesInterface,
                signature: "ss",
                member: "Get");
            writer.WriteString(ClientInterface);
            writer.WriteString("Location");
            return connection.CallMethodAsync(
                writer.CreateMessage(),
                static (Message message, object? _) => message.GetBodyReader().ReadVariantValue().GetObjectPathAsString());
        }

        private static Task<Dictionary<string, VariantValue>> GetAllPropertiesAsync(
            DBusConnection connection,
            string path,
            string @interface)
        {
            using var writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader(
                destination: GeoClueService,
                path: path,
                @interface: PropertiesInterface,
                signature: "s",
                member: "GetAll");
            writer.WriteString(@interface);
            return connection.CallMethodAsync(
                writer.CreateMessage(),
                static (Message message, object? _) => message.GetBodyReader().ReadDictionaryOfStringToVariantValue());
        }

        private static bool TryGetDouble(Dictionary<string, VariantValue> props, string name, out double value)
        {
            if (props.TryGetValue(name, out var variant) && variant.Type == VariantValueType.Double)
            {
                value = variant.GetDouble();
                return true;
            }

            value = 0.0;
            return false;
        }

        private static (ulong? Seconds, ulong? Microseconds) TryGetTimestamp(Dictionary<string, VariantValue> props)
        {
            if (props.TryGetValue("Timestamp", out var variant)
                && variant.Type == VariantValueType.Struct
                && variant.Count >= 2)
            {
                var secItem = variant.GetItem(0);
                var usecItem = variant.GetItem(1);
                if (secItem.Type == VariantValueType.UInt64 && usecItem.Type == VariantValueType.UInt64)
                {
                    return (secItem.GetUInt64(), usecItem.GetUInt64());
                }
            }

            return (null, null);
        }
    }

    private sealed class NoOpDisposable : IAsyncDisposable
    {
        public static NoOpDisposable Instance { get; } = new();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
