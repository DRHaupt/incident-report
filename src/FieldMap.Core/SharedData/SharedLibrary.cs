using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using FieldMap.Core.Data;
using FieldMap.Core.Overlays;
using FieldMap.Core.Radio;
using Shared.Core;

namespace FieldMap.Core.SharedData;

/// <summary>What the shared data server holds, by kind.</summary>
public static class SharedKinds
{
    /// <summary>AED registries, already placed on the map by the server (CSV every build merges).</summary>
    public const string Aed = "aed";
    /// <summary>The built cell-coverage layer (MBTiles), clipped to the server's regions.</summary>
    public const string Coverage = "coverage";
    /// <summary>The server's repeater list (never RepeaterBook entries), as Field Map repeater JSON.</summary>
    public const string Repeaters = "repeaters";
    /// <summary>Event files (KML, KMZ, GPX, GeoJSON, CSV) every phone and PC sees.</summary>
    public const string Events = "events";

    public static readonly string[] All = { Aed, Coverage, Repeaters, Events };

    public static string Label(string kind) => kind switch
    {
        Aed => "AED lists",
        Coverage => "Cell coverage",
        Repeaters => "Repeaters",
        Events => "Event files",
        _ => kind
    };
}

/// <summary>One file the server offers. <see cref="Sha256"/> changes whenever the content does.</summary>
public sealed record SharedItem(string Kind, string Id, string Name, string FileName, long Bytes, string Sha256, DateTime UpdatedUtc, string Summary);

/// <summary>The list GET /api/shared returns.</summary>
public sealed class SharedManifest
{
    public List<SharedItem> Items { get; set; } = new();
    public DateTime GeneratedUtc { get; set; }
}

/// <summary>What this PC took from the server last time, so changes and removals can be applied.</summary>
public sealed class SharedSyncState
{
    public string Server { get; set; } = "";
    /// <summary>Kind/id → content hash as last applied.</summary>
    public Dictionary<string, string> Applied { get; set; } = new();
    /// <summary>Event file id → the layer it became here.</summary>
    public Dictionary<string, Guid> EventLayers { get; set; } = new();
    /// <summary>Ids of the repeaters taken from the server (replaced or removed on the next change).</summary>
    public List<string> RepeaterIds { get; set; } = new();
    public bool HasCoverage { get; set; }
    /// <summary>AED lists changed and the map data hasn't been rebuilt since (Field Map shows a reminder).</summary>
    public bool RebuildPending { get; set; }
    public DateTime? LastCheckUtc { get; set; }
    public string LastResult { get; set; } = "";

    public static SharedSyncState Load(string path)
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<SharedSyncState>(File.ReadAllText(path)) ?? new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Start over: everything is fetched again.
        }
        return new();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, overwrite: true);
    }
}

/// <summary>Files downloaded from the server and checked, waiting to be applied (on the UI thread).</summary>
public sealed class SharedDownload : IDisposable
{
    public required SharedManifest Manifest { get; init; }
    public required string Folder { get; init; }
    /// <summary>Changed or new items, with the checked file for each.</summary>
    public List<(SharedItem Item, string File)> Changed { get; } = new();
    /// <summary>Kind/id keys applied before that the server no longer has.</summary>
    public List<string> Removed { get; } = new();
    public bool HasChanges => Changed.Count > 0 || Removed.Count > 0;

