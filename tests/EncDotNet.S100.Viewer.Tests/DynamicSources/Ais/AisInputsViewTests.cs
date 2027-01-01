using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using EncDotNet.S100.Addins.Ais;
using EncDotNet.S100.Collections;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.ViewModels;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.Ais;

/// <summary>The list of AIS inputs in the Library, driven as a user drives it.</summary>
public sealed class AisInputsViewTests
{
    private static string[] Ids(AisInputService service) => [.. service.Inputs.Select(i => i.Id)];

    // By place in the list: a row that moved is elsewhere in the visual tree.
    private static Control Row(ViewHost host, int index) => host.Find<ListBox>("AisInputs.List").ContainerFromIndex(index)!;

    private static void SetThree(AisInputsTestContext context) => context.SetInputs(
        AisInputsTestContext.Receiver("a"), AisInputsTestContext.Receiver("b"), AisInputsTestContext.Receiver("c"));

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_recording_says_so_in_its_row_and_details_and_a_receiver_doesnt(bool on)
    {
        // Declared first so it's deleted last: Windows can't delete a file the service still reads.
        using var recording = new TempFile("!AIVDM,1,1,,B,15M67FC000G?ufbE`FepT@3n00Sa,0*5C\r\n");
        await using var context = new AisInputsTestContext();
        context.SetInputs(
            AisInputsTestContext.Receiver("tape", on: on, address: new Uri(recording.Path).AbsoluteUri),
            AisInputsTestContext.Receiver("boat", on: on));
        var service = context.Start();
        context.LoadLayer();
        await service.WhenIdleAsync();
        if (on)
        {
            await context.WaitForAsync("tape", i => i.State == AisInputState.Receiving, TestContext.Current.CancellationToken);
        }

        using var list = context.CreateList();
        using var host = ViewHost.Show(new AisInputsView { DataContext = list }, width: 340, height: 640);

        Assert.Equal([DynamicSourceKind.Replayed, DynamicSourceKind.Live], service.Inputs.Select(i => i.Status.Kind));
        var badge = Assert.Single(host.FindAll<TextBlock>("AisInputs.Row.NotLive"));
        Assert.Same(badge, host.Find<TextBlock>("AisInputs.Row.NotLive", Row(host, 0)));
        Assert.Equal(Strings.InputKind_Replayed, badge.Text);
        Assert.EndsWith(Strings.InputKind_Replayed, AutomationProperties.GetName(Row(host, 0)));
        Assert.DoesNotContain(Strings.InputKind_Replayed, AutomationProperties.GetName(Row(host, 1)));

        list.Selected = list.Items[0];
        host.Settle();
        Assert.Equal(Strings.AisInputs_ReplayedText, host.Find<SelectableTextBlock>("AisInputs.Details.NotLive").Text);
        list.Selected = list.Items[1];
        host.Settle();
        Assert.False(host.IsShown("AisInputs.Details.NotLive"));
    }

    private sealed class TempFile : IDisposable
    {
        public TempFile(string text) => File.WriteAllText(Path, text);

        public string Path { get; } = System.IO.Path.GetTempFileName();

        public void Dispose() => File.Delete(Path);
    }

    [AvaloniaFact]
    public async Task Alt_up_and_down_move_the_selected_input_and_the_focus_follows()
    {
        await using var context = new AisInputsTestContext();
        SetThree(context);
        var service = context.Start();
        using var list = context.CreateList();
        using var host = ViewHost.Show(new AisInputsView { DataContext = list }, width: 340, height: 640);
        host.Click(host.Find<TextBlock>("AisInputs.Row.State", Row(host, 2)));

        host.Press(PhysicalKey.ArrowUp, RawInputModifiers.Alt);
        Assert.Equal(["a", "c", "b"], Ids(service));
        host.Press(PhysicalKey.ArrowUp, RawInputModifiers.Alt);
        Assert.Equal(["c", "a", "b"], Ids(service));
        Assert.Equal("c", list.Selected?.Id);
        Assert.True(Row(host, 0).IsFocused);

        // It's at the top already.
        host.Press(PhysicalKey.ArrowUp, RawInputModifiers.Alt);
        host.Press(PhysicalKey.ArrowDown, RawInputModifiers.Alt);
        Assert.Equal(["a", "c", "b"], Ids(service));
    }

