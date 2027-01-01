using System.Collections.ObjectModel;
using System.Globalization;
using System.Security.Cryptography.X509Certificates;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Collections.KnownSources;
using EncDotNet.S100.Collections.Library;
using EncDotNet.S100.Collections.Secom;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.Secom;

namespace EncDotNet.S100.Viewer.ViewModels.Keys;

/// <summary>The tabs of the Keys &amp; certificates page, in their order.</summary>
internal enum KeysTab
{
    /// <summary>MCP identities (certificate and private key).</summary>
    Identities,

    /// <summary>Roots trusted to vouch for servers and signers.</summary>
    Authorities,

    /// <summary>S-100 Part 15 Scheme Administrator roots that vouch for chart data.</summary>
    SchemeAdministrators,

    /// <summary>The systems and permits that open data-protected datasets (S-100 Part 15).</summary>
    ProtectedData,
}

/// <summary>
/// Settings → Keys &amp; certificates (#845): the MCP identities SoundCharts
/// presents, the authorities it trusts, and the systems and permits that open
/// protected charts (<see cref="ProtectedData"/>). Rows, statuses and banners are recomputed from the two
/// stores whenever they change, when the page is shown, and once a day.
/// </summary>
internal sealed class KeysAndCertificatesViewModel : ViewModelBase, ISettingsPage, IDisposable
{
    /// <inheritdoc />
    public SettingsCategory Category => SettingsCategory.KeysAndCertificates;

    /// <inheritdoc />
    public string Title => Strings.Settings_Category_Keys;

    /// <inheritdoc />
    public int Order => 60;

    /// <inheritdoc />
    public string AutomationId => "Settings.Category.Keys";

    /// <summary>A certificate ending within this many days is flagged.</summary>
    public const int EndingSoonDays = 30;

    private readonly SecomIdentityStore _identities;
    private readonly TrustedAuthorityStore _authorities;
    private readonly SchemeAdministratorStore? _schemeAdministrators;
    private readonly IKeysDialogs? _dialogs;
    private readonly TimeProvider _time;
    private readonly Action<Action> _post;
    private readonly ITimer _daily;
    private KeysTab _selectedTab;
    private DateOnly _lastRefreshDay;
    private EncDotNet.S100.Collections.Library.CollectionLibrary? _watchedLibrary;
    private string _usageSignature = string.Empty;

    public KeysAndCertificatesViewModel(
        SecomIdentityStore identities,
        TrustedAuthorityStore authorities,
        IKeysDialogs? dialogs,
        TimeProvider time,
        Action<Action> post,
        SchemeAdministratorStore? schemeAdministrators = null,
        ProtectedDataTabViewModel? protectedData = null)
    {
        ArgumentNullException.ThrowIfNull(identities);
        ArgumentNullException.ThrowIfNull(authorities);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(post);
        _identities = identities;
        _authorities = authorities;
        _dialogs = dialogs;
        _time = time;
        _post = post;
        _schemeAdministrators = schemeAdministrators;
        ProtectedData = protectedData;

        ImportIdentityCommand = new RelayCommand(() => _ = ImportAsync(replacing: null));
        AddAuthorityCommand = new RelayCommand(() => _ = AddAuthorityAsync());
        AddSchemeAdministratorCommand = new RelayCommand(() => _ = AddSchemeAdministratorAsync());
        NoSchemeAdministratorActionCommand = new RelayCommand(OnNoSchemeAdministratorAction);
        UseIdentityCommand = new RelayCommand<string>(id => Use(id));
        SelectTabCommand = new RelayCommand<string>(tab =>
        {
            if (Enum.TryParse<KeysTab>(tab, out var parsed))
                SelectedTab = parsed;
        });

        _identities.Changed += OnStoreChanged;
        _identities.Trust.IdentitiesChanged += OnStoreChanged;
        _authorities.Changed += OnStoreChanged;
        if (_schemeAdministrators is not null)
            _schemeAdministrators.Changed += OnStoreChanged;

        // Recompute "ends in N days" when the date turns (H4).
        _daily = _time.CreateTimer(_ => _post(OnTick), null, TimeSpan.FromHours(1), TimeSpan.FromHours(1));
        Refresh();
    }

