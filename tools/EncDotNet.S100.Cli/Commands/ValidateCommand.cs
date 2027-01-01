using System.ComponentModel;
using System.Globalization;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using EncDotNet.S100.Core;
using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.Datasets.Pipelines.Validation;
using EncDotNet.S100.Datasets.S101.Validation;
using EncDotNet.S100.Datasets.S57;
using EncDotNet.S100.Datasets.S57.Validation;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.ExchangeSets.Validation;
using EncDotNet.S100.Features;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Specifications;
using EncDotNet.S100.Validation;
using Spectre.Console;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>
/// <c>s100 validate &lt;dataset&gt;</c> — detects the dataset's product
/// specification and runs its normative validation rule pack (if one is
/// available for the spec) via <see cref="IDatasetProcessor.Validate"/>,
/// reporting the findings as a table or as JSON.
/// </summary>
/// <remarks>
/// Validation is a pure function of the parsed dataset (independent of
/// palette, opacity, or time step). Specs without a rule pack report "no rules
/// available" and exit successfully; this is distinct from a dataset that was
/// evaluated and found conformant. An S-100 exchange set is verified and checked
/// against S-158:100, S-158:101 and S-158:98; several dataset files are each
/// checked and then compared (S-158:98). An S-57 exchange set (<c>CATALOG.031</c>) is verified and
/// checked against S-58.
/// </remarks>
internal sealed partial class ValidateCommand : Command<ValidateCommand.Settings>
{
    /// <summary>Exit code returned when validation produced failing findings.</summary>
    private const int FindingsExitCode = 6;

    internal sealed class Settings : DatasetOptionsSettings, IProtectedDataOptions
    {
        [CommandArgument(0, "[datasets]")]
        [Description(
            "The dataset to validate (.h5, .000, or .gml), a cell of an NIS file geodatabase (<path>.gdb/<DSNM>), " +
            "or an exchange set (a folder, CATALOG.XML, CATALOG.031 or .zip). Give several dataset files to also check " +
            "them against each other (S-158:98). Omit it with --list-checks.")]
        public string[] Datasets { get; init; } = [];

        /// <summary>The first of <see cref="Paths"/>.</summary>
        public override string DatasetPath { get => DatasetPathValue; init => DatasetPathValue = value; }

        /// <summary><see cref="Datasets"/> with cell paths of NIS file geodatabases resolved, each file once. <see cref="Validate"/> sets it.</summary>
        public IReadOnlyList<string> Paths { get; private set; } = [];

        [CommandOption("--list-checks")]
        [Description(
            "List the rule packs that follow a published check catalogue (S-58, S-158:101, S-158:100, S-158:98) with the " +
            "number of its live checks each implements, by class, instead of validating a dataset.")]
        [DefaultValue(false)]
        public bool ListChecks { get; init; }

        [CommandOption("--format")]
        [Description("Output format: text or json (default text).")]
        [DefaultValue("text")]
        public string Format { get; init; } = "text";

        [CommandOption("--strict")]
        [Description("Treat warnings as failures: exit non-zero when any warning (not just a critical or error finding) is present. Expected findings never fail.")]
        [DefaultValue(false)]
        public bool Strict { get; init; }

        [CommandOption("--suppress")]
        [Description(
            "Comma-separated list of rule ids (or glob patterns using '*') whose findings are " +
            "dropped from the report and ignored by the exit code — e.g. " +
            "--suppress S158-101-101_1251,S158-100-100_0030 or --suppress \"S158-100-*\". Useful for muting a " +
            "known rule class (such as feature-catalogue-version mismatches) to surface the " +
            "more-likely-real findings.")]
        public string? Suppress { get; init; }

        [CommandOption(ProtectedDataOptions.PermitTemplate)]
        [Description(ProtectedDataOptions.PermitDescription)]
        public string[] Permits { get; init; } = [];

        [CommandOption(ProtectedDataOptions.HardwareIdTemplate)]
        [Description(ProtectedDataOptions.HardwareIdDescription)]
        public string[] HardwareIdFiles { get; init; } = [];

        [CommandOption(ProtectedDataOptions.UserPermitTemplate)]
        [Description(ProtectedDataOptions.UserPermitDescription)]
        public string? UserPermitFile { get; init; }

        [CommandOption(ProtectedDataOptions.ManufacturerKeyTemplate)]
        [Description(ProtectedDataOptions.ManufacturerKeyDescription)]
        public string? ManufacturerKeyFile { get; init; }

        [CommandOption(ProtectedDataOptions.TrustRootTemplate)]
        [Description(
            "Trust a Scheme Administrator root certificate (DER or PEM file; repeatable) when " +
            "verifying an S-100 exchange set. Signatures count as verified only when their signer " +
            "chains to one of these roots. Check the root's SHA-256 fingerprint against the one " +
            "its Scheme Administrator publishes. Permits are authenticated against these roots and the " +
            "IHO's, which is built in.")]
        public string[] TrustRoots { get; init; } = [];

        [CommandOption("-o|--output <PATH>")]
        [Description(
            "Write the report to this file instead of standard output, in the selected --format " +
            "(the error report too, so the file is written whenever the command runs). Missing parent " +
            "folders are created and an existing file is overwritten; standard output stays empty.")]
        public string? Output { get; init; }

