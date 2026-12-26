using System.Net;
using System.Text;
using FieldMap.Core.Data;

namespace FieldMap.Tests;

public class AedOnlineLocatorTests
{
    /// <summary>Answers like the real services, from canned replies keyed by a piece of the request URL.</summary>
    private sealed class FakeServices : HttpMessageHandler
    {
        public readonly List<string> Requests = new();
        public Func<string, string?> Reply = _ => null;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var url = Uri.UnescapeDataString(request.RequestUri!.ToString());
            Requests.Add(url);
            var body = Reply(url);
            return Task.FromResult(body == null
                ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }

    private static string Geocoded(string full, string precision, int score, string locality, double lon, double lat) =>
        $$$"""{"features":[{"geometry":{"coordinates":[{{{lon}}},{{{lat}}}]},"properties":{"fullAddress":"{{{full}}}","score":{{{score}}},"matchPrecision":"{{{precision}}}","localityName":"{{{locality}}}"}}]}""";

    [Fact]
    public void BC_Assessment_style_addresses_are_cleaned_up()
    {
        Assert.Equal("3999 HENNING DRIVE, Burnaby, BC", AedOnlineLocator.CleanBcAddress("2ND FL 3999 HENNING DRIVE DR, Burnaby, BC"));
        Assert.Equal("7020 POWELL , Powell River, BC", AedOnlineLocator.CleanBcAddress("7020 POWELL Other, Powell River, BC"));
        Assert.Equal("100 PROGRESS WAY, Delta, BC", AedOnlineLocator.CleanBcAddress("100 PROGRESS WAY WY, Delta, BC"));
        Assert.Equal(new[] { "29", "av", "ne" }, AedOnlineLocator.CalgaryStreet("29th Avenue N.E."));
        Assert.Equal(new[] { "29", "av", "ne" }, AedOnlineLocator.CalgaryStreet("29 AV NE"));
        Assert.Equal(("Terrace", "BC"), AedOnlineLocator.TownOf(new AedRow { Address = "3210 SCHOOL ST, Terrace, BC" }));
    }

    [Fact]
    public async Task BC_rows_are_placed_only_on_confident_matches()
    {
        var fake = new FakeServices
        {
            Reply = url =>
                url.Contains("SCHOOL ST") ? Geocoded("3210 School St, Terrace, BC", "CIVIC_NUMBER", 100, "Terrace", -128.576, 54.515) :
                // Rural mailing town differs from the locality: fine, because it's the same street.
                url.Contains("LITTLE GREEN") ? Geocoded("6453 Little Green Lake Rd, Watch Lake, BC", "BLOCK", 93, "Watch Lake", -121.099, 51.473) :
                // A different street in a different town: not used.
                url.Contains("POPLAR") ? Geocoded("1 Poplar St, Lake Cowichan, BC", "BLOCK", 89, "Lake Cowichan", -124.05, 48.82) :
                url.Contains("GOLF COURSE") ? Geocoded("Rock Creek, BC", "LOCALITY", 56, "Rock Creek", -119.0, 49.05) : null
        };
        var rows = new List<AedRow>
        {
            new() { Name = "Hall", Address = "3210 SCHOOL ST, Terrace, BC" },
            new() { Name = "Watch Lake", Address = "6453 LITTLE GREEN LK RD E, 70 Mile House, BC" },
            new() { Name = "Fuller Lake", Address = "1 POPLAR RD RD, Chemainus, BC" },
            new() { Name = "Golf", Address = "GOLF COURSE, Rock Creek, BC" },
            new() { Name = "Has coordinates", Address = "1 Main St, Terrace, BC", Lat = 54.5, Lon = -128.6 },
            new() { Name = "Elsewhere", Address = "1 Main St, Regina, SK" },
        };
        var report = await new AedOnlineLocator(new HttpClient(fake)) { Delay = TimeSpan.Zero }.LocateAsync(rows, CancellationToken.None);

        Assert.Equal(2, report.Bc);
        Assert.Equal(4, report.Tried);
        Assert.Equal(54.515, rows[0].Lat);
        Assert.Contains("BC Address Geocoder: 3210 School St, Terrace, BC (civic number, score 100)", rows[0].LocationMethod);
        Assert.True(rows[1].HasPosition);
        Assert.False(rows[2].HasPosition);
        Assert.False(rows[3].HasPosition);
        Assert.DoesNotContain(fake.Requests, u => u.Contains("Regina") || u.Contains("1 Main St"));
    }

    [Fact]
    public async Task Calgary_rows_are_matched_by_name_on_the_listed_street()
    {
        var fake = new FakeServices
        {
            Reply = url =>
                url.Contains("fd9t-tdn2") ? """[{"name":"Bishop McNally High School","address_ab":"5700 Falconridge Boulevard N.E","point":{"coordinates":[-113.95,51.09]}}]""" :
                url.Contains("NOVATEL") ? """[{"tradename":"NOVATEL","address":"10921 14 ST NE","point":{"coordinates":[-114.03,51.15]}}]""" :
                url.Contains("vdjc-pybd") ? "[]" : null
        };
        var rows = new List<AedRow>
        {
            new() { Name = "Bishop McNally High School", Address = "Falconridge Boulevard NE", City = "Calgary", Province = "AB" },
            new() { Name = "Novatel Inc.", Address = "14th Street NE, Calgary, AB" },
            new() { Name = "Novatel Inc.", Address = "17th Avenue SW, Calgary, AB" }, // same name, other street: not placed
        };
        var report = await new AedOnlineLocator(new HttpClient(fake)) { Delay = TimeSpan.Zero }.LocateAsync(rows, CancellationToken.None);

        Assert.Equal(2, report.Calgary);
        Assert.Equal(51.09, rows[0].Lat);
        Assert.StartsWith("City of Calgary schools list: Bishop McNally", rows[0].LocationMethod);
        Assert.Equal("City of Calgary business licence: NOVATEL, 10921 14 ST NE", rows[1].LocationMethod);
        Assert.False(rows[2].HasPosition);
    }

    [Fact]
    public async Task A_service_that_is_down_stops_the_lookup_with_the_reason()
    {
        var fake = new FakeServices();
        var rows = Enumerable.Range(1, 20).Select(i => new AedRow { Name = $"Site {i}", Address = $"{i} MAIN ST, Terrace, BC" }).ToList();
        var report = await new AedOnlineLocator(new HttpClient(fake)) { Delay = TimeSpan.Zero }.LocateAsync(rows, CancellationToken.None);
        Assert.NotNull(report.Problem);
        Assert.Equal(5, report.Tried);
        Assert.All(rows, r => Assert.False(r.HasPosition));
    }
}
