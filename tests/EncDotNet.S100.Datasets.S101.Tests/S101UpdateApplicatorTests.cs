using System.Collections.ObjectModel;

namespace EncDotNet.S100.Datasets.S101.Tests;

/// <summary>
/// Phase 2 tests for the S-101 sequential-update applicator
/// (<see cref="S101UpdateApplicator"/> and <see cref="S101Document.ApplyChanges"/>):
/// record-level insert / delete / modify keyed by RCID, inline attribute and
/// association merges (ATIN / SAUI / FAUI / IUIN), and best-effort sequencing.
/// </summary>
public class S101UpdateApplicatorTests
{
    [Fact]
    public void ApplyChanges_InsertsNewSpatialAndFeatureRecords()
    {
        var baseDoc = Doc(updateNumber: 0, profile: "1",
            points: new[] { Point(1) },
            features: new[] { Feature(10, instruction: S101UpdateInstruction.Insert) });

        var update = Doc(updateNumber: 1, profile: "2",
            points: new[] { Point(2, instruction: S101UpdateInstruction.Insert) },
            features: new[] { Feature(11, instruction: S101UpdateInstruction.Insert) });

        var result = baseDoc.ApplyChanges(update);

        Assert.Equal(2, result.Points.Count);
        Assert.True(result.Points.ContainsKey(2));
        Assert.Equal(2, result.Features.Count);
        Assert.Contains(result.Features, f => f.RecordId == 11);
        Assert.Equal(1, result.Identification.UpdateNumber);
    }

    [Fact]
    public void ApplyChanges_DeletesRecords()
    {
        var baseDoc = Doc(updateNumber: 0, profile: "1",
            points: new[] { Point(1), Point(2) },
            features: new[] { Feature(10), Feature(11) });

        var update = Doc(updateNumber: 1, profile: "2",
            points: new[] { Point(2, instruction: S101UpdateInstruction.Delete) },
            features: new[] { Feature(11, instruction: S101UpdateInstruction.Delete) });

        var result = baseDoc.ApplyChanges(update);

        Assert.Single(result.Points);
        Assert.False(result.Points.ContainsKey(2));
        Assert.Single(result.Features);
        Assert.Equal(10u, result.Features[0].RecordId);
    }

    /// <summary>
    /// The worked example of S-100 Part 10a §10a-5.1.2 (its tables, except that
    /// B3 is 22 as in the field): an update's PAIX refers to its own rows, and
    /// an insertion renumbers the repeats after it.
    /// </summary>
    [Fact]
    public void ApplyChanges_UpdatesNestedAttributes_AsTheStandardsExample()
    {
        const S101UpdateInstruction insert = S101UpdateInstruction.Insert, modify = S101UpdateInstruction.Modify, delete = S101UpdateInstruction.Delete;
        var existing = Feature(10, attributes:
        [
            new(21, 1, "Vachon"),
            new(22, 1, ""),
            new(25, 1, "42.0", 2),
            new(26, 1, "", 2),
            new(29, 1, "17", 4),
            new(29, 2, "43", 4),
            new(23, 1, "12"),
            new(24, 1, ""),
            new(27, 1, "123", 8),
            new(28, 1, "Canada", 8),
        ]);
        var update = Feature(10, instruction: modify, attributes:
        [
            new(22, 1, "", 0, modify),
            new(26, 1, "", 1, modify),
            new(29, 2, "32", 2, insert),
            new(29, 3, "7", 2, modify),
            new(35, 1, "", 2, insert),
            new(36, 1, "22", 5, insert),
            new(37, 1, "123", 5, insert),
            new(32, 1, "abc", 0, insert),
            new(23, 1, "", 0, delete),
            new(24, 1, "", 0, modify),
            new(28, 1, "Germany", 10, modify),
        ]);

        var result = Doc(0, "1", features: [existing]).ApplyChanges(Doc(1, "2", features: [update]));

        S101Attribute[] expected =
        [
            new(21, 1, "Vachon"),
            new(22, 1, ""),
            new(25, 1, "42.0", 2),
            new(26, 1, "", 2),
            new(29, 1, "17", 4),
            new(29, 2, "32", 4),
            new(29, 3, "7", 4),
            new(35, 1, "", 4),
            new(36, 1, "22", 8),
            new(37, 1, "123", 8),
            new(24, 1, ""),
            new(27, 1, "123", 11),
            new(28, 1, "Germany", 11),
            new(32, 1, "abc"),
        ];
        Assert.Equal(expected, Assert.Single(result.Features).Attributes);
    }

