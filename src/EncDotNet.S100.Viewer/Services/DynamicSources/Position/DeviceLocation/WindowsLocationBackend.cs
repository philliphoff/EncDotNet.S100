using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using EncDotNet.S100.DynamicSources.Position;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Position.DeviceLocation;

/// <summary>
/// In-proc Windows location backend using the Win32 COM Location API
/// (<c>CLSID_Location</c> / <c>ILocation</c> / <c>ILatLongReport</c>) via
/// trim-safe COM vtable interop. Compiles cleanly on cross-platform
/// <c>net10.0</c> without Windows-only NuGet packages or reflection-based COM.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class WindowsLocationBackend : IPlatformLocationBackend
{
    private const uint ClsCtxInprocServer = 0x1;
    private const uint CoInitMultithreaded = 0x0;
    private const int SOk = 0;
    private const int SFalse = 1;
    private const int RpcEChangedMode = unchecked((int)0x80010106);
    private const int EAccessDenied = unchecked((int)0x80070005);

    // LOCATION_REPORT_STATUS values from LocationApi.h.
    internal const int ReportNotSupported = 0;
    internal const int ReportError = 1;
    internal const int ReportAccessDenied = 2;
    internal const int ReportInitializing = 3;
    internal const int ReportRunning = 4;

    // LOCATION_DESIRED_ACCURACY values from LocationApi.h.
    private const int DesiredAccuracyDefault = 0;
    private const int DesiredAccuracyHigh = 1;

    // COM vtable slot indices for IUnknown, ILocation, ILocationReport, and ILatLongReport.
    private const int SlotQueryInterface = 0;
    private const int SlotRelease = 2;
    private const int SlotLocationGetReport = 5;
    private const int SlotLocationGetReportStatus = 6;
    private const int SlotLocationSetReportInterval = 8;
    private const int SlotLocationSetDesiredAccuracy = 10;
    private const int SlotLocationRequestPermissions = 11;

    private const int SlotReportGetTimestamp = 4;
    private const int SlotLatLongGetLatitude = 6;
    private const int SlotLatLongGetLongitude = 7;
    private const int SlotLatLongGetErrorRadius = 8;
    private const int SlotLatLongGetAltitude = 9;
    private const int SlotLatLongGetAltitudeError = 10;

    private static readonly Guid ClsidLocation = new("E5B8E079-EE6D-4E33-A438-C87F2E959254");
    private static readonly Guid IidLocation = new("AB2ECE69-56D9-4F28-B525-DE1B0EE44237");
    private static readonly Guid IidLatLongReport = new("7FED806D-0EF8-4F07-80AC-36A0BEAE3134");
    private static readonly TimeSpan DefaultPollInterval = TimeSpan.FromSeconds(1);

    private readonly ILogger _logger;

    public WindowsLocationBackend(ILoggerFactory? loggerFactory = null)
    {
        _logger = (loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<WindowsLocationBackend>();
    }

    /// <inheritdoc />
    public string DisplayName => "Windows Location";

    /// <inheritdoc />
    public ValueTask<IAsyncDisposable> StartAsync(
        PositionSubscriptionRequest request,
        Action<PlatformLocationReading> onReading,
        Action<PlatformLocationStatus, string?> onStatus,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(onReading);
        ArgumentNullException.ThrowIfNull(onStatus);
        cancellationToken.ThrowIfCancellationRequested();

        var session = new WindowsLocationSession(request, onReading, onStatus, _logger);
        session.Start();
        return ValueTask.FromResult<IAsyncDisposable>(session);
    }

    /// <summary>Maps a Windows <c>LOCATION_REPORT_STATUS</c> code to <see cref="PlatformLocationStatus"/>.</summary>
    internal static PlatformLocationStatus MapReportStatus(int reportStatus) =>
        reportStatus switch
        {
            ReportAccessDenied => PlatformLocationStatus.PermissionDenied,
            ReportNotSupported => PlatformLocationStatus.Unavailable,
            ReportInitializing => PlatformLocationStatus.Acquiring,
            ReportRunning => PlatformLocationStatus.Ready,
            _ => PlatformLocationStatus.Error,
        };

    private sealed class WindowsLocationSession(
        PositionSubscriptionRequest request,
        Action<PlatformLocationReading> onReading,
        Action<PlatformLocationStatus, string?> onStatus,
        ILogger logger) : IAsyncDisposable
    {
        private readonly CancellationTokenSource _cts = new();
        private Task? _pollTask;
        private int _disposed;

        public void Start()
        {
            _pollTask = Task.Run(() => RunLoopAsync(_cts.Token));
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            await _cts.CancelAsync().ConfigureAwait(false);
            if (_pollTask is not null)
            {
                try
                {
                    await _pollTask.ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Expected during shutdown.
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    logger.LogDebug(ex, "Windows location polling loop ended with an exception during disposal.");
                }
            }

            _cts.Dispose();
        }

        private async Task RunLoopAsync(CancellationToken ct)
        {
            var comHr = CoInitializeEx(IntPtr.Zero, CoInitMultithreaded);
            var shouldUninitialize = comHr is SOk or SFalse;
            if (comHr < 0 && comHr != RpcEChangedMode)
            {
                ReportStatus(PlatformLocationStatus.Unavailable, $"COM initialization failed (0x{comHr:X8}).");
                return;
            }

            var pLocation = IntPtr.Zero;
            try
            {
                var clsid = ClsidLocation;
                var iid = IidLocation;
                var createHr = CoCreateInstance(ref clsid, IntPtr.Zero, ClsCtxInprocServer, ref iid, out pLocation);
                if (createHr < 0 || pLocation == IntPtr.Zero)
                {
                    ReportStatus(PlatformLocationStatus.Unavailable, null);
                    return;
                }

                var reportType = IidLatLongReport;
                var accuracy = request.DesiredAccuracy == PositionAccuracyPreference.High
                    ? DesiredAccuracyHigh
                    : DesiredAccuracyDefault;
                GetVtableDelegate<SetDesiredAccuracyFn>(pLocation, SlotLocationSetDesiredAccuracy)(pLocation, ref reportType, accuracy);

                var interval = request.MinUpdateInterval is { } requested && requested >= TimeSpan.FromMilliseconds(250)
                    ? requested
                    : DefaultPollInterval;
                var intervalMs = (uint)Math.Clamp(Math.Round(interval.TotalMilliseconds), 250, 60_000);
                GetVtableDelegate<SetReportIntervalFn>(pLocation, SlotLocationSetReportInterval)(pLocation, ref reportType, intervalMs);

                var permHr = GetVtableDelegate<RequestPermissionsFn>(pLocation, SlotLocationRequestPermissions)(
                    pLocation, IntPtr.Zero, ref reportType, 1, 0);
                if (permHr == EAccessDenied)
                {
                    ReportStatus(PlatformLocationStatus.PermissionDenied, null);
                    return;
                }

                var getStatus = GetVtableDelegate<GetReportStatusFn>(pLocation, SlotLocationGetReportStatus);
                var getReport = GetVtableDelegate<GetReportFn>(pLocation, SlotLocationGetReport);
                PlatformLocationStatus? lastReportedStatus = null;

                while (!ct.IsCancellationRequested)
                {
                    var statusHr = getStatus(pLocation, ref reportType, out var rawStatus);
                    if (statusHr == EAccessDenied)
                    {
                        ReportStatus(PlatformLocationStatus.PermissionDenied, null);
                        return;
                    }

                    if (statusHr < 0)
                    {
                        ReportStatus(PlatformLocationStatus.Unavailable, null);
                        return;
                    }

                    var mapped = MapReportStatus(rawStatus);
                    if (mapped != lastReportedStatus)
                    {
                        lastReportedStatus = mapped;
                        ReportStatus(mapped, null);
                    }

                    if (mapped is PlatformLocationStatus.PermissionDenied or PlatformLocationStatus.Unavailable)
                    {
                        return;
                    }

                    if (mapped == PlatformLocationStatus.Ready)
                    {
                        TryEmitReport(pLocation, getReport, ref reportType);
                    }

                    await Task.Delay(interval, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // Stopped cleanly.
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                logger.LogWarning(ex, "Windows COM location backend failed.");
                ReportStatus(PlatformLocationStatus.Unavailable, ex.Message);
            }
            finally
            {
                ReleaseComPointer(pLocation);
                if (shouldUninitialize)
                {
                    CoUninitialize();
                }
            }
        }

        private void TryEmitReport(IntPtr pLocation, GetReportFn getReport, ref Guid reportType)
        {
            var hr = getReport(pLocation, ref reportType, out var pReport);
            if (hr == EAccessDenied)
            {
                ReportStatus(PlatformLocationStatus.PermissionDenied, null);
                return;
            }

            if (hr < 0 || pReport == IntPtr.Zero)
            {
                return;
            }

            var pLatLong = IntPtr.Zero;
            try
            {
                var latLongIid = IidLatLongReport;
                var qiHr = GetVtableDelegate<QueryInterfaceFn>(pReport, SlotQueryInterface)(pReport, ref latLongIid, out pLatLong);
                if (qiHr < 0 || pLatLong == IntPtr.Zero)
                {
                    return;
                }

                if (GetVtableDelegate<GetDoubleFn>(pLatLong, SlotLatLongGetLatitude)(pLatLong, out var lat) < 0
                    || GetVtableDelegate<GetDoubleFn>(pLatLong, SlotLatLongGetLongitude)(pLatLong, out var lon) < 0)
                {
                    return;
                }

                double? errorRadius = GetVtableDelegate<GetDoubleFn>(pLatLong, SlotLatLongGetErrorRadius)(pLatLong, out var rawErr) >= 0
                    && double.IsFinite(rawErr) && rawErr >= 0.0
                    ? rawErr
                    : null;

                double? altitude = GetVtableDelegate<GetDoubleFn>(pLatLong, SlotLatLongGetAltitude)(pLatLong, out var rawAlt) >= 0
                    && double.IsFinite(rawAlt)
                    ? rawAlt
                    : null;

                double? altitudeError = GetVtableDelegate<GetDoubleFn>(pLatLong, SlotLatLongGetAltitudeError)(pLatLong, out var rawAltErr) >= 0
                    && double.IsFinite(rawAltErr) && rawAltErr >= 0.0
                    ? rawAltErr
                    : null;

                var timestamp = DateTimeOffset.UtcNow;
                if (GetVtableDelegate<GetTimestampFn>(pLatLong, SlotReportGetTimestamp)(pLatLong, out var sysTime) >= 0
                    && sysTime.Year >= 1970 && sysTime.Month is >= 1 and <= 12 && sysTime.Day is >= 1 and <= 31)
                {
                    try
                    {
                        timestamp = new DateTimeOffset(
                            sysTime.Year,
                            sysTime.Month,
                            sysTime.Day,
                            sysTime.Hour,
                            sysTime.Minute,
                            sysTime.Second,
                            sysTime.Milliseconds,
                            TimeSpan.Zero);
                    }
                    catch (ArgumentOutOfRangeException)
                    {
                        // Keep UTC now fallback if sensor returned an invalid calendar date.
                    }
                }

                if (Volatile.Read(ref _disposed) == 0)
                {
                    onReading(new PlatformLocationReading
                    {
                        Latitude = lat,
                        Longitude = lon,
                        Timestamp = timestamp,
                        HorizontalAccuracyMetres = errorRadius,
                        AltitudeMetres = altitude,
                        VerticalAccuracyMetres = altitudeError,
                    });
                }
            }
            finally
            {
                ReleaseComPointer(pLatLong);
                ReleaseComPointer(pReport);
            }
        }

        private void ReportStatus(PlatformLocationStatus status, string? detail)
        {
            if (Volatile.Read(ref _disposed) == 0)
            {
                onStatus(status, detail);
            }
        }
    }

    private static TDelegate GetVtableDelegate<TDelegate>(IntPtr comObject, int slotIndex)
        where TDelegate : Delegate
    {
        var vtable = Marshal.ReadIntPtr(comObject);
        var functionPtr = Marshal.ReadIntPtr(vtable, slotIndex * IntPtr.Size);
        return Marshal.GetDelegateForFunctionPointer<TDelegate>(functionPtr);
    }

    private static void ReleaseComPointer(IntPtr comObject)
    {
        if (comObject != IntPtr.Zero)
        {
            GetVtableDelegate<ReleaseFn>(comObject, SlotRelease)(comObject);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemTime
    {
        public ushort Year;
        public ushort Month;
        public ushort DayOfWeek;
        public ushort Day;
        public ushort Hour;
        public ushort Minute;
        public ushort Second;
        public ushort Milliseconds;
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int QueryInterfaceFn(IntPtr self, ref Guid riid, out IntPtr ppvObject);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint ReleaseFn(IntPtr self);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetReportFn(IntPtr self, ref Guid reportType, out IntPtr ppLocationReport);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetReportStatusFn(IntPtr self, ref Guid reportType, out int pStatus);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetReportIntervalFn(IntPtr self, ref Guid reportType, uint millisecondsRequested);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int SetDesiredAccuracyFn(IntPtr self, ref Guid reportType, int desiredAccuracy);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int RequestPermissionsFn(IntPtr self, IntPtr hParent, ref Guid pReportTypes, uint count, int fModal);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetTimestampFn(IntPtr self, out SystemTime pCreationTime);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int GetDoubleFn(IntPtr self, out double value);

    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(IntPtr pvReserved, uint dwCoInit);

    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();

    [DllImport("ole32.dll")]
    private static extern int CoCreateInstance(
        ref Guid rclsid,
        IntPtr pUnkOuter,
        uint dwClsContext,
        ref Guid riid,
        out IntPtr ppv);
}
