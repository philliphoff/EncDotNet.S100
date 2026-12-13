namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// Settings-file migrations and the own-ship gate: the Layer Stack's
/// own-ship row mirrors <see cref="ViewerSettings.OwnShipOverlayEnabled"/>
/// (own-ship UX design P1), and the own-ship state round-trips (P2).
/// </summary>
public class ViewerSettingsMigrationTests
{
    [Theory]
    [InlineData("{\"OwnShipOverlayEnabled\":true,\"DynamicSourceVisibility\":{\"ownship\":false,\"ais\":true}}", true)]
    [InlineData("{\"OwnShipOverlayEnabled\":false,\"DynamicSourceVisibility\":{\"ownship\":true}}", false)]
    [InlineData("{}", false)]
    public void Load_OwnShipRow_MirrorsTheSwitch(string json, bool expected)
    {
        var path = Path.Combine(Path.GetTempPath(), $"viewer-settings-{Path.GetRandomFileName()}.json");
        File.WriteAllText(path, json);
        try
        {
            var s = ViewerSettings.Load(path);

            Assert.Equal(expected, s.OwnShipOverlayEnabled);
            Assert.Equal(expected, s.DynamicSourceVisibility[ViewerSettings.OwnShipVisibilityKey]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Load_KeepsOtherSourcesVisibility()
    {
        var path = Path.Combine(Path.GetTempPath(), $"viewer-settings-{Path.GetRandomFileName()}.json");
        File.WriteAllText(path, "{\"DynamicSourceVisibility\":{\"tides\":false}}");
        try
        {
            Assert.False(ViewerSettings.Load(path).DynamicSourceVisibility["tides"]);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Save_WritesTheOwnShipRowFromTheSwitch()
    {
        var path = Path.Combine(Path.GetTempPath(), $"viewer-settings-{Path.GetRandomFileName()}.json");
        try
        {
            var s = ViewerSettings.Load(path);
            s.OwnShipOverlayEnabled = true;
            s.DynamicSourceVisibility[ViewerSettings.OwnShipVisibilityKey] = false;
            s.Save();

            var reloaded = ViewerSettings.Load(path);
            Assert.True(reloaded.OwnShipOverlayEnabled);
            Assert.True(reloaded.DynamicSourceVisibility[ViewerSettings.OwnShipVisibilityKey]);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    // ── Issue #295: BasemapEnabled bool → BasemapMode migration ──────

    [Fact]
    public void Load_LegacyBasemapEnabledTrue_MigratesToOnline()
    {
        var path = Path.Combine(Path.GetTempPath(), $"viewer-settings-{Path.GetRandomFileName()}.json");
        File.WriteAllText(path, "{\"BasemapEnabled\":true}");
        try
        {
            var s = ViewerSettings.Load(path);
            Assert.Equal(BasemapMode.Online, s.BasemapMode);
            Assert.True(s.BasemapEnabled);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Load_LegacyBasemapEnabledFalse_MigratesToNone()
    {
        var path = Path.Combine(Path.GetTempPath(), $"viewer-settings-{Path.GetRandomFileName()}.json");
        File.WriteAllText(path, "{\"BasemapEnabled\":false}");
        try
        {
            var s = ViewerSettings.Load(path);
            Assert.Equal(BasemapMode.None, s.BasemapMode);
            Assert.False(s.BasemapEnabled);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Load_NewBasemapModePresent_IsPreserved()
    {
        var path = Path.Combine(Path.GetTempPath(), $"viewer-settings-{Path.GetRandomFileName()}.json");
        File.WriteAllText(path, "{\"BasemapEnabled\":false,\"BasemapMode\":\"Offline\"}");
        try
        {
            var s = ViewerSettings.Load(path);
            Assert.Equal(BasemapMode.Offline, s.BasemapMode);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Default_BasemapMode_IsOffline()
    {
        var path = Path.Combine(Path.GetTempPath(), $"viewer-settings-{Path.GetRandomFileName()}.json");
        try
        {
            var s = ViewerSettings.Load(path);
            Assert.Equal(BasemapMode.Offline, s.BasemapMode);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }
}
