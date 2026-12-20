using EncDotNet.S100.Addins.Protocol;

namespace EncDotNet.S100.Addins.Sdk.Tests;

public sealed class AddinIdentityTests
{
    [Fact]
    public void The_identity_is_read_from_the_project_properties()
    {
        var identity = AddinIdentity.FromAssembly(typeof(AddinIdentityTests).Assembly);

        Assert.Equal(
            new AddinIdentity("tests.sdk-identity", "2.3.4")
            {
                DisplayName = "SDK identity test",
                Publisher = "EncDotNet.S100 tests",
            },
            identity);
    }

    [Fact]
    public void An_assembly_without_an_identity_is_refused()
    {
        Assert.Throws<InvalidOperationException>(() => AddinIdentity.FromAssembly(typeof(AddinIdentity).Assembly));
    }

    [Theory]
    [InlineData("acme.spire-ais", true)]
    [InlineData("a", true)]
    [InlineData("A_1", true)]
    [InlineData("", false)]
    [InlineData(".hidden", false)]
    [InlineData("a..b", false)]
    [InlineData("a/b", false)]
    [InlineData("a b", false)]
    [InlineData("é", false)]
    public void Identifiers_follow_the_hosts_rule(string id, bool valid)
    {
        Assert.Equal(valid, AddinIdentifiers.IsValid(id));
    }

    [Fact]
    public void An_identifier_has_at_most_128_characters()
    {
        Assert.True(AddinIdentifiers.IsValid(new string('a', AddinIdentifiers.MaxLength)));
        Assert.False(AddinIdentifiers.IsValid(new string('a', AddinIdentifiers.MaxLength + 1)));
    }
}
