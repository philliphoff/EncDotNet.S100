using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using EncDotNet.S100.Portrayals.Application;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Fleet;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>One fleet membership checkbox in <see cref="FleetProfileEditorViewModel"/>.</summary>
internal sealed class FleetMembershipOption(FleetDefinition fleet, bool isChecked) : ViewModelBase
{
    private bool _isChecked = isChecked;

    /// <summary>The fleet id.</summary>
    public string FleetId { get; } = fleet.Id;

    /// <summary>The fleet's display name.</summary>
    public string Name { get; } = fleet.Name;

    /// <summary>The fleet's badge colour.</summary>
    public VesselMarkColour Colour { get; } = FleetState.ColourOf(fleet);

    /// <summary>Whether the vessel belongs to this fleet.</summary>
    public bool IsChecked
    {
        get => _isChecked;
        set => SetProperty(ref _isChecked, value);
    }
}

/// <summary>
/// Flyout editor for a vessel's fleet memberships and operational profile
/// (IMO, MMSI, name, call sign, draft, air draft, required UKC, max wind, max
/// wave, notes).
/// </summary>
internal sealed class FleetProfileEditorViewModel : ViewModelBase
{
    private readonly FleetState _fleets;
    private readonly VesselProfile? _existingProfile;
    private readonly VesselKey? _existingKey;
    private readonly HashSet<string> _initialFleetIds;
    private string _newFleetName = string.Empty;
    private string _imoText;
    private string _mmsiText;
    private string _vesselName;
    private string _callSign;
    private string _draftText;
    private string _airDraftText;
    private string _requiredUkcText;
    private string _maxWindText;
    private string _maxWaveText;
    private string _notes;
    private string? _errorText;

    /// <summary>Opens the fleet profile editor for a vessel.</summary>
    /// <param name="fleets">The fleet state.</param>
    /// <param name="existingProfile">Existing saved profile, if the vessel is already in a fleet.</param>
    /// <param name="mmsi">Observed or bound MMSI, if known.</param>
    /// <param name="imo">Observed or known IMO, if any.</param>
    /// <param name="displayName">Display name for the editor heading and initial name fallback.</param>
    /// <param name="callSign">Observed call sign fallback.</param>
    /// <param name="draughtMetres">Observed AIS draught fallback.</param>
    /// <param name="lengthMetres">Observed hull length fallback.</param>
    /// <param name="beamMetres">Observed hull beam fallback.</param>
    public FleetProfileEditorViewModel(
        FleetState fleets,
        VesselProfile? existingProfile,
        uint? mmsi,
        ImoNumber? imo,
        string displayName,
        string? callSign = null,
        double? draughtMetres = null,
        double? lengthMetres = null,
        double? beamMetres = null)
    {
        ArgumentNullException.ThrowIfNull(fleets);
        _fleets = fleets;
        _existingProfile = existingProfile;
        _existingKey = existingProfile?.Key;
        Title = VesselText.Format(Strings.Fleet_Profile_TitleFormat, displayName);

        var memberships = (existingProfile is not null
            ? fleets.GetFleetMemberships(existingProfile.Key)
            : mmsi is { } m
                ? fleets.GetFleetMemberships(m)
                : [])
            .Where(f => !f.IsReadOnly)
            .ToList();
        _initialFleetIds = [.. memberships.Select(f => f.Id)];

        foreach (var fleet in fleets.Fleets.Where(f => !f.IsReadOnly))
        {
            FleetOptions.Add(new FleetMembershipOption(fleet, _initialFleetIds.Contains(fleet.Id)));
        }

        // When adding a vessel that is not yet in any fleet and there is an active single fleet, pre-check it.
        if (_initialFleetIds.Count == 0 && FleetOptions.Count > 0)
        {
            var preselect = fleets.ActiveScopeFleetId is { } active
                && !string.Equals(active, FleetState.AllFleetsScopeId, StringComparison.Ordinal)
                    ? FleetOptions.FirstOrDefault(o => o.FleetId == active)
                    : FleetOptions[0];
            if (preselect is not null)
                preselect.IsChecked = true;
        }

        _imoText = (existingProfile?.Imo ?? imo)?.ToString() ?? string.Empty;
        _mmsiText = (existingProfile?.BoundMmsi ?? mmsi)?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        _vesselName = existingProfile?.Name ?? (displayName == Strings.Vessels_Unnamed ? string.Empty : displayName);
        _callSign = existingProfile?.CallSign ?? callSign ?? string.Empty;
        _draftText = FleetFormValidation.FormatOptional(existingProfile?.Draft?.TotalMetres ?? draughtMetres);
        _airDraftText = FleetFormValidation.FormatOptional(existingProfile?.AirDraft?.TotalMetres);
        _requiredUkcText = FleetFormValidation.FormatOptional(existingProfile?.RequiredUkc?.TotalMetres);
        _maxWindText = FleetFormValidation.FormatOptional(existingProfile?.MaxWindSpeed?.TotalKnots);
        _maxWaveText = FleetFormValidation.FormatOptional(existingProfile?.MaxWaveHeight?.TotalMetres);
        _notes = existingProfile?.Notes ?? string.Empty;
        _lengthMetres = existingProfile?.Length?.TotalMetres ?? lengthMetres;
        _beamMetres = existingProfile?.Beam?.TotalMetres ?? beamMetres;

        SaveCommand = new RelayCommand(Save);
        RemoveCommand = new RelayCommand(Remove, () => CanRemove);
        CancelCommand = new RelayCommand(() => Closed?.Invoke(this, EventArgs.Empty));
    }

