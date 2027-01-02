using System.Xml.Linq;
using EncDotNet.S100.DataModel;
using EncDotNet.S100.Validation;

namespace EncDotNet.S100.Features;

/// <summary>
/// What a GML reader found out about how a dataset is encoded (S-100 Part
/// 10b), taken from the XML before it is reduced to features: the encoding
/// form, the breaches of Part 10b, and the associations. The S-158:100
/// Part 10b rules (<see cref="Validation.S158Part100GmlRules"/>) report from
/// it, so the dataset doesn't have to keep its XML.
/// </summary>
/// <remarks>
/// Readers call <see cref="Inspect"/> once, after deciding the axis order and
/// before <see cref="GmlGeometryStore.ResolveGeometryReferences"/> copies
/// referenced geometry into the document. A dataset built in memory has no
/// inspection, and the rules have nothing to say about it.
/// </remarks>
public sealed class GmlEncodingInspection
{
    internal GmlEncodingInspection(
        GmlEncodingForm form,
        bool isUpdate,
        IReadOnlyList<GmlEncodingIssue> issues,
        IReadOnlyList<GmlAssociationUse> associations)
    {
        Form = form;
        IsUpdate = isUpdate;
        Issues = issues;
        Associations = associations;
    }

    /// <summary>The encoding rules the dataset was written to.</summary>
    public GmlEncodingForm Form { get; }

    /// <summary>
    /// Whether the identification header says the dataset is an update
    /// (<c>datasetPurpose</c> <c>update</c> or <c>applicationProfile</c>
    /// <c>2</c>, S-100 Part 10b Table 10b-4). An update holds only the changed
    /// objects (§10b-11.5), so its references may point into the base dataset.
    /// </summary>
    public bool IsUpdate { get; }

    /// <summary>The breaches found, in document order for each check.</summary>
    internal IReadOnlyList<GmlEncodingIssue> Issues { get; }

    /// <summary>The titled associations whose binding a feature catalogue can confirm.</summary>
    internal IReadOnlyList<GmlAssociationUse> Associations { get; }

    /// <summary>Inspects a dataset's encoding.</summary>
    /// <param name="root">The dataset root element, before geometry references are resolved.</param>
    /// <param name="axisOrder">
    /// The order the reader reads positions in. A dataset with swapped axes is
    /// reported once by <see cref="Validation.AxisOrderFindings"/>, so its
    /// positions are checked in the order they're read.
    /// </param>
    /// <param name="usesS100Profile">
    /// <see langword="false"/> for an application schema that isn't built on
    /// the S-100 GML profile (<see cref="GmlEncodingForm.NonS100"/>).
    /// </param>
    /// <returns>The inspection.</returns>
    public static GmlEncodingInspection Inspect(XElement root, GmlAxisOrder axisOrder, bool usesS100Profile = true)
    {
        ArgumentNullException.ThrowIfNull(root);
        return new GmlEncodingInspector(root, axisOrder, usesS100Profile).Run();
    }
}

/// <summary>One breach of S-100 Part 10b, keyed by the S-158:100 check that asks for it.</summary>
internal sealed record GmlEncodingIssue(
    string CheckId,
    ValidationMessage Message,
    string? ObjectId = null,
    string? ObjectType = null,
    GeoPosition? Point = null);

/// <summary>
/// One association link that names its association in <c>xlink:title</c>
/// (S-100 Part 10b Table 10b-3).
/// </summary>
/// <param name="OwnerId">The <c>gml:id</c> of the object that carries the link.</param>
/// <param name="OwnerType">The type code of that object.</param>
/// <param name="Role">The role: the link element's name.</param>
/// <param name="Association">The <c>xlink:title</c>.</param>
/// <param name="TargetType">The type code of the object the link points at, or <see langword="null"/> when it isn't in the dataset.</param>
internal sealed record GmlAssociationUse(
    string? OwnerId,
    string OwnerType,
    string Role,
    string Association,
    string? TargetType);
