using EncDotNet.S100.Addins.Host;
using EncDotNet.S100.Collections;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Secrets;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.Ais;

/// <summary>The AIS inputs: order, on and off, what earlier versions saved, secrets, and the sample add-in end to end.</summary>
public sealed class AisInputServiceTests
{
    private const string KeyName = ViewerSettingsService.AisApiKeySecretName;
    private const string SampleId = "sample.ais.simulator";

    [Fact]
    public async Task Earlier_settings_become_inputs_in_their_priority_order()
    {
        await using var context = new AisInputsTestContext();
        context.Settings.AisOverlay = new AisOverlaySettings
        {
            ApiKey = "plain-key",
            ActivationViewportSpanDegrees = 12.5,
            RemoteGrpcEndpoints =
            [
                new AisRemoteEndpointSettings { Id = "low", DisplayName = "Low", Endpoint = "http://elsewhere.example:1", Priority = 5 },
                new AisRemoteEndpointSettings { Id = "high", Endpoint = "https://high.example:1", Priority = 90, Options = new() { ["A"] = "1" } },
            ],
        };
        context.AddAddin("broken", "no-such-program-here", []);
        context.Environment[AisFeedOptions.NmeaInputEnvironmentVariable] = "tcp://127.0.0.1:1";

        var service = context.Start();

        Assert.Equal(["nmea-ais", "high", AisInputService.AisStreamInputId, "low", "broken"], service.Inputs.Select(i => i.Id));
        // Built-in / remote inputs start on; newly discovered unreviewed add-in stays off until reviewed.
        Assert.All(service.Inputs.Where(i => i.Kind != AisInputKind.Addin), i => Assert.True(i.IsOn));
        var broken = service.Inputs.Single(i => i.Id == "broken");
        Assert.False(broken.IsOn);
        Assert.Equal(AisInputState.NeedsReview, broken.State);
        Assert.Equal(12.5, service.WidestArea);
        Assert.Equal("plain-key", context.Secrets.Read(KeyName));
        Assert.DoesNotContain("plain-key", context.SettingsText, StringComparison.Ordinal);

        // The same inputs come back, and nothing is moved twice.
        var again = await context.RestartAsync();
        Assert.Equal(5, again.Inputs.Count);
        Assert.Equal("1", again.Inputs.Single(i => i.Id == "high").Settings.Options?["A"]);
        Assert.Equal("Low", again.Inputs.Single(i => i.Id == "low").Name);
        Assert.Null(context.Settings.AisOverlay!.RemoteGrpcEndpoints);
        Assert.Null(context.Settings.AisOverlay.ApiKey);
    }

    [Fact]
    public async Task The_AIS_feeds_own_options_become_inputs()
    {
        await using var context = new AisInputsTestContext();
        using var files = new LibraryTestContext();
        using var library = files.CreateService();
        library.Initialize();
        context.Secrets.Write(KeyName, "stored-key");
        library.AddCollection("Live feeds",
        [
            new LiveFeedSource(Guid.NewGuid(), null, AisSource.Id)
            {
                Options = new Dictionary<string, string>
                {
                    ["ApiKey"] = SecretReference.For(KeyName),
                    ["NmeaInput"] = "tcp://127.0.0.1:1",
                    ["ActivationSpanDegrees"] = "7",
                },
            },
        ]);
        context.Library = library;

        var service = context.Start();

        Assert.Equal([AisInputKind.Receiver, AisInputKind.AisStream], service.Inputs.Select(i => i.Kind));
        Assert.Equal("tcp://127.0.0.1:1", service.Inputs[0].Settings.Address);
        Assert.Equal(SecretReference.For(KeyName), service.Inputs[1].Settings.Options?[AisInputService.ApiKeyOption]);
        Assert.Equal(7, service.WidestArea);
        Assert.Equal("stored-key", context.Secrets.Read(KeyName));
        Assert.Null(Assert.IsType<LiveFeedSource>(library.Collections.Single().Sources.Single().Definition).Options);
    }

