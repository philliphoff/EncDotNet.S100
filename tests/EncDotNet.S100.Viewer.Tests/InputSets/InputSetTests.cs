using Avalonia.Controls;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.DynamicSources.Position;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.DynamicSources.Position;
using EncDotNet.S100.Viewer.Services.InputSets;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests.InputSets;

/// <summary>Sources used beside or in place of the user's inputs for a while (#2237).</summary>
public sealed class InputSetTests
{
    private static readonly string[] UsersInputs = ["ais vhf", "position gps", "sonar bow"];
    private static readonly string[] SetsInputs = ["ais input-set:a", "position input-set:p", "sonar input-set:s"];

    private readonly FakeAis _ais = new(DynamicSourceKind.Replayed);
    private readonly FakePosition _position = new(DynamicSourceKind.Replayed);
    private readonly FakeSonar _sonar = new("s", DynamicSourceKind.Live);

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private InputSet Set(InputSetMode mode) => new()
    {
        Name = "Harbour recording",
        Mode = mode,
        Ais = [new InputSetAisSource("a", _ais, AisAreaUse.Filter)],
        Positions = [new InputSetPositionSource("p", _position, PositionStandbyMode.HotStandby)],
        Sonars = [new InputSetSonar(_sonar) { TransducerDepth = 3 }],
    };

    [Fact]
    public async Task A_replacing_set_is_all_that_is_used_until_it_ends()
    {
        await using var rig = await InputSetRig.StartAsync();
        Assert.Equal(UsersInputs, rig.Connected);
        var bow = rig.UserSonars["bow"];
        await bow.WaitUntilConnectedAsync();
        rig.Sonar.State.Update(c => c with { Draught = 4 });
        var before = rig.Ais.SettingsText;
        var changes = 0;
        rig.Sets.Changed += (_, _) => changes++;

        var handle = await rig.Sets.ApplyAsync(Set(InputSetMode.Replace), Cancel);

        Assert.Equal(("Harbour recording", 1), (rig.Sets.Current?.Name, changes));
        Assert.Equal(SetsInputs, rig.Connected);
        Assert.False(bow.IsConnected);
        Assert.Equal((true, true), (_ais.IsConnected, _position.IsConnected));
        await _sonar.WaitUntilConnectedAsync();
        Assert.Equal([AisInputState.Held, AisInputState.Off], rig.Ais.Service.Inputs.Select(static i => i.State));
        Assert.Equal([PositionInputState.Held, PositionInputState.Off], rig.Position.Inputs.Select(static i => i.State));
        Assert.Equal(("bow", 3), (Assert.Single(rig.Sonar.State.Current.InputsOn).Id, Assert.Single(rig.Sonar.State.InUse.InputsOn).TransducerDepth));
        Assert.True(rig.Position.HasEnabledInputs);
        Assert.Null(rig.Ais.Service.Credit);

        // What says that the map isn't live goes by what is used.
        Assert.Equal(DynamicSourceKind.Replayed, Assert.Single(rig.Monitor.Inputs).Kind);

        // The user can't connect theirs, but what they change counts when it ends.
        rig.Ais.Service.SetOn("spare", true);
        rig.Ais.Service.SetOn("vhf", false);
        rig.Ais.Service.Retry("spare");
        rig.Position.SetOn("spare", true);
        rig.Position.Retry("gps");
        rig.Sonar.State.Update(static c => c.WithInputOn("spare", true) with { Draught = 5 });
        await rig.IdleAsync();
        rig.Sonar.Run(1);
        Assert.Equal(SetsInputs, rig.Connected);
        Assert.Equal(5, rig.Sonar.State.InUse.Draught);

        await handle.DisposeAsync();
        await rig.IdleAsync();
        rig.Sonar.Run(1);

        Assert.Equal(["ais spare", "position gps", "position spare", "sonar bow", "sonar spare"], rig.Connected);
        Assert.Equal((false, false, false), (_ais.IsConnected, _position.IsConnected, _sonar.IsConnected));
        Assert.Equal((null, 2), (rig.Sets.Current, changes));
        Assert.DoesNotContain("input-set", rig.Ais.SettingsText, StringComparison.Ordinal);
        Assert.NotEqual(before, rig.Ais.SettingsText);

        // Ending it again does nothing, and the next one can come.
        await handle.DisposeAsync();
        Assert.Equal(2, changes);
        await using var next = await rig.Sets.ApplyAsync(Set(InputSetMode.Replace), Cancel);
        Assert.Equal(SetsInputs, rig.Connected);
    }

