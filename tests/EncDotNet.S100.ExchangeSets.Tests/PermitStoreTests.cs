using System.IO.Compression;
using System.Text;
using EncDotNet.S100.ExchangeSets.Protection;

namespace EncDotNet.S100.ExchangeSets.Tests;

/// <summary>
/// Permits merged from several files, Data Servers and systems
/// (S-100 Part 15 §15-7.4), and how their keys decrypt an exchange set.
/// </summary>
public sealed class PermitStoreTests : IDisposable
{
    private const string Cell = "101AA00000000001";
    private static readonly byte[] ManufacturerKey = Convert.FromHexString("4D5A79677065774A7343705272664F72");
    private static readonly byte[] CellKey = Convert.FromHexString("000102030405060708090A0B0C0D0E0F");
    private static readonly byte[] CellContent = Encoding.ASCII.GetBytes("000443LE1 0900201 ! 3404 a synthetic cell");
    private static readonly HardwareId Bridge = HardwareId.Parse("40384B45B54596201114FE9904220101");
    private static readonly HardwareId Backup = HardwareId.Parse("00112233445566778899AABBCCDDEEFF");
    private static readonly DateOnly Never = new(2099, 12, 31);

    private readonly TestScheme _scheme = new();

    public void Dispose() => _scheme.Dispose();

    // --- Choosing among permits ----------------------------------------------

    [Fact]
    public async Task A_later_permit_that_fits_is_used_when_the_first_does_not()
    {
        // One file: edition 1 first, edition 2 after it.
        var file = await IssueAsync(Header(), Permit(Bridge, edition: 1), Permit(Bridge, edition: 2));
        var keys = new PermitKeyProvider(file, Bridge, Catalogue(Dataset(Cell + ".000", edition: 2)));

        var result = keys.Evaluate(Cell + ".000");

        Assert.Equal(PermitEvaluationOutcome.Allowed, result.Outcome);
        Assert.Equal(2, result.Permit?.EditionNumber);
        Assert.Null(result.Failure);
    }

    [Fact]
    public async Task Permits_from_several_data_servers_are_merged()
    {
        const string other = "101BB00000000001";
        var store = new PermitStore(
            [new DataClientSystem(Bridge)],
            [
                await IssueAsync(Header("AA"), Permit(Bridge)),
                await IssueAsync(Header("BB"), Permit(Bridge, name: other)),
            ]);
        var keys = new PermitKeyProvider(store, Catalogue(Dataset(Cell + ".000"), Dataset(other + ".000")));

        Assert.Equal("AA", keys.Evaluate(Cell + ".000").StoredPermit?.Header.DataServerIdentifier);
        Assert.Equal("BB", keys.Evaluate(other + ".000").StoredPermit?.Header.DataServerIdentifier);
    }

    [Fact]
    public async Task A_refusal_reports_the_most_recently_issued_permit()
    {
        var store = new PermitStore(
            [new DataClientSystem(Bridge)],
            [
                await IssueAsync(Header(issued: new DateOnly(2025, 1, 1)), Permit(Bridge, edition: 1)),
                await IssueAsync(Header(issued: new DateOnly(2026, 1, 1)), Permit(Bridge, edition: 3, expiry: new DateOnly(2026, 1, 31))),
            ]);
        var keys = new PermitKeyProvider(store, Catalogue(Dataset(Cell + ".000", edition: 3)));

        var result = keys.Evaluate(Cell + ".000");

        Assert.Equal(PermitEvaluationOutcome.IssuedAfterExpiry, result.Outcome);
        Assert.Equal(ProtectionFailure.PermitExpired, result.Failure);
    }

    [Fact]
    public async Task A_permit_naming_the_base_file_also_covers_its_updates()
    {
        // §15-7.4.4: permits are issued only for base datasets.
        var file = await IssueAsync(Header(), Permit(Bridge, name: Cell + ".000", edition: 1));
        var keys = new PermitKeyProvider(file, Bridge, Catalogue(
            Dataset(Cell + ".000", edition: 1),
            Dataset(Cell + ".001", edition: 1, update: 1)));

        Assert.True(keys.Evaluate(Cell + ".001").IsAllowed);
    }

    // --- Systems ---------------------------------------------------------------

