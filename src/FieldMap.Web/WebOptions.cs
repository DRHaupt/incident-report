namespace FieldMap.Web;

/// <summary>Settings from appsettings.json, /etc/fieldmap-web/appsettings.json or FIELDMAP_ environment variables.</summary>
public sealed class WebOptions
{
    /// <summary>The Field Map data folder: the one MapBuilder's <c>--data</c> points at (contains regions/).</summary>
    public string DataDir { get; set; } = "/var/lib/fieldmap";

    /// <summary>Folder of KML/KMZ/GPX/GeoJSON/CSV event files every phone sees. Default: &lt;DataDir&gt;/events.</summary>
    public string? EventsDir { get; set; }

    /// <summary>Only serve these regions (e.g. ["bc"]). Empty: every installed region.</summary>
    public List<string> Regions { get; set; } = new();

    /// <summary>When set, phones must enter this code once before they can see the map or event files.</summary>
    public string? AccessCode { get; set; }

    /// <summary>
    /// Where the installed iOS and Android apps make their requests from (their pages live inside the app, so the
    /// server is "another site" to them and has to allow them by name). Empty: the apps can't use this server.
    /// </summary>
    public List<string> AppOrigins { get; set; } = new() { "capacitor://localhost", "https://localhost" };

    /// <summary>Largest event file a phone may upload for conversion, in megabytes.</summary>
    public int MaxUploadMb { get; set; } = 25;

    /// <summary>Imagery sources. Default: the imagery-sources.json shipped with the server (same as the Windows app).</summary>
    public string ImageryCatalog { get; set; } = "/etc/fieldmap-web/imagery-sources.json";

    /// <summary>Keys or tokens for imagery sources that need one, by source id. Kept on the server, never sent to phones.</summary>
    public Dictionary<string, string> ImageryKeys { get; set; } = new();

    /// <summary>APRS-IS (receive-only): APRS stations on the phones' map. Off unless AprsIs.Enabled is true.</summary>
    public AprsIsOptions AprsIs { get; set; } = new();

    /// <summary>Live hazards: road events, wildfires, evacuations, weather alerts. On unless Live.Enabled is false.</summary>
    public LiveOptions Live { get; set; } = new();

    /// <summary>
    /// Password for the Manage page (uploading and removing shared files: AED lists, cell coverage, repeaters, event
    /// files, and rebuilding the map). Empty: shared files can be downloaded but not changed from the web.
    /// </summary>
    public string? AdminCode { get; set; }

    /// <summary>Largest shared file that can be uploaded on the Manage page, in megabytes (sent in pieces).</summary>
    public int MaxSharedUploadMb { get; set; } = 2048;

    /// <summary>
    /// AED sites the offline address search can't place are looked up online: BC addresses with the BC Address
    /// Geocoder, Calgary sites listed by name and street with the City of Calgary's open data. Needs internet.
    /// </summary>
    public bool OnlineAddressLookup { get; set; } = true;

    /// <summary>Region catalogue used when the Manage page rebuilds the map (the one MapBuilder uses).</summary>
    public string Catalog { get; set; } = "/opt/fieldmap-web/mapbuilder/regions.json";

    public string EventsFolder => string.IsNullOrWhiteSpace(EventsDir) ? Path.Combine(DataDir, "events") : EventsDir;
}
