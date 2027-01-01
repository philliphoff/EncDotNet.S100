using System.Globalization;
using System.Text.Json;
using EncDotNet.S100.Cli.Infrastructure;
using EncDotNet.S100.Cli.Infrastructure.Updates;
using Spectre.Console;

namespace EncDotNet.S100.Cli.Tests;

/// <summary>
/// Covers CLI version reporting and automatic update notifications (issue #504).
/// </summary>
[Collection(ConsoleCollection.Name)]
public sealed class CliVersionAndUpdateTests
{
    [Fact]
    public async Task VersionOptionWritesInformationalVersionToStdout()
    {
        var version = new CliVersionInfo("2.4.1", "2.4.1+abc1234");
        var standardOut = new StringWriter();
        var standardError = new StringWriter();
        var exitCode = await CliRunner.RunAsync(
            ["--version"],
            version,
            new FixedUpdateChecker(null),
            standardError,
            CreateConsole(standardOut));

        Assert.Equal(0, exitCode);
        Assert.Equal($"2.4.1+abc1234{Environment.NewLine}", standardOut.ToString());
        Assert.Equal(string.Empty, standardError.ToString());
    }

    [Fact]
    public async Task CommandsRunInEnglishOnASystemInAnotherLanguage()
    {
        var before = CultureInfo.CurrentUICulture;
        try
        {
            var system = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("de");
            var checker = new LanguageUpdateChecker();

            await CliRunner.RunAsync(
                ["--version"], new CliVersionInfo("2.4.1", "2.4.1"), checker, new StringWriter(), CreateConsole(new StringWriter()));

            Assert.Equal("en", checker.Language?.Name);
            Assert.Same(system, CultureInfo.CurrentUICulture);
        }
        finally
        {
            CultureInfo.CurrentUICulture = before;
        }
    }

    [Fact]
    public async Task UpdateNoticeIsWrittenOnlyToStderr()
    {
        var version = new CliVersionInfo("2.4.1", "2.4.1");
        var notice = new CliUpdateNotice(
            "2.4.1",
            "2.5.0",
            "https://github.com/philliphoff/EncDotNet.S100/releases/tag/v2.5.0");
        var standardOut = new StringWriter();
        var standardError = new StringWriter();
        var exitCode = await CliRunner.RunAsync(
            ["--version"],
            version,
            new FixedUpdateChecker(notice),
            standardError,
            CreateConsole(standardOut));

        Assert.Equal(0, exitCode);
        Assert.Equal($"2.4.1{Environment.NewLine}", standardOut.ToString());
        Assert.Equal($"{notice.Message}{Environment.NewLine}", standardError.ToString());
    }

    [Fact]
    public async Task UpdateTimeoutDoesNotChangeCommandResult()
    {
        var version = new CliVersionInfo("2.4.1", "2.4.1");
        var standardOut = new StringWriter();
        var standardError = new StringWriter();
        var exitCode = await CliRunner.RunAsync(
            ["--version"],
            version,
            new NeverCompletingUpdateChecker(),
            standardError,
            CreateConsole(standardOut),
            TimeSpan.FromMilliseconds(1));

        Assert.Equal(0, exitCode);
        Assert.Equal($"2.4.1{Environment.NewLine}", standardOut.ToString());
        Assert.Equal(string.Empty, standardError.ToString());
    }

    [Fact]
    public async Task UnavailableStderrDoesNotChangeCommandResult()
    {
        var version = new CliVersionInfo("2.4.1", "2.4.1");
        var notice = new CliUpdateNotice("2.4.1", "2.5.0", "https://example.test/v2.5.0");
        var standardOut = new StringWriter();

        var exitCode = await CliRunner.RunAsync(
            ["--version"],
            version,
            new FixedUpdateChecker(notice),
            new ThrowingTextWriter(),
            CreateConsole(standardOut));

        Assert.Equal(0, exitCode);
        Assert.Equal($"2.4.1{Environment.NewLine}", standardOut.ToString());
    }

    [Theory]
    [InlineData("v2.5.0", "2.4.1", true)]
    [InlineData("2.5.0+abc1234", "2.4.1", true)]
    [InlineData("2.5.0-rc.1", "2.4.1", true)]
    [InlineData("2.4.1", "2.4.1", false)]
    [InlineData("2.4.0", "2.4.1", false)]
    [InlineData("garbage", "2.4.1", false)]
    [InlineData("v0.25.2", "0.25.2-nightly.20261021", true)]
    [InlineData("v0.25.1", "0.25.2-nightly.20261021", false)]
    [InlineData("0.25.2-nightly.20261021", "0.25.2", false)]
    [InlineData("0.25.2-nightly.20261022", "0.25.2-nightly.20261021", true)]
    [InlineData("1.0.0-beta.11", "1.0.0-beta.2", true)]
    [InlineData("1.0.0-alpha.beta", "1.0.0-alpha.1", true)]
    public void ReleaseComparisonHandlesReleaseTagForms(
        string candidate,
        string current,
        bool expected)
    {
        Assert.Equal(expected, ReleaseVersion.IsNewer(candidate, current));
    }

