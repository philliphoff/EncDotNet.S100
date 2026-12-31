using System.ComponentModel;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using EncDotNet.S100.Cli.Infrastructure.Logging;
using EncDotNet.S100.Core;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.ExchangeSets.Protection;
using Spectre.Console;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Cli.Infrastructure;

/// <summary>
/// The options that open data-protected datasets (S-100 Edition 5.2.1 Part 15):
/// the permits, and the systems they were issued to. Every secret is named by
/// file or environment variable, never given as an argument, where a process
/// listing or the shell's history would show it.
/// </summary>
internal interface IProtectedDataOptions
{
    /// <summary>Permit files, or folders that hold one.</summary>
    string[] Permits { get; }

    /// <summary>Files that each hold a system's hardware ID.</summary>
    string[] HardwareIdFiles { get; }

    /// <summary>A file that holds a user permit, read with <see cref="ManufacturerKeyFile"/>.</summary>
    string? UserPermitFile { get; }

    /// <summary>A file that holds the manufacturer key (<c>M_KEY</c>) of <see cref="UserPermitFile"/>.</summary>
    string? ManufacturerKeyFile { get; }

    /// <summary>Scheme Administrator certificates to trust besides the IHO's.</summary>
    string[] TrustRoots { get; }
}

/// <summary>Settings of a command that opens exchange sets, with the <see cref="IProtectedDataOptions"/>.</summary>
internal abstract class ProtectedDataSettings : CliSettings, IProtectedDataOptions
{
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
    [Description("Trust a Scheme Administrator root certificate (DER or PEM file; repeatable) when authenticating permits, besides the IHO's, which is built in. Check its SHA-256 fingerprint against the one its Scheme Administrator publishes.")]
    public string[] TrustRoots { get; init; } = [];
}

/// <summary>The names and checks of the <see cref="IProtectedDataOptions"/>.</summary>
internal static class ProtectedDataOptions
{
    /// <summary>The environment variable that can hold the hardware ID instead of a file.</summary>
    public const string HardwareIdVariable = "S100_HARDWARE_ID";

    public const string PermitTemplate = "--permit <PATH>";
    public const string PermitDescription =
        "A permit for data-protected (encrypted, S-100 Part 15) datasets: a PERMIT.XML with its PERMIT.SIGN beside it, or the folder that holds them (repeatable). A permit inside the exchange set is found without it. Needs a hardware ID.";

    public const string HardwareIdTemplate = "--hardware-id-file <PATH>";
    public const string HardwareIdDescription =
        "Open data-protected datasets with the hardware ID in this file: 32 hexadecimal digits (repeatable, for several systems). The " + HardwareIdVariable + " environment variable can hold one instead; it's read when no file is given.";

    public const string UserPermitTemplate = "--user-permit-file <PATH>";
    public const string UserPermitDescription =
        "A file that holds the system's user permit (46 characters), to recover its hardware ID with --manufacturer-key-file.";

    public const string ManufacturerKeyTemplate = "--manufacturer-key-file <PATH>";
    public const string ManufacturerKeyDescription =
        "A file that holds the manufacturer key (M_KEY) of --user-permit-file: 32 hexadecimal digits.";

    public const string TrustRootTemplate = "--trust-root <PATH>";

    /// <summary>Checks that the options belong together and that the files they name exist, without reading them.</summary>
    /// <param name="options">The options.</param>
    /// <param name="environment">Environment lookup; <see langword="null"/> for the process's.</param>
    public static ValidationResult Validate(IProtectedDataOptions options, Func<string, string?>? environment = null)
    {
        if (options.UserPermitFile is null != options.ManufacturerKeyFile is null)
            return ValidationResult.Error("--user-permit-file and --manufacturer-key-file must be given together.");
        if (options.Permits.Length > 0 && !NamesSystem(options, environment ?? Environment.GetEnvironmentVariable))
        {
            return ValidationResult.Error(
                $"--permit needs --hardware-id-file, --user-permit-file with --manufacturer-key-file, or the {HardwareIdVariable} environment variable.");
        }

        foreach (var permit in options.Permits)
        {
            if (!File.Exists(permit) && !Directory.Exists(permit))
                return ValidationResult.Error($"Permit not found: {permit}");
        }

        foreach (var file in options.HardwareIdFiles)
        {
            if (!File.Exists(file))
                return ValidationResult.Error($"Hardware ID file not found: {file}");
        }

        if (options.UserPermitFile is { } userPermit && !File.Exists(userPermit))
            return ValidationResult.Error($"User permit file not found: {userPermit}");
        if (options.ManufacturerKeyFile is { } key && !File.Exists(key))
            return ValidationResult.Error($"Manufacturer key file not found: {key}");
        foreach (var root in options.TrustRoots)
        {
            if (!File.Exists(root))
                return ValidationResult.Error($"Trust root not found: {root}");
        }

        return ValidationResult.Success();
    }

    /// <summary>Whether the options, or the environment, name a system to open protected datasets as.</summary>
    internal static bool NamesSystem(IProtectedDataOptions options, Func<string, string?> environment) =>
        options.HardwareIdFiles.Length > 0 || options.UserPermitFile is not null
            || !string.IsNullOrWhiteSpace(environment(HardwareIdVariable));

