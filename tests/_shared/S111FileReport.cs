using EncDotNet.S100.Datasets.S111;
using EncDotNet.S100.Datasets.S111.Validation;
using EncDotNet.S100.Datasets.S111.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.TestSupport;

/// <summary>Writes a dataset as a file and runs every rule a processor would.</summary>
internal static class S111FileReport
{
    public static ValidationReport Of(S111Dataset dataset)
    {
        using var stream = new MemoryStream();
        PureHdfWriter.Write(S111GriddedWriter.Encode(dataset), stream);
        stream.Position = 0;
        using var file = PureHdfFile.Open(stream);
        var context = new ValidationContext();
        return ValidationReport.Combine(S111SurfaceCurrentRules.ValidateFile(file, context), S111SurfaceCurrentRules.Default.Run(dataset, context));
    }
}
