using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.ProtectedData;

namespace EncDotNet.S100.Viewer.ViewModels.Keys;

/// <summary>
/// Settings → Keys &amp; certificates → Protected data (#518): the systems that
/// data-protected datasets are opened as, and the installed permits
/// (S-100 Part 15 §15-7.3 and §15-7.4). A hardware ID is never shown.
/// </summary>
internal sealed class ProtectedDataTabViewModel : ViewModelBase, IDisposable
{
    private readonly ProtectedDataKeyring _keyring;
    private readonly InstalledPermitStore _permits;
    private readonly SchemeAdministratorStore _schemeAdministrators;
    private readonly IKeysDialogs? _dialogs;
    private readonly TimeProvider _time;
    private readonly IUrlOpener _urls;
    private readonly Action<Action> _post;
    private readonly Action _openSchemeAdministrators;
    private int _refresh;

    public ProtectedDataTabViewModel(
        ProtectedDataKeyring keyring,
        InstalledPermitStore permits,
        SchemeAdministratorStore schemeAdministrators,
        IKeysDialogs? dialogs,
        TimeProvider time,
        Action<Action> post,
        Action openSchemeAdministrators,
        IUrlOpener urls)
    {
        ArgumentNullException.ThrowIfNull(keyring);
        ArgumentNullException.ThrowIfNull(permits);
        ArgumentNullException.ThrowIfNull(schemeAdministrators);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(post);
        ArgumentNullException.ThrowIfNull(openSchemeAdministrators);
        ArgumentNullException.ThrowIfNull(urls);
        _keyring = keyring;
        _permits = permits;
        _schemeAdministrators = schemeAdministrators;
        _dialogs = dialogs;
        _time = time;
        _post = post;
        _openSchemeAdministrators = openSchemeAdministrators;
        _urls = urls;
        AddSystemCommand = new RelayCommand(AddSystem, () => CanAddSystem);
        AddPermitCommand = new AsyncRelayCommand(PickPermitAsync);
        _keyring.Changed += OnStoreChanged;
        _permits.Changed += OnStoreChanged;
        _schemeAdministrators.Changed += OnStoreChanged;
        Refresh();
    }

    public ObservableCollection<KeysRow> SystemRows { get; } = [];
    public ObservableCollection<KeysRow> PermitRows { get; } = [];

    /// <summary>No system and no permit: one explanation replaces both lists.</summary>
    public bool IsEmpty => SystemRows.Count == 0 && _permits.References.Count == 0;

    public bool HasContent => !IsEmpty;
    public bool HasSystemRows => SystemRows.Count > 0;
    public bool HasPermitRows => PermitRows.Count > 0;
    public bool HasNoSystems => !HasSystemRows;
    public bool HasNoPermits => _permits.References.Count == 0;

    /// <summary>This computer has no secret store, so a system can only come from the environment.</summary>
    public bool HasNoStoreBanner => !_keyring.CanStore;

    public bool CanAddSystem => _keyring.CanStore;

    /// <summary>The number of rows, or "!" when a permit can't be used.</summary>
    public string Count { get; private set; } = "0";

    public bool HasError { get; private set; }

    public ICommand AddSystemCommand { get; }
    public IAsyncRelayCommand AddPermitCommand { get; }

    /// <summary>The latest <see cref="Refresh"/>, which ends once the permits are read.</summary>
    public Task Refreshed { get; private set; } = Task.CompletedTask;

    /// <summary>Recomputes the rows; permits are read and checked again in the background.</summary>
    public void Refresh() => Refreshed = RefreshAsync();

    /// <summary>Opens Add permit on a file that was dropped on the map.</summary>
    /// <param name="path">A <c>PERMIT.XML</c> or <c>PERMIT.SIGN</c>.</param>
    public async Task AddPermitAsync(string path)
    {
        if (_dialogs is null)
            return;
        var dialog = new AddPermitDialogViewModel(_keyring, _permits, _schemeAdministrators, _dialogs.PickPermitFileAsync, _time, _urls);
        dialog.Closed += (_, _) => _dialogs.Close(dialog);
        dialog.SchemeAdministratorsRequested += (_, _) =>
        {
            _dialogs.Close(dialog);
            _openSchemeAdministrators();
        };
        await dialog.LoadAsync(path);
        _dialogs.Show(dialog, 480);
    }

