using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.ProtectedData;
using EncDotNet.S100.Viewer.Services.Secrets;
using EncDotNet.S100.Viewer.Tests.Notifications;
using EncDotNet.S100.Viewer.ViewModels.Keys;

namespace EncDotNet.S100.Viewer.Tests.Keys;

/// <summary>
/// The Protected data tab's stores over a temporary folder, with a throwaway
/// Scheme Administrator and data server that issue permits (#518).
/// </summary>
internal sealed class ProtectedDataTestSupport : IDisposable
{
    public const string HardwareIdText = "00112233445566778899AABBCCDDEEFF";
    public const string OtherHardwareIdText = "FFEEDDCCBBAA99887766554433221100";
    public const string ManufacturerKeyText = "0102030405060708090A0B0C0D0E0F10";

    private readonly ECDsa _rootKey = ECDsa.Create(ECCurve.NamedCurves.nistP384);
    private readonly ECDsa _serverKey = ECDsa.Create(ECCurve.NamedCurves.nistP384);

    public ProtectedDataTestSupport(ISecretStore? secrets = null, bool trusted = true)
    {
        var now = Keys.Time.GetUtcNow();
        var request = new CertificateRequest("CN=Test SA", _rootKey, HashAlgorithmName.SHA384);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        Root = request.CreateSelfSigned(now.AddYears(-1), now.AddYears(20));
        Secrets = secrets ?? new InMemorySecretStore();
        SchemeAdministrators = new SchemeAdministratorStore(Keys.Settings);
        if (trusted)
            SchemeAdministrators.Add([Root], "Test SA", now);
        Permits = new InstalledPermitStore(Keys.Settings, SchemeAdministrators, PermitsFolder);
        Keyring = new ProtectedDataKeyring(Keys.Settings, Secrets, SchemeAdministrators, _ => EnvironmentValue, Permits);
    }

    public KeysTestSupport Keys { get; } = new();
    public X509Certificate2 Root { get; }
    public ISecretStore Secrets { get; }
    public SchemeAdministratorStore SchemeAdministrators { get; }
    public InstalledPermitStore Permits { get; }
    public ProtectedDataKeyring Keyring { get; }
    public string PermitsFolder => Path.Combine(Keys.Folder, "permits");
    public string? EnvironmentValue { get; set; }
    public static HardwareId SystemId => HardwareId.Parse(HardwareIdText);
    public static UserPermit SystemUserPermit => UserPermitOf(HardwareIdText);

    public static UserPermit UserPermitOf(string hardwareId) =>
        UserPermit.Create(HardwareId.Parse(hardwareId), Convert.FromHexString(ManufacturerKeyText), "ZZTEST");

    public ProtectedDataTabViewModel Tab() => new(Keyring, Permits, SchemeAdministrators, Keys.Dialogs, Keys.Time, post: a => a(), () => SchemeAdministratorsOpened++, Urls);

    /// <summary>The web pages opened.</summary>
    public RecordingUrls Urls { get; } = new();

    /// <summary>How often the tab asked for the Scheme administrators tab.</summary>
    public int SchemeAdministratorsOpened { get; private set; }

    public KeysAndCertificatesViewModel Page() =>
        new(Keys.Identities, Keys.Authorities, Keys.Dialogs, Keys.Time, post: a => a(), SchemeAdministrators, Tab());

    public AddPermitDialogViewModel PermitDialog() =>
        new(Keyring, Permits, SchemeAdministrators, Keys.Dialogs.PickPermitFileAsync, Keys.Time, Urls);

    /// <summary>Adds the test system, with its user permit.</summary>
    public ProtectedSystemReference AddSystem(string name = "Bridge") =>
        Keyring.Add(SystemId, name, Keys.Time.GetUtcNow(), SystemUserPermit);

    /// <summary>Writes a signed permit in a new folder; returns the path of its <c>PERMIT.XML</c>.</summary>
    public async Task<string> PermitAsync(
        int expiresInDays = 300, string hardwareId = HardwareIdText, string server = "Test Data Server", string dataset = "101ZZ00TEST1.000",
        int certificateDays = 3650, int issuedDaysAgo = 0)
    {
        var now = Keys.Time.GetUtcNow();
        var today = DateOnly.FromDateTime(now.DateTime);
        var file = PermitFile.Create([new PermitGroup(
            new PermitHeader
            {
                IssueDate = today.AddDays(-issuedDaysAgo),
                DataServerName = server,
                DataServerIdentifier = "TEST",
                UserPermit = UserPermitOf(hardwareId).ToString(),
            },
            new Dictionary<string, IReadOnlyList<DataPermit>>
            {
                ["S-101"] = [DataPermit.Create(dataset, new byte[16], HardwareId.Parse(hardwareId), today.AddDays(expiresInDays), editionNumber: 1)],
            })]);
        using var certificate = new CertificateRequest($"CN={server}", _serverKey, HashAlgorithmName.SHA384)
            .Create(Root.SubjectName, X509SignatureGenerator.CreateForECDsa(_rootKey), now.AddDays(-30), now.AddDays(certificateDays), RandomNumberGenerator.GetBytes(8));
        var folder = Directory.CreateDirectory(Path.Combine(Keys.Folder, $"permit-{Guid.NewGuid():N}")).FullName;
        await using var permit = File.Create(Path.Combine(folder, "PERMIT.XML"));
        await using var signature = File.Create(Path.Combine(folder, "PERMIT.SIGN"));
        using var signer = new Part15Signer(certificate, _serverKey, "DS", "SA");
        PermitFileWriter.WriteSigned(file, signer, permit, signature);
        return permit.Name;
    }

    /// <summary>Installs a permit as the dialog does.</summary>
    public async Task<InstalledPermitReference> InstallAsync(string path)
    {
        var dialog = PermitDialog();
        await dialog.LoadAsync(path);
        Assert.True(dialog.CanAdd, dialog.Error);
        dialog.AddCommand.Execute(null);
        return Permits.References[^1];
    }

    public void Dispose()
    {
        _rootKey.Dispose();
        _serverKey.Dispose();
        Root.Dispose();
        Keys.Dispose();
    }
}
