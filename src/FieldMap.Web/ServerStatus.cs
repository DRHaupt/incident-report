using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;

namespace FieldMap.Web;

/// <summary>
/// The last warnings and errors the server logged, kept in memory for the Manage page's status panel (so finding out
/// why something failed doesn't need an SSH session and journalctl).
/// </summary>
public sealed class RecentProblems : ILoggerProvider
{
    public const int Keep = 60;

    public sealed record Entry(DateTime TimeUtc, string Level, string Source, string Message);

    private readonly ConcurrentQueue<Entry> _entries = new();

    public IReadOnlyList<Entry> Snapshot() => _entries.Reverse().ToList();

    public void Add(Entry e)
    {
        _entries.Enqueue(e);
        while (_entries.Count > Keep && _entries.TryDequeue(out _)) { }
    }

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose() { }

    private sealed class Logger(RecentProblems owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;
            var message = formatter(state, exception);
            if (exception != null && !message.Contains(exception.Message, StringComparison.Ordinal))
                message += $" ({exception.GetType().Name}: {exception.Message})";
            if (message.Length > 400)
                message = message[..397] + "…";
            // "FieldMap.Web.LiveHub" → "LiveHub"; framework categories keep their last part too.
            var source = category[(category.LastIndexOf('.') + 1)..];
            owner.Add(new Entry(DateTime.UtcNow, logLevel >= LogLevel.Error ? "error" : "warning", source, message));
        }
    }
}

/// <summary>Reads the weekly map update's last run and next run from systemd (where the server runs under it).</summary>
public sealed class UpdateTimerStatus
{
    public const string Service = "fieldmap-update.service";
    public const string Timer = "fieldmap-update.timer";

    public sealed record Info(bool Known, DateTime? LastStartUtc, DateTime? LastEndUtc, string? Result, bool Running, DateTime? NextUtc, string? Problem);

    private Info? _cached;
    private DateTime _cachedAt;
    private readonly object _lock = new();

    /// <summary>Overridable for tests: runs <c>systemctl show</c> and returns its output, or null when that isn't possible.</summary>
    public Func<string, string?> Show { get; set; } = RunSystemctlShow;

    public Info Get()
    {
        lock (_lock)
        {
            if (_cached != null && DateTime.UtcNow - _cachedAt < TimeSpan.FromSeconds(60))
                return _cached;
            _cached = Read();
            _cachedAt = DateTime.UtcNow;
            return _cached;
        }
    }

    private Info Read()
    {
        var service = Show($"{Service} --property=Result,ActiveState,ExecMainStartTimestamp,ExecMainExitTimestamp,LoadState");
        if (service == null)
            return new Info(false, null, null, null, false, null, "systemd isn't available here");
        var s = Parse(service);
        if (s.GetValueOrDefault("LoadState") is "not-found" or null)
            return new Info(false, null, null, null, false, null, "the update timer isn't installed (deploy/install.sh sets it up)");
        var timer = Parse(Show($"{Timer} --property=NextElapseUSecRealtime,ActiveState") ?? "");
        var start = Time(s.GetValueOrDefault("ExecMainStartTimestamp"));
        var end = Time(s.GetValueOrDefault("ExecMainExitTimestamp"));
        var running = s.GetValueOrDefault("ActiveState") is "activating" or "active";
        var next = timer.GetValueOrDefault("ActiveState") == "active" ? Time(timer.GetValueOrDefault("NextElapseUSecRealtime")) : null;
        return new Info(true, start, end, start == null ? null : s.GetValueOrDefault("Result"), running, next,
            timer.GetValueOrDefault("ActiveState") is "active" ? null : "the update timer is not enabled (sudo systemctl enable --now fieldmap-update.timer)");
    }

    internal static Dictionary<string, string> Parse(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.Split('=', 2)).Where(p => p.Length == 2).ToDictionary(p => p[0], p => p[1]);

    /// <summary>"Sun 2026-12-20 11:47:12 UTC" (from --timestamp=utc) → UTC time; "" or "n/a" → null.</summary>
    internal static DateTime? Time(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value == "n/a")
            return null;
        var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var date = parts.FirstOrDefault(p => p.Length == 10 && p[4] == '-');
        var time = parts.FirstOrDefault(p => p.Length == 8 && p[2] == ':');
        if (date == null || time == null || !DateTime.TryParseExact($"{date} {time}", "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t))
            return null;
        // With --timestamp=utc the zone is UTC; older systemd ignores the option and prints local time.
        return parts.Last() == "UTC" ? DateTime.SpecifyKind(t, DateTimeKind.Utc) : DateTime.SpecifyKind(t, DateTimeKind.Local).ToUniversalTime();
    }

    private static string? RunSystemctlShow(string args)
    {
        if (!OperatingSystem.IsLinux() || !Directory.Exists("/run/systemd/system"))
            return null;
        foreach (var extra in new[] { " --timestamp=utc", "" })
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo("systemctl", "show " + args + extra)
                {
                    RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false
                });
                if (p == null)
                    return null;
                var output = p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(5000))
                {
                    p.Kill();
                    return null;
                }
                if (p.ExitCode == 0)
                    return output;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
            {
                return null;
            }
        }
        return null;
    }
}

