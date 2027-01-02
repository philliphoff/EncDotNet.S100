using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.ExchangeSets.Validation;

/// <summary>
/// The IHO S-158:98 Ed 1.0.0 interoperability checks that read the exchange
/// catalogue and its support files rather than the datasets: overlapping data
/// coverages, support files, and the names in the data server's certificate.
/// </summary>
/// <remarks>
/// <para>
/// The checks that compare the datasets themselves are <c>S158Part98Rules</c>
/// in <c>EncDotNet.S100.Datasets.Pipelines</c>. The rules have the same ids
/// (<c>S158-98-98_3002</c>), and findings name files as
/// <see cref="S158Part100ExchangeSetRules"/> does.
/// </para>
/// <para>
/// <c>docs/design/s158-98-interoperability-checks.md</c> says where the rules
/// depart from the published text.
/// </para>
/// </remarks>
public static partial class S158Part98ExchangeSetRules
{
    // S100_SupportFileFormat values (S-100 Part 17 §17-4.5) for plain text,
    // JPEG 2000 and TIFF 6.0.
    private static readonly string[] DatasetSupportFormats = ["TXT_UTF-8", "JPEG2000", "TIFF"];

    /// <summary>Every rule, in check-id order.</summary>
    public static ValidationRuleSet<ExchangeSetValidationView> Default { get; } = new(
    [
        Check("98_3002", "Data coverages of one product don't overlap in area and time", FindCoverageOverlaps),
        Check("98_5001", "Support files belong to one product specification and edition", FindSharedSupportFiles),
        Check("98_5002", "Dataset support files are plain text, JPEG 2000 or TIFF", FindSupportFileFormats),
        Check("98_6001", "The data server certificate's common name has a producer code", FindCommonNames),
        Check("98_6002", "The data server certificate's state or province has a role", FindRoles),
    ]);

    // ── 98_5001, 98_5002 ────────────────────────────────────────────────

    // S158-100-100_0286 already reports a support file whose supportedResource
    // elements name files of two products, or of another product than its
    // folder's. What's left is a reference inside a dataset, and the edition.
    private static void FindSharedSupportFiles(Run run)
    {
        foreach (var record in SupportFilesInUse(run.View).Where(r => S158Part100ExchangeSetRules.SharedResourceProblem(run.View, r) is null))
        {
            var users = UsersOf(run.View, record).ToList();
            if (S158Part100ExchangeSetRules.SupportFileProduct(run.View, record) is { } product)
            {
                foreach (var user in users.Where(u => u.ProductIdentifier is { } p && !IsSame(p, product)))
                {
                    // The dataset's own product may have a file of that name too.
                    if (SupportFilesInUse(run.View).Any(s => IsSame(s.FileName, record.FileName)
                        && IsSame(S158Part100ExchangeSetRules.SupportFileProduct(run.View, s), user.ProductIdentifier)))
                    {
                        continue;
                    }

                    run.Report(user, $"{user.Label} is an {user.ProductIdentifier} dataset, but refers to the {product} support file {record.Path}.", record);
                }

                users.RemoveAll(u => !IsSame(u.ProductIdentifier, product));
            }

            var editions = users
                .Select(u => (User: u, Edition: ExchangeSetRecord.Child(ExchangeSetRecord.Child(u.Element, "productSpecification"), "version")?.Value.Trim()))
                .Where(u => !string.IsNullOrEmpty(u.Edition))
                .DistinctBy(u => u.Edition, StringComparer.Ordinal)
                .ToList();
            if (editions.Count > 1)
            {
                run.Report(record,
                    $"{record.Label} is shared by datasets of different editions of {editions[0].User.ProductIdentifier}: {string.Join(", ", editions.Select(e => $"{e.User.FileName} ({e.Edition})"))}.",
                    [.. editions.Select(e => e.User)]);
            }
        }
    }