    [AvaloniaFact]
    public async Task Dragging_the_handle_drops_the_input_in_the_gap_that_is_shown()
    {
        await using var context = new AisInputsTestContext();
        SetThree(context);
        var service = context.Start();
        using var list = context.CreateList();
        using var host = ViewHost.Show(new AisInputsView { DataContext = list }, width: 340, height: 640);

        Drag(host, from: 0, to: 2, below: true, () => Assert.True(list.Items[2].IsDropAfter));
        Assert.Equal(["b", "c", "a"], Ids(service));
        Assert.Equal("a", list.Selected?.Id);
        Assert.All(list.Items, i => Assert.False(i.IsDropAfter || i.IsDropBefore));

        Drag(host, from: 2, to: 1, below: false, () => Assert.True(list.Items[1].IsDropBefore));
        Assert.Equal(["b", "a", "c"], Ids(service));

        // Back where it was.
        Drag(host, from: 1, to: 1, below: true, () => Assert.All(list.Items, i => Assert.False(i.IsDropAfter || i.IsDropBefore)));
        Assert.Equal(["b", "a", "c"], Ids(service));
    }

    private static void Drag(ViewHost host, int from, int to, bool below, Action whileDragging)
    {
        var handle = host.Find<Border>("AisInputs.Row.Handle", Row(host, from));
        var start = handle.TranslatePoint(new Point(handle.Bounds.Width / 2, handle.Bounds.Height / 2), host.Window)!.Value;
        var row = Row(host, to);
        var end = row.TranslatePoint(new Point(10, below ? row.Bounds.Height - 4 : 4), host.Window)!.Value;
        host.Window.MouseMove(start);
        host.Window.MouseDown(start, MouseButton.Left);
        host.Window.MouseMove(end);
        host.Settle();
        whileDragging();
        host.Window.MouseUp(end, MouseButton.Left);
        host.Settle();
    }

    [AvaloniaFact]
    public async Task The_row_menu_moves_edits_and_removes()
    {
        await using var context = new AisInputsTestContext();
        SetThree(context);
        var service = context.Start();
        using var list = context.CreateList();
        using var host = ViewHost.Show(new AisInputsView { DataContext = list }, width: 340, height: 640);

        var menu = host.RightClick(host.Find<TextBlock>("AisInputs.Row.State", Row(host, 1)));
        host.Click(host.Find<MenuItem>("AisInputs.RowMenu.MoveDown", menu));
        Assert.Equal(["a", "c", "b"], Ids(service));

        menu = host.RightClick(host.Find<TextBlock>("AisInputs.Row.State", Row(host, 2)));
        Assert.False(host.Find<MenuItem>("AisInputs.RowMenu.MoveDown", menu).IsEffectivelyEnabled);
        host.Click(host.Find<MenuItem>("AisInputs.RowMenu.Edit", menu));
        Assert.Contains("b", context.Dialog!.Title, StringComparison.Ordinal);

        menu = host.RightClick(host.Find<TextBlock>("AisInputs.Row.State", Row(host, 0)));
        host.Click(host.Find<MenuItem>("AisInputs.RowMenu.Remove", menu));
        Assert.Equal(["remove a"], context.Asked);
        Assert.Equal(["c", "b"], Ids(service));
        Assert.Equal("c", list.Selected?.Id);
    }

    [AvaloniaFact]
    public async Task The_switch_turns_an_input_on_and_counts_it()
    {
        await using var context = new AisInputsTestContext();
        SetThree(context);
        var service = context.Start();
        using var list = context.CreateList();
        using var host = ViewHost.Show(new AisInputsView { DataContext = list }, width: 340, height: 640);

        host.Click(host.Find<ToggleSwitch>("AisInputs.Row.Switch", Row(host, 1)));

        Assert.Equal([false, true, false], service.Inputs.Select(i => i.IsOn));
        Assert.Equal(
            string.Format(System.Globalization.CultureInfo.CurrentCulture, Strings.AisInputs_OnCountFormat, 1, 3),
            host.Find<TextBlock>("AisInputs.OnCount").Text);
        await service.WhenIdleAsync();
    }

