using EncDotNet.S100.Core;

namespace EncDotNet.S100.ExchangeSets.Protection;

/// <summary>
/// The exception thrown when a protected dataset cannot be opened under its
/// Part 15 permit.
/// </summary>
public sealed class DatasetPermitException : InvalidOperationException, ICodedException
{
    /// <summary>
    /// Creates an exception for a rejected permit evaluation.
    /// </summary>
    /// <param name="result">The permit evaluation that rejected the dataset.</param>
    /// <exception cref="ArgumentException"><paramref name="result"/> doesn't reject the dataset.</exception>
    public DatasetPermitException(PermitEvaluationResult result)
        : base(CreateMessage(result))
    {
        Evaluation = result;
        ErrorCode = CodeOf(result);
    }

    /// <summary>The permit evaluation that rejected the dataset.</summary>
    public PermitEvaluationResult Evaluation { get; }

    /// <inheritdoc />
    public ErrorCode ErrorCode { get; }

    private static string CreateMessage(PermitEvaluationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var code = CodeOf(result);
        return $"{code.Id}: {result.Detail ?? code.Message}";
    }

    private static ErrorCode CodeOf(PermitEvaluationResult result) =>
        ProtectionErrors.Of(result.Failure ?? throw new ArgumentException("The permit doesn't refuse the dataset.", nameof(result)));
}
