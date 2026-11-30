using FieldMap.Core.Geo;
using FieldMap.Core.Radio;

namespace FieldMap.Services;

/// <summary>
/// Estimated range of every repeater for the range rings (<see cref="RepeaterRange"/>), worked out in the background
/// whenever the repeater list or the installed elevation data changes.
/// </summary>
public sealed class RepeaterRangeService
{
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private IReadOnlyDictionary<string, double> _ranges = new Dictionary<string, double>();
    private int _generation;

    public IReadOnlyDictionary<string, double> Ranges => _ranges;

    /// <summary>Raised on the UI thread when new estimates are ready.</summary>
    public event EventHandler? Changed;

    public double? For(string repeaterId) => _ranges.TryGetValue(repeaterId, out var km) ? km : null;

    public void Recompute(IReadOnlyList<Repeater> repeaters, MapDataService data)
    {
        var generation = Interlocked.Increment(ref _generation);
        var list = repeaters.ToList();
        Task.Run(() =>
        {
            var result = new Dictionary<string, double>(list.Count);
            foreach (var r in list)
            {
                if (generation != Volatile.Read(ref _generation))
                    return; // a newer list arrived
                double? Elevation(GeoPoint p)
                {
                    try { return data.TerrainAt(p)?.Elevation(p); }
                    catch (Exception ex) when (ex is IOException or Microsoft.Data.Sqlite.SqliteException or ObjectDisposedException) { return null; }
                }
                result[r.Id] = RepeaterRange.EstimateKm(r, data.HasTerrain ? Elevation : null);
            }
            if (generation != Volatile.Read(ref _generation))
                return;
            _ranges = result;
            if (_ui != null)
                _ui.Post(_ => Changed?.Invoke(this, EventArgs.Empty), null);
            else
                Changed?.Invoke(this, EventArgs.Empty);
        });
    }
}
