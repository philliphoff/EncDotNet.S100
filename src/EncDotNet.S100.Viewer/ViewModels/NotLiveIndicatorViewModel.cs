using System.Globalization;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Liveness;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// The label on each map that says the situation shown isn't happening now,
/// and why (#2236). It shows as long as there is a reason and has no way to
/// dismiss it.
/// </summary>
internal sealed class NotLiveIndicatorViewModel : ViewModelBase, IDisposable
{
    private readonly LiveStatusService _service;
    private readonly ITimeFormatProvider _format;
    private readonly Action<Action> _post;
    private bool _isVisible;
    private string _summary = string.Empty;
    private IReadOnlyList<NotLiveReason> _reasons = [];

    /// <summary>Creates the view model.</summary>
    /// <param name="service">Whether the situation shown is happening now.</param>
    /// <param name="format">How times are shown.</param>
    /// <param name="post">Runs an action on the UI thread.</param>
    public NotLiveIndicatorViewModel(LiveStatusService service, ITimeFormatProvider format, Action<Action> post)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(post);
        _service = service;
        _format = format;
        _post = post;
        _service.Changed += OnChanged;
        Refresh();
    }

    /// <summary>Whether something isn't live.</summary>
    public bool IsVisible
    {
        get => _isVisible;
        private set => SetProperty(ref _isVisible, value);
    }

    /// <summary>What isn't live, in a few words: "Clock stopped · AIS simulated".</summary>
    public string Summary
    {
        get => _summary;
        private set
        {
            if (SetProperty(ref _summary, value))
                OnPropertyChanged(nameof(AccessibleName));
        }
    }

    /// <summary>The whole label, for a screen reader.</summary>
    public string AccessibleName => string.Format(CultureInfo.CurrentCulture, Strings.NotLive_NameFormat, Strings.NotLive_Title, _summary);

    /// <summary>Each reason in full, for the flyout.</summary>
    public IReadOnlyList<NotLiveReason> Reasons
    {
        get => _reasons;
        private set => SetProperty(ref _reasons, value);
    }

    /// <summary>Reads the state again. Call it on the UI thread.</summary>
    public void Refresh()
    {
        var status = _service.Current;
        Summary = string.Join(" · ", LiveStatusText.Short(status));
        Reasons = LiveStatusText.Reasons(status, _format.Current);
        IsVisible = !status.IsLive;
    }

    /// <inheritdoc />
    public void Dispose() => _service.Changed -= OnChanged;

    private void OnChanged(object? sender, EventArgs e) => _post(Refresh);
}
