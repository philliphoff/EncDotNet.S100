using System.Text.Json;
using EncDotNet.S100.Quantities;
using EncDotNet.S100.Tracking.Fleet;

namespace EncDotNet.S100.Tracking.Tests.Fleet;

public sealed class FleetSerializationTests
{
    private static readonly ImoNumber ImoAlpha = new(9074729);
    private static readonly ImoNumber ImoBravo = new(9321483);

    [Fact]
    public void Json_round_trips_multiple_fleets_and_all_vessel_fields()
    {
        var fleets = new[]
        {
            new FleetDefinition
            {
                Id = "north-sea",
                Name = "North Sea Tugs",
                ShortLabel = "NST",
                ColourKey = "amber",
                IsReadOnly = true,
                Vessels =
                [
                    new VesselProfile
                    {
                        Key = VesselKey.ForImo(ImoAlpha),
                        Imo = ImoAlpha,
                        BoundMmsi = 244000111,
                        Name = "MV Alpha",
                        CallSign = "PBAA",
                        Length = Length.FromMetres(42.5),
                        Beam = Length.FromMetres(12.0),
                        Draft = Depth.FromMetres(5.4),
                        Squat = Depth.FromMetres(0.6),
                        RequiredUkc = Depth.FromMetres(1.2),
                        AirDraft = Length.FromMetres(18.5),
                        RequiredAirGap = Length.FromMetres(2.0),
                        MaxWindSpeed = Speed.FromMetresPerSecond(20.5),
                        MaxWaveHeight = Length.FromMetres(4.5),
                        Notes = "Escort tug, port side",
                        Metadata = new Dictionary<string, string>
                        {
                            ["owner"] = "North Sea Towage",
                            ["class"] = "LR",
                        },
                    },
                    new VesselProfile
                    {
                        Key = VesselKey.ForImo(ImoBravo),
                        Imo = ImoBravo,
                        Name = "MV Bravo (Unbound)",
                    },
                ],
            },
            new FleetDefinition
            {
                Id = "local-class-b",
                Name = "Workboats",
                Vessels =
                [
                    new VesselProfile
                    {
                        Key = VesselKey.ForMmsi(366999111),
                        BoundMmsi = 366999111,
                        Name = "Pilot Launch 1",
                    },
                ],
            },
        };

        var json = FleetManifestJson.Serialize(fleets);
        Assert.Contains("\"schemaVersion\": 1", json, StringComparison.Ordinal);

        var restored = FleetManifestJson.Deserialize(json);
        Assert.Equal(2, restored.Count);

        var f0 = restored[0];
        Assert.Equal("north-sea", f0.Id);
        Assert.Equal("North Sea Tugs", f0.Name);
        Assert.Equal("NST", f0.ShortLabel);
        Assert.Equal("amber", f0.ColourKey);
        Assert.True(f0.IsReadOnly);
        Assert.Equal(2, f0.Vessels.Count);

        var v0 = f0.Vessels[0];
        Assert.Equal(VesselKey.ForImo(ImoAlpha), v0.Key);
        Assert.Equal(ImoAlpha, v0.Imo);
        Assert.Equal(244000111u, v0.BoundMmsi);
        Assert.Equal("MV Alpha", v0.Name);
        Assert.Equal("PBAA", v0.CallSign);
        Assert.Equal(Length.FromMetres(42.5), v0.Length);
        Assert.Equal(Length.FromMetres(12.0), v0.Beam);
        Assert.Equal(Depth.FromMetres(5.4), v0.Draft);
        Assert.Equal(Depth.FromMetres(0.6), v0.Squat);
        Assert.Equal(Depth.FromMetres(1.2), v0.RequiredUkc);
        Assert.Equal(Length.FromMetres(18.5), v0.AirDraft);
        Assert.Equal(Length.FromMetres(2.0), v0.RequiredAirGap);
        Assert.Equal(Speed.FromMetresPerSecond(20.5), v0.MaxWindSpeed);
        Assert.Equal(Length.FromMetres(4.5), v0.MaxWaveHeight);
        Assert.Equal("Escort tug, port side", v0.Notes);
        Assert.Equal("North Sea Towage", v0.Metadata["owner"]);
        Assert.Equal("LR", v0.Metadata["class"]);

        var v1 = f0.Vessels[1];
        Assert.Equal(VesselKey.ForImo(ImoBravo), v1.Key);
        Assert.Equal(ImoBravo, v1.Imo);
        Assert.Null(v1.BoundMmsi);
        Assert.Empty(v1.Metadata);

        var v2 = Assert.Single(restored[1].Vessels);
        Assert.Equal(VesselKey.ForMmsi(366999111), v2.Key);
        Assert.Null(v2.Imo);
        Assert.Equal(366999111u, v2.BoundMmsi);
    }

