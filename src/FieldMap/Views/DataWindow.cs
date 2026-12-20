using System.Text;
using FieldMap.Core.Data;
using FieldMap.Core.Sample;
using FieldMap.Core.SharedData;
using FieldMap.Framework;
using FieldMap.Services;
using Shared;
using Shared.UI;

namespace FieldMap.Views;

/// <summary>
/// Map data management: data folder, installed regions (version, data date, sources), install/update with size shown
/// first, rollback, validation, offline USB packages, building from local files, AED imports and settings.
/// </summary>
public sealed class DataWindow : ToolWindow
{
    public const string ToolId = "data";

    private readonly FlowLayoutPanel _stack = Ui.Stack(new Padding(12));
    private readonly Panel _progressPanel = new() { Dock = DockStyle.Bottom, Height = 96, Visible = false, Padding = new Padding(10, 6, 10, 6), BackColor = Brand.Panel };
    private readonly Label _stage = new() { Dock = DockStyle.Top, Height = 30, ForeColor = Brand.Navy, AutoEllipsis = true };
    private readonly ProgressBar _bar = new() { Dock = DockStyle.Top, Height = 22, Maximum = 1000 };
    private readonly HashSet<string> _selected = new();
    private readonly Dictionary<string, List<SourceStatus>> _sizes = new();
    private CancellationTokenSource? _cancel;
    private string _log = "";
    private bool _busy;

    public DataWindow() : base(ToolRegistry.Find(ToolId)!)
    {
        var cancel = Ui.Button("Cancel", ButtonStyle.Danger, () => _cancel?.Cancel());
        cancel.Dock = DockStyle.Right;
        cancel.Width = 140;
        _stage.Styled(FontRole.Bold);
        _progressPanel.Controls.Add(_bar);
        _progressPanel.Controls.Add(_stage);
        _progressPanel.Controls.Add(cancel);
        Body.Controls.Add(_stack);
        Body.Controls.Add(_progressPanel);
        if (AppServices.SharedFiles is { } shared)
        {
            shared.Changed += OnSharedChanged;
            Disposed += (_, _) => shared.Changed -= OnSharedChanged;
        }
        Build();
    }

    private void OnSharedChanged(object? sender, EventArgs e)
    {
        if (!IsDisposed && !_busy)
            Build();
    }

    private void SharedServerSection()
    {
        var s = AppServices.Settings;
        var shared = AppServices.SharedFiles;
        Line("Shared data server", FontRole.Heading);
        if (!s.UseSharedServer || shared == null)
        {
            Line("Off. Turn it on to get the AED lists, cell coverage, repeaters and event files your team uploads to the Field Map web server (its Manage page), instead of importing each file on every PC.", FontRole.Normal, Brand.Muted);
            Row(Button("Set up…", ButtonStyle.Secondary, ShowSharedServerDialog));
            return;
        }
        var state = shared.State;
        Line(s.SharedServerUrl, FontRole.Bold);
        var counts = state.Applied.Keys.GroupBy(k => k.Split('/')[0]).ToDictionary(g => g.Key, g => g.Count());
        var have = new List<string>();
        if (counts.GetValueOrDefault(SharedKinds.Aed) is var a and > 0) have.Add($"{a} AED list{(a == 1 ? "" : "s")}");
        if (state.HasCoverage) have.Add("cell coverage");
        if (state.RepeaterIds.Count > 0) have.Add($"{state.RepeaterIds.Count:N0} repeater{(state.RepeaterIds.Count == 1 ? "" : "s")}");
        if (counts.GetValueOrDefault(SharedKinds.Events) is var ev and > 0) have.Add($"{ev} event file{(ev == 1 ? "" : "s")}");
        Line(have.Count > 0 ? "From the server: " + string.Join(", ", have) + "." : "Nothing downloaded from the server yet.", FontRole.Normal, Brand.Muted);
        Line(shared.Busy ? "Checking the server…" :
             state.LastCheckUtc is { } last ? $"Last checked {last.ToLocalTime():yyyy-MM-dd HH:mm}: {state.LastResult}" : "Not checked yet.",
             FontRole.Normal, state.LastResult.StartsWith("Couldn't", StringComparison.Ordinal) ? Brand.Danger : Brand.Muted);
        if (shared.RebuildPending)
            Line("⚠ AED lists from the server aren't on the map until the map data is rebuilt (a few minutes per region).", FontRole.Bold, Brand.Danger);
        var buttons = new List<Button> { Button("Get updates now", ButtonStyle.Primary, () => _ = SyncSharedAsync()) };
        if (shared.RebuildPending)
            buttons.Add(Button("Rebuild with server AEDs", ButtonStyle.Primary, () => _ = RebuildForAedsAsync()));
        buttons.Add(Button("Server settings…", ButtonStyle.Secondary, ShowSharedServerDialog));
        Row(buttons.ToArray());
        if (shared.Busy)
            foreach (var b in buttons.Take(buttons.Count - 1))
                b.Enabled = false;
    }

