using EncDotNet.S100.Mcp;
using EncDotNet.S100.Timing;
using EncDotNet.S100.Viewer.Services;
using ModelContextProtocol.Server;

namespace EncDotNet.S100.Viewer.McpTools.Groups;

/// <summary>The tools for scripted testing, offered only when the viewer was started
/// with <c>--mcp-test-hooks</c>: <c>set_test_clock</c> and the <c>ui_*</c> tools,
/// which can click anything in the UI.</summary>
internal sealed class TestHooksMcpToolGroup : IViewerMcpToolGroup
{
    private readonly ViewerSettings _settings;
    private readonly AdjustableTimeProvider _clock;
    private readonly IViewerUiAutomation? _uiAutomation;

    public TestHooksMcpToolGroup(
        ViewerSettings settings,
        AdjustableTimeProvider clock,
        IViewerUiAutomation? uiAutomation)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(clock);

        _settings = settings;
        _clock = clock;
        _uiAutomation = uiAutomation;
    }

    /// <inheritdoc />
    public string Toolset => McpToolsets.Ui;

    /// <inheritdoc />
    public IEnumerable<McpServerTool> CreateTools() => McpToolsets.AssignDefault(Toolset, CreateGroupTools());

    private IEnumerable<McpServerTool> CreateGroupTools()
    {
        if (!_settings.McpTestHooks)
            yield break;

        yield return ViewerStateMcpAdapters.Create(new SetTestClockTool(_clock));

        if (_uiAutomation is not null)
        {
            yield return UiAutomationMcpAdapters.Create(new UiTreeTool(_uiAutomation));
            foreach (var action in Enum.GetValues<UiAction>())
                yield return UiAutomationMcpAdapters.Create(new UiActionTool(_uiAutomation, action));
        }
    }
}