    [Fact]
    public void Json_deserialize_rejects_malformed_and_invalid_manifests()
    {
        Assert.Throws<JsonException>(() => FleetManifestJson.Deserialize("{not valid json"));
        Assert.Throws<NotSupportedException>(() => FleetManifestJson.Deserialize("""{"schemaVersion": 99, "fleets": []}"""));
        Assert.Throws<FormatException>(() => FleetManifestJson.Deserialize("""{"schemaVersion": 0, "fleets": []}"""));
        Assert.Throws<FormatException>(() => FleetManifestJson.Deserialize("""
            {
              "schemaVersion": 1,
              "fleets": [{ "id": "f1", "name": "Bad IMO", "vessels": [{ "imo": 9074728 }] }]
            }
            """));
        Assert.Throws<FormatException>(() => FleetManifestJson.Deserialize("""
            {
              "schemaVersion": 1,
              "fleets": [{ "id": "f1", "name": "Bad Draft", "vessels": [{ "imo": 9074729, "draftM": -1.5 }] }]
            }
            """));
        Assert.Throws<FormatException>(() => FleetManifestJson.Deserialize("""
            {
              "schemaVersion": 1,
              "fleets": [{ "id": "f1", "name": "Mismatched", "vessels": [{ "key": "imo:9074729", "imo": 9321483 }] }]
            }
            """));
    }

