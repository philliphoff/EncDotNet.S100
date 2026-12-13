namespace EncDotNet.S100.Core.Tests;

/// <summary>
/// Tests for <see cref="CatalogueEditionPolicy"/> and
/// <see cref="CatalogueEditionChoice.Resolve"/>: which bundled catalogue
/// edition draws a chart under each policy (design note
/// <c>catalogue-versions-ux.md</c> §9.1–9.3).
/// </summary>
public class CatalogueEditionChoiceTests
{
    private static readonly SpecVersion V200 = new(2, 0, 0);
    private static readonly SpecVersion V201 = new(2, 0, 1);
    private static readonly SpecVersion V210 = new(2, 1, 0);
    private static readonly SpecVersion V120 = new(1, 2, 0);
    private static readonly SpecVersion[] Bundled = [V200, V210];

    [Theory]
    [InlineData("latest", "latest")]
    [InlineData(" Latest ", "latest")]
    [InlineData("MATCH", "match")]
    [InlineData("2.0.0", "2.0.0")]
    public void A_policy_reads_and_writes_its_text_form(string text, string expected)
    {
        Assert.True(CatalogueEditionPolicy.TryParse(text, out var policy));
        Assert.Equal(expected, policy.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("newest")]
    [InlineData("2.x")]
    public void Other_text_is_not_a_policy(string? text)
    {
        Assert.False(CatalogueEditionPolicy.TryParse(text, out var policy));
        Assert.Equal(CatalogueEditionPolicy.Latest, policy);
    }

    [Fact]
    public void The_default_policy_is_latest()
    {
        Assert.Equal(CatalogueEditionPolicyKind.Latest, default(CatalogueEditionPolicy).Kind);
        Assert.Equal(CatalogueEditionPolicy.Latest, default);
    }

    [Fact]
    public void Latest_draws_an_older_chart_with_the_newest_edition_converting_it()
    {
        var choice = CatalogueEditionChoice.Resolve(CatalogueEditionPolicy.Latest, Bundled, V200);

        Assert.Equal(V210, choice.Edition);
        Assert.Equal(CatalogueEditionReason.Latest, choice.Reason);
        Assert.True(choice.IsConverted);
        Assert.False(choice.IsOlderThanChart);
    }

    [Fact]
    public void Match_uses_the_chart_edition_by_major_minor()
    {
        var choice = CatalogueEditionChoice.Resolve(CatalogueEditionPolicy.MatchChart, Bundled, V201);

        Assert.Equal(V200, choice.Edition);
        Assert.Equal(CatalogueEditionReason.MatchedChart, choice.Reason);
        Assert.False(choice.IsConverted);
    }

    [Fact]
    public void Match_takes_the_newest_clarification_of_a_major_minor()
    {
        var choice = CatalogueEditionChoice.Resolve(CatalogueEditionPolicy.MatchChart, [V200, V201, V210], V200);

        Assert.Equal(V201, choice.Edition);
    }

    [Fact]
    public void Match_falls_back_to_the_newest_when_the_chart_edition_is_not_bundled()
    {
        var choice = CatalogueEditionChoice.Resolve(CatalogueEditionPolicy.MatchChart, Bundled, V120);

        Assert.Equal(V210, choice.Edition);
        Assert.Equal(CatalogueEditionReason.MatchFallback, choice.Reason);
        Assert.True(choice.IsConverted);
    }

    [Fact]
    public void Match_falls_back_to_the_newest_when_the_chart_declares_no_edition()
    {
        var choice = CatalogueEditionChoice.Resolve(CatalogueEditionPolicy.MatchChart, Bundled, null);

        Assert.Equal(V210, choice.Edition);
        Assert.Equal(CatalogueEditionReason.NoDeclaredEdition, choice.Reason);
        Assert.False(choice.IsConverted);
    }

    [Fact]
    public void A_pin_draws_a_newer_chart_with_the_older_edition()
    {
        var choice = CatalogueEditionChoice.Resolve(CatalogueEditionPolicy.Pin(V200), Bundled, V210);

        Assert.Equal(V200, choice.Edition);
        Assert.Equal(CatalogueEditionReason.Pinned, choice.Reason);
        Assert.True(choice.IsOlderThanChart);
        Assert.False(choice.IsConverted);
    }

    [Fact]
    public void A_pin_that_is_not_bundled_draws_with_the_newest()
    {
        var choice = CatalogueEditionChoice.Resolve(CatalogueEditionPolicy.Pin(V120), Bundled, V200);

        Assert.Equal(V210, choice.Edition);
        Assert.Equal(CatalogueEditionReason.PinUnavailable, choice.Reason);
    }

    [Fact]
    public void A_product_without_versioned_catalogues_is_not_versioned()
    {
        var choice = CatalogueEditionChoice.Resolve(CatalogueEditionPolicy.Pin(V200), [], V200);

        Assert.Null(choice.Edition);
        Assert.Equal(CatalogueEditionReason.NotVersioned, choice.Reason);
        Assert.False(choice.IsConverted);
        Assert.False(choice.IsOlderThanChart);
    }

    [Theory]
    [InlineData("latest", "2.0.0", "S-101 2.1.0 (converted from 2.0.0)")]
    [InlineData("2.0.0", "2.1.0", "S-101 2.0.0 (made for 2.1.0)")]
    [InlineData("match", "2.0.1", "S-101 2.0.0")]
    [InlineData("match", "1.2.0", "S-101 2.1.0 (1.2 isn't bundled; converted from 1.2.0)")]
    [InlineData("1.2.0", "2.1.0", "S-101 2.1.0 (1.2.0 isn't bundled)")]
    public void Describe_uses_the_wording_shared_with_the_CLI_and_MCP(string policyText, string declared, string expected)
    {
        Assert.True(CatalogueEditionPolicy.TryParse(policyText, out var policy));
        var choice = CatalogueEditionChoice.Resolve(policy, Bundled, SpecVersion.Parse(declared));

        Assert.Equal(expected, choice.Describe("S-101", policy));
    }

    [Fact]
    public void Describe_is_silent_for_a_product_without_versioned_catalogues()
    {
        var choice = CatalogueEditionChoice.Resolve(CatalogueEditionPolicy.Latest, [], V200);

        Assert.Null(choice.Describe("S-401", CatalogueEditionPolicy.Latest));
    }
}
