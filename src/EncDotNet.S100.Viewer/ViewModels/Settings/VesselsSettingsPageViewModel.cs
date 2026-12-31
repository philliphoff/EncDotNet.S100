using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>
/// Settings → Vessels: own vessel (#845), close approach alerts, and where AIS
/// targets' settings went (data source design note D8).
/// </summary>
internal sealed class VesselsSettingsPageViewModel : SettingsPageViewModel
{
    private readonly VesselTrafficState _traffic;
    private readonly ITrafficAlertService? _alerts;
    private readonly VesselTagState? _tags;
    private readonly PositionInputsViewModel? _positionInputs;
    private readonly SonarInputsViewModel? _sonarInputs;

    /// <summary>Creates the page.</summary>
    /// <param name="settings">The settings service.</param>
    /// <param name="traffic">The vessel settings.</param>
    /// <param name="alerts">The alerts, to say how many the limits give now.</param>
    /// <param name="tags">The tags on vessels, for which ones are automatic.</param>
    /// <param name="positionInputs">The own-ship position inputs view model.</param>
    /// <param name="sonarInputs">The list of sonars.</param>
    public VesselsSettingsPageViewModel(
        ViewerSettingsService settings,
        VesselTrafficState traffic,
        ITrafficAlertService? alerts = null,
        VesselTagState? tags = null,
        PositionInputsViewModel? positionInputs = null,
        SonarInputsViewModel? sonarInputs = null)
        : base(settings)
    {
        ArgumentNullException.ThrowIfNull(traffic);
        _traffic = traffic;
        _alerts = alerts;
        _tags = tags;
        _positionInputs = positionInputs;
        _sonarInputs = sonarInputs;
        if (_tags is not null)
            _tags.Changed += (_, _) => OnTagsChanged();
        _traffic.Changed += (_, _) => OnCloseApproachChanged();
        if (_alerts is not null)
            _alerts.Changed += (_, _) => OnPropertyChanged(nameof(CloseApproachSummary));
        Settings.FleetAlertsChanged += (_, _) => OnFleetAlertsChanged();
        Settings.WatchComplianceChanged += (_, _) => OnWatchComplianceChanged();
    }

    /// <inheritdoc />
    public override SettingsCategory Category => SettingsCategory.Vessels;

    /// <inheritdoc />
    public override string Title => Strings.Settings_Category_Vessels;

    /// <inheritdoc />
    public override int Order => 40;

    /// <inheritdoc />
    public override string AutomationId => "Settings.Category.Vessels";

    /// <summary>Whether the page shows the Tags section.</summary>
    public bool HasTags => _tags is not null;

    /// <summary>Whether the page shows the Position inputs section.</summary>
    public bool HasPositionInputs => _positionInputs is not null;

    /// <summary>The own-ship position inputs view model.</summary>
    public PositionInputsViewModel? PositionInputs => _positionInputs;

    /// <summary>Whether the page shows the Sonar inputs section.</summary>
    public bool HasSonarInputs => _sonarInputs is not null;

    /// <summary>The list of sonars.</summary>
    public SonarInputsViewModel? SonarInputs => _sonarInputs;

    /// <summary>The shallowest deep-draught setting the page takes, in metres.</summary>
    public static decimal MinDeepDraughtMetres => (decimal)VesselTagSettings.MinDeepDraughtMetres;

    /// <summary>The deepest deep-draught setting the page takes, in metres.</summary>
    public static decimal MaxDeepDraughtMetres => (decimal)VesselTagSettings.MaxDeepDraughtMetres;

    /// <inheritdoc cref="VesselTagSettings.AutomaticDangerousCargo" />
    public bool AutomaticDangerousCargo
    {
        get => _tags?.Current.Settings.AutomaticDangerousCargo ?? false;
        set => _tags?.Update(s => s with { AutomaticDangerousCargo = value });
    }

    /// <inheritdoc cref="VesselTagSettings.AutomaticDeepDraught" />
    public bool AutomaticDeepDraught
    {
        get => _tags?.Current.Settings.AutomaticDeepDraught ?? false;
        set => _tags?.Update(s => s with { AutomaticDeepDraught = value });
    }

    /// <inheritdoc cref="VesselTagSettings.AutomaticTow" />
    public bool AutomaticTow
    {
        get => _tags?.Current.Settings.AutomaticTow ?? false;
        set => _tags?.Update(s => s with { AutomaticTow = value });
    }

