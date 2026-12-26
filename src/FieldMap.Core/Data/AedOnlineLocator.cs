using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FieldMap.Core.Data;

/// <summary>
/// Places AED sites the offline address search couldn't, using free official services (for computers with internet,
/// such as the Field Map web server):
/// <list type="bullet">
/// <item>BC addresses: the Province's BC Address Geocoder (geocoder.api.gov.bc.ca), which covers every civic address in
/// BC and understands BC Assessment-style abbreviations ("WY", "HW", "BV").</item>
/// <item>Calgary sites listed by name and street only: the City of Calgary's open data (schools list, business
/// licences), matched by name and only on the street the list gives.</item>
/// </list>
/// Only confident matches are used; the rest stay without a position. Each placed row's LocationMethod names the
/// source and record.
/// </summary>
public sealed partial class AedOnlineLocator
{
    public const string BcGeocoder = "https://geocoder.api.gov.bc.ca/addresses.json";
    public const string CalgarySchools = "https://data.calgary.ca/resource/fd9t-tdn2.json";
    public const string CalgaryLicences = "https://data.calgary.ca/resource/vdjc-pybd.json";

    private readonly HttpClient _http;
    private List<(string Name, string Address, double Lat, double Lon)>? _schools;

    public AedOnlineLocator(HttpClient http) => _http = http;

    /// <summary>Pause between requests, to be gentle with the free services.</summary>
    public TimeSpan Delay { get; set; } = TimeSpan.FromMilliseconds(100);

    public sealed record Report(int Bc, int Calgary, int Tried, string? Problem);

    public async Task<Report> LocateAsync(IReadOnlyList<AedRow> rows, CancellationToken cancel)
    {
        int bc = 0, calgary = 0, tried = 0, failures = 0;
        string? problem = null;
        foreach (var row in rows.Where(r => !r.HasPosition))
        {
            cancel.ThrowIfCancellationRequested();
            var where = Where(row);
            if (where == Area.None) continue;
            tried++;
            try
            {
                if (where == Area.Bc && await PlaceBcAsync(row, cancel)) bc++;
                else if (where == Area.Calgary && await PlaceCalgaryAsync(row, cancel)) calgary++;
                failures = 0;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException && !cancel.IsCancellationRequested)
            {
                problem = ex.Message;
                // A service that's down (or no internet): stop after a few failures in a row instead of waiting on every row.
                if (++failures >= 5) break;
            }
            if (Delay > TimeSpan.Zero) await Task.Delay(Delay, cancel);
        }
        return new Report(bc, calgary, tried, failures >= 5 ? problem : null);
    }

    // ------------------------------------------------------------------ where a row is

    private enum Area { None, Bc, Calgary }