    [Fact]
    public async Task An_adding_set_ranks_below_the_users_inputs()
    {
        await using var rig = await InputSetRig.StartAsync();
        var before = rig.Ais.SettingsText;

        var handle = await rig.Sets.ApplyAsync(Set(InputSetMode.Add), Cancel);

        Assert.Equal([.. SetsInputs.Concat(UsersInputs).Order(StringComparer.Ordinal)], rig.Connected.Order(StringComparer.Ordinal));
        await rig.UserSonars["bow"].WaitUntilConnectedAsync();
        Assert.Equal(["vhf", "input-set:a"], rig.Layer.ProviderStatuses.OrderByDescending(static s => s.Priority).Select(static s => s.ProviderId));
        Assert.Equal("gps", rig.Fixes.ProviderStatuses.MaxBy(static s => s.Priority)?.ProviderId);
        Assert.Equal(["vhf", "input-set:a"], rig.Monitor.Inputs.Select(static i => i.ProviderId));
        Assert.NotEqual(AisInputState.Held, rig.Ais.Service.Inputs[0].State);

        await handle.DisposeAsync();
        Assert.Equal(UsersInputs, rig.Connected);
        Assert.Equal(before, rig.Ais.SettingsText);
    }

    [Fact]
    public async Task What_a_set_reported_goes_with_it()
    {
        await using var rig = await InputSetRig.StartAsync();

        // A vessel from one of the user's inputs, which mustn't be among the recorded ones.
        var user = new FakeAis(DynamicSourceKind.Live);
        rig.Ais.Registry.RegisterProvider(new AisProviderEntry { ProviderId = "user", MessageSource = user });
        user.Report(1, DateTimeOffset.UtcNow);
        Assert.Single(rig.Layer.CurrentFeatures);

        var handle = await rig.Sets.ApplyAsync(Set(InputSetMode.Replace), Cancel);
        Assert.Empty(rig.Layer.CurrentFeatures);
        _ais.Report(2, DateTimeOffset.UtcNow);
        _position.Report(50, -1);
        Assert.Single(rig.Layer.CurrentFeatures);
        Assert.Equal((50, DynamicSourceKind.Replayed), (rig.OwnShip.Current?.Latitude, rig.OwnShip.Kind));

        await handle.DisposeAsync();

        Assert.Empty(rig.Layer.CurrentFeatures);
        Assert.Null(rig.Fixes.CurrentFix);
        Assert.Equal((10, DynamicSourceKind.Simulated), (rig.OwnShip.Current?.Latitude, rig.OwnShip.Kind));
    }

    [Fact]
    public async Task A_sonar_that_cannot_be_mixed_keeps_the_users_off_without_switching_them_off()
    {
        await using var rig = await InputSetRig.StartAsync();
        var set = Set(InputSetMode.Add) with { Sonars = [new InputSetSonar(new FakeSonar("s", DynamicSourceKind.Replayed))] };
        await using (await rig.Sets.ApplyAsync(set, Cancel))
        {
            Assert.Equal((DynamicSourceKind.Replayed, false), (rig.Sonar.State.InUse.SourceKind, rig.Sonar.State.InUse.HasRecordedPositions));
            Assert.False(rig.UserSonars["bow"].IsConnected);
            Assert.True(rig.Sonar.State.IsHeld(rig.Sonar.State.Current.Inputs.Single(static i => i.Id == "bow")));
        }

        rig.Sonar.Run(1);
        Assert.Equal("bow", Assert.Single(rig.Sonar.State.InUse.InputsOn).Id);
        await rig.UserSonars["bow"].WaitUntilConnectedAsync();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task When_one_part_fails_nothing_of_the_set_stays(bool isCancelled)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        var last = new LastHost(() =>
        {
            if (!isCancelled)
                throw new IOException("No such recording.");
            stop.Cancel();
            stop.Token.ThrowIfCancellationRequested();
        });
        await using var rig = await InputSetRig.StartAsync(last);

        var failure = await Record.ExceptionAsync(() => rig.Sets.ApplyAsync(Set(InputSetMode.Replace), stop.Token));

        Assert.True(isCancelled ? failure is OperationCanceledException : failure is IOException);
        await rig.IdleAsync();
        rig.Sonar.Run(1);
        Assert.Equal(["hold", "connect", "release", "resume"], last.Steps);
        Assert.Equal(UsersInputs, rig.Connected);
        Assert.Null(rig.Sets.Current);
        Assert.Equal((false, false, false), (_ais.IsConnected, _position.IsConnected, _sonar.IsConnected));

        // A failed one doesn't stand in the way.
        last.OnConnect = static () => { };
        await using var next = await rig.Sets.ApplyAsync(Set(InputSetMode.Replace), Cancel);
        Assert.Equal(SetsInputs, rig.Connected);
    }