    private readonly double? _lengthMetres;
    private readonly double? _beamMetres;

    /// <summary>Raised when the editor finishes (saved, removed, or cancelled).</summary>
    public event EventHandler? Closed;

    /// <summary>The flyout heading.</summary>
    public string Title { get; }

    /// <summary>Checkboxes for all existing fleets.</summary>
    public ObservableCollection<FleetMembershipOption> FleetOptions { get; } = [];

    /// <summary>Whether there are existing fleets to check.</summary>
    public bool HasExistingFleets => FleetOptions.Count > 0;

    /// <summary>Whether the vessel is already in at least one fleet and can be removed.</summary>
    public bool CanRemove => _initialFleetIds.Count > 0;

    /// <summary>Optional name to create a brand-new fleet while saving.</summary>
    public string NewFleetName
    {
        get => _newFleetName;
        set
        {
            if (SetProperty(ref _newFleetName, value ?? string.Empty))
                ErrorText = null;
        }
    }

    /// <summary>7-digit IMO number.</summary>
    public string ImoText
    {
        get => _imoText;
        set
        {
            if (SetProperty(ref _imoText, value ?? string.Empty))
                ErrorText = null;
        }
    }

    /// <summary>AIS MMSI.</summary>
    public string MmsiText
    {
        get => _mmsiText;
        set
        {
            if (SetProperty(ref _mmsiText, value ?? string.Empty))
                ErrorText = null;
        }
    }

    /// <summary>Vessel name.</summary>
    public string VesselName
    {
        get => _vesselName;
        set => SetProperty(ref _vesselName, value ?? string.Empty);
    }

    /// <summary>Radio call sign.</summary>
    public string CallSign
    {
        get => _callSign;
        set => SetProperty(ref _callSign, value ?? string.Empty);
    }

    /// <summary>Static draft in metres.</summary>
    public string DraftText
    {
        get => _draftText;
        set
        {
            if (SetProperty(ref _draftText, value ?? string.Empty))
                ErrorText = null;
        }
    }

    /// <summary>Air draft in metres.</summary>
    public string AirDraftText
    {
        get => _airDraftText;
        set
        {
            if (SetProperty(ref _airDraftText, value ?? string.Empty))
                ErrorText = null;
        }
    }

    /// <summary>Required minimum UKC in metres.</summary>
    public string RequiredUkcText
    {
        get => _requiredUkcText;
        set
        {
            if (SetProperty(ref _requiredUkcText, value ?? string.Empty))
                ErrorText = null;
        }
    }

    /// <summary>Maximum operational wind speed in knots.</summary>
    public string MaxWindText
    {
        get => _maxWindText;
        set
        {
            if (SetProperty(ref _maxWindText, value ?? string.Empty))
                ErrorText = null;
        }
    }

    /// <summary>Maximum operational significant wave height in metres.</summary>
    public string MaxWaveText
    {
        get => _maxWaveText;
        set
        {
            if (SetProperty(ref _maxWaveText, value ?? string.Empty))
                ErrorText = null;
        }
    }