        public override ValidationResult Validate()
        {
            if (ListChecks)
            {
                if (Datasets.Length > 0)
                    return ValidationResult.Error("--list-checks takes no dataset path.");
                if (!TryParseFormat(Format, out _))
                    return ValidationResult.Error($"Unknown format '{Format}'. Use text or json.");
                if (Output is not null && (string.IsNullOrWhiteSpace(Output) || Directory.Exists(Output)))
                    return ValidationResult.Error($"--output must name a file, not a folder: '{Output}'.");
                return ValidationResult.Success();
            }

            if (Datasets.Length == 0 || Datasets.Any(string.IsNullOrWhiteSpace))
                return ValidationResult.Error("A dataset or exchange set path is required (or use --list-checks).");

            // Accept dataset files, or one exchange set expressed as a
            // directory / CATALOG.XML / .zip (resolved later in Execute).
            var paths = new List<string>();
            foreach (var dataset in Datasets)
            {
                DatasetPathValue = dataset;
                var original = ResolveNisCellPath();
                if (!File.Exists(DatasetPath) && !Directory.Exists(DatasetPath))
                    return ValidationResult.Error(Infrastructure.NisCells.ErrorFor(original) ?? $"Path not found: {DatasetPath}");
                if (Datasets.Length > 1 && (Directory.Exists(DatasetPath) || ExchangeSetInput.LooksLikeExchangeSet(DatasetPath) || ExchangeSetInput.LooksLikeS57ExchangeSet(DatasetPath)))
                    return ValidationResult.Error($"Validate an exchange set or folder on its own, not with other files: {DatasetPath}");
                paths.Add(DatasetPath);
            }

            Paths = [.. paths.DistinctBy(Path.GetFullPath, StringComparer.Ordinal)];
            DatasetPathValue = Paths[0];

            if (!TryParseFormat(Format, out _))
                return ValidationResult.Error($"Unknown format '{Format}'. Use text or json.");

            if (Suppress is not null && !TryParseSuppressPatterns(Suppress, out _))
                return ValidationResult.Error(
                    "--suppress must be a comma-separated list of one or more rule ids or patterns.");

            if (ProtectedDataOptions.Validate(this) is { Successful: false } protectedDataError)
                return protectedDataError;

            if (Output is not null && (string.IsNullOrWhiteSpace(Output) || Directory.Exists(Output)))
                return ValidationResult.Error($"--output must name a file, not a folder: '{Output}'.");

            return ValidationResult.Success();
        }
    }

    public override int Execute(CommandContext context, Settings settings, CancellationToken cancellationToken)
    {
        using var activity = CliTelemetry.ActivitySource.StartActivity("s100.cli.validate");
        activity?.SetTag("s100.cli.dataset", settings.DatasetPath);
        TryParseFormat(settings.Format, out var format);

        ReportOutput output;
        try
        {
            output = ReportOutput.Open(settings.Output);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            Console.Error.WriteLine($"Error: cannot write the report to '{settings.Output}': {ex.Message}");
            return 1;
        }

        int exit;
        using (output)
            exit = Execute(settings, format, output);

        // Standard output stays empty with --output; the confirmation goes to stderr.
        if (settings.Output is not null)
            Console.Error.WriteLine($"Wrote validation report to {settings.Output}");
        return exit;
    }

    private static int Execute(Settings settings, OutputFormat format, ReportOutput output)
    {
        if (settings.ListChecks)
            return ListChecks(format, output);

        // An exchange set (folder / CATALOG.XML / .zip) is integrity-verified
        // and checked as a whole rather than run through a single-dataset rule pack.
        if (ExchangeSetInput.Locate(settings.DatasetPath) is { } location)
        {
            return VerifyExchangeSet(settings, location, format, output);
        }

        // An S-57 / S-63 exchange set (CATALOG.031) is integrity-verified via the
        // S-57 verifier (CRC + signature), mapped onto the same result model.
        if (ExchangeSetInput.LooksLikeS57ExchangeSet(settings.DatasetPath))
        {
            return VerifyS57ExchangeSet(settings, format, output);
        }

        var (factory, catalogueManager) = ProcessorFactoryBuilder.Build(
            catalogueEdition: CatalogueVersionOption.Resolve(settings.CatalogueVersion));
        var processors = new List<IDatasetProcessor>();
        try
        {
            if (settings.Paths.FirstOrDefault(p => DatasetPipelineFactory.DetectProductSpec(p) is null) is { } unrecognized)
            {
                if (format == OutputFormat.Json)
                    EmitJsonError(output, "spec-not-detected", UnrecognizedDatasetMessage.Describe(unrecognized));
                else
                    UnrecognizedDatasetMessage.Write(unrecognized, output.Console);
                return 2;
            }

            // The JSON report must stay parseable, so the S-101 update summary
            // goes to stderr there; text reports carry it.
            var updateConsole = format == OutputFormat.Json
                ? CliConsoleWidth.Create(Console.Error)
                : output.Console;
            string[] patterns = Array.Empty<string>();
            if (settings.Suppress is not null)
                TryParseSuppressPatterns(settings.Suppress, out patterns);

            if (settings.Paths.Count > 1)
                return ValidateTogether(settings, factory, processors, updateConsole, format, output, patterns);

            var (processor, report) = ValidateFile(factory, settings.DatasetPath, settings.NoUpdates, updateConsole);
            processors.Add(processor);

            return format == OutputFormat.Json
                ? EmitJson(output, processor.Spec, report, settings.Strict, patterns)
                : EmitText(output.Console, processor.Spec.Name, report, settings.Strict, patterns);
        }
        catch (NotSupportedException ex)
        {
            ReportException(output, "Not supported", ex, format, settings.Debug);
            return 4;
        }
        catch (S100DatasetNotSupportedException ex)
        {
            // Recognised-but-not-yet-implemented spec feature (e.g. data coding
            // format 1). Does not derive from NotSupportedException, so it needs
            // its own catch to map to exit 4 rather than the generic exit-1 path.
            // See issue #253.
            ReportException(output, "Not supported", ex, format, settings.Debug);
            return 4;
        }
        catch (S100DatasetSchemaException ex)
        {
            ReportException(output, "Non-conforming dataset", ex, format, settings.Debug, warning: true);
            return 5;
        }
        catch (Exception ex)
        {
            ReportException(output, "Error", ex, format, settings.Debug);
            return 1;
        }
        finally
        {
            foreach (var processor in processors)
                (processor as IDisposable)?.Dispose();
            catalogueManager.Dispose();
        }
    }