    /// <summary>The draught from which a vessel is tagged Deep draught, in metres.</summary>
    public decimal? DeepDraughtMetres
    {
        get => (decimal)(_tags?.Current.Settings.DeepDraught ?? 12);
        set
        {
            if (value is { } metres)
                _tags?.Update(s => s with { DeepDraughtMetres = (double)metres });
        }
    }

    /// <summary>The local hour a shift changes, 0–23.</summary>
    public decimal? ShiftChangeHour
    {
        get => _tags?.Current.Settings.ShiftChangeHour ?? 6;
        set
        {
            if (value is { } hour)
                _tags?.Update(s => s with { ShiftChangeHour = Math.Clamp((int)hour, 0, 23) });
        }
    }

    /// <inheritdoc cref="ViewerSettingsService.OwnShipOverlayEnabled" />
    public bool OwnShipOverlayEnabled
    {
        get => Settings.OwnShipOverlayEnabled;
        set => Settings.OwnShipOverlayEnabled = value;
    }

    /// <inheritdoc cref="ViewerSettingsService.OwnShipLengthMetres" />
    public double OwnShipLengthMetres
    {
        get => Settings.OwnShipLengthMetres;
        set => Settings.OwnShipLengthMetres = value;
    }

    /// <inheritdoc cref="ViewerSettingsService.OwnShipBeamMetres" />
    public double OwnShipBeamMetres
    {
        get => Settings.OwnShipBeamMetres;
        set => Settings.OwnShipBeamMetres = value;
    }

    /// <inheritdoc cref="ViewerSettingsService.OwnShipBowOffsetMetres" />
    public double OwnShipBowOffsetMetres
    {
        get => Settings.OwnShipBowOffsetMetres;
        set => Settings.OwnShipBowOffsetMetres = value;
    }

    /// <inheritdoc cref="ViewerSettingsService.OwnShipPortOffsetMetres" />
    public double OwnShipPortOffsetMetres
    {
        get => Settings.OwnShipPortOffsetMetres;
        set => Settings.OwnShipPortOffsetMetres = value;
    }

    /// <summary>The fastest engine-order speed the page takes, in knots.</summary>
    public static decimal MaxOrderKnots => (decimal)OwnShipHandling.MaxKnots;

    /// <summary>The slowest rate of turn the page takes, in degrees per minute.</summary>
    public static decimal MinTurnDegPerMin => (decimal)OwnShipHandling.MinTurnDegPerMin;

    /// <summary>The fastest rate of turn the page takes, in degrees per minute.</summary>
    public static decimal MaxTurnDegPerMin => (decimal)OwnShipHandling.MaxTurnDegPerMin;

    /// <summary>The speed of DEAD SLOW, in knots (own-ship UX design Q7).</summary>
    public decimal? DeadSlowKnots
    {
        get => (decimal)Settings.OwnShipHandling.DeadSlowKnots;
        set => SetHandling(value, (h, v) => h with { DeadSlowKnots = v });
    }

    /// <summary>The speed of SLOW, in knots.</summary>
    public decimal? SlowKnots
    {
        get => (decimal)Settings.OwnShipHandling.SlowKnots;
        set => SetHandling(value, (h, v) => h with { SlowKnots = v });
    }

    /// <summary>The speed of HALF, in knots.</summary>
    public decimal? HalfKnots
    {
        get => (decimal)Settings.OwnShipHandling.HalfKnots;
        set => SetHandling(value, (h, v) => h with { HalfKnots = v });
    }

    /// <summary>The speed of FULL, in knots.</summary>
    public decimal? FullKnots
    {
        get => (decimal)Settings.OwnShipHandling.FullKnots;
        set => SetHandling(value, (h, v) => h with { FullKnots = v });
    }

    /// <summary>The Gentle rate of turn, in degrees per minute.</summary>
    public decimal? GentleTurnDegPerMin
    {
        get => (decimal)Settings.OwnShipHandling.GentleTurnDegPerMin;
        set => SetHandling(value, (h, v) => h with { GentleTurnDegPerMin = v });
    }

    /// <summary>The Standard rate of turn, in degrees per minute.</summary>
    public decimal? StandardTurnDegPerMin
    {
        get => (decimal)Settings.OwnShipHandling.StandardTurnDegPerMin;
        set => SetHandling(value, (h, v) => h with { StandardTurnDegPerMin = v });
    }

    /// <summary>The Hard rate of turn, in degrees per minute.</summary>
    public decimal? HardTurnDegPerMin
    {
        get => (decimal)Settings.OwnShipHandling.HardTurnDegPerMin;
        set => SetHandling(value, (h, v) => h with { HardTurnDegPerMin = v });
    }

