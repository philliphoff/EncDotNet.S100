using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Notifications;
using Microsoft.Extensions.Time.Testing;

namespace EncDotNet.S100.Viewer.Tests.Notifications;

/// <summary>
/// Factory helpers that build a real <see cref="NotificationService"/> wired
/// to the synchronous <see cref="ImmediateUiDispatcher"/> for headless tests.
/// </summary>
internal static class TestNotifications
{
    /// <summary>Creates a service backed by a <see cref="FakeTimeProvider"/>.</summary>
    public static NotificationService Create(out FakeTimeProvider time)
    {
        time = new FakeTimeProvider();
        return new NotificationService(new ImmediateUiDispatcher(), time, new RecordingUrls());
    }

    /// <summary>Creates a service with a throwaway time provider.</summary>
    public static NotificationService Create() => Create(out _);
}

/// <summary>An <see cref="IUrlOpener"/> that opens no browser and keeps what it was asked for.</summary>
internal sealed class RecordingUrls : IUrlOpener
{
    public List<string> Opened { get; } = [];

    public void Open(string url) => Opened.Add(url);
}