    [Fact]
    public async Task A_permit_file_for_two_systems_uses_the_group_for_this_one()
    {
        // The other system's permit comes first in the file (§15-7.4.3).
        var file = await IssueAsync(
            Group(Header(system: Backup), Permit(Backup)),
            Group(Header(system: Bridge), Permit(Bridge)));
        var system = DataClientSystem.FromUserPermit(UserPermitOf(Bridge), ManufacturerKey);
        var keys = new PermitKeyProvider(new PermitStore([system], [file]), Catalogue(Dataset(Cell + ".000")));

        Assert.Equal(Bridge, system.HardwareId);
        Assert.Equal(CellKey, Assert.Single(keys.GetCellKeys(Cell + ".000")));
    }

    [Fact]
    public async Task A_permit_for_a_system_the_client_does_not_have_is_refused()
    {
        var file = await IssueAsync(Group(Header(system: Backup), Permit(Backup)));
        var store = new PermitStore([new DataClientSystem(Bridge, UserPermitOf(Bridge))], [file]);
        var keys = new PermitKeyProvider(store, Catalogue(Dataset(Cell + ".000")));

        Assert.False(Assert.Single(store.Permits).IsForKnownSystem);
        var exception = Assert.Throws<DatasetPermitException>(() => keys.GetCellKeys(Cell + ".000"));
        Assert.Equal(PermitEvaluationOutcome.AddressedToAnotherSystem, exception.Evaluation.Outcome);
        Assert.Equal(ProtectionFailure.PermitForAnotherSystem, exception.Evaluation.Failure);
    }

    [Fact]
    public async Task Every_hardware_id_is_tried_when_user_permits_are_unknown()
    {
        var file = await IssueAsync(Group(Header(system: Bridge), Permit(Bridge)));
        var catalogue = Catalogue(Dataset(Cell + ".000"));
        var keys = new PermitKeyProvider(
            new PermitStore([new DataClientSystem(Backup), new DataClientSystem(Bridge)], [file]), catalogue);

        Assert.Equal(2, keys.GetCellKeys(Cell + ".000").Count);
        Assert.Equal(CellContent, await ReadAsync(keys, catalogue, Cell + ".000", S100Cipher.EncryptDataset(CellContent, CellKey)));
    }

    [Fact]
    public async Task A_store_without_systems_lists_permits_but_authorizes_nothing()
    {
        var store = new PermitStore([], [await IssueAsync(Header(), Permit(Bridge))]);
        var keys = new PermitKeyProvider(store, Catalogue(Dataset(Cell + ".000")));

        Assert.Single(store.Permits);
        Assert.False(keys.Evaluate(Cell + ".000").IsAllowed);
    }

    [Fact]
    public void An_unauthenticated_permit_file_is_rejected()
    {
        var file = PermitFile.Create([Group(Header(), Permit(Bridge))]);

        Assert.Throws<ArgumentException>(() => new PermitStore([new DataClientSystem(Bridge)], [file]));
    }

    // --- Expiry ----------------------------------------------------------------

    [Theory]
    [InlineData("2026-05-31", PermitExpiryStatus.Current)]
    [InlineData("2026-06-01", PermitExpiryStatus.ExpiringSoon)]
    [InlineData("2026-07-01", PermitExpiryStatus.ExpiringSoon)]
    [InlineData("2026-07-02", PermitExpiryStatus.Expired)]
    public async Task Expiry_status_warns_from_30_days_before(string asOf, PermitExpiryStatus expected)
    {
        var store = new PermitStore(
            [new DataClientSystem(Bridge)],
            [await IssueAsync(Header(), Permit(Bridge, expiry: new DateOnly(2026, 7, 1)))]);

        Assert.Equal(expected, Assert.Single(store.Permits).GetExpiryStatus(
            DateOnly.ParseExact(asOf, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)));
    }

    // --- Catalogue shapes --------------------------------------------------------

    [Fact]
    public async Task Datasets_that_share_a_file_name_are_told_apart_by_path()
    {
        var file = await IssueAsync(Header(), Permit(Bridge, edition: 2));
        var keys = new PermitKeyProvider(file, Bridge, Catalogue(
            Dataset("old/" + Cell + ".000", edition: 1),
            Dataset("new/" + Cell + ".000", edition: 2)));

        Assert.Equal(PermitEvaluationOutcome.EditionMismatch, keys.Evaluate("old/" + Cell + ".000").Outcome);
        Assert.Equal(PermitEvaluationOutcome.Allowed, keys.Evaluate("new/" + Cell + ".000").Outcome);
    }

