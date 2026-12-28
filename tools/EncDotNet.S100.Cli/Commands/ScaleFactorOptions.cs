using Spectre.Console;

namespace EncDotNet.S100.Cli.Commands;

/// <summary>Checks the <c>--symbol-scale</c> and <c>--text-scale</c> options.</summary>
internal static class ScaleFactorOptions
{
    /// <summary>Checks that both factors are positive, finite numbers.</summary>
    /// <param name="symbolScale">The <c>--symbol-scale</c> value.</param>
    /// <param name="textScale">The <c>--text-scale</c> value.</param>
    /// <returns>Success, or an error that names the option.</returns>
    public static ValidationResult Validate(double symbolScale, double textScale)
    {
        if (!(symbolScale > 0) || !double.IsFinite(symbolScale))
            return ValidationResult.Error("--symbol-scale must be a number greater than 0.");
        if (!(textScale > 0) || !double.IsFinite(textScale))
            return ValidationResult.Error("--text-scale must be a number greater than 0.");
        return ValidationResult.Success();
    }
}
