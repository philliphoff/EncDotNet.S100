using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Core;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>An error's code, shown under its message with a link to its entry on the help page.</summary>
internal sealed class ErrorHelp
{
    /// <summary>Creates the line for an error.</summary>
    /// <param name="code">The error's code.</param>
    /// <param name="urls">Opens the help page.</param>
    public ErrorHelp(ErrorCode code, IUrlOpener urls)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(urls);
        Code = code;
        OpenCommand = new RelayCommand(() => urls.Open(ProductLinks.ErrorHelpUrl(code)));
    }

    /// <summary>The error's code.</summary>
    public ErrorCode Code { get; }

    /// <summary>What's shown, such as "SND2102".</summary>
    public string CodeText => Code.Id;

    /// <summary>The link's name for a screen reader, such as "Help with SND2102".</summary>
    public string LinkName => string.Format(CultureInfo.CurrentCulture, Strings.ErrorHelp_LinkNameFormat, Code.Id);

    /// <summary>Opens the error's entry on the help page in the browser.</summary>
    public ICommand OpenCommand { get; }
}
