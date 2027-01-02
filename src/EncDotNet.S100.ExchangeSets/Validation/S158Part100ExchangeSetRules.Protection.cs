using EncDotNet.S100.Validation;

namespace EncDotNet.S100.ExchangeSets.Validation;

// S-100 Part 15 (data protection), and the Part 17 checks on signatures and
// encryption. They read the verifier's results; none of them verifies.
public static partial class S158Part100ExchangeSetRules
{
    // digitalSignatureReference (S-100 Part 15 §15-8.4, §15-8.11.8).
    private const string RequiredAlgorithm = "ECDSA-384-SHA2";

    // S100_ProtectionScheme (S-100 Part 17 §17-4.5).
    private const string Part15Scheme = "S100p15";

    private const string SignatureMrnPrefix = "urn:mrn:iho:s100:dsig:";

    private static IEnumerable<IValidationRule<ExchangeSetValidationView>> ProtectionRules() =>
    [
        Check("100_0258", "Data server certificates chain to a trusted Scheme Administrator",
            (view, rule) => !view.Options.HasTrustedRoots ? [] : CertificateFindings(
                view, rule,
                o => o is VerificationOutcome.SignatureValidUntrusted or VerificationOutcome.CertificateUntrusted,
                (certificate, files) => $"Certificate '{certificate}', which signs {files}, doesn't chain to a trusted Scheme Administrator root.",
                certificate => $"Certificate '{certificate}', which signs the catalogue, doesn't chain to a trusted Scheme Administrator root.")),

        Check("100_0259", "Data server certificates are within their validity period",
            (view, rule) => CertificateFindings(
                view, rule,
                o => o == VerificationOutcome.CertificateExpired,
                (certificate, files) => $"Certificate '{certificate}', which signs {files}, is outside its validity period.",
                certificate => $"Certificate '{certificate}', which signs the catalogue, is outside its validity period.")),

        // The Scheme Administrator's own certificate is never in the catalogue
        // (§15-8.6), so a signature that names it isn't missing a certificate.
        Check("100_0260", "The catalogue holds the certificate of every signature",
            (view, rule) => SignatureResults(view)
                .Where(s => s.Result.Outcome == VerificationOutcome.CertificateNotFound
                    && !string.Equals(s.CertificateRef, SchemeAdministratorId(view), StringComparison.Ordinal))
                .GroupBy(s => s.CertificateRef, StringComparer.Ordinal)
                .Select(g => rule.On(view, $"The catalogue has no certificate '{g.Key}', which signs {Files(FileCount(g))}."))),

        CheckRecords("100_0261", "Signatures use ECDSA-384-SHA2",
            (_, record) => record.Text("digitalSignatureReference") is var algorithm
                && (algorithm is null ? record.Signatures.Count == 0 : string.Equals(algorithm, RequiredAlgorithm, StringComparison.OrdinalIgnoreCase))
                    ? null
                    : (ValidationMessage)$"{record.Label} gives its signature algorithm as '{algorithm}'; it must be {RequiredAlgorithm}."),

        CheckRecords("100_0262", "Compressed files are ZIP archives that use DEFLATE",
            (_, record) => record.CompressedHeader is { } header ? CompressionProblem(header) is { } problem ? (ValidationMessage)$"{record.Label} is flagged as compressed, but {problem}." : null : null),

        Check("100_0263", "PERMIT.XML has a PERMIT.SIGN",
            (view, rule) => view.PermitSignatureProblem is { } problem
                ? [rule.On("PERMIT.XML", $"PERMIT.XML isn't signed: {problem}.")]
                : []),

        Check("100_0266", "Every signature has its own id", SignatureIdFindings),

        Check("100_0267", "Hash and signature MRNs identify a file", MrnFindings),

        CheckRecords("100_0275", "Every file has a digital signature",
            (_, record) => record.Signatures.Count == 0 ? (ValidationMessage)$"{record.Label} has no digital signature." : null),

        Check("100_0277", "Digital signatures are valid", InvalidSignatureFindings),

        CheckRecords("100_0313", "Encrypted datasets name the S-100 Part 15 protection scheme",
            (_, record) => record.IsTrue("dataProtection") && record.Text("protectionScheme") is var scheme && scheme != Part15Scheme
                ? scheme is null
                    ? (ValidationMessage)$"{record.Label} is encrypted, but its protectionScheme is missing; it must be {Part15Scheme}."
                    : $"{record.Label} is encrypted, but its protectionScheme is '{scheme}'; it must be {Part15Scheme}."
                : null),
    ];