    private void SetHandling(decimal? value, Func<OwnShipHandling, double, OwnShipHandling> with)
    {
        if (value is not { } v)
            return;
        Settings.OwnShipHandling = with(Settings.OwnShipHandling, (double)v);
        OnPropertyChanged(nameof(DeadSlowKnots));
        OnPropertyChanged(nameof(SlowKnots));
        OnPropertyChanged(nameof(HalfKnots));
        OnPropertyChanged(nameof(FullKnots));
        OnPropertyChanged(nameof(GentleTurnDegPerMin));
        OnPropertyChanged(nameof(StandardTurnDegPerMin));
        OnPropertyChanged(nameof(HardTurnDegPerMin));
    }

    /// <summary>The smallest distance <see cref="CloseApproachDistance"/> takes.</summary>
    public static decimal MinDistance => (decimal)VesselTrafficSettings.MinDistanceNauticalMiles;

    /// <summary>The largest distance <see cref="CloseApproachDistance"/> takes.</summary>
    public static decimal MaxDistance => (decimal)VesselTrafficSettings.MaxDistanceNauticalMiles;

    /// <summary>The shortest time <see cref="CloseApproachTime"/> takes.</summary>
    public static decimal MinTime => (decimal)VesselTrafficSettings.MinTimeMinutes;

    /// <summary>The longest time <see cref="CloseApproachTime"/> takes.</summary>
    public static decimal MaxTime => (decimal)VesselTrafficSettings.MaxTimeMinutes;

    /// <inheritdoc cref="VesselTrafficSettings.AlertsEnabled" />
    public bool CloseApproachAlertsEnabled
    {
        get => _traffic.Current.AlertsEnabled;
        set => _traffic.Update(s => s with { AlertsEnabled = value });
    }

    /// <summary>Whether the harbour limits are in use.</summary>
    public bool IsHarbourPreset
    {
        get => IsPreset(CloseApproachPreset.Harbour);
        set => Choose(CloseApproachPreset.Harbour, value);
    }

    /// <summary>Whether the standard limits are in use.</summary>
    public bool IsStandardPreset
    {
        get => IsPreset(CloseApproachPreset.Standard);
        set => Choose(CloseApproachPreset.Standard, value);
    }

    /// <summary>Whether the coastal limits are in use.</summary>
    public bool IsCoastalPreset
    {
        get => IsPreset(CloseApproachPreset.Coastal);
        set => Choose(CloseApproachPreset.Coastal, value);
    }

    /// <summary>Whether the user's own limits are in use.</summary>
    public bool IsCustomPreset
    {
        get => IsPreset(CloseApproachPreset.Custom);
        set => Choose(CloseApproachPreset.Custom, value);
    }

    /// <summary>"Within 0.2 NM in the next 6 min".</summary>
    public string HarbourTooltip => PresetTooltip(CloseApproachPreset.Harbour);

    /// <inheritdoc cref="HarbourTooltip" />
    public string StandardTooltip => PresetTooltip(CloseApproachPreset.Standard);

    /// <inheritdoc cref="HarbourTooltip" />
    public string CoastalTooltip => PresetTooltip(CloseApproachPreset.Coastal);

    /// <inheritdoc cref="HarbourTooltip" />
    public string CustomTooltip => PresetTooltip(CloseApproachPreset.Custom);

    /// <summary>The distance limit in nautical miles. Changing it selects Custom, with the time shown.</summary>
    public decimal? CloseApproachDistance
    {
        get => Shown(Limits.DistanceNauticalMiles);
        set
        {
            if (value is { } distance && distance != CloseApproachDistance)
                SetCustom((double)distance, Limits.TimeMinutes);
        }
    }

    /// <summary>The time limit in minutes. Changing it selects Custom, with the distance shown.</summary>
    public decimal? CloseApproachTime
    {
        get => Shown(Limits.TimeMinutes);
        set
        {
            if (value is { } minutes && minutes != CloseApproachTime)
                SetCustom(Limits.DistanceNauticalMiles, (double)minutes);
        }
    }

    /// <inheritdoc cref="VesselTrafficSettings.IncludeCrossingAhead" />
    public bool IncludeCrossingAhead
    {
        get => _traffic.Current.IncludeCrossingAhead;
        set => _traffic.Update(s => s with { IncludeCrossingAhead = value });
    }

    /// <summary>"When they cross within 0.5 NM of the bow."</summary>
    public string CrossingAheadHelp =>
        TrafficAlertText.Format(Strings.Settings_CloseApproach_CrossingAheadHelpFormat, Limits.DistanceNauticalMiles);

