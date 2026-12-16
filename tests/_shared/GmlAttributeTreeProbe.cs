using System.Xml.Linq;
using EncDotNet.S100.Features;

namespace EncDotNet.S100.TestSupport;

/// <summary>
/// Adds a probe of repeated, nested and unknown attributes and an extra
/// association to one object of a GML fixture, so each product's reader test
/// can check that the shared GML parsing routine keeps them all (S-100 Part 3
/// §3-5.3, Part 10b §10b-11.4.1).
/// </summary>
internal static class GmlAttributeTreeProbe
{
    private static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";

    /// <summary>The role of the probe association.</summary>
    public const string Role = "probeAssociation";

    /// <summary>
    /// The fixture at <paramref name="path"/> with the probe added to each
    /// object whose id is in <paramref name="ids"/> (as <c>gml:id</c> or
    /// <c>id</c>), pointing its probe association at <paramref name="target"/>.
    /// </summary>
    public static MemoryStream Augment(string path, string target, params string[] ids)
    {
        var document = XDocument.Load(path, LoadOptions.PreserveWhitespace);
        foreach (var id in ids)
        {
            var element = document.Descendants()
                .First(e => e.Attributes().Any(a => a.Name.LocalName == "id" && a.Value == id));
            var ns = element.Name.Namespace;
            element.Add(
                new XElement(ns + "probeRepeat", "a"),
                new XElement(ns + "probeRepeat", "b"),
                new XElement(ns + "probeComplex",
                    new XElement(ns + "probeLeaf", "x"),
                    new XElement(ns + "probeInner", new XElement(ns + "probeLeaf", "y")),
                    new XElement(ns + "probeInner", new XElement(ns + "probeLeaf", "z"))),
                new XElement(ns + Role, new XAttribute(XLink + "href", "#" + target)));
        }

        var stream = new MemoryStream();
        document.Save(stream);
        stream.Position = 0;
        return stream;
    }

    /// <summary>Asserts that the probe was read in full.</summary>
    public static void AssertRead(S100AttributeSet attributes, IReadOnlyList<GmlReference> references, string target)
    {
        // Multiplicity: both values, in order.
        Assert.Equal(["a", "b"], attributes.GetValues("probeRepeat"));

        // Nesting and unknown attributes: the whole tree, repeats included.
        var complex = Assert.Single(attributes.GetComplex("probeComplex"));
        Assert.Equal("x", complex.SubAttributes.GetValueOrDefault("probeLeaf"));
        Assert.Equal(["y", "z"], complex.SubAttributes.GetComplex("probeInner").Select(i => i.SubAttributes.GetValueOrDefault("probeLeaf")));

        // Associations: the role name and target.
        var reference = Assert.Single(references, r => r.Role == Role);
        Assert.Equal(target, reference.TargetId);
    }
}
