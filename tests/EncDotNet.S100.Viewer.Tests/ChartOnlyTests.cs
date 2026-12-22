using Avalonia.Controls;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.ViewModels.Activities;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>
/// View › Appearance › Chart Only: <see cref="ShellLayoutViewModel.IsChartOnly"/>
/// hides the docks, Time HUD and status bar without closing them, and shows
/// a dock again when the user asks for it.
/// </summary>
public sealed class ChartOnlyTests : IDisposable
{
    private readonly string _settingsPath = Path.Combine(Path.GetTempPath(), $"viewer-chart-only-{Guid.NewGuid():N}.json");

    public void Dispose()
    {
        try { if (File.Exists(_settingsPath)) File.Delete(_settingsPath); }
        catch { /* best effort */ }
    }

    private sealed class SignalingVm : IActivityTabContentSignal
    {
        public event EventHandler? ContentBecameAvailable;
        public void Raise() => ContentBecameAvailable?.Invoke(this, EventArgs.Empty);
    }

    private sealed class Tab : IActivityTab
    {
        public required string Id { get; init; }
        public int Order { get; init; }
        public string Title { get; init; } = "T";
        public string Tooltip { get; init; } = "Tip";
        public object ViewModel { get; init; } = new object();
        public Control CreateView() => new ContentControl();
        public bool PersistAsLastSelected { get; init; } = true;
        public TabDock Dock { get; init; } = TabDock.Left;
        public bool AutoOpenOnContentSignal { get; init; }
        public Control CreateIcon() => new ContentControl();
        public bool IsVisible { get; init; } = true;
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
    }

    private readonly SignalingVm _pickSignal = new();

    private (ShellLayoutViewModel Layout, ViewerSettings Settings) Create()
    {
        var settings = new ViewerSettings
        {
            SettingsFilePath = _settingsPath,
            IsLeftDockOpen = true,
            IsRightDockOpen = true,
            IsBottomDockOpen = true,
            IsStatusBarVisible = true,
        };
        var timeline = new TimelineViewModel(
            new TestTime(new Microsoft.Extensions.Time.Testing.FakeTimeProvider()).View, null,
            dispatch: action => action(), refresher: null, progress: null, scope: null, library: null);
        IActivityTab[] tabs =
        [
            new Tab { Id = "Datasets", Order = 10, Dock = TabDock.Left },
            new Tab { Id = "PickReport", Order = 10, Dock = TabDock.Right, AutoOpenOnContentSignal = true, ViewModel = _pickSignal },
            new Tab { Id = "Timeline", Order = 10, Dock = TabDock.Bottom },
        ];
        var layout = new ShellLayoutViewModel(settings, tabs, timeline, action => action())
        {
            WindowWidth = 1600,
        };
        return (layout, settings);
    }

    [Fact]
    public void Entering_HidesTheChromeWithoutClosingIt_AndLeavingPutsItBack()
    {
        var (layout, settings) = Create();
        Assert.True(layout.IsLeftDockShown && layout.IsRightDockDocked && layout.IsBottomDockShown && layout.IsStatusBarShown);

        layout.ToggleChartOnlyCommand.Execute(null);

        Assert.True(layout.IsChartOnly);
        Assert.False(layout.IsLeftDockShown);
        Assert.False(layout.IsRightDockDocked);
        Assert.False(layout.IsRightDockPanelVisible);
        Assert.False(layout.IsBottomDockShown);
        Assert.False(layout.IsStatusBarShown);
        // Open, and saved open: only hidden.
        Assert.True(layout.IsLeftDockOpen && layout.IsRightDockOpen && layout.IsBottomDockOpen && layout.IsStatusBarVisible);
        Assert.True(settings.IsLeftDockOpen && settings.IsRightDockOpen && settings.IsBottomDockOpen && settings.IsStatusBarVisible);
        Assert.True(layout.IsDockHiddenByChartOnly(TabDock.Left));

        layout.ToggleChartOnlyCommand.Execute(null);

        Assert.False(layout.IsChartOnly);
        Assert.True(layout.IsLeftDockShown && layout.IsRightDockDocked && layout.IsBottomDockShown && layout.IsStatusBarShown);
    }

    [Fact]
    public void AViewToggle_ShowsItsHiddenDock_AndLeavesTheOthersHidden()
    {
        var (layout, _) = Create();
        layout.IsChartOnly = true;

        layout.TogglePrimarySideBarCommand.Execute(null);

        Assert.True(layout.IsLeftDockOpen);
        Assert.True(layout.IsLeftDockShown);
        Assert.False(layout.IsRightDockPanelVisible);
        Assert.False(layout.IsBottomDockShown);

        layout.ToggleStatusBarCommand.Execute(null);
        Assert.True(layout.IsStatusBarShown);
        Assert.True(layout.IsStatusBarVisible);

        // Pressed again, the toggle closes the dock as usual.
        layout.TogglePrimarySideBarCommand.Execute(null);
        Assert.False(layout.IsLeftDockOpen);
    }

    [Fact]
    public void APick_ShowsObjectInformation()
    {
        var (layout, _) = Create();
        layout.IsChartOnly = true;
        Assert.False(layout.IsRightDockPanelVisible);

        _pickSignal.Raise();

        Assert.True(layout.IsRightDockPanelVisible);
        Assert.False(layout.IsLeftDockShown);
        Assert.True(layout.IsChartOnly);
    }

    [Fact]
    public void TheTimeHud_GivesWayToTheMapStamp()
    {
        var time = new TestTime();
        var timeline = new TimelineViewModel(
            time.WithClock(new Microsoft.Extensions.Time.Testing.FakeTimeProvider()), null,
            action => action(), refresher: null, progress: null, scope: null, library: null);
        var settings = new ViewerSettings { SettingsFilePath = _settingsPath };
        var layout = new ShellLayoutViewModel(
            settings, [new Tab { Id = "Timeline", Order = 10, Dock = TabDock.Bottom }], timeline, action => action())
        {
            WindowWidth = 1600,
        };
        var t0 = new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc);
        time.ApplySnapshot(new EncDotNet.S100.Renderers.Mapsui.MapsuiMapTimeSnapshot
        {
            Minimum = t0,
            Maximum = t0.AddHours(2),
            Current = t0,
            Samples = [t0, t0.AddHours(1), t0.AddHours(2)],
            CoverageSegments = [new EncDotNet.S100.Renderers.Mapsui.MapsuiMapTimeSegment(t0, t0.AddHours(2))],
            Datasets = [new EncDotNet.S100.Renderers.Mapsui.MapsuiMapTimedDataset("x", t0, t0.AddHours(2))],
        });
        Assert.True(layout.IsTimeHudVisible);

        layout.IsChartOnly = true;

        Assert.False(layout.IsTimeHudVisible);
        Assert.True(layout.IsMapStampVisible);
    }

    [Fact]
    public void FullScreen_IsIndependentOfChartOnly()
    {
        var (layout, settings) = Create();

        layout.ToggleWindowFullScreenCommand.Execute(null);

        Assert.True(layout.IsWindowFullScreen);
        Assert.False(layout.IsChartOnly);
        Assert.True(layout.IsLeftDockShown && layout.IsBottomDockShown && layout.IsStatusBarShown);

        layout.IsChartOnly = true;
        layout.ToggleWindowFullScreenCommand.Execute(null);

        Assert.False(layout.IsWindowFullScreen);
        Assert.True(layout.IsChartOnly);
        Assert.False(layout.IsLeftDockShown);
        // Neither is saved.
        Assert.True(settings.IsLeftDockOpen && settings.IsStatusBarVisible);
    }
}