    /// <summary>
    /// Every file the options name, so a renewed permit or a changed key is
    /// seen as a change to the data (<c>tiles serve</c> reloads on one).
    /// </summary>
    public static IEnumerable<string> Files(IProtectedDataOptions options)
    {
        foreach (var permit in options.Permits)
        {
            var file = PermitPath(permit);
            yield return file;
            yield return SignaturePath(file);
        }

        foreach (var file in options.HardwareIdFiles)
            yield return file;
        if (options.UserPermitFile is { } userPermit)
            yield return userPermit;
        if (options.ManufacturerKeyFile is { } key)
            yield return key;
        foreach (var root in options.TrustRoots)
            yield return root;
    }

    /// <summary>The permit file a <c>--permit</c> value names.</summary>
    internal static string PermitPath(string permit) =>
        Directory.Exists(permit) ? Beside(permit, PermitFileWriter.PermitFileName) : permit;

    /// <summary>The signature beside a permit file (<c>PERMIT.SIGN</c>, §15-7.4.5).</summary>
    internal static string SignaturePath(string permitFile) =>
        Beside(
            Path.GetDirectoryName(Path.GetFullPath(permitFile))!,
            Path.ChangeExtension(Path.GetFileName(permitFile), Path.GetExtension(PermitFileWriter.SignatureFileName)));

    private static string Beside(string folder, string name)
    {
        using var source = FileSystemAssetSource.Create(folder);
        return Path.Combine(folder, source.FindPathIgnoringCase(name) ?? name);
    }
}

/// <summary>
/// The permit, hardware ID, key or trust root of an
/// <see cref="IProtectedDataOptions"/> can't be used. The message names the file
/// and never what's in it.
/// </summary>
internal sealed class ProtectedDataException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The systems and authenticated permits a command opens data-protected
/// datasets with (S-100 Edition 5.2.1 Part 15 §15-7).
/// </summary>
/// <remarks>
/// A permit's keys are used only once its <c>PERMIT.SIGN</c> verifies against a
/// trusted Scheme Administrator (§15-7.4.5): the IHO's, or one of
/// <c>--trust-root</c>. Datasets are decrypted in memory and never written to
/// disk.
/// </remarks>
internal sealed class ProtectedDataKeys : IDisposable
{
    private readonly IReadOnlyList<DataClientSystem> _systems;
    private readonly IReadOnlyList<X509Certificate2> _roots;
    private readonly IReadOnlyList<PermitFile> _permits;

    private ProtectedDataKeys(
        IReadOnlyList<DataClientSystem> systems, IReadOnlyList<X509Certificate2> roots, IReadOnlyList<PermitFile> permits)
    {
        _systems = systems;
        _roots = roots;
        _permits = permits;
    }

    /// <summary>
    /// Reads the systems and authenticates the permits that <paramref name="options"/> name.
    /// </summary>
    /// <param name="options">The options.</param>
    /// <param name="environment">Environment lookup; <see langword="null"/> for the process's.</param>
    /// <returns>The keys, or <see langword="null"/> when no system is named, so protected datasets stay closed.</returns>
    /// <exception cref="ProtectedDataException">A file can't be read or holds no valid value, or a permit isn't authentic.</exception>
    public static ProtectedDataKeys? Load(IProtectedDataOptions options, Func<string, string?>? environment = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        environment ??= Environment.GetEnvironmentVariable;
        if (!ProtectedDataOptions.NamesSystem(options, environment))
            return null;

        var systems = ReadSystems(options, environment);
        var roots = new List<X509Certificate2>();
        try
        {
            roots.Add(SchemeAdministratorRoots.LoadIhoRoot());
            foreach (var root in options.TrustRoots)
                roots.AddRange(SchemeAdministratorRoots.LoadFile(root));

            var permits = new List<PermitFile>();
            foreach (var permit in options.Permits)
                permits.Add(ReadPermit(ProtectedDataOptions.PermitPath(permit), roots));
            return new ProtectedDataKeys(systems, roots, permits);
        }
        catch
        {
            roots.ForEach(r => r.Dispose());
            throw;
        }
    }

    /// <summary>
    /// The keys for one exchange set, from the permits given and the set's own
    /// <c>PERMIT.XML</c>, if it has one that authenticates.
    /// </summary>
    /// <param name="source">The exchange set's files, as stored.</param>
    /// <param name="catalogue">Its catalogue.</param>
    public ExchangeSetKeys For(IAssetSource source, ExchangeCatalogue catalogue)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(catalogue);

        var permits = _permits;
        string? rejected = null;
        if (PermitSignatureVerifier.AuthenticateExchangeSetAsync(source, new TrustAnchorOptions { TrustedRoots = _roots })
            .GetAwaiter().GetResult() is { } result)
        {
            if (result.PermitFile is { } own)
                permits = [.. _permits, own];
            else
                rejected = $"{CodeOf(result)}: The exchange set's {PermitFileWriter.PermitFileName} was rejected: {Reason(result)}";
        }

