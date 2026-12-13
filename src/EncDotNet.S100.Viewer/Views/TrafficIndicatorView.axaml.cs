using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>The status bar's TRAFFIC cell.</summary>
public partial class TrafficIndicatorView : UserControl
{
    /// <summary>Creates the cell.</summary>
    public TrafficIndicatorView()
    {
        InitializeComponent();
    }

    private void InitializeComponent() => AvaloniaXamlLoader.Load(this);

    private void OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || DataContext is not TrafficIndicatorViewModel traffic)
            return;
        if (traffic.HasFix)
            FlyoutBase.ShowAttachedFlyout(button);
        else
            traffic.OpenVesselsCommand.Execute(null);
    }

    private void OnFlyoutClick(object? sender, RoutedEventArgs e)
    {
        if (this.FindControl<Button>("TrafficButton") is { } button)
            FlyoutBase.GetAttachedFlyout(button)?.Hide();
    }
}