    private static void FindSupportFileFormats(Run run)
    {
        foreach (var record in SupportFilesInUse(run.View))
        {
            if (record.Text("dataType") is { } format
                && !DatasetSupportFormats.Contains(format, StringComparer.OrdinalIgnoreCase)
                && UsersOf(run.View, record).Any())
            {
                run.Report(record, $"{record.Label} has the dataType '{format}'. S-158:98 allows only {string.Join(", ", DatasetSupportFormats)} for a file that a dataset uses.");
            }
        }
    }

    // ISO metadata describes a dataset; the dataset doesn't refer to it.
    private static IEnumerable<ExchangeSetRecord> SupportFilesInUse(ExchangeSetValidationView view) =>
        view.SupportFiles.Where(r => !r.IsDeletion && !r.IsIsoMetadata && r.Path.Length > 0);

    /// <summary>The datasets that a support file says it supports, and those that refer to it.</summary>
    private static IEnumerable<ExchangeSetRecord> UsersOf(ExchangeSetValidationView view, ExchangeSetRecord supportFile) =>
        supportFile.SupportedResources.SelectMany(r => S158Part100ExchangeSetRules.ResolveResource(view, r))
            .Concat(view.Datasets.Where(d => view.FactsFor(d) is { } facts
                && facts.FileReferences.Any(r => IsSame(S158Part100ExchangeSetRules.FileNameOf(r), supportFile.FileName))))
            .Where(r => r.Kind == ExchangeSetRecordKind.Dataset && !r.IsWithdrawal)
            .Distinct();