    /// <summary>Opens a dataset file and runs its product's rule pack.</summary>
    private static (IDatasetProcessor Processor, ValidationReport? Report) ValidateFile(
        DatasetPipelineFactory factory, string path, bool noUpdates, IAnsiConsole updateConsole)
    {
        var spec = DatasetPipelineFactory.DetectProductSpec(path) ?? string.Empty;
        var processor = DatasetProcessorLoader.Create(factory, spec, path, noUpdates, updateConsole);
        // An S-101 cell's update, encoding and file-size checks read the
        // files it came from (S-158:101; S101DatasetFiles).
        return (processor, processor is S101DatasetProcessor s101
            ? s101.Validate(new ValidationContext { Services = S101Files(path, noUpdates) })
            : processor.Validate());
    }

    /// <summary>The S-101 cell at <paramref name="path"/> and, unless <c>--no-updates</c>, its sequential update files.</summary>
    private static S101DatasetFiles S101Files(string path, bool noUpdates)
    {
        var updates = noUpdates ? [] : S101FilesystemUpdateDiscovery.FindSequentialUpdates(path);
        return new S101DatasetFiles
        {
            Base = new S101DatasetFile(Path.GetFileName(path), File.ReadAllBytes(path)),
            Updates = [.. updates.Select(u => new S101DatasetFile(Path.GetFileName(u), File.ReadAllBytes(u)))],
        };
    }

    // ── Exchange set integrity / signature verification ──────────────

    /// <summary>
    /// Verifies an exchange set's per-file digital signatures and checksums
    /// (S-100 Edition 5.2.1 Part 15), then checks the exchange set against
    /// S-158:100 (<see cref="S158Part100ExchangeSetRules"/>), its S-101
    /// cells against S-158:101 and its datasets against each other (S-158:98),
    /// and maps failures to the shared findings exit code.
    /// </summary>
    private static int VerifyExchangeSet(Settings settings, ExchangeSetLocation location, OutputFormat format, ReportOutput output)
    {
        var trustedRoots = new List<X509Certificate2>();
        try
        {
            foreach (var trustRoot in settings.TrustRoots)
                trustedRoots.AddRange(SchemeAdministratorRoots.LoadFile(trustRoot));

            using var keys = ProtectedDataKeys.Load(settings);
            using var source = location.Open();
            var (result, report) = CheckExchangeSetAsync(source, location, trustedRoots, keys).GetAwaiter().GetResult();

            string[] patterns = [];
            if (settings.Suppress is not null)
                TryParseSuppressPatterns(settings.Suppress, out patterns);

            if (format == OutputFormat.Json)
            {
                var validation = BuildValidatePayload(new SpecRef("S-100", default), report, patterns, out var counts);
                return Math.Max(
                    EmitVerifyJson(output, result ?? NotVerified, settings.Strict, validation: validation, catalogueRead: result is not null),
                    ExitCodeFor(counts, settings.Strict));
            }

            var exit = 0;
            if (result is null)
            {
                output.Console.MarkupLine("[red]Not verified[/] — the exchange catalogue can't be read.");
                exit = FindingsExitCode;
            }
            else
            {
                exit = EmitVerifyText(output.Console, result, location.Kind, settings.Strict, trustRootsGiven: trustedRoots.Count > 0);
            }

            output.Console.WriteLine();
            return Math.Max(exit, EmitText(output.Console, "S-100 exchange set", report, settings.Strict, patterns));
        }
        catch (Exception ex)
        {
            ReportException(output, "Error", ex, format, settings.Debug);
            return 1;
        }
        finally
        {
            foreach (var root in trustedRoots)
                root.Dispose();
        }
    }

    private static readonly ExchangeSetVerificationResult NotVerified = new() { FileResults = [] };

