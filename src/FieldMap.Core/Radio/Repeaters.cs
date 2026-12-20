using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using FieldMap.Core.Geo;
using Shared.Core;

namespace FieldMap.Core.Radio;

/// <summary>Where a repeater on the map came from.</summary>
public enum RepeaterSource
{
    /// <summary>The organisation's own fixed repeaters.</summary>
    Own,
    /// <summary>Portable or temporary repeaters set up for an event.</summary>
    Event,
    /// <summary>Amateur repeaters from the user's own list (club or coordinator CSV).</summary>
    Amateur,
    /// <summary>RepeaterBook data the user downloaded with their own account.</summary>
    RepeaterBook,
    /// <summary>Licensed land-mobile stations from ISED's spectrum data.</summary>
    Licensed
}

/// <summary>A repeater (or base station) shown on the map, with what's needed to talk through it and predict coverage.</summary>
public sealed class Repeater
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public RepeaterSource Source { get; set; } = RepeaterSource.Own;
    /// <summary>File or list it came from (re-importing the same file replaces its entries).</summary>
    public string SourceName { get; set; } = "";
    public string Name { get; set; } = "";
    public string CallSign { get; set; } = "";
    public double Lat { get; set; }
    public double Lon { get; set; }
    /// <summary>Repeater transmit frequency (what you listen on), MHz.</summary>
    public double OutputMHz { get; set; }
    /// <summary>Repeater receive frequency (what you transmit on), MHz; null for simplex.</summary>
    public double? InputMHz { get; set; }
    /// <summary>Access tone/code as written: "CTCSS 100.0", "DCS 023", "NAC 293", "CC 1".</summary>
    public string Tone { get; set; } = "";
    /// <summary>FM, DMR, P25, NXDN, D-STAR, Fusion…</summary>
    public string Mode { get; set; } = "FM";
    public double? AntennaHeightM { get; set; }
    public double? ErpWatts { get; set; }
    public string Owner { get; set; } = "";
    public string Notes { get; set; } = "";
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;

    public GeoPoint Point => new(Lat, Lon);
    public double? OffsetMHz => InputMHz is { } i ? Math.Round(i - OutputMHz, 4) : null;
    public string Label => CallSign.Length > 0 ? CallSign : Name.Length > 0 ? Name : $"{OutputMHz:0.000#}";

    public string FrequencyText =>
        $"{OutputMHz:0.000#} MHz" + (OffsetMHz is { } o && Math.Abs(o) > 0.0001 ? $" ({(o > 0 ? "+" : "−")}{Math.Abs(o):0.0##})" : "") +
        (Tone.Length > 0 ? " " + Tone : "");

    /// <summary>
    /// What to set on a radio, in reading order: the listen frequency (Main: shown huge), then transmit with the shift,
    /// the access tone and the mode. Used for the dial-in card in Field Map and Field Toolkit.
    /// </summary>
    public IEnumerable<(string Text, bool Main)> DialIn()
    {
        var inv = CultureInfo.InvariantCulture;
        yield return (OutputMHz.ToString("0.000", inv), true);
        if (InputMHz is { } input && Math.Abs(input - OutputMHz) > 0.0001)
        {
            var off = input - OutputMHz;
            var standard = Math.Abs(Math.Abs(off) - 0.6) < 0.001 || Math.Abs(Math.Abs(off) - 5) < 0.001 || Math.Abs(Math.Abs(off) - 1.6) < 0.001;
            var shift = standard ? $"{(off > 0 ? "+" : "−")}{Math.Abs(off).ToString("0.0##", inv)} shift" : "split";
            yield return ($"Transmit {input.ToString("0.000", inv)}  ({shift})", false);
        }
        else
            yield return ("Simplex (transmit on the same frequency)", false);
        yield return (Tone.Length > 0 ? $"Tone {Tone}" : "No access tone listed", false);
        if (Mode.Length > 0 && Mode != "FM")
            yield return ($"Mode {Mode}", false);
    }

    public static string SourceLabel(RepeaterSource s) => s switch
    {
        RepeaterSource.Own => "Our repeater",
        RepeaterSource.Event => "Event repeater",
        RepeaterSource.Amateur => "Amateur (my list)",
        RepeaterSource.RepeaterBook => "RepeaterBook",
        RepeaterSource.Licensed => "Licensed (ISED)",
        _ => s.ToString()
    };
}

/// <summary>The repeaters on this computer (repeaters.json), shared by every map window.</summary>
public sealed class RepeaterStore
{
    private JsonListStore<Repeater> _store;
    private readonly string? _path;

    public RepeaterStore(string? path)
    {
        _path = path;
        _store = new JsonListStore<Repeater>(path);
        _store.Changed += Forward;
    }

    /// <summary>The file Field Map and Field Toolkit share (in Field Map's settings folder).</summary>
    public static string SharedPath(string localAppData) => Path.Combine(localAppData, "FieldMap", "repeaters.json");

    public IReadOnlyList<Repeater> All => _store.Items;
    public string? LoadError => _store.LoadError;

    public event EventHandler? Changed;