    private sealed record SignatureOutcome(string File, string CertificateRef, SignatureVerificationResult Result);

    /// <summary>The verifier's result for each signature in the catalogue, with the certificate it names.</summary>
    private static IEnumerable<SignatureOutcome> SignatureResults(ExchangeSetValidationView view)
    {
        foreach (var record in view.Records)
        {
            var results = record.Verification?.SignatureResults ?? [];
            for (var i = 0; i < results.Count && i < record.Signatures.Count; i++)
                yield return new SignatureOutcome(record.Path, ((string?)record.Signatures[i].Attribute("certificateRef"))?.Trim() ?? string.Empty, results[i]);
        }
    }

    private static int FileCount(IEnumerable<SignatureOutcome> signatures)
        => signatures.Select(s => s.File).Distinct(StringComparer.Ordinal).Count();

    private static string? SchemeAdministratorId(ExchangeSetValidationView view)
        => (string?)view.Root?.Descendants().FirstOrDefault(e => e.Name.LocalName == "schemeAdministrator")?.Attribute("id");

    private static IEnumerable<ValidationFinding> CertificateFindings(
        ExchangeSetValidationView view, Rule rule, Func<VerificationOutcome, bool> applies,
        Func<string, ValidationMessage, ValidationMessage> signsFiles, Func<string?, ValidationMessage> signsCatalogue)
    {
        foreach (var group in SignatureResults(view).Where(s => applies(s.Result.Outcome)).GroupBy(s => s.CertificateRef, StringComparer.Ordinal))
            yield return rule.On(view, signsFiles(group.Key, Files(FileCount(group))));

        if (view.Options.Verification?.CatalogueSignature is { } catalogue && applies(catalogue.Outcome))
        {
            yield return rule.On(CatalogueSignatureVerifier.SignatureFileName,
                signsCatalogue(catalogue.Signature?.Signature.CertificateRef));
        }
    }

    private static IEnumerable<ValidationFinding> SignatureIdFindings(ExchangeSetValidationView view, Rule rule)
    {
        var signatures = view.Records
            .SelectMany(r => r.Signatures.Select(s => (Record: r, Id: ((string?)s.Attribute("id"))?.Trim())))
            .ToList();
        foreach (var record in signatures.Where(s => string.IsNullOrEmpty(s.Id)).Select(s => s.Record).Distinct())
            yield return rule.On(record, $"{record.Label} has a digital signature without an id.");
        foreach (var group in signatures.Where(s => !string.IsNullOrEmpty(s.Id)).GroupBy(s => s.Id, StringComparer.Ordinal).Where(g => g.Count() > 1))
            yield return rule.On(view, $"{group.Count()} digital signatures have the id '{group.Key}': {string.Join(", ", group.Select(s => s.Record.Path).Distinct().Take(3))}.");
    }

    // A file declares its own hash; a supportedResource identifies another file
    // by its hash or signature (§15-8.10, Tables 15-11 and 15-12).
    private static IEnumerable<ValidationFinding> MrnFindings(ExchangeSetValidationView view, Rule rule)
    {
        foreach (var record in view.Records.Where(r => r.Verification?.ChecksumOutcome == VerificationOutcome.ChecksumMismatch))
            yield return rule.On(record, $"{record.Label} doesn't have the SHA-256 hash the catalogue gives it; its hash is {record.Verification?.ComputedSha256}.");

        foreach (var record in view.SupportFiles.Where(r => !r.IsDeletion))
        {
            foreach (var resource in record.SupportedResources.Where(IsContentMrn))
            {
                // Without the files' hashes there's nothing to look a hash up in.
                if (resource.StartsWith(CryptographicHash.MrnPrefix, StringComparison.OrdinalIgnoreCase) && view.Options.Verification is null) continue;
                if (!ResolveResource(view, resource).Any())
                    yield return rule.On(record, $"{record.Label} supports {resource}, which identifies no file in the exchange set.");
            }
        }
    }