    /// <summary>
    /// Verifies and checks the exchange set in <paramref name="source"/>. The
    /// verification is <see langword="null"/> when its catalogue can't be read,
    /// which the report says why.
    /// </summary>
    private static async Task<(ExchangeSetVerificationResult? Verification, ValidationReport Report)> CheckExchangeSetAsync(
        IAssetSource source, ExchangeSetLocation location, IReadOnlyList<X509Certificate2> trustedRoots, ProtectedDataKeys? keys)
    {
        ExchangeSet exchangeSet;
        try
        {
            exchangeSet = await ExchangeSet.OpenAsync(source, location.CatalogueName);
        }
        catch (Exception ex) when (ex is XmlException or FormatException or ArgumentException)
        {
            var unread = await ExchangeSetValidationView.ReadAsync(
                source, location.CatalogueName, new ExchangeSetValidationOptions { RootFolderName = location.FolderName });
            return (null, S158Part100ExchangeSetRules.Default.Run(unread));
        }

        // A protected dataset is signed over its unencrypted bytes (S-100 Part 15
        // §15-8.9), and its content is checked decrypted. The files are still
        // verified as stored.
        var setKeys = keys?.For(source, exchangeSet.Catalogue);
        if (setKeys?.PermitRejected is { } rejected)
            CliLog.Warn(LogCategories.Datasets, rejected);
        var provider = setKeys?.Provider;
        if (provider is not null)
        {
            exchangeSet = new ExchangeSet(
                new DecryptingAssetSource(source, provider, exchangeSet.Catalogue, ownsInner: false), exchangeSet.Catalogue);
        }

        var verifier = provider is null ? new ExchangeSetVerifier() : new ExchangeSetVerifier(new Part15SignatureContentResolver(provider));
        var result = await verifier.VerifyAsync(
            source,
            exchangeSet.Catalogue,
            new TrustAnchorOptions { TrustedRoots = trustedRoots, AllowUntrustedCertificates = true });

        // The signature checks read the verification; nothing is verified twice.
        var view = await ExchangeSetValidationView.ReadAsync(source, location.CatalogueName, new ExchangeSetValidationOptions
        {
            RootFolderName = location.FolderName,
            Verification = result,
            HasTrustedRoots = trustedRoots.Count > 0,
            DatasetFacts = await ExchangeSetDatasetFactsReader.ReadAsync(exchangeSet),
        });
        var report = S158Part100ExchangeSetRules.Default.Run(view);

        // The S-101 cells are then checked against S-158:101 with their
        // updates, catalogue metadata and support files.
        var cells = await S101ExchangeSetValidation.ReadAsync(exchangeSet);
        var reports = new List<ValidationReport>();
        if (cells.Count > 0)
        {
            using var featureCatalogues = new FeatureCatalogueManager(Specification.TryOpenFeatureCatalogue);
            var cellReport = S101ExchangeSetValidation.Validate(cells, featureCatalogues);
            report = S158Part100ExchangeSetRules.WithoutRepeats(report, cellReport);
            reports.Add(cellReport);
        }

        // Last, the datasets are checked against each other (S-158:98).
        reports.Insert(0, report);
        reports.Add(S158Part98ExchangeSetRules.Default.Run(view));
        var transforms = new ProjNetCrsTransformFactory();
        reports.Add(S158Part98Rules.Default.Run(
            await InteroperabilityDatasetSet.ReadAsync(exchangeSet, transforms, cells),
            new ValidationContext { CrsTransformFactory = transforms }));
        return (result, ValidationReport.Combine(reports));
    }

    /// <summary>
    /// Checks an S-57 / S-63 exchange set (<c>CATALOG.031</c>): integrity
    /// verification by the upstream S-57 verifier, mapped onto the same result
    /// model as the S-100 path, then the IHO S-58 Ed 8.0.0 checks: the §3.3
    /// exchange-set checks and the per-cell pack on every base cell with its
    /// updates applied (<see cref="S58Rules.ValidateExchangeSet(string, ValidationContext?)"/>).
    /// </summary>
    private static int VerifyS57ExchangeSet(Settings settings, OutputFormat format, ReportOutput output)
    {
        try
        {
            var root = ExchangeSetInput.ResolveS57Root(settings.DatasetPath);

            var result = S57ExchangeSetVerification
                .VerifyAsync(root)
                .GetAwaiter()
                .GetResult();
            var report = S58Rules.ValidateExchangeSet(root);

            string[] patterns = [];
            if (settings.Suppress is not null)
                TryParseSuppressPatterns(settings.Suppress, out patterns);

            if (format == OutputFormat.Json)
            {
                var validation = BuildValidatePayload(new SpecRef("S-57", default), report, patterns, out var counts);
                var verifyExit = EmitVerifyJson(output, result, settings.Strict, product: "S-57", validation);
                return Math.Max(verifyExit, ExitCodeFor(counts, settings.Strict));
            }

            var exit = EmitVerifyText(output.Console, result, "S-57 folder", settings.Strict);
            output.Console.WriteLine();
            return Math.Max(exit, EmitText(output.Console, "S-57 exchange set", report, settings.Strict, patterns));
        }
        catch (Exception ex)
        {
            ReportException(output, "Error", ex, format, settings.Debug);
            return 1;
        }
    }