    [Fact]
    public async Task A_plain_key_stays_where_it_was_when_there_is_no_secret_store()
    {
        await using var context = new AisInputsTestContext { Secrets = new UnavailableSecretStore() };
        context.Settings.AisOverlay = new AisOverlaySettings { ApiKey = "plain-key" };

        var service = context.Start();
        await service.WhenIdleAsync();

        Assert.Equal("plain-key", context.Settings.AisOverlay.ApiKey);
        var input = Assert.Single(service.Inputs);
        Assert.Null(input.Settings.Options?.GetValueOrDefault(AisInputService.ApiKeyOption));
        Assert.NotEqual(AisInputState.KeyNeeded, input.State);

        // A new one can't be saved safely, so it isn't.
        Assert.Throws<SecretStoreException>(() => service.Save(
            input.Settings with { Options = new() { [AisInputService.ApiKeyOption] = "new-key" } }, AisInputService.AisStreamFields));
        Assert.DoesNotContain("new-key", context.SettingsText, StringComparison.Ordinal);

        service.Remove(input.Id);
        Assert.Null(context.Settings.AisOverlay.ApiKey);
    }

    [Fact]
    public async Task Without_anything_configured_the_list_is_empty_and_the_layer_still_loads()
    {
        await using var context = new AisInputsTestContext();
        var service = context.Start();

        var processor = Assert.IsAssignableFrom<IHostedDatasetProcessor>(
            AisSource.Registration(() => service.WidestArea).Create(new SourceCreationContext()));

        Assert.Empty(service.Inputs);
        Assert.Null(service.WidestArea);
        await processor.DisposeAsync();

        // Elsewhere, with no list to add an input to, it still says what's missing.
        Assert.Throws<InvalidOperationException>(() => S100Sources.AisStream.Create(new SourceCreationContext()));
    }

    [Fact]
    public async Task A_new_order_is_saved_and_ranks_the_connected_providers_without_replacing_them()
    {
        await using var context = new AisInputsTestContext();
        context.SetInputs(AisInputsTestContext.Receiver("a", on: true), AisInputsTestContext.Receiver("b", on: true), AisInputsTestContext.Receiver("c"));
        var service = context.Start();
        var layer = context.LoadLayer();
        await service.WhenIdleAsync();
        var before = context.Registry.Providers.ToDictionary(p => p.ProviderId, p => p.MessageSource);

        service.Move("b", 0);

        Assert.Equal(["b", "a", "c"], service.Inputs.Select(i => i.Id));
        Assert.Equal(["b", "a"], layer.ProviderStatuses.OrderByDescending(p => p.Priority).Select(p => p.ProviderId));
        Assert.All(context.Registry.Providers, p => Assert.Same(before[p.ProviderId], p.MessageSource));
        Assert.Equal(["b", "a", "c"], (await context.RestartAsync()).Inputs.Select(i => i.Id));
    }

    [Fact]
    public async Task Only_inputs_that_are_on_are_connected()
    {
        await using var context = new AisInputsTestContext();
        context.SetInputs(AisInputsTestContext.Receiver("a", on: true), AisInputsTestContext.Receiver("b"));
        var service = context.Start();
        var layer = context.LoadLayer();
        await service.WhenIdleAsync();
        Assert.Equal(["a"], layer.ProviderStatuses.Select(p => p.ProviderId));
        Assert.Equal(AisInputState.Off, service.Inputs[1].State);

        service.SetOn("b", true);
        service.SetOn("a", false);
        await service.WhenIdleAsync();

        Assert.Equal(["b"], layer.ProviderStatuses.Select(p => p.ProviderId));
        Assert.Equal([false, true], (await context.RestartAsync()).Inputs.Select(i => i.IsOn));
    }

    [Fact]
    public async Task An_unencrypted_address_on_another_computer_is_never_tried()
    {
        await using var context = new AisInputsTestContext();
        context.SetInputs(AisInputsTestContext.Remote("pi", "http://192.0.2.7:7443"));
        var service = context.Start();
        context.LoadLayer();
        await service.WhenIdleAsync();

        Assert.Equal(AisInputState.NeedsHttps, service.Inputs[0].State);
        Assert.Empty(context.Registry.Providers);
        service.Retry("pi");
        await service.WhenIdleAsync();
        Assert.Empty(context.Registry.Providers);
    }