    private void Forward(object? sender, EventArgs e) => Changed?.Invoke(this, e);

    /// <summary>Reads the file again (the other app changed it). Returns false when it couldn't be read.</summary>
    public bool Reload()
    {
        if (_path == null)
            return false;
        var fresh = new JsonListStore<Repeater>(_path);
        if (fresh.LoadError != null)
            return false;
        _store.Changed -= Forward;
        _store = fresh;
        _store.Changed += Forward;
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public Repeater? Find(string id) => _store.Items.FirstOrDefault(r => r.Id == id);

    public void Save(Repeater r)
    {
        r.UpdatedUtc = DateTime.UtcNow;
        var i = _store.Items.FindIndex(x => x.Id == r.Id);
        if (i >= 0)
            _store.Items[i] = r;
        else
            _store.Items.Add(r);
        _store.Save();
    }

    public void Remove(string id)
    {
        if (_store.Items.RemoveAll(r => r.Id == id) > 0)
            _store.Save();
    }

    /// <summary>Replaces everything previously imported from the same source and file with <paramref name="items"/>.</summary>
    public int ReplaceImport(RepeaterSource source, string sourceName, IReadOnlyCollection<Repeater> items)
    {
        _store.Items.RemoveAll(r => r.Source == source && string.Equals(r.SourceName, sourceName, StringComparison.OrdinalIgnoreCase));
        foreach (var r in items)
        {
            r.Source = source;
            r.SourceName = sourceName;
        }
        _store.Items.AddRange(items);
        _store.Save();
        return items.Count;
    }

    /// <summary>As <see cref="ReplaceImport"/> for a list read from several files: each <see cref="Repeater.SourceName"/> group replaces its own earlier import.</summary>
    public int ReplaceImports(RepeaterSource source, IReadOnlyCollection<Repeater> items)
    {
        var groups = items.GroupBy(r => r.SourceName, StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var g in groups)
            _store.Items.RemoveAll(r => r.Source == source && string.Equals(r.SourceName, g.Key, StringComparison.OrdinalIgnoreCase));
        foreach (var r in items)
            r.Source = source;
        _store.Items.AddRange(items);
        _store.Save();
        return items.Count;
    }

    /// <summary>
    /// Replaces a set brought in from elsewhere (the shared data server): removes the repeaters with
    /// <paramref name="previousIds"/> and any with the same ids as <paramref name="items"/>, then adds the items.
    /// </summary>
    public void ReplaceById(IEnumerable<string> previousIds, IReadOnlyCollection<Repeater> items)
    {
        var drop = new HashSet<string>(previousIds);
        drop.UnionWith(items.Select(r => r.Id));
        _store.Items.RemoveAll(r => drop.Contains(r.Id));
        _store.Items.AddRange(items);
        _store.Save();
    }

    public int RemoveSource(RepeaterSource source)
    {
        var n = _store.Items.RemoveAll(r => r.Source == source);
        if (n > 0)
            _store.Save();
        return n;
    }
}

/// <summary>Reads repeater lists: any CSV with recognisable columns, RepeaterBook JSON exports, and ISED land-mobile data.</summary>
public static class RepeaterImport
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>
    /// A CSV with a header row. Columns are matched loosely: latitude/longitude (decimal or DMS), output/frequency/rx,
    /// input/tx or offset, tone/ctcss/pl/dcs/nac, call sign, name/location, mode, antenna height, ERP/power, owner, notes.
    /// </summary>
    public static List<Repeater> ReadCsv(string path, List<string>? warnings = null) => ReadCsv(path, null, warnings);

