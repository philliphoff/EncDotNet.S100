using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services.ProtectedData;
using EncDotNet.S100.Viewer.ViewModels.Keys;

namespace EncDotNet.S100.Viewer.Tests.Keys;

/// <summary>Where each reason a protected dataset stays closed leads (docs/design/protected-data-ux.md, §5).</summary>
public sealed class ProtectedDataGuideTests : IDisposable
{
    private readonly ProtectedDataTestSupport _support = new();
    private readonly List<KeysTab> _opened = [];

    public void Dispose() => _support.Dispose();

    [Fact]
    public void Each_problem_has_the_button_that_fixes_it()
    {
        using var tab = _support.Tab();
        var guide = new ProtectedDataGuide(() => tab, _opened.Add, () => null);

        var labels = Enum.GetValues<ProtectedDataProblem>().ToDictionary(p => p, p => guide.ActionFor(p)?.Label);

        Assert.Equal(
            new Dictionary<ProtectedDataProblem, string?>
            {
                [ProtectedDataProblem.NoSystem] = Strings.Keys_Systems_Add,
                [ProtectedDataProblem.PermitMissing] = Strings.Keys_Permits_Add,
                [ProtectedDataProblem.PermitInvalid] = null,
                [ProtectedDataProblem.PermitUntrusted] = Strings.Keys_Permit_SchemeAdmins,
                [ProtectedDataProblem.PermitExpired] = Strings.Keys_Permits_Add,
                [ProtectedDataProblem.PermitNotApplicable] = Strings.Keys_Permits_Add,
                [ProtectedDataProblem.PermitForAnotherSystem] = Strings.ProtectedData_OpenTab,
                [ProtectedDataProblem.WrongKey] = Strings.ProtectedData_OpenTab,
                [ProtectedDataProblem.DataCorrupt] = null,
            },
            labels);
        guide.ActionFor(ProtectedDataProblem.WrongKey)!.Value.Invoke();
        Assert.Equal([KeysTab.ProtectedData], _opened);
    }

    [Fact]
    public void Without_a_secret_store_a_missing_system_leads_to_the_tab()
    {
        // The tab's banner says what to do instead.
        var guide = new ProtectedDataGuide(() => null, _opened.Add, () => null);

        guide.ActionFor(ProtectedDataProblem.NoSystem)!.Value.Invoke();

        Assert.Equal([KeysTab.ProtectedData], _opened);
    }

    [Fact]
    public void Every_problem_has_short_text_of_its_own()
    {
        var texts = Enum.GetValues<ProtectedDataProblem>().Select(ProtectedDataProblems.DescribeShort).ToArray();

        Assert.All(texts, t => Assert.False(string.IsNullOrWhiteSpace(t)));
        Assert.Equal(texts.Length, texts.Distinct().Count());
    }
}