    public void Dispose()
    {
        _keyring.Changed -= OnStoreChanged;
        _permits.Changed -= OnStoreChanged;
        _schemeAdministrators.Changed -= OnStoreChanged;
    }

    private void OnStoreChanged(object? sender, EventArgs e) => _post(Refresh);

    private DateOnly Today => DateOnly.FromDateTime(_time.GetLocalNow().DateTime);

    private async Task RefreshAsync()
    {
        var refresh = ++_refresh;
        BuildSystems();
        Notify();

        var installed = await _permits.LoadAsync(CancellationToken.None);
        // A newer refresh has started meanwhile and will show the newer list.
        if (refresh != _refresh)
            return;
        BuildPermits(installed);
        Notify();
    }

    private void Notify()
    {
        Count = HasError ? "!" : (SystemRows.Count + _permits.References.Count).ToString(CultureInfo.InvariantCulture);
        OnPropertyChanged(string.Empty);
    }

    private void BuildSystems()
    {
        SystemRows.Clear();
        foreach (var system in _keyring.Systems)
        {
            var actions = new List<KeysRowAction>();
            if (system.UserPermit is { } userPermit)
                actions.Add(new("CopyUserPermit", Strings.Keys_System_CopyUserPermit, new RelayCommand(() => _dialogs?.Copy(userPermit))));
            actions.Add(new("Rename", Strings.Keys_System_Rename, new RelayCommand(() => Rename(system))));
            actions.Add(new("Remove", Strings.Keys_Action_Remove, new RelayCommand(() => ConfirmRemove(system)), IsDestructive: true));
            SystemRows.Add(new KeysRow
            {
                Id = system.Id,
                Title = system.Name,
                IsSystem = true,
                Mono = system.UserPermit is { Length: UserPermit.Length } permit
                    ? string.Format(CultureInfo.CurrentCulture, Strings.Keys_System_UserPermitShortFormat, permit[..8], permit[^6..])
                    : null,
                Sub = string.Format(CultureInfo.CurrentCulture, Strings.Keys_System_SubFormat, _keyring.StoreName, CertificateText.Date(system.AddedAt)),
                Actions = actions,
            });
        }

        if (_keyring.EnvironmentSystem is { } isValid)
        {
            SystemRows.Add(new KeysRow
            {
                Id = "environment",
                Title = ProtectedDataKeyring.HardwareIdVariable,
                IsSystem = true,
                Badges = [new KeysBadge(Strings.Keys_Badge_ThisRun, KeysTone.Neutral)],
                Status = isValid ? null : Strings.Keys_System_NotValid,
                StatusTone = isValid ? KeysTone.Neutral : KeysTone.Destructive,
                Sub = isValid ? Strings.Keys_System_FromEnvironment : Strings.Keys_System_EnvironmentNotValid,
            });
        }
    }

    private void BuildPermits(IReadOnlyList<InstalledPermit> installed)
    {
        PermitRows.Clear();
        var rows = installed
            .Select(p => (Permit: p, Summary: p.File is { } file
                ? PermitSummary.Of(file, _keyring.Systems, _keyring.EnvironmentSystem == true, Today)
                : null))
            .OrderByDescending(p => p.Summary?.Issued ?? DateOnly.MinValue)
            .ThenByDescending(p => p.Permit.Reference.AddedAt);
        foreach (var (permit, summary) in rows)
            PermitRows.Add(RowOf(permit, summary));
        HasError = installed.Any(p => p.Failure is not null);
    }

