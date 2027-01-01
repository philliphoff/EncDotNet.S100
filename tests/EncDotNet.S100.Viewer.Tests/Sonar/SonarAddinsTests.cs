using Avalonia.Controls;
using EncDotNet.S100.Datasets.Pipelines;
using EncDotNet.S100.DynamicSources;
using EncDotNet.S100.Viewer.Services.Secrets;
using EncDotNet.S100.Viewer.Services.Sonar;
using EncDotNet.S100.Viewer.Tests.Headless;
using EncDotNet.S100.Viewer.Views;

namespace EncDotNet.S100.Viewer.Tests.Sonar;

/// <summary>Sonars from add-ins and remote endpoints (#2161): review, options, keys, and made-up pings.</summary>
public sealed class SonarAddinsTests
{
    private const string Id = "addin:acme.sonar";

    [AvaloniaFact]
    public void An_addin_is_listed_off_and_used_once_reviewed_and_given_its_key()
    {
        using var rig = new SonarRig();
        using var folder = new SonarAddinFolder(rig);
        var secrets = new InMemorySecretStore();
        using var list = rig.List(folder, secrets);
        var addins = folder.Open(secrets);
        rig.OpenSource = input => SonarAddinFolder.OpenIdle(addins, input);
        rig.SourceVersion = addins.Version;
        rig.State.Update(static c => c with { IsOn = true });
        rig.ReportPosition();
        using var host = ViewHost.Show(new SonarInputsView { DataContext = list }, width: 560, height: 1600);

        host.Click(host.Find<Button>("SonarInputs.FindAddins"));
        host.Settle();
        Assert.StartsWith("No new sonar add-ins found in ", host.Find<TextBlock>("SonarInputs.Notice").Text, StringComparison.Ordinal);

        // Only those that offer a sonar.
        folder.Install();
        folder.Install("acme.ais", "ais.provider.v1");
        host.Click(host.Find<Button>("SonarInputs.FindAddins"));
        host.Settle();
        Assert.False(host.IsShown("SonarInputs.Notice"));
        Assert.Equal(("Acme bow sonar", false), (rig.State.Current.Inputs[1].DisplayName, rig.State.Current.Inputs[1].IsOn));
        Assert.Equal(2, rig.State.Current.Inputs.Count);
        Assert.StartsWith("This add-in has not been reviewed", Row<TextBlock>("SonarInputs.Row.Error").Text, StringComparison.Ordinal);

        // It can be switched on before it's allowed, and isn't started.
        host.Click(host.FindAll<ToggleSwitch>("SonarInputs.Row.On")[1]);
        rig.Run(1);
        Assert.Equal(SonarInputState.Failed, rig.Service.Current.Inputs[1].State);
        Assert.Equal(addins.Problem(rig.State.Current.Inputs[1]), rig.Service.Current.Inputs[1].Error);

        host.Click(Row<Button>("SonarInputs.Row.Review"));
        rig.Run(1);
        host.Settle();
        Assert.Contains("Key", rig.Service.Current.Inputs[1].Error?.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(host.FindAll<Button>("SonarInputs.Row.Review"), static b => b.IsEffectivelyVisible);
        Assert.DoesNotContain(host.FindAll<Button>("SonarInputs.Row.Remove"), static b => b.IsEffectivelyVisible);

        host.Click(host.FindAll<Button>("SonarInputs.Row.Edit")[1]);
        host.Settle();
        Assert.False(host.IsShown("SonarInputs.Editor.Address"));
        Assert.True(host.IsShown("SonarInputs.Editor.Clock"));
        Assert.Equal("100", host.Find<TextBox>("SonarInputs.Editor.Option.Range").Text);
        host.Click(host.Find<Button>("SonarInputs.Editor.Save"));
        host.Settle();
        Assert.Contains("Key", host.Find<TextBlock>("SonarInputs.Editor.Error").Text, StringComparison.Ordinal);

        host.Find<TextBox>("SonarInputs.Editor.Option.Key").Text = "letmein";
        host.Settle();
        host.Click(host.Find<Button>("SonarInputs.Editor.Save"));
        host.Settle();
        var saved = rig.State.Current.Inputs[1].Options;
        Assert.Equal("letmein", secrets.Read("addin.acme.sonar.Key"));
        Assert.Equal(("100", SecretReference.For("addin.acme.sonar.Key")), (saved?["Range"], saved?["Key"]));
        Assert.Equal("acme.sonar", addins.Open(rig.State.Current.Inputs[1]).Metadata.Id["addin:".Length..]);

        // Saved again as it was: the sonar needn't be opened again.
        host.Click(host.FindAll<Button>("SonarInputs.Row.Edit")[1]);
        host.Settle();
        host.Click(host.Find<Button>("SonarInputs.Editor.Save"));
        Assert.Same(saved, rig.State.Current.Inputs[1].Options);
        Assert.Equal(
            saved?.OrderBy(static o => o.Key), SonarConfiguration.From(rig.Settings.Sonar).Inputs[1].Options?.OrderBy(static o => o.Key));

        // Gone from the folder: it stays, with the reason, until it's removed.
        folder.Uninstall();
        host.Click(host.Find<Button>("SonarInputs.FindAddins"));
        rig.Run(1);
        host.Settle();
        Assert.Equal(addins.Problem(rig.State.Current.Inputs[1]), rig.Service.Current.Inputs[1].Error);
        host.Click(Row<Button>("SonarInputs.Row.Remove"));
        Assert.Single(rig.State.Current.Inputs);

        host.Click(host.Find<Button>("SonarInputs.OpenAddinsFolder"));
        Assert.Equal([addins.Directory], folder.Opened);

        T Row<T>(string id)
            where T : Control => Assert.Single(host.FindAll<T>(id), static c => c.IsEffectivelyVisible);
    }

    [Fact]
    public void An_addin_that_makes_pings_up_gives_way_to_real_sonars()
    {
        using var rig = new SonarRig();
        using var folder = new SonarAddinFolder(rig);
        folder.Install();
        var addins = folder.Open(new InMemorySecretStore());
        rig.State.Update(static c => c.WithInputOn(Id, true).WithInput(SonarRig.Sonar("1")));
        Assert.Equal([Id, "1"], rig.State.Current.InputsOn.Select(static i => i.Id));

        addins.SetSimulated(rig.State.Current.Inputs[1], true);
        Assert.Equal("1", Assert.Single(rig.State.Current.InputsOn).Id);
        Assert.Equal(DynamicSourceKind.Simulated, rig.State.Current.Inputs[1].SourceKind);
        Assert.True(SonarConfiguration.From(rig.Settings.Sonar).Inputs[1].IsSimulated);

        // On its own it's used, and labelled.
        rig.State.Update(static c => c.WithInputOn(Id, true));
        Assert.Equal((Id, DynamicSourceKind.Simulated), (Assert.Single(rig.State.Current.InputsOn).Id, rig.State.Current.SourceKind));

        addins.SetSimulated(rig.State.Current.Inputs[1], false);
        Assert.Equal((Id, DynamicSourceKind.Live), (Assert.Single(rig.State.Current.InputsOn).Id, rig.State.Current.SourceKind));
    }

    [AvaloniaFact]
    public void An_endpoints_keys_stay_with_its_address()
    {
        using var rig = new SonarRig();
        using var folder = new SonarAddinFolder(rig);
        var secrets = new InMemorySecretStore();
        using var list = rig.List(folder, secrets);
        var addins = folder.Open(secrets);
        using var host = ViewHost.Show(new SonarInputsView { DataContext = list }, width: 560, height: 1600);

        host.Click(host.Find<Button>("SonarInputs.AddRemote"));
        host.Settle();
        Assert.True(host.IsShown("SonarInputs.Editor.Test"));
        host.Find<TextBox>("SonarInputs.Editor.Address").Text = "http://boat:7443";
        host.Click(host.Find<Button>("SonarInputs.Editor.Save"));
        host.Settle();
        Assert.StartsWith("Enter an address such as https://", host.Find<TextBlock>("SonarInputs.Editor.Error").Text, StringComparison.Ordinal);
        host.Find<TextBox>("SonarInputs.Editor.Address").Text = "https://boat:7443";
        host.Settle();
        host.Click(host.Find<Button>("SonarInputs.Editor.Save"));
        host.Settle();

        var added = rig.State.Current.Inputs[1];
        Assert.Equal((SonarInputKind.Remote, "https://boat:7443", true), (added.Kind, added.Address, added.IsOn));
        var key = new SourceOptionField("Key", "Key", null, SourceOptionKind.Secret, false, null, []);
        var withKey = addins.StoreSecrets(added with { Options = new Dictionary<string, string> { ["Key"] = "letmein" } }, [key]);
        rig.State.Update(c => c.WithInput(withKey with { IsSimulated = true }));
        var secret = $"sonar.{added.Id}.Key";
        Assert.Equal("letmein", secrets.Read(secret));

        // A new name keeps the key, a new address doesn't.
        Edit("SonarInputs.Editor.Name", "Pi");
        Assert.Same(withKey.Options, rig.State.Current.Inputs[1].Options);
        Edit("SonarInputs.Editor.Address", "https://other:7443");
        Assert.Equal((null, false), (rig.State.Current.Inputs[1].Options, rig.State.Current.Inputs[1].IsSimulated));
        Assert.Null(secrets.Read(secret));

        void Edit(string box, string text)
        {
            host.Click(host.FindAll<Button>("SonarInputs.Row.Edit")[1]);
            host.Settle();
            host.Find<TextBox>(box).Text = text;
            host.Settle();
            host.Click(host.Find<Button>("SonarInputs.Editor.Save"));
            host.Settle();
        }
    }

    [Theory]
    [InlineData("https://boat:7443", true)]
    [InlineData("http://localhost:7443", true)]
    [InlineData("http://boat:7443", false)]
    [InlineData("https://me:pw@boat:7443", false)]
    [InlineData("https://boat:7443/sonar", false)]
    public void Endpoint_addresses_are_encrypted_and_plain(string value, bool isFine) =>
        Assert.Equal(isFine, SonarInput.FromStartupValue(value, out _) is { Kind: SonarInputKind.Remote });
}