    /// <summary>
    /// A file fails verification when its signature is invalid/untrusted or its
    /// checksum mismatches / the file is missing. With <paramref name="strict"/>,
    /// an unsigned file or a file with no declared checksum also fails.
    /// </summary>
    private static bool FileFailed(FileVerificationResult file, bool strict)
    {
        var signatureFailed = file.Outcome switch
        {
            VerificationOutcome.SignatureInvalid => true,
            VerificationOutcome.CertificateUntrusted => true,
            VerificationOutcome.CertificateExpired => true,
            VerificationOutcome.CertificateNotFound => true,
            VerificationOutcome.FileMissing => true,
            VerificationOutcome.Error => true,
            VerificationOutcome.NotSigned => strict,
            VerificationOutcome.SignatureValidUntrusted => strict,
            VerificationOutcome.SignatureNotChecked => strict,
            _ => false,
        };

        var checksumFailed = file.ChecksumOutcome switch
        {
            VerificationOutcome.ChecksumMismatch => true,
            VerificationOutcome.FileMissing => true,
            VerificationOutcome.Error => true,
            VerificationOutcome.NoChecksum => strict,
            _ => false,
        };

        return signatureFailed || checksumFailed;
    }

    private static int EmitVerifyText(IAnsiConsole console, ExchangeSetVerificationResult result, string kind, bool strict, bool trustRootsGiven = false)
    {
        if (result.FileResults.Count == 0)
        {
            console.MarkupLine("[grey]Exchange set declares no files to verify.[/]");
            return 0;
        }

        var table = new Table().Border(TableBorder.Rounded);
        table.AddColumn("File");
        table.AddColumn("Signature");
        table.AddColumn("Checksum");
        table.AddColumn("SHA-256");
        table.AddColumn("Detail");

        foreach (var file in result.FileResults)
        {
            table.AddRow(
                Markup.Escape(file.FileName),
                OutcomeMarkup(file.Outcome, FileFailed(file, strict)),
                OutcomeMarkup(file.ChecksumOutcome, FileFailed(file, strict)),
                Markup.Escape(ShortDigest(file.ComputedSha256)),
                Markup.Escape(file.Detail ?? string.Empty));
        }

        console.Write(table);

        int failed = result.FileResults.Count(f => FileFailed(f, strict));
        console.MarkupLineInterpolated(
            $"[grey]{result.FileResults.Count} file(s) in {kind}; integrity {(result.IntegrityVerified ? "intact" : "compromised")}; signatures {SignatureSummary(result)}.[/]");

        if (failed == 0 && result.SignaturesNotChecked)
        {
            console.MarkupLine(
                "[green]Integrity verified[/] — signatures weren't checked: S-63 signature checking isn't supported yet.");
            return 0;
        }

        if (failed == 0 && result.HasUnverifiedSigners)
        {
            console.MarkupLine(
                "[yellow]Signer not verified[/] — signatures match the content, but no signer chains to a trusted Scheme Administrator.");
            if (!trustRootsGiven)
                console.MarkupLine("[grey]Pass --trust-root with the Scheme Administrator's root certificate to verify signers.[/]");
            return 0;
        }

        if (failed == 0)
        {
            console.MarkupLine("[green]Verified[/] — no verification failures.");
            return 0;
        }

        console.MarkupLineInterpolated($"[red]{failed} file(s) failed verification.[/]");
        return FindingsExitCode;
    }

    private static int EmitVerifyJson(
        ReportOutput output, ExchangeSetVerificationResult result, bool strict, string product = "S-100", ValidatePayload? validation = null, bool catalogueRead = true)
    {
        int failed = result.FileResults.Count(f => FileFailed(f, strict));

        var payload = new VerifyPayload(
            Kind: "exchange-set",
            Product: product,
            FileCount: result.FileResults.Count,
            IntegrityVerified: result.IntegrityVerified,
            HasChecksumMismatches: result.HasChecksumMismatches,
            HasMissingFiles: result.HasMissingFiles,
            IsUnsigned: result.FileResults.Count > 0 && result.IsUnsigned,
            HasUnverifiedSigners: result.HasUnverifiedSigners,
            SignaturesNotChecked: result.SignaturesNotChecked,
            Valid: failed == 0 && catalogueRead,
            FailedCount: failed,
            Files: result.FileResults
                .Select(f => new VerifyFilePayload(
                    FileName: f.FileName,
                    SignatureOutcome: f.Outcome.ToString(),
                    ChecksumOutcome: f.ChecksumOutcome.ToString(),
                    ComputedSha256: f.ComputedSha256,
                    Detail: f.Detail,
                    Failed: FileFailed(f, strict),
                    Signatures: f.SignatureResults
                        .Select(signature => new VerifySignaturePayload(
                            Id: signature.Id,
                            Kind: signature.Kind.ToString(),
                            Outcome: signature.Outcome.ToString(),
                            FailureReason: signature.FailureReason.ToString(),
                            Detail: signature.Detail))
                        .ToArray()))
                .ToArray(),
            Validation: validation);

        output.Json.WriteLine(JsonSerializer.Serialize(payload, Json.VerifyPayload));
        return failed == 0 && catalogueRead ? 0 : FindingsExitCode;
    }

    private static string SignatureSummary(ExchangeSetVerificationResult result)
    {
        if (result.SignaturesNotChecked)
            return "not checked (S-63 signatures aren't supported yet)";
        if (result.FileResults.Any(f => f.Outcome != VerificationOutcome.Withdrawn) && result.IsUnsigned)
            return "unsigned";
        if (result.AllValid)
            return "all valid";
        return result.AllSignaturesIntact && result.HasUnverifiedSigners
            ? "intact, signers not verified"
            : "see table";
    }