    private KeysRow RowOf(InstalledPermit permit, PermitSummary? summary)
    {
        var reference = permit.Reference;
        var remove = new KeysRowAction("Remove", Strings.Keys_Action_Remove, new RelayCommand(() => ConfirmRemove(reference)), IsDestructive: true);
        var added = string.Format(CultureInfo.CurrentCulture, Strings.Keys_Permit_AddedFormat, CertificateText.Date(reference.AddedAt));
        if (summary is null || permit.File is not { } file)
        {
            var untrusted = permit.Failure == ProtectionFailure.PermitUntrusted;
            return new KeysRow
            {
                Id = reference.Id,
                Title = reference.Name,
                IsPermit = true,
                Status = untrusted ? Strings.Keys_Permit_NotTrusted : Strings.Keys_Permit_Damaged,
                StatusTone = KeysTone.Destructive,
                Sub = added,
                WarningNote = untrusted ? Strings.Keys_Permit_NotTrustedLine : Strings.Keys_Permit_DamagedLine,
                Actions = untrusted
                    ? [new("SchemeAdmins", Strings.Keys_Permit_SchemeAdmins, new RelayCommand(_openSchemeAdministrators)), remove]
                    : [remove],
            };
        }

        var parts = new List<string> { string.Join(", ", summary.ProductLines) };
        if (summary.Issued is { } issued)
            parts.Add(string.Format(CultureInfo.CurrentCulture, Strings.Keys_Permit_IssuedFormat, PermitText.Date(issued)));
        if (summary.System is { } system)
            parts.Add(string.Format(CultureInfo.CurrentCulture, Strings.Keys_Permit_ForFormat, system.Name));
        parts.Add(added);

        var (status, tone, note) = StatusOf(summary);
        return new KeysRow
        {
            Id = reference.Id,
            Title = reference.Name,
            IsPermit = true,
            Badges = permit.TrustedRoot is { } root && _schemeAdministrators.Find(root)?.IsTest == true
                ? [new KeysBadge(Strings.Keys_Kind_Test, KeysTone.Warning)]
                : [],
            Status = status,
            StatusTone = tone,
            Sub = string.Join(" · ", parts.Where(p => p.Length > 0)),
            WarningNote = note,
            Actions = [new("View", Strings.Keys_Action_View, new RelayCommand(() => ShowDetails(reference, file, permit, summary))), remove],
        };
    }

    private (string? Status, KeysTone Tone, string? Note) StatusOf(PermitSummary summary)
    {
        if (summary.Addressee == PermitAddressee.Other)
            return (Strings.Keys_Permit_OtherSystem, KeysTone.Warning, Strings.Keys_Permit_OtherSystemLine);
        if (summary.NextExpiry is { } next)
        {
            var days = next.DayNumber - Today.DayNumber;
            return days <= StoredPermit.ExpiryWarningDays ? (PermitText.ExpiresIn(days), KeysTone.Warning, null) : (null, KeysTone.Neutral, null);
        }

        return summary.LastExpiry is { } last
            ? (Strings.Keys_Status_Expired, KeysTone.Neutral,
                string.Format(CultureInfo.CurrentCulture, Strings.Keys_Permit_ExpiredLine, PermitText.Date(last)))
            : (null, KeysTone.Neutral, null);
    }

    private void AddSystem()
    {
        if (_dialogs is null || !CanAddSystem)
            return;
        var dialog = new AddSystemDialogViewModel(_keyring, _time);
        dialog.Closed += (_, _) => _dialogs.Close(dialog);
        _dialogs.Show(dialog, 480);
    }

    private async Task PickPermitAsync()
    {
        if (_dialogs is not null && await _dialogs.PickPermitFileAsync() is { } path)
            await AddPermitAsync(path);
    }

    private void Rename(ProtectedSystemReference system)
    {
        if (_dialogs is null)
            return;
        var dialog = new RenameSystemDialogViewModel(_keyring, system);
        dialog.Closed += (_, _) => _dialogs.Close(dialog);
        _dialogs.Show(dialog, 440);
    }

    private void ConfirmRemove(ProtectedSystemReference system) =>
        _dialogs?.Confirm(
            string.Format(CultureInfo.CurrentCulture, Strings.Keys_RemoveSystem_TitleFormat, system.Name),
            Strings.Keys_RemoveSystem_Body,
            Strings.Keys_Action_Remove,
            () => _keyring.Remove(system.Id));

    private void ConfirmRemove(InstalledPermitReference permit) =>
        _dialogs?.Confirm(
            string.Format(CultureInfo.CurrentCulture, Strings.Keys_RemovePermit_TitleFormat, permit.Name),
            Strings.Keys_RemovePermit_Body,
            Strings.Keys_Action_Remove,
            () => _permits.Remove(permit.Id));

    private void ShowDetails(InstalledPermitReference reference, PermitFile file, InstalledPermit permit, PermitSummary summary)
    {
        if (_dialogs is null)
            return;
        var dialog = new PermitDetailsDialogViewModel(
            reference.Name,
            PermitText.FieldsOf(summary, permit.TrustedRoot is { } root ? _schemeAdministrators.Find(root)?.Name : null, Today),
            file,
            Today);
        dialog.Closed += (_, _) => _dialogs.Close(dialog);
        _dialogs.Show(dialog, 560);
    }
}
