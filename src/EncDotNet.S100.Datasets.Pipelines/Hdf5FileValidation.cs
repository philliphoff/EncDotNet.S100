using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Datasets.Pipelines;

/// <summary>
/// Runs a product's file rules for the S-102, S-104 and S-111 processors. The
/// rules read the HDF5 file itself, which the processors close after reading
/// (or share with the renderer), so it is opened again.
/// </summary>
internal static class Hdf5FileValidation
{
    /// <summary>Opens the dataset again and runs the rules on it.</summary>
    /// <param name="open">Opens the dataset's file.</param>
    /// <param name="product">The product, such as <c>S-102</c>.</param>
    /// <param name="validate">The product's file rules.</param>
    /// <returns>
    /// The rules' report, or one with the warning <c>S102-PROJ-REOPEN</c> (or
    /// the product's equivalent) when the file can't be opened any more, so
    /// that a report without findings always means the rules ran.
    /// </returns>
    public static ValidationReport Run(Func<Stream> open, string product, Func<IHdf5File, ValidationReport> validate)
    {
        Stream? stream = null;
        IHdf5File file;
        try
        {
            stream = open();
            file = PureHdfFile.Open(stream);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // It opened when the processor was built, so it was moved, changed or its source closed.
            stream?.Dispose();
            return new ValidationReport(
                [
                    new ValidationFinding
                    {
                        RuleId = $"{product.Replace("-", string.Empty, StringComparison.Ordinal)}-PROJ-REOPEN",
                        Severity = ValidationSeverity.Warning,
                        Message = $"The {product} file couldn't be opened again, so the checks of its HDF5 encoding didn't run: {ex.Message}",
                    },
                ],
                RulesEvaluated: 1,
                RulesWithFindings: 1);
        }

        using (stream)
        using (file)
        {
            return validate(file);
        }
    }
}
