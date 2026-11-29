namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>How long a test waits for a signal that should come at once.</summary>
internal static class TestWaits
{
    /// <summary>
    /// The longest a test waits for a signal that arrives through the thread
    /// pool, such as a render starting, a continuation running or a queued
    /// post. On the windows-11-arm CI runner the whole test run shares four
    /// cores, and a probe there measured thread-pool stalls of up to 10 s with
    /// nothing in the test process blocking the pool (#1684). The wait only
    /// bounds a hang: a passing test takes milliseconds.
    /// </summary>
    public static readonly TimeSpan Signal = TimeSpan.FromMinutes(1);
}
