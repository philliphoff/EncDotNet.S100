using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using EncDotNet.S100.DynamicSources.Position;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Position.DeviceLocation;

/// <summary>
/// In-proc macOS CoreLocation backend using the Objective-C runtime
/// (<c>libobjc.A.dylib</c> + <c>CoreLocation.framework</c> + GCD main queue).
/// Lazily loads CoreLocation and creates <c>CLLocationManager</c> only when
/// <see cref="StartAsync"/> is called so app startup never triggers an OS
/// permission prompt.
/// </summary>
[SupportedOSPlatform("macos")]
internal sealed class MacCoreLocationBackend : IPlatformLocationBackend
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";
    private const string LibSystem = "/usr/lib/libSystem.B.dylib";
    private const string CoreLocationFramework = "/System/Library/Frameworks/CoreLocation.framework/CoreLocation";
    private const string DelegateClassName = "SoundChartsLocationDelegate";

    // CLAuthorizationStatus values on macOS.
    private const int AuthNotDetermined = 0;
    private const int AuthRestricted = 1;
    private const int AuthDenied = 2;
    private const int AuthAuthorizedAlways = 3;
    private const int AuthAuthorizedWhenInUse = 4;

    // CLError codes.
    private const long ClErrorLocationUnknown = 0;
    private const long ClErrorDenied = 1;

    // CLLocationAccuracy constants.
    private const double AccuracyBest = -1.0;
    private const double AccuracyNearestTenMeters = 10.0;
    private const double AccuracyHundredMeters = 100.0;
    private const double DistanceFilterNone = -1.0;

    private static readonly Lock InitGate = new();
    private static readonly ConcurrentDictionary<IntPtr, MacLocationSession> ActiveSessions = new();

    // Pinned static delegates backing the Objective-C delegate methods and GCD trampoline so GC never collects them.
    private static readonly DispatchFunctionCallback DispatchTrampoline = OnDispatchExecute;
    private static readonly DidUpdateLocationsCallback DidUpdateLocationsTrampoline = OnDidUpdateLocations;
    private static readonly DidFailWithErrorCallback DidFailWithErrorTrampoline = OnDidFailWithError;
    private static readonly DidChangeAuthorizationCallback DidChangeAuthorizationTrampoline = OnDidChangeAuthorization;
    private static readonly LegacyDidChangeAuthorizationCallback LegacyDidChangeAuthorizationTrampoline = OnLegacyDidChangeAuthorization;

    private static bool _initialized;
    private static bool _available;
    private static IntPtr _mainQueue;
    private static IntPtr _locationManagerClass;
    private static IntPtr _delegateClass;

    private readonly ILogger _logger;

    public MacCoreLocationBackend(ILoggerFactory? loggerFactory = null)
    {
        _logger = (loggerFactory ?? NullLoggerFactory.Instance).CreateLogger<MacCoreLocationBackend>();
    }

    /// <inheritdoc />
    public string DisplayName => "macOS CoreLocation";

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

        if (!EnsureInitialized(_logger))
        {
            onStatus(PlatformLocationStatus.Unavailable, null);
            return ValueTask.FromResult<IAsyncDisposable>(NoOpDisposable.Instance);
        }

        var session = new MacLocationSession(request, onReading, onStatus, _logger);
        session.Start();
        return ValueTask.FromResult<IAsyncDisposable>(session);
    }

    /// <summary>Maps a CoreLocation <c>CLAuthorizationStatus</c> integer to a <see cref="PlatformLocationStatus"/>.</summary>
    internal static PlatformLocationStatus MapAuthorizationStatus(int authorizationStatus) =>
        authorizationStatus switch
        {
            AuthRestricted or AuthDenied => PlatformLocationStatus.PermissionDenied,
            AuthAuthorizedAlways or AuthAuthorizedWhenInUse => PlatformLocationStatus.Acquiring,
            AuthNotDetermined => PlatformLocationStatus.Acquiring,
            _ => PlatformLocationStatus.Unavailable,
        };

    /// <summary>Maps a CoreLocation <c>CLError</c> code to a <see cref="PlatformLocationStatus"/>.</summary>
    internal static PlatformLocationStatus MapCoreLocationError(long errorCode) =>
        errorCode switch
        {
            ClErrorDenied => PlatformLocationStatus.PermissionDenied,
            ClErrorLocationUnknown => PlatformLocationStatus.Acquiring,
            _ => PlatformLocationStatus.Error,
        };

    /// <summary>
    /// Converts raw <c>CLLocation</c> fields into a <see cref="PlatformLocationReading"/>,
    /// returning <see langword="null"/> when <paramref name="horizontalAccuracy"/> is negative
    /// (CoreLocation's invalid-fix sentinel) and normalizing negative <paramref name="course"/>
    /// or <paramref name="speed"/> to <see langword="null"/>.
    /// </summary>
    internal static PlatformLocationReading? CreateReading(
        double latitude,
        double longitude,
        double horizontalAccuracy,
        double altitude,
        double verticalAccuracy,
        double course,
        double speed,
        double unixTimestampSeconds)
    {
        if (!double.IsFinite(latitude) || latitude is < -90.0 or > 90.0
            || !double.IsFinite(longitude) || longitude is < -180.0 or > 180.0
            || !double.IsFinite(horizontalAccuracy) || horizontalAccuracy < 0.0)
        {
            return null;
        }

        var hasValidVertical = double.IsFinite(verticalAccuracy) && verticalAccuracy >= 0.0;
        var timestamp = double.IsFinite(unixTimestampSeconds) && unixTimestampSeconds > 0.0
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Round(unixTimestampSeconds * 1000.0))
            : DateTimeOffset.UtcNow;

        return new PlatformLocationReading
        {
            Latitude = latitude,
            Longitude = longitude,
            Timestamp = timestamp,
            HorizontalAccuracyMetres = horizontalAccuracy,
            AltitudeMetres = hasValidVertical && double.IsFinite(altitude) ? altitude : null,
            VerticalAccuracyMetres = hasValidVertical ? verticalAccuracy : null,
            CourseDegrees = double.IsFinite(course) && course >= 0.0 ? course : null,
            SpeedMetresPerSecond = double.IsFinite(speed) && speed >= 0.0 ? speed : null,
            IsNetworkDerived = horizontalAccuracy >= DeviceLocationPositionSource.CoarseAccuracyThresholdMetres,
        };
    }

    private static double MapDesiredAccuracy(PositionAccuracyPreference preference) =>
        preference switch
        {
            PositionAccuracyPreference.Coarse => AccuracyHundredMeters,
            PositionAccuracyPreference.Balanced => AccuracyNearestTenMeters,
            _ => AccuracyBest,
        };

    private static bool EnsureInitialized(ILogger logger)
    {
        lock (InitGate)
        {
            if (_initialized)
            {
                return _available;
            }

            _initialized = true;
            try
            {
                if (!NativeLibrary.TryLoad(CoreLocationFramework, out _))
                {
                    logger.LogDebug("Could not load macOS CoreLocation.framework.");
                    return false;
                }

                if (!NativeLibrary.TryLoad(LibSystem, out var libSystem)
                    || !NativeLibrary.TryGetExport(libSystem, "_dispatch_main_q", out _mainQueue))
                {
                    logger.LogDebug("Could not resolve _dispatch_main_q from libSystem.");
                    return false;
                }

                _locationManagerClass = objc_getClass("CLLocationManager");
                if (_locationManagerClass == IntPtr.Zero)
                {
                    logger.LogDebug("Objective-C class CLLocationManager was not found.");
                    return false;
                }

                _delegateClass = RegisterDelegateClass();
                if (_delegateClass == IntPtr.Zero)
                {
                    logger.LogDebug("Failed to register Objective-C delegate class '{ClassName}'.", DelegateClassName);
                    return false;
                }

                _available = true;
                return true;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                logger.LogWarning(ex, "Failed to initialize macOS CoreLocation runtime bindings.");
                return false;
            }
        }
    }

    private static IntPtr RegisterDelegateClass()
    {
        var existing = objc_getClass(DelegateClassName);
        if (existing != IntPtr.Zero)
        {
            return existing;
        }

        var nsObject = objc_getClass("NSObject");
        if (nsObject == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        var cls = objc_allocateClassPair(nsObject, DelegateClassName, 0);
        if (cls == IntPtr.Zero)
        {
            return IntPtr.Zero;
        }

        class_addMethod(
            cls,
            sel_registerName("locationManager:didUpdateLocations:"),
            Marshal.GetFunctionPointerForDelegate(DidUpdateLocationsTrampoline),
            "v@:@@");

        class_addMethod(
            cls,
            sel_registerName("locationManager:didFailWithError:"),
            Marshal.GetFunctionPointerForDelegate(DidFailWithErrorTrampoline),
            "v@:@@");

        class_addMethod(
            cls,
            sel_registerName("locationManagerDidChangeAuthorization:"),
            Marshal.GetFunctionPointerForDelegate(DidChangeAuthorizationTrampoline),
            "v@:@");

        class_addMethod(
            cls,
            sel_registerName("locationManager:didChangeAuthorizationStatus:"),
            Marshal.GetFunctionPointerForDelegate(LegacyDidChangeAuthorizationTrampoline),
            "v@:@i");

        objc_registerClassPair(cls);
        return cls;
    }

    private static void DispatchOnMainQueue(Action action)
    {
        var handle = GCHandle.Alloc(action);
        try
        {
            dispatch_async_f(_mainQueue, GCHandle.ToIntPtr(handle), Marshal.GetFunctionPointerForDelegate(DispatchTrampoline));
        }
        catch
        {
            handle.Free();
            throw;
        }
    }

    private static void OnDispatchExecute(IntPtr context)
    {
        var handle = GCHandle.FromIntPtr(context);
        try
        {
            if (handle.Target is Action action)
            {
                action();
            }
        }
        finally
        {
            handle.Free();
        }
    }

    private static void OnDidUpdateLocations(IntPtr self, IntPtr cmd, IntPtr manager, IntPtr locations)
    {
        if (!ActiveSessions.TryGetValue(self, out var session) || locations == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var count = SendNuint(locations, sel_registerName("count"));
            if (count == 0)
            {
                return;
            }

            var location = SendIntPtrNuint(locations, sel_registerName("objectAtIndex:"), count - 1);
            if (location == IntPtr.Zero)
            {
                return;
            }

            var coordinate = SendCoordinate(location, sel_registerName("coordinate"));
            var horizontalAccuracy = SendDouble(location, sel_registerName("horizontalAccuracy"));
            var verticalAccuracy = SendDouble(location, sel_registerName("verticalAccuracy"));
            var altitude = SendDouble(location, sel_registerName("altitude"));
            var course = SendDouble(location, sel_registerName("course"));
            var speed = SendDouble(location, sel_registerName("speed"));

            var timestampObj = SendIntPtr(location, sel_registerName("timestamp"));
            var unixSeconds = timestampObj != IntPtr.Zero
                ? SendDouble(timestampObj, sel_registerName("timeIntervalSince1970"))
                : double.NaN;

            var reading = CreateReading(
                coordinate.Latitude,
                coordinate.Longitude,
                horizontalAccuracy,
                altitude,
                verticalAccuracy,
                course,
                speed,
                unixSeconds);

            if (reading is not null)
            {
                session.PublishReading(reading);
            }
            else
            {
                // Invalid reading (e.g. negative horizontalAccuracy) indicates no usable fix yet.
                session.PublishReading(new PlatformLocationReading
                {
                    Latitude = coordinate.Latitude,
                    Longitude = coordinate.Longitude,
                    Timestamp = DateTimeOffset.UtcNow,
                    HorizontalAccuracyMetres = horizontalAccuracy < 0.0 ? horizontalAccuracy : -1.0,
                });
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            session.LogCallbackError("didUpdateLocations", ex);
        }
    }

    private static void OnDidFailWithError(IntPtr self, IntPtr cmd, IntPtr manager, IntPtr error)
    {
        if (!ActiveSessions.TryGetValue(self, out var session) || error == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var code = (long)SendNint(error, sel_registerName("code"));
            var mapped = MapCoreLocationError(code);
            string? detail = null;
            if (mapped == PlatformLocationStatus.Error)
            {
                var descObj = SendIntPtr(error, sel_registerName("localizedDescription"));
                if (descObj != IntPtr.Zero)
                {
                    var utf8 = SendIntPtr(descObj, sel_registerName("UTF8String"));
                    if (utf8 != IntPtr.Zero)
                    {
                        detail = Marshal.PtrToStringUTF8(utf8);
                    }
                }
            }

            session.PublishStatus(mapped, detail);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            session.LogCallbackError("didFailWithError", ex);
        }
    }

    private static void OnDidChangeAuthorization(IntPtr self, IntPtr cmd, IntPtr manager)
    {
        if (!ActiveSessions.TryGetValue(self, out var session) || manager == IntPtr.Zero)
        {
            return;
        }

        try
        {
            var status = ReadAuthorizationStatus(manager);
            session.HandleAuthorizationChanged(manager, status);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            session.LogCallbackError("locationManagerDidChangeAuthorization", ex);
        }
    }

    private static void OnLegacyDidChangeAuthorization(IntPtr self, IntPtr cmd, IntPtr manager, int status)
    {
        if (!ActiveSessions.TryGetValue(self, out var session) || manager == IntPtr.Zero)
        {
            return;
        }

        try
        {
            session.HandleAuthorizationChanged(manager, status);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            session.LogCallbackError("didChangeAuthorizationStatus", ex);
        }
    }

    private static int ReadAuthorizationStatus(IntPtr manager)
    {
        var authSel = sel_registerName("authorizationStatus");
        if (SendBoolIntPtr(manager, sel_registerName("respondsToSelector:"), authSel) != 0)
        {
            return SendInt(manager, authSel);
        }

        return SendInt(_locationManagerClass, authSel);
    }

    private sealed class MacLocationSession(
        PositionSubscriptionRequest request,
        Action<PlatformLocationReading> onReading,
        Action<PlatformLocationStatus, string?> onStatus,
        ILogger logger) : IAsyncDisposable
    {
        private readonly Lock _gate = new();
        private IntPtr _manager;
        private IntPtr _delegateObj;
        private bool _disposed;

        public void Start()
        {
            DispatchOnMainQueue(StartOnMainQueue);
        }

        public void PublishReading(PlatformLocationReading reading)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }
            }

            onReading(reading);
        }

        public void PublishStatus(PlatformLocationStatus status, string? message)
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }
            }

            onStatus(status, message);
        }

        public void HandleAuthorizationChanged(IntPtr manager, int status)
        {
            lock (_gate)
            {
                if (_disposed || _manager != manager)
                {
                    return;
                }
            }

            var servicesEnabled = SendBool(_locationManagerClass, sel_registerName("locationServicesEnabled")) != 0;
            if (!servicesEnabled)
            {
                PublishStatus(PlatformLocationStatus.Unavailable, null);
                return;
            }

            var mapped = MapAuthorizationStatus(status);
            PublishStatus(mapped, null);

            if (status is AuthAuthorizedAlways or AuthAuthorizedWhenInUse)
            {
                SendVoid(manager, sel_registerName("startUpdatingLocation"));
            }
        }

        public void LogCallbackError(string callbackName, Exception ex) =>
            logger.LogWarning(ex, "macOS CoreLocation callback '{Callback}' failed.", callbackName);

        public ValueTask DisposeAsync()
        {
            IntPtr delegateToRemove;
            lock (_gate)
            {
                if (_disposed)
                {
                    return ValueTask.CompletedTask;
                }

                _disposed = true;
                delegateToRemove = _delegateObj;
            }

            if (delegateToRemove != IntPtr.Zero)
            {
                ActiveSessions.TryRemove(delegateToRemove, out _);
            }

            DispatchOnMainQueue(StopOnMainQueue);
            return ValueTask.CompletedTask;
        }

        private void StartOnMainQueue()
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }
            }

            try
            {
                if (SendBool(_locationManagerClass, sel_registerName("locationServicesEnabled")) == 0)
                {
                    PublishStatus(PlatformLocationStatus.Unavailable, null);
                    return;
                }

                var allocSel = sel_registerName("alloc");
                var initSel = sel_registerName("init");
                var manager = SendIntPtr(SendIntPtr(_locationManagerClass, allocSel), initSel);
                var delegateObj = SendIntPtr(SendIntPtr(_delegateClass, allocSel), initSel);

                if (manager == IntPtr.Zero || delegateObj == IntPtr.Zero)
                {
                    ReleaseIfNonZero(manager);
                    ReleaseIfNonZero(delegateObj);
                    PublishStatus(PlatformLocationStatus.Unavailable, null);
                    return;
                }

                lock (_gate)
                {
                    if (_disposed)
                    {
                        ReleaseIfNonZero(manager);
                        ReleaseIfNonZero(delegateObj);
                        return;
                    }

                    _manager = manager;
                    _delegateObj = delegateObj;
                    ActiveSessions[delegateObj] = this;
                }

                SendVoidIntPtr(manager, sel_registerName("setDelegate:"), delegateObj);
                SendVoidDouble(manager, sel_registerName("setDesiredAccuracy:"), MapDesiredAccuracy(request.DesiredAccuracy));
                var distanceFilter = request.MinDistanceMetres is > 0.0 and var dist ? dist : DistanceFilterNone;
                SendVoidDouble(manager, sel_registerName("setDistanceFilter:"), distanceFilter);

                var status = ReadAuthorizationStatus(manager);
                var mapped = MapAuthorizationStatus(status);
                PublishStatus(mapped, null);

                if (status is AuthDenied or AuthRestricted)
                {
                    return;
                }

                if (status == AuthNotDetermined)
                {
                    var reqSel = sel_registerName("requestWhenInUseAuthorization");
                    if (SendBoolIntPtr(manager, sel_registerName("respondsToSelector:"), reqSel) != 0)
                    {
                        SendVoid(manager, reqSel);
                    }
                }

                SendVoid(manager, sel_registerName("startUpdatingLocation"));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                logger.LogWarning(ex, "Failed to start macOS CoreLocation session.");
                PublishStatus(PlatformLocationStatus.Unavailable, ex.Message);
            }
        }

        private void StopOnMainQueue()
        {
            IntPtr manager;
            IntPtr delegateObj;
            lock (_gate)
            {
                manager = _manager;
                delegateObj = _delegateObj;
                _manager = IntPtr.Zero;
                _delegateObj = IntPtr.Zero;
            }

            if (delegateObj != IntPtr.Zero)
            {
                ActiveSessions.TryRemove(delegateObj, out _);
            }

            if (manager != IntPtr.Zero)
            {
                SendVoid(manager, sel_registerName("stopUpdatingLocation"));
                SendVoidIntPtr(manager, sel_registerName("setDelegate:"), IntPtr.Zero);
                ReleaseIfNonZero(manager);
            }

            ReleaseIfNonZero(delegateObj);
        }

        private static void ReleaseIfNonZero(IntPtr obj)
        {
            if (obj != IntPtr.Zero)
            {
                SendVoid(obj, sel_registerName("release"));
            }
        }
    }

    private sealed class NoOpDisposable : IAsyncDisposable
    {
        public static NoOpDisposable Instance { get; } = new();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ClLocationCoordinate2D
    {
        public double Latitude;
        public double Longitude;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DispatchFunctionCallback(IntPtr context);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DidUpdateLocationsCallback(IntPtr self, IntPtr cmd, IntPtr manager, IntPtr locations);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DidFailWithErrorCallback(IntPtr self, IntPtr cmd, IntPtr manager, IntPtr error);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DidChangeAuthorizationCallback(IntPtr self, IntPtr cmd, IntPtr manager);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void LegacyDidChangeAuthorizationCallback(IntPtr self, IntPtr cmd, IntPtr manager, int status);

    [DllImport(LibSystem)]
    private static extern void dispatch_async_f(IntPtr queue, IntPtr context, IntPtr work);

    [DllImport(ObjC)]
    private static extern IntPtr objc_getClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(ObjC)]
    private static extern IntPtr objc_allocateClassPair(IntPtr superclass, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, nuint extraBytes);

    [DllImport(ObjC)]
    private static extern void objc_registerClassPair(IntPtr cls);

    [DllImport(ObjC)]
    private static extern byte class_addMethod(IntPtr cls, IntPtr selector, IntPtr imp, [MarshalAs(UnmanagedType.LPUTF8Str)] string types);

    [DllImport(ObjC)]
    private static extern IntPtr sel_registerName([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendIntPtr(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr SendIntPtrNuint(IntPtr receiver, IntPtr selector, nuint index);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SendVoid(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SendVoidIntPtr(IntPtr receiver, IntPtr selector, IntPtr argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void SendVoidDouble(IntPtr receiver, IntPtr selector, double argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern byte SendBool(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern byte SendBoolIntPtr(IntPtr receiver, IntPtr selector, IntPtr argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern int SendInt(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint SendNint(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nuint SendNuint(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern double SendDouble(IntPtr receiver, IntPtr selector);

    // 16-byte struct of two doubles is returned in registers on both arm64 (d0/d1) and x86_64 (xmm0/xmm1).
    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern ClLocationCoordinate2D SendCoordinate(IntPtr receiver, IntPtr selector);
}
