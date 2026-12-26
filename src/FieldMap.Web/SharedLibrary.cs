using System.Security.Cryptography;
using System.Text.Json;
using FieldMap.Core.Build;
using FieldMap.Core.Data;
using FieldMap.Core.Overlays;
using FieldMap.Core.Radio;
using FieldMap.Core.Sample;
using FieldMap.Core.SharedData;

namespace FieldMap.Web;

/// <summary>
/// The files this server shares with Field Map on PCs (and uses itself): AED lists (placed with the server's address
/// search), the cell-coverage layer, the repeater list and event files. They live where MapBuilder and the PC app keep
/// them in the data folder, so files added with MapBuilder or copied in by hand are shared too. Uploads from the Manage
/// page are processed one at a time by <see cref="SharedJobs"/>.
/// </summary>
public sealed class SharedLibrary
{
    private readonly MapHost _host;
    private readonly WebOptions _options;
    private readonly EventFiles _events;
    private readonly Dictionary<string, (long Length, DateTime Stamp, string Hash)> _hashes = new();
    private (string Stamp, byte[] Json, int Count)? _repeaterCache;

    private readonly IHttpClientFactory? _http;

    public SharedLibrary(MapHost host, WebOptions options, EventFiles events, IHttpClientFactory? http = null)
    {
        _host = host;
        _options = options;
        _events = events;
        _http = http;
    }

    private RegionStore Store => _host.Store;
    public string AedDir => Path.Combine(Store.ImportsDir, "aed");
    public string NotPlacedDir => Path.Combine(Store.ImportsDir, "aed-not-placed");
    /// <summary>The coverage files uploaded so far; the layer is built from all of them together.</summary>
    public string CoverageSourcesDir => Path.Combine(Store.ImportsDir, CellCoverage.Folder, "sources");
    public string UploadsDir => Path.Combine(Store.Root, "cache", "uploads");

    // ------------------------------------------------------------------ what's shared

    public SharedManifest Manifest()
    {
        var items = new List<SharedItem>();
        foreach (var (path, source) in UpdateService.AedImports(Store))
        {
            var info = new FileInfo(path);
            items.Add(new SharedItem(SharedKinds.Aed, IdOf(info.Name), source, info.Name, info.Length, Hash(path), info.LastWriteTimeUtc,
                Plural(AedCount(path), "AED site")));
        }
        if (File.Exists(_host.CoveragePath))
        {
            var info = new FileInfo(_host.CoveragePath);
            var description = _host.Current.Coverage?.Metadata.GetValueOrDefault("description", "") ?? "";
            items.Add(new SharedItem(SharedKinds.Coverage, "coverage", "Cell coverage", CellCoverage.FileName, info.Length, Hash(_host.CoveragePath),
                info.LastWriteTimeUtc, description.Length > 0 ? description : "LTE / 5G coverage"));
        }
        if (RepeaterJson() is { Count: > 0 } r)
            items.Add(new SharedItem(SharedKinds.Repeaters, "repeaters", "Repeaters", "repeaters.json", r.Json.Length,
                Convert.ToHexString(SHA256.HashData(r.Json)).ToLowerInvariant(), File.GetLastWriteTimeUtc(_host.RepeatersPath), Plural(r.Count, "repeater")));
        foreach (var e in _events.List())
            items.Add(new SharedItem(SharedKinds.Events, e.Id, e.Name, e.File, e.Bytes, Hash(Path.Combine(_events.Folder, e.File)), e.ModifiedUtc, e.Summary));
        return new SharedManifest { Items = items, GeneratedUtc = DateTime.UtcNow };
    }

    /// <summary>The file to send for one shared item, or null.</summary>
    public IResult? Download(string kind, string id)
    {
        switch (kind)
        {
            case SharedKinds.Aed:
                var aed = UpdateService.AedImports(Store).Select(a => a.Path).FirstOrDefault(p => IdOf(Path.GetFileName(p)) == id);
                return aed == null ? null : Results.File(aed, "text/csv", Path.GetFileName(aed), enableRangeProcessing: true);
            case SharedKinds.Coverage when id == "coverage" && File.Exists(_host.CoveragePath):
                return Results.File(_host.CoveragePath, "application/octet-stream", CellCoverage.FileName, enableRangeProcessing: true);
            case SharedKinds.Repeaters when id == "repeaters" && RepeaterJson() is { } r:
                return Results.Bytes(r.Json, "application/json", "repeaters.json");
            case SharedKinds.Events:
                var e = _events.List().FirstOrDefault(x => x.Id == id);
                return e == null ? null : Results.File(Path.Combine(_events.Folder, e.File), "application/octet-stream", e.File, enableRangeProcessing: true);
            default:
                return null;
        }
    }

