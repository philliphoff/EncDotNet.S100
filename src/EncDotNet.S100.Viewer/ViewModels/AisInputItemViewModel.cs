using System.Globalization;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Sources;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>An AIS input's row, and its details when it's selected.</summary>
internal sealed class AisInputItemViewModel : ViewModelBase
{
    private readonly Action<string, bool> _setOn;
    private readonly IUrlOpener _urls;
    private readonly Action<AisInput>? _review;
    private AisInput _input;
    private string _stateText;
    private string _lastMessage;
    private bool _isDropBefore;
    private bool _isDropAfter;

    /// <summary>Creates the row.</summary>
    /// <param name="input">The input.</param>
    /// <param name="now">The operational time.</param>
    /// <param name="realNow">The real time, which reconnecting follows.</param>
    /// <param name="timeFormat">How times are shown.</param>
    /// <param name="setOn">Switches an input on or off by id.</param>
    /// <param name="urls">Opens the help page for a problem's code.</param>
    /// <param name="review">Opens the add-in review dialog when toggling an unapproved add-in on.</param>
    public AisInputItemViewModel(
        AisInput input,
        DateTimeOffset now,
        DateTimeOffset realNow,
        TimeFormat timeFormat,
        Action<string, bool> setOn,
        IUrlOpener urls,
        Action<AisInput>? review = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(setOn);
        ArgumentNullException.ThrowIfNull(urls);
        _input = input;
        _setOn = setOn;
        _urls = urls;
        _review = review;
        _stateText = AisInputText.State(input, now, realNow);
        _lastMessage = LastMessageText(input, now, timeFormat);
    }

    /// <summary>The input as last read.</summary>
    public AisInput Input => _input;

    /// <summary>The input's id.</summary>
    public string Id => _input.Id;

    /// <summary>The input's name.</summary>
    public string Name => _input.Name;

    /// <summary>Its name and state, and whether it isn't live, for a screen reader; it changes only with them.</summary>
    public string AccessibleName
    {
        get
        {
            var name = Format(Strings.AisInputs_RowNameFormat, Name, AisInputText.Name(_input.State));
            return InputKindText.Badge(_input.Status.Kind) is { } badge ? Format(Strings.AisInputs_RowNameFormat, name, badge) : name;
        }
    }

    /// <summary>That its traffic is made up or recorded, in a word, or <see langword="null"/> when it's live.</summary>
    public string? NotLiveBadge => InputKindText.Badge(_input.Status.Kind);

    /// <summary>What <see cref="NotLiveBadge"/> means.</summary>
    public string? NotLiveText => InputKindText.AisDescription(_input.Status.Kind);

    /// <summary>Whether its traffic isn't live.</summary>
    public bool IsNotLive => NotLiveBadge is not null;

    /// <summary>What its switch is called.</summary>
    public string SwitchName => Format(Strings.AisInputs_SwitchFormat, Name);

    /// <summary>Its state with the current rate, age or countdown.</summary>
    public string StateText
    {
        get => _stateText;
        private set => SetProperty(ref _stateText, value);
    }

    /// <summary>Whether it's switched on.</summary>
    public bool IsOn
    {
        get => _input.IsOn;
        set
        {
            if (value != _input.IsOn)
            {
                if (value && CanReview && _review is not null)
                {
                    // Toggling an unapproved/changed/blocked add-in on opens Review instead of starting it.
                    OnPropertyChanged(nameof(IsOn));
                    _review(_input);
                    return;
                }

                _setOn(Id, value);
            }
        }
    }

    public bool IsReceiver => _input.Kind == AisInputKind.Receiver;

    /// <summary>Whether it's an internet feed: a globe.</summary>
    public bool IsInternetFeed => AisInputService.IsInternetFeed(_input.Kind);

    public bool IsRemote => _input.Kind == AisInputKind.Remote;

    public bool IsAddin => _input.Kind == AisInputKind.Addin;

    /// <summary>Whether messages arrive: a filled dot.</summary>
    public bool IsReceiving => _input.State == AisInputState.Receiving;

    /// <summary>Whether it doesn't work and isn't being restarted: an error sign.</summary>
    public bool IsError => AisInputText.IsFailing(_input.State) && !IsRestarting;

    /// <summary>Whether its add-in is being restarted.</summary>
    public bool IsRestarting => _input.State == AisInputState.Restarting;

    /// <summary>Whether it waits for a key or a setting: a lock.</summary>
    public bool NeedsAttention => AisInputText.NeedsAttention(_input.State);

    /// <summary>Whether there's nothing to point out: an empty dot.</summary>
    public bool IsNeutral => !IsReceiving && !IsError && !IsRestarting && !NeedsAttention;

    /// <summary>Its kind and address, such as "Remote endpoint · https://boat-pi.local:7443".</summary>
    public string KindText => _input.Kind switch
    {
        AisInputKind.Receiver => WithAddress(Strings.AisInputs_Kind_Receiver),
        AisInputKind.AisStream or AisInputKind.OpenWaters => Strings.AisInputs_Kind_AisStream,
        AisInputKind.Remote => WithAddress(Strings.AisInputs_Kind_Remote),
        _ => AddinVersion is null
            ? Strings.AisInputs_Kind_Addin
            : Format(Strings.AisInputs_Kind_AddinVersionFormat, AddinVersion),
    };

    private string? AddinVersion =>
        !string.IsNullOrWhiteSpace(_input.Manifest?.Version) ? _input.Manifest.Version
        : !string.IsNullOrWhiteSpace(_input.Addin?.Manifest?.Version) ? _input.Addin.Manifest.Version
        : null;

    /// <summary>What's wrong and what to do about it, or <see langword="null"/>.</summary>
    public string? Problem => AisInputText.Problem(_input);

