using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.ExchangeSets;
using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.ProtectedData;

namespace EncDotNet.S100.Viewer.ViewModels.Keys;

/// <summary>
/// Install a permit (S-100 Part 15 §15-7.4): finds <c>PERMIT.SIGN</c> beside
/// <c>PERMIT.XML</c>, authenticates it, and says who issued it and what it opens
/// before it's added. One that can't be authenticated can't be added.
/// </summary>
internal sealed class AddPermitDialogViewModel : ViewModelBase
{
    private readonly ProtectedDataKeyring _keyring;
    private readonly InstalledPermitStore _permits;
    private readonly SchemeAdministratorStore _schemeAdministrators;
    private readonly Func<Task<string?>> _pickFile;
    private readonly TimeProvider _time;
    private readonly IUrlOpener _urls;
    private string? _permitPath;
    private string? _signaturePath;
    private PermitCandidate? _candidate;
    private PermitSummary? _summary;
    private DateTimeOffset _checkedAt;

    public AddPermitDialogViewModel(
        ProtectedDataKeyring keyring,
        InstalledPermitStore permits,
        SchemeAdministratorStore schemeAdministrators,
        Func<Task<string?>> pickFile,
        TimeProvider time,
        IUrlOpener urls)
    {
        ArgumentNullException.ThrowIfNull(keyring);
        ArgumentNullException.ThrowIfNull(permits);
        ArgumentNullException.ThrowIfNull(schemeAdministrators);
        ArgumentNullException.ThrowIfNull(pickFile);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(urls);
        _keyring = keyring;
        _permits = permits;
        _schemeAdministrators = schemeAdministrators;
        _pickFile = pickFile;
        _time = time;
        _urls = urls;
        AddCommand = new RelayCommand(Add, () => CanAdd);
        CancelCommand = new RelayCommand(() => Closed?.Invoke(this, EventArgs.Empty));
        ChooseSignatureCommand = new AsyncRelayCommand(ChooseSignatureAsync);
        SchemeAdministratorsCommand = new RelayCommand(() => SchemeAdministratorsRequested?.Invoke(this, EventArgs.Empty));
    }

    /// <summary>Raised when the dialog should close.</summary>
    public event EventHandler? Closed;

    /// <summary>Raised when the user asks for the Scheme administrators tab.</summary>
    public event EventHandler? SchemeAdministratorsRequested;

    /// <summary>The files read, for example "PERMIT.XML, PERMIT.SIGN".</summary>
    public string FileNames => string.Join(", ", new[] { _permitPath, _signaturePath }.OfType<string>().Select(Path.GetFileName));

    /// <summary>What the permit says, once authenticated.</summary>
    public IReadOnlyList<KeysField> Fields { get; private set; } = [];

    public bool HasFields => Fields.Count > 0;

    /// <summary>What stops the add, or <see langword="null"/>.</summary>
    public string? Error { get; private set; }

    public bool HasError => Error is not null;

    /// <summary>The error's code with a link to its help, when the permit isn't authentic.</summary>
    public ErrorHelp? ErrorHelp { get; private set; }

    public bool HasErrorHelp => ErrorHelp is not null;

    /// <summary>A caution that doesn't stop the add, or <see langword="null"/>.</summary>
    public string? Warning { get; private set; }

    public bool HasWarning => Warning is not null && !HasError;

    /// <summary>The signature file wasn't found, so the dialog asks for it.</summary>
    public bool NeedsSignature { get; private set; }

    /// <summary>The issuer isn't trusted, so the dialog leads to where that's decided.</summary>
    public bool OffersSchemeAdministrators { get; private set; }

    public bool CanAdd => !HasError && _candidate?.Result.IsAuthenticated == true;

    public IRelayCommand AddCommand { get; }
    public IRelayCommand CancelCommand { get; }
    public IAsyncRelayCommand ChooseSignatureCommand { get; }
    public IRelayCommand SchemeAdministratorsCommand { get; }