    private void ShowSharedServerDialog()
    {
        using var d = new SharedServerDialog();
        if (d.ShowDialog(this) == DialogResult.OK)
            Build();
    }

    private async Task SyncSharedAsync()
    {
        if (AppServices.SharedFiles is not { } shared)
            return;
        SetBusy(true, "Checking the shared data server…");
        _cancel = new CancellationTokenSource();
        try
        {
            var result = await shared.SyncAsync(Progress(), _cancel.Token);
            var log = result == null ? "Already checking; try again in a moment." : string.Join("\n", result.Log);
            Finish(log, reload: false);
            if (result is { AedChanged: true } && !IsDisposed &&
                MessageBox.Show(this, "New or changed AED lists came from the server. Rebuild the map data now so they show? (A few minutes per region; the map stays usable.)",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                await RebuildForAedsAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException or OperationCanceledException or UnauthorizedAccessException or InvalidDataException or ArgumentException or System.Text.Json.JsonException)
        {
            Finish(ex is OperationCanceledException ? "Cancelled." : shared.State.LastResult, reload: false);
        }
    }

    private async Task RebuildForAedsAsync()
    {
        SetBusy(true, "Merging AEDs…");
        var (any, log) = await SharedSyncService.RebuildAsync(Progress());
        Finish(string.Join("\n", log), reload: any);
    }

    protected override void OnMapDataChanged() => Build();

    private UpdateService Service => new(AppServices.Store);

    private void Add(Control c) => _stack.Controls.Add(c);

    private void Line(string text, FontRole font = FontRole.Normal, Color? color = null) => Add(Ui.Text(text, font, color ?? Brand.Navy, new Padding(0, 3, 0, 3)));

    private Button Button(string text, ButtonStyle style, Action click)
    {
        var b = Ui.Button(text, style, click);
        b.Margin = new Padding(0, 3, 0, 3);
        b.Enabled = !_busy;
        return b;
    }

    private void Row(params Button[] buttons)
    {
        foreach (var b in buttons)
            b.Enabled = !_busy;
        var row = Ui.ButtonRow(buttons);
        row.Height = Ui.TargetHeight + 6;
        row.Margin = new Padding(0, 3, 0, 3);
        row.FixedSize();
        Add(row);
    }

    private void Build()
    {
        if (IsDisposed)
            return;
        _stack.SuspendLayout();
        foreach (Control c in _stack.Controls.Cast<Control>().ToList())
            c.Dispose();
        _stack.Controls.Clear();
        var store = AppServices.Store;

        Line("Data folder", FontRole.Heading);
        Line($"{store.Root}");
        Line("Map data can be large (≈ 1–1.5 GB per version for BC, ≈ 0.5–0.9 GB for Alberta; the previous version is kept for rollback). A second drive or SD card is fine.", FontRole.Normal, Brand.Muted);
        Row(Button("Choose data folder…", ButtonStyle.Secondary, ChooseFolder), Button("Settings…", ButtonStyle.Secondary, () => { using var d = new SettingsDialog(); d.ShowDialog(this); }));

        Line("Installed", FontRole.Heading);
        var installed = store.InstalledRegions().ToList();
        if (installed.Count == 0)
            Line("No map data installed.", FontRole.Bold, Brand.Danger);
        foreach (var id in installed)
        {
            var region = id;
            var m = store.CurrentManifest(id)!;
            var (_, message) = store.ResolveCurrent(id);
            var prev = store.PreviousVersion(id);
            Line($"{m.RegionName}{(m.IsSample ? " – SAMPLE DATA" : "")}", FontRole.Bold, m.IsSample ? Brand.Danger : Brand.Navy);
            Line($"Version {m.Version} · built {m.BuiltUtc.ToLocalTime():yyyy-MM-dd HH:mm} · data date {m.DataDate?.ToLocalTime():yyyy-MM-dd} · {store.SizeOnDisk(id) / 1_000_000.0:N0} MB on disk" +
                 (prev != null && prev != m.Version ? $" · previous {prev} kept" : ""));
            foreach (var s in m.Sources)
                Line($"• {s.Name} – {s.Licence} – downloaded {s.DownloadedUtc?.ToLocalTime():yyyy-MM-dd}", FontRole.Normal, Brand.Muted);
            if (message != null)
                Line("⚠ " + message, FontRole.Bold, Brand.Danger);
            Row(Button("Validate", ButtonStyle.Secondary, () => Validate(region)),
                Button("Roll back", ButtonStyle.Secondary, () => Rollback(region)),
                Button("Export USB package…", ButtonStyle.Secondary, () => _ = ExportAsync(region)),
                Button("Remove", ButtonStyle.Danger, () => Remove(region)));
        }

        Line("Update map data", FontRole.Heading);
        Line("Downloads the latest sources (resuming interrupted downloads, checking checksums), rebuilds tiles, routing and search, validates them, then switches over in one step. If anything fails, the map in use is not changed.", FontRole.Normal, Brand.Muted);
        var updatable = installed.Where(id => id != SampleRegion.RegionId && AppServices.Catalog.Find(id) != null).ToList();
        Add(Button(updatable.Count == 0 ? "Update map data (install a region first)" : $"Update map data ({string.Join(", ", updatable.Select(id => AppServices.Catalog.Find(id)!.Name))})",
            ButtonStyle.Accent, () => _ = UpdateAsync(updatable)));

        Line("Install regions", FontRole.Heading);
        foreach (var r in AppServices.Catalog.Regions)
        {
            var region = r;
            var size = _sizes.TryGetValue(r.Id, out var st) ? st.Sum(x => x.Bytes ?? 0) : r.ApproxDownloadBytes;
            var label = $"{(_selected.Contains(r.Id) ? "✓ " : "")}{r.Name} – download {(size / 1_000_000.0):N0} MB{(_sizes.ContainsKey(r.Id) ? "" : " (approx.)")}{(installed.Contains(r.Id) ? " – installed" : "")}";
            var b = Button(label, _selected.Contains(r.Id) ? ButtonStyle.Primary : ButtonStyle.Secondary, () =>
            {
                if (!_selected.Add(region.Id))
                    _selected.Remove(region.Id);
                Build();
            });
            b.TextAlign = ContentAlignment.MiddleLeft;
            Add(b);
            if (r.Notes.Length > 0)
                Line(r.Notes, FontRole.Normal, Brand.Muted);
            if (_sizes.TryGetValue(r.Id, out var statuses))
                foreach (var s in statuses)
                    Line($"• {s.Source.Name}: {(s.Bytes is { } bytes ? $"{bytes / 1_000_000.0:N0} MB" : "size unknown")}{(s.LastModifiedUtc is { } lm ? $", updated {lm:yyyy-MM-dd}" : "")}{(s.Error != null ? $" – {s.Error}" : "")}", FontRole.Normal, s.Error != null ? Brand.Danger : Brand.Muted);
        }
        Row(Button("Check sizes", ButtonStyle.Secondary, () => _ = CheckSizesAsync()),
            Button("Download, build and install", ButtonStyle.Primary, () => _ = UpdateAsync(_selected.ToList())));

        Line("Vehicles without internet", FontRole.Heading);
        Line("On a connected PC: install or update the region, then Export USB package. On the vehicle: Install from USB. Packages are checked file by file before anything changes.", FontRole.Normal, Brand.Muted);
        Row(Button("Install from USB…", ButtonStyle.Primary, () => _ = InstallPackageAsync()),
            Button("Build from files…", ButtonStyle.Secondary, () => _ = BuildFromFilesAsync()));

        Line("Imagery (satellite / aerial)", FontRole.Heading);
        Line("Imagery packages are MBTiles files of JPEG/PNG tiles (e.g. made with MapBuilder imagery, or exported from a service your organisation is licensed for). They work offline and show under Layers → Base map.", FontRole.Normal, Brand.Muted);
        var packages = AppServices.Imagery.Packages();
        if (packages.Count == 0)
            Line("No imagery packages installed.", FontRole.Normal, Brand.Muted);
        foreach (var pkg in packages)
        {
            var package = pkg;
            var bytes = File.Exists(pkg.FilePath) ? new FileInfo(pkg.FilePath!).Length : 0;
            Line($"{pkg.Name} – {bytes / 1_000_000.0:N0} MB, zoom {pkg.MinZoom}–{pkg.MaxZoom}" + (pkg.Attribution.Length > 0 ? $" · {pkg.Attribution}" : "") + (pkg.Licence.Length > 0 ? $" · {pkg.Licence}" : ""), FontRole.Bold);
            Row(Button("Remove", ButtonStyle.Danger, () =>
            {
                if (MessageBox.Show(this, $"Remove the imagery package {package.Name}?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
                try
                {
                    AppServices.Imagery.Delete(package);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                Build();
            }));
        }
        Row(Button("Install imagery package…", ButtonStyle.Secondary, InstallImagery));

        SharedServerSection();

        Line("Cell coverage (LTE / 5G)", FontRole.Heading);
        var cell = AppServices.Data.CellCoverage;
        Line(cell != null
                ? $"Installed: {cell.Metadata.GetValueOrDefault("description", "coverage file")} (imported {(DateTime.TryParse(cell.Metadata.GetValueOrDefault("built"), out var built) ? built.ToLocalTime().ToString("yyyy-MM-dd") : "–")}). Show it under Layers → Radio and cell coverage."
                : "Not installed.", FontRole.Normal, cell != null ? Brand.Navy : Brand.Muted);
        Line("Download the national mobile coverage map (LTE and 5G, all carriers combined) as KML/KMZ from the CRTC's mobile coverage page or the Atlas of Canada " +
             "Wireless Data Network map, on a connected PC, then import it here. Only the part over the installed map is kept. The maps show what carriers report, " +
             "not measured service – check the licence shown with the download.", FontRole.Normal, Brand.Muted);
        Row(Button("Import coverage file(s)…", ButtonStyle.Secondary, () => _ = ImportCellCoverageAsync()),
            Button("Remove", ButtonStyle.Danger, () =>
            {
                if (cell == null || MessageBox.Show(this, "Remove the cell coverage layer?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                    return;
                var path = AppServices.Data.CellCoveragePath;
                AppServices.Settings.ShowCellCoverage = false;
                AppServices.Data.CloseCellCoverage();
                try
                {
                    File.Delete(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                AppServices.Data.Load();
                Build();
            }));

        Line("AEDs", FontRole.Heading);
        var aeds = UpdateService.AedImports(store);
        Line(aeds.Count == 0 ? "No AED registry imported. OpenStreetMap AEDs are always included." :
            "Imported: " + string.Join(", ", aeds.Select(a => $"{Path.GetFileName(a.Path)} ({a.SourceName})")), FontRole.Normal, Brand.Muted);
        Line("CSV columns: name, latitude, longitude, address, access, location, last_verified, source, id; or GeoJSON, KML, KMZ or GPX points (name, description as the location inside). Imported AEDs replace OSM entries within 25 m and keep both sources.", FontRole.Normal, Brand.Muted);
        Row(Button("Import AED file…", ButtonStyle.Secondary, () => _ = ImportAedAsync()));

        Line("Sample data", FontRole.Heading);
        Line("A fictitious region for trying the app (red SAMPLE DATA banner).", FontRole.Normal, Brand.Muted);
        Row(Button(installed.Contains(SampleRegion.RegionId) ? "Rebuild sample" : "Install sample", ButtonStyle.Secondary, () => _ = InstallSampleAsync()),
            Button("Remove sample", ButtonStyle.Secondary, () => Remove(SampleRegion.RegionId)));

        if (_log.Length > 0)
        {
            Line("Last result", FontRole.Heading);
            var box = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Height = 220, Text = _log.Replace("\n", Environment.NewLine), Margin = new Padding(0, 3, 0, 3) };
            Add(box);
        }
        UiMode.Apply(_stack);
        _stack.ResumeLayout(true);
    }

    // ------------------------------------------------------------------ operations

    private void InstallImagery()
    {
        using var d = new OpenFileDialog { Filter = "Imagery package (*.mbtiles)|*.mbtiles", Title = "Install imagery package" };
        if (d.ShowDialog(this) != DialogResult.OK)
            return;
        try
        {
            var pkg = AppServices.Imagery.Install(d.FileName);
            AppServices.Imagery.Apply();
            _log = $"Installed imagery {pkg.Name} (zoom {pkg.MinZoom}–{pkg.MaxZoom}). Choose it under Layers → Base map.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
        {
            _log = "Could not install the imagery package: " + ex.Message;
        }
        Build();
    }

    private void SetBusy(bool busy, string stage = "")
    {
        _busy = busy;
        _progressPanel.Visible = busy;
        _stage.Text = stage;
        _bar.Value = 0;
        Build();
    }

    private IProgress<(string Stage, double Fraction)> Progress() => new Progress<(string Stage, double Fraction)>(p =>
    {
        if (IsDisposed)
            return;
        _stage.Text = p.Stage;
        _bar.Value = (int)Math.Clamp(p.Fraction * 1000, 0, 1000);
    });

    private void Finish(string log, bool reload)
    {
        _log = log;
        _busy = false;
        _progressPanel.Visible = false;
        if (reload)
            AppServices.ReloadData();
        Build();
    }

    private void ChooseFolder()
    {
        using var d = new FolderBrowserDialog { Description = "Folder for Field Map data (may be a second drive or SD card)", UseDescriptionForTitle = true, SelectedPath = AppServices.Store.Root };
        if (d.ShowDialog(this) != DialogResult.OK)
            return;
        try
        {
            AppServices.UseDataFolder(d.SelectedPath);
            _log = $"Using data folder {d.SelectedPath}. Map data already in this folder was loaded.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            MessageBox.Show(this, "That folder can't be used: " + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        Build();
    }

    private void Validate(string id)
    {
        var dir = AppServices.Store.CurrentDir(id);
        if (dir == null)
            return;
        Cursor = Cursors.WaitCursor;
        var report = RegionValidator.Validate(dir);
        Cursor = Cursors.Default;
        _log = (report.Ok ? "Validation passed.\n" : "Validation FAILED.\n") + report + "\n\nSpot-check these entries against the source:\n" + string.Join("\n", report.SpotChecks);
        Build();
    }

    private void Rollback(string id)
    {
        var prev = AppServices.Store.PreviousVersion(id);
        if (prev == null)
        {
            MessageBox.Show(this, "There is no previous version to go back to.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        if (MessageBox.Show(this, $"Switch back to version {prev}? You can switch forward again the same way.", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        var now = AppServices.Store.Rollback(id);
        Finish(now == null ? "Rollback was not possible (the previous version is missing or damaged)." : $"Now using version {now}.", reload: now != null);
    }

    private void Remove(string id)
    {
        if (!AppServices.Store.InstalledRegions().Contains(id))
            return;
        if (MessageBox.Show(this, $"Remove the {id} map data from this computer?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            return;
        AppServices.Data.Dispose();
        AppServices.Store.RemoveRegion(id);
        Finish($"Removed {id}.", reload: true);
    }

    private async Task CheckSizesAsync()
    {
        var ids = _selected.Count > 0 ? _selected.ToList() : AppServices.Catalog.Regions.Select(r => r.Id).ToList();
        SetBusy(true, "Asking the servers for sizes…");
        foreach (var id in ids)
            if (AppServices.Catalog.Find(id) is { } r)
                _sizes[id] = await Service.CheckSourcesAsync(r);
        Finish(_sizes.Values.SelectMany(x => x).Any(x => x.Error != null) ? "Some servers could not be reached (offline?). Sizes shown are estimates." : "Sizes updated.", reload: false);
    }

    private async Task UpdateAsync(List<string> ids)
    {
        if (ids.Count == 0)
        {
            MessageBox.Show(this, "Choose one or more regions first.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        var regions = ids.Select(id => AppServices.Catalog.Find(id)).OfType<RegionDefinition>().ToList();
        var total = regions.Sum(r => _sizes.TryGetValue(r.Id, out var s) ? s.Sum(x => x.Bytes ?? 0) : r.ApproxDownloadBytes);
        if (MessageBox.Show(this, $"Download up to {total / 1_000_000.0:N0} MB and rebuild {string.Join(", ", regions.Select(r => r.Name))}?\n\n" +
                                  "Building British Columbia takes 20–40 minutes and several GB of memory on a laptop. The current map stays usable until the new data is validated and switched in.",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        _cancel = new CancellationTokenSource();
        SetBusy(true, "Starting…");
        var log = new List<string>();
        var any = false;
        foreach (var r in regions)
        {
            try
            {
                var result = await Service.UpdateAsync(r, Progress(), _cancel.Token);
                log.Add($"{r.Name}: {result.Message}");
                if (result.Report != null)
                    log.Add(result.Report.ToString());
                any |= result.Success;
            }
            catch (OperationCanceledException)
            {
                log.Add($"{r.Name}: cancelled. The map data in use was not changed; downloads resume next time.");
                break;
            }
        }
        Finish(string.Join("\n", log), reload: any);
    }

    private async Task ExportAsync(string id)
    {
        using var d = new FolderBrowserDialog { Description = "Where to write the update package (e.g. a USB stick)", UseDescriptionForTitle = true };
        if (d.ShowDialog(this) != DialogResult.OK)
            return;
        SetBusy(true, "Writing update package…");
        try
        {
            var progress = Progress();
            var path = await Task.Run(() => UpdatePackage.Export(AppServices.Store, id, d.SelectedPath, new Progress<double>(f => progress.Report(("Writing update package", f)))));
            Finish($"Wrote {path} ({new FileInfo(path).Length / 1_000_000.0:N0} MB). On the vehicle: Data & updates → Install from USB.", reload: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Finish("Export failed: " + ex.Message, reload: false);
        }
    }

    private async Task InstallPackageAsync()
    {
        using var d = new OpenFileDialog { Filter = "Field Map update package (*.fmupdate)|*.fmupdate", Title = "Choose the update package (e.g. on the USB stick)" };
        if (d.ShowDialog(this) != DialogResult.OK)
            return;
        SetBusy(true, "Checking the package…");
        var progress = Progress();
        var result = await Task.Run(() => UpdatePackage.Install(AppServices.Store, d.FileName, progress));
        Finish(result.Message + (result.Report != null ? "\n" + result.Report : ""), reload: result.Success);
    }

    private async Task BuildFromFilesAsync()
    {
        var region = _selected.Select(id => AppServices.Catalog.Find(id)).OfType<RegionDefinition>().FirstOrDefault(r => r.Sources.Count(s => s.Kind == SourceKinds.OsmPbf) == 1);
        if (region == null)
        {
            MessageBox.Show(this, "Select British Columbia or Alberta under Install regions first, then choose its downloaded files.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        using var pbf = new OpenFileDialog { Filter = "OpenStreetMap extract (*.osm.pbf)|*.osm.pbf|OSM XML (*.osm)|*.osm", Title = $"OpenStreetMap extract for {region.Name}" };
        if (pbf.ShowDialog(this) != DialogResult.OK)
            return;
        using var oda = new OpenFileDialog { Filter = "Address points (*.zip;*.csv)|*.zip;*.csv", Title = "Address points (optional – Cancel to skip)" };
        var addresses = oda.ShowDialog(this) == DialogResult.OK ? new[] { oda.FileName } : Array.Empty<string>();
        _cancel = new CancellationTokenSource();
        SetBusy(true, "Building…");
        var progress = Progress();
        try
        {
            var files = UpdateService.LocalSources(region, pbf.FileName, addresses, Array.Empty<string>());
            var service = Service;
            var result = await Task.Run(() => service.BuildAndPublish(region, files, progress, _cancel.Token));
            Finish(result.Message + (result.Report != null ? "\n" + result.Report : ""), reload: result.Success);
        }
        catch (ArgumentException ex)
        {
            Finish(ex.Message, reload: false);
        }
    }

    private async Task ImportCellCoverageAsync()
    {
        using var d = new OpenFileDialog { Filter = "Coverage maps (*.kml;*.kmz;*.geojson;*.json)|*.kml;*.kmz;*.geojson;*.json|All files (*.*)|*.*", Multiselect = true, Title = "Cell coverage files" };
        if (d.ShowDialog(this) != DialogResult.OK)
            return;
        var files = d.FileNames.ToList();
        var path = AppServices.Data.CellCoveragePath;
        var temp = path + ".new";
        var clip = AppServices.Data.HasData ? AppServices.Data.Bounds.Expand(20000) : (GeoBounds?)null;
        SetBusy(true, "Building the cell coverage layer…");
        var progress = Progress();
        try
        {
            var summary = await Task.Run(() => Core.Radio.CellCoverage.Build(files, temp, clip, new Progress<double>(f => progress.Report(("Building the cell coverage layer", f)))));
            AppServices.Data.CloseCellCoverage();
            File.Move(temp, path, overwrite: true);
            AppServices.Settings.ShowCellCoverage = true;
            AppServices.Settings.Save();
            AppServices.Data.Load();
            _log = $"Cell coverage imported from {string.Join(", ", files.Select(Path.GetFileName))}: {summary.Areas:N0} areas (" +
                   string.Join(", ", summary.ByKind.Select(k => $"{Core.Radio.CellCoverage.KindLabel(k.Key)} {k.Value:N0}")) + ")." +
                   (summary.Years.Count > 0 ? $" Showing: {summary.Description}." : "") +
                   (summary.Warnings.Count > 0 ? "\n" + string.Join("\n", summary.Warnings.Take(10)) : "") +
                   (summary.ByKind.ContainsKey("other") ? "\nSome areas didn't say which technology they are for and are shown as 'other' (grey)." : "");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException or System.Text.Json.JsonException)
        {
            _log = "The coverage file could not be imported: " + ex.Message;
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { }
        }
        Finish(_log, reload: false);
    }

    private async Task ImportAedAsync()
    {
        using var d = new OpenFileDialog { Filter = AedFile.FileFilter };
        if (d.ShowDialog(this) != DialogResult.OK)
            return;
        List<AedRow> rows;
        try
        {
            rows = AedFile.Read(d.FileName, Path.GetFileNameWithoutExtension(d.FileName));
        }
        catch (Exception ex) when (ex is IOException or FormatException or InvalidDataException or System.Text.Json.JsonException or System.Xml.XmlException)
        {
            MessageBox.Show(this, "The file could not be read: " + ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (rows.Count == 0)
        {
            MessageBox.Show(this, "No AED sites were found. The list needs a name or address column, and latitude/longitude columns or street addresses.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        // Sites with only an address are placed with the offline address search of the installed map data.
        SetBusy(true, "Placing AEDs listed by address…");
        var data = AppServices.Data;
        Func<string, IReadOnlyList<Core.Search.SearchResult>>? search = data.HasData ? q => data.Search.Search(q, null, 8) : null;
        var report = await Task.Run(() => AedFile.Locate(rows, search));
        SetBusy(false);
        var placed = rows.Where(r => r.HasPosition).ToList();
        var notPlaced = rows.Where(r => !r.HasPosition).ToList();
        var summary = new StringBuilder();
        summary.AppendLine($"{rows.Count:N0} AED sites in {Path.GetFileName(d.FileName)} ({rows.Sum(r => r.Count ?? 1):N0} AEDs):");
        summary.AppendLine($"• {report.Given:N0} with coordinates");
        if (report.FromText > 0)
            summary.AppendLine($"• {report.FromText:N0} from coordinates written in the list");
        if (report.ByAddress > 0)
            summary.AppendLine($"• {report.ByAddress:N0} placed by street address (approximate – shown as such)");
        if (report.NotPlaced > 0)
            summary.AppendLine($"• {report.NotPlaced:N0} could not be placed{(search == null ? " (no map data installed to look addresses up)" : " (address not found in the installed map data, or no house number)")} – saved to a list for checking");
        foreach (var g in rows.GroupBy(r => r.Source))
            summary.AppendLine($"   {g.Key}: {g.Count(r => r.HasPosition):N0} of {g.Count():N0} placed");
        summary.AppendLine();
        summary.AppendLine("AED lists go out of date: every AED shows its source and when it was imported, with the warning to confirm with dispatch.");
        if (placed.Count == 0)
        {
            MessageBox.Show(this, summary + "\nNothing could be placed on the map.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (MessageBox.Show(this, summary + "\nImport the placed AEDs?", Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            return;
        var source = InputDialog.Ask(this, "AED source", "Source name for rows that don't name their own source:", Path.GetFileNameWithoutExtension(d.FileName));
        if (string.IsNullOrWhiteSpace(source))
            return;
        // Store the list as the plain CSV every build reads (with positions found), and the rest for checking.
        var safe = string.Concat(Path.GetFileNameWithoutExtension(d.FileName).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var temp = Path.Combine(Path.GetTempPath(), "fieldmap-aed-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(temp);
        var csv = Path.Combine(temp, safe + ".csv");
        AedFile.WriteCsv(csv, placed, DateTime.UtcNow);
        UpdateService.AddAedImport(AppServices.Store, csv, source);
        string? notPlacedFile = null;
        if (notPlaced.Count > 0)
        {
            var dir = Path.Combine(AppServices.Store.ImportsDir, "aed-not-placed");
            Directory.CreateDirectory(dir);
            notPlacedFile = Path.Combine(dir, safe + "-not-placed.csv");
            AedFile.WriteCsv(notPlacedFile, notPlaced, DateTime.UtcNow);
        }
        Directory.Delete(temp, true);
        var aeds = placed;
        // Apply now: rebuild installed regions from the cached downloads (or the sample).
        SetBusy(true, "Merging AEDs…");
        var log = new List<string> { $"Imported {aeds.Count:N0} AED sites from {Path.GetFileName(d.FileName)}. They are merged into every future build." };
        if (notPlacedFile != null)
            log.Add($"{notPlaced.Count:N0} sites without a position are listed in {notPlacedFile}. Add latitude/longitude there (or install the province's map data) and import that file again.");
        var (any, rebuilt) = await SharedSyncService.RebuildAsync(Progress());
        log.AddRange(rebuilt);
        Finish(string.Join("\n", log), reload: any);
    }

    private async Task InstallSampleAsync()
    {
        SetBusy(true, "Building the sample region…");
        var service = Service;
        var progress = Progress();
        var result = await Task.Run(() => service.InstallSample(progress));
        Finish(result.Message, reload: result.Success);
    }
}
