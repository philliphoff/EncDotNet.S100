using EncDotNet.S100.Quantities;
using EncDotNet.S100.Viewer.Services.DynamicSources.OwnShip;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.OwnShip;

public sealed class HelmViewModelTests
{
    private sealed class FakeProvider : IOwnShipPositionProvider
    {
        public OwnShipPosition? Current { get; private set; }
        public event EventHandler<OwnShipPosition>? Updated;

        public void Push(OwnShipPosition fix)
        {
            Current = fix;
            Updated?.Invoke(this, fix);
        }
    }

    private sealed class FakeHelmState : IOwnShipHelmState
    {
        public bool IsHeld { get; set; }
        public double OrderedCourseDeg { get; set; }
        public double OrderedSpeedMs { get; set; }
        public double ResumeSpeedMs { get; set; }
        public double TurnRateDegPerSec { get; set; }
    }

    private sealed record HelmCall(string Method, double A = 0, double B = 0);

    private sealed class RecordingHelm : IOwnShipHelm
    {
        public List<HelmCall> Calls { get; } = new();

        public void SetState(double latitude, double longitude, double? courseOverGroundDeg = null, double? speedOverGroundMs = null, double? headingDeg = null)
            => Calls.Add(new HelmCall(nameof(SetState), latitude, longitude));
        public void SetCourse(double courseDeg) => Calls.Add(new HelmCall(nameof(SetCourse), courseDeg));
        public void NudgeCourse(double deltaDeg) => Calls.Add(new HelmCall(nameof(NudgeCourse), deltaDeg));
        public void SetSpeed(double speedMs) => Calls.Add(new HelmCall(nameof(SetSpeed), speedMs));
        public void NudgeSpeed(double deltaMs) => Calls.Add(new HelmCall(nameof(NudgeSpeed), deltaMs));
        public void SetTurnRate(double degreesPerSecond) => Calls.Add(new HelmCall(nameof(SetTurnRate), degreesPerSecond));
        public void SteerToward(double latitude, double longitude) => Calls.Add(new HelmCall(nameof(SteerToward), latitude, longitude));
        public void Hold() => Calls.Add(new HelmCall(nameof(Hold)));
        public void Resume() => Calls.Add(new HelmCall(nameof(Resume)));
    }

    private static OwnShipPosition Fix(
        double lat = 50.0, double lon = -1.0, double cog = 90.0, double sogMs = 5.0, double? heading = null)
        => new(lat, lon, Angle.FromDegrees(cog), Speed.FromMetresPerSecond(sogMs), DateTimeOffset.UnixEpoch,
            heading is { } h ? Angle.FromDegrees(h) : null);

    [Fact]
    public void Constructor_SeedsFieldsFromOrderedState()
    {
        var provider = new FakeProvider();
        provider.Push(Fix(cog: 100.0, sogMs: 2.0));
        var state = new FakeHelmState
        {
            OrderedCourseDeg = 123.0,
            OrderedSpeedMs = Speed.FromKnots(8.0).TotalMetresPerSecond,
            TurnRateDegPerSec = 1.5,
        };

        using var vm = new HelmViewModel(provider, new RecordingHelm(), state);

        Assert.Equal(123.0, vm.CourseDeg, 3);
        Assert.Equal(8.0, vm.SpeedKn, 3);
        Assert.Equal(1.5, vm.TurnRateDegPerSec, 3);
        Assert.False(vm.IsHeld);
        Assert.Contains("100", vm.CourseText);
    }

    [Fact]
    public void SpeedField_IsInKnots_AndOrdersMetresPerSecond()
    {
        var provider = new FakeProvider();
        provider.Push(Fix(sogMs: 5.0));
        var helm = new RecordingHelm();
        var state = new FakeHelmState { OrderedSpeedMs = 5.0 };

        using var vm = new HelmViewModel(provider, helm, state);

        // 5 m/s is 9.7 kn: the field and the readout agree.
        Assert.Equal(9.72, vm.SpeedKn, 2);
        Assert.Equal("9.7 kn", vm.SpeedText);

        helm.Calls.Clear();
        vm.SpeedKn = 6.0;
        var call = Assert.Single(helm.Calls, c => c.Method == nameof(IOwnShipHelm.SetSpeed));
        Assert.Equal(Speed.FromKnots(6.0).TotalMetresPerSecond, call.A, 9);
    }

    [Fact]
    public void DuringATurn_CourseFieldKeepsOrderedCourse_ReadoutIsLive()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(Fix(cog: 0.0, sogMs: 5.0));
        using var vm = new HelmViewModel(provider, provider, provider);

        vm.CourseDeg = 90.0;            // ordered: turn to 090 at 3 °/s
        provider.Tick(TimeSpan.FromSeconds(10)); // 30° into the turn