    /// <inheritdoc cref="VesselTrafficSettings.IncludeStationary" />
    public bool IncludeStationary
    {
        get => _traffic.Current.IncludeStationary;
        set => _traffic.Update(s => s with { IncludeStationary = value });
    }

    /// <summary>When alerts start and clear with these limits and, while watching, how many there are now.</summary>
    public string CloseApproachSummary
    {
        get
        {
            var thresholds = _traffic.Current.ToThresholds();
            var clears = TrafficAlertText.Format(
                Strings.Settings_CloseApproach_ClearsFormat,
                thresholds.AlertDebounce.TotalSeconds,
                thresholds.ExitCpa.TotalNauticalMiles,
                thresholds.ExitTcpa.TotalMinutes);
            if (_alerts is not { WatchState: TrafficWatchState.Watching })
                return clears;
            var current = _alerts.Alerts.Count(a => a.Watch is null) switch
            {
                0 => Strings.Settings_CloseApproach_CurrentNone,
                var count => Strings.Settings_CloseApproach_Current.Format(count),
            };
            return $"{clears} {current}";
        }
    }

    private (double DistanceNauticalMiles, double TimeMinutes) Limits => _traffic.Current.Limits(_traffic.Current.Preset);

    private static decimal Shown(double value) => Math.Round((decimal)value, 2);

    private bool IsPreset(CloseApproachPreset preset) => _traffic.Current.Preset == preset;

    // A radio button also writes false when another is chosen.
    private void Choose(CloseApproachPreset preset, bool isChosen)
    {
        if (isChosen)
            _traffic.Update(s => s with { Preset = preset });
    }

    private void SetCustom(double distance, double minutes) => _traffic.Update(s => s with
    {
        Preset = CloseApproachPreset.Custom,
        CustomDistanceNauticalMiles = Math.Round(
            Math.Clamp(distance, VesselTrafficSettings.MinDistanceNauticalMiles, VesselTrafficSettings.MaxDistanceNauticalMiles), 2),
        CustomTimeMinutes = Math.Round(
            Math.Clamp(minutes, VesselTrafficSettings.MinTimeMinutes, VesselTrafficSettings.MaxTimeMinutes), 2),
    });

    private string PresetTooltip(CloseApproachPreset preset)
    {
        var (distance, minutes) = _traffic.Current.Limits(preset);
        return TrafficAlertText.Format(Strings.Settings_CloseApproach_PresetTooltipFormat, distance, minutes);
    }

    private void OnCloseApproachChanged()
    {
        OnPropertyChanged(nameof(CloseApproachAlertsEnabled));
        OnPropertyChanged(nameof(IsHarbourPreset));
        OnPropertyChanged(nameof(IsStandardPreset));
        OnPropertyChanged(nameof(IsCoastalPreset));
        OnPropertyChanged(nameof(IsCustomPreset));
        OnPropertyChanged(nameof(CustomTooltip));
        OnPropertyChanged(nameof(CloseApproachDistance));
        OnPropertyChanged(nameof(CloseApproachTime));
        OnPropertyChanged(nameof(IncludeCrossingAhead));
        OnPropertyChanged(nameof(CrossingAheadHelp));
        OnPropertyChanged(nameof(IncludeStationary));
        OnPropertyChanged(nameof(CloseApproachSummary));
    }

    /// <inheritdoc cref="FleetAlertSettings.Enabled" />
    public bool FleetAlertsEnabled
    {
        get => Settings.FleetAlerts.Enabled;
        set => Settings.UpdateFleetAlerts(s => s with { Enabled = value });
    }

    /// <inheritdoc cref="FleetAlertSettings.VoyageDiverted" />
    public bool FleetAlertVoyageDiverted
    {
        get => Settings.FleetAlerts.VoyageDiverted;
        set => Settings.UpdateFleetAlerts(s => s with { VoyageDiverted = value });
    }

    /// <inheritdoc cref="FleetAlertSettings.VoyageOffTrack" />
    public bool FleetAlertVoyageOffTrack
    {
        get => Settings.FleetAlerts.VoyageOffTrack;
        set => Settings.UpdateFleetAlerts(s => s with { VoyageOffTrack = value });
    }

    /// <inheritdoc cref="FleetAlertSettings.VoyageSignalLost" />
    public bool FleetAlertVoyageSignalLost
    {
        get => Settings.FleetAlerts.VoyageSignalLost;
        set => Settings.UpdateFleetAlerts(s => s with { VoyageSignalLost = value });
    }

