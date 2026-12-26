using FieldMap.Core.Geo;

namespace FieldMap.Core.Live;

public enum AlertCategory
{
    Evacuation,
    Weather,
    Fire,
    Road,
    Aprs
}

/// <summary>An APRS bulletin or announcement (BLN…, NWS…) and, when the sender has been heard, where it came from.</summary>
public sealed record AlertBulletin(string From, string To, string Text, DateTime TimeUtc, GeoPoint? Point);

/// <summary>One row of the Alerts list.</summary>
public sealed record AlertEntry(
    AlertCategory Category, string Key, string Title, string Description, string Severity, int Rank, bool Urgent,
    double? Meters, bool Inside, GeoPoint? At, DateTime? UpdatedUtc, LiveItem? Item, LiveFeedDefinition? Feed, AlertBulletin? Bulletin)
{
    /// <summary>Out fires, minor road work: listed only when their category is picked.</summary>
    public bool Minor => Rank >= 6;
}

/// <summary>
/// The Alerts list: live hazards (evacuations, weather warnings, wildfires, road events) and APRS bulletins around a
/// point, most serious first, then nearest. The same ranking as the Alerts page on phones (js/alertlist.js).
/// </summary>
public static class AlertList
{
    public static readonly int[] RadiiKm = { 25, 50, 100, 250, 0 }; // 0 = everything

    public static AlertCategory Category(LiveKind kind) => kind switch
    {
        LiveKind.Evacuation => AlertCategory.Evacuation,
        LiveKind.WeatherAlert => AlertCategory.Weather,
        LiveKind.FirePerimeter => AlertCategory.Fire,
        _ => AlertCategory.Road
    };

    /// <summary>0 = most serious: evacuation orders, then alerts and red warnings … out fires and minor road work last.</summary>
    public static int Rank(LiveKind kind, string? severity)
    {
        var s = (severity ?? "").Trim().ToLowerInvariant();
        return kind switch
        {
            LiveKind.Evacuation => s == "order" ? 0 : 1,
            LiveKind.WeatherAlert => s == "red" ? 1 : s == "orange" ? 2 : 3,
            LiveKind.RoadEvent => s is "major" or "full closure" ? 2 : 4,
            LiveKind.FirePerimeter => s == "out" ? 6 : 3,
            _ => 5
        };
    }

    /// <summary>Worth a notification when new: evacuation orders and alerts, red and orange weather warnings.</summary>
    public static bool Urgent(LiveKind kind, string? severity)
    {
        var s = (severity ?? "").Trim().ToLowerInvariant();
        return kind == LiveKind.Evacuation || (kind == LiveKind.WeatherAlert && s is "red" or "orange");
    }

    /// <summary>Distance from a point to an item: 0 when inside its area, else to its nearest vertex (shapes are simplified, close enough for "how far").</summary>
    public static (double Meters, GeoPoint At, bool Inside)? Measure(LiveItem item, GeoPoint from)
    {
        var points = item.Parts.SelectMany(p => p).ToList();
        if (points.Count == 0)
            return null;
        if (item.IsArea && Inside(from, item.Parts))
            return (0, from, true);
        var best = double.MaxValue;
        var at = points[0];
        foreach (var p in points)
        {
            var d = from.DistanceTo(p);
            if (d < best)
            {
                best = d;
                at = p;
            }
        }
        return (best, at, false);
    }

    /// <summary>Even-odd over all rings: inside the outer ring and outside its holes.</summary>
    public static bool Inside(GeoPoint p, IEnumerable<List<GeoPoint>> rings)
    {
        var inside = false;
        foreach (var ring in rings)
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            {
                var (xi, yi, xj, yj) = (ring[i].Lon, ring[i].Lat, ring[j].Lon, ring[j].Lat);
                if ((yi > p.Lat) != (yj > p.Lat) && p.Lon < (xj - xi) * (p.Lat - yi) / (yj - yi) + xi)
                    inside = !inside;
            }
        return inside;
    }

    /// <summary>
    /// Everything within <paramref name="radiusKm"/> (0 = everything) of <paramref name="origin"/>, most serious then
    /// nearest. Bulletins whose sender's position isn't known are kept (they may well be local: heard by radio).
    /// </summary>
    public static List<AlertEntry> Build(IEnumerable<LiveResult> results, IEnumerable<AlertBulletin> bulletins, GeoPoint? origin, int radiusKm)
    {
        var list = new List<AlertEntry>();
        bool Within(double? m) => radiusKm <= 0 || m is null || m <= radiusKm * 1000.0;
        foreach (var r in results)
            foreach (var item in r.Items)
            {
                var m = origin is { } o ? Measure(item, o) : null;
                if (!Within(m?.Meters))
                    continue;
                var at = m?.At ?? item.Parts.SelectMany(p => p).Cast<GeoPoint?>().FirstOrDefault();
                list.Add(new AlertEntry(Category(item.Kind), $"live:{r.Feed.Id}:{item.Id}:{item.Severity}", item.Title, item.Description, item.Severity,
                    Rank(item.Kind, item.Severity), Urgent(item.Kind, item.Severity), m?.Meters, m?.Inside ?? false, at, item.UpdatedUtc, item, r.Feed, null));
            }
        foreach (var b in bulletins)
        {
            double? meters = origin is { } o && b.Point is { } p ? o.DistanceTo(p) : null;
            if (!Within(meters))
                continue;
            list.Add(new AlertEntry(AlertCategory.Aprs, $"bln:{b.From}:{b.To}:{b.Text}", b.Text, "", b.To.StartsWith("NWS", StringComparison.OrdinalIgnoreCase) ? "weather" : "bulletin",
                5, false, meters, false, b.Point, b.TimeUtc, null, null, b));
        }
        return list.OrderBy(e => e.Rank).ThenBy(e => e.Meters ?? double.MaxValue).ThenByDescending(e => e.UpdatedUtc).ToList();
    }

    public static string Label(AlertCategory c) => c switch
    {
        AlertCategory.Evacuation => "Evacuation",
        AlertCategory.Weather => "Weather alert",
        AlertCategory.Fire => "Wildfire",
        AlertCategory.Road => "Road event",
        _ => "APRS bulletin"
    };
}