    /// <summary>Whether there's a <see cref="Problem"/>.</summary>
    public bool HasProblem => Problem is not null;

    /// <summary>The <see cref="Problem"/>'s code and Help link, or <see langword="null"/>.</summary>
    public ErrorHelp? ErrorHelp => AisInputText.Error(_input) is { } error ? new ErrorHelp(error.Code, _urls) : null;

    /// <summary>Whether there's an <see cref="ErrorHelp"/>.</summary>
    public bool HasErrorHelp => AisInputText.Error(_input) is not null;

    /// <summary>When the last message arrived.</summary>
    public string LastMessage
    {
        get => _lastMessage;
        private set => SetProperty(ref _lastMessage, value);
    }

    /// <summary>How many messages arrived this session.</summary>
    public string Messages => Format(Strings.AisInputs_MessagesFormat, _input.Status.MessageCount);

    /// <summary>What a remote endpoint calls itself, once it has answered.</summary>
    public string? Provides => IsRemote ? DescribeManifest(_input.Manifest) : null;

    /// <summary>Whether <see cref="Provides"/> is known.</summary>
    public bool HasProvides => Provides is not null;

    /// <summary>Whether it can be removed.</summary>
    public bool CanRemove => _input.CanRemove;

    /// <summary>Whether it has anything to edit. An add-in's static options from <c>addin.json</c> are available even before launch.</summary>
    public bool CanEdit => !IsAddin || _input.Addin?.Manifest?.Options.Count > 0 || _input.Manifest?.Options.Count > 0;

    /// <summary>Whether Review… is the primary action (new, changed, or blocked local add-in).</summary>
    public bool CanReview => IsAddin
        && _input.Addin?.Manifest is not null
        && _input.State is AisInputState.NeedsReview or AisInputState.Changed or AisInputState.Blocked;

    /// <summary>Whether Try now connects it again.</summary>
    public bool CanTryNow => _input.State == AisInputState.Retrying;

    /// <summary>Whether Start again restarts it.</summary>
    public bool CanStartAgain => _input.State == AisInputState.Stopped;

    /// <summary>Whether Enter key is what it needs.</summary>
    public bool CanEnterKey => _input.State == AisInputState.KeyNeeded && CanEdit;

    /// <summary>Whether Edit is what it needs.</summary>
    public bool MustEdit => _input.State is AisInputState.NeedsHttps or AisInputState.NeedsSettings && CanEdit;

    /// <summary>Whether Edit is one action among others.</summary>
    public bool MayEdit => CanEdit && !CanEnterKey && !MustEdit;

    /// <summary>Whether it's off and can be switched on directly (allowed add-ins or built-in inputs).</summary>
    public bool CanSwitchOn => !IsOn && !CanReview;

    /// <summary>Whether it waits for a narrower view.</summary>
    public bool IsWaitingForZoom => _input.State == AisInputState.WaitingForZoom;

    /// <summary>Whether Logs say more about its state.</summary>
    public bool HasLogs => _input.State is AisInputState.Retrying or AisInputState.Restarting or AisInputState.Stopped;

    /// <summary>Whether an input dragged here would land above it.</summary>
    public bool IsDropBefore
    {
        get => _isDropBefore;
        set => SetProperty(ref _isDropBefore, value);
    }

    /// <summary>Whether an input dragged here would land below it.</summary>
    public bool IsDropAfter
    {
        get => _isDropAfter;
        set => SetProperty(ref _isDropAfter, value);
    }

    /// <summary>A manifest's name and version, such as "Boat AIS bridge 2.1", or <see langword="null"/>.</summary>
    /// <param name="manifest">The manifest.</param>
    public static string? DescribeManifest(EncDotNet.S100.Addins.Protocol.V1.AddinManifest? manifest)
    {
        var name = string.IsNullOrWhiteSpace(manifest?.DisplayName) ? manifest?.Id : manifest.DisplayName;
        return string.IsNullOrWhiteSpace(name) ? null : $"{name} {manifest?.Version}".Trim();
    }

    /// <summary>Shows the input as it is now.</summary>
    /// <param name="input">The input.</param>
    /// <param name="now">The operational time.</param>
    /// <param name="realNow">The real time, which reconnecting follows.</param>
    /// <param name="timeFormat">How times are shown.</param>
    public void Update(AisInput input, DateTimeOffset now, DateTimeOffset realNow, TimeFormat timeFormat)
    {
        ArgumentNullException.ThrowIfNull(input);
        var changed = !Equals(input, _input);
        _input = input;
        StateText = AisInputText.State(input, now, realNow);
        LastMessage = LastMessageText(input, now, timeFormat);
        if (changed)
        {
            OnPropertyChanged(string.Empty);
        }
    }

    private static string LastMessageText(AisInput input, DateTimeOffset now, TimeFormat timeFormat)
    {
        if (input.Status.LastReceivedAt is not { } at)
        {
            return Strings.AisInputs_LastMessageNone;
        }

        var time = now - at < TimeSpan.FromDays(1)
            ? TimeFormatting.FormatClock(at.UtcDateTime, timeFormat)
            : TimeFormatting.Format(at, timeFormat);
        return now - at < TimeSpan.FromMinutes(1)
            ? Format(Strings.AisInputs_LastMessageJustNowFormat, time)
            : Format(Strings.AisInputs_LastMessageFormat, time, SourceStatus.Age(now - at));
    }

    private string WithAddress(string kind) =>
        string.IsNullOrWhiteSpace(_input.Address) ? kind : Format(Strings.AisInputs_KindAddressFormat, kind, _input.Address);

    private static string Format(string format, params object?[] values) => string.Format(CultureInfo.CurrentCulture, format, values);
}
