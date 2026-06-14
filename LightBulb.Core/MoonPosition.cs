using System;

namespace LightBulb.Core;

// Lunar astronomy ported from the user's Hue program (solar.py): the Moon's altitude,
// illuminated fraction (phase), and resulting outdoor illuminance. Low-precision lunar
// theory (Meeus, "Astronomical Algorithms"), accurate to a fraction of a degree — far more
// than enough to drive brightness. Drives the dashboard moonlight readout and the
// moon-vs-nightlight choice.
public static class MoonPosition
{
    private static double DegreesToRadians(double degrees) => degrees * (Math.PI / 180);

    private static double RadiansToDegrees(double radians) => radians * (180 / Math.PI);

    private static double Wrap360(double value) => ((value % 360) + 360) % 360;

    // Days since the J2000.0 epoch (Julian date), via the Unix timestamp.
    private static double JulianDate(DateTimeOffset instant) =>
        instant.ToUnixTimeMilliseconds() / 86_400_000.0 + 2_440_587.5;

    // Geocentric ecliptic longitude/latitude (deg) and the Moon's mean elements (Meeus ch.47,
    // truncated to the largest periodic terms). Returns the Sun/Moon elements needed for phase.
    private static (
        double Longitude,
        double Latitude,
        double Elongation,
        double SunAnomaly,
        double MoonAnomaly
    ) GetEcliptic(double julianDate)
    {
        var t = (julianDate - 2_451_545.0) / 36525.0;

        // Mean elements (degrees).
        var meanLongitude = 218.3164477 + 481267.88123421 * t;
        var elongation = 297.8501921 + 445267.1114034 * t;
        var sunAnomaly = 357.5291092 + 35999.0502909 * t;
        var moonAnomaly = 134.9633964 + 477198.8675055 * t;
        var argLatitude = 93.2720950 + 483202.0175233 * t;

        var d = DegreesToRadians(Wrap360(elongation));
        var m = DegreesToRadians(Wrap360(sunAnomaly));
        var mp = DegreesToRadians(Wrap360(moonAnomaly));
        var f = DegreesToRadians(Wrap360(argLatitude));

        var lon =
            meanLongitude
            + 6.288774 * Math.Sin(mp)
            + 1.274027 * Math.Sin(2 * d - mp)
            + 0.658314 * Math.Sin(2 * d)
            + 0.213618 * Math.Sin(2 * mp)
            - 0.185116 * Math.Sin(m)
            - 0.114332 * Math.Sin(2 * f);

        var lat =
            5.128122 * Math.Sin(f)
            + 0.280602 * Math.Sin(mp + f)
            + 0.277693 * Math.Sin(mp - f)
            + 0.173237 * Math.Sin(2 * d - f)
            + 0.055413 * Math.Sin(2 * d + f - mp)
            + 0.046271 * Math.Sin(2 * d - f - mp);

        return (Wrap360(lon), lat, Wrap360(elongation), Wrap360(sunAnomaly), Wrap360(moonAnomaly));
    }

    private static (double RightAscension, double Declination) EclipticToEquatorial(
        double longitudeDeg,
        double latitudeDeg,
        double julianDate
    )
    {
        var t = (julianDate - 2_451_545.0) / 36525.0;
        var eps = DegreesToRadians(23.439291 - 0.0130042 * t);
        var lam = DegreesToRadians(longitudeDeg);
        var bet = DegreesToRadians(latitudeDeg);

        var sinDec = Math.Sin(bet) * Math.Cos(eps) + Math.Cos(bet) * Math.Sin(eps) * Math.Sin(lam);
        sinDec = Math.Clamp(sinDec, -1, 1);
        var dec = Math.Asin(sinDec);

        var yy = Math.Sin(lam) * Math.Cos(eps) - Math.Tan(bet) * Math.Sin(eps);
        var xx = Math.Cos(lam);
        var ra = Math.Atan2(yy, xx);

        return (Wrap360(RadiansToDegrees(ra)), RadiansToDegrees(dec));
    }

    private static double GreenwichSiderealDeg(double julianDate)
    {
        var t = (julianDate - 2_451_545.0) / 36525.0;
        var theta =
            280.46061837
            + 360.98564736629 * (julianDate - 2_451_545.0)
            + 0.000387933 * t * t
            - t * t * t / 38_710_000.0;
        return Wrap360(theta);
    }

    // Geometric altitude of the Moon's center (degrees) above the horizon.
    public static double GetAltitude(GeoLocation location, DateTimeOffset instant) =>
        GetHorizontal(location, instant).Altitude;

    // Altitude (degrees above the horizon) and azimuth (degrees from due south, negative = east,
    // positive = west) of the Moon.
    public static (double Altitude, double Azimuth) GetHorizontal(
        GeoLocation location,
        DateTimeOffset instant
    )
    {
        var jd = JulianDate(instant);
        var (elon, elat, _, _, _) = GetEcliptic(jd);
        var (ra, dec) = EclipticToEquatorial(elon, elat, jd);

        var gst = GreenwichSiderealDeg(jd);
        var lst = Wrap360(gst + location.Longitude);
        var hourAngle = DegreesToRadians(Wrap360(lst - ra));

        var lat = DegreesToRadians(location.Latitude);
        var decR = DegreesToRadians(dec);

        var sinAlt =
            Math.Sin(lat) * Math.Sin(decR) + Math.Cos(lat) * Math.Cos(decR) * Math.Cos(hourAngle);
        var altitude = Math.Asin(Math.Clamp(sinAlt, -1, 1));

        // Azimuth from due south (positive toward the west).
        var azimuth = Math.Atan2(
            Math.Sin(hourAngle),
            Math.Cos(hourAngle) * Math.Sin(lat) - Math.Tan(decR) * Math.Cos(lat)
        );

        return (RadiansToDegrees(altitude), RadiansToDegrees(azimuth));
    }

    // Fraction of the Moon's disc that is lit (0 = new, 1 = full), from the Sun-Moon elongation.
    public static double GetIlluminatedFraction(DateTimeOffset instant)
    {
        var jd = JulianDate(instant);
        var (_, _, elongation, sunAnomaly, moonAnomaly) = GetEcliptic(jd);

        var d = DegreesToRadians(elongation);
        var m = DegreesToRadians(sunAnomaly);
        var mp = DegreesToRadians(moonAnomaly);

        // Phase angle of the Moon (deg), Meeus 48.4 (approx).
        var i =
            180.0
            - elongation
            - 6.289 * Math.Sin(mp)
            + 2.100 * Math.Sin(m)
            - 1.274 * Math.Sin(2 * d - mp)
            - 0.658 * Math.Sin(2 * d)
            - 0.214 * Math.Sin(2 * mp)
            - 0.110 * Math.Sin(d);

        var phaseAngle = DegreesToRadians(Wrap360(i));
        return (1.0 + Math.Cos(phaseAngle)) / 2.0;
    }

    // Approximate horizontal illuminance (lux) from the Moon. Full moon near the zenith on a
    // clear night is ~0.25 lux; scales down by phase and altitude, 0 when the Moon is down.
    public static double GetIlluminanceLux(GeoLocation location, DateTimeOffset instant)
    {
        var alt = GetAltitude(location, instant);
        if (alt <= 0)
            return 0;

        var frac = GetIlluminatedFraction(instant);

        const double fullZenithLux = 0.25;
        var phaseFactor = Math.Pow(frac, 2.5);

        var altR = DegreesToRadians(alt);
        var altitudeFactor = Math.Sin(altR) * (0.5 + 0.5 * Math.Sin(altR));

        return fullZenithLux * phaseFactor * altitudeFactor;
    }
}
