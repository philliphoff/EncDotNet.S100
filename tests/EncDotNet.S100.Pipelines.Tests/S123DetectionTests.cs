using EncDotNet.S100.Datasets.Pipelines;

namespace EncDotNet.S100.Pipelines.Tests;

/// <summary>
/// S-123 GML detection (#2089). S-123 is recognised by its declared
/// <c>productIdentifier</c> first (S-100 Part 10b; S-123 PS §12 metadata),
/// because the official S-122 sample is encoded in the old
/// <c>http://www.iho.int/S123/gml/1.0</c> namespace while declaring S-122.
/// </summary>
public class S123DetectionTests
{
    private const string Ed2Namespace = "http://www.iho.int/S123/2.0";
    private const string OldNamespace = "http://www.iho.int/S123/gml/1.0";

    [Theory]
    [InlineData(Ed2Namespace, "S-123", "S-123")]
    [InlineData(Ed2Namespace, null, "S-123")]
    [InlineData(OldNamespace, null, "S-123")]
    [InlineData(OldNamespace, "INT.IHO.S-123.2.0", "S-123")]
    [InlineData(OldNamespace, "INT.IHO.S-122.1.0.0", "S-122")]
    public void DetectProductSpec_PrefersDeclaredProductIdentifier(string ns, string? productId, string expected)
    {
        var path = Path.Combine(Path.GetTempPath(), $"s123-detect-{Guid.NewGuid():N}.gml");
        File.WriteAllText(path, Document(ns, productId));
        try
        {
            Assert.Equal(expected, DatasetPipelineFactory.DetectProductSpec(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("S-123", "S-123", true)]
    [InlineData("INT.IHO.S-123.2.0", "S-123", true)]
    [InlineData("S123", "S-123", true)]
    [InlineData("INT.IHO.S-122.1.0.0", "S-123", false)]
    [InlineData("S-1230", "S-123", false)]
    [InlineData("XS-123", "S-123", false)]
    public void DeclaresProductIdentifier_MatchesWholeProductNumber(string declared, string productId, bool expected)
    {
        var root = Root(Document(Ed2Namespace, declared));

        Assert.Equal(declared, root.DeclaredProductIdentifier);
        Assert.Equal(expected, root.DeclaresProductIdentifier(productId));
    }

    [Fact]
    public void DeclaredProductIdentifier_NoElement_IsNull()
    {
        var root = Root(Document(Ed2Namespace, null));

        Assert.Null(root.DeclaredProductIdentifier);
        Assert.False(root.DeclaresProductIdentifier("S-123"));
    }

    [Fact]
    public void DeclaredProductIdentifier_DefaultRoot_IsNull()
    {
        Assert.Null(default(GmlRootInfo).DeclaredProductIdentifier);
    }

    private static GmlRootInfo Root(string xml) => new()
    {
        NamespaceUri = Ed2Namespace,
        LocalName = "Dataset",
        AttributeValues = [],
        Xml = xml,
    };

    private static string Document(string ns, string? productId)
    {
        var identification = productId is null
            ? string.Empty
            : $"""
                <S100:DatasetIdentificationInformation>
                  <S100:productIdentifier>{productId}</S100:productIdentifier>
                </S100:DatasetIdentificationInformation>
              """;
        return $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <S123:Dataset xmlns:S123="{ns}" xmlns:S100="http://www.iho.int/s100gml/5.0"
                          xmlns:gml="http://www.opengis.net/gml/3.2" gml:id="DS1">
            {identification}
              <S123:members/>
            </S123:Dataset>
            """;
    }
}
