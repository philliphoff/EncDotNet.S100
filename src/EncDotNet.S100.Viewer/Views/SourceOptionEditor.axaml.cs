using Avalonia.Controls;
using Avalonia.Data.Converters;

namespace EncDotNet.S100.Viewer.Views;

/// <summary>Edits one option of a live feed or an AIS input, with its label and hint.</summary>
public partial class SourceOptionEditor : UserControl
{
    /// <summary>A secret is masked; other options aren't.</summary>
    public static readonly IValueConverter SecretMask =
        new FuncValueConverter<bool, char>(isSecret => isSecret ? '•' : '\0');

    /// <summary>Creates the editor.</summary>
    public SourceOptionEditor()
    {
        InitializeComponent();
    }
}