    /// <summary>Operator notes.</summary>
    public string Notes
    {
        get => _notes;
        set => SetProperty(ref _notes, value ?? string.Empty);
    }

    /// <summary>Validation error text, if any.</summary>
    public string? ErrorText
    {
        get => _errorText;
        private set => SetProperty(ref _errorText, value);
    }

    /// <summary>Saves memberships and profile particulars.</summary>
    public RelayCommand SaveCommand { get; }

    /// <summary>Removes the vessel from every fleet it belongs to.</summary>
    public RelayCommand RemoveCommand { get; }

    /// <summary>Closes without saving.</summary>
    public RelayCommand CancelCommand { get; }

    private void Save()
    {
        if (!FleetFormValidation.TryParseIdentity(ImoText, MmsiText, out var imo, out var mmsi, out var idError))
        {
            ErrorText = idError;
            return;
        }

        if (!FleetFormValidation.TryParseOptionalDouble(DraftText, Strings.Fleet_AddVessel_Draft, out var draft, out var error)
            || !FleetFormValidation.TryParseOptionalDouble(AirDraftText, Strings.Fleet_AddVessel_AirDraft, out var airDraft, out error)
            || !FleetFormValidation.TryParseOptionalDouble(RequiredUkcText, Strings.Fleet_Profile_RequiredUkc, out var ukc, out error)
            || !FleetFormValidation.TryParseOptionalDouble(MaxWindText, Strings.Fleet_Profile_MaxWind, out var maxWind, out error)
            || !FleetFormValidation.TryParseOptionalDouble(MaxWaveText, Strings.Fleet_Profile_MaxWave, out var maxWave, out error))
        {
            ErrorText = error;
            return;
        }

        var selectedIds = FleetOptions.Where(o => o.IsChecked).Select(o => o.FleetId).ToHashSet(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(NewFleetName))
        {
            var created = _fleets.CreateFleet(NewFleetName);
            selectedIds.Add(created.Id);
        }

        if (selectedIds.Count == 0 && _initialFleetIds.Count == 0)
        {
            ErrorText = Strings.Fleet_Validation_FleetRequired;
            return;
        }

        var newKey = VesselKey.FromIdentity(imo, mmsi);
        var profile = new VesselProfile
        {
            Key = newKey,
            Imo = imo,
            BoundMmsi = mmsi,
            Name = string.IsNullOrWhiteSpace(VesselName) ? null : VesselName.Trim(),
            CallSign = string.IsNullOrWhiteSpace(CallSign) ? null : CallSign.Trim(),
            Length = _lengthMetres is { } len and > 0 ? Length.FromMetres(len) : null,
            Beam = _beamMetres is { } beam and > 0 ? Length.FromMetres(beam) : null,
            Draft = draft is { } d ? Depth.FromMetres(d) : null,
            Squat = _existingProfile?.Squat,
            RequiredUkc = ukc is { } u ? Depth.FromMetres(u) : null,
            AirDraft = airDraft is { } a ? Length.FromMetres(a) : null,
            RequiredAirGap = _existingProfile?.RequiredAirGap,
            MaxWindSpeed = maxWind is { } w ? Speed.FromKnots(w) : null,
            MaxWaveHeight = maxWave is { } wave ? Length.FromMetres(wave) : null,
            Notes = string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim(),
            Metadata = _existingProfile?.Metadata ?? new Dictionary<string, string>(StringComparer.Ordinal),
        };

        // Remove from fleets unchecked by the user (or remove old key if key changed from MMSI to IMO).
        foreach (var fleetId in _initialFleetIds)
        {
            if (!selectedIds.Contains(fleetId))
            {
                if (_existingKey is { } oldKey)
                    _fleets.RemoveVessel(fleetId, oldKey);
                _fleets.RemoveVessel(fleetId, newKey);
            }
            else if (_existingKey is { } oldKey && oldKey != newKey)
            {
                _fleets.RemoveVessel(fleetId, oldKey);
            }
        }

        foreach (var fleetId in selectedIds)
        {
            _fleets.AddOrUpdateVessel(fleetId, profile);
        }

        Closed?.Invoke(this, EventArgs.Empty);
    }

    private void Remove()
    {
        if (_existingKey is { } key)
        {
            foreach (var fleetId in _initialFleetIds)
                _fleets.RemoveVessel(fleetId, key);
        }

        Closed?.Invoke(this, EventArgs.Empty);
    }
}