    [Fact]
    public void Open_Waters_attribution_is_the_credit_only_while_an_Open_Waters_input_is_on()
    {
        var openWaters = new AisInputSettings { Id = AisInputService.OpenWatersInputId, Kind = AisInputKind.OpenWaters };
        var aisStream = new AisInputSettings { Id = "aisstream", Kind = AisInputKind.AisStream };

        Assert.Equal(
            EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters.OpenWatersMessageSource.Attribution,
            AisInputService.CreditOf([aisStream, openWaters]));
        Assert.Null(AisInputService.CreditOf([aisStream]));
        Assert.Null(AisInputService.CreditOf([aisStream, openWaters with { IsOn = false }]));
    }

    [Fact]
    public async Task Open_Waters_needs_no_key_and_waits_for_a_view_within_its_narrower_limit()
    {
        await using var context = new AisInputsTestContext();
        context.SetInputs(new AisInputSettings { Id = AisInputService.OpenWatersInputId, Kind = AisInputKind.OpenWaters });
        var service = context.Start();
        context.LoadLayer();
        await service.WhenIdleAsync();

        var input = Assert.Single(service.Inputs);
        Assert.Equal(AisInputState.WaitingForZoom, input.State);
        Assert.Equal("Open Waters", input.Name);
        Assert.Equal(AisInputService.OpenWatersInputId, Assert.Single(context.Registry.Providers).ProviderId);
        Assert.Equal(OpenWatersFeedOptions.DefaultActivationSpanDegrees, service.WidestArea);
    }

    [Fact]
    public async Task The_widest_internet_feed_sets_the_view_the_layer_runs_in()
    {
        await using var context = new AisInputsTestContext();
        context.SetInputs(
            new AisInputSettings { Id = AisInputService.OpenWatersInputId, Kind = AisInputKind.OpenWaters },
            new AisInputSettings
            {
                Id = AisInputService.AisStreamInputId,
                Kind = AisInputKind.AisStream,
                Options = new() { [AisInputService.ApiKeyOption] = "test-key", [AisInputService.SpanOption] = "30" },
            });
        var service = context.Start();

        Assert.Equal(30, service.WidestArea);
        service.SetOn(AisInputService.AisStreamInputId, false);
        Assert.Equal(OpenWatersFeedOptions.DefaultActivationSpanDegrees, service.WidestArea);
        service.Save(
            service.Inputs[0].Settings with { Options = new() { [AisInputService.SpanOption] = "0" } },
            AisInputService.OpenWatersFields);
        Assert.Null(service.WidestArea);
    }

    [Fact]
    public async Task Aisstream_at_another_endpoint_needs_no_key_and_goes_by_its_host()
    {
        await using var context = new AisInputsTestContext();
        context.SetInputs(new AisInputSettings
        {
            Id = AisInputService.AisStreamInputId,
            Kind = AisInputKind.AisStream,
            Options = new() { [AisInputService.EndpointOption] = "wss://ais.openwaters.io/v0/stream" },
        });
        var service = context.Start();
        context.LoadLayer();
        await service.WhenIdleAsync();

        var input = Assert.Single(service.Inputs);
        Assert.Equal(AisInputState.WaitingForZoom, input.State);
        Assert.Equal("ais.openwaters.io", input.Name);
        Assert.Single(context.Registry.Providers);
    }

    [Fact]
    public async Task An_endpoint_that_isnt_a_websocket_needs_settings()
    {
        await using var context = new AisInputsTestContext();
        context.SetInputs(new AisInputSettings
        {
            Id = AisInputService.OpenWatersInputId,
            Kind = AisInputKind.OpenWaters,
            Options = new() { [AisInputService.EndpointOption] = "https://ais.openwaters.io/v1/stream" },
        });
        var service = context.Start();
        context.LoadLayer();
        await service.WhenIdleAsync();

        Assert.Equal(AisInputState.NeedsSettings, Assert.Single(service.Inputs).State);
        Assert.Empty(context.Registry.Providers);
    }