    /// <inheritdoc cref="FleetAlertSettings.VoyageRiskAdded" />
    public bool FleetAlertVoyageRiskAdded
    {
        get => Settings.FleetAlerts.VoyageRiskAdded;
        set => Settings.UpdateFleetAlerts(s => s with { VoyageRiskAdded = value });
    }

    /// <inheritdoc cref="FleetAlertSettings.VoyageRiskWorsened" />
    public bool FleetAlertVoyageRiskWorsened
    {
        get => Settings.FleetAlerts.VoyageRiskWorsened;
        set => Settings.UpdateFleetAlerts(s => s with { VoyageRiskWorsened = value });
    }

    /// <inheritdoc cref="FleetAlertSettings.MmsiRebound" />
    public bool FleetAlertMmsiRebound
    {
        get => Settings.FleetAlerts.MmsiRebound;
        set => Settings.UpdateFleetAlerts(s => s with { MmsiRebound = value });
    }

    /// <inheritdoc cref="FleetAlertSettings.VoyageDelayed" />
    public bool FleetAlertVoyageDelayed
    {
        get => Settings.FleetAlerts.VoyageDelayed;
        set => Settings.UpdateFleetAlerts(s => s with { VoyageDelayed = value });
    }

    /// <inheritdoc cref="FleetAlertSettings.DraftDiscrepancy" />
    public bool FleetAlertDraftDiscrepancy
    {
        get => Settings.FleetAlerts.DraftDiscrepancy;
        set => Settings.UpdateFleetAlerts(s => s with { DraftDiscrepancy = value });
    }

    /// <inheritdoc cref="FleetAlertSettings.VesselSilent" />
    public bool FleetAlertVesselSilent
    {
        get => Settings.FleetAlerts.VesselSilent;
        set => Settings.UpdateFleetAlerts(s => s with { VesselSilent = value });
    }

    /// <inheritdoc cref="FleetAlertSettings.VoyageArrived" />
    public bool FleetAlertVoyageArrived
    {
        get => Settings.FleetAlerts.VoyageArrived;
        set => Settings.UpdateFleetAlerts(s => s with { VoyageArrived = value });
    }

    /// <inheritdoc cref="FleetAlertSettings.UkcBreach" />
    public bool FleetAlertUkcBreach
    {
        get => Settings.FleetAlerts.UkcBreach;
        set => Settings.UpdateFleetAlerts(s => s with { UkcBreach = value });
    }

    /// <inheritdoc cref="FleetAlertSettings.GroundingAhead" />
    public bool FleetAlertGroundingAhead
    {
        get => Settings.FleetAlerts.GroundingAhead;
        set => Settings.UpdateFleetAlerts(s => s with { GroundingAhead = value });
    }

    private void OnTagsChanged()
    {
        OnPropertyChanged(nameof(AutomaticDangerousCargo));
        OnPropertyChanged(nameof(AutomaticDeepDraught));
        OnPropertyChanged(nameof(AutomaticTow));
        OnPropertyChanged(nameof(DeepDraughtMetres));
        OnPropertyChanged(nameof(ShiftChangeHour));
    }

    private void OnFleetAlertsChanged()
    {
        OnPropertyChanged(nameof(FleetAlertsEnabled));
        OnPropertyChanged(nameof(FleetAlertVoyageDiverted));
        OnPropertyChanged(nameof(FleetAlertVoyageOffTrack));
        OnPropertyChanged(nameof(FleetAlertVoyageSignalLost));
        OnPropertyChanged(nameof(FleetAlertVoyageRiskAdded));
        OnPropertyChanged(nameof(FleetAlertVoyageRiskWorsened));
        OnPropertyChanged(nameof(FleetAlertMmsiRebound));
        OnPropertyChanged(nameof(FleetAlertVoyageDelayed));
        OnPropertyChanged(nameof(FleetAlertDraftDiscrepancy));
        OnPropertyChanged(nameof(FleetAlertVesselSilent));
        OnPropertyChanged(nameof(FleetAlertVoyageArrived));
        OnPropertyChanged(nameof(FleetAlertUkcBreach));
        OnPropertyChanged(nameof(FleetAlertGroundingAhead));
    }

    /// <summary>Smallest required UKC the page takes, in metres.</summary>
    public static decimal MinComplianceRequiredUkc => (decimal)ComplianceSettings.MinRequiredUkcMetres;

    /// <summary>Largest required UKC the page takes, in metres.</summary>
    public static decimal MaxComplianceRequiredUkc => (decimal)ComplianceSettings.MaxRequiredUkcMetres;

