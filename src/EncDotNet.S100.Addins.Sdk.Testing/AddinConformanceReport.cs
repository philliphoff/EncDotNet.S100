namespace EncDotNet.S100.Addins.Sdk.Testing;

/// <summary>The result of one conformance check.</summary>
/// <param name="Name">What was checked, as a sentence.</param>
/// <param name="Passed">Whether the add-in passed.</param>
/// <param name="Message">Why it failed; <c>null</c> when it passed.</param>
public sealed record AddinConformanceCheck(string Name, bool Passed, string? Message = null);

/// <summary>The results of a conformance suite.</summary>
public sealed class AddinConformanceReport
{
    internal AddinConformanceReport(string suite, IReadOnlyList<AddinConformanceCheck> checks)
    {
        Suite = suite;
        Checks = checks;
    }

    /// <summary>The suite, such as <c>ais.provider.v1</c>.</summary>
    public string Suite { get; }

    /// <summary>Each check, in the order it ran.</summary>
    public IReadOnlyList<AddinConformanceCheck> Checks { get; }

    /// <summary>Whether every check passed.</summary>
    public bool Passed => Checks.All(check => check.Passed);

    /// <summary>The checks that failed.</summary>
    public IReadOnlyList<AddinConformanceCheck> Failures => [.. Checks.Where(check => !check.Passed)];

    /// <summary>Throws when a check failed, so a test fails with every reason.</summary>
    /// <exception cref="AddinConformanceException">A check failed.</exception>
    public void ThrowIfFailed()
    {
        if (!Passed)
        {
            throw new AddinConformanceException(this);
        }
    }

    /// <inheritdoc />
    public override string ToString() =>
        $"{Suite}: {Checks.Count(check => check.Passed)} of {Checks.Count} checks passed."
        + string.Concat(Failures.Select(failure => $"{Environment.NewLine}- {failure.Name}: {failure.Message}"));
}

/// <summary>Thrown by <see cref="AddinConformanceReport.ThrowIfFailed"/> when an add-in failed a conformance check.</summary>
public sealed class AddinConformanceException : Exception
{
    /// <summary>Creates the exception.</summary>
    /// <param name="report">The report with the failures.</param>
    public AddinConformanceException(AddinConformanceReport report)
        : base((report ?? throw new ArgumentNullException(nameof(report))).ToString())
    {
        Report = report;
    }

    /// <summary>The report.</summary>
    public AddinConformanceReport Report { get; }
}

/// <summary>Collects check results; a failed check doesn't stop the suite.</summary>
internal sealed class ConformanceRun(string suite)
{
    private readonly List<AddinConformanceCheck> _checks = [];

    public async Task CheckAsync(string name, Func<Task<string?>> check)
    {
        string? failure;
        try
        {
            failure = await check().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            failure = $"{ex.GetType().Name}: {ex.Message}";
        }

        _checks.Add(new AddinConformanceCheck(name, failure is null, failure));
    }

    public void Skip(string name, string reason) => _checks.Add(new AddinConformanceCheck(name, false, reason));

    public AddinConformanceReport ToReport() => new(suite, [.. _checks]);
}
