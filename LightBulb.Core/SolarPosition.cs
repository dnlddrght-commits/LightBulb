using System;

namespace LightBulb.Core;

// Computes the Sun's elevation angle (degrees above the horizon) for a given location
// and instant, using the standard low-precision solar position algorithm
// (https://en.wikipedia.org/wiki/Position_of_the_Sun#Approximate_position).
// Accurate to ~0.01 degrees, which is ample for driving color/brightness.
public static class SolarPosition
{
    private static double DegreesToRadians(double degrees) => degrees * (Math.PI / 180);

    private static double RadiansToDegrees(double radians) => radians * (180 / Math.PI);

    private static double Wrap(double value, double max) => ((value % max) + max) % max;

    public static double GetElevation(GeoLocation location, DateTimeOffset instant) =>
        GetHorizontal(location, instant).Elevation;

    // Elevation (degrees above the horizon) and azimuth (degrees from due south, negative = east,
    // positive = west) of the Sun.
    public static (double Elevation, double Azimuth) GetHorizontal(
        GeoLocation location,
        DateTimeOffset instant
    )
    {
        // Days since the J2000.0 epoch (2000-01-01 12:00 UTC), via the Julian date.
        var julianDate = instant.ToUnixTimeMilliseconds() / 86_400_000.0 + 2_440_587.5;
        var n = julianDate - 2_451_545.0;

        // Mean longitude and mean anomaly of the Sun.
        var meanLongitude = Wrap(280.460 + 0.9856474 * n, 360);
        var meanAnomaly = DegreesToRadians(Wrap(357.528 + 0.9856003 * n, 360));

        // Ecliptic longitude (apparent).
        var eclipticLongitude = DegreesToRadians(
            meanLongitude + 1.915 * Math.Sin(meanAnomaly) + 0.020 * Math.Sin(2 * meanAnomaly)
        );

        // Obliquity of the ecliptic.
        var obliquity = DegreesToRadians(23.439 - 0.0000004 * n);

        // Declination and right ascension of the Sun.
        var declination = Math.Asin(Math.Sin(obliquity) * Math.Sin(eclipticLongitude));
        var rightAscension = Math.Atan2(
            Math.Cos(obliquity) * Math.Sin(eclipticLongitude),
            Math.Cos(eclipticLongitude)
        );

        // Greenwich mean sidereal time -> local sidereal time -> hour angle.
        var gmstHours = Wrap(18.697374558 + 24.06570982441908 * n, 24);
        var localSiderealTime = DegreesToRadians(gmstHours * 15 + location.Longitude);
        var hourAngle = localSiderealTime - rightAscension;

        var latitude = DegreesToRadians(location.Latitude);
        var elevation = Math.Asin(
            Math.Sin(latitude) * Math.Sin(declination)
                + Math.Cos(latitude) * Math.Cos(declination) * Math.Cos(hourAngle)
        );

        // Azimuth from due south (positive toward the west).
        var azimuth = Math.Atan2(
            Math.Sin(hourAngle),
            Math.Cos(hourAngle) * Math.Sin(latitude) - Math.Tan(declination) * Math.Cos(latitude)
        );

        return (RadiansToDegrees(elevation), RadiansToDegrees(azimuth));
    }
}
