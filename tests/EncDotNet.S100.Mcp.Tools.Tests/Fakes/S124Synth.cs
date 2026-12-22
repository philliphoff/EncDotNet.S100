using EncDotNet.S100.Datasets.S124;
using EncDotNet.S100.Features;

namespace EncDotNet.S100.Mcp.Tools.Tests.Fakes;

internal static class S124Synth
{
    public static S124Dataset Dataset(params S124Feature[] features) => new()
    {
        Features = features.ToArray(),
        InformationTypes = [],
    };

    public static S124Dataset Dataset(IEnumerable<S124Feature> features, IEnumerable<S124InformationType> infos) => new()
    {
        Features = features.ToArray(),
        InformationTypes = infos.ToArray(),
    };

    public static S124Feature Feature(
        string id,
        string featureType = "NavwarnPart",
        IDictionary<string, string>? attributes = null,
        IEnumerable<S100Attribute>? complex = null,
        IEnumerable<GmlReference>? references = null)
    {
        return new S124Feature
        {
            Id = id,
            FeatureType = featureType,
            GeometryType = S100GeometryType.Point,
            Attributes = new S100AttributeSet(S100AttributeSet.FromValues((attributes ?? new Dictionary<string, string>()).ToDictionary()).Concat((complex ?? []).ToArray())),
            References = (references ?? []).ToArray(),
        };
    }

    public static S124InformationType Info(string id, string typeCode = "NavwarnPreamble") => new()
    {
        Id = id,
        TypeCode = typeCode,
        Attributes = S100AttributeSet.Empty,
    };

    public static GmlReference Ref(string role, string href) => new()
    {
        Role = role,
        Href = href,
    };

    public static S100Attribute Complex(string code, IDictionary<string, string> sub) =>
        S100Attribute.CreateComplex(code, S100AttributeSet.FromValues(sub));
}
