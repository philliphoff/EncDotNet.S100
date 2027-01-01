using Avalonia.Controls;
using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.Secrets;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels.Keys;
using EncDotNet.S100.Viewer.Views;
using EncDotNet.S100.Viewer.Views.Settings;

namespace EncDotNet.S100.Viewer.Tests.Keys;

/// <summary>Settings → Keys &amp; certificates → Protected data (#518): systems, permits and their dialogs.</summary>
public sealed class ProtectedDataTabTests : IDisposable
{
    private readonly ProtectedDataTestSupport _data = new();

    public void Dispose() => _data.Dispose();

    private static KeysRowAction Action(KeysRow row, string id) => row.Actions.Single(a => a.Id == id);

    private static async Task<ProtectedDataTabViewModel> TabOf(ProtectedDataTestSupport data)
    {
        var tab = data.Tab();
        await tab.Refreshed;
        return tab;
    }

    // ── Systems ─────────────────────────────────────────────────────

    [Fact]
    public async Task Nothing_set_up_is_the_empty_state()
    {
        using var tab = await TabOf(_data);

        Assert.True(tab.IsEmpty);
        Assert.Equal("0", tab.Count);
        Assert.True(tab.CanAddSystem);
        Assert.False(tab.HasNoStoreBanner);
    }

    [Fact]
    public async Task A_system_is_added_from_its_hardware_id_and_never_shown()
    {
        using var tab = await TabOf(_data);
        tab.AddSystemCommand.Execute(null);
        var dialog = Assert.IsType<AddSystemDialogViewModel>(Assert.Single(_data.Keys.Dialogs.Shown));
        dialog.Name = "Bridge";
        dialog.HardwareIdText = "00112233 44556677 8899aabb ccddeeff";
        dialog.UserPermitText = ProtectedDataTestSupport.SystemUserPermit.ToString();
        Assert.Null(dialog.Error);

        await dialog.AddCommand.ExecuteAsync(null);

        await tab.Refreshed;
        Assert.Empty(_data.Keys.Dialogs.Shown);
        Assert.Equal("", dialog.HardwareIdText);
        Assert.Same(_data.Keyring.Systems[0], await _data.Keyring.FindAsync(ProtectedDataTestSupport.SystemId));
        var row = Assert.Single(tab.SystemRows);
        Assert.Equal("Bridge", row.Title);
        Assert.StartsWith("User permit ", row.Mono, StringComparison.Ordinal);
        Assert.Equal(["CopyUserPermit", "Rename", "Remove"], row.Actions.Select(a => a.Id));
        Assert.DoesNotContain(ProtectedDataTestSupport.HardwareIdText, $"{row.Mono}{row.Sub}", StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            ProtectedDataTestSupport.HardwareIdText, File.ReadAllText(_data.Keys.Settings.SettingsFilePath!), StringComparison.OrdinalIgnoreCase);

        Action(row, "CopyUserPermit").Command.Execute(null);
        Assert.Equal(ProtectedDataTestSupport.SystemUserPermit.ToString(), _data.Keys.Dialogs.Copied);
    }