    [Fact]
    public void Csv_round_trips_all_columns_and_rfc4180_quoting()
    {
        var original = new FleetDefinition
        {
            Id = "harbour",
            Name = "Harbour Fleet",
            Vessels =
            [
                new VesselProfile
                {
                    Key = VesselKey.ForImo(ImoAlpha),
                    Imo = ImoAlpha,
                    BoundMmsi = 366111222,
                    Name = "MV \"Northern, Star\"",
                    CallSign = "WDF1234",
                    Length = Length.FromMetres(180.5),
                    Beam = Length.FromMetres(28.2),
                    Draft = Depth.FromMetres(9.5),
                    Squat = Depth.FromMetres(0.8),
                    RequiredUkc = Depth.FromMetres(1.5),
                    AirDraft = Length.FromMetres(44.0),
                    RequiredAirGap = Length.FromMetres(3.0),
                    MaxWindSpeed = Speed.FromKnots(35.0),
                    MaxWaveHeight = Length.FromMetres(5.5),
                    Notes = "Line 1, \"quoted\"\nLine 2",
                },
                new VesselProfile
                {
                    Key = VesselKey.ForImo(ImoBravo),
                    Imo = ImoBravo,
                    Name = "IMO Only Vessel",
                },
                new VesselProfile
                {
                    Key = VesselKey.ForMmsi(366999111),
                    BoundMmsi = 366999111,
                    Name = "MMSI Only Vessel",
                },
            ],
        };

        var csv = FleetCsv.Serialize(original);
        Assert.Contains("\"MV \"\"Northern, Star\"\"\"", csv, StringComparison.Ordinal);

        var restored = FleetCsv.Deserialize(csv, "harbour", "Harbour Fleet");
        Assert.Equal("harbour", restored.Id);
        Assert.Equal("Harbour Fleet", restored.Name);
        Assert.Equal(3, restored.Vessels.Count);

        var v0 = restored.Vessels[0];
        Assert.Equal(VesselKey.ForImo(ImoAlpha), v0.Key);
        Assert.Equal(ImoAlpha, v0.Imo);
        Assert.Equal(366111222u, v0.BoundMmsi);
        Assert.Equal("MV \"Northern, Star\"", v0.Name);
        Assert.Equal("WDF1234", v0.CallSign);
        Assert.Equal(180.5, v0.Length?.TotalMetres ?? double.NaN, precision: 6);
        Assert.Equal(28.2, v0.Beam?.TotalMetres ?? double.NaN, precision: 6);
        Assert.Equal(9.5, v0.Draft?.TotalMetres ?? double.NaN, precision: 6);
        Assert.Equal(0.8, v0.Squat?.TotalMetres ?? double.NaN, precision: 6);
        Assert.Equal(1.5, v0.RequiredUkc?.TotalMetres ?? double.NaN, precision: 6);
        Assert.Equal(44.0, v0.AirDraft?.TotalMetres ?? double.NaN, precision: 6);
        Assert.Equal(3.0, v0.RequiredAirGap?.TotalMetres ?? double.NaN, precision: 6);
        Assert.Equal(35.0, v0.MaxWindSpeed?.TotalKnots ?? double.NaN, precision: 6);
        Assert.Equal(5.5, v0.MaxWaveHeight?.TotalMetres ?? double.NaN, precision: 6);
        Assert.Equal("Line 1, \"quoted\"\nLine 2", v0.Notes);

        var v1 = restored.Vessels[1];
        Assert.Equal(VesselKey.ForImo(ImoBravo), v1.Key);
        Assert.Null(v1.BoundMmsi);
        Assert.Null(v1.Draft);

        var v2 = restored.Vessels[2];
        Assert.Equal(VesselKey.ForMmsi(366999111), v2.Key);
        Assert.Null(v2.Imo);
        Assert.Equal(366999111u, v2.BoundMmsi);
    }

    [Fact]
    public void Csv_deserialize_handles_minimal_reordered_headers_and_bom()
    {
        var csv = "\uFEFFNAME,IMO,draftM\r\n"
            + "MV Minimal,IMO 9074729,8.25\r\n"
            + "\r\n"
            + "MV No Draft,9321483,\r\n";

        var fleet = FleetCsv.Deserialize(csv, "minimal", "Minimal Fleet");
        Assert.Equal(2, fleet.Vessels.Count);

        Assert.Equal(ImoAlpha, fleet.Vessels[0].Imo);
        Assert.Equal("MV Minimal", fleet.Vessels[0].Name);
        Assert.Equal(Depth.FromMetres(8.25), fleet.Vessels[0].Draft);
        Assert.Null(fleet.Vessels[0].BoundMmsi);
        Assert.Null(fleet.Vessels[0].Notes);

        Assert.Equal(ImoBravo, fleet.Vessels[1].Imo);
        Assert.Null(fleet.Vessels[1].Draft);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   \n  ")]
    [InlineData("name,draftM\nMV NoId,5.0\n")]
    [InlineData("imo,imo\n9074729,9074729\n")]
    [InlineData("imo,mmsi,name\n,,Missing Identity\n")]
    [InlineData("imo,name\n9074728,Bad Check Digit\n")]
    [InlineData("mmsi,name\n0,Zero MMSI\n")]
    [InlineData("imo,draftM\n9074729,-2.0\n")]
    [InlineData("imo,draftM\n9074729,not-a-number\n")]
    [InlineData("imo,notes\n9074729,\"unterminated quote\n")]
    public void Csv_deserialize_rejects_invalid_inputs(string invalidCsv)
    {
        Assert.Throws<FormatException>(() => FleetCsv.Deserialize(invalidCsv, "f1", "Invalid"));
    }
}