    [AvaloniaFact]
    public async Task An_empty_list_offers_the_ways_in_and_the_dialog_adds_one()
    {
        await using var context = new AisInputsTestContext();
        var service = context.Start();
        using var list = context.CreateList();
        using var host = ViewHost.Show(new AisInputsView { DataContext = list }, width: 340, height: 640);
        Assert.False(host.IsShown("AisInputs.List"));

        host.Click(host.Find<Button>("AisInputs.FirstRun.Addin"));
        Assert.Contains(service.AddinsDirectory, host.Find<TextBlock>("AisInputs.Notice").Text, StringComparison.Ordinal);
        host.Click(host.Find<Button>("AisInputs.ShowFolder"));
        Assert.Equal(["folder " + service.AddinsDirectory], context.Asked);

        host.Click(host.Find<Button>("AisInputs.FirstRun.Receiver"));
        Assert.False(host.IsShown("AisInputs.Notice"));
        var dialog = context.Dialog!;
        using (var dialogHost = ViewHost.Show(new AisInputDialogView { DataContext = dialog }, width: 460, height: 420))
        {
            dialogHost.Click(dialogHost.Find<TextBox>("AisInputDialog.Address"));
            dialogHost.Type("udp:10110");
            dialogHost.Click(dialogHost.Find<CheckBox>("AisInputDialog.Use"));
            dialogHost.Click(dialogHost.Find<Button>("AisInputDialog.Save"));
        }

        host.Settle();
        Assert.Null(context.Dialog);
        Assert.Equal(Strings.AisInput_ReceiverName, list.Selected?.Name);
        Assert.True(host.IsShown("AisInputs.List"));
        Assert.True(host.IsShown("AisInputs.Details.SwitchOn"));
        Assert.Null(service.Inputs.Single().Settings.Options);
    }

    [AvaloniaFact]
    public async Task The_dialog_tests_a_remote_endpoint_and_refuses_http_to_another_computer()
    {
        await using var context = new AisInputsTestContext();
        var tried = new List<Uri>();
        var dialog = new AisInputDialogViewModel(context.Service, AisInputKind.Remote, null, (address, _) =>
        {
            tried.Add(address);
            return Task.FromResult(new AisEndpointProbeResult { Manifest = AisInputsTestContext.Manifest() });
        });
        using var host = ViewHost.Show(new AisInputDialogView { DataContext = dialog }, width: 460, height: 640);
        var address = host.Find<TextBox>("AisInputDialog.Address");

        host.Click(address);
        host.Type("http://192.168.4.20:7443");
        Assert.Equal("Use https for another computer. http works only with localhost. (SND3018)", host.Find<TextBlock>("AisInputDialog.AddressError").Text);
        Assert.False(host.Find<Button>("AisInputDialog.Test").IsEffectivelyEnabled);
        Assert.False(host.Find<Button>("AisInputDialog.Save").IsEffectivelyEnabled);

        address.Text = "http://localhost:7443";
        host.Settle();
        host.Click(host.Find<Button>("AisInputDialog.Test"));
        Assert.Equal([new Uri("http://localhost:7443")], tried);
        Assert.True(host.IsShown("AisInputDialog.TestResult"));
        Assert.Equal('•', host.Find<TextBox>("AisInputDialog.Option.Password").PasswordChar);
    }

    [AvaloniaFact]
    public async Task The_details_offer_what_the_state_calls_for()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var context = new AisInputsTestContext();
        context.SetInputs(
            AisInputsTestContext.Remote("old", "http://192.0.2.7:7443"),
            AisInputsTestContext.Remote("gone", "http://localhost:1"),
            new AisInputSettings { Id = AisInputService.AisStreamInputId, Kind = AisInputKind.AisStream });
        context.AddAddin("broken", "no-such-program-here", [], allow: true);
        context.AddAddin("unreviewed", "no-such-program-here", [], allow: false);
        var service = context.Start();
        context.LoadLayer();
        await context.WaitForAsync("gone", i => i.State == AisInputState.Retrying, ct);
        await context.WaitForAsync("broken", i => i.State == AisInputState.Stopped, ct);
        using var list = context.CreateList();
        using var host = ViewHost.Show(new AisInputsView { DataContext = list }, width: 340, height: 900);