    [Fact]
    public async Task Aisstream_needs_a_key_and_then_an_area_but_a_receiver_waits_for_neither()
    {
        await using var context = new AisInputsTestContext();
        context.SetInputs(
            new AisInputSettings { Id = AisInputService.AisStreamInputId, Kind = AisInputKind.AisStream },
            AisInputsTestContext.Receiver("nmea", on: true));
        var service = context.Start();
        context.LoadLayer();
        await service.WhenIdleAsync();
        Assert.Equal(AisInputState.KeyNeeded, service.Inputs[0].State);
        await context.WaitForAsync("nmea", i => i.State == AisInputState.Quiet, TestContext.Current.CancellationToken);

        service.Save(service.Inputs[0].Settings with { Options = new() { [AisInputService.ApiKeyOption] = "test-key" } }, AisInputService.AisStreamFields);
        await service.WhenIdleAsync();

        Assert.Equal(AisInputState.WaitingForZoom, service.Inputs[0].State);
        Assert.Equal(AisFeedOptions.DefaultActivationSpanDegrees, service.WidestArea);
        service.SetOn(AisInputService.AisStreamInputId, false);
        Assert.Null(service.WidestArea);
    }

    [Fact]
    public async Task Secrets_go_to_the_store_and_leave_it_with_the_input()
    {
        await using var context = new AisInputsTestContext();
        var service = context.Start();
        var fields = AddinOptionSchemaMapper.ToSourceOptionFields(AisInputsTestContext.Manifest());
        var remote = AisInputsTestContext.Remote("pi", "https://pi.example:1", on: false, options: new() { ["Password"] = "hunter2", ["Baud"] = "4800" });

        service.Save(remote, fields);

        var saved = service.Inputs[0].Settings;
        Assert.Equal("sc-secret:ais.input.pi.Password", saved.Options?["Password"]);
        Assert.Equal("hunter2", context.Secrets.Read("ais.input.pi.Password"));
        Assert.DoesNotContain("hunter2", context.SettingsText, StringComparison.Ordinal);

        // Saved without it, as after another address was typed.
        service.Save(saved with { Options = new() { ["Baud"] = "9600" } }, fields);
        Assert.Null(context.Secrets.Read("ais.input.pi.Password"));

        service.Save(remote, fields);
        service.Remove("pi");
        Assert.Null(context.Secrets.Read("ais.input.pi.Password"));
        Assert.Empty(service.Inputs);
    }

    [Fact]
    public async Task Removing_an_input_leaves_secrets_that_are_not_its_own()
    {
        await using var context = new AisInputsTestContext();
        context.Secrets.Write("another.feed", "keep");
        context.SetInputs(AisInputsTestContext.Remote("pi", "https://pi.example:1", on: false, options: new() { ["Password"] = "sc-secret:another.feed" }));

        context.Start().Remove("pi");

        Assert.Equal("keep", context.Secrets.Read("another.feed"));
    }

    [Fact]
    public async Task An_add_in_that_cannot_start_stays_in_the_list_and_can_be_started_again()
    {
        await using var context = new AisInputsTestContext();
        context.AddAddin("broken", "no-such-program-here", [], allow: true);
        var service = context.Start();
        // Lazy loading: allowed add-in does not spawn until the AIS layer is loaded on the map.
        await service.WhenIdleAsync();
        Assert.Equal(AisInputState.NotOnMap, Assert.Single(service.Inputs).State);

        context.LoadLayer();
        await service.WhenIdleAsync();

        var input = Assert.Single(service.Inputs);
        Assert.Equal(AisInputState.Stopped, input.State);
        Assert.False(string.IsNullOrWhiteSpace(input.Status.Connection.Error));
        Assert.Equal("broken from disk", input.Name);
        Assert.False(input.CanRemove);

        service.Retry("broken");
        await service.WhenIdleAsync();
        Assert.Equal(AisInputState.Stopped, Assert.Single(service.Inputs).State);
    }

    [Fact]
    public async Task The_sample_add_in_requires_opt_in_approval_and_runs_lazily_only_while_layer_and_input_are_on()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var context = new AisInputsTestContext();
        var service = context.Start();
        Assert.Empty(service.FindAddins());

        // Discovery lists the new add-in without starting it.
        context.AddSampleAddin(allow: false);
        Assert.Equal([SampleId], service.FindAddins());
        await service.WhenIdleAsync();
        var unreviewed = Assert.Single(service.Inputs);
        Assert.False(unreviewed.IsOn);
        Assert.Equal(AisInputState.NeedsReview, unreviewed.State);
        Assert.False(service.AddinManager.Get(SampleId)!.IsRunning);

        // Switching on an unreviewed add-in is ignored until approved.
        service.SetOn(SampleId, true);
        Assert.False(service.Inputs[0].IsOn);