    [Theory]
    [InlineData("0.25.2-nightly.20261021", true)]
    [InlineData("0.25.2-nightly.20261021+abc1234", true)]
    [InlineData("v0.25.2-Nightly.20261021", true)]
    [InlineData("0.25.2", false)]
    [InlineData("0.0.0-dev", false)]
    [InlineData("0.0.0", false)]
    [InlineData("1.0.0-rc.1", false)]
    [InlineData("1.0.0-beta.nightly", false)]
    [InlineData("garbage-nightly", false)]
    [InlineData(null, false)]
    public void ReleaseVersionDetectsNightlyBuilds(string? version, bool expected)
    {
        Assert.Equal(expected, ReleaseVersion.IsNightly(version));
    }

    [Fact]
    public async Task VersionOptionMarksNightlyBuildsAsUnsupported()
    {
        var version = new CliVersionInfo("0.25.2-nightly.20261021", "0.25.2-nightly.20261021+abc1234");
        var standardOut = new StringWriter();
        var exitCode = await CliRunner.RunAsync(
            ["--version"],
            version,
            new FixedUpdateChecker(null),
            new StringWriter(),
            CreateConsole(standardOut));

        Assert.Equal(0, exitCode);
        Assert.True(version.IsNightlyBuild);
        Assert.Equal(
            $"0.25.2-nightly.20261021+abc1234 (nightly build, unsupported){Environment.NewLine}",
            standardOut.ToString());
    }

    [Theory]
    [InlineData("2.4.1", "2.4.1+abc1234")]
    [InlineData("0.0.0-dev", "0.0.0-dev")]
    [InlineData("1.0.0-rc.1", "1.0.0-rc.1+abc1234")]
    public void DisplayVersionIsInformationalVersionForOtherBuilds(string releaseVersion, string informationalVersion)
    {
        var version = new CliVersionInfo(releaseVersion, informationalVersion);

        Assert.False(version.IsNightlyBuild);
        Assert.Equal(informationalVersion, version.DisplayVersion);
    }

    [Fact]
    public async Task DevelopmentBuildSkipsCacheAndNetwork()
    {
        var cache = new MemoryUpdateCache();
        var client = new FakeReleaseClient(new GitHubReleaseInfo("v9.9.9", null));
        var checker = CreateChecker("0.0.0-dev", client, cache);

        var notice = await checker.CheckAsync(TestContext.Current.CancellationToken);

        Assert.Null(notice);
        Assert.Equal(0, cache.LoadCount);
        Assert.Equal(0, client.CallCount);
    }

    [Fact]
    public async Task NightlyBuildIsNotifiedOfItsStableRelease()
    {
        var now = new DateTimeOffset(2026, 10, 21, 12, 0, 0, TimeSpan.Zero);
        var cache = new MemoryUpdateCache();
        var client = new FakeReleaseClient(
            new GitHubReleaseInfo("v0.25.2", "https://example.test/v0.25.2"));
        var checker = CreateChecker("0.25.2-nightly.20261021", client, cache, now);

        var notice = await checker.CheckAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(notice);
        Assert.Equal("0.25.2", notice.LatestVersion);
        Assert.Equal(1, client.CallCount);
    }

    [Fact]
    public async Task FreshCachedUpdateIsReportedOnEveryInvocationWithoutNetwork()
    {
        var now = new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
        var cache = new MemoryUpdateCache
        {
            Entry = new CliUpdateCacheEntry(
                now - TimeSpan.FromHours(1),
                "2.5.0",
                "https://example.test/v2.5.0"),
        };
        var client = new FakeReleaseClient(new GitHubReleaseInfo("v9.9.9", null));
        var checker = CreateChecker("2.4.1", client, cache, now);

        var first = await checker.CheckAsync(TestContext.Current.CancellationToken);
        var second = await checker.CheckAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal("2.5.0", first.LatestVersion);
        Assert.Equal("2.5.0", second.LatestVersion);
        Assert.Equal(0, client.CallCount);
    }