        Assert.Equal("old", list.Selected?.Id);
        Assert.Equal(["MustEdit"], Actions(host));
        list.Select("gone");
        Assert.Equal(["TryNow", "Edit", "ShowInLogs"], Actions(host));
        Assert.True(host.IsShown("AisInputs.Details.Problem"));
        Assert.Equal("SND3002", host.Find<SelectableTextBlock>("ErrorHelp.Code").Text);
        host.Click(host.Find<Button>("ErrorHelp.Link"));
        Assert.EndsWith("#snd3002", Assert.Single(context.Urls.Opened), StringComparison.Ordinal);
        host.Click(host.Find<Button>("AisInputs.Details.ShowInLogs"));
        Assert.Equal(["logs"], context.Asked);
        list.Select("broken");
        Assert.Equal(["StartAgain", "ShowInLogs"], Actions(host));
        list.Select("unreviewed");
        Assert.Equal(["Review"], Actions(host));
        host.Click(host.Find<Button>("AisInputs.Details.Review"));
        Assert.Equal("unreviewed", context.ReviewedAddin?.Id);
        list.Select(AisInputService.AisStreamInputId);
        Assert.Equal(["EnterKey"], Actions(host));
        host.Click(host.Find<Button>("AisInputs.Details.EnterKey"));

        var dialog = context.Dialog!;
        dialog.Options.Single(o => o.IsSecret).Text = "test-key";
        await dialog.SaveCommand.ExecuteAsync(null);
        await context.WaitForAsync(AisInputService.AisStreamInputId, i => i.State == AisInputState.WaitingForZoom, ct);
        Assert.Equal(["ZoomToOwnShip", "Edit"], Actions(host));
        service.SetOn("gone", false);
        list.Select("gone");
        Assert.Equal(["SwitchOn", "Edit"], Actions(host));
    }

    private static string[] Actions(ViewHost host)
    {
        host.Settle();
        const string prefix = "AisInputs.Details.";
        return
        [
            .. host.All<Button>()
                .Where(b => b.IsEffectivelyVisible)
                .Select(b => AutomationProperties.GetAutomationId(b) ?? string.Empty)
                .Where(id => id.StartsWith(prefix, StringComparison.Ordinal))
                .Select(id => id[prefix.Length..]),
        ];
    }

    [AvaloniaFact]
    public async Task The_Library_shows_the_inputs_for_the_AIS_feed_and_their_summary_in_the_tree()
    {
        await using var context = new AisInputsTestContext();
        SetThree(context);
        context.Start();
        using var files = new LibraryTestContext();
        using var library = files.CreateService();
        library.Initialize();
        library.AddCollection("Live feeds",
        [
            new LiveFeedSource(Guid.NewGuid(), "AIS targets", AisSource.Id),
            new LiveFeedSource(Guid.NewGuid(), "Buoys", "ndbc"),
        ]);
        // The panel dispatches inline, so the indexing worker must not be raising changes while it is built and shown.
        await library.WhenIdle();
        using var list = context.CreateList();
        using var panel = TestLibrary.Panel(
            library, new RecordingLibraryImporter(), new FakeLibraryLoader(), new FakeLibraryDownloader(), action => action(), coalesce: action => action(),
            time: TimeProvider.System, feedHealth: null, notifications: null, viewTime: null, timeFormat: null, sync: null, aisInputs: list);
        using var host = ViewHost.Show(new LibraryPanelView { DataContext = panel }, width: 340, height: 900);
        Assert.False(host.IsShown("AisInputs.List"));

        panel.ShowAisInputs("b");
        host.Settle();

        Assert.True(host.IsShown("AisInputs.List"));
        Assert.False(host.IsShown("ItemList"));
        Assert.False(host.IsShown("Library.LiveFeedSettings"));
        Assert.Equal("b", list.Selected?.Id);
        Assert.Equal(Strings.AisInputs_Summary_NoneOn, panel.Tree.SelectedNode?.StatusLine);

        panel.Tree.SelectedNode = panel.Tree.Nodes[0].Children[1];
        host.Settle();
        Assert.False(host.IsShown("AisInputs.List"));
        Assert.True(host.IsShown("Library.LiveFeedSettings"));
    }
}