    /// <summary>Details for the Manage page.</summary>
    public object AdminView()
    {
        var notPlaced = Directory.Exists(NotPlacedDir) ? Directory.GetFiles(NotPlacedDir, "*.csv") : Array.Empty<string>();
        var catalog = RegionCatalog.LoadOrDefault(_options.Catalog);
        var service = new UpdateService(Store);
        return new
        {
            aed = UpdateService.AedImports(Store).Select(a =>
            {
                var info = new FileInfo(a.Path);
                var list = notPlaced.FirstOrDefault(n => Path.GetFileName(n).Equals(Path.GetFileNameWithoutExtension(a.Path) + "-not-placed.csv", StringComparison.OrdinalIgnoreCase));
                return new
                {
                    id = IdOf(info.Name), name = a.SourceName, file = info.Name, sites = AedCount(a.Path), updated = info.LastWriteTimeUtc,
                    notPlaced = list == null ? 0 : AedCount(list), notPlacedFile = list == null ? null : Path.GetFileName(list)
                };
            }),
            coverage = new
            {
                built = File.Exists(_host.CoveragePath),
                description = _host.Current.Coverage?.Metadata.GetValueOrDefault("description", ""),
                bytes = File.Exists(_host.CoveragePath) ? new FileInfo(_host.CoveragePath).Length : 0,
                updated = File.Exists(_host.CoveragePath) ? File.GetLastWriteTimeUtc(_host.CoveragePath) : (DateTime?)null,
                sources = CoverageSources().Select(f => new { id = IdOf(Path.GetFileName(f)), file = Path.GetFileName(f), bytes = new FileInfo(f).Length, updated = File.GetLastWriteTimeUtc(f) })
            },
            repeaters = RepeaterGroups().Select(g => new { id = IdOf(g.Key), name = g.Key.Length > 0 ? g.Key : "(added by hand)", count = g.Count(), kinds = string.Join(", ", g.Select(r => Repeater.SourceLabel(r.Source)).Distinct()) }),
            events = _events.List().Select(e => new { id = e.Id, name = e.Name, file = e.File, summary = e.Summary, bytes = e.Bytes, updated = e.ModifiedUtc }),
            regions = Store.InstalledRegions().Select(id => new
            {
                id,
                name = Store.CurrentManifest(id)?.RegionName ?? id,
                canRebuild = id == SampleRegion.RegionId || (catalog.Find(id) is { } def && service.CachedSources(def) != null)
            })
        };
    }

    private IEnumerable<IGrouping<string, Repeater>> RepeaterGroups()
    {
        if (!File.Exists(_host.RepeatersPath))
            return Enumerable.Empty<IGrouping<string, Repeater>>();
        return new RepeaterStore(_host.RepeatersPath).All.Where(r => r.Source != RepeaterSource.RepeaterBook).GroupBy(r => r.SourceName).OrderBy(g => g.Key).ToList();
    }

    public string[] CoverageSources() =>
        Directory.Exists(CoverageSourcesDir) ? Directory.GetFiles(CoverageSourcesDir).Where(f => !f.EndsWith(".part", StringComparison.Ordinal)).OrderBy(f => f).ToArray() : Array.Empty<string>();

    /// <summary>The server's repeaters without RepeaterBook entries (its terms don't allow passing them on).</summary>
    private (byte[] Json, int Count)? RepeaterJson()
    {
        if (!File.Exists(_host.RepeatersPath))
            return null;
        var info = new FileInfo(_host.RepeatersPath);
        var stamp = info.Length + "@" + info.LastWriteTimeUtc.Ticks;
        lock (_hashes)
            if (_repeaterCache is { } c && c.Stamp == stamp)
                return (c.Json, c.Count);
        var list = new RepeaterStore(_host.RepeatersPath).All.Where(r => r.Source != RepeaterSource.RepeaterBook).ToList();
        var json = JsonSerializer.SerializeToUtf8Bytes(list);
        lock (_hashes)
            _repeaterCache = (stamp, json, list.Count);
        return (json, list.Count);
    }