    private static string ShortDigest(string? hex) =>
        string.IsNullOrEmpty(hex) ? "—" : hex[..Math.Min(12, hex.Length)];

    private static string OutcomeMarkup(VerificationOutcome outcome, bool failed)
    {
        var colour = outcome switch
        {
            VerificationOutcome.Ok => "green",
            VerificationOutcome.NotSigned or VerificationOutcome.NoChecksum or VerificationOutcome.SignatureNotChecked
                => failed ? "yellow" : "grey",
            VerificationOutcome.SignatureValidUntrusted => failed ? "red" : "yellow",
            VerificationOutcome.Withdrawn => "grey",
            _ => "red",
        };
        return $"[{colour}]{outcome}[/]";
    }

    private static int EmitText(IAnsiConsole console, string subject, ValidationReport? report, bool strict, IReadOnlyList<string> suppressPatterns)
    {
        if (report is null)
        {
            console.MarkupLineInterpolated(
                $"[grey]No validation rules are available for[/] {subject}.");
            return 0;
        }

        var (kept, suppressedCount) = Partition(report, suppressPatterns);

        if (kept.Count == 0)
        {
            var suffix = suppressedCount > 0
                ? $" ([grey]{report.RulesEvaluated} rule(s) evaluated; {suppressedCount} finding(s) suppressed[/])"
                : $" ([grey]{report.RulesEvaluated} rule(s) evaluated, no findings[/])";
            // suffix is markup, so build the line with MarkupLine; an
            // interpolated argument would be escaped and print literally (#762).
            console.MarkupLine($"[green]Valid[/] — {Markup.Escape(subject)}{suffix}");
            WriteNotChecked(console, report, suppressPatterns);
            return 0;
        }

        var table = new Table().Border(TableBorder.Rounded);
        // An exchange set's findings come from more than one file: say which.
        bool manyDatasets = kept.Any(f => f.RelatedDatasets.Count > 0) || kept.Select(f => f.DatasetId).Distinct().Skip(1).Any();
        table.AddColumn("Severity");
        table.AddColumn("Rule");
        if (manyDatasets)
            table.AddColumn("File");
        table.AddColumn("Message");
        table.AddColumn("Location");
        bool anyExpected = kept.Any(f => f.IsExpected);
        if (anyExpected)
            table.AddColumn("Expected by");

        foreach (var finding in kept)
        {
            var cells = new List<string> { SeverityMarkup(finding), Markup.Escape(finding.RuleId) };
            if (manyDatasets)
                cells.Add(Markup.Escape(string.Join('\n', finding.RelatedDatasets.Select(r => r.DatasetId).Prepend(finding.DatasetId ?? string.Empty).Distinct())));
            cells.Add(Markup.Escape(finding.Message));
            cells.Add(Markup.Escape(FormatLocation(finding)));
            if (anyExpected)
                cells.Add(Markup.Escape(finding.ExpectedBy ?? string.Empty));
            table.AddRow(cells.ToArray());
        }

        console.Write(table);

        var counts = ValidationCounts.Count(kept);
        int rulesWithFindings = kept.Select(f => f.RuleId).Distinct().Count();

        console.MarkupLineInterpolated(
            $"[grey]{report.RulesEvaluated} rule(s) evaluated, {rulesWithFindings} with findings:[/] [maroon]{counts.Critical} critical[/], [red]{counts.Error} error(s)[/], [yellow]{counts.Warning} warning(s)[/], [blue]{counts.Info} info[/], [grey]{counts.Expected} expected[/].");

        if (suppressedCount > 0)
            console.MarkupLineInterpolated(
                $"[grey]{suppressedCount} finding(s) suppressed via --suppress {Markup.Escape(string.Join(",", suppressPatterns))}.[/]");

        WriteNotChecked(console, report, suppressPatterns);
        return ExitCodeFor(counts, strict);
    }

    private static int EmitJson(
        ReportOutput output, SpecRef spec, ValidationReport? report, bool strict, IReadOnlyList<string> suppressPatterns)
    {
        var payload = BuildValidatePayload(spec, report, suppressPatterns, out var counts);
        output.Json.WriteLine(JsonSerializer.Serialize(payload, Json.ValidatePayload));
        return report is null ? 0 : ExitCodeFor(counts, strict);
    }

    private static ValidatePayload BuildValidatePayload(
        SpecRef spec, ValidationReport? report, IReadOnlyList<string> suppressPatterns, out ValidationCounts counts)
    {
        IReadOnlyList<ValidationFinding> kept = report is null
            ? []
            : Partition(report, suppressPatterns).Kept;
        int suppressedCount = report is null ? 0 : report.Findings.Count - kept.Count;
        counts = ValidationCounts.Count(kept);

        return new ValidatePayload(
            Specification: spec.Name,
            Edition: spec.Edition.ToString(),
            RulesAvailable: report is not null,
            RulesEvaluated: report?.RulesEvaluated ?? 0,
            RulesWithFindings: kept.Select(f => f.RuleId).Distinct().Count(),
            Valid: report is null || counts.Unexpected == 0,
            Counts: new CountsPayload(counts.Critical, counts.Error, counts.Warning, counts.Info, counts.Expected),
            SuppressedPatterns: suppressPatterns.Count > 0 ? suppressPatterns.ToArray() : null,
            SuppressedCount: suppressedCount,
            Findings: kept
                .Select(f => new FindingPayload(
                    RuleId: f.RuleId,
                    Severity: f.Severity.ToString(),
                    Message: f.Message,
                    ExpectedBy: f.ExpectedBy,
                    DatasetId: f.DatasetId,
                    RelatedFeatureId: f.RelatedFeatureId,
                    Point: f.Point is { } p ? new PointPayload(p.Latitude, p.Longitude) : null,
                    BoundingBox: f.BoundingBox is { } b
                        ? new BoxPayload(b.SouthLatitude, b.WestLongitude, b.NorthLatitude, b.EastLongitude)
                        : null,
                    RelatedDatasets: f.RelatedDatasets.Count == 0
                        ? null
                        : [.. f.RelatedDatasets.Select(r => new RelatedDatasetPayload(r.DatasetId, r.FeatureId))]))
                .ToArray(),
            NotChecked: report is null
                ? []
                : [.. KeptNotChecked(report, suppressPatterns).Select(n => new NotCheckedPayload(n.RuleId, n.Reason, n.DatasetIds))],
            Datasets: null);
    }