        Assert.Equal(90.0, vm.CourseDeg, 3);
        Assert.Contains("030", vm.CourseText);
        Assert.Equal(30.0, provider.Current!.CourseOverGround!.Value.TotalDegrees, 6);
    }

    [Fact]
    public void Hold_ShowsZeroOrderedSpeed_AndTheSpeedToResume()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(
            Fix(cog: 90.0, sogMs: Speed.FromKnots(6.5).TotalMetresPerSecond));
        using var vm = new HelmViewModel(provider, provider, provider);

        vm.HoldResumeCommand.Execute(null);

        Assert.True(vm.IsHeld);
        Assert.Equal(0.0, vm.SpeedKn, 3);
        Assert.Contains("6.5", vm.HeldText);
        Assert.Equal("0.0 kn", vm.SpeedText);

        vm.HoldResumeCommand.Execute(null);

        Assert.False(vm.IsHeld);
        Assert.Equal(6.5, vm.SpeedKn, 2);
        Assert.Equal(string.Empty, vm.HeldText);
    }

    [Fact]
    public void TypingASpeedWhileHeld_EndsTheHold()
    {
        using var provider = SteerableOwnShipPositionProvider.CreateManual(Fix(cog: 90.0, sogMs: 3.0));
        using var vm = new HelmViewModel(provider, provider, provider);
        vm.HoldResumeCommand.Execute(null);

        vm.SpeedKn = 4.0;

        Assert.False(vm.IsHeld);
        Assert.Equal(4.0, Speed.FromMetresPerSecond(provider.OrderedSpeedMs).TotalKnots, 6);
    }

    [Fact]
    public void UserEditingCourse_CallsHelm()
    {
        var provider = new FakeProvider();
        provider.Push(Fix(cog: 90.0));
        var helm = new RecordingHelm();

        using var vm = new HelmViewModel(provider, helm, new FakeHelmState());
        helm.Calls.Clear();

        vm.CourseDeg = 200.0;

        Assert.Contains(helm.Calls, c => c.Method == nameof(IOwnShipHelm.SetCourse) && c.A == 200.0);
    }

    [Fact]
    public void UserTogglingHold_CallsHelm()
    {
        var provider = new FakeProvider();
        provider.Push(Fix());
        var helm = new RecordingHelm();

        using var vm = new HelmViewModel(provider, helm, new FakeHelmState());
        helm.Calls.Clear();

        vm.IsHeld = true;
        Assert.Contains(helm.Calls, c => c.Method == nameof(IOwnShipHelm.Hold));

        vm.IsHeld = false;
        Assert.Contains(helm.Calls, c => c.Method == nameof(IOwnShipHelm.Resume));
    }

    [Fact]
    public void PortAndStarboardCommands_NudgeCourse()
    {
        var provider = new FakeProvider();
        provider.Push(Fix());
        var helm = new RecordingHelm();

        using var vm = new HelmViewModel(provider, helm, new FakeHelmState());
        helm.Calls.Clear();

        vm.PortCommand.Execute(null);
        vm.StarboardCommand.Execute(null);

        Assert.Contains(helm.Calls, c => c.Method == nameof(IOwnShipHelm.NudgeCourse) && c.A < 0);
        Assert.Contains(helm.Calls, c => c.Method == nameof(IOwnShipHelm.NudgeCourse) && c.A > 0);
    }

    [Fact]
    public void Refresh_FromPushedFix_DoesNotFeedBackToHelm()
    {
        var provider = new FakeProvider();
        provider.Push(Fix(cog: 90.0, sogMs: 5.0));
        var helm = new RecordingHelm();
        var state = new FakeHelmState { OrderedSpeedMs = 5.0 };

        using var vm = new HelmViewModel(provider, helm, state);
        helm.Calls.Clear();

        // An external actor (MCP/gesture/pirate) drives the helm and a new
        // fix is published; seeding the bound fields must not re-issue
        // helm commands.
        state.OrderedCourseDeg = 270.0;
        state.OrderedSpeedMs = Speed.FromKnots(9.0).TotalMetresPerSecond;
        state.TurnRateDegPerSec = 3.0;
        provider.Push(Fix(cog: 270.0, sogMs: 9.0));

        Assert.Equal(270.0, vm.CourseDeg, 3);
        Assert.Equal(9.0, vm.SpeedKn, 3);
        Assert.Equal(3.0, vm.TurnRateDegPerSec, 3);
        Assert.Empty(helm.Calls);
    }

    [Fact]
    public void HeadingReadout_PrefersHeadingOverCourse()
    {
        var provider = new FakeProvider();
        provider.Push(Fix(cog: 90.0, heading: 80.0));

        using var vm = new HelmViewModel(provider, new RecordingHelm(), new FakeHelmState());

        Assert.Contains("080", vm.HeadingText);
        Assert.Contains("090", vm.CourseText);
    }
}
