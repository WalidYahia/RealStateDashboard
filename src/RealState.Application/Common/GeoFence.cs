using RealState.Application.Entities;

namespace RealState.Application.Common;

/// <summary>
/// The geofence rule for mobile check-in / check-out (نطاق الحضور الجغرافي). The server is the authority: the app may
/// pre-check with the same rule for a friendly message, but the punch is accepted or refused here.
/// </summary>
public static class GeoFence
{
    private const double EarthRadiusMeters = 6_371_000;

    /// <summary>Great-circle (haversine) distance between two WGS-84 points, in metres.</summary>
    public static double DistanceMeters(double lat1, double lon1, double lat2, double lon2)
    {
        static double Rad(double d) => d * Math.PI / 180;
        var dLat = Rad(lat2 - lat1);
        var dLon = Rad(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
              + Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * EarthRadiusMeters * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    public static bool IsValidPoint(double lat, double lon) =>
        lat is >= -90 and <= 90 && lon is >= -180 and <= 180 && !(lat == 0 && lon == 0);

    /// <summary>Outcome of checking a position against the employee's allowed circle.</summary>
    /// <param name="Allowed">May the punch be recorded?</param>
    /// <param name="Inside">Is the point inside the circle (false when the branch has no location)?</param>
    /// <param name="DistanceMeters">Distance to the branch location; null when the branch has no location.</param>
    public sealed record Result(bool Allowed, bool Inside, double? DistanceMeters);

    /// <summary>
    /// Checks a point against the circle of the employee's branch location + the employee's allowed radius. When
    /// geofencing is off the punch is always allowed (the distance is still reported). When it's on and the branch
    /// has no location, the punch is refused.
    /// </summary>
    public static Result Evaluate(Employee employee, Branch? branch, double lat, double lon)
    {
        if (branch?.Latitude is not double bLat || branch.Longitude is not double bLon)
            return new Result(!employee.GeoFenceEnabled, false, null);
        var distance = DistanceMeters(lat, lon, bLat, bLon);
        var inside = distance <= employee.GeoRadiusMeters;
        return new Result(inside || !employee.GeoFenceEnabled, inside, distance);
    }
}