    /// <summary>"…, 100 Mile House, BC" → town and province, from the columns or the end of the address.</summary>
    internal static (string Town, string Province) TownOf(AedRow row)
    {
        var parts = row.FullAddress.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).ToList();
        var province = row.Province.Length > 0 ? row.Province : parts.LastOrDefault(p => ProvinceRx().IsMatch(p)) ?? "";
        var town = row.City;
        if (town.Length == 0)
        {
            var i = parts.FindLastIndex(p => ProvinceRx().IsMatch(p));
            if (i > 0) town = parts[i - 1];
            else if (parts.Count >= 2) town = parts[^1];
        }
        return (town, province);
    }

    private static Area Where(AedRow row)
    {
        var (town, province) = TownOf(row);
        var p = Norm(province);
        if (Norm(town) == "calgary" && (p.Length == 0 || p is "ab" or "alberta")) return Area.Calgary;
        if (p is "bc" or "britishcolumbia") return Area.Bc;
        return Area.None;
    }

    [GeneratedRegex(@"^(BC|B\.C\.|British Columbia|AB|Alta\.?|Alberta)$", RegexOptions.IgnoreCase)]
    private static partial Regex ProvinceRx();

    // ------------------------------------------------------------------ BC Address Geocoder

    private static readonly Dictionary<string, string> BcTypes = new()
    {
        ["rd"] = "road", ["st"] = "street", ["av"] = "avenue", ["ave"] = "avenue", ["dr"] = "drive", ["hw"] = "highway", ["hwy"] = "highway",
        ["wy"] = "way", ["bv"] = "boulevard", ["blvd"] = "boulevard", ["cr"] = "crescent", ["cres"] = "crescent", ["pl"] = "place", ["ln"] = "lane",
        ["py"] = "parkway", ["pky"] = "parkway", ["lk"] = "lake", ["mt"] = "mount", ["zero"] = "0", ["ga"] = "gate"
    };

    /// <summary>"2ND FL 3999 HENNING DRIVE DR" → "3999 HENNING DRIVE"; drops "Other" and doubled street types.</summary>
    internal static string CleanBcAddress(string address)
    {
        var a = Regex.Replace(address, @"\bOther\b", "");
        a = Regex.Replace(a, @"^\s*\d+(ST|ND|RD|TH)\s+FL(OOR)?\s+", "", RegexOptions.IgnoreCase);
        a = Regex.Replace(a, @"\b(WAY WY|DRIVE DR|ROAD RD|STREET ST|AVENUE AV|HIGHWAY HW|BOULEVARD BV)\b", m => m.Value.Split(' ')[0], RegexOptions.IgnoreCase);
        return Regex.Replace(a, @"\s+", " ").Trim();
    }

    private static string StreetKey(string address)
    {
        var a = Regex.Replace(address.Split(',')[0], @"^UNIT \S+ -- ", "", RegexOptions.IgnoreCase);
        var words = Words(a).Select(w => Regex.Replace(w, @"^(\d+)(st|nd|rd|th)$", "$1")).Where(w => !Regex.IsMatch(w, @"^\d+[a-z]?$")).Select(w => BcTypes.TryGetValue(w, out var f) ? f : w)
            .Where(w => w is not ("n" or "s" or "e" or "w" or "north" or "south" or "east" or "west"));
        return string.Join(' ', words);
    }

    private async Task<bool> PlaceBcAsync(AedRow row, CancellationToken cancel)
    {
        var (town, _) = TownOf(row);
        (int Score, string Precision, string Full, double Lat, double Lon, string Locality)? best = null;
        foreach (var q in new[] { row.FullAddress, CleanBcAddress(row.FullAddress) }.Distinct())
        {
            var url = $"{BcGeocoder}?addressString={Uri.EscapeDataString(q)}&maxResults=1&locationDescriptor=accessPoint&provinceCode=BC";
            using var doc = JsonDocument.Parse(await _http.GetStringAsync(url, cancel));
            var features = doc.RootElement.GetProperty("features");
            if (features.GetArrayLength() == 0) continue;
            var f = features[0];
            var p = f.GetProperty("properties");
            var c = f.GetProperty("geometry").GetProperty("coordinates");
            var cand = (p.GetProperty("score").GetInt32(), p.GetProperty("matchPrecision").GetString() ?? "", p.GetProperty("fullAddress").GetString() ?? "",
                c[1].GetDouble(), c[0].GetDouble(), p.TryGetProperty("localityName", out var l) ? l.GetString() ?? "" : "");
            if (best == null || cand.Item1 > best.Value.Score) best = cand;
        }
        if (best is not { } b) return false;
        var nt = Norm(town);
        var sameTown = nt.Length == 0 || Norm(b.Locality) == nt || Norm(b.Locality).Contains(nt) || nt.Contains(Norm(b.Locality));
        var listed = StreetKey(CleanBcAddress(row.Address.Length > 0 ? row.Address : row.FullAddress));
        var found = StreetKey(b.Full);
        var sameStreet = listed == found || Similarity(listed, found) >= 0.85;
        var exact = b.Precision is "CIVIC_NUMBER" or "UNIT";
        string? kind = null;
        if (b.Precision == "SITE" && b.Score >= 95) kind = "named site";
        // In rural BC the mailing town often differs from the locality name: then the street has to be the same street.
        else if ((exact || b.Precision == "BLOCK") && ((b.Score >= 80 && sameTown && sameStreet) || (b.Score >= 88 && sameStreet) || (b.Score >= 95 && sameTown)))
            kind = exact ? "civic number" : "block, approximate";
        if (kind == null) return false;
        (row.Lat, row.Lon) = (b.Lat, b.Lon);
        row.LocationMethod = $"BC Address Geocoder: {b.Full} ({kind}, score {b.Score})";
        return true;
    }

    // ------------------------------------------------------------------ City of Calgary open data

    private static readonly Dictionary<string, string> CalgaryTypes = new()
    {
        ["avenue"] = "av", ["ave"] = "av", ["street"] = "st", ["road"] = "rd", ["drive"] = "dr", ["boulevard"] = "bv", ["blvd"] = "bv", ["trail"] = "tr",
        ["way"] = "wy", ["crescent"] = "cr", ["place"] = "pl", ["gate"] = "ga", ["hill"] = "hl", ["court"] = "co", ["circle"] = "ci", ["close"] = "cl",
        ["parkway"] = "py", ["square"] = "sq", ["link"] = "li", ["green"] = "gr", ["rise"] = "ri", ["common"] = "cm", ["landing"] = "ld",
        ["mews"] = "me", ["terrace"] = "te", ["view"] = "vw", ["park"] = "pa", ["bay"] = "ba", ["manor"] = "mr", ["point"] = "pt"
    };

    /// <summary>"29th Avenue N.E." and "29 AV NE" → "29 av ne".</summary>
    internal static List<string> CalgaryStreet(string s)
    {
        s = Regex.Replace(s, @"\b([NS])\.?\s*([EW])\b\.?", "$1$2", RegexOptions.IgnoreCase);
        return Words(s).Select(w => Regex.Replace(w, @"^(\d+)(st|nd|rd|th)$", "$1")).Select(w => CalgaryTypes.TryGetValue(w, out var t) ? t : w)
            .Where(w => w is not ("calgary" or "ab" or "alberta")).ToList();
    }

    private static readonly HashSet<string> NameStop = new() { "the", "of", "and", "ltd", "inc", "limited", "corp", "corporation", "co", "company", "canada", "calgary", "school", "church", "centre", "center", "llp", "group", "services", "systems" };
    private static readonly HashSet<string> SchoolStop = new() { "cbe", "cssd", "school", "the", "of", "and", "catholic", "high", "junior", "elementary", "senior" };
    private static IEnumerable<string> Saint(IEnumerable<string> words) => words.Select(w => w is "st" or "ste" ? "saint" : w);

    private async Task<bool> PlaceCalgaryAsync(AedRow row, CancellationToken cancel)
    {
        var streetText = (row.Address.Length > 0 ? row.Address : row.FullAddress).Split(',')[0];
        var street = CalgaryStreet(streetText);
        if (street.Count == 0) return false;
        bool OnStreet(string address) => street.All(CalgaryStreet(address.Replace(" - ", " ")).Contains);

        // Schools: the City's list of every school, with its address and position.
        _schools ??= (await _http.GetFromJsonAsync<List<JsonElement>>($"{CalgarySchools}?$limit=5000", cancel) ?? new())
            .Where(e => e.TryGetProperty("point", out _))
            .Select(e => (S(e, "name"), S(e, "address_ab"), e.GetProperty("point").GetProperty("coordinates")[1].GetDouble(), e.GetProperty("point").GetProperty("coordinates")[0].GetDouble()))
            .ToList();
        var want = Saint(Words(row.Name)).Where(w => !SchoolStop.Contains(w)).ToList();
        if (want.Count > 0)
        {
            var school = _schools.Select(s => (s, Overlap: want.Count(w => Saint(Words(s.Name)).Contains(w)) / (double)want.Count))
                .Where(x => x.Overlap >= 0.75 && OnStreet(x.s.Address)).OrderByDescending(x => x.Overlap).FirstOrDefault();
            if (school.s.Name != null)
            {
                (row.Lat, row.Lon) = (school.s.Lat, school.s.Lon);
                row.LocationMethod = $"City of Calgary schools list: {school.s.Name}, {school.s.Address}";
                return true;
            }
        }

        // Businesses: current business licences with that name on that street.
        var words = Words(row.Name).Where(w => !NameStop.Contains(w) && w.Length > 2).ToList();
        if (words.Count == 0) words = Words(row.Name).Where(w => w.Length > 2).ToList();
        if (words.Count == 0) return false;
        var key = words.OrderByDescending(w => w.Length).First().ToUpperInvariant().Replace("'", "''");
        var url = $"{CalgaryLicences}?$where={Uri.EscapeDataString($"upper(tradename) like '%{key}%'")}&$limit=200";
        var hits = (await _http.GetFromJsonAsync<List<JsonElement>>(url, cancel) ?? new())
            .Where(e => e.TryGetProperty("point", out _))
            .Select(e => (Name: S(e, "tradename"), Address: S(e, "address"), Point: e.GetProperty("point").GetProperty("coordinates")))
            .Select(e => (e, Overlap: words.Count(w => Words(e.Name).Contains(w)) / (double)words.Count))
            .Where(x => x.Overlap >= 0.6 && OnStreet(Regex.Replace(x.e.Address, @"^#?\S+\s+(?=\d)", "")))
            .OrderByDescending(x => x.Overlap).ToList();
        if (hits.Count == 0) return false;
        var bestHit = hits[0].e;
        var others = hits.Where(h => h.Overlap == hits[0].Overlap).Select(h => h.e.Address).Distinct().Count();
        (row.Lat, row.Lon) = (bestHit.Point[1].GetDouble(), bestHit.Point[0].GetDouble());
        row.LocationMethod = $"City of Calgary business licence: {bestHit.Name}, {bestHit.Address}" + (others > 1 ? $" (one of {others} on that street)" : "");
        return true;
    }

    // ------------------------------------------------------------------ helpers

    private static string S(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static string Norm(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    internal static List<string> Words(string s) =>
        Regex.Split(s.ToLowerInvariant().Replace("'", "").Replace("’", ""), @"[^a-z0-9]+").Where(w => w.Length > 0).ToList();

    /// <summary>Similarity 0–1 of two strings (1 − edit distance / longer length).</summary>
    private static double Similarity(string a, string b)
    {
        if (a.Length == 0 && b.Length == 0) return 1;
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return 1 - d[a.Length, b.Length] / (double)Math.Max(a.Length, b.Length);
    }
}
