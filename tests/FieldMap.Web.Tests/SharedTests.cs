using Microsoft.Extensions.Logging;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FieldMap.Core.Data;
using FieldMap.Core.Overlays;
using FieldMap.Core.Radio;
using FieldMap.Core.SharedData;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FieldMap.Web.Tests;

/// <summary>The shared files (Manage page uploads, /api/shared) and a PC pulling them. Uses its own data folder: it changes it.</summary>
public sealed class SharedTests : IDisposable
{
    private const string AdminCode = "manage-test-password";
    private readonly ServerFixture _fx = new();
    private readonly WebApplicationFactory<Program> _factory;

    public SharedTests()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("FieldMap:DataDir", _fx.DataDir);
            b.UseSetting("FieldMap:AdminCode", AdminCode);
            b.UseSetting("FieldMap:OnlineAddressLookup", "false"); // tests never call the real geocoders
        });
    }

    public void Dispose()
    {
        _factory.Dispose();
        _fx.Dispose();
    }

    private async Task<HttpClient> AdminClient()
    {
        var http = _factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var res = await http.PostAsJsonAsync("/api/admin/login", new { code = AdminCode });
        Assert.True(res.IsSuccessStatusCode, await res.Content.ReadAsStringAsync());
        return http;
    }

    private static async Task<int> Upload(HttpClient http, string kind, string name, string content, string extra = "")
    {
        var id = Guid.NewGuid().ToString("N");
        var res = await http.PostAsync($"/api/admin/upload?id={id}&index=0&total=1&kind={kind}&name={Uri.EscapeDataString(name)}{extra}",
            new ByteArrayContent(Encoding.UTF8.GetBytes(content)));
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(res.IsSuccessStatusCode, body.ToString());
        return body.GetProperty("job").GetInt32();
    }

    private static async Task<JsonElement> WaitForJob(HttpClient http, int job)
    {
        for (var i = 0; i < 600; i++)
        {
            var status = await http.GetFromJsonAsync<JsonElement>("/api/admin/status");
            var j = status.GetProperty("jobs").EnumerateArray().FirstOrDefault(x => x.GetProperty("id").GetInt32() == job);
            if (j.ValueKind == JsonValueKind.Object && j.GetProperty("state").GetString() is "done" or "failed")
                return j;
            await Task.Delay(100);
        }
        throw new TimeoutException("job didn't finish");
    }

    private static string Log(JsonElement job) => string.Join("\n", job.GetProperty("log").EnumerateArray().Select(l => l.GetString()));

    [Fact]
    public async Task Admin_endpoints_need_the_admin_password()
    {
        var http = _factory.CreateClient();
        var status = await http.GetFromJsonAsync<JsonElement>("/api/admin/status");
        Assert.True(status.GetProperty("enabled").GetBoolean());
        Assert.False(status.GetProperty("signedIn").GetBoolean());
        Assert.Equal(JsonValueKind.Null, status.GetProperty("library").ValueKind);

        Assert.Equal(HttpStatusCode.Forbidden, (await http.PostAsync("/api/admin/rebuild", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await http.DeleteAsync("/api/admin/shared/events/abc")).StatusCode);
        var wrong = await http.PostAsJsonAsync("/api/admin/login", new { code = "nope" });
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);

        // The shared list itself only needs the access code (none set here).
        var manifest = await http.GetFromJsonAsync<SharedManifest>("/api/shared");
        Assert.Contains(manifest!.Items, i => i.Kind == SharedKinds.Events && i.FileName == "fair.kml");
    }

    [Fact]
    public async Task Manage_page_is_off_without_an_admin_password()
    {
        using var factory = _fx.Factory();
        var http = factory.CreateClient();
        var res = await http.PostAsJsonAsync("/api/admin/login", new { code = "anything" });
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Contains("AdminCode", await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Uploads_are_shared_and_a_pc_pulls_them()
    {
        var http = await AdminClient();

        // AEDs: one with coordinates, one by an address the sample data doesn't have.
        var aedJob = await WaitForJob(http, await Upload(http, SharedKinds.Aed, "Town AEDs.csv",
            "Name,Address,Latitude,Longitude\nArena AED,1 Main St,57.4061,-125.9031\nNowhere AED,99 Imaginary Rd,,\n", "&source=Town%20list"));
        Assert.Equal("done", aedJob.GetProperty("state").GetString());
        Assert.Contains("could not be placed", Log(aedJob));

        // Repeaters from our own list; a RepeaterBook export is refused.
        var rptJob = await WaitForJob(http, await Upload(http, SharedKinds.Repeaters, "ours.csv",
            "Name,Frequency,Offset,Tone,Latitude,Longitude\nHill repeater,146.940,-0.6,100.0,57.41,-125.90\n", "&type=own"));
        Assert.Equal("done", rptJob.GetProperty("state").GetString());
        var rbJob = await WaitForJob(http, await Upload(http, SharedKinds.Repeaters, "rb.csv",
            "Output Freq,Input Freq,Offset,Uplink Tone,Downlink Tone,Call,Location\n146.94,146.34,-0.6,100.0,,VE7XX,Town\n"));
        Assert.Equal("failed", rbJob.GetProperty("state").GetString());
        Assert.Contains("RepeaterBook", Log(rbJob));

        // An event file.
        var evJob = await WaitForJob(http, await Upload(http, SharedKinds.Events, "parade.geojson",
            """{"type":"FeatureCollection","features":[{"type":"Feature","properties":{"name":"Start"},"geometry":{"type":"Point","coordinates":[-125.90,57.40]}}]}"""));
        Assert.Equal("done", evJob.GetProperty("state").GetString());

        // Wrong file types are refused before anything is sent.
        var bad = await http.PostAsync($"/api/admin/upload?id={Guid.NewGuid():N}&index=0&total=1&kind=coverage&name=x.exe", new ByteArrayContent(new byte[] { 1 }));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var status = await http.GetFromJsonAsync<JsonElement>("/api/admin/status");
        var aed = Assert.Single(status.GetProperty("library").GetProperty("aed").EnumerateArray());
        Assert.Equal("Town list", aed.GetProperty("name").GetString());
        Assert.Equal(1, aed.GetProperty("notPlaced").GetInt32());
        var notPlaced = await http.GetStringAsync("/api/admin/not-placed/" + aed.GetProperty("notPlacedFile").GetString());
        Assert.Contains("Nowhere AED", notPlaced);

        // A PC pulls it all.
        var pc = Path.Combine(_fx.DataDir, "pc");
        Directory.CreateDirectory(pc);
        var targets = new SharedTargets
        {
            Store = new RegionStore(Path.Combine(pc, "data")),
            CoveragePath = Path.Combine(pc, "coverage.mbtiles"),
            Repeaters = new RepeaterStore(Path.Combine(pc, "repeaters.json")),
            Overlays = new OverlayLibrary(Path.Combine(pc, "overlays"))
        };
        targets.Repeaters.Save(new Repeater { Name = "Mine", OutputMHz = 147.0, Lat = 57.4, Lon = -125.9 });
        var state = new SharedSyncState();
        var client = new SharedLibraryClient(_factory.CreateClient(), "http://localhost", null);
        SharedApplyResult result;
        using (var download = await client.DownloadAsync(state, null, CancellationToken.None))
        {
            Assert.True(download.HasChanges);
            result = SharedLibraryClient.Apply(download, state, targets, client.Server);
        }
        Assert.True(result.AedChanged && result.RepeatersChanged && result.EventsChanged, string.Join("\n", result.Log));
        var imported = Assert.Single(UpdateService.AedImports(targets.Store));
        Assert.Equal("Town list", imported.SourceName);
        Assert.Contains(targets.Repeaters.All, r => r.Name == "Hill repeater" && r.Source == RepeaterSource.Own);
        Assert.Contains(targets.Repeaters.All, r => r.Name == "Mine");
        Assert.Equal(2, targets.Overlays.Layers.Count); // fair.kml + parade.geojson

        // Nothing changed: nothing to download.
        using (var again = await client.DownloadAsync(state, null, CancellationToken.None))
            Assert.False(again.HasChanges);

        // Removed on the server → removed from the PC; the PC's own repeater stays.
        var evId = (await http.GetFromJsonAsync<SharedManifest>("/api/shared"))!.Items.Single(i => i.FileName == "parade.geojson").Id;
        var rmBody = await (await http.DeleteAsync($"/api/admin/shared/events/{evId}")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("done", (await WaitForJob(http, rmBody.GetProperty("job").GetInt32())).GetProperty("state").GetString());
        var rptId = status.GetProperty("library").GetProperty("repeaters").EnumerateArray().Single().GetProperty("id").GetString();
        rmBody = await (await http.DeleteAsync($"/api/admin/shared/repeaters/{rptId}")).Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("done", (await WaitForJob(http, rmBody.GetProperty("job").GetInt32())).GetProperty("state").GetString());

        using (var third = await client.DownloadAsync(state, null, CancellationToken.None))
        {
            Assert.True(third.HasChanges);
            result = SharedLibraryClient.Apply(third, state, targets, client.Server);
        }
        Assert.Single(targets.Overlays.Layers);
        Assert.DoesNotContain(targets.Repeaters.All, r => r.Name == "Hill repeater");
        Assert.Contains(targets.Repeaters.All, r => r.Name == "Mine");
    }

    [Fact]
    public async Task Large_files_arrive_in_pieces_in_order()
    {
        var http = await AdminClient();
        var id = Guid.NewGuid().ToString("N");
        // A second piece before the first is out of step.
        var res = await http.PostAsync($"/api/admin/upload?id={id}&index=1&total=2&kind=events&name=a.kml", new ByteArrayContent(new byte[10]));
        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        // A first piece shorter than the piece size is refused (the page always sends full pieces but the last).
        res = await http.PostAsync($"/api/admin/upload?id={id}&index=0&total=2&kind=events&name=a.kml", new ByteArrayContent(new byte[10]));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }

    [Fact]
    public async Task A_repeaters_json_from_a_PC_is_read_and_RepeaterBook_entries_are_left_out()
    {
        var http = await AdminClient();
        // The layout Field Map on a PC saves: {"items": [...]}, camelCase, sources as text.
        const string json = """
            { "items": [
              { "id": "a1", "source": "own", "sourceName": "Our list", "name": "Hilltop", "callSign": "VE7AAA", "lat": 57.41, "lon": -125.9, "outputMHz": 146.94, "inputMHz": 146.34, "tone": "127.3", "mode": "FM" },
              { "id": "b2", "source": "repeaterBook", "sourceName": "RepeaterBook British Columbia", "name": "Elsewhere", "callSign": "VE7BBB", "lat": 57.42, "lon": -125.91, "outputMHz": 147.0, "inputMHz": 147.6, "tone": "", "mode": "FM" }
            ] }
            """;
        var job = await WaitForJob(http, await Upload(http, SharedKinds.Repeaters, "repeaters.json", json, "&type=own"));
        Assert.Equal("done", job.GetProperty("state").GetString());
        Assert.Contains("1 RepeaterBook entries were left out", Log(job));

        var bad = await WaitForJob(http, await Upload(http, SharedKinds.Repeaters, "other.json", "{\"nope\": 1}", "&type=own"));
        Assert.Equal("failed", bad.GetProperty("state").GetString());
    }

    [Fact]
    public async Task The_status_panel_needs_the_admin_password_and_reports_each_part()
    {
        var anonymous = _factory.CreateClient();
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, (await anonymous.GetAsync("/api/admin/health")).StatusCode);

        var http = await AdminClient();
        var health = await http.GetFromJsonAsync<JsonElement>("/api/admin/health");
        Assert.Contains(health.GetProperty("overall").GetString(), new[] { "ok", "warn", "bad" });
        var parts = health.GetProperty("parts").EnumerateArray().ToDictionary(p => p.GetProperty("id").GetString()!, p => p);
        foreach (var id in new[] { "server", "disk", "maps", "update", "live", "aprs", "log" })
            Assert.True(parts.ContainsKey(id), id);
        Assert.Equal("off", parts["aprs"].GetProperty("level").GetString()); // APRS-IS is off by default
        Assert.StartsWith("Version", parts["server"].GetProperty("text").GetString());
    }

    [Fact]
    public void Systemd_times_are_read_in_utc_or_local_time()
    {
        Assert.Equal(new DateTime(2026, 12, 20, 11, 47, 12, DateTimeKind.Utc), UpdateTimerStatus.Time("Sun 2026-12-20 11:47:12 UTC"));
        Assert.Null(UpdateTimerStatus.Time("n/a"));
        Assert.Null(UpdateTimerStatus.Time(""));
        var parsed = UpdateTimerStatus.Parse("Result=success\nActiveState=inactive\nExecMainStartTimestamp=Sun 2026-12-20 11:47:12 UTC\n");
        Assert.Equal("success", parsed["Result"]);
        Assert.Equal("Sun 2026-12-20 11:47:12 UTC", parsed["ExecMainStartTimestamp"]);
    }

    [Fact]
    public void Recent_problems_keep_only_warnings_and_errors_newest_first()
    {
        var problems = new RecentProblems();
        var log = problems.CreateLogger("FieldMap.Web.LiveHub");
        log.LogInformation("fine");
        log.LogWarning("Live feed {Feed}: {Error}", "drivebc", "timed out");
        log.LogError(new InvalidOperationException("boom"), "Import failed");
        var list = problems.Snapshot();
        Assert.Equal(2, list.Count);
        Assert.Equal("error", list[0].Level);
        Assert.Equal("Import failed (InvalidOperationException: boom)", list[0].Message);
        Assert.Equal("LiveHub", list[1].Source);
        Assert.Equal("Live feed drivebc: timed out", list[1].Message);
        for (var i = 0; i < 100; i++) log.LogWarning("w{I}", i);
        Assert.Equal(RecentProblems.Keep, problems.Snapshot().Count);
    }

    [Fact]
    public async Task AEDs_carry_their_parsed_opening_hours()
    {
        var http = _factory.CreateClient();
        var school = await FindAed(http, "Elementary school AED");
        var hours = school.GetProperty("hours");
        Assert.Equal("Mo-Fr 08:00-16:00", hours.GetProperty("text").GetString());
        Assert.False(hours.GetProperty("always").GetBoolean());
        Assert.Equal(5, hours.GetProperty("week").GetArrayLength());
        Assert.Equal(480, hours.GetProperty("week")[0][0].GetInt32());
        var hospital = await FindAed(http, "Hospital main entrance AED");
        Assert.True(hospital.GetProperty("hours").GetProperty("always").GetBoolean());
    }

    private static async Task<JsonElement> FindAed(HttpClient http, string name)
    {
        var res = await http.GetFromJsonAsync<JsonElement>("/api/nearest?layer=aed&lat=57.4&lon=-125.9&count=25");
        return res.GetProperty("items").EnumerateArray().First(p => p.GetProperty("name").GetString() == name);
    }
}
