using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using IncidentReporting.Templates;

namespace FieldMap.Web;

/// <summary>
/// The Field Toolkit tools on the web: checklist templates and the radio reference (the Toolkit's own content files),
/// and Incident Report Manager's report forms. Each is one JSON document, cached by the phones for offline use.
/// </summary>
public static class ToolkitApi
{
    private static readonly JsonSerializerOptions Camel = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Every report form, grouped the way the Windows app lists them.</summary>
    public static byte[] Forms() => JsonSerializer.SerializeToUtf8Bytes(new
    {
        forms = FormCatalog.All.Select(f => new
        {
            f.Code, f.Name, f.Category, f.Description,
            sections = f.Sections.Select(s => new
            {
                s.Title,
                fields = s.Fields.Select(x => new
                {
                    x.Key, x.Label, type = x.Type.ToString(), x.Required,
                    options = x.Options.Count > 0 ? x.Options : null,
                    x.Hint
                })
            })
        })
    }, Camel);

    /// <summary>Checklist templates and the radio reference, from the Toolkit's content files (comments allowed).</summary>
    public static byte[] Content(string? checklistsPath, string? radioPath)
    {
        static JsonNode? Read(string? path)
        {
            if (path == null || !File.Exists(path))
                return null;
            return JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        var checklists = Read(checklistsPath)?["items"];
        var radio = Read(radioPath);
        return JsonSerializer.SerializeToUtf8Bytes(new JsonObject
        {
            ["checklists"] = checklists?.DeepClone() ?? new JsonArray(),
            ["radio"] = radio?.DeepClone()
        });
    }

    public static void Map(WebApplication app)
    {
        var env = app.Services.GetRequiredService<IWebHostEnvironment>();
        string? Find(string name) => new[] { Path.Combine(env.ContentRootPath, "Content", name), Path.Combine(AppContext.BaseDirectory, "Content", name) }.FirstOrDefault(File.Exists);
        Serve(app, "/api/report/forms", Forms());
        Serve(app, "/api/toolkit", Content(Find("checklists.json"), Find("radio.json")));
    }

    private static void Serve(WebApplication app, string path, byte[] bytes)
    {
        var etag = "\"" + Convert.ToHexString(SHA256.HashData(bytes))[..16] + "\"";
        app.MapGet(path, (HttpContext http) =>
        {
            http.Response.Headers.ETag = etag;
            http.Response.Headers.CacheControl = "private, no-cache";
            if (http.Request.Headers.IfNoneMatch == etag)
                return Results.StatusCode(StatusCodes.Status304NotModified);
            return Results.Bytes(bytes, "application/json");
        });
    }
}
