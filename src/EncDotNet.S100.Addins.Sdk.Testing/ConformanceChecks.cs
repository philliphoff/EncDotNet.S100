using Grpc.Core;

namespace EncDotNet.S100.Addins.Sdk.Testing;

/// <summary>Checks shared by the suites.</summary>
internal static class ConformanceChecks
{
    public static async Task<string?> ExpectInvalidArgumentAsync<TEvent>(AddinTestStream<TEvent> stream, TimeSpan timeout, CancellationToken cancellationToken)
        where TEvent : class
    {
        try
        {
            var until = DateTime.UtcNow + timeout;
            while (DateTime.UtcNow < until)
            {
                if (await stream.NextAsync(until - DateTime.UtcNow, cancellationToken).ConfigureAwait(false) is null)
                {
                    return stream.IsCompleted ? "The call ended without an error." : $"The call was still open after {timeout}.";
                }
            }

            return $"The call was still open after {timeout}.";
        }
        catch (RpcException ex)
        {
            return ex.StatusCode == StatusCode.InvalidArgument ? null : $"The call ended with {ex.StatusCode}.";
        }
    }

    public static bool IsValidPosition(double latitude, double longitude) =>
        latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180;
}
