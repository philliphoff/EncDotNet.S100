using System.ComponentModel.DataAnnotations;
using EncDotNet.S100.Addins.Sdk;

/// <summary>The depth alarm's options. The SDK's generator writes their schema and binder.</summary>
[AddinOptions]
internal sealed partial record DepthAlarmOptions
{
    /// <summary>The draught, in metres; 0 to use the vessel's draught from the host.</summary>
    [AddinOption("Draught (m)", Description = "0 uses own ship's draught from the host.")]
    [Range(0.0, 30.0)]
    public double DraughtMetres { get; init; }

    /// <summary>The least water wanted under the keel, in metres.</summary>
    [AddinOption("Clearance under the keel (m)")]
    [Range(0.0, 50.0)]
    public double ClearanceMetres { get; init; } = 2;

    /// <summary>How far ahead to look, in minutes at the present speed; 0 to check only under the ship.</summary>
    [AddinOption("Look ahead (min)")]
    [Range(0, 60)]
    public int LookAheadMinutes { get; init; } = 6;
}