        // Allowing it while AIS is NOT on the map keeps it idle (NotOnMap, no process).
        service.AddinManager.Allow(SampleId);
        service.SetOn(SampleId, true);
        await service.WhenIdleAsync();
        Assert.Equal(AisInputState.NotOnMap, service.Inputs[0].State);
        Assert.False(service.AddinManager.Get(SampleId)!.IsRunning);

        // Loading the AIS layer starts the approved add-in lazily.
        var layer = context.LoadLayer();
        var receiving = await context.WaitForAsync(SampleId, i => i.State == AisInputState.Receiving, ct);
        Assert.Equal("Sample Out-of-Proc AIS Simulator", receiving.Name);
        Assert.NotEmpty(await AisInputsTestContext.WaitForFeaturesAsync(layer, ct));

        // Its options are its own to check, and secrets live under addin.<id>.<option>.
        Assert.NotEmpty(await service.ValidateAddinOptionsAsync(SampleId, new Dictionary<string, string> { ["IntervalMs"] = "2" }, ct));
        Assert.Empty(await service.ValidateAddinOptionsAsync(SampleId, new Dictionary<string, string> { ["IntervalMs"] = "20" }, ct));
        service.Save(
            receiving.Settings with { Options = new() { ["IntervalMs"] = "20", ["ApiToken"] = "a-token" } },
            AddinOptionSchemaMapper.ToSourceOptionFields(receiving.Addin!.Manifest!));
        Assert.Equal("a-token", context.Secrets.Read(AddinSecretScope.SecretName(SampleId, "ApiToken")));
        var restarted = await context.WaitForAsync(SampleId, i => i.State == AisInputState.Receiving, ct);
        Assert.True(restarted.Status.MessageCount >= receiving.Status.MessageCount);

        // Detaching the AIS layer releases the lease and stops the child process.
        context.Session.Detach(layer);
        await service.WhenIdleAsync();
        Assert.Equal(AisInputState.NotOnMap, service.Inputs[0].State);
        Assert.False(service.AddinManager.Get(SampleId)!.IsRunning);

        // Switching off keeps it off.
        service.SetOn(SampleId, false);
        await service.WhenIdleAsync();
        Assert.Equal(AisInputState.Off, service.Inputs[0].State);
        Assert.Empty(context.Registry.Providers);
        Assert.Empty(await service.ValidateAddinOptionsAsync(SampleId, new Dictionary<string, string> { ["IntervalMs"] = "2" }, ct));
    }

    [Fact]
    public async Task The_sample_as_a_remote_endpoint_connects_and_is_tried_again_after_it_goes()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var context = new AisInputsTestContext();
        var service = context.Start();
        context.LoadLayer();
        // Nothing listens there.
        service.Save(AisInputsTestContext.Remote("pi", "http://localhost:1"), []);
        var failing = await context.WaitForAsync("pi", i => i.State == AisInputState.Retrying, ct);
        Assert.Equal(AisConnectionFailure.Unreachable, failing.Status.Connection.Failure);

        service.Save(AisInputsTestContext.Remote("pi", await context.StartRemoteSampleAsync(ct)), []);

        var receiving = await context.WaitForAsync("pi", i => i is { State: AisInputState.Receiving, Manifest: not null }, ct);
        Assert.Equal("pi", receiving.Name);
        Assert.Equal("1.0.0", receiving.Manifest!.Version);
    }

    [Fact]
    public async Task The_monitor_lists_inputs_that_are_on_while_the_layer_is_loaded()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var context = new AisInputsTestContext();
        context.SetInputs(
            AisInputsTestContext.Receiver("off"),
            AisInputsTestContext.Remote("Boat Pi", "http://localhost:1"),
            AisInputsTestContext.Receiver("Local", on: true));
        var service = context.Start();
        using var monitor = new AisInputMonitor(service);
        Assert.Empty(monitor.Inputs);

        var layer = context.LoadLayer();
        await context.WaitForAsync("Boat Pi", i => i.State == AisInputState.Retrying, ct);

        Assert.Equal(["Boat Pi", "Local"], monitor.Inputs.Select(i => i.DisplayName));
        Assert.Equal("Boat Pi", monitor.Failing?.DisplayName);
        Assert.Equal(0, monitor.ReceivingCount);

        context.Session.Detach(layer);
        Assert.Empty(monitor.Inputs);
    }
}
