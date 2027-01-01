using EncDotNet.S100.Addins.Ais;
using EncDotNet.S100.Core;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.DynamicSources.Ais;
using EncDotNet.S100.Viewer.Services.Secrets;
using EncDotNet.S100.Viewer.ViewModels;

namespace EncDotNet.S100.Viewer.Tests.DynamicSources.Ais;

/// <summary>Adding and editing AIS inputs: addresses, the connection test, and where secrets go.</summary>
public sealed class AisInputDialogViewModelTests
{
    private const string PasswordName = "ais.input.pi.Password";

    private static readonly Func<Uri, CancellationToken, Task<AisEndpointProbeResult>> NoProbe =
        (_, _) => throw new InvalidOperationException("Nothing should be tried.");

    private static Task<AisEndpointProbeResult> Found(Uri address, CancellationToken cancellationToken) =>
        Task.FromResult(new AisEndpointProbeResult { Manifest = AisInputsTestContext.Manifest() });

    private static LiveFeedOptionViewModel Option(AisInputDialogViewModel dialog, string name) => dialog.Options.Single(o => o.Field.Name == name);

    [Theory]
    [InlineData("http://192.168.4.20:7443", false)]
    [InlineData("http://boat-pi.local", false)]
    [InlineData("http://localhost.example.com:1", false)]
    [InlineData("http://localhost:7443", true)]
    [InlineData("http://127.0.0.1:7443", true)]
    [InlineData("http://[::1]:7443", true)]
    [InlineData("https://boat-pi.local:7443", true)]
    public async Task Http_is_only_for_this_computer(string address, bool allowed)
    {
        await using var context = new AisInputsTestContext();
        var dialog = new AisInputDialogViewModel(context.Service, AisInputKind.Remote, null, NoProbe) { Address = address };

        Assert.Equal(allowed ? null : "Use https for another computer. http works only with localhost. (SND3018)", dialog.AddressError);
        Assert.Equal(allowed, dialog.SaveCommand.CanExecute(null));
        Assert.Equal(allowed, dialog.TestCommand.CanExecute(null));
    }

    [Theory]
    [InlineData("boat-pi.local:7443")]
    [InlineData("ftp://boat-pi.local")]
    [InlineData("https://user:password@boat-pi.local")]
    [InlineData("https://boat-pi.local/path")]
    [InlineData("https://boat-pi.local/?token=1")]
    public async Task Other_addresses_are_refused_when_used(string address)
    {
        await using var context = new AisInputsTestContext();
        var dialog = new AisInputDialogViewModel(context.Service, AisInputKind.Remote, null, NoProbe) { Address = address };

        await dialog.TestCommand.ExecuteAsync(null);
        Assert.True(dialog.HasAddressError);
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Empty(context.Service.Inputs);
    }

    [Fact]
    public async Task An_endpoint_can_be_added_without_testing_it()
    {
        await using var context = new AisInputsTestContext();
        var dialog = new AisInputDialogViewModel(context.Service, AisInputKind.Remote, null, NoProbe)
        {
            Name = " Coastal relay ",
            Address = "https://relay.example:7443/",
            UseInput = false,
        };
        var closed = false;
        dialog.Closed += (_, _) => closed = true;
        Assert.True(dialog.OptionsComeLater);

        await dialog.SaveCommand.ExecuteAsync(null);

        Assert.True(closed);
        var input = Assert.Single(context.Service.Inputs);
        Assert.Equal("Coastal relay", input.Name);
        Assert.Equal("https://relay.example:7443", input.Address);
        Assert.False(input.IsOn);
    }

