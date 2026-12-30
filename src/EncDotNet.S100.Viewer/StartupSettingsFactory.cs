namespace EncDotNet.S100.Viewer;

/// <summary>
/// Builds the <see cref="ViewerSettings"/> instance for a run, applying
/// any command-line overrides on top of the persisted profile. Kept
/// free of Avalonia/GUI dependencies so the override logic is unit
/// testable in isolation.
/// </summary>
internal static class StartupSettingsFactory
{
    /// <summary>
    /// Resolves the settings file for this run and layers the supplied
    /// <paramref name="options"/> over it.
    /// </summary>
    /// <remarks>
    /// Path selection (see <see cref="ViewerDataPaths"/>):
    /// <list type="bullet">
    /// <item><c>--data-dir &lt;PATH&gt;</c> (or <c>S100_DATA_DIR</c>) re-roots the
    /// settings file <em>and</em> all disk caches under one folder.</item>
    /// <item><c>--settings &lt;PATH&gt;</c> overrides just the settings file
    /// (still combinable with <c>--data-dir</c>).</item>
    /// <item><c>--ephemeral</c> loads the profile read-only — nothing is
    /// persisted, so the underlying profile is never mutated.</item>
    /// <item>otherwise the per-user default profile is used as before.</item>
    /// </list>
    /// MCP, palette, and display-category options override the loaded
    /// values for the lifetime of the process only.
    /// </remarks>
    public static ViewerSettings Create(ViewerCommandSettings? options) =>
        Create(options, ViewerDataPaths.Resolve(options));

    /// <summary>
    /// Resolves the settings file from the supplied <paramref name="dataPaths"/>
    /// and layers the command-line <paramref name="options"/> over it. The
    /// caller passes a pre-resolved <see cref="ViewerDataPaths"/> so the same
    /// instance drives both the settings file and the disk-cache locations.
    /// </summary>
    public static ViewerSettings Create(ViewerCommandSettings? options, ViewerDataPaths dataPaths)
    {
        ArgumentNullException.ThrowIfNull(dataPaths);

        var settings = ViewerSettings.Load(dataPaths.SettingsFilePath);
        if (options?.Ephemeral == true)
            settings.IsReadOnly = true;

        ApplyOverrides(settings, options);
        return settings;
    }

    private static void ApplyOverrides(ViewerSettings settings, ViewerCommandSettings? options)
    {
        if (options is null)
            return;

        // ── MCP ──────────────────────────────────────────────────────
        if (options.McpRequested)
        {
            settings.McpEnabled = true;
            settings.McpConfiguredFromCommandLine = true;
            if (options.McpPort is { } port)
                settings.McpPort = port;
            if (options.McpBind is { } bind && !string.IsNullOrWhiteSpace(bind))
                settings.McpBindAddress = bind;
            if (options.McpPortFile is { } portFile && !string.IsNullOrWhiteSpace(portFile))
                settings.McpPortFilePath = portFile;
            settings.McpTestHooks = options.McpTestHooks;
            if (options.McpToolsets is { } toolsets
                && EncDotNet.S100.Mcp.McpToolsets.TryParse(toolsets, out var selected, out _))
                settings.McpToolsetsOverride = selected;
        }

        settings.UiLanguageFromCommandLine = options.Language is not null || options.UsePseudoLanguage;

        // ── Render state ─────────────────────────────────────────────
        if (options.Palette is { } palette && !string.IsNullOrWhiteSpace(palette))
            settings.ColorProfile = NormalizeEnum<EncDotNet.S100.Pipelines.PaletteType>(palette, settings.ColorProfile);

        if (options.DisplayCategory is { } category && !string.IsNullOrWhiteSpace(category))
            settings.EcdisDisplayCategory =
                NormalizeEnum<EncDotNet.S100.Datasets.Pipelines.EcdisDisplayCategory>(category, settings.EcdisDisplayCategory);

        if (options.Basemap is { } basemap && !string.IsNullOrWhiteSpace(basemap))
            settings.BasemapMode = ParseBasemapMode(basemap, settings.BasemapMode);
    }

    /// <summary>
    /// Parses the <c>--basemap</c> value into a <see cref="BasemapMode"/>,
    /// accepting the legacy boolean form (true → Online, false → None)
    /// for backward compatibility (issue #295).
    /// </summary>
    private static BasemapMode ParseBasemapMode(string value, BasemapMode fallback)
    {
        var v = value.Trim();
        if (bool.TryParse(v, out var enabled))
            return enabled ? BasemapMode.Online : BasemapMode.None;
        return Enum.TryParse<BasemapMode>(v, ignoreCase: true, out var mode) ? mode : fallback;
    }

    private static string NormalizeEnum<TEnum>(string value, string fallback) where TEnum : struct, Enum =>
        Enum.TryParse<TEnum>(value.Trim(), ignoreCase: true, out var parsed)
            ? parsed.ToString()
            : fallback;
}
