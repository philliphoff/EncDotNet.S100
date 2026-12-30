using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Media;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Renderers.Skia;
using EncDotNet.S100.Rendering.Engine;
using EncDotNet.S100.Viewer.Services;
using EncDotNet.S100.Viewer.Services.DynamicSources.Position;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using Spectre.Console.Cli;

namespace EncDotNet.S100.Viewer;

internal sealed class ViewerCommandSettings : CommandSettings
{
    // ── Catalogues / datasets ────────────────────────────────────────

    [CommandOption("-f|--fc <PATH>")]
    [Description("Feature catalogue XML file path. The product spec is detected automatically. May be specified multiple times.")]
    public string[]? FeatureCatalogues { get; set; }

    [CommandOption("-p|--pc <PATH>")]
    [Description("Portrayal catalogue folder path. The product spec is detected automatically. May be specified multiple times.")]
    public string[]? PortrayalCatalogues { get; set; }

    [CommandOption("--catalogue-version <VERSION>")]
    [Description("Which bundled catalogue edition draws charts of a product bundled at several editions (S-101), for this run only: latest, match (the edition each chart was made for) or a bundled version such as 2.0.0. Locks the Edition setting on the Catalogues tab and isn't saved.")]
    public string? CatalogueVersion { get; set; }

    // ── MCP server (agent automation) ────────────────────────────────

    [CommandOption("--mcp")]
    [Description("Start the embedded MCP server on launch, overriding the persisted setting for this run.")]
    public bool Mcp { get; set; }

    [CommandOption("--mcp-port <PORT>")]
    [Description("TCP port for the MCP server. 0 (the default) picks an ephemeral port. Implies --mcp.")]
    public int? McpPort { get; set; }

    [CommandOption("--mcp-bind <ADDRESS>")]
    [Description("MCP server bind address (loopback only is recommended). Implies --mcp.")]
    public string? McpBind { get; set; }

    [CommandOption("--mcp-port-file <PATH>")]
    [Description("Write the bound MCP endpoint URI to this file once the server is listening, so an agent can discover an ephemeral port. Implies --mcp.")]
    public string? McpPortFile { get; set; }

    [CommandOption("--secom-identity <PATH>")]
    [Description("Present this MCP client certificate (PKCS#12 or PEM with its key) to SECOM services that ask for one, for this run only, overriding the identity chosen in Settings > Keys & certificates. The password, if any, is read from the SOUNDCHARTS_SECOM_IDENTITY_PASSWORD environment variable.")]
    public string? SecomIdentity { get; set; }

    [CommandOption("--mcp-toolsets <NAMES>")]
    [Description("Serve only these MCP toolsets for this run, comma-separated, overriding Settings > Integrations: query, datasets, presentation, routes, passage, tides, library, warnings, display, map, ui, diagnostics; or a profile: route-planning, visual-check; or all. Implies --mcp.")]
    public string? McpToolsets { get; set; }

    [CommandOption("--mcp-test-hooks")]
    [Description("Register test-only MCP tools such as set_test_clock, which moves, freezes or speeds up the viewer's notion of now. For scripted testing only. Implies --mcp.")]
    public bool McpTestHooks { get; set; }

    // ── Settings isolation ───────────────────────────────────────────

    [CommandOption("--settings <PATH>")]
    [Description("Use the settings file at this path instead of the per-user default. Lets agent runs avoid the real profile.")]
    public string? SettingsPath { get; set; }

    [CommandOption("--data-dir <PATH>")]
    [Description("Redirect all settings AND disk caches under this folder (also honoured via the S100_DATA_DIR env var). Point at an empty temp directory for a guaranteed-fresh instance; --settings still overrides just the settings file.")]
    public string? DataDir { get; set; }

    [CommandOption("--cache-dir <PATH>")]
    [Description("Redirect only the render caches (portrayal instructions, pattern clips, tiles) under this folder (also S100_CACHE_DIR). Settings and the Library stay put, so a performance run can start cold without clearing the real caches.")]
    public string? CacheDir { get; set; }

    [CommandOption("--ephemeral")]
    [Description("Run against a throwaway settings file that is never persisted, leaving the user's profile untouched.")]
    public bool Ephemeral { get; set; }

