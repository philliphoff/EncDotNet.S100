namespace EncDotNet.S100.Nmea.Tests;

public sealed class PositionSentenceTests
{
    [Fact]
    public void Gga_ValidFix_DecodesCoordinatesQualitySatellitesHdopAltitude()
    {
        var line = NmeaSentence.Format("GPGGA,123519.50,4807.038,N,01131.000,E,2,09,0.9,545.4,M,46.9,M,,");

        Assert.True(NmeaDecoder.TryDecode(line, out var msg));
        var gga = Assert.IsType<GgaSentence>(msg);
        Assert.Equal("GP", gga.Talker);
        Assert.True(gga.IsValid);
        Assert.Equal(GgaFixQuality.DifferentialGps, gga.Quality);
        Assert.Equal(new TimeSpan(0, 12, 35, 19, 500), gga.TimeOfDay);
        Assert.NotNull(gga.Position);
        Assert.Equal(48.0 + 7.038 / 60.0, gga.Position.Value.Latitude, 6);
        Assert.Equal(11.0 + 31.0 / 60.0, gga.Position.Value.Longitude, 6);
        Assert.Equal(9, gga.SatellitesInUse);
        Assert.Equal(0.9, gga.Hdop!.Value, 6);
        Assert.Equal(545.4, gga.Altitude!.Value.TotalMetres, 4);
        Assert.Equal(46.9, gga.GeoidSeparation!.Value.TotalMetres, 4);
    }

    [Fact]
    public void Gga_QualityZero_DropsPositionAndMarksInvalid()
    {
        var line = NmeaSentence.Format("GNGGA,123519,4807.038,N,01131.000,E,0,00,,,M,,M,,");

        Assert.True(NmeaDecoder.TryDecode(line, out var msg));
        var gga = Assert.IsType<GgaSentence>(msg);
        Assert.False(gga.IsValid);
        Assert.Equal(GgaFixQuality.Invalid, gga.Quality);
        Assert.Null(gga.Position);
    }

    [Fact]
    public void Gll_ValidAndInvalidFixes_DecodeCorrectly()
    {
        var validLine = NmeaSentence.Format("GNGLL,5048.120,N,00118.450,W,120001.00,A,A");
        Assert.True(NmeaDecoder.TryDecode(validLine, out var validMsg));
        var gll = Assert.IsType<GllSentence>(validMsg);
        Assert.True(gll.IsValid);
        Assert.NotNull(gll.Position);
        Assert.Equal(50.0 + 48.120 / 60.0, gll.Position.Value.Latitude, 6);
        Assert.Equal(-(1.0 + 18.450 / 60.0), gll.Position.Value.Longitude, 6);
        Assert.Equal(new TimeSpan(12, 0, 1), gll.TimeOfDay);

        var invalidLine = NmeaSentence.Format("GNGLL,5048.120,N,00118.450,W,120002.00,V,N");
        Assert.True(NmeaDecoder.TryDecode(invalidLine, out var invalidMsg));
        var invalidGll = Assert.IsType<GllSentence>(invalidMsg);
        Assert.False(invalidGll.IsValid);
        Assert.Null(invalidGll.Position);
    }

    [Fact]
    public void Gst_ComputesHorizontalAccuracyFromLatLonSigma()
    {
        var line = NmeaSentence.Format("GNGST,123519.00,1.2,4.0,2.5,45.0,3.0,4.0,5.5");

        Assert.True(NmeaDecoder.TryDecode(line, out var msg));
        var gst = Assert.IsType<GstSentence>(msg);
        Assert.Equal(1.2, gst.RmsMetres!.Value, 6);
        Assert.Equal(3.0, gst.LatitudeSigma!.Value.TotalMetres, 6);
        Assert.Equal(4.0, gst.LongitudeSigma!.Value.TotalMetres, 6);
        Assert.Equal(5.0, gst.HorizontalAccuracy!.Value.TotalMetres, 6);
        Assert.Equal(5.5, gst.AltitudeSigma!.Value.TotalMetres, 6);
    }

    [Fact]
    public void Rot_ValidAndInvalid_DecodeSignedDegPerMin()
    {
        var portLine = NmeaSentence.Format("TIROT,-12.5,A");
        Assert.True(NmeaDecoder.TryDecode(portLine, out var msg));
        var rot = Assert.IsType<RotSentence>(msg);
        Assert.True(rot.IsValid);
        Assert.Equal(-12.5, rot.RateOfTurnDegPerMin!.Value, 6);

        var invalidLine = NmeaSentence.Format("TIROT,5.0,V");
        Assert.True(NmeaDecoder.TryDecode(invalidLine, out var invalidMsg));
        var invalidRot = Assert.IsType<RotSentence>(invalidMsg);
        Assert.False(invalidRot.IsValid);
        Assert.Null(invalidRot.RateOfTurnDegPerMin);
    }

    [Fact]
    public void Gsa_DecodesModeAndDops()
    {
        var line = NmeaSentence.Format("GPGSA,A,3,04,05,,09,12,,,24,,,,,2.5,1.3,2.1");

        Assert.True(NmeaDecoder.TryDecode(line, out var msg));
        var gsa = Assert.IsType<GsaSentence>(msg);
        Assert.Equal(GsaFixMode.Fix3D, gsa.FixMode);
        Assert.Equal(2.5, gsa.Pdop!.Value, 6);
        Assert.Equal(1.3, gsa.Hdop!.Value, 6);
        Assert.Equal(2.1, gsa.Vdop!.Value, 6);
    }

    [Fact]
    public void Zda_DecodesFullUtcTimestamp()
    {
        var line = NmeaSentence.Format("GPZDA,142536.25,15,12,2026,00,00");

        Assert.True(NmeaDecoder.TryDecode(line, out var msg));
        var zda = Assert.IsType<ZdaSentence>(msg);
        Assert.Equal(new DateTimeOffset(2026, 12, 15, 14, 25, 36, 250, TimeSpan.Zero), zda.Time);
    }
}
