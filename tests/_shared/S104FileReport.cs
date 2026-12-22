using EncDotNet.S100.Datasets.S104;
using EncDotNet.S100.Datasets.S104.Validation;
using EncDotNet.S100.Datasets.S104.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.TestSupport;

/// <summary>Writes a dataset as a file and runs every rule a processor would.</summary>
internal static class S104FileReport
{
    public static ValidationReport Of(S104Dataset dataset)
    {
        using var stream = new MemoryStream();
        PureHdfWriter.Write(S104GriddedWriter.Encode(dataset), stream);
        stream.Position = 0;
        using var file = PureHdfFile.Open(stream);
        var context = new ValidationContext();
        return ValidationReport.Combine(S104DatasetRules.ValidateFile(file, context), S104DatasetRules.Default.Run(dataset, context));
    }
}