    [CommandOption("--allow-addin <ID>")]
    [Description("Allow the local out-of-process add-in with this id to run for this session only, without prompting or persisting to addins-trust.json. May be specified multiple times. Intended for headless or automated runs.")]
    public string[]? AllowAddins { get; set; }

    [CommandOption("--addin-dir <PATH>")]
    [Description("Also look for add-ins in this folder (one with an addin.json, or a folder of add-in folders), for this session only, for every capability; it is searched first. May be specified multiple times. An add-in found here still needs to be allowed, for example with --allow-addin.")]
    public string[]? AddinDirectories { get; set; }

    // ── Viewport ─────────────────────────────────────────────────────

    [CommandOption("--center <LATLON>")]
    [Description("Center the map on this WGS-84 latitude,longitude after loading (e.g. 47.6,-122.3). Requires --zoom; suppresses auto-zoom-to-extent.")]
    public string? Center { get; set; }

    [CommandOption("--zoom <LEVEL>")]
    [Description("Web-mercator zoom level (0-24) to apply with --center. Suppresses auto-zoom-to-extent.")]
    public double? Zoom { get; set; }

    [CommandOption("--bbox <BBOX>")]
    [Description("Zoom to this WGS-84 bounding box after loading (e.g. 47.5,-122.5,47.7,-122.1). Suppresses auto-zoom-to-extent.")]
    public string? BoundingBox { get; set; }

    // ── Render state ─────────────────────────────────────────────────

    [CommandOption("--palette <PALETTE>")]
    [Description("ECDIS palette to use: Day, Dusk, or Night. Overrides the persisted palette for this run.")]
    public string? Palette { get; set; }

    [CommandOption("--display-category <CATEGORY>")]
    [Description("ECDIS display category: DisplayBase, Standard, OtherInformation, or All. Overrides the persisted category for this run.")]
    public string? DisplayCategory { get; set; }

    [CommandOption("--basemap <MODE>")]
    [Description("Basemap mode: None, Offline (bundled Natural Earth land), or Online (OpenStreetMap). Overrides the persisted setting for this run; use None/Offline for offline operation. Legacy true/false are accepted (true=Online, false=None).")]
    public string? Basemap { get; set; }

    [CommandOption("--time-step <STEP>")]
    [Description("For time-varying data, jump to this time step after loading — a zero-based index or an ISO-8601 UTC timestamp.")]
    public string? TimeStep { get; set; }

    // ── Own-ship helm ────────────────────────────────────────────────

    [CommandOption("--own-ship-pos <LATLON>")]
    [Description("Turn on the simulated own ship and place it at this WGS-84 latitude,longitude after loading (e.g. 47.6,-122.3).")]
    public string? OwnShipPosition { get; set; }

    [CommandOption("--own-ship-cog <DEG>")]
    [Description("Set the simulated own-ship course over ground in degrees true [0,360).")]
    public double? OwnShipCourse { get; set; }

    [CommandOption("--own-ship-sog <MS>")]
    [Description("Set the simulated own-ship speed over ground in metres per second (>= 0).")]
    public double? OwnShipSpeed { get; set; }

    [CommandOption("--own-ship-input <SPEC>")]
    [Description("Turn on own ship in live Position input mode using this input for this run only (also via SOUNDCHARTS_POSITION_INPUT): e.g. nmea:udp://0.0.0.0:10110, udp:10110, tcp://host:10110, gpsd:localhost:2947, or https://host:port.")]
    public string? OwnShipInput { get; set; }

    [CommandOption("--sonar-input <SPEC>")]
    [Description("Turn on the forward-looking sonar with this input for this run only: simulator, udp:PORT, udp://ADDRESS:PORT or tcp://HOST:PORT for ping messages, nmea:udp:PORT or nmea:tcp://HOST:PORT for an echo sounder, recording:PATH, or https://HOST:PORT for a remote endpoint.")]
    public string? SonarInput { get; set; }

    // ── Logging / diagnostics ────────────────────────────────────────

    [CommandOption("--log-file <PATH>")]
    [Description("Append structured viewer logs to this file in addition to the standard diagnostics output.")]
    public string? LogFile { get; set; }

