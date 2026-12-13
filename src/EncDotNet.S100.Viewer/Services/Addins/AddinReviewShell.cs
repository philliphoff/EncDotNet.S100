using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Viewer.ViewModels.Addins;
using Microsoft.Extensions.DependencyInjection;
using ShadUI;

namespace EncDotNet.S100.Viewer.Services.Addins;

/// <summary>Opens the shared add-in review dialog via <see cref="DialogManager"/>.</summary>
internal sealed class AddinReviewShell(IServiceProvider services) : IAddinReviewShell
{
    private const double DialogWidth = 520;

    /// <inheritdoc />
    public void ShowReview(DiscoveredAddin addin, Action<AddinTrustDecision>? onDecided = null)
    {
        ArgumentNullException.ThrowIfNull(addin);
        var hostManager = services.GetRequiredService<AddinHostManager>();
        var dialog = new AddinReviewDialogViewModel(addin, hostManager);
        var dialogs = services.GetRequiredService<DialogManager>();

        if (onDecided is not null)
        {
            dialog.Decided += (_, decision) => onDecided(decision);
        }

        dialog.Closed += (_, _) => dialogs.Close(dialog);
        dialogs.CreateDialog(dialog).Dismissible().WithMaxWidth(DialogWidth).Show();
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
            // Path is visible in the UI so the user can open it manually.
        }
    }
}