/// <summary>
/// Everything the Manage page's status panel shows: is the server healthy, is the map data current, did the weekly
/// update work, are the live feeds and APRS-IS working, how much disk is left, and the latest warnings. Each part has
/// a level: ok, warn, bad, or off (turned off / not applicable).
/// </summary>
public static class ServerStatus
{
    private static readonly DateTime Started = DateTime.UtcNow;

    public static object Build(MapHost host, LiveHub live, AprsHub aprs, WebOptions options, UpdateTimerStatus timer, RecentProblems problems, Func<string, (long Free, long Total)?>? disk = null)
    {
        var now = DateTime.UtcNow;
        var parts = new List<Part>();

        // Server
        var version = Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "?";
        parts.Add(new Part("server", "Server", "ok", $"Version {version}, running for {Span(now - Started)}",
            $"Memory {Process.GetCurrentProcess().WorkingSet64 / 1_000_000:N0} MB"));

        // Disk
        var d = (disk ?? Disk)(options.DataDir);
        if (d is { } free)
        {
            var pct = free.Total > 0 ? 100.0 * free.Free / free.Total : 0;
            var level = free.Free < 2e9 || pct < 5 ? "bad" : free.Free < 10e9 || pct < 15 ? "warn" : "ok";
            parts.Add(new Part("disk", "Disk space", level, $"{Gb(free.Free)} free of {Gb(free.Total)} ({pct:0}%)",
                level == "ok" ? options.DataDir : $"{options.DataDir}: map updates need room for a second copy of the largest region while they build."));
        }
        else
            parts.Add(new Part("disk", "Disk space", "off", "Couldn't read the disk size", options.DataDir));

        // Map data
        var regions = host.Current.Regions.Where(r => !r.Manifest.IsSample).ToList();
        if (regions.Count == 0)
            parts.Add(new Part("maps", "Map data", "bad", "No map region installed", "Install one with MapBuilder (see docs/FIELDMAP-WEB.md)."));
        else
        {
            var oldest = regions.Min(r => r.Manifest.BuiltUtc);
            var age = now - oldest;
            parts.Add(new Part("maps", "Map data", age > TimeSpan.FromDays(21) ? "warn" : "ok",
                string.Join(", ", regions.Select(r => $"{r.Manifest.RegionName} built {Ago(now - r.Manifest.BuiltUtc)}")),
                age > TimeSpan.FromDays(21) ? "Older than three weeks: the weekly update may not be running." : $"Version {string.Join(", ", regions.Select(r => r.Manifest.Version))}"));
        }

        // Weekly update
        var t = timer.Get();
        if (!t.Known)
            parts.Add(new Part("update", "Weekly map update", "off", "Not known", t.Problem ?? ""));
        else
        {
            string level, text;
            if (t.Running) (level, text) = ("ok", $"Running now (started {Ago(now - (t.LastStartUtc ?? now))})");
            else if (t.LastStartUtc == null) (level, text) = ("warn", "Hasn't run yet");
            else if (t.Result == "success") (level, text) = (now - t.LastStartUtc.Value > TimeSpan.FromDays(9) ? "warn" : "ok", $"Last run {Ago(now - t.LastStartUtc.Value)}, worked");
            else (level, text) = ("bad", $"Last run {Ago(now - t.LastStartUtc.Value)} failed ({t.Result}). See: journalctl -u {UpdateTimerStatus.Service}");
            if (t.Problem != null && level == "ok") level = "warn";
            parts.Add(new Part("update", "Weekly map update", level, text,
                t.Problem ?? (t.NextUtc is { } next ? $"Next run {next.ToLocalTime():ddd d MMM HH:mm}" : "")));
        }