    private static bool IsSame(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // ── 98_6001, 98_6002 ────────────────────────────────────────────────

    private static void FindCommonNames(Run run) => CheckCertificates(run, "CN", static (id, value) =>
        value is null ? (ValidationMessage)$"Certificate '{id}' has no common name; it must have the data server's producer code."
            : HasProducerCode(value) ? null
            : (ValidationMessage)$"Certificate '{id}' has the common name '{value}', which has no producer code.");

    private static void FindRoles(Run run) => CheckCertificates(run, "S", static (id, value) =>
        value is null ? (ValidationMessage)$"Certificate '{id}' has no state or province; it must have the data server's role."
            : RoleWord().IsMatch(value) ? null
            : (ValidationMessage)$"Certificate '{id}' has the state or province '{value}', which isn't a role in the data protection scheme.");

    private static void CheckCertificates(Run run, string field, Func<string, string?, ValidationMessage?> problem)
    {
        var certificates = DataServerCertificates(run.View).ToList();
        if (certificates.Count == 0)
        {
            run.NotChecked("The exchange set has no data server certificate.");
            return;
        }

        foreach (var (file, id, content) in certificates)
        {
            X509Certificate2 certificate;
            try
            {
                certificate = X509CertificateLoader.LoadCertificate(content);
            }
            catch (CryptographicException)
            {
                run.NotChecked($"Certificate '{id}' can't be read.", file);
                continue;
            }

            using (certificate)
            {
                if (problem(id, FieldOf(certificate.SubjectName, field)) is { } message)
                {
                    run.Report(file, message);
                }
            }
        }
    }

    /// <summary>
    /// The certificate that signs the catalogue or, when that isn't known, the
    /// certificates in the catalogue (S-100 Part 15 §15-8.6).
    /// </summary>
    private static IEnumerable<(string File, string Id, byte[] Content)> DataServerCertificates(ExchangeSetValidationView view)
    {
        if (view.Options.Verification?.CatalogueSignature?.Signature is { } standalone
            && standalone.Certificates.Certificates.FirstOrDefault(c => c.Id == standalone.Signature.CertificateRef) is { } signer)
        {
            return [(CatalogueSignatureVerifier.SignatureFileName, signer.Id, signer.Value)];
        }

        return from element in view.Root?.Descendants() ?? []
               where element.Name.LocalName == "certificate"
               select (view.CatalogueFileName, ((string?)element.Attribute("id"))?.Trim() ?? string.Empty, Decode(element.Value));

        static byte[] Decode(string text)
        {
            try
            {
                return Convert.FromBase64String(text);
            }
            catch (FormatException)
            {
                return [];
            }
        }
    }

    private static string? FieldOf(X500DistinguishedName name, string field)
    {
        // 2.5.4.3 is commonName and 2.5.4.8 stateOrProvinceName (X.520).
        var oid = field == "CN" ? "2.5.4.3" : "2.5.4.8";
        return name.EnumerateRelativeDistinguishedNames()
            .Where(n => !n.HasMultipleElements && n.GetSingleElementType().Value == oid)
            .Select(n => n.GetSingleElementValue()?.Trim())
            .FirstOrDefault(v => !string.IsNullOrEmpty(v));
    }

    // No published document that we have gives the format, so this accepts a
    // code as a part of an IHO MRN, as the IHO's own certificates write it
    // (urn:mrn:iho:00AA:01810), or as a word of any other name.
    private static bool HasProducerCode(string commonName) =>
        IhoMrn().Match(commonName) is { Success: true } mrn
            ? mrn.Groups[1].Value.Split(':').Any(part => MrnCode().IsMatch(part))
            : ProducerCodeWord().IsMatch(commonName);

    [GeneratedRegex(@"\Aurn:mrn:iho:(.+)\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex IhoMrn();

    // Two or four letters and digits, or the number.
    [GeneratedRegex(@"\A([A-Za-z0-9]{2}|[A-Za-z0-9]{4}|[0-9]{1,5})\z", RegexOptions.CultureInvariant)]
    private static partial Regex MrnCode();

    [GeneratedRegex(@"(?<![A-Za-z0-9])[A-Z0-9]{4}(?![A-Za-z0-9])", RegexOptions.CultureInvariant)]
    private static partial Regex ProducerCodeWord();

    // The IHO issues certificates with DATA_PRODUCER and SCHEME_ADMINISTRATOR.
    [GeneratedRegex(@"(?<![A-Za-z])(data[ _-]?server|producer|distributor|administrator)(?![A-Za-z])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex RoleWord();

    // ── Helpers ─────────────────────────────────────────────────────────

    private static IValidationRule<ExchangeSetValidationView> Check(string checkId, string description, Action<Run> body)
    {
        var check = S158Part98Checks.Get(checkId);
        return ValidationRuleBuilder.RuleFor<ExchangeSetValidationView>(check.RuleId)
            .WithDescription(description)
            .WithSeverity(check.Severity)
            .WithSourceCheck(check.ToReference())
            .Yield((view, context) =>
            {
                var run = new Run(check, view, context);
                body(run);
                return run.Findings;
            })
            .Build();
    }

    /// <summary>One rule's pass over the exchange set.</summary>
    private sealed class Run(S158Part98Check check, ExchangeSetValidationView view, ValidationContext context)
    {
        public ExchangeSetValidationView View { get; } = view;

        public List<ValidationFinding> Findings { get; } = [];

        public void Report(ExchangeSetRecord subject, ValidationMessage message, params ExchangeSetRecord[] related) =>
            Report(subject.FileName, message, related: related);

        public void Report(string file, ValidationMessage message, BoundingBox? where = null, params ExchangeSetRecord[] related) =>
            Findings.Add(ValidationFinding.Create(check.RuleId, check.Severity, message) with
            {
                DatasetId = file,
                RelatedDatasets = [.. related.Select(r => new ValidationDatasetReference(r.FileName))],
                BoundingBox = where is null ? null : new Pipelines.BoundingBox(
                    where.SouthBoundLatitude, where.WestBoundLongitude, where.NorthBoundLatitude, where.EastBoundLongitude),
            });

        public void NotChecked(string reason, params string[] files) =>
            context.ReportNotChecked(new ValidationNotChecked { RuleId = check.RuleId, Reason = reason, DatasetIds = files });
    }
}