    /// <summary>Smallest required UKC percentage of draught the page takes.</summary>
    public static decimal MinComplianceRequiredUkcPercent => (decimal)ComplianceSettings.MinRequiredUkcDraftPercent;

    /// <summary>Largest required UKC percentage of draught the page takes.</summary>
    public static decimal MaxComplianceRequiredUkcPercent => (decimal)ComplianceSettings.MaxRequiredUkcDraftPercent;

    /// <summary>Smallest Barrass block coefficient (Cb) the page takes.</summary>
    public static decimal MinComplianceSquatCb => (decimal)ComplianceSettings.MinSquatBlockCoefficient;

    /// <summary>Largest Barrass block coefficient (Cb) the page takes.</summary>
    public static decimal MaxComplianceSquatCb => (decimal)ComplianceSettings.MaxSquatBlockCoefficient;

    /// <summary>Shortest live UKC look-ahead time the page takes, in minutes.</summary>
    public static decimal MinComplianceLookAheadMinutes => (decimal)ComplianceSettings.MinLookAheadMinutes;

    /// <summary>Longest live UKC look-ahead time the page takes, in minutes.</summary>
    public static decimal MaxComplianceLookAheadMinutes => (decimal)ComplianceSettings.MaxLookAheadMinutes;

    /// <summary>Smallest speed limit margin the page takes, in knots.</summary>
    public static decimal MinComplianceSpeedMargin => (decimal)ComplianceSettings.MinSpeedLimitMarginKnots;

    /// <summary>Largest speed limit margin the page takes, in knots.</summary>
    public static decimal MaxComplianceSpeedMargin => (decimal)ComplianceSettings.MaxSpeedLimitMarginKnots;

    /// <summary>Smallest default MPA speed limit the page takes, in knots.</summary>
    public static decimal MinComplianceMpaSpeed => (decimal)ComplianceSettings.MinDefaultMpaSpeedLimitKnots;

    /// <summary>Largest default MPA speed limit the page takes, in knots.</summary>
    public static decimal MaxComplianceMpaSpeed => (decimal)ComplianceSettings.MaxDefaultMpaSpeedLimitKnots;

    /// <inheritdoc cref="ComplianceSettings.Enabled" />
    public bool ComplianceEnabled
    {
        get => Settings.WatchCompliance.Enabled;
        set => Settings.UpdateWatchCompliance(s => s with { Enabled = value });
    }

    /// <inheritdoc cref="ComplianceSettings.TssWrongWay" />
    public bool ComplianceTssWrongWay
    {
        get => Settings.WatchCompliance.TssWrongWay;
        set => Settings.UpdateWatchCompliance(s => s with { TssWrongWay = value });
    }

    /// <inheritdoc cref="ComplianceSettings.TssObliqueCrossing" />
    public bool ComplianceTssObliqueCrossing
    {
        get => Settings.WatchCompliance.TssObliqueCrossing;
        set => Settings.UpdateWatchCompliance(s => s with { TssObliqueCrossing = value });
    }

    /// <inheritdoc cref="ComplianceSettings.SeparationZoneIncursion" />
    public bool ComplianceSeparationZone
    {
        get => Settings.WatchCompliance.SeparationZoneIncursion;
        set => Settings.UpdateWatchCompliance(s => s with { SeparationZoneIncursion = value });
    }

    /// <inheritdoc cref="ComplianceSettings.SpeedLimit" />
    public bool ComplianceSpeedLimit
    {
        get => Settings.WatchCompliance.SpeedLimit;
        set => Settings.UpdateWatchCompliance(s => s with { SpeedLimit = value });
    }

    /// <inheritdoc cref="ComplianceSettings.EntryProhibited" />
    public bool ComplianceEntryProhibited
    {
        get => Settings.WatchCompliance.EntryProhibited;
        set => Settings.UpdateWatchCompliance(s => s with { EntryProhibited = value });
    }

    /// <inheritdoc cref="ComplianceSettings.AnchoringOrStoppingProhibited" />
    public bool ComplianceAnchoringProhibited
    {
        get => Settings.WatchCompliance.AnchoringOrStoppingProhibited;
        set => Settings.UpdateWatchCompliance(s => s with { AnchoringOrStoppingProhibited = value });
    }

    /// <inheritdoc cref="ComplianceSettings.FishingProhibited" />
    public bool ComplianceFishingProhibited
    {
        get => Settings.WatchCompliance.FishingProhibited;
        set => Settings.UpdateWatchCompliance(s => s with { FishingProhibited = value });
    }