    public void Dispose()
    {
        try { Directory.Delete(Folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

/// <summary>Where the PC keeps each kind. Field Map passes its own stores.</summary>
public sealed class SharedTargets
{
    public required RegionStore Store { get; init; }
    public required string CoveragePath { get; init; }
    public required RepeaterStore Repeaters { get; init; }
    public required OverlayLibrary Overlays { get; init; }
    /// <summary>Called before the coverage file is replaced or removed (the app closes it first).</summary>
    public Action? ReleaseCoverage { get; init; }
}

public sealed record SharedApplyResult(bool AedChanged, bool CoverageChanged, bool RepeatersChanged, bool EventsChanged, List<string> Log)
{
    public bool Any => AedChanged || CoverageChanged || RepeatersChanged || EventsChanged;
}

/// <summary>
/// Keeps a PC in step with the shared data server (FieldMap.Web): reads its list, downloads what changed (checking
/// each file's hash), then applies it – AED lists into imports\aed (merged at the next build), the cell-coverage layer,
/// the repeater list and event layers. Things the PC imported itself are left alone; only what came from the server is
/// replaced or removed.
/// </summary>
public sealed class SharedLibraryClient
{
    /// <summary>AED files from the server are stored under this prefix in imports\aed.</summary>
    public const string AedPrefix = "server-";

    private readonly HttpClient _http;
    private readonly Uri _server;
    private readonly string? _code;
    private string? _token;

    public SharedLibraryClient(HttpClient http, string serverUrl, string? accessCode)
    {
        _http = http;
        _server = NormalizeServer(serverUrl);
        _code = string.IsNullOrWhiteSpace(accessCode) ? null : accessCode.Trim();
    }

    /// <summary>"maps.example.org" → https://maps.example.org/. Throws ArgumentException when it isn't a web address.</summary>
    public static Uri NormalizeServer(string url)
    {
        url = (url ?? "").Trim();
        if (url.Length == 0)
            throw new ArgumentException("Enter the server's address.");
        if (!url.Contains("://", StringComparison.Ordinal))
            url = "https://" + url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            throw new ArgumentException($"\"{url}\" isn't a web address.");
        return new Uri(uri.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/");
    }

    public string Server => _server.ToString().TrimEnd('/');

    public static string Key(string kind, string id) => kind + "/" + id;

    public async Task<SharedManifest> GetManifestAsync(CancellationToken cancel)
    {
        using var res = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, new Uri(_server, "api/shared")), cancel);
        if (res.StatusCode == HttpStatusCode.NotFound)
            throw new InvalidDataException("This server doesn't share files yet (it needs Field Map web server 0.1.107 or later).");
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadFromJsonAsync<SharedManifest>(cancel) ?? new SharedManifest();
    }

    /// <summary>Compares the server's list with <paramref name="state"/> and downloads what changed into a temporary folder.</summary>
    public async Task<SharedDownload> DownloadAsync(SharedSyncState state, IProgress<(string Stage, double Fraction)>? progress, CancellationToken cancel)
    {
        progress?.Report(("Checking the server…", 0));
        var manifest = await GetManifestAsync(cancel);
        var folder = Path.Combine(Path.GetTempPath(), "fieldmap-shared-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        var download = new SharedDownload { Manifest = manifest, Folder = folder };
        try
        {
            var sameServer = string.Equals(state.Server, Server, StringComparison.OrdinalIgnoreCase);
            var todo = manifest.Items.Where(i => SharedKinds.All.Contains(i.Kind) &&
                                                  !(sameServer && state.Applied.TryGetValue(Key(i.Kind, i.Id), out var h) && h == i.Sha256)).ToList();
            var current = manifest.Items.Select(i => Key(i.Kind, i.Id)).ToHashSet();
            download.Removed.AddRange(state.Applied.Keys.Where(k => !current.Contains(k)));
            long total = Math.Max(1, todo.Sum(i => i.Bytes)), done = 0;
            foreach (var item in todo)
            {
                cancel.ThrowIfCancellationRequested();
                var file = Path.Combine(folder, item.Kind + "-" + SafeName(item.Id) + "-" + SafeName(item.FileName));
                var start = done;
                await DownloadFileAsync(item, file, b => progress?.Report(($"Downloading {item.Name}…", (start + b) / (double)total)), cancel);
                done += item.Bytes;
                download.Changed.Add((item, file));
            }
            return download;
        }
        catch
        {
            download.Dispose();
            throw;
        }
    }

    private async Task DownloadFileAsync(SharedItem item, string file, Action<long> progress, CancellationToken cancel)
    {
        var url = new Uri(_server, $"api/shared/{Uri.EscapeDataString(item.Kind)}/{Uri.EscapeDataString(item.Id)}");
        using var res = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, url), cancel, HttpCompletionOption.ResponseHeadersRead);
        res.EnsureSuccessStatusCode();
        await using (var input = await res.Content.ReadAsStreamAsync(cancel))
        await using (var output = File.Create(file))
        {
            var buffer = new byte[81920];
            long read = 0;
            int n;
            while ((n = await input.ReadAsync(buffer, cancel)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, n), cancel);
                read += n;
                progress(read);
            }
        }
        var hash = await HashFileAsync(file, cancel);
        if (!string.Equals(hash, item.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"{item.Name} didn't download completely (its checksum doesn't match). Try again.");
    }

    public static async Task<string> HashFileAsync(string file, CancellationToken cancel = default)
    {
        await using var s = File.OpenRead(file);
        return Convert.ToHexString(await SHA256.HashDataAsync(s, cancel)).ToLowerInvariant();
    }

    private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> make, CancellationToken cancel, HttpCompletionOption option = HttpCompletionOption.ResponseContentRead)
    {
        for (var attempt = 0; ; attempt++)
        {
            var req = make();
            if (_token != null)
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            var res = await _http.SendAsync(req, option, cancel);
            if (res.StatusCode != HttpStatusCode.Unauthorized || attempt > 0)
            {
                if (res.StatusCode == HttpStatusCode.Unauthorized)
                {
                    res.Dispose();
                    throw new UnauthorizedAccessException("The server's access code was not accepted. Check it under Shared data server.");
                }
                return res;
            }
            res.Dispose();
            if (_code == null)
                throw new UnauthorizedAccessException("The server asks for an access code. Enter it under Shared data server.");
            await LoginAsync(cancel);
        }
    }

    private async Task LoginAsync(CancellationToken cancel)
    {
        using var res = await _http.PostAsJsonAsync(new Uri(_server, "api/login"), new { code = _code, app = true }, cancel);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>(cancel);
        if (!res.IsSuccessStatusCode || !body.TryGetProperty("token", out var token) || token.GetString() is not { Length: > 0 } t)
            throw new UnauthorizedAccessException(body.ValueKind == JsonValueKind.Object && body.TryGetProperty("error", out var e) && e.GetString() is { } msg
                ? "The server didn't accept the access code: " + msg
                : "The server didn't accept the access code.");
        _token = t;
    }

    /// <summary>
    /// Applies a download: call on the thread that owns the stores. Updates <paramref name="state"/> (save it afterwards).
    /// AED changes take effect at the next build (Field Map offers to rebuild).
    /// </summary>
    public static SharedApplyResult Apply(SharedDownload download, SharedSyncState state, SharedTargets targets, string server)
    {
        var log = new List<string>();
        bool aed = false, coverage = false, repeaters = false, events = false;
        var aedDir = Path.Combine(targets.Store.ImportsDir, "aed");
        if (!string.Equals(state.Server, server, StringComparison.OrdinalIgnoreCase))
        {
            // Another server: everything from the old one goes.
            download.Removed.AddRange(state.Applied.Keys.Where(k => !download.Manifest.Items.Any(i => Key(i.Kind, i.Id) == k)));
            state.Server = server;
        }

        foreach (var key in download.Removed.Distinct().ToList())
        {
            var (kind, id) = (key[..key.IndexOf('/')], key[(key.IndexOf('/') + 1)..]);
            switch (kind)
            {
                case SharedKinds.Aed:
                    foreach (var f in Directory.Exists(aedDir) ? Directory.GetFiles(aedDir, AedPrefix + SafeName(id) + ".*") : Array.Empty<string>())
                        TryDelete(f);
                    aed = true;
                    log.Add("AED list removed on the server: removed here too.");
                    break;
                case SharedKinds.Coverage:
                    if (state.HasCoverage && File.Exists(targets.CoveragePath))
                    {
                        targets.ReleaseCoverage?.Invoke();
                        TryDelete(targets.CoveragePath);
                        coverage = true;
                        log.Add("Cell coverage removed on the server: removed here too.");
                    }
                    state.HasCoverage = false;
                    break;
                case SharedKinds.Repeaters:
                    targets.Repeaters.ReplaceById(state.RepeaterIds, Array.Empty<Repeater>());
                    state.RepeaterIds.Clear();
                    repeaters = true;
                    log.Add("The server no longer shares repeaters: its repeaters were removed here.");
                    break;
                case SharedKinds.Events:
                    if (state.EventLayers.Remove(id, out var layer))
                    {
                        targets.Overlays.Remove(layer);
                        events = true;
                        log.Add("Event file removed on the server: removed here too.");
                    }
                    break;
            }
            state.Applied.Remove(key);
        }

        foreach (var (item, file) in download.Changed)
        {
            try
            {
                switch (item.Kind)
                {
                    case SharedKinds.Aed:
                        Directory.CreateDirectory(aedDir);
                        foreach (var old in Directory.GetFiles(aedDir, AedPrefix + SafeName(item.Id) + ".*"))
                            TryDelete(old);
                        var dest = Path.Combine(aedDir, AedPrefix + SafeName(item.Id) + ".csv");
                        File.Copy(file, dest, overwrite: true);
                        File.WriteAllText(dest + ".source.txt", item.Name);
                        aed = true;
                        log.Add($"AED list {item.Name}: {item.Summary}.");
                        break;
                    case SharedKinds.Coverage:
                        targets.ReleaseCoverage?.Invoke();
                        Directory.CreateDirectory(Path.GetDirectoryName(targets.CoveragePath)!);
                        File.Copy(file, targets.CoveragePath, overwrite: true);
                        state.HasCoverage = true;
                        coverage = true;
                        log.Add($"Cell coverage: {item.Summary}.");
                        break;
                    case SharedKinds.Repeaters:
                        var list = JsonSerializer.Deserialize<List<Repeater>>(File.ReadAllText(file)) ?? new();
                        // RepeaterBook data is never passed on, even if a server sent it.
                        list = list.Where(r => r.Source != RepeaterSource.RepeaterBook).ToList();
                        foreach (var r in list)
                            r.SourceName = r.SourceName.StartsWith("Server", StringComparison.Ordinal) ? r.SourceName : ("Server" + (r.SourceName.Length > 0 ? ": " + r.SourceName : ""));
                        targets.Repeaters.ReplaceById(state.RepeaterIds, list);
                        state.RepeaterIds = list.Select(r => r.Id).ToList();
                        repeaters = true;
                        log.Add($"Repeaters: {list.Count:N0} from the server.");
                        break;
                    case SharedKinds.Events:
                        var visible = true;
                        if (state.EventLayers.TryGetValue(item.Id, out var oldLayer))
                        {
                            visible = targets.Overlays.Layers.FirstOrDefault(l => l.Info.Id == oldLayer)?.Info.Visible ?? true;
                            targets.Overlays.Remove(oldLayer);
                        }
                        // Import under the original file name (the name shown and the format both come from it).
                        var named = Path.Combine(Path.GetDirectoryName(file)!, "evt-" + SafeName(item.Id), SafeName(item.FileName));
                        Directory.CreateDirectory(Path.GetDirectoryName(named)!);
                        File.Copy(file, named, overwrite: true);
                        var layer = targets.Overlays.Import(named);
                        if (!visible)
                            targets.Overlays.SetVisible(layer.Info.Id, false);
                        state.EventLayers[item.Id] = layer.Info.Id;
                        events = true;
                        log.Add($"Event file {item.Name}: {item.Summary}.");
                        break;
                }
                state.Applied[Key(item.Kind, item.Id)] = item.Sha256;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException or System.Xml.XmlException)
            {
                log.Add($"{item.Name} could not be applied: {ex.Message}");
            }
        }
        state.LastCheckUtc = DateTime.UtcNow;
        state.LastResult = log.Count == 0 ? "Up to date." : string.Join(" ", log);
        return new SharedApplyResult(aed, coverage, repeaters, events, log);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public static string SafeName(string s) => string.Concat(s.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '_'));
}
