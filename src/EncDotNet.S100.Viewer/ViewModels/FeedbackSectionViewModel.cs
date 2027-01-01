namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// Something the user can add to a problem report, such as the map area. It's
/// left out until they choose it, and they see and can change its text.
/// </summary>
internal sealed class FeedbackSectionViewModel : ViewModelBase
{
    /// <summary>Creates a section.</summary>
    /// <param name="title">What the check box says.</param>
    /// <param name="note">What to know about it, or null for nothing.</param>
    /// <param name="reportHeading">Its heading in the report, in English like the rest of the report.</param>
    /// <param name="text">What would be added.</param>
    public FeedbackSectionViewModel(string title, string? note, string reportHeading, string text)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(reportHeading);
        ArgumentNullException.ThrowIfNull(text);
        Title = title;
        Note = note;
        ReportHeading = reportHeading;
        _text = text;
    }

    /// <summary>What the check box says.</summary>
    public string Title { get; }

    /// <summary>What to know about it, or null for nothing.</summary>
    public string? Note { get; }

    /// <summary>Its heading in the report.</summary>
    public string ReportHeading { get; }

    private bool _isIncluded;
    /// <summary>Whether it's in the report. Off until the user chooses it.</summary>
    public bool IsIncluded
    {
        get => _isIncluded;
        set => SetProperty(ref _isIncluded, value);
    }

    private string _text;
    /// <summary>What's added, as the user left it.</summary>
    public string Text
    {
        get => _text;
        set => SetProperty(ref _text, value);
    }
}