    /// <inheritdoc cref="ComplianceSettings.NavigationalWarning" />
    public bool ComplianceNavWarning
    {
        get => Settings.WatchCompliance.NavigationalWarning;
        set => Settings.UpdateWatchCompliance(s => s with { NavigationalWarning = value });
    }

    /// <inheritdoc cref="ComplianceSettings.DimensionLimit" />
    public bool ComplianceDimensionLimit
    {
        get => Settings.WatchCompliance.DimensionLimit;
        set => Settings.UpdateWatchCompliance(s => s with { DimensionLimit = value });
    }

    /// <inheritdoc cref="ComplianceSettings.EntryRestricted" />
    public bool ComplianceEntryRestricted
    {
        get => Settings.WatchCompliance.EntryRestricted;
        set => Settings.UpdateWatchCompliance(s => s with { EntryRestricted = value });
    }

    /// <summary>Additive margin above a charted speed limit before alerting, in knots.</summary>
    public decimal? ComplianceSpeedMarginKnots
    {
        get => Math.Round((decimal)Settings.WatchCompliance.SpeedLimitMarginKnots, 1);
        set
        {
            if (value is { } knots)
            {
                var clamped = Math.Clamp((double)knots, ComplianceSettings.MinSpeedLimitMarginKnots, ComplianceSettings.MaxSpeedLimitMarginKnots);
                Settings.UpdateWatchCompliance(s => s with { SpeedLimitMarginKnots = Math.Round(clamped, 1) });
            }
        }
    }

    /// <summary>Whether a fallback speed limit applies to speed-restricted MPAs without a numeric limit.</summary>
    public bool ComplianceUseDefaultMpaSpeed
    {
        get => Settings.WatchCompliance.DefaultMpaSpeedLimitKnots is > 0;
        set => Settings.UpdateWatchCompliance(s => s with { DefaultMpaSpeedLimitKnots = value ? s.DefaultMpaSpeedLimitKnots ?? 10.0 : null });
    }

    /// <summary>Fallback speed limit for speed-restricted MPAs without a numeric limit, in knots.</summary>
    public decimal? ComplianceDefaultMpaSpeedKnots
    {
        get => Math.Round((decimal)(Settings.WatchCompliance.DefaultMpaSpeedLimitKnots ?? 10.0), 1);
        set
        {
            if (value is { } knots)
            {
                var clamped = Math.Clamp((double)knots, ComplianceSettings.MinDefaultMpaSpeedLimitKnots, ComplianceSettings.MaxDefaultMpaSpeedLimitKnots);
                Settings.UpdateWatchCompliance(s => s with { DefaultMpaSpeedLimitKnots = Math.Round(clamped, 1) });
            }
        }
    }

    /// <inheritdoc cref="ComplianceSettings.AlertCautionWarnings" />
    public bool ComplianceAlertCautionWarnings
    {
        get => Settings.WatchCompliance.AlertCautionWarnings;
        set => Settings.UpdateWatchCompliance(s => s with { AlertCautionWarnings = value });
    }

    /// <inheritdoc cref="ComplianceSettings.ExemptServiceCraft" />
    public bool ComplianceExemptServiceCraft
    {
        get => Settings.WatchCompliance.ExemptServiceCraft;
        set => Settings.UpdateWatchCompliance(s => s with { ExemptServiceCraft = value });
    }

    /// <inheritdoc cref="ComplianceSettings.UnderKeelClearance" />
    public bool ComplianceUnderKeelClearance
    {
        get => Settings.WatchCompliance.UnderKeelClearance;
        set => Settings.UpdateWatchCompliance(s => s with { UnderKeelClearance = value });
    }

    /// <inheritdoc cref="ComplianceSettings.GroundingAhead" />
    public bool ComplianceGroundingAhead
    {
        get => Settings.WatchCompliance.GroundingAhead;
        set => Settings.UpdateWatchCompliance(s => s with { GroundingAhead = value });
    }

    /// <summary>Whether either UKC or grounding-ahead compliance monitoring is enabled.</summary>
    public bool ComplianceHasLiveUkcRule => ComplianceUnderKeelClearance || ComplianceGroundingAhead;

    /// <summary>Minimum fixed required under-keel clearance, in metres.</summary>
    public decimal? ComplianceRequiredUkcMetres
    {
        get => Math.Round((decimal)Settings.WatchCompliance.RequiredUkcMetres, 1);
        set
        {
            if (value is { } metres)
            {
                var clamped = Math.Clamp((double)metres, ComplianceSettings.MinRequiredUkcMetres, ComplianceSettings.MaxRequiredUkcMetres);
                Settings.UpdateWatchCompliance(s => s with { RequiredUkcMetres = Math.Round(clamped, 1) });
            }
        }
    }

