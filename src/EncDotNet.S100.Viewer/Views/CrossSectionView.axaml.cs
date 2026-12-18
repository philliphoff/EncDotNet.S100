using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using EncDotNet.S100.Viewer.ViewModels;
using Field = EncDotNet.S100.Viewer.ViewModels.CrossSectionViewModel.Field;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>
/// The Cross section tab. Its fields commit on Enter or when focus leaves
/// them, and Esc reverts a field before it reaches the window.
/// </summary>
internal sealed partial class CrossSectionView : UserControl
{
    public CrossSectionView()
    {
        InitializeComponent();
        Wire(ABox, Field.A);
        Wire(BBox, Field.B);
        Wire(DraftBox, Field.Draft);
        Wire(SquatBox, Field.Squat);
        Wire(UkcBox, Field.Ukc);
        Wire(NeededBox, Field.Needed);
        Wire(NeededWidthBox, Field.NeededWidth);
        SectionPlot.CursorRequested += (_, metres) => ViewModel?.SetCursor(metres);
        TideCurve.TimeRequested += (_, time) => ViewModel?.Tide.SetTime(time);
        TideCurve.LiveRequested += (_, _) => ViewModel?.Tide.GoLive();
        TideCurve.SetText = text => ViewModel?.Tide.TrySetTime(text) ?? false;
    }

    private CrossSectionViewModel? ViewModel => DataContext as CrossSectionViewModel;

    private void Wire(TextBox box, Field field)
    {
        box.GotFocus += (_, _) => ViewModel?.BeginEdit(field);
        box.LostFocus += (_, _) => ViewModel?.Commit(field);
        // Tunnel, so Enter reaches us before the window's tool bindings.
        box.AddHandler(KeyDownEvent, (_, e) => OnFieldKeyDown(e, field), RoutingStrategies.Tunnel);
    }

    private void OnFieldKeyDown(KeyEventArgs e, Field field)
    {
        if (ViewModel is not { } vm)
            return;
        switch (e.Key)
        {
            case Key.Enter:
                vm.Commit(field);
                e.Handled = true;
                break;
            case Key.Escape when vm.HasPendingEdit(field):
                vm.Revert(field);
                e.Handled = true;
                break;
        }
    }
}
