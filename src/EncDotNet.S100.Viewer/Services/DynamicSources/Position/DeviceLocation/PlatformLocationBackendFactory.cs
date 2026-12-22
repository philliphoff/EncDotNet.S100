using EncDotNet.S100.DynamicSources.Position;
using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Position.DeviceLocation;

/// <summary>Selects the in-proc OS device location backend for the current platform.</summary>
internal static class PlatformLocationBackendFactory
{
    /// <summary>
    /// Creates the <see cref="IPlatformLocationBackend"/> for the current operating system,
    /// or <see langword="null"/> on unsupported platforms. Creating the backend never starts
    /// location services or prompts for OS permissions.
    /// </summary>
    public static IPlatformLocationBackend? Create(ILoggerFactory? loggerFactory = null)
    {
        if (OperatingSystem.IsMacOS())
        {
            return new MacCoreLocationBackend(loggerFactory);
        }

        if (OperatingSystem.IsWindows())
        {
            return new WindowsLocationBackend(loggerFactory);
        }

        if (OperatingSystem.IsLinux())
        {
            return new LinuxGeoClue2Backend(loggerFactory);
        }

        return null;
    }

    /// <summary>
    /// Creates a <see cref="DeviceLocationPositionSource"/> backed by the current OS backend,
    /// or <see langword="null"/> when no backend exists for this platform.
    /// </summary>
    public static IPositionSource? CreatePositionSource(
        TimeProvider? timeProvider = null,
        ILoggerFactory? loggerFactory = null)
    {
        var backend = Create(loggerFactory);
        return backend is null
            ? null
            : new DeviceLocationPositionSource(backend, timeProvider, loggerFactory);
    }
}