    /// <summary>Minimum required under-keel clearance as a percentage of vessel draught.</summary>
    public decimal? ComplianceRequiredUkcDraftPercent
    {
        get => Math.Round((decimal)Settings.WatchCompliance.RequiredUkcDraftPercent, 0);
        set
        {
            if (value is { } pct)
            {
                var clamped = Math.Clamp((double)pct, ComplianceSettings.MinRequiredUkcDraftPercent, ComplianceSettings.MaxRequiredUkcDraftPercent);
                Settings.UpdateWatchCompliance(s => s with { RequiredUkcDraftPercent = Math.Round(clamped, 0) });
            }
        }
    }

    /// <summary>Look-ahead corridor duration for moving vessels, in minutes.</summary>
    public decimal? ComplianceLookAheadMinutes
    {
        get => Math.Round((decimal)Settings.WatchCompliance.LookAheadMinutes, 1);
        set
        {
            if (value is { } minutes)
            {
                var clamped = Math.Clamp((double)minutes, ComplianceSettings.MinLookAheadMinutes, ComplianceSettings.MaxLookAheadMinutes);
                Settings.UpdateWatchCompliance(s => s with { LookAheadMinutes = Math.Round(clamped, 1) });
            }
        }
    }

    /// <inheritdoc cref="ComplianceSettings.UseSquatEstimate" />
    public bool ComplianceUseSquatEstimate
    {
        get => Settings.WatchCompliance.UseSquatEstimate;
        set => Settings.UpdateWatchCompliance(s => s with { UseSquatEstimate = value });
    }

    /// <summary>Hull block coefficient (Cb) for Barrass speed-based squat estimation.</summary>
    public decimal? ComplianceSquatBlockCoefficient
    {
        get => Math.Round((decimal)Settings.WatchCompliance.SquatBlockCoefficient, 2);
        set
        {
            if (value is { } cb)
            {
                var clamped = Math.Clamp((double)cb, ComplianceSettings.MinSquatBlockCoefficient, ComplianceSettings.MaxSquatBlockCoefficient);
                Settings.UpdateWatchCompliance(s => s with { SquatBlockCoefficient = Math.Round(clamped, 2) });
            }
        }
    }

    /// <inheritdoc cref="ComplianceSettings.SquatConfinedWaterway" />
    public bool ComplianceSquatConfinedWaterway
    {
        get => Settings.WatchCompliance.SquatConfinedWaterway;
        set => Settings.UpdateWatchCompliance(s => s with { SquatConfinedWaterway = value });
    }

    private void OnWatchComplianceChanged()
    {
        OnPropertyChanged(nameof(ComplianceEnabled));
        OnPropertyChanged(nameof(ComplianceTssWrongWay));
        OnPropertyChanged(nameof(ComplianceTssObliqueCrossing));
        OnPropertyChanged(nameof(ComplianceSeparationZone));
        OnPropertyChanged(nameof(ComplianceSpeedLimit));
        OnPropertyChanged(nameof(ComplianceEntryProhibited));
        OnPropertyChanged(nameof(ComplianceAnchoringProhibited));
        OnPropertyChanged(nameof(ComplianceFishingProhibited));
        OnPropertyChanged(nameof(ComplianceNavWarning));
        OnPropertyChanged(nameof(ComplianceDimensionLimit));
        OnPropertyChanged(nameof(ComplianceEntryRestricted));
        OnPropertyChanged(nameof(ComplianceSpeedMarginKnots));
        OnPropertyChanged(nameof(ComplianceUseDefaultMpaSpeed));
        OnPropertyChanged(nameof(ComplianceDefaultMpaSpeedKnots));
        OnPropertyChanged(nameof(ComplianceAlertCautionWarnings));
        OnPropertyChanged(nameof(ComplianceExemptServiceCraft));
        OnPropertyChanged(nameof(ComplianceUnderKeelClearance));
        OnPropertyChanged(nameof(ComplianceGroundingAhead));
        OnPropertyChanged(nameof(ComplianceHasLiveUkcRule));
        OnPropertyChanged(nameof(ComplianceRequiredUkcMetres));
        OnPropertyChanged(nameof(ComplianceRequiredUkcDraftPercent));
        OnPropertyChanged(nameof(ComplianceLookAheadMinutes));
        OnPropertyChanged(nameof(ComplianceUseSquatEstimate));
        OnPropertyChanged(nameof(ComplianceSquatBlockCoefficient));
        OnPropertyChanged(nameof(ComplianceSquatConfinedWaterway));
    }
}
