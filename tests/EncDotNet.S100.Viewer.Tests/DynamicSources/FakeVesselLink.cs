using EncDotNet.S100.Viewer.Services.DynamicSources;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources;

/// <summary>An <see cref="IOwnShipVesselLink"/> whose status a test sets, recording what it is asked to do.</summary>
internal sealed class FakeVesselLink : IOwnShipVesselLink
{
    private HelmVesselStatus? _status;

    public HelmVesselStatus? Status
    {
        get => _status;
        set
        {
            _status = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? Changed;

    public List<(uint Mmsi, HelmVesselMode Mode)> Engaged { get; } = [];

    public int Releases { get; private set; }

    public PirateFollowOutcome Engage(uint mmsi, HelmVesselMode mode)
    {
        Engaged.Add((mmsi, mode));
        Status = new HelmVesselStatus(mmsi, Status?.Name, mode, DateTimeOffset.UnixEpoch, null);
        return PirateFollowOutcome.AppliedFix;
    }

    public void Release()
    {
        Releases++;
        Status = null;
    }
}
