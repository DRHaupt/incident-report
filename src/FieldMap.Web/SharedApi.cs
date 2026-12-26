using System.Text.RegularExpressions;
using FieldMap.Core.Radio;
using FieldMap.Core.SharedData;

namespace FieldMap.Web;

/// <summary>
/// /api/shared: the files PCs pull (behind the access code like the rest of the API).
/// /api/admin: the Manage page — sign-in with the admin password, chunked uploads (Cloudflare caps a request at 100 MB),
/// removals and rebuilds.
/// </summary>
public static partial class SharedApi
{
    public const int ChunkBytes = 16 * 1024 * 1024;

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex UploadIdPattern();

    public sealed record AdminLogin(string? Code);

    public static void Map(WebApplication app)
    {
        app.MapGet("/api/shared", (SharedLibrary library) => Results.Json(library.Manifest()));

        app.MapGet("/api/shared/{kind}/{id}", (string kind, string id, SharedLibrary library) =>
            library.Download(kind, id) ?? Results.NotFound(new { error = "Not on this server (it may have been removed)." }));

        app.MapGet("/api/admin/status", (HttpContext http, AdminGate admin, SharedLibrary library, SharedJobs jobs, WebOptions options) =>
        {
            var signedIn = admin.IsAdmin(http);
            return Results.Json(new
            {
                enabled = admin.Enabled,
                signedIn,
                chunkBytes = ChunkBytes,
                maxUploadMb = options.MaxSharedUploadMb,
                library = signedIn ? library.AdminView() : null,
                jobs = signedIn ? jobs.Snapshot() : null,
                busy = signedIn && jobs.Busy
            });
        });

        app.MapPost("/api/admin/login", async (HttpContext http, AdminGate admin) =>
        {
            var body = await http.Request.ReadFromJsonAsync<AdminLogin>();
            var problem = admin.TryLogin(http, body?.Code);
            return problem == null ? Results.Json(new { ok = true }) : Results.Json(new { ok = false, error = problem }, statusCode: 403);
        });

        app.MapPost("/api/admin/logout", (HttpContext http) =>
        {
            AdminGate.Logout(http);
            return Results.Json(new { ok = true });
        });

        // One piece of a file. The last piece queues the import. Query: id (32 hex, chosen by the page), index, total,
        // kind, name, and per kind: source (AED list name) or type (repeaters: own / event / amateur).
        app.MapPost("/api/admin/upload", async (HttpContext http, SharedLibrary library, SharedJobs jobs, WebOptions options, CancellationToken cancel) =>
        {
            var q = http.Request.Query;
            var id = q["id"].ToString();
            var kind = q["kind"].ToString();
            var name = SharedLibrary.SafeFileName(q["name"].ToString());
            if (!UploadIdPattern().IsMatch(id) || !int.TryParse(q["index"], out var index) || !int.TryParse(q["total"], out var total) ||
                total < 1 || index < 0 || index >= total)
                return Results.BadRequest(new { error = "Bad upload request." });
            if (SharedLibrary.CheckType(kind, name) is { } typeProblem)
                return Results.BadRequest(new { error = typeProblem });
            if ((long)total * ChunkBytes > (long)options.MaxSharedUploadMb * 1024 * 1024 + ChunkBytes)
                return Results.BadRequest(new { error = $"Files up to {options.MaxSharedUploadMb:N0} MB can be uploaded." });

            Directory.CreateDirectory(library.UploadsDir);
            CleanOldUploads(library.UploadsDir);
            var part = Path.Combine(library.UploadsDir, id + ".part");
            if (index == 0 && File.Exists(part))
                File.Delete(part);
            var have = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (have != (long)index * ChunkBytes)
                return Results.Json(new { error = "The upload got out of step; start it again." }, statusCode: 409);
            await using (var file = new FileStream(part, FileMode.Append, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[81920];
                long got = 0;
                int n;
                while ((n = await http.Request.Body.ReadAsync(buffer, cancel)) > 0)
                {
                    got += n;
                    if (got > ChunkBytes)
                    {
                        file.SetLength(have);
                        return Results.BadRequest(new { error = "Upload piece too large." });
                    }
                    await file.WriteAsync(buffer.AsMemory(0, n), cancel);
                }
                if (index < total - 1 && got != ChunkBytes)
                {
                    file.SetLength(have);
                    return Results.BadRequest(new { error = "Upload piece cut short; try again." });
                }
            }
            if (index < total - 1)
                return Results.Json(new { ok = true });

            // Complete: move it out of the way under its own name and queue the import.
            var folder = Path.Combine(library.UploadsDir, id);
            Directory.CreateDirectory(folder);
            var ready = Path.Combine(folder, name);
            File.Move(part, ready, overwrite: true);
            var bytes = new FileInfo(ready).Length; // before queueing: the job deletes the file when it's done
            var source = q["source"].ToString();
            var repeaterKind = q["type"].ToString().ToLowerInvariant() switch
            {
                "own" => RepeaterSource.Own,
                "event" => RepeaterSource.Event,
                _ => RepeaterSource.Amateur
            };
            var job = jobs.Enqueue($"{SharedKinds.Label(kind)}: {name}", (log, ct) =>
            {
                try
                {
                    switch (kind)
                    {
                        case SharedKinds.Aed: library.ImportAed(ready, name, source, log, ct); break;
                        case SharedKinds.Coverage: library.ImportCoverage(ready, name, log, ct); break;
                        case SharedKinds.Repeaters: library.ImportRepeaters(ready, name, repeaterKind, log); break;
                        case SharedKinds.Events: library.ImportEvent(ready, name, log); break;
                    }
                }
                finally
                {
                    try { Directory.Delete(folder, true); } catch (IOException) { }
                }
            });
            app.Logger.LogInformation("Shared file received: {Kind} {Name} ({Bytes:N0} bytes), job {Job}", kind, name, bytes, job);
            return Results.Json(new { ok = true, job });
        }).WithChunkSizeLimit();

        app.MapDelete("/api/admin/shared/{kind}/{id}", (string kind, string id, SharedLibrary library, SharedJobs jobs) =>
        {
            if (!Regex.IsMatch(id, "^[0-9a-z]{1,40}$"))
                return Results.BadRequest(new { error = "Bad id." });
            var job = jobs.Enqueue($"Remove {SharedKinds.Label(kind == "coverage-source" ? SharedKinds.Coverage : kind).ToLowerInvariant()}", (log, ct) =>
            {
                if (!library.Remove(kind, id, log, ct))
                    throw new InvalidDataException("Not found: it may have been removed already.");
            });
            return Results.Json(new { ok = true, job });
        });

        app.MapPost("/api/admin/rebuild", (SharedLibrary library, SharedJobs jobs) =>
        {
            var job = jobs.Enqueue("Rebuild map data", (log, ct) =>
            {
                if (!library.Rebuild(log, ct))
                    throw new InvalidDataException("A region didn't rebuild; the map data it had is still in use.");
            });
            return Results.Json(new { ok = true, job });
        });

        app.MapGet("/api/admin/not-placed/{file}", (string file, SharedLibrary library) =>
        {
            var safe = Path.GetFileName(file);
            var path = Path.Combine(library.NotPlacedDir, safe);
            return safe.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) && File.Exists(path)
                ? Results.File(path, "text/csv", safe)
                : Results.NotFound();
        });
    }

    private static void CleanOldUploads(string folder)
    {
        foreach (var f in Directory.GetFiles(folder, "*.part"))
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(f) > TimeSpan.FromHours(6))
                try { File.Delete(f); } catch (IOException) { }
    }

    private static RouteHandlerBuilder WithChunkSizeLimit(this RouteHandlerBuilder b) =>
        b.WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(ChunkBytes + 1024 * 1024));
}
