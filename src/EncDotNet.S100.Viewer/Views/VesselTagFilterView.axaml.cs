using System.ComponentModel;
using Avalonia.Automation;
using Avalonia.Controls;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>A panel's tag and fleet filter button; its data context is a <c>VesselTagFilterViewModel</c>.</summary>
public partial class VesselTagFilterView : UserControl
{
    private VesselTagFilterViewModel? _viewModel;

    /// <summary>Creates the view.</summary>
    public VesselTagFilterView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => Follow(DataContext as VesselTagFilterViewModel);
    }

    private void Follow(VesselTagFilterViewModel? viewModel)
    {
        if (ReferenceEquals(_viewModel, viewModel))
            return;
        if (_viewModel is not null)
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel = viewModel;
        if (_viewModel is not null)
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        RebuildMenu();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(VesselTagFilterViewModel.Options)
            or nameof(VesselTagFilterViewModel.ChosenId)
            or nameof(VesselTagFilterViewModel.ChosenFleetId))
        {
            RebuildMenu();
        }
    }

    private void RebuildMenu()
    {
        if (FilterButton.Flyout is not MenuFlyout menu)
            return;
        menu.Items.Clear();
        if (_viewModel is null)
            return;

        var addedFleetSeparator = false;
        foreach (var option in _viewModel.Options)
        {
            if (option.IsFleet && !addedFleetSeparator)
            {
                menu.Items.Add(new Separator());
                addedFleetSeparator = true;
            }

            var item = new MenuItem
            {
                Header = option.Name,
                ToggleType = MenuItemToggleType.Radio,
                IsChecked = option.IsChosen,
                Command = option.ChooseCommand,
                DataContext = option,
            };
            AutomationProperties.SetAutomationId(item, "Tags.Filter.Option");
            AutomationProperties.SetName(item, option.Name);
            menu.Items.Add(item);
        }
    }
}
