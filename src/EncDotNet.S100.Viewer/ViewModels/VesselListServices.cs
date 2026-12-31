using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Notifications;
using EncDotNet.S100.Viewer.Services.Voyages;
using EncDotNet.S100.Viewer.Services.Watch;

namespace EncDotNet.S100.Viewer.ViewModels;

/// <summary>What the Vessels panel uses besides the vessels. Without one of them, what needs it doesn't show.</summary>
internal sealed record VesselListServices
{
    /// <summary>The close approach alerts. Without them, the source's own flag marks a vessel.</summary>
    public ITrafficAlertService? Alerts { get; init; }

    /// <summary>How the AIS inputs are doing.</summary>
    public IAisInputMonitor? Inputs { get; init; }

    /// <summary>The vessel display and close approach settings.</summary>
    public VesselTrafficState? Traffic { get; init; }

    /// <summary>The tags and notes on vessels. Without them, rows have no chips and there's no tag filter.</summary>
    public VesselTagState? Tags { get; init; }

    /// <summary>Managed vessel fleets (#2149). Without them, the fleet scope bar and profile editor don't show.</summary>
    public FleetState? Fleets { get; init; }

    /// <summary>The routes assigned to fleet vessels (#2151).</summary>
    public VoyageBindingService? Voyages { get; init; }

    /// <summary>What lies ahead of the fleet vessels on their routes (#2152).</summary>
    public VoyageRiskService? VoyageRisks { get; init; }

    /// <summary>Live chart compliance and multi-vessel UKC monitor (#2318).</summary>
    public IWatchCompliance? Compliance { get; init; }

    /// <summary>Makes a route the active route and zooms to it.</summary>
    public Action<Routing.Route>? ShowRoute { get; init; }

    /// <summary>The vessel the map draws the past track of.</summary>
    public SelectedVessel? Selection { get; init; }

    /// <summary>Whether own ship follows a vessel.</summary>
    public IHelmStatusProvider? Helm { get; init; }

    /// <summary>The user's Local/UTC setting.</summary>
    public ITimeFormatProvider? TimeFormat { get; init; }

    /// <summary>The clock.</summary>
    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Notifications for fleet import/export feedback.</summary>
    public INotificationService? Notifications { get; init; }

    /// <summary>Dispatches background callbacks onto the UI thread; runs inline when <see langword="null"/>.</summary>
    public Action<Action>? Dispatch { get; init; }

    /// <summary>Whether own ship's position is simulated.</summary>
    public bool IsOwnShipSimulated { get; init; }

    /// <summary>
    /// Dynamic probe for whether own ship's position is currently simulated.
    /// Takes precedence over <see cref="IsOwnShipSimulated"/> when set.
    /// </summary>
    public Func<bool>? IsOwnShipSimulatedProvider { get; init; }

    /// <summary>Turns own ship on.</summary>
    public Action? ShowOwnShip { get; init; }

    /// <summary>Opens the AIS inputs in the Library.</summary>
    public Action? ShowInputs { get; init; }

    /// <summary>Opens Settings › Vessels.</summary>
    public Action? EditLimits { get; init; }

    /// <summary>Opens the Vessels panel.</summary>
    public Action? ShowPanel { get; init; }

    /// <summary>Prompts for a JSON or CSV fleet file path to import.</summary>
    public Func<Task<string?>>? PickFleetImportFile { get; init; }

    /// <summary>Prompts for a JSON file path to export a fleet manifest.</summary>
    public Func<string, Task<string?>>? PickFleetExportJsonFile { get; init; }

    /// <summary>Prompts for a CSV file path to export a fleet table.</summary>
    public Func<string, Task<string?>>? PickFleetExportCsvFile { get; init; }

    /// <summary>Opens the Fleet Sources configuration dialog (#2226).</summary>
    public Action? ManageFleetSources { get; init; }
}
