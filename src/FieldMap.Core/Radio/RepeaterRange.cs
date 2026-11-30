using FieldMap.Core.Geo;

namespace FieldMap.Core.Radio;

/// <summary>
/// A quick estimate of how far a repeater reaches, for the range rings on the map: the radio horizon between the
/// repeater's antenna and a vehicle radio, using the antenna's height above the surrounding terrain when elevation
/// data is installed. It ignores power, trees and buildings and single ridges, so it's a rough guide only; the
/// terrain coverage prediction (tap a repeater) is the detailed answer.
/// </summary>
public static class RepeaterRange
{
    /// <summary>Antenna height above ground when the list doesn't give one (towers are typically 10–30 m).</summary>
    public const double DefaultAntennaHeightM = 15;

    /// <summary>Vehicle antenna height used for the far end.</summary>
    public const double MobileHeightM = 1.5;

    public const double MinKm = 3;
    public const double MaxKm = 120;

    /// <summary>
    /// Height of the antenna above average terrain (HAAT): ground plus antenna at the site, minus the average ground
    /// 3–16 km away along 8 directions (the method used for broadcast and land-mobile planning). Null without elevation.
    /// </summary>
    public static double? HeightAboveAverageTerrain(Repeater r, Func<GeoPoint, double?> elevation)
    {
        if (elevation(r.Point) is not { } site)
            return null;
        var sum = 0.0;
        var n = 0;
        for (var bearing = 0; bearing < 360; bearing += 45)
            for (var km = 3.0; km <= 16; km += 1)
                if (elevation(Geometry.Destination(r.Point, bearing, km * 1000)) is { } g)
                {
                    sum += g;
                    n++;
                }
        if (n < 20)
            return null;
        return site + (r.AntennaHeightM ?? DefaultAntennaHeightM) - sum / n;
    }

    /// <summary>Estimated range in km to a vehicle radio (radio horizon with the usual 4/3-earth bending).</summary>
    public static double EstimateKm(Repeater r, Func<GeoPoint, double?>? elevation)
    {
        var antenna = r.AntennaHeightM ?? DefaultAntennaHeightM;
        var height = elevation != null && HeightAboveAverageTerrain(r, elevation) is { } haat ? haat : antenna;
        // In a valley the site can sit below the surrounding ground: still reaches the valley itself.
        height = Math.Max(height, 3);
        var km = 4.12 * (Math.Sqrt(height) + Math.Sqrt(MobileHeightM));
        return Math.Clamp(km, MinKm, MaxKm);
    }
}
