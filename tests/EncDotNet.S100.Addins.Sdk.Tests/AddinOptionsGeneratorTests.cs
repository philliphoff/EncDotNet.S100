using System.Globalization;

namespace EncDotNet.S100.Addins.Sdk.Tests;

public sealed class AddinOptionsGeneratorTests
{
    private static readonly Dictionary<string, string> MinimalConfig = new() { ["ApiKey"] = "key" };

    [Fact]
    public void Descriptors_follow_the_properties()
    {
        var descriptors = TestOptions.Descriptors;

        Assert.Equal(
            ["ApiKey", "Station", "IncludeStatic", "BatchSize", "Limit", "Ratio", "PollInterval", "endpoint_url", "Region"],
            descriptors.Select(d => d.Name));
        Assert.Equal(
            [
                AddinOptionKind.Secret, AddinOptionKind.Text, AddinOptionKind.Boolean, AddinOptionKind.Integer,
                AddinOptionKind.Integer, AddinOptionKind.Number, AddinOptionKind.Duration, AddinOptionKind.Url,
                AddinOptionKind.Choice,
            ],
            descriptors.Select(d => d.Kind));
    }

    [Fact]
    public void A_secret_is_required_with_its_label_description_and_environment_variable_and_no_default()
    {
        var apiKey = TestOptions.Descriptors[0];

        Assert.Equal("API key", apiKey.Label);
        Assert.Equal("The service's key.", apiKey.Description);
        Assert.Equal("TEST_API_KEY", apiKey.EnvironmentVariable);
        Assert.True(apiKey.Required);
        Assert.Null(apiKey.DefaultValue);
    }

    [Fact]
    public void Defaults_come_from_the_initializers_in_the_host_format()
    {
        var defaults = TestOptions.Descriptors.ToDictionary(d => d.Name, d => d.DefaultValue);

        Assert.Equal("home", defaults["Station"]);
        Assert.Equal("true", defaults["IncludeStatic"]);
        Assert.Equal("50", defaults["BatchSize"]);
        Assert.Null(defaults["Limit"]);
        Assert.Equal("0.5", defaults["Ratio"]);
        Assert.Equal("00:00:10", defaults["PollInterval"]);
        Assert.Null(defaults["endpoint_url"]);
        Assert.Equal("NorthAtlantic", defaults["Region"]);
    }

    [Fact]
    public void A_choice_lists_the_enum_member_names()
    {
        var region = TestOptions.Descriptors.Single(d => d.Name == "Region");

        Assert.Equal(["Global", "NorthAtlantic"], region.Choices);
    }

    [Fact]
    public void Binding_only_the_required_option_keeps_the_defaults()
    {
        var errors = new List<string>();

        var options = TestOptions.Bind(MinimalConfig, errors);

        Assert.Empty(errors);
        Assert.NotNull(options);
        Assert.Equal("key", options.ApiKey);
        Assert.Equal(new TestOptions { ApiKey = "key" }, options);
    }

    [Fact]
    public void Binding_reads_every_kind()
    {
        var config = new Dictionary<string, string>
        {
            ["ApiKey"] = " key ",
            ["Station"] = "away",
            ["IncludeStatic"] = "False",
            ["BatchSize"] = "500",
            ["Limit"] = "9000000000",
            ["Ratio"] = "1",
            ["PollInterval"] = "00:01:30",
            ["endpoint_url"] = "https://example.org/ais",
            ["Region"] = "global",
            ["NotAnOption"] = "99",
        };
        var errors = new List<string>();

        var options = TestOptions.Bind(config, errors);

        Assert.Empty(errors);
        Assert.NotNull(options);
        Assert.Equal("key", options.ApiKey);
        Assert.Equal("away", options.Station);
        Assert.False(options.IncludeStatic);
        Assert.Equal(500, options.BatchSize);
        Assert.Equal(9_000_000_000L, options.Limit);
        Assert.Equal(1.0, options.Ratio);
        Assert.Equal(TimeSpan.FromSeconds(90), options.PollInterval);
        Assert.Equal(new Uri("https://example.org/ais"), options.Endpoint);
        Assert.Equal(TestRegion.Global, options.Region);
        Assert.Equal(7, options.NotAnOption);
    }

    [Fact]
    public void A_blank_value_counts_as_missing()
    {
        var errors = new List<string>();

        var options = TestOptions.Bind(new Dictionary<string, string> { ["ApiKey"] = "key", ["Station"] = "  " }, errors);

        Assert.NotNull(options);
        Assert.Equal("home", options.Station);
    }

    [Fact]
    public void A_missing_required_option_is_an_error()
    {
        var errors = new List<string>();

        var options = TestOptions.Bind(new Dictionary<string, string>(), errors);

        Assert.Null(options);
        Assert.Equal(["ApiKey is required."], errors);
    }

    [Theory]
    [InlineData("IncludeStatic", "yes", "IncludeStatic must be true or false.")]
    [InlineData("BatchSize", "ten", "BatchSize must be a whole number.")]
    [InlineData("BatchSize", "0", "BatchSize must be between 1 and 500.")]
    [InlineData("BatchSize", "501", "BatchSize must be between 1 and 500.")]
    [InlineData("Ratio", "0", "Ratio must be between 0 and 1.")]
    [InlineData("Ratio", "NaN", "Ratio must be a number.")]
    [InlineData("PollInterval", "00:00:00.5", "PollInterval must be between 00:00:01 and 00:10:00.")]
    [InlineData("PollInterval", "-00:00:05", "PollInterval must be a duration, such as 00:00:10.")]
    [InlineData("endpoint_url", "not a url", "endpoint_url must be an absolute URL.")]
    [InlineData("Region", "1", "Region must be one of the listed choices.")]
    [InlineData("Region", "Pacific", "Region must be one of the listed choices.")]
    public void A_value_that_is_wrong_is_an_error(string name, string value, string message)
    {
        var config = new Dictionary<string, string>(MinimalConfig) { [name] = value };
        var errors = new List<string>();

        var options = TestOptions.Bind(config, errors);

        Assert.Null(options);
        Assert.Equal([message], errors);
    }

    [Fact]
    public void Every_error_is_reported()
    {
        var errors = new List<string>();

        TestOptions.Bind(new Dictionary<string, string> { ["BatchSize"] = "x", ["Region"] = "y" }, errors);

        Assert.Equal(3, errors.Count);
    }

    [Fact]
    public void Values_are_read_in_the_invariant_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
        try
        {
            var errors = new List<string>();
            var options = TestOptions.Bind(new Dictionary<string, string>(MinimalConfig) { ["Ratio"] = "0.25" }, errors);

            Assert.Equal(0.25, options?.Ratio);
            Assert.Equal("0.5", TestOptions.Descriptors.Single(d => d.Name == "Ratio").DefaultValue);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void ToString_hides_a_secret()
    {
        var options = new TestOptions { ApiKey = "very-secret" };

        var text = options.ToString();

        Assert.DoesNotContain("very-secret", text, StringComparison.Ordinal);
        Assert.Contains("ApiKey = ***", text, StringComparison.Ordinal);
        Assert.Contains("BatchSize = 50", text, StringComparison.Ordinal);
        Assert.Contains("NotAnOption = 7", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ToString_of_a_non_sealed_record_hides_a_secret_and_shows_an_unset_one_as_empty()
    {
        Assert.Equal("OpenOptions { Token = *** }", new OpenOptions { Token = "t" }.ToString());
        Assert.Equal("OpenOptions { Token =  }", new OpenOptions().ToString());
    }
}
