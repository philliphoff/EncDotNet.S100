using Avalonia;
using Avalonia.Controls.Primitives;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>
/// A vessel's tags as a row of small chips, each in its tag's colour with its
/// full name and source in the tooltip (shore watch design C1). The Vessels
/// panel's rows and detail use it; the Watch panel's rows can too. Styled in
/// <c>VesselTagChips.axaml</c>.
/// </summary>
internal sealed class VesselTagChips : TemplatedControl
{
    /// <summary>The chips, in order of importance.</summary>
    public static readonly StyledProperty<IReadOnlyList<VesselTagChip>?> ChipsProperty =
        AvaloniaProperty.Register<VesselTagChips, IReadOnlyList<VesselTagChip>?>(nameof(Chips));

    /// <inheritdoc cref="ChipsProperty"/>
    public IReadOnlyList<VesselTagChip>? Chips
    {
        get => GetValue(ChipsProperty);
        set => SetValue(ChipsProperty, value);
    }
}
