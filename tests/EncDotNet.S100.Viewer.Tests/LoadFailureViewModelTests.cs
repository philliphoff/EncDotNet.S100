using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Hdf5;
using EncDotNet.S100.Viewer.Resources;
using EncDotNet.S100.Viewer.Services;

namespace EncDotNet.S100.Viewer.Tests;

public class LoadFailureViewModelTests
{
    [Fact]
    public void An_error_with_a_code_shows_its_text_and_keeps_the_English_in_the_details()
    {
        var ex = new DatasetDecryptionException("cell.000", ProtectionFailure.WrongKey, null);

        var vm = LoadFailureViewModel.FromException("cell", "/tmp/cell.000", ex);

        Assert.Same(ProtectionErrors.WrongKey, vm.ErrorCode);
        Assert.Equal(ErrorText.Of(ProtectionErrors.WrongKey), vm.PrimaryMessage);
        Assert.Contains("SND2108: The cell key from the dataset permit could not decrypt", vm.Details, StringComparison.Ordinal);
    }

    [Fact]
    public void FromException_Schema_UsesSchemaBodyFormat()
    {
        var ex = new S100DatasetSchemaException(
            product: "S-104",
            file: "test.h5",
            groupPath: "/WaterLevel/WaterLevel.01",
            attributeOrDataset: "values",
            specReference: "S-100 Part 10c §10.2.1.2",
            message: "missing");

        var vm = LoadFailureViewModel.FromException("My Dataset", "/tmp/test.h5", ex);

        var expected = string.Format(
            Strings.LoadFailureToast_SchemaBody,
            "S-104", "values", "/WaterLevel/WaterLevel.01");
        Assert.Equal(expected, vm.PrimaryMessage);
    }

    [Fact]
    public void FromException_NotSupported_UsesNotSupportedBodyFormat()
    {
        var ex = new S100DatasetNotSupportedException(
            product: "S-104",
            file: "test.h5",
            feature: "data coding format 8 (time series at fixed stations)",
            specReference: "S-100 Part 10c §10.2.1",
            message: "not supported");

        var vm = LoadFailureViewModel.FromException("My Dataset", "/tmp/test.h5", ex);

        var expected = string.Format(
            Strings.LoadFailureToast_NotSupportedBody,
            "S-104", "data coding format 8 (time series at fixed stations)");
        Assert.Equal(expected, vm.PrimaryMessage);
    }

    [Fact]
    public void FromException_Generic_UsesExceptionMessage()
    {
        var ex = new InvalidOperationException("Some other failure.");

        var vm = LoadFailureViewModel.FromException("My Dataset", "/tmp/test.dat", ex);

        Assert.Equal("Some other failure.", vm.PrimaryMessage);
    }

    [Fact]
    public void FromException_DetailsContainsOriginalToString()
    {
        // Wrap a schema exception so we verify Details carries the
        // *outer* exception's full text (whole chain), not just the
        // unwrapped innermost one.
        var schema = new S100DatasetSchemaException(
            product: "S-104", file: "test.h5", groupPath: "/g",
            attributeOrDataset: "a", specReference: null,
            message: "schema-msg");
        var original = new InvalidOperationException("OUTER", schema);

        var vm = LoadFailureViewModel.FromException("My Dataset", "/tmp/x.h5", original);

        Assert.Contains(original.ToString(), vm.Details);
        Assert.Contains("OUTER", vm.Details);
        Assert.Contains("schema-msg", vm.Details);
    }

    [Fact]
    public void FromException_DetailsHeaderIncludesNameAndPath()
    {
        var ex = new InvalidOperationException("boom");

        var vm = LoadFailureViewModel.FromException("My Dataset", "/tmp/x.h5", ex);

        Assert.Contains("My Dataset", vm.Details);
        Assert.Contains("/tmp/x.h5", vm.Details);
    }
}