    [CommandOption("--crash-log <PATH>")]
    [Description("Path for the crash log (default: a 'viewer-crash.log' file in the system temp directory).")]
    public string? CrashLog { get; set; }

    [CommandOption("-v|--verbose")]
    [Description("Enable verbose (Debug-level) logging.")]
    public bool Verbose { get; set; }

    [CommandOption("--no-crash-notice")]
    [Description("Skip crash detection for this run: don't report an earlier unexpected shutdown and don't leave a crash marker. Implied by --ephemeral and the --mcp options, so automated runs that are force-quit never show the crash-recovery notification.")]
    public bool NoCrashNotice { get; set; }

    [CommandOption("--demo-notifications")]
    [Description("Seed a set of sample notification cards on launch to visually exercise the notification overlay (developer aid).")]
    public bool DemoNotifications { get; set; }

    [CommandOption("--language <TAG>")]
    [Description("Show the UI in this language for this run only, such as en, overriding Settings > General > Language. It must be one SoundCharts is translated into.")]
    public string? Language { get; set; }

    [CommandOption("--pseudo-language")]
    [Description("Show the UI in a made-up language for this run: accented, about 40% longer and in brackets. Text that stays plain English isn't localizable; text without its closing bracket is cut off (developer aid).")]
    public bool UsePseudoLanguage { get; set; }

    // ── Positional ───────────────────────────────────────────────────

    [CommandArgument(0, "[datasets]")]
    [Description("One or more dataset file paths to open.")]
    public string[]? Datasets { get; set; }

    /// <summary>
    /// True when any MCP-related option was supplied on the command
    /// line. Such a run enables the server and must not persist the
    /// bound port back to the user's settings file.
    /// </summary>
    public bool McpRequested =>
        Mcp || McpPort.HasValue || McpBind is not null || McpPortFile is not null || McpTestHooks || McpToolsets is not null;

    /// <summary>
    /// True when this run takes part in unclean-shutdown detection: it
    /// reports earlier crashed sessions and leaves its own crash marker.
    /// False for automated runs (<c>--ephemeral</c>, any MCP option) and
    /// when <c>--no-crash-notice</c> is given, since those runs are often
    /// force-quit on purpose and must neither show the crash-recovery
    /// notification nor leave a marker for the user's next launch.
    /// </summary>
    public bool CrashDetectionEnabled => !(Ephemeral || McpRequested || NoCrashNotice);

    /// <summary>
    /// True when the user supplied an explicit viewport (center+zoom or
    /// a bounding box). When set, the window suppresses its automatic
    /// zoom-to-extent so the requested framing is deterministic.
    /// </summary>
    public bool HasExplicitViewport => Center is not null || BoundingBox is not null;

    /// <summary>Parsed center as (latitude, longitude), or <c>null</c>.</summary>
    public GeoPosition? ParsedCenter =>
        TryParseLatLon(Center, out var lat, out var lon) ? new GeoPosition(lat, lon) : null;

    /// <summary>Parsed bounding box as (south, west, north, east), or <c>null</c>.</summary>
    public (double South, double West, double North, double East)? ParsedBoundingBox =>
        TryParseBoundingBox(BoundingBox, out var s, out var w, out var n, out var e) ? (s, w, n, e) : null;

    /// <summary>Parsed own-ship position as (latitude, longitude), or <c>null</c>.</summary>
    public GeoPosition? ParsedOwnShipPosition =>
        TryParseLatLon(OwnShipPosition, out var lat, out var lon) ? new GeoPosition(lat, lon) : null;

    /// <summary>True when any simulated own-ship helm option was supplied.</summary>
    public bool HasOwnShipOption =>
        OwnShipPosition is not null || OwnShipCourse.HasValue || OwnShipSpeed.HasValue;

    /// <summary>
    /// Resolves the live position input spec from <see cref="OwnShipInput"/> or
    /// <see cref="PositionInputService.InputEnvironmentVariable"/>. Explicit
    /// simulated CLI helm options (<see cref="HasOwnShipOption"/>) take
    /// precedence over the environment variable.
    /// </summary>
    public string? ResolveOwnShipInput(Func<string, string?>? environment = null)
    {
        if (!string.IsNullOrWhiteSpace(OwnShipInput))
            return OwnShipInput.Trim();
        if (HasOwnShipOption)
            return null;
        var env = (environment ?? Environment.GetEnvironmentVariable)(PositionInputService.InputEnvironmentVariable);
        return string.IsNullOrWhiteSpace(env) ? null : env.Trim();
    }