    /// <summary>Deleting a complex attribute takes its sub-attributes with it, and what follows keeps its parents.</summary>
    [Fact]
    public void ApplyChanges_DeletingAComplexAttribute_DeletesItsSubAttributes()
    {
        var existing = Feature(10, attributes:
        [
            new(1, 1, ""), new(2, 1, "North Bay", 1),
            new(1, 2, ""), new(2, 1, "北湾", 3),
        ]);
        var update = Feature(10, instruction: S101UpdateInstruction.Modify, attributes: [new(1, 1, "", 0, S101UpdateInstruction.Delete)]);

        var result = Doc(0, "1", features: [existing]).ApplyChanges(Doc(1, "2", features: [update]));

        S101Attribute[] expected = [new(1, 1, ""), new(2, 1, "北湾", 1)];
        Assert.Equal(expected, Assert.Single(result.Features).Attributes);
    }

    [Fact]
    public void ApplyChanges_ModifyFeature_MergesAttributesByInstruction()
    {
        var existing = Feature(10, attributes: new[]
        {
            new S101Attribute(1, 1, "keep"),
            new S101Attribute(2, 1, "old"),
            new S101Attribute(3, 1, "remove"),
        });

        var update = Feature(10, instruction: S101UpdateInstruction.Modify, attributes: new[]
        {
            new S101Attribute(2, 1, "new", 0, S101UpdateInstruction.Modify),
            new S101Attribute(3, 1, "remove", 0, S101UpdateInstruction.Delete),
            new S101Attribute(4, 1, "added", 0, S101UpdateInstruction.Insert),
        });

        var baseDoc = Doc(0, "1", features: new[] { existing });
        var result = baseDoc.ApplyChanges(Doc(1, "2", features: new[] { update }));

        var merged = Assert.Single(result.Features);
        var values = merged.Attributes.ToDictionary(a => a.NumericCode, a => a.Value);
        Assert.Equal("keep", values[1]);
        Assert.Equal("new", values[2]);
        Assert.False(values.ContainsKey(3));
        Assert.Equal("added", values[4]);
        Assert.Equal(S101UpdateInstruction.None, merged.UpdateInstruction);
    }

    [Fact]
    public void ApplyChanges_ModifyFeature_MergesSpatialAssociations()
    {
        var existing = Feature(10, spatials: new[]
        {
            new S101SpatialAssociation(120, 100, 1),
            new S101SpatialAssociation(120, 101, 1),
        });

        var update = Feature(10, instruction: S101UpdateInstruction.Modify, spatials: new[]
        {
            new S101SpatialAssociation(120, 101, 1, S101UpdateInstruction.Delete),
            new S101SpatialAssociation(120, 102, 2, S101UpdateInstruction.Insert),
        });

        var result = Doc(0, "1", features: new[] { existing })
            .ApplyChanges(Doc(1, "2", features: new[] { update }));

        var merged = Assert.Single(result.Features);
        Assert.Equal(2, merged.SpatialAssociations.Count);
        Assert.Contains(merged.SpatialAssociations, s => s.RecordId == 100);
        Assert.Contains(merged.SpatialAssociations, s => s.RecordId == 102);
        Assert.DoesNotContain(merged.SpatialAssociations, s => s.RecordId == 101);
    }

    [Fact]
    public void Apply_SequentialUpdates_FoldInOrder()
    {
        var baseDoc = Doc(0, "1", features: new[] { Feature(10) });
        var u1 = Doc(1, "2", features: new[] { Feature(11, instruction: S101UpdateInstruction.Insert) });
        var u2 = Doc(2, "2", features: new[] { Feature(10, instruction: S101UpdateInstruction.Delete) });

        var result = S101UpdateApplicator.Apply(baseDoc, new[] { u1, u2 }, out var report);

        Assert.Single(result.Features);
        Assert.Equal(11u, result.Features[0].RecordId);
        Assert.Equal(2, report.AppliedThroughUpdateNumber);
        Assert.Equal(0, report.BaseUpdateNumber);
        Assert.Equal(1, report.Inserted);
        Assert.Equal(1, report.Deleted);
        Assert.True(report.Success);
    }

    [Fact]
    public void Apply_NonContiguousUpdate_StopsBestEffortWithWarning()
    {
        var baseDoc = Doc(0, "1", features: new[] { Feature(10) });
        var u1 = Doc(1, "2", features: new[] { Feature(11, instruction: S101UpdateInstruction.Insert) });
        var u3 = Doc(3, "2", features: new[] { Feature(12, instruction: S101UpdateInstruction.Insert) });

        var result = S101UpdateApplicator.Apply(baseDoc, new[] { u1, u3 }, out var report);

        Assert.Equal(2, result.Features.Count); // base + u1 only
        Assert.Equal(1, report.AppliedThroughUpdateNumber);
        Assert.False(report.Success);
        Assert.Contains(report.Messages, m => m.Severity == S101UpdateSeverity.Warning && m.UpdateNumber == 3);
    }