    /// <summary>
    /// As <see cref="ReadCsv(string, List{string}?)"/>, and also lists without coordinates, such as RepeaterBook's
    /// CHIRP or RT Systems exports: each row is then placed with <paramref name="locate"/> from the town names in its
    /// name, location and comment columns (marked approximate). Rows that can't be placed are left out and counted
    /// in <paramref name="warnings"/>.
    /// </summary>
    public static List<Repeater> ReadCsv(string path, Func<string, (GeoPoint Point, string Place)?>? locate, List<string>? warnings)
    {
        var rows = Csv.Parse(File.ReadAllText(path));
        if (rows.Count < 2)
            throw new InvalidDataException("The file has no data rows.");
        var header = rows[0].Select(h => Regex.Replace(h.Trim().ToLowerInvariant(), @"[^a-z0-9]+", " ").Trim()).ToList();
        if (header.Contains("duplex") && (header.Contains("rtonefreq") || header.Contains("tone")))
            return ReadChirp(rows, header, locate, warnings);
        if (IsRepeaterBookCsv(header))
            return ReadRepeaterBook(new[] { path }, locate, warnings);
        int Col(params string[] names)
        {
            foreach (var n in names)
            {
                var i = header.FindIndex(h => h == n);
                if (i >= 0)
                    return i;
            }
            foreach (var n in names)
            {
                var i = header.FindIndex(h => h.Split(' ').Contains(n) || h.StartsWith(n + " ", StringComparison.Ordinal));
                if (i >= 0)
                    return i;
            }
            return -1;
        }
        int lat = Col("latitude", "lat"), lon = Col("longitude", "long", "lon", "lng");
        int output = Col("output", "output frequency", "frequency", "freq", "rx", "receive", "downlink", "rx frequency");
        int input = Col("input", "input frequency", "input freq", "tx", "transmit", "uplink", "tx frequency");
        int offset = Col("offset", "shift");
        int tone = Col("tone", "ctcss", "pl", "access", "dcs", "nac", "uplink tone", "tone up");
        int call = Col("call sign", "callsign", "call");
        int name = Col("name", "location", "site", "landmark", "nearest city", "city");
        int mode = Col("mode", "type", "emission");
        int height = Col("antenna height", "height", "agl", "hagl");
        int erp = Col("erp", "power", "watts");
        int owner = Col("owner", "licensee", "sponsor", "club", "trustee");
        int notes = Col("notes", "comment", "comments", "remarks");
        if ((lat < 0 || lon < 0) && locate == null)
            throw new InvalidDataException("No latitude/longitude columns were found. Lists without coordinates can be imported in Field Map, which places them by town name.");
        if (output < 0)
            throw new InvalidDataException("No frequency column (output, frequency or rx) was found.");
        int city = Col("nearest city", "city", "location", "county");
        var unplaced = 0;

        string Get(List<string> row, int i) => i >= 0 && i < row.Count ? row[i].Trim() : "";
        var list = new List<Repeater>();
        for (var r = 1; r < rows.Count; r++)
        {
            var row = rows[r];
            if (row.All(string.IsNullOrWhiteSpace))
                continue;
            if (ParseMHz(Get(row, output)) is not { } outMHz)
            {
                warnings?.Add($"Row {r + 1}: skipped (no frequency).");
                continue;
            }
            var located = "";
            if (ParseCoordinate(Get(row, lat), true) is not { } la || ParseCoordinate(Get(row, lon), false) is not { } lo)
            {
                if (locate?.Invoke(string.Join(", ", new[] { Get(row, city), Get(row, name), Get(row, notes) }.Where(x => x.Length > 0))) is not { } spot)
                {
                    unplaced++;
                    continue;
                }
                (la, lo, located) = (spot.Point.Lat, spot.Point.Lon, spot.Place);
            }
            // Western hemisphere data sometimes omits the minus sign.
            if (lo > 0 && lo > 100 && la > 40)
                lo = -lo;
            double? inMHz = ParseMHz(Get(row, input));
            if (inMHz == null && ParseOffset(Get(row, offset), outMHz) is { } off)
                inMHz = Math.Round(outMHz + off, 5);
            list.Add(new Repeater
            {
                Lat = la, Lon = lo, OutputMHz = outMHz, InputMHz = inMHz, Tone = NormalizeTone(Get(row, tone)),
                CallSign = Get(row, call).ToUpperInvariant(), Name = Get(row, name), Mode = Get(row, mode) is { Length: > 0 } m ? m : "FM",
                AntennaHeightM = ParseNumber(Get(row, height)), ErpWatts = ParseNumber(Get(row, erp)), Owner = Get(row, owner),
                Notes = Approx(Get(row, notes), located)
            });
        }
        if (unplaced > 0)
            warnings?.Add($"{unplaced} row(s) had no coordinates and no town name that's in the installed map data, so they were left out.");
        return list;
    }

    private static string Approx(string notes, string located) =>
        located.Length == 0 ? notes : string.Join(" · ", new[] { $"Position approximate (centre of {located})", notes }.Where(x => x.Length > 0));