    public override Spectre.Console.ValidationResult Validate()
    {
        if (Center is not null && !TryParseLatLon(Center, out _, out _))
            return Spectre.Console.ValidationResult.Error(
                $"--center must be 'LAT,LON' in decimal degrees (got '{Center}').");

        if (Center is not null && !Zoom.HasValue)
            return Spectre.Console.ValidationResult.Error("--center requires --zoom.");

        if (Zoom is { } z && (z < 0 || z > 24))
            return Spectre.Console.ValidationResult.Error("--zoom must be between 0 and 24.");

        if (BoundingBox is not null && !TryParseBoundingBox(BoundingBox, out _, out _, out _, out _))
            return Spectre.Console.ValidationResult.Error(
                $"--bbox must be 'SOUTH,WEST,NORTH,EAST' in decimal degrees with south<north and west<east (got '{BoundingBox}').");

        if (Center is not null && BoundingBox is not null)
            return Spectre.Console.ValidationResult.Error("--center/--zoom and --bbox are mutually exclusive.");

        if (McpPort is { } port && (port < 0 || port > 65535))
            return Spectre.Console.ValidationResult.Error("--mcp-port must be between 0 and 65535.");

        if (McpToolsets is not null && !EncDotNet.S100.Mcp.McpToolsets.TryParse(McpToolsets, out _, out var toolsetError))
            return Spectre.Console.ValidationResult.Error($"--mcp-toolsets: {toolsetError}");
        if (McpBind is not null && !System.Net.IPAddress.TryParse(McpBind, out _))
            return Spectre.Console.ValidationResult.Error(
                $"--mcp-bind must be a valid IP address (got '{McpBind}').");

        if (Palette is not null && !Enum.TryParse<EncDotNet.S100.Pipelines.PaletteType>(Palette, ignoreCase: true, out _))
            return Spectre.Console.ValidationResult.Error(
                $"--palette must be Day, Dusk, or Night (got '{Palette}').");

        if (DisplayCategory is not null &&
            !Enum.TryParse<EncDotNet.S100.Datasets.Pipelines.EcdisDisplayCategory>(DisplayCategory.Trim(), ignoreCase: true, out _))
            return Spectre.Console.ValidationResult.Error(
                $"--display-category must be DisplayBase, Standard, OtherInformation, or All (got '{DisplayCategory}').");

        if (Ephemeral && SettingsPath is not null)
            return Spectre.Console.ValidationResult.Error("--ephemeral and --settings are mutually exclusive.");

        if (OwnShipPosition is not null && !TryParseLatLon(OwnShipPosition, out _, out _))
            return Spectre.Console.ValidationResult.Error(
                $"--own-ship-pos must be 'LAT,LON' in decimal degrees (got '{OwnShipPosition}').");

        if (OwnShipCourse is { } cog && (double.IsNaN(cog) || double.IsInfinity(cog) || cog < 0 || cog >= 360))
            return Spectre.Console.ValidationResult.Error("--own-ship-cog must be in [0, 360) degrees.");

        if (OwnShipSpeed is { } sog && (double.IsNaN(sog) || double.IsInfinity(sog) || sog < 0))
            return Spectre.Console.ValidationResult.Error("--own-ship-sog must be a non-negative number of metres per second.");

        if (OwnShipInput is not null)
        {
            if (HasOwnShipOption)
                return Spectre.Console.ValidationResult.Error("--own-ship-input cannot be combined with --own-ship-pos, --own-ship-cog, or --own-ship-sog.");
            if (!PositionInputService.TryParseStartupSpec(OwnShipInput, out _, out var inputError))
                return Spectre.Console.ValidationResult.Error($"--own-ship-input: {inputError}");
        }

        if (SonarInput is not null && Services.Sonar.SonarInput.FromStartupValue(SonarInput, out var sonarError) is null)
            return Spectre.Console.ValidationResult.Error($"--sonar-input: {sonarError}");

        if (Language is not null)
        {
            if (UsePseudoLanguage)
                return Spectre.Console.ValidationResult.Error("--language and --pseudo-language are mutually exclusive.");
            if (UiLanguages.Installed.Find(Language) is null)
                return Spectre.Console.ValidationResult.Error(
                    $"--language must be one of {string.Join(", ", UiLanguages.Installed.Shipped.Select(l => l.Name))} (got '{Language}').");
        }

        if (CatalogueVersion is not null && CatalogueVersionError(CatalogueVersion) is { } versionError)
            return Spectre.Console.ValidationResult.Error(versionError);

        return Spectre.Console.ValidationResult.Success();
    }

