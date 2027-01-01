using EncDotNet.S100.Core;
using EncDotNet.S100.ExchangeSets.Protection;
using EncDotNet.S100.Hdf5;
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

        Assert.Equal("This S-104 file is missing or has an invalid 'values' at '/WaterLevel/WaterLevel.01'.", vm.PrimaryMessage);
        Assert.Same(FileErrors.SchemaInvalid, vm.ErrorCode);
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

        Assert.Equal("S-104 dataset uses data coding format 8 (time series at fixed stations), which is not yet supported.", vm.PrimaryMessage);
        Assert.Same(FileErrors.FeatureNotSupported, vm.ErrorCode);
    }

    [Fact]
    public void An_unexpected_error_says_so_with_the_technical_reason()
    {
        var ex = new InvalidOperationException("Some other failure.");

        var vm = LoadFailureViewModel.FromException("My Dataset", "/tmp/test.dat", ex);

        Assert.Equal("Something unexpected went wrong. Technical reason: Some other failure.", vm.PrimaryMessage);
        Assert.Same(FileErrors.Unexpected, vm.ErrorCode);
        Assert.Contains("SND9001: Some other failure.", vm.Details, StringComparison.Ordinal);
    }

    [Fact]
    public void A_damaged_file_keeps_the_readers_reason_in_the_details()
    {
        var failure = LoadFailureViewModel.FromException(
            "US5GARBG.000", "/charts/US5GARBG.000", new InvalidDataException("Invalid numeric character '\u000B' at position 0."));

        Assert.Equal("The file is damaged or isn't in the format its name suggests.", failure.PrimaryMessage);
        Assert.Same(FileErrors.Damaged, failure.ErrorCode);
        Assert.Contains("(Invalid numeric character 'U+000B' at position 0.)", failure.Details, StringComparison.Ordinal);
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