    /// <summary>
    /// CHIRP-format CSV (also what RepeaterBook exports for CHIRP): Name, Frequency, Duplex (+/−/split), Offset, Tone
    /// (Tone/TSQL/DTCS), rToneFreq, cToneFreq, DtcsCode, Mode, Comment. It has no coordinates, so rows are placed by
    /// the town names in Name and Comment.
    /// </summary>
    private static List<Repeater> ReadChirp(List<List<string>> rows, List<string> header, Func<string, (GeoPoint Point, string Place)?>? locate, List<string>? warnings)
    {
        if (locate == null)
            throw new InvalidDataException("This is a CHIRP-style list without coordinates. Import it in Field Map, which places each repeater by its town name.");
        int Col(string n) => header.IndexOf(n);
        int name = Col("name"), freq = Col("frequency"), duplex = Col("duplex"), offset = Col("offset"), toneMode = Col("tone"),
            rTone = Col("rtonefreq"), cTone = Col("ctonefreq"), dcs = Col("dtcscode"), mode = Col("mode"), comment = Col("comment");
        string Get(List<string> row, int i) => i >= 0 && i < row.Count ? row[i].Trim() : "";
        var list = new List<Repeater>();
        var unplaced = 0;
        for (var r = 1; r < rows.Count; r++)
        {
            var row = rows[r];
            if (ParseMHz(Get(row, freq)) is not { } outMHz)
                continue;
            var off = ParseNumber(Get(row, offset)) ?? 0;
            double? inMHz = Get(row, duplex) switch
            {
                "+" => Math.Round(outMHz + off, 5),
                "-" => Math.Round(outMHz - off, 5),
                "split" when off > 1 => off,
                _ => null
            };
            var tone = Get(row, toneMode).ToUpperInvariant() switch
            {
                "TONE" => NormalizeTone(Get(row, rTone)),
                "TSQL" => NormalizeTone(Get(row, cTone).Length > 0 ? Get(row, cTone) : Get(row, rTone)),
                "DTCS" => NormalizeTone("D" + Get(row, dcs)),
                _ => ""
            };
            var label = Get(row, name);
            var text = Get(row, comment);
            if (locate(string.Join(", ", new[] { text, label }.Where(x => x.Length > 0))) is not { } spot)
            {
                unplaced++;
                continue;
            }
            var looksLikeCall = Regex.IsMatch(label, @"^V[A-GEOY]\d[A-Z]{1,3}$|^[A-Z]{1,2}\d[A-Z]{1,3}$", RegexOptions.IgnoreCase);
            list.Add(new Repeater
            {
                Lat = spot.Point.Lat, Lon = spot.Point.Lon, OutputMHz = outMHz, InputMHz = inMHz, Tone = tone,
                Mode = Get(row, mode).ToUpperInvariant() switch { "DV" => "D-STAR", "DN" => "Fusion", "DMR" => "DMR", _ => "FM" },
                CallSign = looksLikeCall ? label.ToUpperInvariant() : "", Name = looksLikeCall ? spot.Place : label,
                Notes = Approx(text, spot.Place)
            });
        }
        if (unplaced > 0)
            warnings?.Add($"{unplaced} row(s) had no town name that's in the installed map data, so they were left out.");
        return list;
    }

    /// <summary>
    /// Finds a town in free text ("Kamloops, BC – Mt Lolo", "VE7KAM Kamloops") from a list of places: the longest place
    /// name found as whole words wins. For lists that give a town but no coordinates.
    /// </summary>
    public static Func<string, (GeoPoint Point, string Place)?> PlaceLocator(IEnumerable<(string Name, GeoPoint Point)> places)
    {
        var byName = new Dictionary<string, (string Name, GeoPoint Point)>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in places)
            if (p.Name.Length >= 3)
                byName.TryAdd(Normalize(p.Name), p);
        var maxWords = byName.Keys.Select(k => k.Split(' ').Length).DefaultIfEmpty(1).Max();
        return text =>
        {
            var words = Normalize(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (var n = Math.Min(maxWords, words.Length); n >= 1; n--)
                for (var i = 0; i + n <= words.Length; i++)
                    if (byName.TryGetValue(string.Join(' ', words, i, n), out var hit))
                        return (hit.Point, hit.Name);
            return null;
        };

        static string Normalize(string s) => Regex.Replace(s.ToLowerInvariant().Replace("mt.", "mount").Replace("st.", "saint"), @"[^a-z0-9]+", " ").Trim();
    }

    /// <summary>
    /// A RepeaterBook API/JSON export ({"results": [{"Callsign", "Frequency", "Input Freq", "PL", "TSQ", "Lat", "Long",
    /// "Nearest City", "Landmark", "Use", "Operational Status", "DMR", "D-Star", …}]}), downloaded with the user's own
    /// RepeaterBook account. Off-air repeaters are left out.
    /// </summary>
    public static List<Repeater> ReadRepeaterBookJson(string path, List<string>? warnings = null)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var results = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement
            : doc.RootElement.TryGetProperty("results", out var r) ? r : throw new InvalidDataException("No \"results\" list in the RepeaterBook file.");
        string S(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : v.ToString() : "";
        bool Yes(JsonElement e, string name) => S(e, name) is "Yes" or "yes" or "1" or "true";
        var list = new List<Repeater>();
        var i = 0;
        foreach (var e in results.EnumerateArray())
        {
            i++;
            if (S(e, "Operational Status") is { Length: > 0 } status && !status.StartsWith("On", StringComparison.OrdinalIgnoreCase))
                continue;
            if (ParseCoordinate(S(e, "Lat"), true) is not { } la || ParseCoordinate(S(e, "Long"), false) is not { } lo || ParseMHz(S(e, "Frequency")) is not { } freq)
            {
                warnings?.Add($"Entry {i}: skipped (missing position or frequency).");
                continue;
            }
            var mode = Yes(e, "DMR") ? "DMR" : Yes(e, "APCO P-25") ? "P25" : Yes(e, "NXDN") ? "NXDN" : Yes(e, "D-Star") ? "D-STAR" : Yes(e, "System Fusion") ? "Fusion" : "FM";
            var tone = mode == "DMR" && S(e, "DMR Color Code") is { Length: > 0 } cc ? "CC " + cc : NormalizeTone(S(e, "PL"));
            var place = string.Join(", ", new[] { S(e, "Nearest City"), S(e, "Landmark") }.Where(x => x.Length > 0));
            list.Add(new Repeater
            {
                Lat = la, Lon = lo, OutputMHz = freq, InputMHz = ParseMHz(S(e, "Input Freq")), Tone = tone, Mode = mode,
                CallSign = S(e, "Callsign").ToUpperInvariant(), Name = place, Owner = S(e, "Sponsor"),
                Notes = string.Join(" · ", new[] { S(e, "Use"), S(e, "Notes") }.Where(x => x.Length > 0 && x != "OPEN"))
            });
        }
        return list;
    }