    /// <summary>The <c>--catalogue-version</c> policy, or null when not given.</summary>
    public EncDotNet.S100.Core.CatalogueEditionPolicy? CatalogueEdition =>
        EncDotNet.S100.Core.CatalogueEditionPolicy.TryParse(CatalogueVersion, out var policy) ? policy : null;

    // The same wording as the s100 CLI's --catalogue-version.
    private static string? CatalogueVersionError(string value)
    {
        var bundled = EncDotNet.S100.Datasets.Pipelines.CatalogueEditions.VersionedProducts
            .SelectMany(EncDotNet.S100.Datasets.Pipelines.CatalogueEditions.GetBundledVersions)
            .Distinct()
            .OrderDescending()
            .ToList();
        var accepted = $"Use latest, match or a bundled version: {string.Join(", ", bundled)}.";
        if (!EncDotNet.S100.Core.CatalogueEditionPolicy.TryParse(value, out var policy))
            return $"Invalid --catalogue-version value '{value}'. {accepted}";
        return policy.PinnedVersion is { } version && !bundled.Contains(version)
            ? $"Catalogue version {version} isn't bundled. {accepted}"
            : null;
    }

    internal static bool TryParseLatLon(string? raw, out double latitude, out double longitude)
    {
        latitude = 0;
        longitude = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var parts = raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2) return false;
        if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out latitude)) return false;
        if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out longitude)) return false;
        return latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180;
    }

    internal static bool TryParseBoundingBox(
        string? raw, out double south, out double west, out double north, out double east)
    {
        south = west = north = east = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var parts = raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 4) return false;
        if (!double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out south)) return false;
        if (!double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out west)) return false;
        if (!double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out north)) return false;
        if (!double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out east)) return false;
        return south is >= -90 and <= 90 && north is >= -90 and <= 90
            && west is >= -180 and <= 180 && east is >= -180 and <= 180
            && south < north && west < east;
    }
}

internal sealed class ViewerCommand : Command<ViewerCommandSettings>
{
    public override int Execute(CommandContext context, ViewerCommandSettings settings, CancellationToken cancellationToken)
    {
        App.StartupOptions = settings;

        // Before anything reads a string: a {x:Static} value is read once.
        UiLanguages.UseFor(settings);
        UseGraphFontFor(CultureInfo.CurrentUICulture);

        // Route crash logging to the user-chosen path (or temp default)
        // before any startup code can fault.
        CrashLog.ConfigurePath(settings.CrashLog);

        try
        {
            AppBuilder.Configure<App>()
                .UsePlatformDetect()
                .With(CreateSkiaOptions())
                .WithInterFont()
                .With(CreateFontOptions())
                .LogToTrace()
                .StartWithClassicDesktopLifetime([]);
        }
        catch (System.Exception ex)
        {
            System.Console.Error.WriteLine($"[FATAL] {ex}");
            CrashLog.Append("FATAL", ex.ToString());
            throw;
        }

        return 0;
    }

    /// <summary>
    /// Sizes the GPU resource cache so the tiles every drawing layer blits stay
    /// resident between frames instead of being re-uploaded on each paint
    /// (see <see cref="ChartSessionOptions.SkiaGpuResourceMb"/>).
    /// </summary>
    internal static SkiaOptions CreateSkiaOptions() => new()
    {
        MaxGpuResourceSizeBytes = (long)(ChartEngine.Options.SkiaGpuResourceMb * 1024 * 1024),
    };

    /// <summary>
    /// The family name of the Inter font bundled by <c>Avalonia.Fonts.Inter</c>
    /// and registered by <c>WithInterFont</c>.
    /// </summary>
    internal const string DefaultFontFamilyName = "fonts:Inter#Inter";

