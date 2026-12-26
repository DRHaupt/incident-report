using FieldMap.Core.Live;
using FieldMap.Services;
using Shared;
using Shared.UI;

namespace FieldMap.Panels;

/// <summary>
/// Everything happening around you in one list, most serious first, then nearest: APRS stations reporting an
/// emergency, live hazards (evacuation orders and alerts, weather warnings, wildfires, DriveBC / Alberta 511 road
/// events) and APRS bulletins. The same list as the Alerts page on phones.
/// </summary>
public sealed class AlertsPanel : SidePanel
{
    private const int MaxRows = 150;

    private static AlertCategory? _filter; // null = all (kept while the app runs)
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 60_000 };
    private bool _queued;

    public AlertsPanel(Views.MapWindow map) : base(map, "Alerts")
    {
        AppServices.Live.Changed += OnChanged;
        AppServices.Aprs.MessagesChanged += OnChanged;
        AppServices.Aprs.EmergencyHeard += OnEmergency;
        _timer.Tick += (_, _) => Build(); // distances and "x min ago" move on
        _timer.Start();
        Build();
    }

    private void OnChanged(object? sender, EventArgs e) => Queue();

    private void OnEmergency(object? sender, Core.Aprs.AprsStation s) => Queue();

    /// <summary>Rebuilds once for a burst of changes (several feeds can arrive together).</summary>
    private void Queue()
    {
        if (_queued || IsDisposed || !IsHandleCreated)
            return;
        _queued = true;
        BeginInvoke(() =>
        {
            _queued = false;
            if (!IsDisposed)
                Build();
        });
    }

    private void Build()
    {
        var scroll = Stack.AutoScrollPosition;
        Stack.SuspendLayout();
        Clear();
        var s = AppServices.Settings;
        var origin = Map.MyPositionOrCenter;
        var entries = AlertWatch.Current(origin);

        // Emergencies first, wherever they are.
        var emergencies = AppServices.Aprs.ActiveEmergencies.Select(k => AppServices.Aprs.Tracker.Find(k)).OfType<Core.Aprs.AprsStation>().ToList();
        if (emergencies.Count > 0)
        {
            AddText("Emergencies", FontRole.Heading, Brand.Danger);
            foreach (var st in emergencies)
            {
                var key = st.Key;
                var where = st.Point is { } p ? Away(origin, p) : "position unknown";
                AddRow($"APRS EMERGENCY – {key}", $"{where} · heard {Ago(DateTime.UtcNow - st.LastHeardUtc)}" + (st.Comment.Length > 0 ? $" · {st.Comment}" : ""),
                    () => Map.SelectAprs(key, center: true), Brand.Danger);
            }
        }

        AddText(Map.FixUsable ? $"Around my position (GPS){Radius()}" : $"No GPS fix: around the map centre{Radius()}", FontRole.Bold, Brand.Muted);
        AddButtons(AlertList.RadiiKm.Select(km => Btn(km == 0 ? "All" : $"{km} km", s.AlertRadiusKm == km ? ButtonStyle.Primary : ButtonStyle.Secondary, () =>
        {
            s.AlertRadiusKm = km;
            s.Save();
            Build();
        })).ToArray());

        int Count(AlertCategory? c) => c == null ? entries.Count(e => !e.Minor) : entries.Count(e => e.Category == c);
        Button Filter(string label, AlertCategory? c) =>
            Btn($"{label} {Count(c)}", _filter == c ? ButtonStyle.Primary : ButtonStyle.Secondary, () =>
            {
                _filter = c;
                Build();
            });
        AddButtons(Filter("All", null), Filter("Evacuations", AlertCategory.Evacuation), Filter("Weather", AlertCategory.Weather));
        AddButtons(Filter("Fires", AlertCategory.Fire), Filter("Roads", AlertCategory.Road), Filter("APRS", AlertCategory.Aprs));

        // Why something may be missing: live data off, feeds offline.
        if (!s.ShowLiveData)
        {
            AddText("Live hazards are off, so only APRS shows here.", FontRole.Bold, Brand.Danger);
            AddButton("Turn on live data", ButtonStyle.Accent, () =>
            {
                s.ShowLiveData = true;
                s.Save();
                _ = AppServices.Live.RefreshAsync(true);
                Build();
            });
        }
        else
            foreach (var r in AlertWatch.LiveResults().Where(r => r.Error != null))
                AddText($"{r.Feed.Name}: {(r.FromCache && r.FetchedUtc != default ? $"offline, showing the copy from {Ago(DateTime.UtcNow - r.FetchedUtc)}" : r.Error)}", FontRole.Normal, Brand.Muted);
        if (!AppServices.Aprs.Active)
            AddText("APRS is off: bulletins and emergencies need APRS (More ▾ → APRS stations).", FontRole.Normal, Brand.Muted);

        var shown = (_filter == null ? entries.Where(e => !e.Minor) : entries.Where(e => e.Category == _filter)).ToList();
        if (shown.Count == 0)
            AddText(_filter == null ? "Nothing to report within this distance." : $"No {AlertList.Label(_filter.Value).ToLowerInvariant()}s within this distance.", FontRole.Bold, Brand.Success);
        foreach (var e in shown.Take(MaxRows))
        {
            var entry = e;
            var detail = string.Join(" · ", new[]
            {
                entry.Category == AlertCategory.Aprs ? $"{entry.Bulletin!.To} from {entry.Bulletin.From}" : AlertList.Label(entry.Category) + (entry.Severity.Length > 0 ? $" · {entry.Severity}" : ""),
                entry.Inside ? "YOU ARE INSIDE THIS AREA" : entry.At is { } at && entry.Meters != null ? Away(origin, at) : entry.Category == AlertCategory.Aprs ? "sender's position unknown" : "",
                entry.UpdatedUtc is { } u ? Ago(DateTime.UtcNow - u) : ""
            }.Where(x => x.Length > 0));
            AddRow(entry.Title.Length > 0 ? entry.Title : AlertList.Label(entry.Category), detail, () => Map.ShowPanel(new AlertDetailsPanel(Map, entry)), Color(entry));
        }
        if (shown.Count > MaxRows)
            AddText($"{shown.Count - MaxRows} more – pick a smaller distance or a category.", FontRole.Normal, Brand.Muted);

        AddToggle("Notify me about serious new alerts", s.AlertNotify, on => { s.AlertNotify = on; s.Save(); },
            "New evacuation orders and alerts, red and orange weather warnings and APRS bulletins within this distance show in the status bar and are spoken.");
        AddButton("Refresh live data now", ButtonStyle.Secondary, () => _ = AppServices.Live.RefreshAsync(true));
        Stack.ResumeLayout();
        Refit();
        Stack.AutoScrollPosition = new Point(-scroll.X, -scroll.Y);
    }

    private static string Radius() => AppServices.Settings.AlertRadiusKm > 0 ? $", within {AppServices.Settings.AlertRadiusKm} km" : ", whole area";

    public static string Away(GeoPoint from, GeoPoint to) =>
        $"{GeoMath.FormatDistance(from.DistanceTo(to))} {GeoMath.CompassPoint(from.BearingTo(to))}";

    public static string Ago(TimeSpan t) =>
        t < TimeSpan.FromMinutes(1.5) ? "just now" : t < TimeSpan.FromHours(1.5) ? $"{t.TotalMinutes:0} min ago" : t < TimeSpan.FromDays(2) ? $"{t.TotalHours:0} h ago" : $"{t.TotalDays:0} d ago";

    public static Color Color(AlertEntry e)
    {
        var s = e.Severity.ToLowerInvariant();
        return e.Category switch
        {
            AlertCategory.Evacuation => s == "order" ? System.Drawing.Color.FromArgb(0xE0, 0x31, 0x31) : System.Drawing.Color.FromArgb(0xF5, 0x9F, 0x00),
            AlertCategory.Weather => s == "red" ? System.Drawing.Color.FromArgb(0xE0, 0x31, 0x31) : s == "orange" ? System.Drawing.Color.FromArgb(0xFD, 0x7E, 0x14) : s == "yellow" ? System.Drawing.Color.FromArgb(0xFA, 0xB0, 0x05) : Brand.Muted,
            AlertCategory.Fire => s == "out" ? Brand.Muted : System.Drawing.Color.FromArgb(0xE8, 0x59, 0x0C),
            AlertCategory.Road => System.Drawing.Color.FromArgb(0xF7, 0x67, 0x07),
            _ => System.Drawing.Color.FromArgb(0x70, 0x48, 0xE8)
        };
    }

    public override void OnClosing()
    {
        _timer.Dispose();
        AppServices.Live.Changed -= OnChanged;
        AppServices.Aprs.MessagesChanged -= OnChanged;
        AppServices.Aprs.EmergencyHeard -= OnEmergency;
    }
}

