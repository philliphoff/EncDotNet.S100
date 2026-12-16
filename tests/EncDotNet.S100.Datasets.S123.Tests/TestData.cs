namespace EncDotNet.S100.Datasets.S123.Tests;

/// <summary>Paths to the synthetic S-123 fixtures under <c>tests/datasets/S123</c>.</summary>
internal static class TestData
{
    public static string Path(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "TestData", name);

    public static S123Dataset Open(string name) => S123Dataset.Open(Path(name));

    public static S123RadioServicesDataset Typed(string name) =>
        S123RadioServicesDataset.From(Open(name), out _);
}
