namespace EncDotNet.S100.Addins.Tests;

/// <summary>Deletes the temporary folders that tests start add-ins in.</summary>
internal static class TestFolders
{
    private static readonly TimeSpan RetryFor = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Deletes <paramref name="path"/> and everything in it. On Windows a
    /// process started without a console window gets a console host
    /// (conhost) with the same working folder, which can outlive the add-in
    /// by a moment and keep the folder from being deleted, so a sharing
    /// violation is tried again for a few seconds.
    /// </summary>
    public static void Delete(string path)
    {
        var deadline = DateTime.UtcNow + RetryFor;
        while (true)
        {
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && OperatingSystem.IsWindows() && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(100);
            }
        }
    }
}