        return new ExchangeSetKeys(new PermitKeyProvider(new PermitStore(_systems, permits), catalogue), rejected);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var root in _roots)
            root.Dispose();
    }

    private static List<DataClientSystem> ReadSystems(IProtectedDataOptions options, Func<string, string?> environment)
    {
        var systems = new List<DataClientSystem>();
        foreach (var file in options.HardwareIdFiles)
            systems.Add(new DataClientSystem(ParseHardwareId(ReadValue(file, "hardware ID"), $"'{file}'")));

        if (options.UserPermitFile is { } userPermitFile && options.ManufacturerKeyFile is { } keyFile)
        {
            UserPermit userPermit;
            try
            {
                userPermit = UserPermit.Parse(ReadValue(userPermitFile, "user permit"));
            }
            catch (FormatException ex)
            {
                throw new ProtectedDataException($"'{userPermitFile}' doesn't hold a valid user permit: {ex.Message}", ex);
            }

            byte[] key;
            try
            {
                key = Convert.FromHexString(ReadValue(keyFile, "manufacturer key"));
            }
            catch (FormatException)
            {
                key = [];
            }

            if (key.Length != S100Cipher.KeyLength)
                throw new ProtectedDataException($"'{keyFile}' doesn't hold a manufacturer key: it must be 32 hexadecimal digits.");
            systems.Add(DataClientSystem.FromUserPermit(userPermit, key));
            CryptographicOperations.ZeroMemory(key);
        }

        if (systems.Count == 0)
        {
            systems.Add(new DataClientSystem(ParseHardwareId(
                environment(ProtectedDataOptions.HardwareIdVariable)!.Trim(), $"The {ProtectedDataOptions.HardwareIdVariable} environment variable")));
        }

        return systems;
    }

    // The inner exception is left out: nothing about the value belongs in a stack trace.
    private static HardwareId ParseHardwareId(string text, string holder)
    {
        try
        {
            return HardwareId.Parse(text);
        }
        catch (FormatException)
        {
            throw new ProtectedDataException($"{holder} doesn't hold a hardware ID: it must be 32 hexadecimal digits.");
        }
    }

    private static string ReadValue(string path, string what)
    {
        try
        {
            return File.ReadAllText(path).Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ProtectedDataException($"Can't read the {what} file '{path}': {ex.Message}", ex);
        }
    }

    private static PermitFile ReadPermit(string path, IReadOnlyList<X509Certificate2> roots)
    {
        var signature = ProtectedDataOptions.SignaturePath(path);
        PermitAuthenticationResult result;
        try
        {
            result = Authenticate(
                () => File.OpenRead(path), File.Exists(signature) ? () => File.OpenRead(signature) : null, path, roots);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ProtectedDataException($"Can't read the permit '{path}': {ex.Message}", ex);
        }

        return result.PermitFile ?? throw new ProtectedDataException($"{CodeOf(result)}: The permit '{path}' was rejected: {Reason(result)}");
    }

    private static PermitAuthenticationResult Authenticate(
        Func<Stream> openPermit, Func<Stream>? openSignature, string name, IReadOnlyList<X509Certificate2> roots)
    {
        using var permit = openPermit();
        using var signature = openSignature?.Invoke();
        return PermitSignatureVerifier.AuthenticateAsync(
            permit, signature, Path.GetFileName(name), new TrustAnchorOptions { TrustedRoots = roots }).GetAwaiter().GetResult();
    }

    private static ErrorCode CodeOf(PermitAuthenticationResult result) =>
        ProtectionErrors.Of(result.Failure ?? ProtectionFailure.PermitInvalid);

    private static string Reason(PermitAuthenticationResult result)
    {
        var detail = result.Verification.Detail is { Length: > 0 } text ? text.TrimEnd('.') + "." : $"{result.Verification.Outcome}.";
        return result.Verification.Outcome == VerificationOutcome.CertificateUntrusted
            ? detail + " If you trust its Scheme Administrator, pass the certificate with --trust-root."
            : detail;
    }
}

/// <summary>The keys of one exchange set's protected datasets (<see cref="ProtectedDataKeys.For"/>).</summary>
/// <param name="Provider">Evaluates the permits and unwraps the cell keys.</param>
/// <param name="PermitRejected">Why the exchange set's own permit isn't used, or <see langword="null"/>.</param>
internal sealed record ExchangeSetKeys(PermitKeyProvider Provider, string? PermitRejected)
{
    /// <summary>Why <paramref name="datasetPath"/> can't be opened, or <see langword="null"/> when a permit allows it.</summary>
    public string? WhyClosed(string datasetPath)
    {
        var evaluation = Provider.Evaluate(datasetPath);
        if (evaluation.IsAllowed)
            return null;
        if (evaluation.Outcome == PermitEvaluationOutcome.PermitNotFound && PermitRejected is { } rejected)
            return rejected;
        var detail = evaluation.Detail ?? evaluation.Outcome.ToString();
        return evaluation.Failure is { } failure ? $"{ProtectionErrors.Of(failure)}: {detail}" : detail;
    }
}