/// <summary>One alert in full: what, how serious, where, how fresh, from which feed; show it on the map or get directions.</summary>
public sealed class AlertDetailsPanel : SidePanel
{
    public AlertDetailsPanel(Views.MapWindow map, AlertEntry e) : base(map, AlertList.Label(e.Category))
    {
        AddText(e.Title.Length > 0 ? e.Title : AlertList.Label(e.Category), FontRole.Heading);
        if (e.Severity.Length > 0)
            AddText($"{AlertList.Label(e.Category)} · {e.Severity}", FontRole.Bold, AlertsPanel.Color(e));
        var origin = map.MyPositionOrCenter;
        if (e.Inside)
            AddText("You are inside this area.", FontRole.Bold, Brand.Danger);
        else if (e.At is { } at)
            AddText($"{AlertsPanel.Away(origin, at)} from {(map.FixUsable ? "my position" : "the map centre")} (to the nearest edge)", FontRole.Bold);
        if (e.UpdatedUtc is { } u)
            AddText($"Updated {u.ToLocalTime():ddd d MMM HH:mm} ({AlertsPanel.Ago(DateTime.UtcNow - u)})", FontRole.Normal, Brand.Muted);
        if (e.Description.Length > 0)
            AddText(e.Description.Trim());
        if (e.Bulletin is { } b)
        {
            AddText($"APRS {b.To} from {b.From}, heard {b.TimeUtc.ToLocalTime():HH:mm}", FontRole.Bold);
            AddText(b.Point == null ? "The sender hasn't been heard with a position." : "Shown at the sender's last position.", FontRole.Normal, Brand.Muted);
        }

        if (e.Item is { } item)
            AddButton("Show on the map", ButtonStyle.Accent, () => map.ShowAlertArea(item.IsArea || item.Parts.Sum(p => p.Count) > 1 ? item.Bounds : null, e.At ?? item.Bounds.Center));
        else if (e.At is { } point)
            AddButton("Show on the map", ButtonStyle.Accent, () => map.ShowAlertArea(null, point));
        if (e.At is { } to && !e.Inside)
            AddButton("Directions to here", ButtonStyle.Secondary, () => Map.ShowPanel(new DirectionsPanel(Map, null, to, e.Title)));
        AddButtons(Btn("Copy for dispatch", ButtonStyle.Primary, () => Map.CopyText(DispatchText(e, origin), "Alert copied")),
                   Btn("Back to alerts", ButtonStyle.Secondary, () => Map.ShowPanel(new AlertsPanel(Map))));

        if (e.Feed is { } f)
        {
            AddText("Source", FontRole.Heading);
            var r = AppServices.Live.Results.GetValueOrDefault(f.Id);
            AddText(f.Name + (r != null ? $" · {LiveDataService.Label(r)}" : ""));
            if (f.Licence.Length > 0)
                AddText(f.Licence, FontRole.Normal, Brand.Muted);
            AddText("Live data can be late or incomplete: confirm with the agency or dispatch.", FontRole.Normal, Brand.Muted);
        }
        Refit();
    }

    private static string DispatchText(AlertEntry e, GeoPoint origin)
    {
        var lines = new List<string> { $"{AlertList.Label(e.Category).ToUpperInvariant()}{(e.Severity.Length > 0 ? $" ({e.Severity})" : "")}: {e.Title}" };
        if (e.At is { } at)
            lines.Add($"At {CoordinateFormat.Decimal(at.Lat, at.Lon)} (MGRS {CoordinateFormat.Mgrs(at.Lat, at.Lon)}), {(e.Inside ? "inside the area" : AlertsPanel.Away(origin, at))} from me");
        if (e.UpdatedUtc is { } u)
            lines.Add($"Updated {u.ToLocalTime():yyyy-MM-dd HH:mm}");
        if (e.Description.Length > 0)
            lines.Add(e.Description.Trim());
        lines.Add(e.Feed != null ? $"Source: {e.Feed.Name}" : e.Bulletin != null ? $"Source: APRS {e.Bulletin.To} from {e.Bulletin.From}" : "");
        return string.Join(Environment.NewLine, lines.Where(l => l.Length > 0));
    }
}