    [Fact]
    public async Task A_withdrawal_does_not_hide_the_dataset_that_replaces_it()
    {
        var file = await IssueAsync(Header(), Permit(Bridge, name: "124AA00W1", edition: 2));
        var keys = new PermitKeyProvider(file, Bridge, Catalogue(
            Dataset("124AA00W1.gml", edition: 1, purpose: "cancellation"),
            Dataset("124AA00W1.gml", edition: 2)));

        Assert.True(keys.Evaluate("124AA00W1.gml").IsAllowed);
    }

    // --- Decrypting ----------------------------------------------------------------

    [Fact]
    public async Task Only_datasets_declared_compressed_are_unpacked()
    {
        const string plain = "101AA00000000002";
        var zipped = Zip(CellContent);
        var file = await IssueAsync(Header(), Permit(Bridge), Permit(Bridge, name: plain));
        var catalogue = Catalogue(Dataset(Cell + ".000", compressed: true), Dataset(plain + ".000"));
        var keys = new PermitKeyProvider(file, Bridge, catalogue);
        var stored = S100Cipher.EncryptDataset(zipped, CellKey);

        Assert.Equal(CellContent, await ReadAsync(keys, catalogue, Cell + ".000", stored));
        Assert.Equal(zipped, await ReadAsync(keys, catalogue, plain + ".000", stored));
    }

    [Theory]
    [InlineData(".000", "000443LE1 0900201 a cell")]
    [InlineData(".gml", "\uFEFF<?xml version=\"1.0\"?><Dataset/>")]
    [InlineData(".h5", "\u0089HDF\r\n\u001a\n and the rest")]
    public async Task A_wrong_key_that_passes_the_padding_check_is_still_detected(string extension, string text)
    {
        var name = Cell + extension;
        var content = extension == ".h5" ? Encoding.Latin1.GetBytes(text) : Encoding.UTF8.GetBytes(text);
        var file = await IssueAsync(Header(), Permit(Bridge));
        var catalogue = Catalogue(Dataset(name));
        var wrongKey = S100Cipher.DecryptBlock(S100Cipher.EncryptBlock(CellKey, Bridge.Value), Backup.Value);
        var stored = EncryptAcceptedBy(content, wrongKey);

        Assert.Equal(content, await ReadAsync(new PermitKeyProvider(file, Bridge, catalogue), catalogue, name, stored));
        var exception = await Assert.ThrowsAsync<DatasetDecryptionException>(
            () => ReadAsync(new PermitKeyProvider(file, Backup, catalogue), catalogue, name, stored));
        Assert.Equal(ProtectionFailure.WrongKey, exception.Failure);
    }

    [Fact]
    public async Task A_damaged_archive_under_the_right_key_is_corrupt_data()
    {
        var zipped = Zip(CellContent);
        var file = await IssueAsync(Header(), Permit(Bridge));
        var catalogue = Catalogue(Dataset(Cell + ".000", compressed: true));

        var exception = await Assert.ThrowsAsync<DatasetDecryptionException>(() => ReadAsync(
            new PermitKeyProvider(file, Bridge, catalogue),
            catalogue,
            Cell + ".000",
            S100Cipher.EncryptDataset(zipped.AsSpan(0, zipped.Length / 2), CellKey)));

        Assert.Equal(ProtectionFailure.DataCorrupt, exception.Failure);
    }

    // --- Authentication failures -------------------------------------------------------

    [Fact]
    public async Task Authentication_failures_tell_untrusted_from_invalid()
    {
        using var other = new TestScheme();
        var (permitXml, permitSign) = Write([Group(Header(), Permit(Bridge))]);

        async Task<ProtectionFailure?> FailureAsync(byte[] permit, byte[]? signature, TrustAnchorOptions trust) =>
            (await PermitSignatureVerifier.AuthenticateAsync(
                new MemoryStream(permit), signature is null ? null : new MemoryStream(signature),
                PermitFileWriter.PermitFileName, trust, TestContext.Current.CancellationToken)).Failure;

        Assert.Null(await FailureAsync(permitXml, permitSign, _scheme.TrustAnchors));
        Assert.Equal(ProtectionFailure.PermitUntrusted, await FailureAsync(permitXml, permitSign, other.TrustAnchors));
        Assert.Equal(ProtectionFailure.PermitInvalid, await FailureAsync(permitXml, null, _scheme.TrustAnchors));
        Assert.Equal(ProtectionFailure.PermitInvalid, await FailureAsync([.. permitXml, (byte)' '], permitSign, _scheme.TrustAnchors));
    }

