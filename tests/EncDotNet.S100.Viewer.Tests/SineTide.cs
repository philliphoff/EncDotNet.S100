using EncDotNet.S100.Tides;

namespace EncDotNet.S100.Viewer.Tests;

/// <summary>A tide that's high every 12 hours from 06:00 UTC, 2 m ± 1.5 m.</summary>
internal sealed class SineTide : ITidePredictor
{
    private static readonly DateTime Epoch = new(2026, 11, 28, 6, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan HalfPeriod = TimeSpan.FromHours(6);

    public string DatumName => "MLLW";

    public double HeightAt(DateTime utc) => 2 + (1.5 * Math.Cos(Math.PI * ((utc - Epoch) / HalfPeriod)));

    public double RateAt(DateTime utc) => -1.5 * Math.PI / HalfPeriod.TotalHours * Math.Sin(Math.PI * ((utc - Epoch) / HalfPeriod));

    public void Predict(DateTime startUtc, TimeSpan step, Span<double> heights)
    {
        for (var i = 0; i < heights.Length; i++)
            heights[i] = HeightAt(startUtc + (step * i));
    }

    public IReadOnlyList<TideExtreme> FindExtremes(DateTime startUtc, DateTime endUtc)
    {
        var result = new List<TideExtreme>();
        var k = (long)Math.Floor((startUtc - Epoch) / HalfPeriod);
        for (var t = Epoch + (HalfPeriod * k); t < endUtc; t += HalfPeriod, k++)
        {
            if (t > startUtc)
            {
                var high = k % 2 == 0;
                result.Add(new TideExtreme(t, high ? 3.5 : 0.5, high ? TideExtremeKind.High : TideExtremeKind.Low));
            }
        }

        return result;
    }
}
