using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Core;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// An error's code, shown under its message with a link to its entry on the help
/// page and, where it can be reported, one to the feedback dialog.
/// </summary>
internal sealed class ErrorHelp
{
    /// <summary>Creates the line for an error.</summary>
    /// <param name="code">The error's code.</param>
    /// <param name="urls">Opens the help page.</param>
    /// <param name="report">Opens the feedback dialog for the error; <see langword="null"/> where it can't be reported.</param>
    public ErrorHelp(ErrorCode code, IUrlOpener urls, Action<ErrorCode>? report = null)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(urls);
        Code = code;
        OpenCommand = new RelayCommand(() => urls.Open(ProductLinks.ErrorHelpUrl(code)));
        ReportCommand = report is null ? null : new RelayCommand(() => report(code));
    }

    /// <summary>The error's code.</summary>
    public ErrorCode Code { get; }

    /// <summary>What's shown, such as "SND2102".</summary>
    public string CodeText => Code.Id;

    /// <summary>The link's name for a screen reader, such as "Help with SND2102".</summary>
    public string LinkName => string.Format(CultureInfo.CurrentCulture, Strings.ErrorHelp_LinkNameFormat, Code.Id);

    /// <summary>The report link's name for a screen reader, such as "Report SND2102".</summary>
    public string ReportName => string.Format(CultureInfo.CurrentCulture, Strings.ErrorHelp_ReportNameFormat, Code.Id);

    /// <summary>Opens the error's entry on the help page in the browser.</summary>
    public ICommand OpenCommand { get; }

    /// <summary>Opens the feedback dialog with the error's code, or <see langword="null"/> where it can't be reported.</summary>
    public ICommand? ReportCommand { get; }

    /// <summary>Whether the error can be reported from here.</summary>
    public bool CanReport => ReportCommand is not null;
}