    /// <summary>The tab shown.</summary>
    public KeysTab SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (SetProperty(ref _selectedTab, value))
                OnPropertyChanged(nameof(SelectedTabIndex));
        }
    }

    /// <summary><see cref="SelectedTab"/> as a tab index.</summary>
    public int SelectedTabIndex
    {
        get => (int)_selectedTab;
        set
        {
            if (Enum.IsDefined((KeysTab)value))
                SelectedTab = (KeysTab)value;
        }
    }

    /// <summary>The Protected data tab, or <see langword="null"/> without its stores (they are always there outside tests).</summary>
    public ProtectedDataTabViewModel? ProtectedData { get; }

    public bool HasProtectedData => ProtectedData is not null;

    public ObservableCollection<KeysRow> IdentityRows { get; } = [];
    public ObservableCollection<KeysRow> AuthorityRows { get; } = [];
    public ObservableCollection<KeysRow> SchemeAdministratorRows { get; } = [];

    /// <summary>Identities to switch to from the revoked banner: (id, name).</summary>
    public ObservableCollection<KeysRowAction> AlternativeIdentities { get; } = [];

    public string IdentitiesCount { get; private set; } = "0";
    public bool IdentitiesHasError { get; private set; }
    public string AuthoritiesCount { get; private set; } = "0";
    public bool AuthoritiesHasError { get; private set; }

    public bool HasIdentityRows => IdentityRows.Count > 0;
    public bool IsIdentitiesEmpty => IdentityRows.Count == 0;

    public bool HasRevokedBanner { get; private set; }
    public string RevokedBannerTitle { get; private set; } = "";
    public string RevokedBannerBody { get; private set; } = "";
    public bool HasAlternativeIdentities => AlternativeIdentities.Count > 0;

    public bool HasExpiredAuthorityBanner { get; private set; }
    public string ExpiredAuthorityBannerBody { get; private set; } = "";

    public string SchemeAdministratorsCount { get; private set; } = "0";
    public bool SchemeAdministratorsHasError { get; private set; }

    /// <summary>Whether this build has a Scheme administrators store (it always does outside tests).</summary>
    public bool HasSchemeAdministrators => _schemeAdministrators is not null;

    public bool HasExpiredSchemeAdministratorBanner { get; private set; }
    public string ExpiredSchemeAdministratorBannerBody { get; private set; } = "";

    /// <summary>No root is on, so nothing can be verified (shown only when no root has expired).</summary>
    public bool HasNoSchemeAdministratorBanner { get; private set; }

    /// <summary>"Turn on IHO" when the built-in IHO root is off, else "Add from file…".</summary>
    public string NoSchemeAdministratorActionLabel { get; private set; } = "";

    /// <summary>Where private keys stay, for the Identities note (C6).</summary>
    public string IdentitiesNote => string.Format(CultureInfo.CurrentCulture, Strings.Keys_Identities_NoteFormat, _identities.Keys.DisplayName);

    /// <summary>The line Settings shows when the identity needs attention (A2), or <see langword="null"/>.</summary>
    public string? StatusText { get; private set; }
    public bool HasStatus => StatusText is not null;
    public bool StatusIsDestructive { get; private set; }
    public bool StatusIsWarning => HasStatus && !StatusIsDestructive;

    public ICommand ImportIdentityCommand { get; }
    public ICommand AddAuthorityCommand { get; }
    public ICommand AddSchemeAdministratorCommand { get; }
    public ICommand NoSchemeAdministratorActionCommand { get; }
    public ICommand UseIdentityCommand { get; }
    public ICommand SelectTabCommand { get; }

    /// <summary>Raised after <see cref="Refresh"/> rebuilt the page.</summary>
    public event EventHandler? Refreshed;

    /// <summary>
    /// The page was shown: recompute, and check the identity in use for
    /// revocation in the background (H4).
    /// </summary>
    public void OnShown()
    {
        Refresh();
        _ = CheckRevocationAsync();
    }

    /// <summary>Checks the identities for revocation off the UI thread (nothing to do without one, or without a CRL checker).</summary>
    public Task CheckRevocationAsync() =>
        _identities.Trust is { Identities.Count: > 0, Revocation: not null }
            ? Task.Run(() => _identities.CheckRevocation()).ContinueWith(_ => _post(Refresh), TaskScheduler.Default)
            : Task.CompletedTask;

    /// <summary>Recomputes every row, count, banner and the status line.</summary>
    public void Refresh()
    {
        var now = _time.GetUtcNow();
        _lastRefreshDay = DateOnly.FromDateTime(now.LocalDateTime);
        BuildIdentities(now);
        BuildAuthorities(now);
        BuildSchemeAdministrators(now);
        ProtectedData?.Refresh();
        OnPropertyChanged(string.Empty);
        Refreshed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Deletes every stored identity and its key, before all settings are reset.</summary>
    public void RemoveAllIdentities() => _identities.RemoveAll();

    public void Dispose()
    {
        _daily.Dispose();
        ProtectedData?.Dispose();
        _identities.Changed -= OnStoreChanged;
        _identities.Trust.IdentitiesChanged -= OnStoreChanged;
        _authorities.Changed -= OnStoreChanged;
        if (_schemeAdministrators is not null)
            _schemeAdministrators.Changed -= OnStoreChanged;
        if (_watchedLibrary is not null)
            _watchedLibrary.Changed -= OnLibraryChanged;
    }

    /// <summary>Rebuilds when the sources' identity settings change ("Used by", #883 E3); indexing alone doesn't.</summary>
    private void OnLibraryChanged(object? sender, EventArgs e)
    {
        if (UsageSignature() != _usageSignature)
            _post(Refresh);
    }

    private string UsageSignature() => _identities.Library is { } library
        ? string.Join('|', library.Collections.SelectMany(c => c.Sources)
            .Select(s => s.Definition is EncDotNet.S100.Collections.SecomSource secom ? $"{secom.Id}:{secom.Identity}:{secom.DisplayName}" : null)
            .OfType<string>())
        : string.Empty;

    /// <summary>Listens to the Library once the host has given the store one.</summary>
    private void WatchLibrary()
    {
        if (ReferenceEquals(_identities.Library, _watchedLibrary))
            return;
        if (_watchedLibrary is not null)
            _watchedLibrary.Changed -= OnLibraryChanged;
        _watchedLibrary = _identities.Library;
        if (_watchedLibrary is not null)
            _watchedLibrary.Changed += OnLibraryChanged;
    }

    private void OnStoreChanged(object? sender, EventArgs e) => _post(Refresh);

    private void OnTick()
    {
        var now = _time.GetUtcNow();
        if (DateOnly.FromDateTime(now.LocalDateTime) == _lastRefreshDay)
            return;
        Refresh();
        _ = CheckRevocationAsync();
    }

    private void BuildIdentities(DateTimeOffset now)
    {
        WatchLibrary();
        _usageSignature = UsageSignature();
        IdentityRows.Clear();
        AlternativeIdentities.Clear();
        var trust = _identities.Trust;
        var inUse = trust.Identity;

        // A run-only identity (command line, or a path given to the MCP server) is shown but not stored (H2).
        if (inUse is not null && !_identities.Identities.Any(r => string.Equals(r.Thumbprint, inUse.Certificate.Thumbprint, StringComparison.OrdinalIgnoreCase)))
            IdentityRows.Add(TemporaryRow(inUse, fromCommandLine: ReferenceEquals(inUse, _identities.CommandLineIdentity), now));
        else if (_identities.CommandLineIdentity is { } revokedCli && _identities.CommandLineRevokedAt is not null && inUse is null)
            IdentityRows.Add(TemporaryRow(revokedCli, fromCommandLine: true, now));

        SecomIdentityReference? revoked = null;
        foreach (var reference in _identities.Identities)
        {
            var isInUse = inUse is not null && string.Equals(reference.Thumbprint, inUse.Certificate.Thumbprint, StringComparison.OrdinalIgnoreCase);
            var isDefault = string.Equals(_identities.DefaultId, reference.Id, StringComparison.OrdinalIgnoreCase);
            IdentityRows.Add(StoredRow(reference, isDefault, now));
            if (reference.RevokedAt is not null && (revoked is null || reference.RevokedAt > revoked.RevokedAt))
                revoked = reference;
            if (!isInUse && reference.RevokedAt is null && reference.NotAfter > now)
                AlternativeIdentities.Add(new KeysRowAction(reference.Id, reference.DisplayName, UseIdentityCommand));
        }

        HasRevokedBanner = revoked is not null;
        if (revoked is not null)
        {
            RevokedBannerTitle = string.Format(CultureInfo.CurrentCulture, Strings.Keys_Revoked_TitleFormat, revoked.DisplayName);
            RevokedBannerBody = string.Format(CultureInfo.CurrentCulture, Strings.Keys_Revoked_BodyFormat,
                revoked.Issuer ?? Strings.Keys_UnknownIssuer, CertificateText.Date(revoked.RevokedAt!.Value));
        }

        IdentitiesHasError = revoked is not null || IdentityRows.Any(r => r.StatusTone == KeysTone.Destructive);
        IdentitiesCount = IdentitiesHasError ? "!" : IdentityRows.Count.ToString(CultureInfo.InvariantCulture);
        BuildStatus(inUse, revoked, now);
    }

    private void BuildStatus(SecomClientIdentity? inUse, SecomIdentityReference? revoked, DateTimeOffset now)
    {
        StatusText = null;
        StatusIsDestructive = false;
        if (revoked is not null)
        {
            StatusText = string.Format(CultureInfo.CurrentCulture, Strings.Keys_Revoked_TitleFormat, revoked.DisplayName);
            StatusIsDestructive = true;
            return;
        }

        if (inUse is null)
            return;
        var name = _identities.Identities.FirstOrDefault(r => string.Equals(r.Thumbprint, inUse.Certificate.Thumbprint, StringComparison.OrdinalIgnoreCase))?.DisplayName
            ?? inUse.Subject;
        var days = CertificateText.DaysUntil(inUse.NotAfter, now);
        if (inUse.NotAfter <= now)
        {
            StatusText = string.Format(CultureInfo.CurrentCulture, Strings.Keys_StatusLine_EndedFormat, name);
            StatusIsDestructive = true;
        }
        else if (days <= EndingSoonDays)
        {
            StatusText = string.Format(CultureInfo.CurrentCulture, Strings.Keys_StatusLine_EndsFormat, name, DisplayCase.LowerFirst(CertificateText.EndsIn(days)));
        }
    }

    private KeysRow StoredRow(SecomIdentityReference reference, bool isDefault, DateTimeOffset now)
    {
        var (status, tone) = reference.RevokedAt is not null
            ? (Strings.Keys_Status_Revoked, KeysTone.Destructive)
            : ValidityStatus(reference.NotBefore, reference.NotAfter, now);

        // E2: the kind, then DEFAULT; the sub-line is the issuer and the end.
        var badges = new List<KeysBadge> { KindBadge(reference.Kind) };
        if (isDefault)
            badges.Add(new KeysBadge(Strings.Keys_Badge_Default, KeysTone.Inverted));
        var sub = string.Format(CultureInfo.CurrentCulture, Strings.Keys_Identity_IssuedByFormat,
            reference.Issuer ?? Strings.Keys_UnknownIssuer, CertificateText.Date(reference.NotAfter));

        // E3: the sources that use it, directly or via the default.
        var users = _identities.Library is { } library
            ? EncDotNet.S100.Collections.Library.SecomIdentityUsage.UsersOf(library.Collections, reference.Id, _identities.DefaultId)
            : [];
        var usedBy = users
            .Select(u => new KeysUsedBy(
                u.Definition.DisplayName is { } name ? KnownSourceText.Of(name) : u.Definition.ServiceUri.Host,
                u.ViaDefault ? Strings.Keys_UsedBy_ViaDefault : Strings.Keys_UsedBy_Chosen))
            .ToArray();
        var usedByLabel = usedBy.Length switch
        {
            0 => Strings.Keys_UsedBy_None,
            var n => Strings.Keys_UsedBy.Format(n),
        };

        // E4: Details · Make default (another, usable identity) · Replace… · Remove.
        var actions = new List<KeysRowAction> { new("Details", Strings.Keys_Action_Details, new RelayCommand(() => ShowDetails(reference))) };
        if (!isDefault && reference.RevokedAt is null && reference.NotAfter > now)
            actions.Add(new("MakeDefault", Strings.Keys_Action_MakeDefault, new RelayCommand(() => Use(reference.Id))));
        actions.Add(new("Replace", Strings.Keys_Action_Replace, new RelayCommand(() => _ = ImportAsync(reference.Id))));
        actions.Add(new("Remove", Strings.Keys_Action_Remove, new RelayCommand(() => ConfirmRemove(reference)), IsDestructive: true));

        return new KeysRow
        {
            Id = reference.Id,
            Title = reference.DisplayName,
            Badges = badges,
            Status = status,
            StatusTone = tone,
            StatusIsRevoked = reference.RevokedAt is not null,
            Mono = reference.Mrn ?? reference.Subject,
            Sub = sub,
            Reference = reference.Id,
            Actions = actions,
            UsedByLabel = usedByLabel,
            UsedBy = usedBy,
        };
    }

    private KeysRow TemporaryRow(SecomClientIdentity identity, bool fromCommandLine, DateTimeOffset now)
    {
        var revoked = fromCommandLine && _identities.CommandLineRevokedAt is not null;
        var (status, tone) = revoked ? (Strings.Keys_Status_Revoked, KeysTone.Destructive) : ValidityStatus(identity.NotBefore, identity.NotAfter, now);
        return new KeysRow
        {
            Id = "temporary",
            Title = fromCommandLine ? Strings.Keys_Identity_FromCommandLine : Strings.Keys_Identity_FromMcp,
            Badges = [new KeysBadge(Strings.Keys_Badge_ThisRun, KeysTone.Neutral)],
            Status = status,
            StatusTone = tone,
            StatusIsRevoked = revoked,
            Mono = identity.Mrn ?? identity.Subject,
            Sub = string.Format(CultureInfo.CurrentCulture, Strings.Keys_Identity_TemporarySubFormat, identity.Issuer, CertificateText.Date(identity.NotAfter)),
        };
    }

    private static (string? Status, KeysTone Tone) ValidityStatus(DateTimeOffset notBefore, DateTimeOffset notAfter, DateTimeOffset now)
    {
        if (notAfter <= now)
            return (Strings.Keys_Status_Ended, KeysTone.Destructive);
        if (notBefore > now)
            return (Strings.Keys_Status_NotYetValid, KeysTone.Warning);
        var days = CertificateText.DaysUntil(notAfter, now);
        return days <= EndingSoonDays ? (CertificateText.EndsIn(days), KeysTone.Warning) : (null, KeysTone.Neutral);
    }

    private static KeysBadge KindBadge(string kind) => kind switch
    {
        "Vessel" => new KeysBadge(Strings.Keys_Kind_Vessel, KeysTone.Accent),
        "Organisation" => new KeysBadge(Strings.Keys_Kind_Organisation, KeysTone.Neutral),
        "Test" => new KeysBadge(Strings.Keys_Kind_Test, KeysTone.Warning),
        "Service" => new KeysBadge(Strings.Keys_Kind_Service, KeysTone.Neutral),
        "Person" => new KeysBadge(Strings.Keys_Kind_Person, KeysTone.Neutral),
        _ => new KeysBadge(Strings.Keys_Kind_Device, KeysTone.Neutral),
    };

    private void BuildAuthorities(DateTimeOffset now)
    {
        AuthorityRows.Clear();
        TrustedAuthority? expired = null;
        foreach (var authority in _authorities.Authorities)
        {
            var root = authority.Root;
            var notAfter = new DateTimeOffset(root.NotAfter.ToUniversalTime(), TimeSpan.Zero);
            var notBefore = new DateTimeOffset(root.NotBefore.ToUniversalTime(), TimeSpan.Zero);
            var isExpired = notAfter <= now;
            if (isExpired && authority.Enabled)
                expired ??= authority;

            var badges = new List<KeysBadge>();
            if (authority.BuiltIn)
                badges.Add(new KeysBadge(Strings.Keys_Badge_BuiltIn, KeysTone.Neutral));
            badges.Add(new KeysBadge(Strings.Keys_Badge_Secom, KeysTone.Neutral));
            if (root.Subject.Contains("test", StringComparison.OrdinalIgnoreCase))
                badges.Add(new KeysBadge(Strings.Keys_Kind_Test, KeysTone.Warning));

            var origin = authority.BuiltIn ? Strings.Keys_Authority_BuiltInOrigin
                : string.Format(CultureInfo.CurrentCulture, Strings.Keys_Authority_AddedOriginFormat, CertificateText.Date(authority.AddedAt ?? now));
            var sub = string.Format(CultureInfo.CurrentCulture, Strings.Keys_Authority_SubFormat,
                CertificateText.Organisation(root), CertificateText.Date(notBefore), CertificateText.Date(notAfter), origin);

            var actions = new List<KeysRowAction> { new("View", Strings.Keys_Action_View, new RelayCommand(() => ShowDetails(authority))) };
            if (authority.BuiltIn)
            {
                actions.Add(authority.Enabled
                    ? new("TurnOff", Strings.Keys_Action_TurnOff, new RelayCommand(() => _authorities.SetEnabled(authority.Id, false)))
                    : new("TurnOn", Strings.Keys_Action_TurnOn, new RelayCommand(() => _authorities.SetEnabled(authority.Id, true))));
            }
            else
            {
                actions.Add(new("Remove", Strings.Keys_Action_Remove, new RelayCommand(() => ConfirmRemove(authority)), IsDestructive: true));
            }

            AuthorityRows.Add(new KeysRow
            {
                Id = authority.Id,
                Title = authority.Name,
                Badges = badges,
                Status = isExpired ? Strings.Keys_Status_Expired : authority.Enabled ? null : Strings.Keys_Status_Off,
                StatusTone = isExpired ? KeysTone.Destructive : KeysTone.Neutral,
                Mono = CertificateText.ShortFingerprint(root),
                Sub = sub,
                Actions = actions,
                IsDimmed = !authority.Enabled,
                IsAuthority = true,
            });
        }

        HasExpiredAuthorityBanner = expired is not null;
        ExpiredAuthorityBannerBody = expired is null ? "" : string.Format(CultureInfo.CurrentCulture, Strings.Keys_ExpiredAuthority_BodyFormat,
            expired.Name, CertificateText.Date(new DateTimeOffset(expired.Root.NotAfter.ToUniversalTime(), TimeSpan.Zero)));
        AuthoritiesHasError = expired is not null;
        AuthoritiesCount = AuthoritiesHasError ? "!" : AuthorityRows.Count.ToString(CultureInfo.InvariantCulture);
    }

    private void BuildSchemeAdministrators(DateTimeOffset now)
    {
        SchemeAdministratorRows.Clear();
        if (_schemeAdministrators is null)
            return;

        SchemeAdministrator? expired = null;
        foreach (var entry in _schemeAdministrators.Entries)
        {
            var root = entry.Root;
            var notAfter = new DateTimeOffset(root.NotAfter.ToUniversalTime(), TimeSpan.Zero);
            var notBefore = new DateTimeOffset(root.NotBefore.ToUniversalTime(), TimeSpan.Zero);
            var isExpired = notAfter <= now;
            var notYetValid = notBefore > now;
            if (isExpired && entry.Enabled)
                expired ??= entry;

            var badges = new List<KeysBadge>();
            badges.Add(entry.BuiltIn
                ? new KeysBadge(Strings.Keys_Badge_BuiltIn, KeysTone.Neutral)
                : new KeysBadge(Strings.Keys_Badge_Added, KeysTone.Neutral));
            if (entry.IsTest)
                badges.Add(new KeysBadge(Strings.Keys_Kind_Test, KeysTone.Warning));

            var issuer = root.Subject == root.Issuer
                ? Strings.Keys_SchemeAdmin_SelfSigned
                : string.Format(CultureInfo.CurrentCulture, Strings.Keys_SchemeAdmin_IssuedByFormat,
                    root.GetNameInfo(X509NameType.SimpleName, forIssuer: true));
            var origin = entry.BuiltIn ? Strings.Keys_Authority_BuiltInOrigin
                : string.Format(CultureInfo.CurrentCulture, Strings.Keys_Authority_AddedOriginFormat, CertificateText.Date(entry.AddedAt ?? now));
            var sub = string.Format(CultureInfo.CurrentCulture, Strings.Keys_SchemeAdmin_SubFormat,
                issuer, CertificateText.Date(notBefore), CertificateText.Date(notAfter), origin);

            var actions = new List<KeysRowAction> { new("View", Strings.Keys_Action_View, new RelayCommand(() => ShowDetails(entry))) };
            if (entry.BuiltIn)
            {
                actions.Add(entry.Enabled
                    ? new("TurnOff", Strings.Keys_Action_TurnOff, new RelayCommand(() => _schemeAdministrators.SetEnabled(entry.Id, false)))
                    : new("TurnOn", Strings.Keys_Action_TurnOn, new RelayCommand(() => _schemeAdministrators.SetEnabled(entry.Id, true))));
            }
            else
            {
                actions.Add(new("Remove", Strings.Keys_Action_Remove, new RelayCommand(() => ConfirmRemove(entry)), IsDestructive: true));
            }

            var (status, tone) = isExpired ? (Strings.Keys_Status_Expired, KeysTone.Destructive)
                : !entry.Enabled ? (Strings.Keys_Status_Off, KeysTone.Neutral)
                : notYetValid ? (Strings.Keys_Status_NotYetValid, KeysTone.Warning)
                : ((string?)null, KeysTone.Neutral);

            SchemeAdministratorRows.Add(new KeysRow
            {
                Id = entry.Id,
                Title = entry.Name,
                Badges = badges,
                Status = status,
                StatusTone = tone,
                Mono = ShortColonFingerprint(root),
                Sub = sub,
                WarningNote = entry.IsTest ? Strings.Keys_SchemeAdmin_TestLine : null,
                Actions = actions,
                IsDimmed = !entry.Enabled,
                IsSchemeAdministrator = true,
            });
        }

        HasExpiredSchemeAdministratorBanner = expired is not null;
        ExpiredSchemeAdministratorBannerBody = expired is null ? "" : string.Format(CultureInfo.CurrentCulture, Strings.Keys_SchemeAdmin_Expired_BodyFormat,
            expired.Name, CertificateText.Date(new DateTimeOffset(expired.Root.NotAfter.ToUniversalTime(), TimeSpan.Zero)));
        HasNoSchemeAdministratorBanner = expired is null && !_schemeAdministrators.AnyEnabled;
        NoSchemeAdministratorActionLabel = IhoRoot() is not null ? Strings.Keys_SchemeAdmin_NoneOnAction : Strings.Keys_AddSchemeAdmin;
        SchemeAdministratorsHasError = expired is not null;
        SchemeAdministratorsCount = SchemeAdministratorsHasError ? "!" : SchemeAdministratorRows.Count.ToString(CultureInfo.InvariantCulture);
    }

    private SchemeAdministrator? IhoRoot() => _schemeAdministrators?.Entries.FirstOrDefault(e => e.BuiltIn && !e.IsTest);

    private void OnNoSchemeAdministratorAction()
    {
        if (IhoRoot() is { } iho)
            _schemeAdministrators!.SetEnabled(iho.Id, true);
        else
            _ = AddSchemeAdministratorAsync();
    }

    /// <summary>"SHA-256 24:51:A0:B2 … A9:45": the first four and last two pairs of the colon fingerprint.</summary>
    internal static string ShortColonFingerprint(System.Security.Cryptography.X509Certificates.X509Certificate2 root)
    {
        var pairs = SchemeAdministratorRoots.Sha256Fingerprint(root).Split(':');
        return string.Format(CultureInfo.InvariantCulture, Strings.Keys_FingerprintShortFormat,
            string.Join(':', pairs[..4]), string.Join(':', pairs[^2..]));
    }

    private async Task AddSchemeAdministratorAsync()
    {
        if (_dialogs is null || _schemeAdministrators is null || await _dialogs.PickAuthorityFileAsync() is not { } path)
            return;
        var dialog = new AddSchemeAdministratorDialogViewModel(_schemeAdministrators, _authorities, path, _time);
        dialog.Closed += (_, _) => _dialogs.Close(dialog);
        _dialogs.Show(dialog, 480);
    }

    private void ConfirmRemove(SchemeAdministrator entry) =>
        _dialogs?.Confirm(
            string.Format(CultureInfo.CurrentCulture, Strings.Keys_RemoveSchemeAdmin_TitleFormat, entry.Name),
            Strings.Keys_RemoveSchemeAdmin_Body,
            Strings.Keys_RemoveSchemeAdmin_Confirm,
            () => _schemeAdministrators?.Remove(entry.Id));

    private void ShowDetails(SchemeAdministrator entry)
    {
        if (_dialogs is null)
            return;
        var fields = new List<KeysField>(AddSchemeAdministratorDialogViewModel.FieldsOf(entry.Root))
        {
            new(Strings.Keys_Field_Origin, entry.BuiltIn ? Strings.Keys_Authority_BuiltInOrigin
                : string.Format(CultureInfo.CurrentCulture, Strings.Keys_Authority_AddedOriginFormat, CertificateText.Date(entry.AddedAt ?? _time.GetUtcNow()))),
        };
        ShowDetails(entry.Name, fields);
    }

    private void Use(string? id)
    {
        try
        {
            _identities.MakeDefault(id);
        }
        catch (InvalidOperationException)
        {
            // The row's state was stale (revoked or removed meanwhile); the refresh shows why.
            Refresh();
        }
    }

    private async Task ImportAsync(string? replacing)
    {
        if (_dialogs is null)
            return;
        var dialog = new ImportIdentityDialogViewModel(_identities, _dialogs.PickIdentityFileAsync, replacing, _time);
        dialog.Closed += (_, _) => _dialogs.Close(dialog);
        if (!await dialog.PickFileAsync())
            return;
        _dialogs.Show(dialog, 440);
    }

    private async Task AddAuthorityAsync()
    {
        if (_dialogs is null || await _dialogs.PickAuthorityFileAsync() is not { } path)
            return;
        var dialog = new AddAuthorityDialogViewModel(_authorities, path, _time);
        dialog.Closed += (_, _) => _dialogs.Close(dialog);
        _dialogs.Show(dialog, 480);
    }

    /// <summary>F: what removing it does to each source, and a new default when it is the default.</summary>
    private void ConfirmRemove(SecomIdentityReference reference)
    {
        if (_dialogs is null)
            return;
        var dialog = new RemoveIdentityDialogViewModel(_identities, reference, _time);
        dialog.Closed += (_, _) => _dialogs.Close(dialog);
        _dialogs.Show(dialog, 440);
    }

    private void ConfirmRemove(TrustedAuthority authority) =>
        _dialogs?.Confirm(
            string.Format(CultureInfo.CurrentCulture, Strings.Keys_RemoveAuthority_TitleFormat, authority.Name),
            Strings.Keys_RemoveAuthority_Body,
            Strings.Keys_RemoveAuthority_Confirm,
            () => _authorities.Remove(authority.Id));

    private void ShowDetails(SecomIdentityReference reference)
    {
        if (_dialogs is null)
            return;
        var fields = new List<KeysField>
        {
            new(Strings.Keys_Field_Name, reference.DisplayName),
            new(Strings.Keys_Field_Mrn, reference.Mrn ?? "—", IsMono: true),
            new(Strings.Keys_Field_Subject, reference.Subject ?? "—"),
            new(Strings.Keys_Field_IssuedBy, reference.Issuer ?? Strings.Keys_UnknownIssuer),
            new(Strings.Keys_Field_Valid, string.Format(CultureInfo.CurrentCulture, Strings.Keys_ValidRangeFormat,
                CertificateText.Date(reference.NotBefore), CertificateText.Date(reference.NotAfter))),
            new(Strings.Keys_Field_Thumbprint, reference.Thumbprint, IsMono: true),
            new(Strings.Keys_Field_Reference, reference.Id, IsMono: true),
            new(Strings.Keys_Field_KeyStore, _identities.Keys.DisplayName),
        };
        if (reference.RevokedAt is { } revokedAt)
            fields.Add(new(Strings.Keys_Field_Revoked, CertificateText.Date(revokedAt), Tone: KeysTone.Destructive));
        ShowDetails(reference.DisplayName, fields);
    }

    private void ShowDetails(TrustedAuthority authority)
    {
        var root = authority.Root;
        ShowDetails(authority.Name,
        [
            new(Strings.Keys_Field_Subject, root.Subject),
            new(Strings.Keys_Field_Organisation, CertificateText.Organisation(root)),
            new(Strings.Keys_Field_Valid, string.Format(CultureInfo.CurrentCulture, Strings.Keys_ValidRangeFormat,
                CertificateText.Date(new DateTimeOffset(root.NotBefore.ToUniversalTime(), TimeSpan.Zero)),
                CertificateText.Date(new DateTimeOffset(root.NotAfter.ToUniversalTime(), TimeSpan.Zero)))),
            new(Strings.Keys_Field_Sha256, CertificateText.Fingerprint(root), IsMono: true),
            new(Strings.Keys_Field_Key, CertificateText.KeyDescription(root)),
            new(Strings.Keys_Field_Origin, authority.BuiltIn ? Strings.Keys_Authority_BuiltInOrigin
                : string.Format(CultureInfo.CurrentCulture, Strings.Keys_Authority_AddedOriginFormat, CertificateText.Date(authority.AddedAt ?? _time.GetUtcNow()))),
        ]);
    }

    private void ShowDetails(string title, IReadOnlyList<KeysField> fields)
    {
        var dialog = new CertificateDetailsDialogViewModel(title, fields);
        dialog.Closed += (_, _) => _dialogs!.Close(dialog);
        _dialogs!.Show(dialog, 560);
    }
}