    // --- Helpers ------------------------------------------------------------------------

    private static UserPermit UserPermitOf(HardwareId system) => UserPermit.Create(system, ManufacturerKey, "859868");

    private static PermitHeader Header(string server = "AA", DateOnly? issued = null, HardwareId? system = null) => new()
    {
        IssueDate = issued ?? new DateOnly(2026, 1, 1),
        DataServerName = "Test " + server,
        DataServerIdentifier = server,
        Version = "1.0.0",
        UserPermit = system is null ? null : UserPermitOf(system).ToString(),
    };

    private static DataPermit Permit(HardwareId system, string name = Cell, int? edition = null, DateOnly? expiry = null) =>
        DataPermit.Create(name, CellKey, system, expiry ?? Never, edition);

    private static PermitGroup Group(PermitHeader header, params DataPermit[] permits) =>
        new(header, new Dictionary<string, IReadOnlyList<DataPermit>> { ["S-101"] = permits });

    private Task<PermitFile> IssueAsync(PermitHeader header, params DataPermit[] permits) => IssueAsync(Group(header, permits));

    private async Task<PermitFile> IssueAsync(params PermitGroup[] groups)
    {
        var (permitXml, permitSign) = Write(groups);
        var result = await PermitSignatureVerifier.AuthenticateAsync(
            new MemoryStream(permitXml), new MemoryStream(permitSign), PermitFileWriter.PermitFileName,
            _scheme.TrustAnchors, TestContext.Current.CancellationToken);
        Assert.True(result.IsAuthenticated, result.Verification.Detail);
        return Assert.IsType<PermitFile>(result.PermitFile);
    }

    private (byte[] PermitXml, byte[] PermitSign) Write(PermitGroup[] groups)
    {
        using var signer = _scheme.CreateSigner();
        using var permitXml = new MemoryStream();
        using var permitSign = new MemoryStream();
        PermitFileWriter.WriteSigned(PermitFile.Create(groups), signer, permitXml, permitSign);
        return (permitXml.ToArray(), permitSign.ToArray());
    }

    private static DatasetDiscoveryMetadata Dataset(
        string path, int? edition = null, int? update = null, bool compressed = false, string? purpose = null) => new()
        {
            FileName = path,
            DataProtection = true,
            CompressionFlag = compressed,
            EditionNumber = edition,
            UpdateNumber = update,
            IssueDate = "2026-02-01",
            Purpose = purpose,
        };

    private static ExchangeCatalogue Catalogue(params DatasetDiscoveryMetadata[] datasets) => new()
    {
        Identifier = new ExchangeCatalogueIdentifier { Identifier = "TEST", DateTime = "2026-01-01" },
        DatasetDiscoveryMetadata = datasets,
    };

    private static async Task<byte[]> ReadAsync(IDatasetKeyProvider keys, ExchangeCatalogue catalogue, string path, byte[] stored)
    {
        var inner = new InMemoryAssetSource();
        inner.AddFile(path, stored);
        using var source = new DecryptingAssetSource(inner, keys, catalogue);
        await using var stream = await source.OpenAsync(path, TestContext.Current.CancellationToken);
        using var content = new MemoryStream();
        await stream.CopyToAsync(content, TestContext.Current.CancellationToken);
        return content.ToArray();
    }

    private static byte[] Zip(byte[] content)
    {
        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var entry = archive.CreateEntry(Cell + ".000").Open();
            entry.Write(content);
        }

        return output.ToArray();
    }

    // The one ciphertext in about 256 that a wrong key also unpads. The blocks
    // are counted, not random: about one unpadded text in 1,200 starts like XML.
    private static byte[] EncryptAcceptedBy(byte[] content, byte[] wrongKey)
    {
        var prefix = new byte[16];
        for (var i = 0; ; i++)
        {
            BitConverter.TryWriteBytes(prefix, i);
            var stored = S100Cipher.EncryptDataset(content, CellKey, prefix, new byte[16]);
            try
            {
                S100Cipher.DecryptDataset(stored, wrongKey);
                return stored;
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                // Try another block.
            }
        }
    }
}