    private string Hash(string path)
    {
        var info = new FileInfo(path);
        lock (_hashes)
            if (_hashes.TryGetValue(path, out var h) && h.Length == info.Length && h.Stamp == info.LastWriteTimeUtc)
                return h.Hash;
        using var s = File.OpenRead(path);
        var hash = Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
        lock (_hashes)
            _hashes[path] = (info.Length, info.LastWriteTimeUtc, hash);
        return hash;
    }

    private static int AedCount(string path)
    {
        try
        {
            return Math.Max(0, Shared.Core.Csv.Parse(File.ReadAllText(path)).Count(r => r.Any(c => c.Length > 0)) - 1);
        }
        catch (IOException)
        {
            return 0;
        }
    }

    public static string Plural(int n, string one) => $"{n:N0} {one}{(n == 1 ? "" : "s")}";

    public static string IdOf(string name) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(name.ToLowerInvariant())))[..12].ToLowerInvariant();

    public static string SafeFileName(string name)
    {
        name = Path.GetFileName(name ?? "").Trim();
        var safe = string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' or ' ' or '(' or ')' ? c : '_')).Trim('.', ' ');
        return safe.Length == 0 ? "file" : safe.Length > 120 ? safe[..120] : safe;
    }

    // ------------------------------------------------------------------ processing uploads (run by SharedJobs)

    public static readonly string[] AedExtensions = { ".csv", ".xlsx", ".geojson", ".json", ".kml", ".kmz", ".gpx" };
    public static readonly string[] CoverageExtensions = { ".kml", ".kmz", ".geojson", ".json" };
    public static readonly string[] RepeaterExtensions = { ".csv", ".txt", ".json" };

    /// <summary>Checks the file type before the upload starts. Returns the problem, or null.</summary>
    public static string? CheckType(string kind, string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return kind switch
        {
            SharedKinds.Aed when !AedExtensions.Contains(ext) => "AED lists can be CSV, Excel (.xlsx), GeoJSON, KML, KMZ or GPX.",
            SharedKinds.Coverage when !CoverageExtensions.Contains(ext) => "Coverage files can be KML, KMZ or GeoJSON.",
            SharedKinds.Repeaters when !RepeaterExtensions.Contains(ext) => "Repeater lists can be CSV or Field Map's repeaters.json.",
            SharedKinds.Events when !MapFileImporter.CanRead(fileName) => "Event files can be KML, KMZ, GPX, GeoJSON or CSV.",
            _ when !SharedKinds.All.Contains(kind) => "Unknown kind of file.",
            _ => null
        };
    }

    public void ImportAed(string file, string originalName, string? sourceName, Action<string> log, CancellationToken cancel)
    {
        var name = Path.GetFileNameWithoutExtension(originalName);
        var source = string.IsNullOrWhiteSpace(sourceName) ? name : sourceName.Trim();
        var rows = AedFile.Read(file, source);
        if (rows.Count == 0)
            throw new InvalidDataException("No AED sites found. The list needs a name or address column, and latitude/longitude columns or street addresses.");
        var snapshot = _host.Current;
        log($"{rows.Count:N0} AED sites in {originalName} ({rows.Sum(r => r.Count ?? 1):N0} AEDs). Placing the ones listed by address…");
        var report = AedFile.Locate(rows, snapshot.HasData ? q => snapshot.Search.Search(q, null, 8) : null);
        cancel.ThrowIfCancellationRequested();
        log($"{report.Given:N0} with coordinates" + (report.FromText > 0 ? $", {report.FromText:N0} from coordinates written in the list" : "") +
            (report.ByAddress > 0 ? $", {report.ByAddress:N0} placed by street address (approximate, shown as such)" : "") +
            (report.NotPlaced > 0 ? $", {report.NotPlaced:N0} not found in the map data" : "") + ".");
        if (report.NotPlaced > 0 && _options.OnlineAddressLookup && _http != null)
        {
            log("Looking the rest up online (BC Address Geocoder, City of Calgary open data)…");
            var client = _http.CreateClient("geocode");
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("FieldMapWeb/1.0 (+https://github.com/DRHaupt/incident-report)");
            var online = new AedOnlineLocator(client).LocateAsync(rows, cancel).GetAwaiter().GetResult();
            if (online.Bc + online.Calgary > 0)
                log($"Placed online: " + string.Join(", ", new[] { online.Bc > 0 ? $"{online.Bc:N0} with the BC Address Geocoder" : null, online.Calgary > 0 ? $"{online.Calgary:N0} from City of Calgary open data" : null }.Where(x => x != null)) + ".");
            else if (online.Tried > 0 && online.Problem == null)
                log("None of them could be placed online with confidence.");
            if (online.Problem != null)
                log($"The online lookup stopped: {online.Problem} (does the server have internet?).");
        }
        var placed = rows.Where(r => r.HasPosition).ToList();
        var notPlaced = rows.Where(r => !r.HasPosition).ToList();
        if (notPlaced.Count > 0)
            log($"{Plural(notPlaced.Count, "site")} could not be placed" + (snapshot.HasData ? " (address not found, or no house number)." : " (no map data installed to look addresses up)."));
        if (placed.Count == 0)
            throw new InvalidDataException("Nothing could be placed on the map; nothing was imported.");
        var safe = string.Concat(SafeFileName(name).Select(c => c == ' ' ? '_' : c));
        var temp = Path.Combine(Path.GetTempPath(), "fieldmap-web-aed-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(temp);
        try
        {
            var csv = Path.Combine(temp, safe + ".csv");
            AedFile.WriteCsv(csv, placed, DateTime.UtcNow);
            UpdateService.AddAedImport(Store, csv, source);
        }
        finally
        {
            Directory.Delete(temp, true);
        }
        var list = Path.Combine(NotPlacedDir, safe + "-not-placed.csv");
        if (notPlaced.Count > 0)
        {
            Directory.CreateDirectory(NotPlacedDir);
            AedFile.WriteCsv(list, notPlaced, DateTime.UtcNow);
            log($"{Plural(notPlaced.Count, "site")} without a position can be downloaded from the AED list for checking: add latitude/longitude and upload that file again.");
        }
        else if (File.Exists(list))
            File.Delete(list);
        log($"Stored {Plural(placed.Count, "site")} as \"{source}\". PCs get them at their next check; phones after Rebuild map data or the next nightly update.");
    }

    public void ImportCoverage(string file, string originalName, Action<string> log, CancellationToken cancel)
    {
        Directory.CreateDirectory(CoverageSourcesDir);
        var dest = Path.Combine(CoverageSourcesDir, SafeFileName(originalName));
        File.Move(file, dest, overwrite: true);
        log($"Saved {Path.GetFileName(dest)}. Building the coverage layer from {CoverageSources().Length} file(s)…");
        RebuildCoverage(log, cancel);
    }

    public void RebuildCoverage(Action<string> log, CancellationToken cancel)
    {
        var sources = CoverageSources();
        if (sources.Length == 0)
        {
            if (File.Exists(_host.CoveragePath))
                File.Delete(_host.CoveragePath);
            log("No coverage files left: the coverage layer was removed.");
            _host.Reload();
            return;
        }
        var bounds = Store.InstalledRegions().Select(Store.CurrentManifest).OfType<RegionManifest>()
            .Select(m => new GeoBounds(m.MinLat, m.MinLon, m.MaxLat, m.MaxLon))
            .Aggregate(GeoBounds.Empty, (a, b) => a.Include(b));
        Directory.CreateDirectory(Path.GetDirectoryName(_host.CoveragePath)!);
        var temp = _host.CoveragePath + ".building";
        var last = -1;
        var summary = CellCoverage.Build(sources, temp, bounds.IsEmpty ? null : bounds, new Progress<double>(f =>
        {
            var pct = (int)(f * 10) * 10;
            if (pct != Interlocked.Exchange(ref last, pct))
                log($"Building coverage… {pct}%");
        }), cancel);
        File.Move(temp, _host.CoveragePath, overwrite: true);
        log($"Cell coverage: {summary.Areas:N0} areas ({summary.Description}), {summary.Tiles:N0} tiles" + (bounds.IsEmpty ? " (no region installed, so nothing was clipped)." : ", clipped to the installed regions."));
        foreach (var w in summary.Warnings.Take(10))
            log(w);
        _host.Reload();
    }

    public void ImportRepeaters(string file, string originalName, RepeaterSource kind, Action<string> log)
    {
        var name = SafeFileName(originalName);
        var warnings = new List<string>();
        List<Repeater> list;
        if (originalName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
        {
            // Field Map's own repeaters.json (copied from a PC). RepeaterBook entries are left out.
            // Read with the PC's own store, so its file layout ({"items": [...]}, camelCase names) is understood.
            List<Repeater> all;
            try { all = new RepeaterStore(file).All.ToList(); }
            catch (Exception ex) when (ex is JsonException or NotSupportedException) { throw new InvalidDataException("The file isn't a Field Map repeaters.json."); }
            if (all.Count == 0)
                throw new InvalidDataException("No repeaters in this file. Upload repeaters.json from Field Map on a PC, or a CSV.");
            var rb = all.Count(r => r.Source == RepeaterSource.RepeaterBook);
            list = all.Where(r => r.Source != RepeaterSource.RepeaterBook).ToList();
            if (rb > 0)
                log($"{rb:N0} RepeaterBook entries were left out: RepeaterBook's terms don't allow sharing them. Each PC imports its own.");
        }
        else
        {
            var header = (File.ReadLines(file).FirstOrDefault() ?? "").ToLowerInvariant();
            if (header.Contains("uplink tone") || header.Contains("rtonefreq"))
                throw new InvalidDataException("This looks like a RepeaterBook export. RepeaterBook's terms don't allow sharing it from a server: import it on each PC instead (Field Map → Repeaters → RepeaterBook file).");
            var snapshot = _host.Current;
            Func<string, (GeoPoint, string)?>? locate = snapshot.HasData
                ? RepeaterImport.PlaceLocator(snapshot.Search.LoadPlaces().OrderBy(p => p.Rank).Select(p => (p.Name, new GeoPoint(p.Lat, p.Lon))))
                : null;
            list = RepeaterImport.ReadCsv(file, locate, warnings);
            foreach (var r in list)
                r.Source = kind;
        }
        if (list.Count == 0)
            throw new InvalidDataException("No repeaters found in the file." + (warnings.Count > 0 ? " " + warnings[0] : ""));
        foreach (var r in list)
            r.SourceName = name;
        var store = new RepeaterStore(_host.RepeatersPath);
        if (store.LoadError != null)
            throw new IOException(store.LoadError);
        store.ReplaceById(store.All.Where(r => string.Equals(r.SourceName, name, StringComparison.OrdinalIgnoreCase)).Select(r => r.Id).ToList(), list);
        log($"{list.Count:N0} repeaters from {name} ({string.Join(", ", list.GroupBy(r => r.Source).Select(g => $"{g.Count():N0} {Repeater.SourceLabel(g.Key).ToLowerInvariant()}"))}). Uploading the same file name again replaces them.");
        foreach (var w in warnings.Take(5))
            log(w);
        _host.Reload();
    }

    public void ImportEvent(string file, string originalName, Action<string> log)
    {
        var content = MapFileImporter.LoadLarge(file, 400_000);
        if (content.Features.Count == 0)
            throw new InvalidDataException("No points, lines or areas found in the file.");
        Directory.CreateDirectory(_events.Folder);
        var dest = Path.Combine(_events.Folder, SafeFileName(originalName));
        File.Move(file, dest, overwrite: true);
        log($"{(content.Name.Length > 0 ? content.Name : Path.GetFileName(dest))}: {content.Summary}. Phones and PCs see it at their next refresh.");
    }

    /// <summary>Removes one shared item (or one coverage source / repeater list). Returns false when not found.</summary>
    public bool Remove(string kind, string id, Action<string> log, CancellationToken cancel)
    {
        switch (kind)
        {
            case SharedKinds.Aed:
                var aed = UpdateService.AedImports(Store).Select(a => a.Path).FirstOrDefault(p => IdOf(Path.GetFileName(p)) == id);
                if (aed == null)
                    return false;
                File.Delete(aed);
                if (File.Exists(aed + ".source.txt"))
                    File.Delete(aed + ".source.txt");
                var list = Path.Combine(NotPlacedDir, Path.GetFileNameWithoutExtension(aed) + "-not-placed.csv");
                if (File.Exists(list))
                    File.Delete(list);
                log($"Removed {Path.GetFileName(aed)}. Phones stop showing it after the next rebuild; PCs remove it at their next check.");
                return true;
            case "coverage-source":
                var src = CoverageSources().FirstOrDefault(f => IdOf(Path.GetFileName(f)) == id);
                if (src == null)
                    return false;
                File.Delete(src);
                log($"Removed {Path.GetFileName(src)}.");
                RebuildCoverage(log, cancel);
                return true;
            case SharedKinds.Coverage:
                foreach (var f in CoverageSources())
                    File.Delete(f);
                if (File.Exists(_host.CoveragePath))
                    File.Delete(_host.CoveragePath);
                _host.Reload();
                log("Removed the cell coverage layer and its files.");
                return true;
            case SharedKinds.Repeaters:
                var store = new RepeaterStore(_host.RepeatersPath);
                var ids = store.All.Where(r => r.Source != RepeaterSource.RepeaterBook && IdOf(r.SourceName) == id).Select(r => r.Id).ToList();
                if (ids.Count == 0)
                    return false;
                store.ReplaceById(ids, Array.Empty<Repeater>());
                _host.Reload();
                log($"Removed {ids.Count:N0} repeaters.");
                return true;
            case SharedKinds.Events:
                var e = _events.List().FirstOrDefault(x => x.Id == id);
                if (e == null)
                    return false;
                File.Delete(Path.Combine(_events.Folder, e.File));
                log($"Removed {e.File}.");
                return true;
            default:
                return false;
        }
    }

    /// <summary>Rebuilds the installed regions from the downloads already on the server, so AED changes reach the phones.</summary>
    public bool Rebuild(Action<string> log, CancellationToken cancel)
    {
        var service = new UpdateService(Store);
        var catalog = RegionCatalog.LoadOrDefault(_options.Catalog);
        var ok = true;
        var any = false;
        foreach (var id in Store.InstalledRegions().ToList())
        {
            var lastStage = "";
            var progress = new Progress<(string Stage, double Fraction)>(p =>
            {
                if (p.Stage != lastStage)
                {
                    lastStage = p.Stage;
                    log($"{id}: {p.Stage}");
                }
            });
            UpdateResult r;
            if (id == SampleRegion.RegionId)
                r = service.InstallSample(progress, cancel);
            else if (catalog.Find(id) is { } def && service.CachedSources(def) is { } files)
                r = service.BuildAndPublish(def, files, progress, cancel);
            else
            {
                log($"{id}: the downloaded sources aren't on this server; the nightly update (MapBuilder update) will merge the AEDs.");
                continue;
            }
            any = true;
            log($"{id}: {r.Message}");
            ok &= r.Success;
        }
        if (any)
            _host.Reload();
        return ok;
    }
}

/// <summary>Runs Manage-page work (imports, removals, rebuilds) one at a time in the background, keeping a short log.</summary>
public sealed class SharedJobs
{
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly List<Job> _jobs = new();
    private readonly ILogger<SharedJobs> _log;
    private int _next;

    public SharedJobs(ILogger<SharedJobs> log) => _log = log;

    public sealed class Job
    {
        public int Id { get; init; }
        public required string Title { get; init; }
        public string State { get; set; } = "queued";
        public List<string> Log { get; } = new();
        public DateTime QueuedUtc { get; init; } = DateTime.UtcNow;
        public DateTime? FinishedUtc { get; set; }
    }

    public int Enqueue(string title, Action<Action<string>, CancellationToken> work)
    {
        var job = new Job { Id = Interlocked.Increment(ref _next), Title = title };
        lock (_jobs)
        {
            _jobs.Add(job);
            if (_jobs.Count > 20)
                _jobs.RemoveAll(j => j.FinishedUtc != null && _jobs.IndexOf(j) < _jobs.Count - 20);
        }
        _ = Task.Run(async () =>
        {
            await _one.WaitAsync();
            try
            {
                lock (_jobs)
                    job.State = "running";
                void Log(string line)
                {
                    lock (_jobs)
                        job.Log.Add(line);
                }
                work(Log, CancellationToken.None);
                lock (_jobs)
                    job.State = "done";
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Shared-file job {Title} failed", title);
                lock (_jobs)
                {
                    job.Log.Add(ex is InvalidDataException or IOException or FormatException or JsonException or System.Xml.XmlException or UnauthorizedAccessException
                        ? ex.Message
                        : "Failed: " + ex.Message);
                    job.State = "failed";
                }
            }
            finally
            {
                lock (_jobs)
                    job.FinishedUtc = DateTime.UtcNow;
                _one.Release();
            }
        });
        return job.Id;
    }

    public object Snapshot()
    {
        lock (_jobs)
            return _jobs.OrderByDescending(j => j.Id).Take(10).Select(j => new { id = j.Id, title = j.Title, state = j.State, log = j.Log.ToList(), queued = j.QueuedUtc, finished = j.FinishedUtc }).ToList();
    }

    public bool Busy
    {
        get
        {
            lock (_jobs)
                return _jobs.Any(j => j.State is "queued" or "running");
        }
    }
}