        // Live feeds
        var feeds = new List<Feed>();
        if (!live.Enabled)
            parts.Add(new Part("live", "Live hazards", "off", "Turned off (\"Live\": { \"Enabled\": false })", ""));
        else
        {
            var results = live.Results();
            foreach (var f in live.Feeds)
            {
                var r = results.GetValueOrDefault(f.Id);
                string level, text;
                if (f.NeedsKey && string.IsNullOrWhiteSpace(f.Key)) (level, text) = ("off", $"Needs a key: \"Live\": {{ \"Keys\": {{ \"{f.Id}\": \"…\" }} }} in the server settings");
                else if (r == null || (r.Error != null && r.FetchedUtc == default)) (level, text) = ("bad", r?.Error ?? "not fetched yet");
                else if (r.Error != null) (level, text) = (now - r.FetchedUtc > TimeSpan.FromMinutes(Math.Max(30, f.RefreshMinutes * 3)) ? "bad" : "warn", $"{r.Error} – showing the copy from {Ago(now - r.FetchedUtc)}");
                else (level, text) = ("ok", $"{r.Items.Count:N0} items, updated {Ago(now - r.FetchedUtc)}");
                feeds.Add(new Feed(f.Id, f.Name, level, text));
            }
            feeds = feeds.OrderBy(x => x.Level == "off").ToList();
            var bad = feeds.Count(x => x.Level == "bad");
            var warn = feeds.Count(x => x.Level == "warn");
            parts.Add(new Part("live", "Live hazards", bad > 0 ? "bad" : warn > 0 ? "warn" : feeds.All(x => x.Level == "off") ? "off" : "ok",
                feeds.Count == 0 ? "No feeds in the catalogue" : bad + warn == 0 ? $"All {feeds.Count(x => x.Level != "off")} feeds working" : $"{bad + warn} of {feeds.Count(x => x.Level != "off")} feeds have a problem",
                ""));
        }

        // APRS
        if (!aprs.Enabled)
            parts.Add(new Part("aprs", "APRS-IS", "off", "Turned off", "\"AprsIs\": { \"Enabled\": true } in the server settings turns it on."));
        else
        {
            var connected = aprs.State == Core.Aprs.AprsLinkState.Connected;
            var quiet = connected && aprs.LastPacketUtc is { } lp && now - lp > TimeSpan.FromMinutes(30);
            parts.Add(new Part("aprs", "APRS-IS", !connected ? "bad" : quiet ? "warn" : "ok", aprs.StatusText,
                $"{aprs.PacketCount:N0} packets" + (aprs.LastPacketUtc is { } last ? $", last {Ago(now - last)}" : "") + (quiet ? " – nothing heard for 30 minutes" : "")));
        }

        var recent = problems.Snapshot();
        var day = recent.Count(p => now - p.TimeUtc < TimeSpan.FromDays(1));
        parts.Add(new Part("log", "Warnings and errors", recent.Any(p => p.Level == "error" && now - p.TimeUtc < TimeSpan.FromHours(6)) ? "bad" : day > 0 ? "warn" : "ok",
            day == 0 ? "None in the last 24 hours" : $"{day} in the last 24 hours", "Since the server started; the newest are listed below."));

        var levels = parts.Select(p => p.Level).ToList();
        return new
        {
            checkedUtc = now,
            overall = levels.Contains("bad") ? "bad" : levels.Contains("warn") ? "warn" : "ok",
            parts = parts.Select(p => new { id = p.Id, name = p.Name, level = p.Level, text = p.Text, detail = p.Detail }),
            feeds = feeds.Select(f => new { id = f.Id, name = f.Name, level = f.Level, text = f.Text }),
            problems = recent.Take(20).Select(p => new { time = p.TimeUtc, level = p.Level, source = p.Source, message = p.Message })
        };
    }

    public sealed record Part(string Id, string Name, string Level, string Text, string Detail);

    public sealed record Feed(string Id, string Name, string Level, string Text);

    private static (long Free, long Total)? Disk(string path)
    {
        try
        {
            var dir = Directory.Exists(path) ? path : Path.GetPathRoot(Path.GetFullPath(path)) ?? "/";
            var drive = new DriveInfo(dir);
            return (drive.AvailableFreeSpace, drive.TotalSize);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string Gb(long bytes) => bytes >= 1e12 ? $"{bytes / 1e12:0.0} TB" : $"{bytes / 1e9:0.0} GB";

    internal static string Ago(TimeSpan t) =>
        t < TimeSpan.FromMinutes(1.5) ? "just now" : t < TimeSpan.FromHours(1.5) ? $"{t.TotalMinutes:0} min ago" : t < TimeSpan.FromDays(2) ? $"{t.TotalHours:0} h ago" : $"{t.TotalDays:0} days ago";

    private static string Span(TimeSpan t) =>
        t < TimeSpan.FromHours(1) ? $"{Math.Max(1, (int)t.TotalMinutes)} min" : t < TimeSpan.FromDays(2) ? $"{t.TotalHours:0} h" : $"{t.TotalDays:0} days";

    public static void Map(WebApplication app) =>
        app.MapGet("/api/admin/health", (HttpContext http, AdminGate admin, MapHost host, LiveHub live, AprsHub aprs, WebOptions options, UpdateTimerStatus timer, RecentProblems problems) =>
            admin.IsAdmin(http) ? Results.Json(Build(host, live, aprs, options, timer, problems)) : Results.Json(new { error = "admin" }, statusCode: 403));
}
