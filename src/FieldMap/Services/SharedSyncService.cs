using FieldMap.Core.Data;
using FieldMap.Core.Sample;
using FieldMap.Core.SharedData;

namespace FieldMap.Services;

/// <summary>
/// Keeps this PC in step with the shared data server (Settings: UseSharedServer): checks a few seconds after start-up
/// and every six hours, or when asked (Map data window). Coverage, repeaters and event files take effect at once;
/// AED lists need the map data rebuilt, which takes minutes, so that is offered rather than started on its own.
/// </summary>
public sealed class SharedSyncService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(6);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(30) };

    private readonly MapSettings _settings;
    private DateTime _nextCheckUtc = DateTime.UtcNow.AddSeconds(20);

    public SharedSyncService(MapSettings settings)
    {
        _settings = settings;
        State = SharedSyncState.Load(StatePath);
    }

    public static string StatePath => Path.Combine(MapSettings.AppFolder, "shared-sync.json");
    public SharedSyncState State { get; private set; }
    public bool Busy { get; private set; }

    /// <summary>AED lists arrived that aren't in the map data yet (cleared by a rebuild).</summary>
    public bool RebuildPending
    {
        get => State.RebuildPending;
        private set
        {
            State.RebuildPending = value;
            Save();
        }
    }

    /// <summary>Raised on the UI thread after each check (or when the state otherwise changes).</summary>
    public event EventHandler? Changed;

    /// <summary>Called once a second by the app clock.</summary>
    public void Tick()
    {
        if (!_settings.UseSharedServer || string.IsNullOrWhiteSpace(_settings.SharedServerUrl) || Busy || DateTime.UtcNow < _nextCheckUtc)
            return;
        _nextCheckUtc = DateTime.UtcNow + Interval;
        _ = SyncAsync(null, CancellationToken.None, quiet: true);
    }

    /// <summary>Checks the server and applies what changed. Runs on the UI thread (it touches the app's stores).</summary>
    public async Task<SharedApplyResult?> SyncAsync(IProgress<(string Stage, double Fraction)>? progress, CancellationToken cancel, bool quiet = false)
    {
        if (Busy || string.IsNullOrWhiteSpace(_settings.SharedServerUrl))
            return null;
        Busy = true;
        Changed?.Invoke(this, EventArgs.Empty);
        try
        {
            var client = new SharedLibraryClient(Http, _settings.SharedServerUrl, _settings.SharedServerCode);
            using var download = await client.DownloadAsync(State, progress, cancel);
            if (!download.HasChanges)
            {
                State.LastCheckUtc = DateTime.UtcNow;
                State.LastResult = "Up to date.";
                Save();
                return new SharedApplyResult(false, false, false, false, new List<string> { "Up to date." });
            }
            var data = AppServices.Data;
            var targets = new SharedTargets
            {
                Store = AppServices.Store,
                CoveragePath = data.CellCoveragePath,
                Repeaters = AppServices.Repeaters,
                Overlays = AppServices.Overlays,
                ReleaseCoverage = data.CloseCellCoverage
            };
            var result = SharedLibraryClient.Apply(download, State, targets, client.Server);
            if (result.CoverageChanged)
                data.Load();
            if (result.AedChanged)
            {
                State.RebuildPending = true;
                State.LastResult += " AED changes show on the map after Rebuild (Map data window).";
            }
            Save();
            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or UnauthorizedAccessException or InvalidDataException or ArgumentException or System.Text.Json.JsonException)
        {
            var message = ex is TaskCanceledException && !cancel.IsCancellationRequested ? "The server didn't answer in time." : ex.Message;
            State.LastCheckUtc = DateTime.UtcNow;
            State.LastResult = "Couldn't check the shared data server: " + message;
            Save();
            if (!quiet)
                throw;
            return null;
        }
        finally
        {
            Busy = false;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Checks within a couple of seconds (after the server settings change).</summary>
    public void CheckSoon() => _nextCheckUtc = DateTime.UtcNow.AddSeconds(2);

    /// <summary>Rebuilds every installed region from the downloads already on this PC (or the sample), so imported AEDs show.</summary>
    public static async Task<(bool Any, List<string> Log)> RebuildAsync(IProgress<(string Stage, double Fraction)> progress)
    {
        var log = new List<string>();
        var any = false;
        foreach (var id in AppServices.Store.InstalledRegions().ToList())
        {
            var service = new UpdateService(AppServices.Store);
            if (id == SampleRegion.RegionId)
            {
                var r = await Task.Run(() => service.InstallSample(progress));
                log.Add($"Sample: {r.Message}");
                any |= r.Success;
            }
            else if (AppServices.Catalog.Find(id) is { } def && service.CachedSources(def) is { } files)
            {
                var r = await Task.Run(() => service.BuildAndPublish(def, files, progress, CancellationToken.None));
                log.Add($"{def.Name}: {r.Message}");
                any |= r.Success;
            }
            else
            {
                log.Add($"{id}: the source downloads are not on this computer; the AEDs will be merged at the next Update map data.");
            }
        }
        if (any && AppServices.SharedFiles is { } shared)
            shared.RebuildPending = false;
        return (any, log);
    }

    private void Save()
    {
        try
        {
            State.Save(StatePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Kept in memory; the next check downloads again at worst.
        }
    }
}