    private static bool IsContentMrn(string resource)
        => resource.StartsWith(CryptographicHash.MrnPrefix, StringComparison.OrdinalIgnoreCase)
            || resource.StartsWith(SignatureMrnPrefix, StringComparison.OrdinalIgnoreCase);

    // Outcomes another check reports: a duplicated id (100_0266), the algorithm
    // (100_0261), the certificate (100_0258 to 100_0260) and a missing file.
    private static IEnumerable<ValidationFinding> InvalidSignatureFindings(ExchangeSetValidationView view, Rule rule)
    {
        foreach (var record in view.Records)
        {
            foreach (var signature in record.Verification?.SignatureResults ?? [])
            {
                if (signature.FailureReason is SignatureFailureReason.SignatureMismatch or SignatureFailureReason.CryptographicError
                    or SignatureFailureReason.MalformedSignature or SignatureFailureReason.MissingReference
                    or SignatureFailureReason.CrossResourceReference or SignatureFailureReason.CyclicReference)
                {
                    yield return rule.On(record, signature.Detail is { } detail
                        ? (ValidationMessage)$"Digital signature '{signature.Id}' of {record.Path} isn't valid: {detail}"
                        : $"Digital signature '{signature.Id}' of {record.Path} isn't valid: it doesn't match the file");
                }
            }
        }

        if (view.Options.Verification?.CatalogueSignature is
            {
                Outcome: VerificationOutcome.SignatureInvalid or VerificationOutcome.Error
                    or VerificationOutcome.FileMissing or VerificationOutcome.CertificateNotFound
            } catalogue)
        {
            yield return rule.On(CatalogueSignatureVerifier.SignatureFileName,
                catalogue.Detail is { } detail
                    ? (ValidationMessage)$"The catalogue's digital signature isn't valid: {detail}"
                    : $"The catalogue's digital signature isn't valid: it doesn't match the catalogue");
        }
    }

    // A ZIP local file header: signature PK\3\4, then the version, flags and,
    // at byte 8, the compression method; 8 is DEFLATE (§15-5.2).
    private static ValidationMessage? CompressionProblem(ReadOnlySpan<byte> header)
    {
        if (header.Length < 10 || !header.StartsWith("PK\u0003\u0004"u8)) return $"it isn't a ZIP archive";
        var method = header[8] | (header[9] << 8);
        return method == 8 ? null : (ValidationMessage)$"its ZIP compression method is {method}, not DEFLATE (8)";
    }

    /// <summary>
    /// The datasets and catalogues a <c>supportedResource</c> identifies, by
    /// file URI, file name, hash MRN or signature MRN (S-100 Part 17 §17-4.3).
    /// </summary>
    internal static IEnumerable<ExchangeSetRecord> ResolveResource(ExchangeSetValidationView view, string resource)
    {
        var records = view.Records.Where(r => r.Kind != ExchangeSetRecordKind.SupportFile && r.Path.Length > 0);
        if (CryptographicHash.TryParse(resource, out var hash))
            return records.Where(r => string.Equals(r.Verification?.ComputedSha256, hash.HexValue, StringComparison.OrdinalIgnoreCase));

        if (resource.StartsWith(SignatureMrnPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var value = NormalizeBase64(resource[(resource.LastIndexOf(':') + 1)..]);
            return records.Where(r => r.Signatures.Any(s => value.Length > 0 && NormalizeBase64(s.Value) == value));
        }

        if (resource.StartsWith("urn:", StringComparison.OrdinalIgnoreCase)) return [];
        var name = FileNameOf(resource);
        return records.Where(r => string.Equals(r.FileName, name, StringComparison.OrdinalIgnoreCase));
    }

    internal static string FileNameOf(string reference) => reference[(reference.Replace('\\', '/').LastIndexOfAny(['/', ':']) + 1)..];

    // MRNs may write the URL-safe alphabet and leave the padding out (§17-4.3, Table 17-1).
    private static string NormalizeBase64(string value)
        => string.Concat(value.Where(c => !char.IsWhiteSpace(c))).Replace('-', '+').Replace('_', '/').TrimEnd('=');
}