    [Fact]
    public async Task Closing_ends_the_set_and_leaves_the_users_inputs_off()
    {
        await using var rig = await InputSetRig.StartAsync();
        var before = rig.Ais.SettingsText;
        var handle = await rig.Sets.ApplyAsync(Set(InputSetMode.Replace), Cancel);

        rig.Sets.Dispose();

        await rig.IdleAsync();
        Assert.Empty(rig.Connected);
        Assert.Equal((false, false, false), (_ais.IsConnected, _position.IsConnected, _sonar.IsConnected));
        await handle.DisposeAsync();
        await rig.IdleAsync();
        Assert.Empty(rig.Connected);
        Assert.Equal(before, rig.Ais.SettingsText);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => rig.Sets.ApplyAsync(Set(InputSetMode.Replace), Cancel));
    }

    [Fact]
    public async Task A_second_set_and_one_that_makes_no_sense_are_refused_before_anything_changes()
    {
        await using var rig = await InputSetRig.StartAsync();
        var set = Set(InputSetMode.Replace);
        await Assert.ThrowsAsync<ArgumentException>(() => rig.Sets.ApplyAsync(set with { Ais = [set.Ais[0], set.Ais[0]] }, Cancel));
        await Assert.ThrowsAsync<ArgumentException>(() => rig.Sets.ApplyAsync(
            set with { Sonars = [set.Sonars[0], new InputSetSonar(new FakeSonar("made up", DynamicSourceKind.Simulated))] }, Cancel));
        Assert.Equal(UsersInputs, rig.Connected);

        await using var handle = await rig.Sets.ApplyAsync(set, Cancel);
        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Sets.ApplyAsync(Set(InputSetMode.Add), Cancel));
        Assert.Equal(SetsInputs, rig.Connected);
    }

    [AvaloniaFact]
    public async Task Each_list_says_what_replaced_or_joined_the_inputs()
    {
        await using var rig = await InputSetRig.StartAsync();
        using var ais = rig.Ais.CreateList();
        using var position = new PositionInputsViewModel(
            rig.Position, reviewShell: null, dispatch: static action => Avalonia.Threading.Dispatcher.UIThread.Invoke(action));
        using var sonar = rig.Sonar.List();
        using var aisView = ViewHost.Show(new AisInputsView { DataContext = ais }, width: 340, height: 640);
        using var positionView = ViewHost.Show(new PositionInputsView { DataContext = position }, width: 340, height: 640);
        using var sonarView = ViewHost.Show(new SonarInputsView { DataContext = sonar }, width: 340, height: 640);
        AssertBanners(null, null, null);

        var handle = await rig.Sets.ApplyAsync(Set(InputSetMode.Replace), Cancel);
        const string replaced = "Harbour recording has replaced your inputs. They're disconnected until it ends. You can still change them here.";
        AssertBanners(replaced, replaced, replaced);
        Assert.Equal("Replaced by Harbour recording", ais.Summary.Text);
        Assert.Equal("Disconnected for now", sonar.Items.Single(static i => i.Id == "bow").StateText);
        Assert.Equal("Off", sonar.Items.Single(static i => i.Id == "spare").StateText);
        await handle.DisposeAsync();
        AssertBanners(null, null, null);
        Assert.NotEqual("Disconnected for now", sonar.Items.Single(static i => i.Id == "bow").StateText);

        // Only the kinds it adds to.
        const string added = "Harbour recording has added its own inputs to yours.";
        await using (await rig.Sets.ApplyAsync(Set(InputSetMode.Add) with { Positions = [] }, Cancel))
            AssertBanners(added, null, added);
        var recorded = Set(InputSetMode.Add) with { Sonars = [new InputSetSonar(new FakeSonar("s", DynamicSourceKind.Replayed))] };
        await using (await rig.Sets.ApplyAsync(recorded, Cancel))
            AssertBanners(added, added, "Harbour recording is using its own sonar. Yours are off until it ends.");

        void AssertBanners(string? aisText, string? positionText, string? sonarText)
        {
            Check(aisView, "AisInputs.InputSet", aisText);
            Check(positionView, "PositionInputs.InputSet", positionText);
            Check(sonarView, "SonarInputs.InputSet", sonarText);
        }

        static void Check(ViewHost host, string id, string? text)
        {
            host.Settle();
            Assert.Equal(text is not null, host.IsShown(id));
            if (text is not null)
                Assert.Equal(text, host.Find<TextBlock>(id).Text);
        }
    }

    private sealed class LastHost(Action onConnect) : IInputSetHost
    {
        public Action OnConnect { get; set; } = onConnect;

        public List<string> Steps { get; } = [];

        public Task HoldAsync(InputSet set) => Step("hold");

        public Task ConnectAsync(InputSet set)
        {
            Steps.Add("connect");
            OnConnect();
            return Task.CompletedTask;
        }

        public Task ReleaseAsync(InputSet set) => Step("release");

        public void Resume() => Steps.Add("resume");

        private Task Step(string name)
        {
            Steps.Add(name);
            return Task.CompletedTask;
        }
    }
}
