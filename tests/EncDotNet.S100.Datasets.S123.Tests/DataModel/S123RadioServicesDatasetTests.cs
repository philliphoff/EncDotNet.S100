namespace EncDotNet.S100.Datasets.S123.Tests.DataModel;

/// <summary>
/// The typed S-123 projection (S-123 PS §4.2.1): records per feature and
/// information type, resolved information associations and the radio
/// information gathered for a feature.
/// </summary>
public class S123RadioServicesDatasetTests
{
    [Fact]
    public void From_ProjectsTypedRecords()
    {
        var typed = TestData.Typed("radio_services.gml");

        Assert.Equal(2, typed.RadioStations.Count);
        Assert.Contains(typed.ServiceAreas, a => a.Code == S123FeatureTypes.NavArea && a.AreaIdentifier is not null);
        var navtex = Assert.Single(typed.ServiceAreas, a => a.Code == S123FeatureTypes.NavtexServiceArea);
        Assert.Equal("Q", navtex.TransmitterIdentificationCharacter);
        Assert.Empty(typed.UnresolvedAssociations);
    }

    [Fact]
    public void From_ReadsRadioStationAttributes()
    {
        var typed = TestData.Typed("radio_services.gml");

        var station = Assert.Single(typed.RadioStations, s => s.Id == "RS.1");
        Assert.Equal("Synthetic Radio", station.Name);
        Assert.Contains("XXA99", station.CallSigns);
        Assert.Contains("009990001", station.MmsiCodes);
        Assert.NotNull(station.Position);
    }

    [Fact]
    public void From_ResolvesAssociationTargets()
    {
        var typed = TestData.Typed("radio_services.gml");

        var station = Assert.Single(typed.RadioStations, s => s.Id == "RS.1");
        var transmission = Assert.IsType<S123TransmissionDetails>(Assert.Single(station.Associated("theTransmissionDetails")));
        Assert.Equal("TRAN.1", transmission.Id);
        Assert.Contains(transmission.Channels, c => c.Channels.Contains("16"));
        Assert.Contains(transmission.Channels.SelectMany(c => c.FrequencyPairs), p => p.ShoreStationTransmitsHz == 156_800_000);
    }

    [Fact]
    public void From_ReportsDuplicateAndUnresolvedIdentifiers()
    {
        var typed = S123RadioServicesDataset.From(TestData.Open("radio_invalid.gml"), out var diagnostics);

        Assert.Contains(diagnostics, d => d.Code == "s123.id.duplicate");
        Assert.Contains(typed.UnresolvedAssociations, u => u.Association.TargetId == "CONT.404");
    }

    [Fact]
    public void RadioInformationFor_GathersFrequenciesContactsAndCentres()
    {
        var typed = TestData.Typed("radio_services.gml");

        var info = typed.RadioInformationFor("RS.1");

        Assert.NotNull(info);
        Assert.False(info.IsEmpty);
        Assert.Contains(info.Transmissions, t => t.Id == "TRAN.1");
        Assert.Contains(info.ControlCentres, c => c.Id == "RCC.1" && c.IsMrcc == true);
        Assert.Contains(info.Authorities, a => a.Id == "AUTH.1");
        // CONT.2 is reached through RCC.1, CONT.3 through AUTH.1.
        Assert.Contains(info.Contacts, c => c.Details.Id == "CONT.1" && c.Owner is null);
        Assert.Contains(info.Contacts, c => c.Details.Id == "CONT.2" && c.Owner?.Id == "RCC.1");
        Assert.Contains(info.Contacts, c => c.Details.Id == "CONT.3" && c.Owner?.Id == "AUTH.1");
        Assert.Contains(info.TelemedicalServices, t => t.Id == "TMAS.1");
        Assert.Contains(info.ServiceHours, h => h.Id == "HOURS.1");
    }

    [Fact]
    public void RadioInformationFor_FollowsTransmissionToBroadcast()
    {
        var typed = TestData.Typed("radio_services.gml");

        var info = typed.RadioInformationFor("RS.2");

        Assert.NotNull(info);
        var broadcast = Assert.Single(info.Broadcasts);
        Assert.Equal("BCST.1", broadcast.Id);
        Assert.Contains(broadcast.TransmissionTimes.SelectMany(t => t.Times), t => t.StartsWith("04:40", StringComparison.Ordinal));
    }

    [Fact]
    public void RadioInformationFor_ReadsServiceHoursSchedules()
    {
        var typed = TestData.Typed("radio_services.gml");

        var hours = Assert.IsType<S123ServiceHours>(typed.Find("HOURS.1"));
        Assert.Equal(2, hours.Schedules.Count);
        var weekdays = hours.Schedules[0].Intervals[0];
        Assert.True(weekdays.DaysAreRange);
        Assert.Equal(2, weekdays.Days.Count);
    }

    [Fact]
    public void RadioInformationFor_UnknownFeature_ReturnsNull()
    {
        var typed = TestData.Typed("radio_services.gml");

        Assert.Null(typed.RadioInformationFor("NOPE"));
    }

    [Fact]
    public void From_EmptyDataset_Throws()
    {
        var empty = new S123Dataset { Features = [], InformationTypes = [] };

        Assert.Throws<InvalidOperationException>(() => S123RadioServicesDataset.From(empty, out _));
    }
}
