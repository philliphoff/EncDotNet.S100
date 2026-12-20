using System.Collections.Generic;

namespace EncDotNet.S100.Addins.Sdk.Generators;

/// <summary>An options record, as the emitter needs it.</summary>
internal sealed class OptionsTypeModel
{
    public string? Namespace { get; set; }

    public string Name { get; set; } = "";

    public string FullyQualifiedName { get; set; } = "";

    public bool IsSealed { get; set; }

    public List<OptionModel> Options { get; } = new List<OptionModel>();

    /// <summary>Every public instance member the record prints, in declaration order.</summary>
    public List<PrintedMember> PrintedMembers { get; } = new List<PrintedMember>();
}

/// <summary>One option property.</summary>
internal sealed class OptionModel
{
    public string PropertyName { get; set; } = "";

    public string OptionName { get; set; } = "";

    public string Label { get; set; } = "";

    public string? Description { get; set; }

    public string? EnvironmentVariable { get; set; }

    public bool Secret { get; set; }

    public bool Required { get; set; }

    public OptionValueKind ValueKind { get; set; }

    /// <summary>The fully qualified type of a value, without a nullable annotation.</summary>
    public string ValueType { get; set; } = "";

    public bool IsValueType { get; set; }

    /// <summary>Whether the property's own type can be null (a reference type, or a nullable value type).</summary>
    public bool PropertyCanBeNull { get; set; }

    public RangeModel? Range { get; set; }
}

/// <summary>The C# type an option is read into.</summary>
internal enum OptionValueKind
{
    String,
    Boolean,
    Int32,
    Int64,
    Double,
    TimeSpan,
    Uri,
    Enum,
}

/// <summary>A <c>[Range]</c> turned into C# expressions.</summary>
internal sealed class RangeModel
{
    public string Minimum { get; set; } = "";

    public string Maximum { get; set; } = "";

    public string MinimumText { get; set; } = "";

    public string MaximumText { get; set; } = "";

    public bool MinimumIsExclusive { get; set; }

    public bool MaximumIsExclusive { get; set; }
}

/// <summary>A member that the record's <c>ToString</c> prints.</summary>
internal sealed class PrintedMember
{
    public string Name { get; set; } = "";

    public bool Secret { get; set; }
}
