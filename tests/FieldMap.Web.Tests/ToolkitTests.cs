using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace FieldMap.Web.Tests;

/// <summary>The Field Toolkit tools on the web: report forms (Incident Report Manager's catalogue) and toolkit content.</summary>
public sealed class ToolkitTests : IClassFixture<ServerFixture>
{
    private readonly HttpClient _http;

    public ToolkitTests(ServerFixture fx) => _http = fx.Default.CreateClient();

    [Fact]
    public async Task Report_forms_are_the_windows_apps_forms()
    {
        var res = await _http.GetAsync("/api/report/forms");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var forms = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("forms").EnumerateArray().ToList();
        Assert.Equal(IncidentReporting.Templates.FormCatalog.All.Count, forms.Count);
        var general = forms.Single(f => f.GetProperty("code").GetString() == "GEN-100");
        var fields = general.GetProperty("sections").EnumerateArray().SelectMany(s => s.GetProperty("fields").EnumerateArray()).ToList();
        var title = fields.First(f => f.GetProperty("key").GetString() == "title");
        Assert.True(title.GetProperty("required").GetBoolean());
        Assert.Equal("Text", title.GetProperty("type").GetString());
        var category = fields.First(f => f.GetProperty("key").GetString() == "incident_category");
        Assert.Equal("Choice", category.GetProperty("type").GetString());
        Assert.Contains("Vehicle", category.GetProperty("options").EnumerateArray().Select(o => o.GetString()));

        // Phones keep a copy: unchanged forms answer 304.
        var again = new HttpRequestMessage(HttpMethod.Get, "/api/report/forms");
        again.Headers.TryAddWithoutValidation("If-None-Match", res.Headers.ETag!.Tag);
        Assert.Equal(HttpStatusCode.NotModified, (await _http.SendAsync(again)).StatusCode);
    }

    [Fact]
    public async Task Toolkit_content_has_checklists_and_the_radio_reference()
    {
        var doc = await _http.GetFromJsonAsync<JsonElement>("/api/toolkit");
        var checklists = doc.GetProperty("checklists").EnumerateArray().ToList();
        Assert.Contains(checklists, c => c.GetProperty("name").GetString() == "Vehicle pre-trip check" && c.GetProperty("lines").GetArrayLength() > 5);
        var radio = doc.GetProperty("radio");
        Assert.Contains(radio.GetProperty("prowords").EnumerateArray(), p => p.GetProperty("word").GetString() == "OVER");
        Assert.Contains(radio.GetProperty("formats").EnumerateArray(), f => f.GetProperty("name").GetString()!.StartsWith("METHANE"));
    }

    [Fact]
    public async Task Home_screen_and_tools_are_served()
    {
        var index = await _http.GetStringAsync("/");
        Assert.Contains("id=\"home\"", index);
        Assert.Contains("btn-home", index);
        foreach (var js in new[] { "home", "report", "timers", "toolkit" })
            Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync($"/js/{js}.js")).StatusCode);
    }
}