    [Theory]
    [InlineData("4", "3.1", "older edition")]
    [InlineData("3", "4.1", "Load edition 4")]
    public void Apply_UpdateForAnotherEdition_IsRejected(string baseEdition, string updateEdition, string expected)
    {
        var baseDoc = Doc(0, "1", features: new[] { Feature(10) }, edition: baseEdition);
        var u1 = Doc(1, "2", features: new[] { Feature(11, instruction: S101UpdateInstruction.Insert) }, edition: updateEdition);

        var result = S101UpdateApplicator.Apply(baseDoc, new[] { u1 }, out var report);

        Assert.Same(baseDoc, result);
        Assert.Equal(0, report.AppliedThroughUpdateNumber);
        Assert.False(report.Success);
        var message = Assert.Single(report.Messages);
        Assert.Equal(S101UpdateSeverity.Error, message.Severity);
        Assert.Contains(expected, message.Text.ToString());
    }

    [Theory]
    [InlineData("4", "4.1")]
    [InlineData("", "4.1")]
    [InlineData("4", "")]
    public void Apply_UpdateForSameOrUnknownEdition_IsApplied(string baseEdition, string updateEdition)
    {
        var baseDoc = Doc(0, "1", features: new[] { Feature(10) }, edition: baseEdition);
        var u1 = Doc(1, "2", features: new[] { Feature(11, instruction: S101UpdateInstruction.Insert) }, edition: updateEdition);

        S101UpdateApplicator.Apply(baseDoc, new[] { u1 }, out var report);

        Assert.Equal(1, report.AppliedThroughUpdateNumber);
        Assert.True(report.Success);
    }

    [Theory]
    [InlineData("4", 4)]
    [InlineData("4.1", 4)]
    [InlineData(" 12.3 ", 12)]
    [InlineData("", null)]
    [InlineData("1.0a", 1)]
    [InlineData("v2", null)]
    public void EditionNumber_ReadsLeadingWholeNumber(string datasetEdition, int? expected) =>
        Assert.Equal(expected, new S101DatasetIdentification { DatasetEdition = datasetEdition }.EditionNumber);

    [Fact]
    public void Apply_EmptyUpdateList_ReturnsBaseUnchanged()
    {
        var baseDoc = Doc(0, "1", features: new[] { Feature(10) });

        var result = S101UpdateApplicator.Apply(baseDoc, Array.Empty<S101Document>(), out var report);

        Assert.Same(baseDoc, result);
        Assert.Equal(0, report.AppliedThroughUpdateNumber);
        Assert.True(report.Success);
    }

    [Fact]
    public void Apply_ReportsOneResultPerUpdate_AndUpdatesAfterAStopAreNotReached()
    {
        var baseDoc = Doc(0, "1", features: new[] { Feature(10) });
        var u1 = Doc(1, "2", features: new[] { Feature(11) });
        var u3 = Doc(3, "2", features: new[] { Feature(12) });
        var u4 = Doc(4, "2", features: new[] { Feature(13) });

        S101UpdateApplicator.Apply(baseDoc, new[] { u1, u3, u4 }, out var report);

        Assert.Equal(
            [S101UpdateOutcome.Applied, S101UpdateOutcome.Gap, S101UpdateOutcome.NotReached],
            report.Updates.Select(u => u.Outcome));
        Assert.Equal([1, 3, 4], report.Updates.Select(u => u.UpdateNumber));
        Assert.Equal([true, false, false], report.Updates.Select(u => u.IsApplied));
        Assert.Contains("expected update 2", report.Updates[1].Reason);
        Assert.Contains("update 3 stopped", report.Updates[2].Reason);
        Assert.All(report.Updates, u => Assert.Null(u.Path));
    }

    [Fact]
    public void Apply_DatasetThatIsNotAnUpdate_IsSkippedAndLaterUpdatesApply()
    {
        var baseDoc = Doc(0, "1", features: new[] { Feature(10) });
        var notAnUpdate = Doc(1, "1", features: new[] { Feature(11) });
        var u1 = Doc(1, "2", features: new[] { Feature(12) });

        S101UpdateApplicator.Apply(baseDoc, new[] { notAnUpdate, u1 }, out var report);

        Assert.Equal(
            [S101UpdateOutcome.NotAnUpdate, S101UpdateOutcome.Applied],
            report.Updates.Select(u => u.Outcome));
        Assert.Equal(1, report.AppliedThroughUpdateNumber);
        Assert.False(report.Success);
    }

