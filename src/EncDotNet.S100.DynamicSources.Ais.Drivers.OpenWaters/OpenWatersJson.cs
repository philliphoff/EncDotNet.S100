using System.Globalization;
using System.Text.Json;
using EncDotNet.S100.Pipelines;

namespace EncDotNet.S100.DynamicSources.Ais.Drivers.OpenWaters;

/// <summary>The limits the service's welcome frame states for a connection.</summary>
/// <param name="Area">The largest area a subscription may cover, in square degrees, or <see langword="null"/> for any.</param>
/// <param name="Mmsis">The most MMSIs a subscription may name, or <see langword="null"/> for any.</param>
internal sealed record OpenWatersLimits(double? Area, int? Mmsis)
{
    /// <summary>No limits known.</summary>
    public static OpenWatersLimits None { get; } = new(null, null);
}

/// <summary>One frame from the service.</summary>
internal abstract record OpenWatersFrame;

/// <summary>The first frame of a connection, with its limits.</summary>
internal sealed record OpenWatersWelcome(string? Role, OpenWatersLimits Limits) : OpenWatersFrame;

/// <summary>A refusal, such as an invalid token or an area that's too large.</summary>
internal sealed record OpenWatersError(string Message) : OpenWatersFrame;

/// <summary>One AIS message, as the NMEA 0183 sentences that carry it.</summary>
/// <param name="Time">When it was received.</param>
/// <param name="Sentences">The <c>!AIVDM</c> sentences, several for a multi-part message.</param>
internal sealed record OpenWatersEvent(DateTimeOffset Time, IReadOnlyList<string> Sentences) : OpenWatersFrame;

/// <summary>
/// The JSON of the Open Waters <c>/v1/stream</c> protocol: the subscribe frame
/// it's sent and the frames it sends.
/// </summary>
internal static class OpenWatersJson
{
    // A little under the limit, so rounding on either side doesn't refuse the area.
    private const double AreaMargin = 0.98;

    /// <summary>
    /// Builds the subscribe frame:
    /// <c>{"type":"subscribe","bbox":[[minLat,minLon,maxLat,maxLon]],"mmsi":[…],"snapshot":true}</c>.
    /// </summary>
    /// <remarks>
    /// Areas larger in all than <see cref="OpenWatersLimits.Area"/> are shrunk
    /// about their centres to fit, so the service doesn't refuse them; a box
    /// with no area is asked for everywhere. MMSIs are sent only when there
    /// are no more than <see cref="OpenWatersLimits.Mmsis"/>: the subscription
    /// filters them itself either way.
    /// </remarks>
    /// <param name="request">The subscription.</param>
    /// <param name="limits">The connection's limits.</param>
    /// <param name="snapshot">Whether to ask for each vessel's last report at once.</param>
    public static string BuildSubscribeFrame(AisSubscriptionRequest request, OpenWatersLimits limits, bool snapshot)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(limits);

        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "subscribe");
            if (request.Areas is { } areas)
            {
                writer.WritePropertyName("bbox");
                writer.WriteStartArray();
                foreach (var box in FitAreas(areas, limits.Area))
                {
                    writer.WriteStartArray();
                    writer.WriteNumberValue(box.SouthLatitude);
                    writer.WriteNumberValue(box.WestLongitude);
                    writer.WriteNumberValue(box.NorthLatitude);
                    writer.WriteNumberValue(box.EastLongitude);
                    writer.WriteEndArray();
                }

                writer.WriteEndArray();
            }

            if (request.Mmsis is { Count: > 0 } mmsis && (limits.Mmsis is not { } most || mmsis.Count <= most))
            {
                writer.WritePropertyName("mmsi");
                writer.WriteStartArray();
                foreach (var mmsi in mmsis)
                {
                    writer.WriteNumberValue(mmsi);
                }

                writer.WriteEndArray();
            }

            writer.WriteBoolean("snapshot", snapshot);
            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>
    /// Shrinks <paramref name="areas"/> about their centres, all by the same
    /// factor, until they cover no more than <paramref name="limit"/> square
    /// degrees; unchanged when they already do or there's no limit.
    /// </summary>
    /// <param name="areas">The boxes, within ±180°.</param>
    /// <param name="limit">The largest area, in square degrees, or <see langword="null"/> for any.</param>
    public static IReadOnlyList<BoundingBox> FitAreas(IReadOnlyList<BoundingBox> areas, double? limit)
    {
        ArgumentNullException.ThrowIfNull(areas);
        var total = areas.Sum(Area);
        if (limit is not { } most || most <= 0 || total <= most)
        {
            return areas;
        }

        var scale = Math.Sqrt(most * AreaMargin / total);
        return [.. areas.Select(box => Shrink(box, scale))];
    }

    private static double Area(BoundingBox box) =>
        (box.NorthLatitude - box.SouthLatitude) * (box.EastLongitude - box.WestLongitude);

    private static BoundingBox Shrink(BoundingBox box, double scale)
    {
        var halfHeight = (box.NorthLatitude - box.SouthLatitude) * scale / 2;
        var halfWidth = (box.EastLongitude - box.WestLongitude) * scale / 2;
        var latitude = (box.NorthLatitude + box.SouthLatitude) / 2;
        var longitude = (box.EastLongitude + box.WestLongitude) / 2;
        return new BoundingBox(
            Math.Round(latitude - halfHeight, 6),
            Math.Round(longitude - halfWidth, 6),
            Math.Round(latitude + halfHeight, 6),
            Math.Round(longitude + halfWidth, 6));
    }

    /// <summary>
    /// Reads one frame from the service; <see langword="null"/> for one that
    /// isn't JSON, or a kind the driver doesn't use, such as an <c>ack</c>.
    /// </summary>
    /// <param name="json">The frame.</param>
    public static OpenWatersFrame? ParseFrame(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            if (String(root, "error") is { } error)
            {
                return new OpenWatersError(error);
            }

            return String(root, "type") switch
            {
                "event" => ReadEvent(root),
                "welcome" => ReadWelcome(root),
                _ => null,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static OpenWatersWelcome ReadWelcome(JsonElement root)
    {
        if (!root.TryGetProperty("limits", out var limits) || limits.ValueKind != JsonValueKind.Object)
        {
            return new OpenWatersWelcome(String(root, "role"), OpenWatersLimits.None);
        }

        // Zero or a missing limit is no limit.
        var area = Number(limits, "area") is > 0 and var a ? a : (double?)null;
        var mmsis = Number(limits, "mmsis") is >= 1 and var m ? (int)Math.Min(m, int.MaxValue) : (int?)null;
        return new OpenWatersWelcome(String(root, "role"), new OpenWatersLimits(area, mmsis));
    }

    private static OpenWatersEvent? ReadEvent(JsonElement root)
    {
        if (String(root, "time") is not { } text
            || !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var time)
            || !root.TryGetProperty("nmea", out var nmea)
            || nmea.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var sentences = new List<string>(nmea.GetArrayLength());
        foreach (var sentence in nmea.EnumerateArray())
        {
            if (sentence.ValueKind == JsonValueKind.String && sentence.GetString() is { Length: > 0 } line)
            {
                sentences.Add(line);
            }
        }

        return sentences.Count == 0 ? null : new OpenWatersEvent(time, sentences);
    }

    private static string? String(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static double? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
}