    [Fact]
    public async Task StaleCacheRefreshesAndPersistsLatestRelease()
    {
        var now = new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
        var cache = new MemoryUpdateCache
        {
            Entry = new CliUpdateCacheEntry(
                now - CliUpdateChecker.ThrottleWindow,
                "2.5.0",
                "https://example.test/v2.5.0"),
        };
        var client = new FakeReleaseClient(
            new GitHubReleaseInfo("v2.6.0", "https://example.test/v2.6.0"));
        var checker = CreateChecker("2.4.1", client, cache, now);

        var notice = await checker.CheckAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(notice);
        Assert.Equal("2.6.0", notice.LatestVersion);
        Assert.Equal(1, client.CallCount);
        Assert.Equal(1, cache.SaveCount);
        Assert.Equal("2.6.0", cache.Entry?.LatestVersion);
        Assert.Equal(now, cache.Entry?.CheckedAtUtc);
    }

    [Fact]
    public async Task FutureCacheTimestampForcesRefresh()
    {
        var now = new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
        var cache = new MemoryUpdateCache
        {
            Entry = new CliUpdateCacheEntry(
                now + TimeSpan.FromDays(1),
                null,
                null),
        };
        var client = new FakeReleaseClient(
            new GitHubReleaseInfo("v2.5.0", "https://example.test/v2.5.0"));
        var checker = CreateChecker("2.4.1", client, cache, now);

        var notice = await checker.CheckAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(notice);
        Assert.Equal(1, client.CallCount);
        Assert.Equal(now, cache.Entry?.CheckedAtUtc);
    }

    [Fact]
    public async Task FailedRefreshPreservesCachedNoticeAndThrottlesNextAttempt()
    {
        var now = new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
        var cache = new MemoryUpdateCache
        {
            Entry = new CliUpdateCacheEntry(
                now - CliUpdateChecker.ThrottleWindow,
                "2.5.0",
                "https://example.test/v2.5.0"),
        };
        var client = new FakeReleaseClient(null);
        var checker = CreateChecker("2.4.1", client, cache, now);

        var first = await checker.CheckAsync(TestContext.Current.CancellationToken);
        var second = await checker.CheckAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal("2.5.0", first.LatestVersion);
        Assert.Equal(1, client.CallCount);
        Assert.Equal(now, cache.Entry?.CheckedAtUtc);
    }