    [Fact]
    public async Task A_test_that_works_shows_the_options_and_their_secret_goes_to_the_store()
    {
        await using var context = new AisInputsTestContext();
        var dialog = new AisInputDialogViewModel(context.Service, AisInputKind.Remote, null, Found) { Address = "https://relay.example", UseInput = false };

        await dialog.TestCommand.ExecuteAsync(null);

        Assert.Contains("Coastal relay 1.0", dialog.TestResult, StringComparison.Ordinal);
        Assert.Equal("9600", Option(dialog, "Baud").Text);
        // An endpoint can't have one of this computer's environment variables sent to it.
        Assert.False(Option(dialog, "Password").EnvironmentSet);
        Assert.Null(Option(dialog, "Password").Field.EnvironmentVariable);

        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.True(dialog.HasError);
        Assert.Empty(context.Service.Inputs);

        Option(dialog, "Password").Text = "hunter2";
        await dialog.SaveCommand.ExecuteAsync(null);
        var input = Assert.Single(context.Service.Inputs);
        Assert.Equal("hunter2", context.Secrets.Read($"ais.input.{input.Id}.Password"));
        Assert.DoesNotContain("hunter2", context.SettingsText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failed_test_says_why_and_can_still_be_saved()
    {
        await using var context = new AisInputsTestContext();
        var dialog = new AisInputDialogViewModel(
            context.Service, AisInputKind.Remote, null,
            (_, _) => Task.FromResult(new AisEndpointProbeResult { Failure = new CodedError(ConnectionErrors.CertificateUntrusted, "boat-pi.local") }))
        {
            Address = "https://boat-pi.local:7443",
            UseInput = false,
        };

        await dialog.TestCommand.ExecuteAsync(null);

        Assert.Contains("boat-pi.local", dialog.AddressError, StringComparison.Ordinal);
        Assert.EndsWith("(SND3004)", dialog.AddressError, StringComparison.Ordinal);
        Assert.Equal(Strings.AisInputs_Problem_CertificateHint, dialog.AddressHint);
        Assert.Equal(Strings.AisInputDialog_TestAgain, dialog.TestText);
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Single(context.Service.Inputs);
    }

    [Fact]
    public async Task A_test_can_be_stopped_and_stops_when_the_address_changes()
    {
        await using var context = new AisInputsTestContext();
        var dialog = new AisInputDialogViewModel(
            context.Service, AisInputKind.Remote, null,
            async (_, cancellation) =>
            {
                await Task.Delay(Timeout.Infinite, cancellation);
                return new AisEndpointProbeResult();
            })
        {
            Address = "https://boat-pi.local:7443",
        };

        var test = dialog.TestCommand.ExecuteAsync(null);
        Assert.True(dialog.IsTesting);
        dialog.StopTestCommand.Execute(null);
        await test;
        Assert.False(dialog.IsTesting);
        Assert.False(dialog.HasAddressError);

        test = dialog.TestCommand.ExecuteAsync(null);
        dialog.Address = "https://other.local";
        await test;
        Assert.False(dialog.IsTesting);
        Assert.False(dialog.HasTestResult);
    }

    [Fact]
    public async Task A_saved_secret_is_not_sent_to_another_address()
    {
        await using var context = new AisInputsTestContext();
        context.Secrets.Write(PasswordName, "hunter2");
        context.SetInputs(AisInputsTestContext.Remote(
            "pi", "https://pi.example:1", on: false, options: new() { ["Password"] = "sc-secret:" + PasswordName, ["Baud"] = "4800" }));
        var service = context.Start();

        // At its own address it's kept without being shown.
        var dialog = new AisInputDialogViewModel(service, AisInputKind.Remote, service.Inputs[0], Found);
        await dialog.TestCommand.ExecuteAsync(null);
        Assert.Equal(string.Empty, Option(dialog, "Password").Text);
        Assert.True(Option(dialog, "Password").HasSavedSecret);
        Assert.Equal("4800", Option(dialog, "Baud").Text);
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Equal("hunter2", context.Secrets.Read(PasswordName));
        Assert.Equal("sc-secret:" + PasswordName, service.Inputs[0].Settings.Options?["Password"]);

        dialog = new AisInputDialogViewModel(service, AisInputKind.Remote, service.Inputs[0], Found) { Address = "https://pi.example:2" };
        Assert.True(dialog.KeysStayBehind);
        await dialog.TestCommand.ExecuteAsync(null);
        Assert.False(Option(dialog, "Password").HasSavedSecret);
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.True(dialog.HasError);

        // Nor when it's saved without being tested.
        dialog = new AisInputDialogViewModel(service, AisInputKind.Remote, service.Inputs[0], NoProbe) { Address = "https://pi.example:2" };
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Null(service.Inputs[0].Settings.Options);
        Assert.Null(context.Secrets.Read(PasswordName));
    }

    [Fact]
    public async Task Without_a_secret_store_a_key_is_refused_rather_than_saved_as_text()
    {
        await using var context = new AisInputsTestContext { Secrets = new UnavailableSecretStore() };
        var dialog = new AisInputDialogViewModel(context.Service, AisInputKind.AisStream, null, NoProbe);
        Option(dialog, AisInputService.ApiKeyOption).Text = "test-key";

        await dialog.SaveCommand.ExecuteAsync(null);

        Assert.True(dialog.HasError);
        Assert.Empty(context.Service.Inputs);
    }

    [Fact]
    public async Task Open_Waters_is_added_without_a_token_with_its_own_zoom_limit()
    {
        await using var context = new AisInputsTestContext();
        var dialog = new AisInputDialogViewModel(context.Service, AisInputKind.OpenWaters, null, NoProbe) { UseInput = false };

        Assert.Equal(Strings.AisInputDialog_AddOpenWaters, dialog.Title);
        Assert.Equal(
            [AisInputService.TokenOption, AisInputService.EndpointOption, AisInputService.SpanOption],
            dialog.Options.Select(o => o.Field.Name));
        Assert.True(Option(dialog, AisInputService.TokenOption).IsSecret);
        Assert.Equal("10", Option(dialog, AisInputService.SpanOption).Text);

        await dialog.SaveCommand.ExecuteAsync(null);

        var input = Assert.Single(context.Service.Inputs);
        Assert.Equal(AisInputService.OpenWatersInputId, input.Id);
        Assert.Equal(AisInputKind.OpenWaters, input.Kind);
    }

    [Fact]
    public async Task A_token_goes_to_the_secret_store()
    {
        await using var context = new AisInputsTestContext();
        var dialog = new AisInputDialogViewModel(context.Service, AisInputKind.OpenWaters, null, NoProbe) { UseInput = false };
        Option(dialog, AisInputService.TokenOption).Text = "ak1-token";

        await dialog.SaveCommand.ExecuteAsync(null);

        var name = $"ais.input.{AisInputService.OpenWatersInputId}.{AisInputService.TokenOption}";
        Assert.Equal("ak1-token", context.Secrets.Read(name));
        Assert.Equal("sc-secret:" + name, Assert.Single(context.Service.Inputs).Settings.Options?[AisInputService.TokenOption]);
        Assert.DoesNotContain("ak1-token", context.SettingsText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_endpoint_must_be_a_websocket_address(bool openWaters)
    {
        await using var context = new AisInputsTestContext();
        var kind = openWaters ? AisInputKind.OpenWaters : AisInputKind.AisStream;
        var dialog = new AisInputDialogViewModel(context.Service, kind, null, NoProbe) { UseInput = false };
        Option(dialog, AisInputService.EndpointOption).Text = "https://ais.openwaters.io/v0/stream";

        await dialog.SaveCommand.ExecuteAsync(null);

        Assert.Equal(Strings.AisInput_EndpointInvalid, dialog.Error);
        Assert.Empty(context.Service.Inputs);

        Option(dialog, AisInputService.EndpointOption).Text = "wss://ais.openwaters.io/v0/stream";
        await dialog.SaveCommand.ExecuteAsync(null);

        Assert.Equal("wss://ais.openwaters.io/v0/stream", Assert.Single(context.Service.Inputs).Settings.Options?[AisInputService.EndpointOption]);
    }

    [Fact]
    public async Task A_receiver_needs_an_address_that_is_understood()
    {
        await using var context = new AisInputsTestContext();
        var dialog = new AisInputDialogViewModel(context.Service, AisInputKind.Receiver, null, NoProbe) { UseInput = false };
        Assert.Equal(Strings.AisInput_ReceiverName, dialog.Name);
        Assert.False(dialog.SaveCommand.CanExecute(null));

        dialog.Address = "udp:notaport";
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Equal(Strings.AisInputDialog_ReceiverInvalid, dialog.AddressError);

        dialog.Address = "udp:10110";
        Assert.False(dialog.HasAddressError);
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Equal("udp:10110", Assert.Single(context.Service.Inputs).Address);
    }

    [Fact]
    public async Task An_add_in_checks_its_own_options()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var context = new AisInputsTestContext();
        context.AddSampleAddin(allow: true);
        var service = context.Start();
        context.LoadLayer();
        var input = await context.WaitForAsync("sample.ais.simulator", i => i.State == AisInputState.Receiving, ct);
        var dialog = new AisInputDialogViewModel(service, AisInputKind.Addin, input, NoProbe);
        Assert.False(dialog.HasAddress);
        Assert.Contains("SAMPLE", dialog.OptionsHeader, StringComparison.Ordinal);

        Option(dialog, "IntervalMs").Text = "2";
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Contains("IntervalMs must be between 10 and 60000.", dialog.Error, StringComparison.Ordinal);
        Assert.Null(service.Inputs[0].Settings.Options);

        Option(dialog, "IntervalMs").Text = "30";
        await dialog.SaveCommand.ExecuteAsync(null);
        Assert.Equal("30", service.Inputs[0].Settings.Options?["IntervalMs"]);
        await context.WaitForAsync(input.Id, i => i.State == AisInputState.Receiving, ct);
    }
}
