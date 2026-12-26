using FieldMap.Core.Geo;
using FieldMap.Core.Live;

namespace FieldMap.Tests;

public class AlertListTests
{
    private static readonly GeoPoint Me = new(49.30, -124.50);

    private static LiveResult Feed(string id, LiveKind kind, params LiveItem[] items) =>
        new(new LiveFeedDefinition { Id = id, Name = id, Kind = kind }, items.ToList(), DateTime.UtcNow, false, null);

    private static LiveItem Point(string id, LiveKind kind, string severity, double lat, double lon, string title = "") =>
        new() { Id = id, Kind = kind, Severity = severity, Title = title.Length > 0 ? title : id, Parts = new() { new() { new GeoPoint(lat, lon) } } };

    private static LiveItem Area(string id, LiveKind kind, string severity, double south, double west, double north, double east) => new()
    {
        Id = id, Kind = kind, Severity = severity, Title = id, IsArea = true,
        Parts = new() { new() { new(south, west), new(south, east), new(north, east), new(north, west), new(south, west) } }
    };

    [Fact]
    public void Most_serious_first_then_nearest()
    {
        var list = AlertList.Build(new[]
        {
            Feed("roads", LiveKind.RoadEvent, Point("roadwork", LiveKind.RoadEvent, "minor", 49.31, -124.50), Point("closure", LiveKind.RoadEvent, "Major", 49.60, -124.50)),
            Feed("evac", LiveKind.Evacuation, Area("alert", LiveKind.Evacuation, "Alert", 49.40, -124.60, 49.50, -124.40), Area("order", LiveKind.Evacuation, "Order", 49.70, -124.60, 49.80, -124.40)),
            Feed("wx", LiveKind.WeatherAlert, Area("wind", LiveKind.WeatherAlert, "yellow", 49.0, -125.0, 49.6, -124.0)),
            Feed("fires", LiveKind.FirePerimeter, Area("old fire", LiveKind.FirePerimeter, "Out", 49.31, -124.51, 49.32, -124.49))
        }, Array.Empty<AlertBulletin>(), Me, 0);

        Assert.Equal(new[] { "order", "alert", "closure", "wind", "roadwork", "old fire" }, list.Select(e => e.Title));
        Assert.True(list.Single(e => e.Title == "wind").Inside);
        Assert.Equal(0, list.Single(e => e.Title == "wind").Meters);
        Assert.True(list.Single(e => e.Title == "old fire").Minor);
        Assert.True(list.Single(e => e.Title == "order").Urgent);
        Assert.False(list.Single(e => e.Title == "closure").Urgent);
        Assert.InRange(list.Single(e => e.Title == "alert").Meters!.Value, 13_000, 13_600); // to the nearest corner: 0.1° north and 0.1° west
    }

    [Fact]
    public void Distance_filter_keeps_bulletins_whose_sender_position_is_unknown()
    {
        var results = new[] { Feed("roads", LiveKind.RoadEvent, Point("near", LiveKind.RoadEvent, "", 49.35, -124.50), Point("far", LiveKind.RoadEvent, "", 51.0, -114.0)) };
        var bulletins = new[]
        {
            new AlertBulletin("VE7AAA", "BLN1", "Local net tonight", DateTime.UtcNow, new GeoPoint(49.32, -124.45)),
            new AlertBulletin("VE7BBB", "BLN2", "Heard by radio", DateTime.UtcNow, null),
            new AlertBulletin("W1FAR", "NWS", "Far away", DateTime.UtcNow, new GeoPoint(40.0, -75.0))
        };
        var list = AlertList.Build(results, bulletins, Me, 50);
        Assert.Equal(new[] { "near", "Local net tonight", "Heard by radio" }, list.Select(e => e.Title));
        Assert.All(list.Where(e => e.Bulletin != null), e => Assert.Equal(AlertCategory.Aprs, e.Category));
        Assert.Equal(4, AlertList.Build(results, bulletins, Me, 0).Count(e => e.Category == AlertCategory.Road || e.Bulletin?.From != "W1FAR"));
    }

    [Fact]
    public void Holes_in_an_area_are_outside()
    {
        var ring = new List<GeoPoint> { new(0, 0), new(0, 10), new(10, 10), new(10, 0), new(0, 0) };
        var hole = new List<GeoPoint> { new(4, 4), new(4, 6), new(6, 6), new(6, 4), new(4, 4) };
        Assert.True(AlertList.Inside(new GeoPoint(2, 2), new[] { ring, hole }));
        Assert.False(AlertList.Inside(new GeoPoint(5, 5), new[] { ring, hole }));
        Assert.False(AlertList.Inside(new GeoPoint(20, 5), new[] { ring, hole }));
    }
}