    /// <summary>A placemark from RepeaterBook's KML (Google Earth) export: the exact site of one repeater.</summary>
    public sealed record RepeaterBookSpot(string CallSign, double OutputMHz, char OffsetSign, string Tone, double Lat, double Lon, string City, bool OnAir);

    /// <summary>RepeaterBook's general CSV export (Output Freq, Input Freq, Offset, Uplink Tone, Downlink Tone, Call, Location, State, Modes, Digital Access).</summary>
    public static bool IsRepeaterBookCsv(IReadOnlyList<string> normalizedHeader) =>
        normalizedHeader.Contains("output freq") && normalizedHeader.Contains("uplink tone") && normalizedHeader.Contains("modes");

    /// <summary>Reads the placemarks of a RepeaterBook KML export, in file order.</summary>
    public static List<RepeaterBookSpot> ReadRepeaterBookKml(string path)
    {
        var doc = System.Xml.Linq.XDocument.Load(path);
        var list = new List<RepeaterBookSpot>();
        foreach (var pm in doc.Descendants().Where(e => e.Name.LocalName == "Placemark"))
        {
            string Child(string name) => pm.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value.Trim() ?? "";
            var coords = Child("coordinates").Split(',');
            if (coords.Length < 2 || !double.TryParse(coords[0], NumberStyles.Float, Inv, out var lon) || !double.TryParse(coords[1], NumberStyles.Float, Inv, out var lat))
                continue;
            var lines = Regex.Split(Child("description"), @"<br\s*/?>", RegexOptions.IgnoreCase).Select(l => System.Net.WebUtility.HtmlDecode(Regex.Replace(l, "<[^>]+>", "")).Trim()).ToList();
            // "444.900000+ 131.8": frequency, shift sign (+, - or s for split), then the access tone if any.
            var m = lines.Select(l => Regex.Match(l, @"^(\d+\.\d+)\s*([-+s]?)\s*(.*)$")).FirstOrDefault(x => x.Success) ?? Match.Empty;
            var freq = m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, Inv, out var f) ? f : 0;
            var sign = m.Success && m.Groups[2].Value.Length > 0 ? m.Groups[2].Value[0] : ' ';
            var onAir = !lines.Any(l => l.StartsWith("On-air:", StringComparison.OrdinalIgnoreCase) && l.EndsWith("No", StringComparison.OrdinalIgnoreCase));
            list.Add(new RepeaterBookSpot(Child("name").ToUpperInvariant(), freq, sign, m.Success ? NormalizeTone(m.Groups[3].Value) : "", lat, lon, lines.FirstOrDefault() ?? "", onAir));
        }
        return list;
    }

    /// <summary>
    /// RepeaterBook's general CSV export, with the matching KML export for positions (the CSV has none). Pick the CSV and
    /// KML of the same selection together (several regions at once are fine). Each CSV row takes its site from the KML
    /// placemark for the same call sign and frequency; rows without one are placed by town with <paramref name="locate"/>
    /// (marked approximate) or left out. A KML on its own also imports (frequency and standard shift, no tones).
    /// Each repeater's <see cref="Repeater.SourceName"/> is "RepeaterBook &lt;province&gt;", so importing a newer export
    /// of the same province replaces the older one.
    /// </summary>
    public static List<Repeater> ReadRepeaterBook(IEnumerable<string> paths, Func<string, (GeoPoint Point, string Place)?>? locate, List<string>? warnings)
    {
        var files = paths.ToList();
        var kmls = files.Where(p => p.EndsWith(".kml", StringComparison.OrdinalIgnoreCase)).Select(ReadRepeaterBookKml).ToList();
        var csvs = files.Where(p => !p.EndsWith(".kml", StringComparison.OrdinalIgnoreCase)).ToList();
        static string Key(string call, double mhz) => $"{call.Trim().ToUpperInvariant()}|{mhz.ToString("0.0000", CultureInfo.InvariantCulture)}";
        // Spots not yet used, by call sign and frequency (a repeater listed twice keeps its two sites in order).
        var byKey = new Dictionary<string, Queue<RepeaterBookSpot>>();
        foreach (var spot in kmls.SelectMany(k => k))
        {
            var k = Key(spot.CallSign, spot.OutputMHz);
            if (!byKey.TryGetValue(k, out var q))
                byKey[k] = q = new Queue<RepeaterBookSpot>();
            q.Enqueue(spot);
        }
        var list = new List<Repeater>();
        if (csvs.Count == 0)
        {
            foreach (var spot in kmls.SelectMany(k => k).Where(s => s.OutputMHz > 0))
            {
                double? input = spot.OffsetSign is '+' or '-' && ParseOffset(spot.OffsetSign.ToString(), spot.OutputMHz) is { } off ? Math.Round(spot.OutputMHz + off, 5) : null;
                list.Add(new Repeater
                {
                    Lat = spot.Lat, Lon = spot.Lon, OutputMHz = spot.OutputMHz, InputMHz = input, Tone = spot.Tone, CallSign = spot.CallSign, Name = spot.City,
                    SourceName = "RepeaterBook (map file)",
                    Notes = string.Join(" · ", new[] { spot.OnAir ? "" : "Listed as off the air", spot.OffsetSign == 's' ? "Split frequencies: check the input in RepeaterBook" : "" }.Where(x => x.Length > 0))
                });
            }
            return list;
        }
        if (kmls.Count == 0 && locate == null)
            throw new InvalidDataException("RepeaterBook's CSV has no positions. Choose it together with the KML (Google Earth) export of the same selection.");
        var unplaced = 0;
        foreach (var path in csvs)
        {
            var rows = Csv.Parse(File.ReadAllText(path));
            if (rows.Count < 2)
                throw new InvalidDataException($"{Path.GetFileName(path)} has no data rows.");
            var header = rows[0].Select(h => Regex.Replace(h.Trim().ToLowerInvariant(), @"[^a-z0-9]+", " ").Trim()).ToList();
            if (!IsRepeaterBookCsv(header))
                throw new InvalidDataException($"{Path.GetFileName(path)} isn't RepeaterBook's CSV export (choose \"CSV\" on RepeaterBook's export page).");
            int Col(string n) => header.IndexOf(n);
            int output = Col("output freq"), input = Col("input freq"), up = Col("uplink tone"), down = Col("downlink tone"), call = Col("call"),
                location = Col("location"), county = Col("county"), state = Col("state"), modes = Col("modes"), access = Col("digital access");
            string Get(List<string> row, int i) => i >= 0 && i < row.Count ? System.Net.WebUtility.HtmlDecode(Regex.Replace(row[i], @"\s+", " ")).Trim() : "";
            for (var r = 1; r < rows.Count; r++)
            {
                var row = rows[r];
                if (row.All(string.IsNullOrWhiteSpace))
                    continue;
                if (ParseMHz(Get(row, output)) is not { } outMHz)
                {
                    warnings?.Add($"{Path.GetFileName(path)} row {r + 1}: skipped (no frequency).");
                    continue;
                }
                var sign = Get(row, Col("offset"));
                var callSign = Get(row, call).ToUpperInvariant();
                var site = Get(row, location);
                var province = Get(row, state);
                double? inMHz = ParseMHz(Get(row, input));
                if (inMHz == null && ParseOffset(sign, outMHz) is { } off)
                    inMHz = Math.Round(outMHz + off, 5);

                // Modes: the radio modes become the mode; linking systems go in the notes.
                var tokens = Get(row, modes).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var radio = new List<string>();
                var links = new List<string>();
                foreach (var t in tokens)
                {
                    switch (t.ToUpperInvariant())
                    {
                        case "FM": radio.Add("FM"); break;
                        case "DSTAR": case "D-STAR": radio.Add("D-STAR"); break;
                        case "DMR": radio.Add("DMR"); break;
                        case "P-25": case "P25": radio.Add("P25"); break;
                        case "NXDN": radio.Add("NXDN"); break;
                        case "FUSION": radio.Add("Fusion"); break;
                        default: links.Add(t); break; // AllStar, EchoLink, IRLP, WIRES-X…
                    }
                }
                if (radio.Count == 0)
                    radio.Add("FM");
                var digitalCode = Get(row, access);
                var upTone = NormalizeTone(Get(row, up));
                var downTone = NormalizeTone(Get(row, down));
                var tone = upTone;
                var notes = new List<string>();
                if (radio[0] == "DMR" && digitalCode.Length > 0)
                    tone = "CC " + digitalCode;
                else if (radio[0] == "P25" && digitalCode.Length > 0)
                    tone = "NAC " + digitalCode;
                else if (digitalCode.Length > 0 && radio.Contains("DMR"))
                    notes.Add("DMR colour code " + digitalCode);
                else if (digitalCode.Length > 0 && radio.Contains("P25"))
                    notes.Add("P25 NAC " + digitalCode);
                if (downTone.Length > 0)
                    notes.Add(downTone == upTone ? "Tone squelch (TSQL) works" : $"Repeater sends {downTone} (for tone squelch)");
                if (links.Count > 0)
                    notes.Add("Linked: " + string.Join(", ", links));

                var lat = 0.0;
                var lon = 0.0;
                var located = "";
                var onAir = true;
                if (byKey.TryGetValue(Key(callSign, outMHz), out var q) && q.Count > 0)
                {
                    var spot = q.Dequeue();
                    (lat, lon, onAir) = (spot.Lat, spot.Lon, spot.OnAir);
                }
                else if (locate?.Invoke(string.Join(", ", new[] { site.Split(" - ")[0], Get(row, county), site }.Where(x => x.Length > 0))) is { } guess)
                    (lat, lon, located) = (guess.Point.Lat, guess.Point.Lon, guess.Place);
                else
                {
                    unplaced++;
                    continue;
                }
                if (!onAir)
                    notes.Insert(0, "Listed as off the air");
                list.Add(new Repeater
                {
                    Lat = lat, Lon = lon, OutputMHz = outMHz, InputMHz = inMHz, Tone = tone, Mode = string.Join(" / ", radio.Distinct()),
                    CallSign = callSign, Name = site,
                    SourceName = province.Length > 0 ? "RepeaterBook " + province : "RepeaterBook " + Path.GetFileNameWithoutExtension(path),
                    Notes = Approx(string.Join(" · ", notes), located)
                });
            }
        }
        if (kmls.Count == 0 && locate != null)
            warnings?.Add("No KML file was chosen with the CSV, so repeaters are placed at the centre of their town. Choose the CSV and the KML (Google Earth) export together for exact sites.");
        if (unplaced > 0)
            warnings?.Add(kmls.Count == 0
                ? $"{unplaced} repeater(s) were left out: the CSV has no positions. Choose the KML (Google Earth) export of the same selection together with the CSV."
                : $"{unplaced} repeater(s) had no site in the KML file and no town in the installed map data, so they were left out.");
        return list;
    }

    /// <summary>
    /// ISED spectrum data (land mobile) as CSV. Rows are stations; a station with different transmit and receive
    /// frequencies is taken as a repeater. Columns are matched by name (transmit/receive frequency, latitude/longitude,
    /// licensee, station location, antenna height, ERP), so minor format changes still import. Only stations inside
    /// <paramref name="area"/> are kept.
    /// </summary>
    public static List<Repeater> ReadIsedCsv(string path, GeoBounds? area, List<string>? warnings = null)
    {
        var rows = Csv.Parse(File.ReadAllText(path));
        if (rows.Count < 2)
            throw new InvalidDataException("The file has no data rows.");
        var header = rows[0].Select(h => Regex.Replace(h.Trim().ToLowerInvariant(), @"[^a-z0-9]+", " ").Trim()).ToList();
        int Find(Func<string, bool> match) => header.FindIndex(h => match(h));
        int tx = Find(h => (h.Contains("tx") || h.Contains("transmit")) && h.Contains("freq"));
        int rx = Find(h => (h.Contains("rx") || h.Contains("receive")) && h.Contains("freq"));
        int lat = Find(h => h.Contains("latitude") || h == "lat");
        int lon = Find(h => h.Contains("longitude") || h == "long" || h == "lon");
        int licensee = Find(h => h.Contains("licensee") || h.Contains("company") || h.Contains("client name"));
        int location = Find(h => h.Contains("station location") || h.Contains("location") || h.Contains("site name"));
        int call = Find(h => h.Contains("call sign") || h.Contains("callsign"));
        int height = Find(h => h.Contains("antenna") && h.Contains("height"));
        int erp = Find(h => h.Contains("erp"));
        int tone = Find(h => h.Contains("tone") || h.Contains("ctcss"));
        if (tx < 0 || lat < 0 || lon < 0)
            throw new InvalidDataException("This doesn't look like ISED land-mobile data (no transmit frequency or latitude/longitude columns).");

        string Get(List<string> row, int i) => i >= 0 && i < row.Count ? row[i].Trim() : "";
        var seen = new HashSet<(long, long, long)>();
        var list = new List<Repeater>();
        for (var r = 1; r < rows.Count; r++)
        {
            var row = rows[r];
            if (ParseMHz(Get(row, tx)) is not { } txMHz || ParseMHz(Get(row, rx)) is not { } rxMHz || Math.Abs(txMHz - rxMHz) < 0.001)
                continue; // simplex or incomplete: not a repeater
            if (ParseCoordinate(Get(row, lat), true) is not { } la || ParseCoordinate(Get(row, lon), false) is not { } lo)
                continue;
            if (lo > 0 && la > 40)
                lo = -lo; // ISED longitudes are often written without the minus sign
            if (area is { } a && !a.Contains(la, lo))
                continue;
            // The same repeater appears once per licence line; keep one per site and channel.
            if (!seen.Add(((long)Math.Round(la * 1000), (long)Math.Round(lo * 1000), (long)Math.Round(txMHz * 10000))))
                continue;
            list.Add(new Repeater
            {
                Lat = la, Lon = lo, OutputMHz = txMHz, InputMHz = rxMHz, Owner = Get(row, licensee), Name = Get(row, location),
                CallSign = Get(row, call).ToUpperInvariant(), AntennaHeightM = ParseNumber(Get(row, height)), ErpWatts = ParseNumber(Get(row, erp)),
                Tone = NormalizeTone(Get(row, tone)), Mode = ""
            });
        }
        if (list.Count == 0)
            warnings?.Add("No repeaters (stations with separate transmit and receive frequencies) were found in the area.");
        return list;
    }

    // ------------------------------------------------------------------ parsing helpers

    /// <summary>Decimal degrees ("49.2827", "-123.12", "123.12W") or DMS ("49 16 58 N", "491658N", "49°16'58\"N").</summary>
    public static double? ParseCoordinate(string text, bool latitude)
    {
        text = text.Trim();
        if (text.Length == 0)
            return null;
        var negative = false;
        var hemi = char.ToUpperInvariant(text[^1]);
        if (hemi is 'N' or 'S' or 'E' or 'W')
        {
            negative = hemi is 'S' or 'W';
            text = text[..^1].Trim();
        }
        else if (char.ToUpperInvariant(text[0]) is 'N' or 'S' or 'E' or 'W')
        {
            negative = char.ToUpperInvariant(text[0]) is 'S' or 'W';
            text = text[1..].Trim();
        }
        double value;
        var parts = Regex.Split(text, @"[\s°'""′″:]+").Where(p => p.Length > 0).ToArray();
        if (parts.Length >= 2)
        {
            if (!double.TryParse(parts[0], NumberStyles.Float, Inv, out var d) || !double.TryParse(parts[1], NumberStyles.Float, Inv, out var m))
                return null;
            var s = parts.Length > 2 && double.TryParse(parts[2], NumberStyles.Float, Inv, out var sv) ? sv : 0;
            value = Math.Abs(d) + m / 60 + s / 3600;
            negative |= d < 0;
        }
        else if (Regex.IsMatch(text, @"^\d{6,7}(\.\d+)?$"))
        {
            // Packed DDMMSS / DDDMMSS (ISED style).
            var digits = text.Split('.')[0];
            var degLen = digits.Length - 4;
            var d = int.Parse(digits[..degLen], Inv);
            var m = int.Parse(digits.Substring(degLen, 2), Inv);
            var s = double.Parse(text[(degLen + 2)..], Inv);
            value = d + m / 60.0 + s / 3600;
        }
        else
        {
            if (!double.TryParse(text, NumberStyles.Float, Inv, out value))
                return null;
            if (value < 0)
            {
                negative = true;
                value = -value;
            }
        }
        if (negative)
            value = -value;
        var limit = latitude ? 90 : 180;
        return Math.Abs(value) <= limit && value != 0 ? value : null;
    }

    /// <summary>Frequency in MHz from "146.940", "146.94 MHz", "146940 kHz" or "146940000" (Hz).</summary>
    public static double? ParseMHz(string text)
    {
        var m = Regex.Match(text.Replace(',', '.'), @"[-+]?\d+(\.\d+)?");
        if (!m.Success || !double.TryParse(m.Value, NumberStyles.Float, Inv, out var v) || v <= 0)
            return null;
        var lower = text.ToLowerInvariant();
        if (lower.Contains("khz"))
            v /= 1000;
        else if (lower.Contains("ghz"))
            v *= 1000;
        else if (v > 100_000)
            v /= 1_000_000; // Hz
        else if (v > 10_000)
            v /= 1000; // kHz
        return v is > 1 and < 10_000 ? Math.Round(v, 6) : null;
    }

    /// <summary>"+0.6", "-5", "+600 kHz", "-" (standard negative), "+" (standard positive) → MHz offset.</summary>
    public static double? ParseOffset(string text, double outputMHz)
    {
        text = text.Trim();
        if (text.Length == 0)
            return null;
        double Standard() => outputMHz switch { < 54 => 0.1, < 225 => 0.6, < 500 => 5.0, < 1000 => outputMHz < 900 ? -45 : 12, _ => 20 };
        if (text == "+")
            return Math.Abs(Standard());
        if (text == "-")
            return -Math.Abs(Standard());
        if (ParseMHz(text.TrimStart('+', '-')) is not { } v)
            return null;
        if (text.ToLowerInvariant().Contains("khz") || v > 50)
            v = text.ToLowerInvariant().Contains("khz") ? v : v / 1000;
        return text.StartsWith('-') ? -v : v;
    }

    private static double? ParseNumber(string text)
    {
        var m = Regex.Match(text.Replace(',', '.'), @"\d+(\.\d+)?");
        return m.Success && double.TryParse(m.Value, NumberStyles.Float, Inv, out var v) && v > 0 ? v : null;
    }

    /// <summary>"100", "100.0 Hz", "PL 100" → "CTCSS 100.0"; "D023", "023 DCS" → "DCS 023"; other text kept.</summary>
    public static string NormalizeTone(string text)
    {
        text = text.Trim();
        if (text.Length == 0 || text is "-" or "0" or "none" or "None" or "CSQ")
            return "";
        var upper = text.ToUpperInvariant();
        if (upper.Contains("DCS") || Regex.IsMatch(upper, @"^D\d{3}[NI]?$"))
            return "DCS " + Regex.Match(upper, @"\d{3}").Value;
        if (upper.Contains("NAC"))
            return upper;
        var m = Regex.Match(upper, @"\d{2,3}(\.\d)?");
        if (m.Success && double.TryParse(m.Value, NumberStyles.Float, Inv, out var hz) && hz is >= 60 and <= 260)
            return $"CTCSS {hz.ToString("0.0", Inv)}";
        return text;
    }
}