    /// <summary>Reads a permit, given either of its two files.</summary>
    /// <param name="path">The permit, or its signature.</param>
    public async Task LoadAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var isSignature = Path.GetExtension(path).Equals(Path.GetExtension(PermitFileWriter.SignatureFileName), StringComparison.OrdinalIgnoreCase);
        _signaturePath = isSignature ? path : Beside(path, PermitFileWriter.SignatureFileName);
        _permitPath = isSignature ? Beside(path, PermitFileWriter.PermitFileName) : path;
        await CheckAsync();
    }

    private async Task ChooseSignatureAsync()
    {
        if (await _pickFile() is not { } path)
            return;
        _signaturePath = path;
        await CheckAsync();
    }

    private async Task CheckAsync()
    {
        _candidate = null;
        _summary = null;
        Fields = [];
        Error = Warning = null;
        ErrorHelp = null;
        NeedsSignature = OffersSchemeAdministrators = false;
        _checkedAt = _time.GetUtcNow();
        if (_permitPath is null)
        {
            Error = Strings.Keys_AddPermit_NoPermitFile;
        }
        else
        {
            try
            {
                _candidate = await _permits.ReadAsync(_permitPath, _signaturePath, _checkedAt, CancellationToken.None);
                Describe(_candidate);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Error = Strings.Keys_AddPermit_CannotRead;
            }
        }

        OnPropertyChanged(string.Empty);
        AddCommand.NotifyCanExecuteChanged();
    }

    private void Describe(PermitCandidate candidate)
    {
        var result = candidate.Result;
        if (result.PermitFile is { } file)
        {
            var today = DateOnly.FromDateTime(_time.GetLocalNow().DateTime);
            _summary = PermitSummary.Of(file, _keyring.Systems, _keyring.EnvironmentSystem == true, today);
            Fields = PermitText.FieldsOf(
                _summary, result.Verification.TrustedRoot is { } root ? _schemeAdministrators.Find(root)?.Name : null, today);
            if (_permits.Contains(candidate.Id))
                Error = Strings.Keys_AddPermit_Duplicate;
            else if (_summary.Addressee == PermitAddressee.Other)
                Warning = Strings.Keys_AddPermit_OtherSystem;
            else if (_summary is { NextExpiry: null, LastExpiry: { } last })
                Warning = string.Format(CultureInfo.CurrentCulture, Strings.Keys_Permit_ExpiredLine, PermitText.Date(last));
            return;
        }

        if (result.Failure is { } failure)
            ErrorHelp = new ErrorHelp(ProtectionErrors.Of(failure), _urls);
        switch (result.Verification.Outcome)
        {
            case VerificationOutcome.NotSigned:
                Error = Strings.Keys_AddPermit_NoSignature;
                NeedsSignature = true;
                break;
            case VerificationOutcome.CertificateUntrusted:
                Error = SignerOf(result.Verification) is { } signer
                    ? string.Format(CultureInfo.CurrentCulture, Strings.Keys_AddPermit_UntrustedFormat, signer)
                    : Strings.Keys_AddPermit_Untrusted;
                OffersSchemeAdministrators = true;
                break;
            case VerificationOutcome.CertificateExpired:
                Error = Strings.Keys_AddPermit_CertificateExpired;
                break;
            case VerificationOutcome.SignatureInvalid:
                Error = Strings.Keys_AddPermit_Altered;
                break;
            default:
                Error = Strings.Keys_AddPermit_NotPermit;
                break;
        }
    }

    // Whoever's certificate the signature names; nothing vouches for it yet.
    private static string? SignerOf(PermitSignatureVerificationResult verification)
    {
        if (verification.Signature is not { } signature
            || signature.Certificates.Certificates.FirstOrDefault(c => c.Id == signature.Signature.CertificateRef) is not { } entry)
            return null;
        try
        {
            using var certificate = X509CertificateLoader.LoadCertificate(entry.Value);
            return certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false) is { Length: > 0 } name ? name : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private void Add()
    {
        if (!CanAdd || _candidate is null)
            return;
        try
        {
            _permits.Add(_candidate, _summary?.DataServer ?? Path.GetFileName(_permitPath)!, _checkedAt);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Error = Strings.Keys_AddPermit_CannotSave;
            OnPropertyChanged(string.Empty);
            AddCommand.NotifyCanExecuteChanged();
            return;
        }

        Closed?.Invoke(this, EventArgs.Empty);
    }

    // Exchange sets come from systems that don't care about case.
    private static string? Beside(string path, string fileName)
    {
        try
        {
            return Path.GetDirectoryName(Path.GetFullPath(path)) is { } folder
                ? Directory.EnumerateFiles(folder).FirstOrDefault(f => Path.GetFileName(f).Equals(fileName, StringComparison.OrdinalIgnoreCase))
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