    /// <summary>
    /// Splits a report's findings into the set kept after applying the
    /// <paramref name="suppressPatterns"/> and the count that were suppressed.
    /// A finding is suppressed when its <see cref="ValidationFinding.RuleId"/>
    /// matches any pattern (see <see cref="IsSuppressed"/>).
    /// </summary>
    private static (IReadOnlyList<ValidationFinding> Kept, int Suppressed) Partition(
        ValidationReport report, IReadOnlyList<string> suppressPatterns)
    {
        if (report.Findings.Count == 0)
            return ([], 0);

        if (suppressPatterns.Count == 0)
            return (report.Findings, 0);

        var kept = report.Findings.Where(f => !IsSuppressed(f.RuleId, suppressPatterns)).ToArray();
        return (kept, report.Findings.Count - kept.Length);
    }

    /// <summary>
    /// Maps the retained findings' counts to the command's exit code:
    /// <see cref="FindingsExitCode"/> when an unexpected Critical or Error
    /// finding (or, with <paramref name="strict"/>, a Warning) is present;
    /// otherwise 0. Expected findings (<see cref="ValidationFinding.ExpectedBy"/>)
    /// and Info findings never fail.
    /// </summary>
    internal static int ExitCodeFor(ValidationCounts counts, bool strict) =>
        counts.Fails(strict) ? FindingsExitCode : 0;

    private static string FormatLocation(ValidationFinding finding)
    {
        if (finding.RelatedFeatureId is { Length: > 0 } id)
            return id;
        if (finding.Point is { } p)
            return string.Format(CultureInfo.InvariantCulture, "{0:0.#####}, {1:0.#####}", p.Latitude, p.Longitude);
        if (finding.BoundingBox is { } b)
            return string.Format(
                CultureInfo.InvariantCulture,
                "[{0:0.###}, {1:0.###} – {2:0.###}, {3:0.###}]",
                b.SouthLatitude, b.WestLongitude, b.NorthLatitude, b.EastLongitude);
        return string.Empty;
    }

    private static string SeverityMarkup(ValidationFinding finding)
    {
        var label = finding.Severity switch
        {
            ValidationSeverity.Critical => "[maroon]critical[/]",
            ValidationSeverity.Error => "[red]error[/]",
            ValidationSeverity.Warning => "[yellow]warning[/]",
            _ => "[blue]info[/]",
        };
        return finding.IsExpected ? $"{label} [grey](expected)[/]" : label;
    }

    private static void ReportException(
        ReportOutput output, string label, Exception ex, OutputFormat format, bool debug, bool warning = false)
    {
        if (format == OutputFormat.Json)
        {
            EmitJsonError(output, label.ToLowerInvariant().Replace(' ', '-'), CodedError.From(ex).ToString());
            return;
        }

        var colour = warning ? "yellow" : "red";
        output.Console.MarkupLineInterpolated($"[{colour}]{label}:[/] {CodedError.From(ex)}");
        if (debug)
            output.Console.WriteException(ex);
    }

    private static void EmitJsonError(ReportOutput output, string error, string message) =>
        output.Json.WriteLine(JsonSerializer.Serialize(new ErrorPayload(error, message), Json.ErrorPayload));

