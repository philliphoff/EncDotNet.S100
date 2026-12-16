namespace EncDotNet.S100.Pipelines.Vector.Portrayal;

/// <summary>
/// The kinds of item a Feature Catalogue defines, as the Part 13 type
/// information functions list their codes (S-100 Part 13 §13-8.2.2;
/// Part 5 §5-4.2).
/// </summary>
public enum CatalogueItemKind
{
    /// <summary>Feature types (<c>S100_FC_FeatureType</c>; <c>HostGetFeatureTypeCodes</c>).</summary>
    FeatureType,

    /// <summary>Information types (<c>S100_FC_InformationType</c>; <c>HostGetInformationTypeCodes</c>).</summary>
    InformationType,

    /// <summary>Simple attributes (<c>S100_FC_SimpleAttribute</c>; <c>HostGetSimpleAttributeTypeCodes</c>).</summary>
    SimpleAttribute,

    /// <summary>Complex attributes (<c>S100_FC_ComplexAttribute</c>; <c>HostGetComplexAttributeTypeCodes</c>).</summary>
    ComplexAttribute,

    /// <summary>Roles (<c>S100_FC_Role</c>; <c>HostGetRoleTypeCodes</c>).</summary>
    Role,

    /// <summary>Information associations (<c>S100_FC_InformationAssociation</c>; <c>HostGetInformationAssociationTypeCodes</c>).</summary>
    InformationAssociation,

    /// <summary>Feature associations (<c>S100_FC_FeatureAssociation</c>; <c>HostGetFeatureAssociationTypeCodes</c>).</summary>
    FeatureAssociation,
}
