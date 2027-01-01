using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.ProtectedData;
using EncDotNet.S100.Viewer.ViewModels.Keys;
using EncDotNet.S100.Viewer.ViewModels.Notifications;

namespace EncDotNet.S100.Viewer.Tests;

// What follows when protected datasets stay closed: the inspector's Protection
// line, the button to the fix, Open again and permits that expire soon
// (docs/design/protected-data-ux.md, D12 to D16).
public sealed partial class ExchangeSetServiceProtectedTests
{
    [Fact]
    public async Task The_header_counts_open_and_closed_datasets_by_reason()
    {
        var folder = Set("Protected-Mixed");
        using var service = Service(folder);

        await service.OpenAsync(folder, cancellationToken: Ct);

        var protection = Assert.Single(_datasets.ExchangeSetHeaders).Protection;
        Assert.NotNull(protection);
        Assert.Equal(4, protection.Closed.Sum(c => c.Datasets));
        Assert.Equal(protection.Open + 4, protection.Total);
        Assert.Equal(
            [ProtectedDataProblem.PermitMissing, ProtectedDataProblem.PermitExpired, ProtectedDataProblem.PermitNotApplicable],
            protection.Closed.Select(c => c.Problem).Order());
        Assert.Contains(protection.ClosedLines, l => l.Contains(Strings.ProtectedData_PermitExpiredShort, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Removing_an_open_dataset_updates_the_counts()
    {
        var folder = Set("Protected-Basic");
        using var service = Service(folder);
        await service.OpenAsync(folder, cancellationToken: Ct);
        var header = Assert.Single(_datasets.ExchangeSetHeaders);
        Assert.Equal((1, 1), (header.Protection!.Open, header.Protection.Total));

        _datasets.Entries.Remove(_datasets.Entries.Single(e => e.RelativePath == Coastal));

        Assert.Null(header.Protection);
    }

    [Fact]
    public async Task A_set_opens_again_once_a_permit_is_added()
    {
        var folder = Set("Protected-PermitOnly");
        using var service = Service(folder, permits: true);
        await service.OpenAsync(folder, cancellationToken: Ct);
        Assert.DoesNotContain(_datasets.Entries, e => e.RelativePath == Coastal);
        Assert.Null(Offered());

        await InstallAsync(Set("Protected-Basic"), _permits!);
        await service.OffersUpdated;

        var offer = Offered();
        Assert.NotNull(offer);
        Assert.Contains("Protected-PermitOnly", offer.Message, StringComparison.Ordinal);
        Invoke(offer);
        await service.OpenedAgain;

        Assert.Single(_datasets.Entries, e => e.RelativePath == Coastal);
        Assert.Null(_loads[Coastal]);
        Assert.Null(Offered());
        Assert.False(Assert.Single(_datasets.ExchangeSetHeaders).Protection!.HasClosed);
    }

    [Fact]
    public async Task A_set_opens_again_once_a_system_is_added()
    {
        var folder = Set("Protected-Basic");
        using var service = Service(folder, addSystem: false);
        await service.OpenAsync(folder, cancellationToken: Ct);

        _keyring!.Add(HardwareId.Parse(HardwareIdText(folder)), "Bridge", DateTimeOffset.UnixEpoch);
        await service.OffersUpdated;
        Invoke(Offered());
        await service.OpenedAgain;

        Assert.Equal(2, _datasets.Entries.Count);
        Assert.Single(_datasets.ExchangeSetHeaders);
    }

    [Fact]
    public async Task A_set_that_opened_nothing_can_be_opened_again()
    {
        // Only the protected dataset is listed.
        var folder = Path.Combine(_root, "all-protected");
        CopyDirectory(Set("Protected-Basic"), folder);
        var catalogue = Path.Combine(folder, "CATALOG.XML");
        var xml = System.Xml.Linq.XDocument.Load(catalogue);
        System.Xml.Linq.Extensions.Remove(xml.Descendants().Where(e =>
            e.Name.LocalName == "S100_DatasetDiscoveryMetadata" && e.Value.Contains("102ZZ00SPIT", StringComparison.Ordinal)));
        xml.Save(catalogue);
        using var service = Service(folder, addSystem: false);
        await service.OpenAsync(folder, cancellationToken: Ct);
        Assert.Empty(_datasets.ExchangeSetHeaders);

        _keyring!.Add(HardwareId.Parse(HardwareIdText(folder)), "Bridge", DateTimeOffset.UnixEpoch);
        await service.OffersUpdated;
        Invoke(Offered());
        await service.OpenedAgain;

        Assert.Equal(Coastal, Assert.Single(_datasets.Entries).RelativePath);
    }

    [Fact]
    public async Task After_a_wrong_key_only_another_system_brings_the_offer()
    {
        var folder = Set("Protected-Basic");
        using var service = Service(folder, addSystem: false);
        _keyring!.Add(HardwareId.Parse("00112233445566778899AABBCCDDEEFF"), "Wrong", DateTimeOffset.UnixEpoch);
        await service.OpenAsync(folder, cancellationToken: Ct);
        Assert.Equal(ProtectedDataProblem.WrongKey, Assert.Single(Assert.Single(_datasets.ExchangeSetHeaders).Protection!.Closed).Problem);

        _keyring.Rename(_keyring.Systems[0].Id, "Renamed");
        await service.OffersUpdated;
        Assert.Null(Offered());

        _keyring.Add(HardwareId.Parse(HardwareIdText(folder)), "Right", DateTimeOffset.UnixEpoch);
        await service.OffersUpdated;
        Invoke(Offered());
        await service.OpenedAgain;

        Assert.Null(_loads[Coastal]);
        Assert.Single(_datasets.Entries, e => e.RelativePath == Coastal);
    }

    [Fact]
    public async Task A_dismissed_offer_stays_away_and_one_that_no_longer_applies_goes()
    {
        var folder = Set("Protected-Basic");
        using var service = Service(folder, addSystem: false);
        await service.OpenAsync(folder, cancellationToken: Ct);
        var system = _keyring!.Add(HardwareId.Parse(HardwareIdText(folder)), "Bridge", DateTimeOffset.UnixEpoch);
        await service.OffersUpdated;
        _notifications.DismissAll();

        _keyring.Rename(system.Id, "Renamed");
        await service.OffersUpdated;
        Assert.Null(Offered());

        _keyring.Remove(system.Id);
        await service.OffersUpdated;
        _keyring.Add(HardwareId.Parse(HardwareIdText(folder)), "Again", DateTimeOffset.UnixEpoch);
        await service.OffersUpdated;
        Assert.NotNull(Offered());

        _keyring.RemoveAll();
        await service.OffersUpdated;
        Assert.Null(Offered());
    }

    [Fact]
    public async Task Closing_the_set_withdraws_the_offer()
    {
        var folder = Set("Protected-Basic");
        using var service = Service(folder, addSystem: false);
        await service.OpenAsync(folder, cancellationToken: Ct);
        _keyring!.Add(HardwareId.Parse(HardwareIdText(folder)), "Bridge", DateTimeOffset.UnixEpoch);
        await service.OffersUpdated;
        Assert.NotNull(Offered());

        Assert.Single(_datasets.ExchangeSetHeaders).CloseCommand.Execute(null);

        Assert.Null(Offered());
    }

    [Fact]
    public async Task A_dataset_from_the_Library_loads_in_place()
    {
        var folder = Set("Protected-Basic");
        using var service = Service(folder, addSystem: false);
        var entry = Assert.Single(await service.OpenSubsetAsync(
            new ExchangeSetSubsetRequest(folder, "CATALOG.XML", [new ExchangeSetSubsetItem(Coastal, [], "S-101", "Spit")]), defer: false, Ct));
        var header = Assert.Single(_datasets.ExchangeSetHeaders);
        Assert.NotNull(_loads[Coastal]);
        Assert.Equal((0, 1), (header.Protection!.Open, header.Protection.Total));

        _keyring!.Add(HardwareId.Parse(HardwareIdText(folder)), "Bridge", DateTimeOffset.UnixEpoch);
        await service.OffersUpdated;
        Invoke(Offered());
        await service.OpenedAgain;

        Assert.Null(_loads[Coastal]);
        Assert.Same(entry, Assert.Single(_datasets.Entries));
        Assert.Same(header, Assert.Single(_datasets.ExchangeSetHeaders));
        Assert.Equal((1, 1), (header.Protection.Open, header.Protection.Total));
    }

    [Fact]
    public async Task A_permit_that_expires_soon_is_told_once_per_run()
    {
        var folder = Set("Protected-Basic");
        using var service = Service(folder, now: new DateTimeOffset(2099, 12, 10, 12, 0, 0, TimeSpan.Zero));

        await service.OpenAsync(folder, cancellationToken: Ct);
        await service.OpenAsync(folder, cancellationToken: Ct);

        var told = Assert.Single(_notifications.Active, n => n.Title == Strings.ProtectedData_ExpiringTitle);
        Assert.Contains("2099-12-31", told.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(2099, 11)]
    [InlineData(2100, 2)]
    public async Task A_permit_with_time_left_or_already_expired_is_not_told(int year, int month)
    {
        var folder = Set("Protected-Basic");
        using var service = Service(folder, now: new DateTimeOffset(year, month, 10, 12, 0, 0, TimeSpan.Zero));

        var result = await service.OpenAsync(folder, cancellationToken: Ct);

        Assert.Equal(2, result.Loaded);
        Assert.DoesNotContain(_notifications.Active, n => n.Title == Strings.ProtectedData_ExpiringTitle);
    }

    [Fact]
    public async Task A_closed_dataset_s_notification_leads_to_the_fix()
    {
        var opened = new List<KeysTab>();
        _guide = new ProtectedDataGuide(() => null, opened.Add, () => null);
        var folder = Set("Protected-UntrustedIssuer");
        using var service = Service(folder);

        await service.OpenAsync(folder, cancellationToken: Ct);

        var warning = Assert.Single(_notifications.Active, n => n.Message?.Contains(ProtectedDataProblems.Describe(ProtectedDataProblem.PermitUntrusted), StringComparison.Ordinal) == true);
        Assert.Equal(Strings.Keys_Permit_SchemeAdmins, Assert.Single(warning.Actions).Label);
        Assert.Equal("SND2104", warning.ErrorHelp?.CodeText);
        Invoke(warning);
        Assert.Equal([KeysTab.SchemeAdministrators], opened);
    }

    private NotificationViewModel? Offered() =>
        _notifications.Active.SingleOrDefault(n => n.Actions.Any(a => a.Label == Strings.ProtectedData_OpenAgain));

    private static void Invoke(NotificationViewModel? notification)
    {
        Assert.NotNull(notification);
        Assert.Single(notification.Actions).Command.Execute(null);
    }
}