    [Fact]
    public async Task A_system_is_added_from_its_user_permit_and_the_manufacturer_key_which_is_not_kept()
    {
        var dialog = new AddSystemDialogViewModel(_data.Keyring, _data.Keys.Time) { UsesUserPermit = true, Name = "Bridge" };
        dialog.UserPermitText = ProtectedDataTestSupport.SystemUserPermit.ToString();
        Assert.False(dialog.CanAdd);
        dialog.ManufacturerKeyText = ProtectedDataTestSupport.ManufacturerKeyText;

        await dialog.AddCommand.ExecuteAsync(null);

        Assert.NotNull(await _data.Keyring.FindAsync(ProtectedDataTestSupport.SystemId));
        Assert.Equal("", dialog.ManufacturerKeyText);
        Assert.DoesNotContain(
            ProtectedDataTestSupport.ManufacturerKeyText, File.ReadAllText(_data.Keys.Settings.SettingsFilePath!), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void What_was_typed_wrong_is_said_and_stops_the_add()
    {
        var dialog = new AddSystemDialogViewModel(_data.Keyring, _data.Keys.Time) { Name = "Bridge", HardwareIdText = "1234" };
        Assert.Equal(Strings.Keys_AddSystem_BadHardwareId, dialog.Error);
        Assert.False(dialog.CanAdd);

        dialog.HardwareIdText = ProtectedDataTestSupport.HardwareIdText;
        Assert.True(dialog.CanAdd);
        dialog.UserPermitText = "not a user permit";
        Assert.Equal(Strings.Keys_AddSystem_BadUserPermit, dialog.Error);
        Assert.False(dialog.CanAdd);

        dialog.UsesUserPermit = true;
        dialog.UserPermitText = ProtectedDataTestSupport.SystemUserPermit.ToString();
        dialog.ManufacturerKeyText = "12";
        Assert.Equal(Strings.Keys_AddSystem_BadManufacturerKey, dialog.Error);
        Assert.False(dialog.CanAdd);
    }

    [Fact]
    public async Task The_same_system_is_not_added_twice()
    {
        _data.AddSystem("Bridge");
        var dialog = new AddSystemDialogViewModel(_data.Keyring, _data.Keys.Time) { Name = "Again", HardwareIdText = ProtectedDataTestSupport.HardwareIdText };

        await dialog.AddCommand.ExecuteAsync(null);

        Assert.Contains("Bridge", dialog.Error, StringComparison.Ordinal);
        Assert.Single(_data.Keyring.Systems);
    }

    [Fact]
    public async Task A_system_is_renamed_and_removed_after_asking()
    {
        _data.AddSystem();
        using var tab = await TabOf(_data);

        Action(tab.SystemRows[0], "Rename").Command.Execute(null);
        var dialog = Assert.IsType<RenameSystemDialogViewModel>(Assert.Single(_data.Keys.Dialogs.Shown));
        dialog.Name = " ";
        Assert.False(dialog.CanSave);
        dialog.Name = "Spare PC";
        dialog.SaveCommand.Execute(null);
        await tab.Refreshed;
        Assert.Equal("Spare PC", Assert.Single(tab.SystemRows).Title);

        Action(tab.SystemRows[0], "Remove").Command.Execute(null);
        var confirm = Assert.Single(_data.Keys.Dialogs.Confirms);
        Assert.Equal("Remove Spare PC?", confirm.Title);
        Assert.Single(_data.Keyring.Systems);
        confirm.Confirmed();
        await tab.Refreshed;
        Assert.True(tab.IsEmpty);
        Assert.Null(await _data.Keyring.FindAsync(ProtectedDataTestSupport.SystemId));
    }

    [Theory]
    [InlineData(ProtectedDataTestSupport.HardwareIdText, null)]
    [InlineData("nonsense", "Not valid")]
    public async Task The_environment_system_is_listed_read_only(string value, string? status)
    {
        _data.EnvironmentValue = value;
        using var tab = await TabOf(_data);

        var row = Assert.Single(tab.SystemRows);
        Assert.Equal("S100_HARDWARE_ID", row.Title);
        Assert.Equal(["THIS RUN ONLY"], row.Badges.Select(b => b.Text));
        Assert.Equal(status, row.Status);
        Assert.Empty(row.Actions);
        Assert.DoesNotContain(value, $"{row.Mono}{row.Sub}{row.WarningNote}", StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Without_a_secret_store_a_system_cannot_be_added()
    {
        using var data = new ProtectedDataTestSupport(new InMemorySecretStore { IsAvailable = false });
        using var tab = await TabOf(data);

        Assert.True(tab.HasNoStoreBanner);
        Assert.False(tab.AddSystemCommand.CanExecute(null));
    }

    // ── Permits ─────────────────────────────────────────────────────

    [Theory]
    [InlineData("PERMIT.XML")]
    [InlineData("PERMIT.SIGN")]
    public async Task A_permit_is_described_before_it_is_added_whichever_file_is_picked(string picked)
    {
        _data.AddSystem();
        using var tab = await TabOf(_data);
        var path = await _data.PermitAsync();
        _data.Keys.Dialogs.PermitFiles.Enqueue(Path.Combine(Path.GetDirectoryName(path)!, picked));

        await tab.AddPermitCommand.ExecuteAsync(null);

        var dialog = Assert.IsType<AddPermitDialogViewModel>(Assert.Single(_data.Keys.Dialogs.Shown));
        Assert.Equal("PERMIT.XML, PERMIT.SIGN", dialog.FileNames);
        Assert.Equal(
            ["Test Data Server", "Test SA", "2026-10-07", "Bridge", "S-101: 1 dataset", "2027-08-03"], dialog.Fields.Select(f => f.Value));
        Assert.Null(dialog.Error);
        Assert.Null(dialog.Warning);
        Assert.Empty(_data.Permits.References);

        dialog.AddCommand.Execute(null);

        await tab.Refreshed;
        var row = Assert.Single(tab.PermitRows);
        Assert.Equal("Test Data Server", row.Title);
        Assert.Null(row.Status);
        Assert.Equal("2", tab.Count);
        var folder = Assert.Single(Directory.GetDirectories(_data.PermitsFolder));
        Assert.Equal(await File.ReadAllBytesAsync(path, Ct), await File.ReadAllBytesAsync(Path.Combine(folder, "PERMIT.XML"), Ct));
    }

    [Fact]
    public async Task A_renamed_download_still_authenticates_and_its_signature_can_be_chosen()
    {
        var path = await _data.PermitAsync();
        var folder = Path.GetDirectoryName(path)!;
        var renamed = Path.Combine(folder, "PERMIT (1).XML");
        var signature = Path.Combine(folder, "PERMIT (1).SIGN");
        File.Move(path, renamed);
        File.Move(Path.Combine(folder, "PERMIT.SIGN"), signature);
        var dialog = _data.PermitDialog();

        await dialog.LoadAsync(renamed);
        Assert.Equal(Strings.Keys_AddPermit_NoSignature, dialog.Error);
        Assert.True(dialog.NeedsSignature);
        Assert.False(dialog.CanAdd);

        _data.Keys.Dialogs.PermitFiles.Enqueue(signature);
        await dialog.ChooseSignatureCommand.ExecuteAsync(null);
        Assert.Null(dialog.Error);
        Assert.True(dialog.CanAdd);
    }

    [Fact]
    public async Task An_altered_permit_cannot_be_added()
    {
        var path = await _data.PermitAsync();
        await File.AppendAllTextAsync(path, "<!-- -->", Ct);
        var dialog = _data.PermitDialog();

        await dialog.LoadAsync(path);

        Assert.Equal(Strings.Keys_AddPermit_Altered, dialog.Error);
        Assert.Equal("SND2103", dialog.ErrorHelp?.CodeText);
        Assert.False(dialog.CanAdd);
        Assert.Empty(dialog.Fields);
    }

    [Fact]
    public async Task A_permit_whose_certificate_has_already_expired_cannot_be_added()
    {
        var path = await _data.PermitAsync(certificateDays: 10);
        _data.Keys.Time.Advance(TimeSpan.FromDays(11));
        var dialog = _data.PermitDialog();

        await dialog.LoadAsync(path);

        Assert.Equal(Strings.Keys_AddPermit_CertificateExpired, dialog.Error);
        Assert.Equal("SND2104", dialog.ErrorHelp?.CodeText);
        Assert.False(dialog.CanAdd);
    }

    [AvaloniaFact]
    public async Task An_untrusted_permit_cannot_be_added_and_leads_to_the_scheme_administrators()
    {
        using var data = new ProtectedDataTestSupport(trusted: false);
        using var tab = await TabOf(data);
        await tab.AddPermitAsync(await data.PermitAsync());

        var dialog = Assert.IsType<AddPermitDialogViewModel>(Assert.Single(data.Keys.Dialogs.Shown));
        Assert.Contains("Test Data Server", dialog.Error, StringComparison.Ordinal);
        Assert.False(dialog.CanAdd);
        Assert.True(dialog.OffersSchemeAdministrators);
        using (var view = ViewHost.Show(new AddPermitDialogView { DataContext = dialog }))
            view.Click(view.Find<Button>("ErrorHelp.Link"));
        Assert.Equal(["https://soundcharts.app/docs/error-codes.html#snd2104"], data.Urls.Opened);

        dialog.SchemeAdministratorsCommand.Execute(null);

        Assert.Empty(data.Keys.Dialogs.Shown);
        Assert.Equal(1, data.SchemeAdministratorsOpened);
    }

    [Fact]
    public async Task A_permit_for_another_system_can_be_added_with_a_warning()
    {
        _data.AddSystem();
        var path = await _data.PermitAsync(hardwareId: ProtectedDataTestSupport.OtherHardwareIdText);
        var dialog = _data.PermitDialog();
        await dialog.LoadAsync(path);
        Assert.Equal(Strings.Keys_AddPermit_OtherSystem, dialog.Warning);
        Assert.True(dialog.CanAdd);
        dialog.AddCommand.Execute(null);

        using var tab = await TabOf(_data);
        Assert.Equal(Strings.Keys_Permit_OtherSystem, Assert.Single(tab.PermitRows).Status);
        Assert.False(tab.HasError);
    }

    [Fact]
    public async Task The_same_permit_is_not_added_twice()
    {
        var path = await _data.PermitAsync();
        await _data.InstallAsync(path);
        var dialog = _data.PermitDialog();

        await dialog.LoadAsync(path);

        Assert.Equal(Strings.Keys_AddPermit_Duplicate, dialog.Error);
        Assert.False(dialog.CanAdd);
    }

    [Theory]
    [InlineData(300, null, false)]
    [InlineData(12, "Expires in 12 days", false)]
    [InlineData(1, "Expires in 1 day", false)]
    [InlineData(0, "Expires today", false)]
    [InlineData(-1, "Expired", true)]
    public async Task A_row_says_when_its_permit_runs_out(int days, string? status, bool hasNote)
    {
        _data.AddSystem();
        await _data.InstallAsync(await _data.PermitAsync(expiresInDays: days));

        using var tab = await TabOf(_data);

        var row = Assert.Single(tab.PermitRows);
        Assert.Equal(status, row.Status);
        Assert.Equal(hasNote, row.HasWarningNote);
        Assert.Equal("2", tab.Count);
    }

    [Fact]
    public async Task Permits_are_listed_newest_first()
    {
        await _data.InstallAsync(await _data.PermitAsync(server: "New", issuedDaysAgo: 0));
        await _data.InstallAsync(await _data.PermitAsync(server: "Old", issuedDaysAgo: 100));

        using var tab = await TabOf(_data);

        Assert.Equal(["New", "Old"], tab.PermitRows.Select(r => r.Title));
    }

    [Fact]
    public async Task An_installed_permit_outlives_its_issuers_certificate()
    {
        _data.AddSystem();
        await _data.InstallAsync(await _data.PermitAsync(certificateDays: 10));
        _data.Keys.Time.Advance(TimeSpan.FromDays(100));

        Assert.Null(Assert.Single(await _data.Permits.LoadAsync(Ct)).Failure);
    }

    [Fact]
    public async Task An_altered_copy_is_damaged_and_a_distrusted_one_is_not_trusted()
    {
        _data.AddSystem();
        var permit = await _data.InstallAsync(await _data.PermitAsync());
        using var tab = await TabOf(_data);

        _data.SchemeAdministrators.Remove(_data.SchemeAdministrators.Entries.Single(a => !a.BuiltIn).Id);
        await tab.Refreshed;
        var row = Assert.Single(tab.PermitRows);
        Assert.Equal(Strings.Keys_Permit_NotTrusted, row.Status);
        Assert.Equal(["SchemeAdmins", "Remove"], row.Actions.Select(a => a.Id));
        Assert.Equal("!", tab.Count);

        _data.SchemeAdministrators.Add([_data.Root], "Test SA", _data.Keys.Time.GetUtcNow());
        await tab.Refreshed;
        Assert.False(tab.HasError);

        await File.AppendAllTextAsync(Path.Combine(_data.PermitsFolder, permit.Id, "PERMIT.XML"), " ", Ct);
        tab.Refresh();
        await tab.Refreshed;
        Assert.Equal(Strings.Keys_Permit_Damaged, Assert.Single(tab.PermitRows).Status);
    }

    [Fact]
    public async Task Removing_a_permit_asks_first_and_deletes_its_files()
    {
        await _data.InstallAsync(await _data.PermitAsync());
        using var tab = await TabOf(_data);

        Action(tab.PermitRows[0], "Remove").Command.Execute(null);
        Assert.Single(_data.Permits.References);
        Assert.Single(_data.Keys.Dialogs.Confirms).Confirmed();
        await tab.Refreshed;

        Assert.True(tab.IsEmpty);
        Assert.Empty(Directory.EnumerateFileSystemEntries(_data.PermitsFolder));
    }

    [Fact]
    public async Task A_permit_id_from_settings_never_names_a_folder_elsewhere()
    {
        var outside = Directory.CreateDirectory(Path.Combine(_data.Keys.Folder, "outside")).FullName;
        _data.Keys.Settings.InstalledPermits.Add(new InstalledPermitReference { Id = Path.Combine("..", "outside"), Name = "Bad" });

        Assert.Equal(ProtectionFailure.PermitInvalid, Assert.Single(await _data.Permits.LoadAsync(Ct)).Failure);
        _data.Permits.RemoveAll();

        Assert.True(Directory.Exists(outside));
    }

    [Fact]
    public async Task The_details_list_can_be_filtered()
    {
        await _data.InstallAsync(await _data.PermitAsync());
        using var tab = await TabOf(_data);
        Action(tab.PermitRows[0], "View").Command.Execute(null);
        var dialog = Assert.IsType<PermitDetailsDialogViewModel>(Assert.Single(_data.Keys.Dialogs.Shown));

        Assert.Equal("101ZZ00TEST1.000, S-101, Edition 1, 2027-08-03", Assert.Single(dialog.Datasets).AccessibleName);
        dialog.Filter = "other";
        Assert.Empty(dialog.Datasets);
        dialog.Filter = "s-101";
        Assert.Single(dialog.Datasets);
    }

    // ── Views ───────────────────────────────────────────────────────

    [AvaloniaFact]
    public async Task The_tab_goes_from_the_empty_state_to_rows()
    {
        using var page = _data.Page();
        using var host = ViewHost.Show(new KeysAndCertificatesSettingsPage { DataContext = page });
        host.Click(host.Find<TabItem>("Keys.Tab.ProtectedData"));
        Assert.True(host.IsShown("Keys.ProtectedData.EmptyAddPermit"));
        Assert.False(host.IsShown("Keys.ProtectedData.AddSystem"));
        host.Click(host.Find<Button>("Keys.ProtectedData.EmptyAddSystem"));
        Assert.IsType<AddSystemDialogViewModel>(Assert.Single(_data.Keys.Dialogs.Shown));

        _data.AddSystem();
        await page.ProtectedData!.Refreshed;
        host.Settle();

        Assert.False(host.IsShown("Keys.ProtectedData.EmptyAddSystem"));
        Assert.True(host.IsShown("Keys.ProtectedData.AddPermit"));
        host.Click(host.Find<Button>("Keys.Row.CopyUserPermit"));
        Assert.Equal(ProtectedDataTestSupport.SystemUserPermit.ToString(), _data.Keys.Dialogs.Copied);
    }

    [AvaloniaFact]
    public void The_add_system_dialog_masks_its_secrets_and_switches_fields()
    {
        var dialog = new AddSystemDialogViewModel(_data.Keyring, _data.Keys.Time);
        using var host = ViewHost.Show(new AddSystemDialogView { DataContext = dialog });

        Assert.NotEqual('\0', host.Find<TextBox>("AddSystem.HardwareId").PasswordChar);
        Assert.False(host.IsShown("AddSystem.ManufacturerKey"));
        Assert.False(host.Find<Button>("AddSystem.Add").IsEffectivelyEnabled);

        host.Click(host.Find<RadioButton>("AddSystem.ByUserPermit"));

        Assert.True(dialog.UsesUserPermit);
        Assert.False(host.IsShown("AddSystem.HardwareId"));
        Assert.NotEqual('\0', host.Find<TextBox>("AddSystem.ManufacturerKey").PasswordChar);
        host.Click(host.Find<RadioButton>("AddSystem.ByHardwareId"));
        Assert.True(dialog.UsesHardwareId);
    }

    [AvaloniaFact]
    public async Task The_add_permit_dialog_adds_a_good_permit()
    {
        _data.AddSystem();
        var dialog = _data.PermitDialog();
        await dialog.LoadAsync(await _data.PermitAsync());
        using var host = ViewHost.Show(new AddPermitDialogView { DataContext = dialog });

        Assert.False(host.IsShown("AddPermit.Error"));
        Assert.False(host.IsShown("AddPermit.ChooseSignature"));
        host.Click(host.Find<Button>("AddPermit.Add"));

        Assert.Single(_data.Permits.References);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
}