    // --format json output: indented, camelCase, nulls omitted, written through
    // source-generated metadata (issue #764).
    private static readonly PayloadJsonContext Json = new(new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    });

    private sealed record VerifyPayload(
        string Kind,
        string Product,
        int FileCount,
        bool IntegrityVerified,
        bool HasChecksumMismatches,
        bool HasMissingFiles,
        bool IsUnsigned,
        bool HasUnverifiedSigners,
        bool SignaturesNotChecked,
        bool Valid,
        int FailedCount,
        IReadOnlyList<VerifyFilePayload> Files,
        ValidatePayload? Validation);

    private sealed record VerifyFilePayload(
        string FileName,
        string SignatureOutcome,
        string ChecksumOutcome,
        string? ComputedSha256,
        string? Detail,
        bool Failed,
        IReadOnlyList<VerifySignaturePayload> Signatures);

    private sealed record VerifySignaturePayload(string Id, string Kind, string Outcome, string FailureReason, string? Detail);

    private sealed record ValidatePayload(
        string Specification,
        string? Edition,
        bool RulesAvailable,
        int RulesEvaluated,
        int RulesWithFindings,
        bool Valid,
        CountsPayload Counts,
        string[]? SuppressedPatterns,
        int SuppressedCount,
        IReadOnlyList<FindingPayload> Findings,
        IReadOnlyList<NotCheckedPayload> NotChecked,
        IReadOnlyList<DatasetPayload>? Datasets);

    private sealed record FindingPayload(
        string RuleId,
        string Severity,
        string Message,
        string? ExpectedBy,
        string? DatasetId,
        string? RelatedFeatureId,
        PointPayload? Point,
        BoxPayload? BoundingBox,
        IReadOnlyList<RelatedDatasetPayload>? RelatedDatasets);

    private sealed record RelatedDatasetPayload(string DatasetId, string? FeatureId);

    private sealed record NotCheckedPayload(string RuleId, string Reason, IReadOnlyList<string> DatasetIds);

    private sealed record DatasetPayload(string DatasetId, string Specification, string Edition, bool RulesAvailable);

    private sealed record CountsPayload(int Critical, int Error, int Warning, int Info, int Expected);

    private sealed record PointPayload(double Latitude, double Longitude);

    private sealed record BoxPayload(double SouthLatitude, double WestLongitude, double NorthLatitude, double EastLongitude);

    private sealed record ErrorPayload(string Error, string Message);

    [System.Text.Json.Serialization.JsonSerializable(typeof(VerifyPayload))]
    [System.Text.Json.Serialization.JsonSerializable(typeof(ValidatePayload))]
    [System.Text.Json.Serialization.JsonSerializable(typeof(ErrorPayload))]
    [System.Text.Json.Serialization.JsonSerializable(typeof(CheckListPayload))]
    private sealed partial class PayloadJsonContext : System.Text.Json.Serialization.JsonSerializerContext;

    /// <summary>
    /// Where the report goes: standard output by default, or the
    /// <c>--output</c> file, in either format (issue #1910).
    /// </summary>
    private sealed class ReportOutput : IDisposable
    {
        private readonly StreamWriter? _file;

        private ReportOutput(IAnsiConsole console, TextWriter json, StreamWriter? file)
        {
            Console = console;
            Json = json;
            _file = file;
        }

        /// <summary>The console a text report is written through.</summary>
        public IAnsiConsole Console { get; }

        /// <summary>The writer a JSON report is written to.</summary>
        public TextWriter Json { get; }

        /// <summary>
        /// Opens the report destination: standard output when <paramref name="path"/>
        /// is <see langword="null"/>, otherwise the file at <paramref name="path"/>,
        /// created (with any missing parent folders) or overwritten. A file report
        /// is UTF-8 plain text without ANSI colours.
        /// </summary>
        public static ReportOutput Open(string? path)
        {
            if (path is null)
                return new ReportOutput(AnsiConsole.Console, System.Console.Out, file: null);

            var fullPath = Path.GetFullPath(path);
            if (Path.GetDirectoryName(fullPath) is { Length: > 0 } directory)
                Directory.CreateDirectory(directory);

            var file = new StreamWriter(fullPath, append: false, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            var console = AnsiConsole.Create(new AnsiConsoleSettings
            {
                Ansi = AnsiSupport.No,
                ColorSystem = ColorSystemSupport.NoColors,
                Interactive = InteractionSupport.No,
                Out = new AnsiConsoleOutput(file),
            });
            return new ReportOutput(CliConsoleWidth.Ensure(console), file, file);
        }

        public void Dispose() => _file?.Dispose();
    }

    private enum OutputFormat
    {
        Text,
        Json,
    }

    private static bool TryParseFormat(string value, out OutputFormat format)
    {
        switch (value.Trim().ToLowerInvariant())
        {
            case "text": format = OutputFormat.Text; return true;
            case "json": format = OutputFormat.Json; return true;
            default: format = OutputFormat.Text; return false;
        }
    }

    /// <summary>
    /// Parses the <c>--suppress</c> value (a comma-separated list of rule ids
    /// or glob patterns) into its constituent patterns. Empty tokens are
    /// dropped; returns <see langword="false"/> when no non-empty pattern
    /// remains so the command can reject a value such as <c>","</c>.
    /// </summary>
    internal static bool TryParseSuppressPatterns(string value, out string[] patterns)
    {
        patterns = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return patterns.Length > 0;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="ruleId"/> matches any
    /// of the supplied <paramref name="patterns"/> (see <see cref="RuleIdMatches"/>).
    /// </summary>
    internal static bool IsSuppressed(string ruleId, IReadOnlyList<string> patterns)
    {
        for (int i = 0; i < patterns.Count; i++)
        {
            if (RuleIdMatches(ruleId, patterns[i]))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Case-insensitive glob match of a rule id against a single pattern. The
    /// only wildcard is <c>*</c>, which matches any run of characters
    /// (including none); every other character must match literally. A pattern
    /// with no wildcard therefore behaves as an exact, case-insensitive rule-id
    /// match (e.g. <c>S158-101-101_1251</c>), while <c>S158-100-*</c> or
    /// <c>*-PROJ-UNSUPPORTED</c> match a whole class of rules.
    /// </summary>
    internal static bool RuleIdMatches(string ruleId, string pattern)
    {
        var regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*") + "$";
        return Regex.IsMatch(ruleId, regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
