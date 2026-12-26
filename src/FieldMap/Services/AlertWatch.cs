using FieldMap.Core.Aprs;
using FieldMap.Core.Live;

namespace FieldMap.Services;

/// <summary>
/// What the Alerts panel lists, and which serious alerts are new since the last look (for the toolbar button and a
/// notice): new evacuation orders and alerts, red and orange weather warnings and APRS bulletins within your distance.
/// </summary>
public static class AlertWatch
{
    public static readonly TimeSpan BulletinAge = TimeSpan.FromHours(24);

    private static HashSet<string>? _seen;

    /// <summary>Live results that are switched on (empty while live data is off).</summary>
    public static IEnumerable<LiveResult> LiveResults() =>
        AppServices.Settings.ShowLiveData
            ? AppServices.Live.ActiveFeeds.Select(f => AppServices.Live.Results.GetValueOrDefault(f.Id)).OfType<LiveResult>()
            : Array.Empty<LiveResult>();

    /// <summary>APRS bulletins of the last day, with the sender's position when it has been heard.</summary>
    public static IEnumerable<AlertBulletin> Bulletins()
    {
        var since = DateTime.UtcNow - BulletinAge;
        return AppServices.Aprs.Messenger.Snapshot()
            .Where(m => m.State == AprsMessageState.Bulletin && m.TimeUtc >= since)
            .Select(m => new AlertBulletin(m.From, m.To, m.Text, m.TimeUtc, AppServices.Aprs.Tracker.Find(m.From)?.Point));
    }

    public static List<AlertEntry> Current(GeoPoint origin) =>
        AlertList.Build(LiveResults(), Bulletins(), origin, AppServices.Settings.AlertRadiusKm);

    /// <summary>Serious ones (and bulletins) not seen before. The first look after starting counts everything as seen.</summary>
    public static List<AlertEntry> TakeNew(IEnumerable<AlertEntry> entries)
    {
        var notable = entries.Where(e => e.Urgent || e.Category == AlertCategory.Aprs).ToList();
        if (_seen == null)
        {
            _seen = notable.Select(e => e.Key).ToHashSet();
            return new();
        }
        var fresh = notable.Where(e => _seen.Add(e.Key)).ToList();
        if (_seen.Count > 2000)
            _seen = notable.Select(e => e.Key).ToHashSet();
        return fresh;
    }
}
