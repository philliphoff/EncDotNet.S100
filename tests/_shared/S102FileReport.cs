using EncDotNet.S100.Crs.ProjNet;
using EncDotNet.S100.Datasets.S102;
using EncDotNet.S100.Datasets.S102.Validation;
using EncDotNet.S100.Datasets.S102.Writing;
using EncDotNet.S100.Hdf5.PureHdf;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.TestSupport;

/// <summary>Writes a dataset as a file and runs every rule a processor would.</summary>
internal static class S102FileReport
{
    public static ValidationReport Of(S102Dataset dataset)
    {
        using var stream = new MemoryStream();
        PureHdfWriter.Write(S102DatasetWriter.Encode(dataset), stream);
        stream.Position = 0;
        using var file = PureHdfFile.Open(stream);
        var context = new ValidationContext { CrsTransformFactory = new ProjNetCrsTransformFactory() };
        return S102DatasetRules.ValidateFile(file, context);
    }
}