    [Fact]
    public void Apply_UpdateForAnotherEdition_ReportsOtherEditionWithTheUpdatesEdition()
    {
        var baseDoc = Doc(0, "1", features: new[] { Feature(10) }, edition: "3");
        var u1 = Doc(1, "2", features: new[] { Feature(11) }, edition: "4.1");

        S101UpdateApplicator.Apply(baseDoc, new[] { u1 }, out var report);

        var result = Assert.Single(report.Updates);
        Assert.Equal(S101UpdateOutcome.OtherEdition, result.Outcome);
        Assert.Equal(4, result.Edition);
        Assert.False(result.IsApplied);
    }

    [Fact]
    public void OpenWithUpdates_ReportsResultsInPathOrder_WithPathsAndUnreadableFiles()
    {
        var dir = Directory.CreateTempSubdirectory("s101-update-results-").FullName;
        try
        {
            var basePath = Write(dir, Doc(0, "1", points: new[] { Point(1) }, features: new[] { Feature(10) }, edition: "1"));
            var u1 = Write(dir, Doc(1, "2", features: new[] { Feature(11) }, edition: "1.1"));
            var u2 = Path.Combine(dir, "TEST.002");
            File.WriteAllBytes(u2, [1, 2, 3]);
            var u3 = Write(dir, Doc(3, "2", features: new[] { Feature(12) }, edition: "1.3"));

            var dataset = S101Dataset.OpenWithUpdates(basePath, [u1, u2, u3]);

            var report = Assert.IsType<S101UpdateReport>(dataset.UpdateReport);
            Assert.Equal([u1, u2, u3], report.Updates.Select(u => u.Path));
            Assert.Equal(
                [S101UpdateOutcome.Applied, S101UpdateOutcome.Unreadable, S101UpdateOutcome.Gap],
                report.Updates.Select(u => u.Outcome));
            Assert.Equal([1, 2, 3], report.Updates.Select(u => u.UpdateNumber));
            Assert.Contains("TEST.002", report.Updates[1].Reason);
            Assert.Equal(1, report.AppliedThroughUpdateNumber);
            Assert.False(report.Success);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }

        static string Write(string dir, S101Document document)
        {
            var path = Path.Combine(dir, document.Identification.DatasetName);
            S101DocumentWriter.WriteToFile(path, document);
            return path;
        }
    }

    // --- builders -----------------------------------------------------------

    private static S101PointRecord Point(uint id, S101UpdateInstruction instruction = S101UpdateInstruction.Insert) =>
        new() { RecordId = id, X = 0, Y = 0, RecordVersion = 1, UpdateInstruction = instruction };

    private static S101FeatureRecord Feature(
        uint id,
        S101UpdateInstruction instruction = S101UpdateInstruction.Insert,
        IEnumerable<S101Attribute>? attributes = null,
        IEnumerable<S101SpatialAssociation>? spatials = null) =>
        new()
        {
            RecordId = id,
            FeatureTypeCode = 1,
            Attributes = (attributes ?? Enumerable.Empty<S101Attribute>()).ToArray(),
            SpatialAssociations = (spatials ?? Enumerable.Empty<S101SpatialAssociation>()).ToArray(),
            FeatureAssociations = [],
            InformationAssociations = [],
            RecordVersion = 1,
            UpdateInstruction = instruction,
        };

    private static S101Document Doc(
        int updateNumber,
        string profile,
        IEnumerable<S101PointRecord>? points = null,
        IEnumerable<S101FeatureRecord>? features = null,
        string edition = "") =>
        new()
        {
            Identification = new S101DatasetIdentification
            {
                DatasetName = $"TEST.{updateNumber:D3}",
                ApplicationProfile = profile,
                UpdateNumber = updateNumber,
                DatasetEdition = edition,
            },
            StructureInfo = new S101DatasetStructureInfo
            {
                CoordinateMultiplicationFactorX = 1,
                CoordinateMultiplicationFactorY = 1,
                CoordinateMultiplicationFactorZ = 1,
            },
            FeatureTypeCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
            AttributeTypeCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
            Points = (points ?? Enumerable.Empty<S101PointRecord>()).ToDictionary(p => p.RecordId),
            CurveSegments = ReadOnlyDictionary<uint, S101CurveSegmentRecord>.Empty,
            CompositeCurves = ReadOnlyDictionary<uint, S101CompositeCurveRecord>.Empty,
            Surfaces = ReadOnlyDictionary<uint, S101SurfaceRecord>.Empty,
            Features = (features ?? Enumerable.Empty<S101FeatureRecord>()).ToArray(),
            InformationTypes = ReadOnlyDictionary<uint, S101InformationRecord>.Empty,
            InformationTypeCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
            InformationAssociationCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
            FeatureAssociationCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
            RoleCatalogue = ReadOnlyDictionary<ushort, string>.Empty,
        };
}
