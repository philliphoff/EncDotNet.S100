using System.Globalization;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Addins;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.ViewModels;
using Mapsui;
using Mapsui.Projections;
using Microsoft.Extensions.DependencyInjection;
using ShadUI;

namespace EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

/// <summary>The main window's dialogs, Logs panel and map, for the list of AIS inputs.</summary>
/// <param name="services">Resolves them when they're used, since the window is built after the list.</param>
internal sealed class AisInputsShell(IServiceProvider services) : IAisInputsShell
{
    private const double DialogWidth = 460;

    // About a port and its approaches.
    private const double OwnShipHalfSpanDegrees = 0.25;

    /// <inheritdoc />
    public bool HasOwnShip => services.GetService<IOwnShipPositionProvider>()?.Current is not null;

    /// <inheritdoc />
    public void Show(AisInputDialogViewModel dialog)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        var dialogs = services.GetRequiredService<DialogManager>();
        dialog.Closed += (_, _) => dialogs.Close(dialog);
        dialogs.CreateDialog(dialog).Dismissible().WithMaxWidth(DialogWidth).Show();
    }

    /// <inheritdoc />
    public void ShowAddinReview(DiscoveredAddin addin, Action<AddinTrustDecision>? onDecided = null) =>
        services.GetRequiredService<IAddinReviewShell>().ShowReview(addin, onDecided);

    /// <inheritdoc />
    public void ConfirmRemove(string name, Action remove) =>
        services.GetRequiredService<DialogManager>()
            .CreateDialog(string.Format(CultureInfo.CurrentCulture, Strings.AisInputs_RemoveTitleFormat, name), Strings.AisInputs_RemoveText)
            .WithPrimaryButton(Strings.AisInputs_Menu_Remove, remove, DialogButtonStyle.Destructive)
            .WithCancelButton(Strings.Button_Cancel)
            .Dismissible()
            .Show();

    /// <inheritdoc />
    public void ShowLogs()
    {
        services.GetRequiredService<LogsViewModel>().SearchText = "area:AIS";
        services.GetRequiredService<ShellLayoutViewModel>().ShowLogsCommand.Execute(null);
    }

    /// <inheritdoc />
    public void ZoomToOwnShip()
    {
        if (services.GetService<IOwnShipPositionProvider>()?.Current is not { } ship)
        {
            return;
        }

        var (west, south) = SphericalMercator.FromLonLat(ship.Longitude - OwnShipHalfSpanDegrees, ship.Latitude - OwnShipHalfSpanDegrees);
        var (east, north) = SphericalMercator.FromLonLat(ship.Longitude + OwnShipHalfSpanDegrees, ship.Latitude + OwnShipHalfSpanDegrees);
        services.GetService<IMapViewportController>()?.ZoomToExtent(new MRect(west, south, east, north));
    }

    /// <inheritdoc />
    public void OpenFolder(string path)
    {
        try
        {
            var folder = Directory.CreateDirectory(path);
            if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: { } window })
            {
                _ = window.Launcher.LaunchDirectoryInfoAsync(folder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The path is on screen, so the user can still go there.
        }
    }
}
