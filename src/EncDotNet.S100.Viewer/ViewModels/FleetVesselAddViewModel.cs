using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// Compact form for adding a vessel to a managed fleet by IMO and/or MMSI,
/// with optional name, draft, and air draft.
/// </summary>
internal sealed class FleetVesselAddViewModel : ViewModelBase
{
    private readonly FleetState _fleets;
    private readonly string _fleetId;
    private string _imoText = string.Empty;
    private string _mmsiText = string.Empty;
    private string _vesselName = string.Empty;
    private string _draftText = string.Empty;
    private string _airDraftText = string.Empty;
    private string? _errorText;

    /// <summary>Creates the add-vessel form for <paramref name="fleet"/>.</summary>
    /// <param name="fleets">The fleet state.</param>
    /// <param name="fleet">The target fleet.</param>
    public FleetVesselAddViewModel(FleetState fleets, FleetDefinition fleet)
    {
        ArgumentNullException.ThrowIfNull(fleets);
        ArgumentNullException.ThrowIfNull(fleet);
        _fleets = fleets;
        _fleetId = fleet.Id;
        Title = VesselText.Format(Strings.Fleet_AddVessel_TitleFormat, fleet.Name);
        SaveCommand = new RelayCommand(Save);
        CancelCommand = new RelayCommand(() => Closed?.Invoke(this, null));
    }

    /// <summary>Raised when the form closes; carries the saved profile or <see langword="null"/> on cancel.</summary>
    public event EventHandler<VesselProfile?>? Closed;

    /// <summary>The flyout heading.</summary>
    public string Title { get; }

    /// <summary>Optional 7-digit IMO number input.</summary>
    public string ImoText
    {
        get => _imoText;
        set
        {
            if (SetProperty(ref _imoText, value ?? string.Empty))
                ErrorText = null;
        }
    }

    /// <summary>Optional 9-digit MMSI input.</summary>
    public string MmsiText
    {
        get => _mmsiText;
        set
        {
            if (SetProperty(ref _mmsiText, value ?? string.Empty))
                ErrorText = null;
        }
    }

    /// <summary>Optional vessel name.</summary>
    public string VesselName
    {
        get => _vesselName;
        set => SetProperty(ref _vesselName, value ?? string.Empty);
    }

    /// <summary>Optional static draft in metres.</summary>
    public string DraftText
    {
        get => _draftText;
        set
        {
            if (SetProperty(ref _draftText, value ?? string.Empty))
                ErrorText = null;
        }
    }

    /// <summary>Optional air draft in metres.</summary>
    public string AirDraftText
    {
        get => _airDraftText;
        set
        {
            if (SetProperty(ref _airDraftText, value ?? string.Empty))
                ErrorText = null;
        }
    }

    /// <summary>Validation error text, if any.</summary>
    public string? ErrorText
    {
        get => _errorText;
        private set => SetProperty(ref _errorText, value);
    }

    /// <summary>Validates and adds the vessel to the fleet.</summary>
    public RelayCommand SaveCommand { get; }

    /// <summary>Closes without saving.</summary>
    public RelayCommand CancelCommand { get; }

    private void Save()
    {
        if (!FleetFormValidation.TryParseIdentity(ImoText, MmsiText, out var imo, out var mmsi, out var identityError))
        {
            ErrorText = identityError;
            return;
        }

        if (!FleetFormValidation.TryParseOptionalDouble(DraftText, Strings.Fleet_AddVessel_Draft, out var draft, out var draftError))
        {
            ErrorText = draftError;
            return;
        }

        if (!FleetFormValidation.TryParseOptionalDouble(AirDraftText, Strings.Fleet_AddVessel_AirDraft, out var airDraft, out var airDraftError))
        {
            ErrorText = airDraftError;
            return;
        }

        var profile = new VesselProfile
        {
            Key = VesselKey.FromIdentity(imo, mmsi),
            Imo = imo,
            BoundMmsi = mmsi,
            Name = string.IsNullOrWhiteSpace(VesselName) ? null : VesselName.Trim(),
            Draft = draft is { } d ? Depth.FromMetres(d) : null,
            AirDraft = airDraft is { } a ? Length.FromMetres(a) : null,
        };

        _fleets.AddOrUpdateVessel(_fleetId, profile);
        Closed?.Invoke(this, profile);
    }
}

/// <summary>Shared input validation helpers for fleet vessel forms.</summary>
internal static class FleetFormValidation
{
    public static bool TryParseIdentity(
        string? imoText,
        string? mmsiText,
        out ImoNumber? imo,
        out uint? mmsi,
        out string? error)
    {
        imo = null;
        mmsi = null;
        error = null;

        if (!string.IsNullOrWhiteSpace(imoText))
        {
            if (!ImoNumber.TryParse(imoText, out var parsedImo))
            {
                error = Strings.Fleet_Validation_ImoInvalid;
                return false;
            }

            imo = parsedImo;
        }

        if (!string.IsNullOrWhiteSpace(mmsiText))
        {
            var digits = mmsiText.Replace(" ", string.Empty, StringComparison.Ordinal).Trim();
            if (!uint.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedMmsi) || parsedMmsi == 0)
            {
                error = Strings.Fleet_Validation_MmsiInvalid;
                return false;
            }

            mmsi = parsedMmsi;
        }

        if (imo is null && mmsi is null)
        {
            error = Strings.Fleet_Validation_IdentityRequired;
            return false;
        }

        return true;
    }

    public static bool TryParseOptionalDouble(string? text, string fieldName, out double? value, out string? error)
    {
        value = null;
        error = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;

        var trimmed = text.Trim();
        if ((double.TryParse(trimmed, NumberStyles.Float, CultureInfo.CurrentCulture, out var parsed)
                || double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
            && double.IsFinite(parsed)
            && parsed >= 0.0)
        {
            value = parsed;
            return true;
        }

        error = VesselText.Format(Strings.Fleet_Validation_NumberInvalidFormat, fieldName);
        return false;
    }

    public static string FormatOptional(double? value) =>
        value is { } v ? v.ToString("0.##", CultureInfo.CurrentCulture) : string.Empty;
}
