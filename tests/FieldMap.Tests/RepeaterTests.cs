using FieldMap.Core.Build;
using FieldMap.Core.Geo;
using FieldMap.Core.Radio;
using FieldMap.Core.Tiles;

namespace FieldMap.Tests;

public sealed class RepeaterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "fm-rpt-" + Guid.NewGuid().ToString("N"));

    public RepeaterTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private string File(string name, string text)
    {
        var p = Path.Combine(_dir, name);
        System.IO.File.WriteAllText(p, text);
        return p;
    }

    [Theory]
    [InlineData("49.2827", true, 49.2827)]
    [InlineData("-123.1207", false, -123.1207)]
    [InlineData("123.1207W", false, -123.1207)]
    [InlineData("49 16 58 N", true, 49.282778)]
    [InlineData("49°16'58\"N", true, 49.282778)]
    [InlineData("491658N", true, 49.282778)]
    [InlineData("1230715W", false, -123.120833)]
    [InlineData("", true, null)]
    [InlineData("abc", true, null)]
    [InlineData("95", true, null)]
    public void Coordinates_parse_in_the_usual_formats(string text, bool lat, double? expected)
    {
        var v = RepeaterImport.ParseCoordinate(text, lat);
        if (expected == null)
            Assert.Null(v);
        else
            Assert.Equal(expected.Value, v!.Value, 5);
    }

    [Theory]
    [InlineData("146.940", 146.94)]
    [InlineData("146.94 MHz", 146.94)]
    [InlineData("146940 kHz", 146.94)]
    [InlineData("146940000", 146.94)]
    [InlineData("443,725", 443.725)]
    [InlineData("", null)]
    public void Frequencies_parse_in_mhz_khz_or_hz(string text, double? expected)
    {
        var v = RepeaterImport.ParseMHz(text);
        if (expected == null)
            Assert.Null(v);
        else
            Assert.Equal(expected.Value, v!.Value, 5);
    }

    [Theory]
    [InlineData("100", "CTCSS 100.0")]
    [InlineData("PL 141.3", "CTCSS 141.3")]
    [InlineData("D023N", "DCS 023")]
    [InlineData("023 DCS", "DCS 023")]
    [InlineData("NAC 293", "NAC 293")]
    [InlineData("CSQ", "")]
    public void Tones_are_normalised(string text, string expected) => Assert.Equal(expected, RepeaterImport.NormalizeTone(text));

    [Fact]
    public void Generic_csv_with_offset_or_input_columns_imports()
    {
        var path = File("club.csv",
            "Call Sign,Output,Offset,Tone,Location,Latitude,Longitude,Mode,Antenna height (m),ERP W,Notes\n" +
            "VE7RAG,147.000,+,CTCSS 100.0,Mt Seymour,49.3667,-122.9500,FM,15,60,Linked\n" +
            "VE6WRE,444.900,+5,D023,Calgary,51.05,114.07,FM,,,\n" +
            "BAD,,,,,,,,,,\n");
        var warnings = new List<string>();
        var list = RepeaterImport.ReadCsv(path, warnings);
        Assert.Equal(2, list.Count);
        Assert.Single(warnings);
        var a = list[0];
        Assert.Equal("VE7RAG", a.CallSign);
        Assert.Equal(147.6, a.InputMHz!.Value, 4); // "+" = standard 2 m offset
        Assert.Equal("CTCSS 100.0", a.Tone);
        Assert.Equal(15, a.AntennaHeightM);
        Assert.Equal(60, a.ErpWatts);
        Assert.Equal("147.000 MHz (+0.6) CTCSS 100.0", a.FrequencyText);
        var b = list[1];
        Assert.Equal(-114.07, b.Lon, 4); // missing minus sign fixed
        Assert.Equal(449.9, b.InputMHz!.Value, 4);
        Assert.Equal("DCS 023", b.Tone);
    }

    [Fact]
    public void RepeaterBook_json_imports_on_air_repeaters_with_modes()
    {
        var path = File("rb.json", """
            {"count":3,"results":[
              {"Callsign":"VE7RHS","Frequency":"145.27000","Input Freq":"144.67000","PL":"100.0","Lat":"49.2606","Long":"-123.2460",
               "Nearest City":"Vancouver","Landmark":"UBC","Use":"OPEN","Operational Status":"On-air","FM Analog":"Yes","DMR":"No"},
              {"Callsign":"VA7DMR","Frequency":"443.47500","Input Freq":"448.47500","PL":"","Lat":"49.30","Long":"-123.00",
               "Nearest City":"Burnaby","Operational Status":"On-air","DMR":"Yes","DMR Color Code":"1"},
              {"Callsign":"VE7OFF","Frequency":"147.18","Input Freq":"147.78","Lat":"50.0","Long":"-120.0","Operational Status":"Off-air"}
            ]}
            """);
        var list = RepeaterImport.ReadRepeaterBookJson(path);
        Assert.Equal(2, list.Count);
        Assert.Equal("CTCSS 100.0", list[0].Tone);
        Assert.Equal("Vancouver, UBC", list[0].Name);
        Assert.Equal(-0.6, list[0].OffsetMHz!.Value, 4);
        Assert.Equal("DMR", list[1].Mode);
        Assert.Equal("CC 1", list[1].Tone);
    }

    [Fact]
    public void Ised_land_mobile_rows_with_split_frequencies_become_repeaters_inside_the_area()
    {
        var path = File("ised.csv",
            "Licensee Name,Station Location,TX Frequency (MHz),RX Frequency (MHz),Latitude,Longitude,Antenna Height (m),ERP (W)\n" +
            "Valley Ambulance,Hill Site,155.3400,159.3400,501500N,1201000W,30,100\n" +
            "Valley Ambulance,Hill Site,155.3400,159.3400,501500N,1201000W,30,100\n" +   // duplicate licence line
            "Taxi Co,Downtown,152.4800,152.4800,50.67,-120.33,10,20\n" +                 // simplex base
            "Far Away Ltd,Toronto,451.000,456.000,43.65,-79.38,40,50\n");                // outside BC/AB
        var list = RepeaterImport.ReadIsedCsv(path, new GeoBounds(48, -140, 60, -110));
        var r = Assert.Single(list);
        Assert.Equal("Valley Ambulance", r.Owner);
        Assert.Equal(50.25, r.Lat, 4);
        Assert.Equal(-120.166667, r.Lon, 4);
        Assert.Equal(4.0, r.OffsetMHz!.Value, 4);
        Assert.Equal(30, r.AntennaHeightM);
        Assert.Throws<InvalidDataException>(() => RepeaterImport.ReadIsedCsv(File("other.csv", "a,b\n1,2\n"), null));
    }

    [Fact]
    public void Store_saves_and_reimporting_a_file_replaces_only_its_entries()
    {
        var path = Path.Combine(_dir, "repeaters.json");
        var store = new RepeaterStore(path);
        store.Save(new Repeater { Name = "Event portable", Source = RepeaterSource.Event, Lat = 50, Lon = -120, OutputMHz = 155.5 });
        store.ReplaceImport(RepeaterSource.Amateur, "club.csv", new[] { new Repeater { CallSign = "A", Lat = 50, Lon = -120, OutputMHz = 146.94 } });
        store.ReplaceImport(RepeaterSource.Amateur, "club.csv", new[]
        {
            new Repeater { CallSign = "B", Lat = 50, Lon = -120, OutputMHz = 146.76 }, new Repeater { CallSign = "C", Lat = 50, Lon = -120, OutputMHz = 147.12 }
        });
        var reloaded = new RepeaterStore(path);
        Assert.Equal(new[] { "B", "C", "Event portable" }, reloaded.All.Select(r => r.Label).Order().ToArray());
        Assert.Equal(2, reloaded.RemoveSource(RepeaterSource.Amateur));
        Assert.Single(new RepeaterStore(path).All);
    }

    [Fact]
    public void Cell_coverage_files_build_a_tileset_by_technology_clipped_to_the_map()
    {
        var kml = File("coverage.kml", """
            <kml xmlns="http://www.opengis.net/kml/2.2"><Document>
              <Folder><name>LTE</name>
                <Placemark><name>Area 1</name><Polygon><outerBoundaryIs><LinearRing><coordinates>
                  -121,50 -119,50 -119,51.5 -121,51.5 -121,50</coordinates></LinearRing></outerBoundaryIs></Polygon></Placemark>
              </Folder>
              <Folder><name>5G NR</name>
                <Placemark><Polygon><outerBoundaryIs><LinearRing><coordinates>
                  -120.4,50.6 -120.2,50.6 -120.2,50.75 -120.4,50.75 -120.4,50.6</coordinates></LinearRing></outerBoundaryIs></Polygon></Placemark>
              </Folder>
              <Placemark><name>Ontario LTE</name><Polygon><outerBoundaryIs><LinearRing><coordinates>
                  -80,43 -79,43 -79,44 -80,44 -80,43</coordinates></LinearRing></outerBoundaryIs></Polygon></Placemark>
            </Document></kml>
            """);
        var output = Path.Combine(_dir, CellCoverage.FileName);
        var summary = CellCoverage.Build(new[] { kml }, output, new GeoBounds(48, -140, 60, -110));
        Assert.Equal(2, summary.Areas);
        Assert.Equal(1, summary.ByKind["lte"]);
        Assert.Equal(1, summary.ByKind["5g"]);
        Assert.True(summary.Tiles > 10);

        using var tiles = new MbTilesReader(output);
        Assert.Equal(11, tiles.MaxZoom);
        var (x, y) = WebMercator.Tile(50.67, -120.33, 11);
        var layer = tiles.Get(11, x, y)!.Layer(TileSchema.Coverage)!;
        Assert.Contains(layer.Features, f => f.Str("kind") == "5g");
        Assert.Contains(layer.Features, f => f.Str("kind") == "lte");
        // No z12+ tiles: the map stretches z11.
        Assert.Null(tiles.Get(12, x * 2, y * 2));

        Assert.Throws<InvalidDataException>(() => CellCoverage.Build(new[] { kml }, output, new GeoBounds(0, 0, 1, 1)));
    }

    [Fact]
    public void Atlas_of_canada_coverage_keeps_only_the_newest_year_per_technology()
    {
        static string Square(string speed, int year, double lon)
        {
            var ms = new DateTimeOffset(year, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
            var ring = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"[{lon},50],[{lon + 0.5},50],[{lon + 0.5},50.5],[{lon},50.5],[{lon},50]");
            return "{\"type\":\"Feature\",\"properties\":{\"Speed\":\"" + speed + "\",\"Year\":" + ms + "}," +
                   "\"geometry\":{\"type\":\"MultiPolygon\",\"coordinates\":[[[" + ring + "]]]}}";
        }
        var path = File("coverage.geojson", "{\"type\":\"FeatureCollection\",\"features\":[" + string.Join(",",
            Square("LTE", 2022, -121), Square("LTE", 2024, -120), Square("LTE", 2024, -119), Square("5G", 2023, -121), Square("5G", 2024, -120)) + "]}");
        var summary = CellCoverage.Build(new[] { path }, Path.Combine(_dir, CellCoverage.FileName), new GeoBounds(48, -140, 60, -110));
        Assert.Equal(3, summary.Areas);
        Assert.Equal(2, summary.ByKind["lte"]);
        Assert.Equal(1, summary.ByKind["5g"]);
        Assert.Equal("5G 2024, LTE (4G) 2024", summary.Description);
        Assert.Equal(2, summary.Warnings.Count(w => w.Contains("older years left out")));
    }

    private static readonly Func<string, (GeoPoint Point, string Place)?> Towns = RepeaterImport.PlaceLocator(new[]
    {
        ("Kamloops", new GeoPoint(50.674, -120.327)), ("Prince George", new GeoPoint(53.917, -122.749)), ("Red Deer", new GeoPoint(52.268, -113.811))
    });

    [Fact]
    public void Chirp_exports_without_coordinates_are_placed_by_town_and_keep_offset_and_tone()
    {
        var path = File("rb-chirp.csv",
            "Location,Name,Frequency,Duplex,Offset,Tone,rToneFreq,cToneFreq,DtcsCode,DtcsPolarity,Mode,TStep,Skip,Comment\n" +
            "0,VE7KAM,146.940000,-,0.600000,Tone,100.0,88.5,023,NN,FM,5.00,,Kamloops Mt Lolo\n" +
            "1,VA7PG,444.500000,+,5.000000,DTCS,88.5,88.5,023,NN,FM,5.00,,\"Prince George, BC\"\n" +
            "2,Red Deer Link,147.120000,+,0.600000,TSQL,88.5,110.9,023,NN,DN,5.00,,Red Deer AB\n" +
            "3,VE7XYZ,145.110000,-,0.600000,,88.5,88.5,023,NN,FM,5.00,,Nowhere Lake\n");
        var warnings = new List<string>();
        var list = RepeaterImport.ReadCsv(path, Towns, warnings);
        Assert.Equal(3, list.Count);
        var kam = list[0];
        Assert.Equal("VE7KAM", kam.CallSign);
        Assert.Equal(146.34, kam.InputMHz!.Value, 4);
        Assert.Equal("CTCSS 100.0", kam.Tone);
        Assert.Equal(50.674, kam.Lat, 3);
        Assert.Contains("approximate", kam.Notes);
        Assert.Equal(449.5, list[1].InputMHz!.Value, 4);
        Assert.Equal("DCS 023", list[1].Tone);
        Assert.Equal("CTCSS 110.9", list[2].Tone);
        Assert.Equal("Fusion", list[2].Mode);
        Assert.Equal("Red Deer Link", list[2].Name);
        Assert.Contains(warnings, w => w.StartsWith("1 row"));
        // Without a town list (Field Toolkit) the user is told to import it in Field Map.
        Assert.Throws<InvalidDataException>(() => RepeaterImport.ReadCsv(path, null, null));
    }

    [Fact]
    public void Lists_with_a_city_column_but_no_coordinates_use_the_city()
    {
        var path = File("cities.csv", "Callsign,Frequency,Offset,PL,Nearest City\nVE6RDE,147.150,+,103.5,Red Deer\nVE6ZZZ,146.880,-,,Atlantis\n");
        var warnings = new List<string>();
        var r = Assert.Single(RepeaterImport.ReadCsv(path, Towns, warnings));
        Assert.Equal(52.268, r.Lat, 3);
        Assert.Equal(147.75, r.InputMHz!.Value, 4);
        Assert.Single(warnings);
    }

    [Fact]
    public void Town_names_match_whole_words_and_the_longest_name_wins()
    {
        Assert.Equal("Prince George", Towns("North of prince george, BC")!.Value.Place);
        Assert.Null(Towns("Kamloopsville"));
        Assert.Equal("Kamloops", Towns("VE7KAM - KAMLOOPS")!.Value.Place);
    }

    [Fact]
    public void Range_estimate_grows_with_height_above_the_surrounding_terrain()
    {
        var r = new Repeater { Lat = 50.7, Lon = -120.3, AntennaHeightM = 15 };
        // No elevation data: antenna height only (radio horizon to a vehicle).
        Assert.Equal(4.12 * (Math.Sqrt(15) + Math.Sqrt(1.5)), RepeaterRange.EstimateKm(r, null), 3);
        // A mountain-top site 600 m above the land around it reaches much further.
        double? Mountain(GeoPoint p) => p.DistanceTo(r.Point) < 500 ? 1300 : 700;
        Assert.Equal(615, RepeaterRange.HeightAboveAverageTerrain(r, Mountain)!.Value, 0);
        Assert.Equal(4.12 * (Math.Sqrt(615) + Math.Sqrt(1.5)), RepeaterRange.EstimateKm(r, Mountain), 1);
        // In a valley it still covers a few km.
        double? Valley(GeoPoint p) => p.DistanceTo(r.Point) < 500 ? 300 : 900;
        Assert.Equal(4.12 * (Math.Sqrt(3) + Math.Sqrt(1.5)), RepeaterRange.EstimateKm(r, Valley), 3);
        double? High(GeoPoint p) => p.DistanceTo(r.Point) < 500 ? 3000 : 0;
        Assert.Equal(RepeaterRange.MaxKm, RepeaterRange.EstimateKm(r, High));
    }

    [Fact]
    public void A_store_reloads_what_the_other_app_saved()
    {
        var path = Path.Combine(_dir, "shared.json");
        var map = new RepeaterStore(path);
        var toolkit = new RepeaterStore(path);
        var changed = 0;
        map.Changed += (_, _) => changed++;
        toolkit.Save(new Repeater { CallSign = "VE7NEW", Lat = 50, Lon = -120, OutputMHz = 146.52 });
        Assert.Empty(map.All);
        Assert.True(map.Reload());
        Assert.Equal("VE7NEW", Assert.Single(map.All).CallSign);
        Assert.Equal(1, changed);
        map.Save(new Repeater { CallSign = "VE7TWO", Lat = 50, Lon = -120, OutputMHz = 147.0 });
        Assert.Equal(2, changed); // saves after a reload still notify
    }

    [Fact]
    public void Dial_in_card_reads_like_the_radio_needs_it()
    {
        var r = new Repeater { OutputMHz = 146.94, InputMHz = 146.34, Tone = "CTCSS 100.0" };
        Assert.Equal(new[] { ("146.940", true), ("Transmit 146.340  (−0.6 shift)", false), ("Tone CTCSS 100.0", false) }, r.DialIn().ToArray());
        var split = new Repeater { OutputMHz = 155.34, InputMHz = 159.34, Mode = "P25" };
        Assert.Equal(new[] { "155.340", "Transmit 159.340  (split)", "No access tone listed", "Mode P25" }, split.DialIn().Select(x => x.Text).ToArray());
        Assert.Contains("Simplex", new Repeater { OutputMHz = 146.52 }.DialIn().ElementAt(1).Text);
    }

    // Made-up rows in RepeaterBook's export layout (not RepeaterBook data).
    private const string RbCsv =
        "Output Freq,Input Freq,Offset,Uplink Tone,Downlink Tone,Call,\"Location\",County,State,Modes,Digital Access\n" +
        "146.940000,146.34000,-,100.0,100.0,VE7ZZA,\"Testville - Test Mtn\",,British Columbia,FM EchoLink IRLP ,\n" +
        "443.375000,448.37500,+,D025,D025,VE7ZZB,\"Testville\",,British Columbia,FM AllStar WIRES-X ,\n" +
        "444.925000,449.92500,+,,,VE7ZZC,\"Sample Bay - Fire Sta \n3\",,British Columbia,DMR ,1\n" +
        "927.725000,902.72500,-,131.8,151.4,VE7ZZD,\"Kuiper&#039;s Peak\",,British Columbia,FM P-25 ,293\n" +
        "147.180000,147.78000,+,CSQ,,,\"Nowhere Lake\",,British Columbia,FM ,\n";

    private const string RbKml = """
        <?xml version="1.0" encoding="UTF-8"?>
        <kml xmlns="http://www.opengis.net/kml/2.2"><Document>
        <Placemark><name>VE7ZZA</name><description><![CDATA[
        Testville<br>
        146.940000- 100.0<br>
        On-air: Yes<br>
        ]]></description><Point><coordinates>-120.30000000,50.60000000,0</coordinates></Point></Placemark>
        <Placemark><name>VE7ZZB</name><description><![CDATA[
        Testville<br>
        443.375000+ D025<br>
        On-air: No<br>
        ]]></description><Point><coordinates>-120.31,50.61,0</coordinates></Point></Placemark>
        <Placemark><name>VE7ZZC</name><description><![CDATA[
        Sample Bay<br>
        444.925000+ <br>
        On-air: Yes<br>
        ]]></description><Point><coordinates>-123.5,48.5,0</coordinates></Point></Placemark>
        <Placemark><name>VE7ZZD</name><description><![CDATA[
        Kuiper's Peak<br>
        927.725000- 131.8<br>
        On-air: Yes<br>
        ]]></description><Point><coordinates>-119.49,49.88,0</coordinates></Point></Placemark>
        </Document></kml>
        """;

    [Fact]
    public void RepeaterBook_csv_takes_exact_sites_from_the_kml()
    {
        var warnings = new List<string>();
        var list = RepeaterImport.ReadRepeaterBook(new[] { File("rb.csv", RbCsv), File("rb.kml", RbKml) }, null, warnings);

        Assert.Equal(4, list.Count); // the row without a placemark (and no town locator) is left out
        Assert.Contains(warnings, w => w.Contains("1 repeater"));
        Assert.All(list, r => Assert.Equal("RepeaterBook British Columbia", r.SourceName));

        var a = list.Single(r => r.CallSign == "VE7ZZA");
        Assert.Equal((50.6, -120.3), (a.Lat, a.Lon));
        Assert.Equal(146.34, a.InputMHz);
        Assert.Equal("CTCSS 100.0", a.Tone);
        Assert.Equal("FM", a.Mode);
        Assert.Equal("Testville - Test Mtn", a.Name);
        Assert.Contains("Linked: EchoLink, IRLP", a.Notes);
        Assert.Contains("TSQL", a.Notes);

        var b = list.Single(r => r.CallSign == "VE7ZZB");
        Assert.Equal("DCS 025", b.Tone);
        Assert.StartsWith("Listed as off the air", b.Notes);

        var c = list.Single(r => r.CallSign == "VE7ZZC");
        Assert.Equal(("DMR", "CC 1"), (c.Mode, c.Tone));
        Assert.Equal("Sample Bay - Fire Sta 3", c.Name); // line break inside the quoted field

        var d = list.Single(r => r.CallSign == "VE7ZZD");
        Assert.Equal(("FM / P25", "CTCSS 131.8"), (d.Mode, d.Tone));
        Assert.Equal("Kuiper's Peak", d.Name);
        Assert.Contains("P25 NAC 293", d.Notes);
        Assert.Contains("CTCSS 151.4", d.Notes);
    }

    [Fact]
    public void RepeaterBook_csv_without_kml_is_placed_by_town_or_refused()
    {
        var csv = File("rb.csv", RbCsv);
        var ex = Assert.Throws<InvalidDataException>(() => RepeaterImport.ReadRepeaterBook(new[] { csv }, null, null));
        Assert.Contains("KML", ex.Message);

        var locate = RepeaterImport.PlaceLocator(new[] { ("Testville", new GeoPoint(50.67, -120.33)), ("Nowhere Lake", new GeoPoint(51, -121)) });
        var warnings = new List<string>();
        var list = RepeaterImport.ReadCsv(csv, locate, warnings); // the generic CSV import recognises the layout
        Assert.Equal(3, list.Count);
        Assert.All(list, r => Assert.Contains("Position approximate", r.Notes));
        Assert.Contains(warnings, w => w.Contains("KML"));
    }

    [Fact]
    public void RepeaterBook_kml_alone_imports_with_its_tone_and_standard_shift()
    {
        var list = RepeaterImport.ReadRepeaterBook(new[] { File("rb.kml", RbKml) }, null, null);
        Assert.Equal(4, list.Count);
        var a = list.Single(r => r.CallSign == "VE7ZZA");
        Assert.Equal((146.94, 146.34, "CTCSS 100.0"), (a.OutputMHz, a.InputMHz!.Value, a.Tone));
        Assert.Equal(448.375, list.Single(r => r.CallSign == "VE7ZZB").InputMHz);
    }

    [Fact]
    public void Importing_a_newer_export_replaces_the_same_province()
    {
        var store = new RepeaterStore(Path.Combine(_dir, "repeaters.json"));
        var files = new[] { File("rb.csv", RbCsv), File("rb.kml", RbKml) };
        store.ReplaceImports(RepeaterSource.RepeaterBook, RepeaterImport.ReadRepeaterBook(files, null, null));
        store.ReplaceImports(RepeaterSource.RepeaterBook, RepeaterImport.ReadRepeaterBook(files, null, null));
        Assert.Equal(4, store.All.Count);
    }
}