    [Theory]
    [InlineData("2.4.1")]
    [InlineData("2.4.0")]
    [InlineData("garbage")]
    public async Task CurrentOlderOrInvalidCachedReleaseIsSilent(string latestVersion)
    {
        var now = new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
        var cache = new MemoryUpdateCache
        {
            Entry = new CliUpdateCacheEntry(now, latestVersion, "https://example.test"),
        };
        var checker = CreateChecker("2.4.1", new FakeReleaseClient(null), cache, now);

        Assert.Null(await checker.CheckAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void GitHubReleaseParserMapsTagAndUrl()
    {
        using var document = JsonDocument.Parse(
            """
            {
              "tag_name": "v2.5.0",
              "html_url": "https://github.com/philliphoff/EncDotNet.S100/releases/tag/v2.5.0"
            }
            """);

        var release = GitHubReleaseClient.Parse(document.RootElement);

        Assert.NotNull(release);
        Assert.Equal("v2.5.0", release.TagName);
        Assert.EndsWith("/v2.5.0", release.HtmlUrl, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DisposedHttpClientFailsSilently()
    {
        var httpClient = new HttpClient();
        httpClient.Dispose();
        var client = new GitHubReleaseClient(httpClient);

        Assert.Null(await client.GetLatestReleaseAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task JsonCacheIgnoresCorruptOrUnwritablePaths()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"s100-update-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        try
        {
            var corruptPath = Path.Combine(directory, "corrupt.json");
            await File.WriteAllTextAsync(corruptPath, "{", TestContext.Current.CancellationToken);
            var corruptCache = new JsonCliUpdateCache(corruptPath);
            Assert.Null(await corruptCache.LoadAsync(TestContext.Current.CancellationToken));

            var directoryCache = new JsonCliUpdateCache(directory);
            await directoryCache.SaveAsync(
                new CliUpdateCacheEntry(DateTimeOffset.UtcNow, "2.5.0", "https://example.test"),
                TestContext.Current.CancellationToken);
            Assert.True(Directory.Exists(directory));
        }

        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task FailedFirstCheckIsCachedToAvoidRepeatedRequests()
    {
        var now = new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero);
        var cache = new MemoryUpdateCache();
        var client = new FakeReleaseClient(null);
        var checker = CreateChecker("2.4.1", client, cache, now);

        Assert.Null(await checker.CheckAsync(TestContext.Current.CancellationToken));
        Assert.Null(await checker.CheckAsync(TestContext.Current.CancellationToken));

        Assert.Equal(1, client.CallCount);
        Assert.Equal(now, cache.Entry?.CheckedAtUtc);
        Assert.Null(cache.Entry?.LatestVersion);
    }

    [Fact]
    public async Task JsonCacheRoundTripsEntry()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"s100-update-{Guid.NewGuid():N}");
        var path = Path.Combine(directory, "update-cache.json");
        var entry = new CliUpdateCacheEntry(
            new DateTimeOffset(2026, 7, 30, 12, 0, 0, TimeSpan.Zero),
            "2.5.0",
            "https://example.test/v2.5.0");
        try
        {
            var cache = new JsonCliUpdateCache(path);

            await cache.SaveAsync(entry, TestContext.Current.CancellationToken);
            var loaded = await cache.LoadAsync(TestContext.Current.CancellationToken);

            Assert.Equal(entry, loaded);
        }
        finally
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    private static CliUpdateChecker CreateChecker(
        string currentVersion,
        ICliReleaseClient releaseClient,
        ICliUpdateCache cache,
        DateTimeOffset? now = null)
    {
        return new CliUpdateChecker(
            new CliVersionInfo(currentVersion, currentVersion),
            releaseClient,
            cache,
            new FixedTimeProvider(now ?? DateTimeOffset.UtcNow));
    }

    [Theory]
    [InlineData("--version")]
    [InlineData("-v")]
    public async Task VersionIsOneLineHoweverNarrowTheConsole(string option)
    {
        // A nightly's version is longer than 80 columns, the width of a
        // redirected console: wrapped, it broke `s100 --version | cut -d+ -f1`
        // in the container smoke test.
        var version = new CliVersionInfo("0.30.3-nightly.20261124", "0.30.3-nightly.20261124+336927d3bdafc0c34f35eb098da29dd8f50f4619");
        var standardOut = new StringWriter();
        var console = CreateConsole(standardOut);
        console.Profile.Width = 40;

        var exitCode = await CliRunner.RunAsync([option], version, new FixedUpdateChecker(null), new StringWriter(), console);

        Assert.Equal(0, exitCode);
        Assert.Equal(
            $"0.30.3-nightly.20261124+336927d3bdafc0c34f35eb098da29dd8f50f4619 (nightly build, unsupported){Environment.NewLine}",
            standardOut.ToString());
    }

    private static IAnsiConsole CreateConsole(TextWriter writer)
    {
        return AnsiConsole.Create(new AnsiConsoleSettings
        {
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Out = new AnsiConsoleOutput(writer),
        });
    }

    private sealed class FixedUpdateChecker(CliUpdateNotice? notice) : ICliUpdateChecker
    {
        public Task<CliUpdateNotice?> CheckAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult(notice);
        }
    }

    private sealed class LanguageUpdateChecker : ICliUpdateChecker
    {
        public CultureInfo? Language { get; private set; }

        public Task<CliUpdateNotice?> CheckAsync(CancellationToken cancellationToken = default)
        {
            Language = CultureInfo.CurrentUICulture;
            return Task.FromResult<CliUpdateNotice?>(null);
        }
    }

    private sealed class NeverCompletingUpdateChecker : ICliUpdateChecker
    {
        public Task<CliUpdateNotice?> CheckAsync(CancellationToken cancellationToken = default)
        {
            var completion = new TaskCompletionSource<CliUpdateNotice?>();
            return completion.Task;
        }
    }

    private sealed class FakeReleaseClient(GitHubReleaseInfo? release) : ICliReleaseClient
    {
        public int CallCount { get; private set; }

        public Task<GitHubReleaseInfo?> GetLatestReleaseAsync(
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(release);
        }
    }

    private sealed class MemoryUpdateCache : ICliUpdateCache
    {
        public CliUpdateCacheEntry? Entry { get; set; }

        public int LoadCount { get; private set; }

        public int SaveCount { get; private set; }

        public Task<CliUpdateCacheEntry?> LoadAsync(
            CancellationToken cancellationToken = default)
        {
            LoadCount++;
            return Task.FromResult(Entry);
        }

        public Task SaveAsync(
            CliUpdateCacheEntry entry,
            CancellationToken cancellationToken = default)
        {
            SaveCount++;
            Entry = entry;
            return Task.CompletedTask;
        }
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class ThrowingTextWriter : StringWriter
    {
        public override Task WriteLineAsync(string? value)
        {
            return Task.FromException(new IOException("Standard error is unavailable."));
        }
    }
}