    /// <summary>
    /// Makes the bundled Inter the UI's default font on every platform.
    /// </summary>
    /// <remarks>
    /// <c>WithInterFont</c> only registers Inter; without a default family name
    /// Avalonia uses the platform's default typeface. That is San Francisco on
    /// macOS and Segoe UI on Windows, but on Linux it is Skia's fontconfig
    /// fallback for an unnamed family, which is often a serif (DejaVu Serif)
    /// even when the desktop's sans-serif is set. Glyphs Inter lacks still
    /// fall back to the system's fonts. The Linux build of Skia can't look those
    /// up by character, so there every installed family is listed as a fallback.
    /// Elsewhere a Japanese, Korean or Chinese UI lists the platform's fonts for
    /// its language: macOS would give Japanese a Chinese font for its kanji only.
    /// </remarks>
    internal static FontManagerOptions CreateFontOptions() => new()
    {
        DefaultFamilyName = DefaultFontFamilyName,
        FontFallbacks = Renderers.Skia.FontFallback.PlatformMatchesCharacters
            ? CreateEastAsianFallbacks(CultureInfo.CurrentUICulture)
            : CreateFontFallbacks(Renderers.Skia.FontFallback.FamiliesFor(HanStyleFor(CultureInfo.CurrentUICulture))),
    };

    /// <summary>One fallback, for any character, per family in <paramref name="families"/>.</summary>
    internal static IReadOnlyList<Avalonia.Media.FontFallback> CreateFontFallbacks(IEnumerable<string> families) =>
        [.. families.Select(family => new Avalonia.Media.FontFallback { FontFamily = new FontFamily(family) })];

    /// <summary>
    /// The platform's fonts for a UI in <paramref name="culture"/>, for East Asian
    /// characters only so that symbols such as arrows keep their font, or
    /// <see langword="null"/> when the language needs none.
    /// </summary>
    internal static IReadOnlyList<Avalonia.Media.FontFallback>? CreateEastAsianFallbacks(CultureInfo culture)
    {
        if (culture.TwoLetterISOLanguageName is not ("ja" or "ko" or "zh"))
            return null;

        // The blocks FontFallback takes as East Asian.
        var range = UnicodeRange.Parse(
            "U+1100-11FF,U+2E80-9FFF,U+A960-A97F,U+AC00-D7FF,U+F900-FAFF,U+FE30-FE4F,U+FF00-FFEF,U+20000-3FFFF");
        return
        [
            .. Renderers.Skia.FontFallback.PreferredFamiliesFor(HanStyleFor(culture))
                .Select(family => new Avalonia.Media.FontFallback { FontFamily = new FontFamily(family), UnicodeRange = range }),
        ];
    }

    /// <summary>
    /// Gives the graphs a font for a Japanese, Korean or Chinese UI. LiveCharts
    /// draws a whole label in one font, which it finds by the first character
    /// the default font lacks: a Chinese font for Japanese on macOS, without kana.
    /// </summary>
    internal static void UseGraphFontFor(CultureInfo culture)
    {
        if (culture.TwoLetterISOLanguageName is not ("ja" or "ko" or "zh"))
            return;

        var style = HanStyleFor(culture);
        var letter = style switch { HanStyle.Japanese => 'あ', HanStyle.Korean => '가', _ => '海' };
        if (Renderers.Skia.FontFallback.Match(letter, style) is { } typeface)
            LiveCharts.Configure(config => config.HasTextSettings(new TextSettings { DefaultTypeface = typeface }));
    }

    /// <summary>The regional forms of Han characters a UI in <paramref name="culture"/> uses.</summary>
    internal static HanStyle HanStyleFor(CultureInfo culture) => culture.TwoLetterISOLanguageName switch
    {
        "ja" => HanStyle.Japanese,
        "ko" => HanStyle.Korean,
        "zh" when culture.Name.Contains("Hant", StringComparison.OrdinalIgnoreCase)
            || culture.Name is "zh-TW" or "zh-HK" or "zh-MO" => HanStyle.TraditionalChinese,
        _ => HanStyle.SimplifiedChinese,
    };
}
