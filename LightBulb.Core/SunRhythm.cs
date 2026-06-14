using System;

namespace LightBulb.Core;

public enum LightSource
{
    Off,
    Sun,
    Moon,
    Nightlight,
}

// A live reading of one natural light source, for the dashboard bars.
// HueBrightness is on the Hue 1..254 scale (0 = source not contributing); Lux is the real
// outdoor illuminance; Fraction is the moon's illuminated fraction (0 for the sun).
public sealed record LightReading(
    LightSource Source,
    string Phase,
    double X,
    double Y,
    int HueBrightness,
    double Lux,
    bool IsUp,
    double Fraction
);

// How vivid each phase's sky color is on screen (0 = neutral white, 1 = full sky color).
// Each phase has its own knob so daytime, dusk, and night can be tuned independently.
public readonly record struct ColorIntensities(double Daylight, double Twilight, double Moonlight);

// Unified natural-light model ported from the user's Hue program (solar.py). Color/brightness
// are driven by the real positions of the Sun and Moon. See sun_rhythm_equations.txt (sun) and
// solar.py (moon + combination).
public static class SunRhythm
{
    // Astronomical twilight: below this the Sun no longer contributes light.
    public const double NightThreshold = -18;

    // CIE 1931 white point (D65), used to desaturate gradients toward neutral.
    private const double WhitePointX = 0.3127;
    private const double WhitePointY = 0.3290;

    private const double HorizonBrightness = 130; // Hue brightness at the horizon (sun at 0°).

    // Moonlight (solar.py): warm amber (~2200K), kept deliberately warm for sleep.
    private static readonly (double X, double Y) MoonXy = (0.502, 0.412);
    private const int MoonMaxBri = 8; // full-moon-at-zenith ceiling on the Hue scale
    private const double MoonReferenceLux = 0.25; // lux the ceiling corresponds to
    private const int NightlightFloorBri = 3; // faint always-on night glow

    // Degrees of solar descent below the night threshold over which the screen color
    // cross-fades from the twilight end-color into the moonlight color (a gentle handoff).
    private const double MoonlightBlendDegrees = 5;

    // Section 4: hand-tuned twilight xy anchors (descending elevation).
    private static readonly (double Elevation, double X, double Y)[] TwilightAnchors =
    [
        (0.0, 0.560, 0.410), // amber / orange (horizon)
        (-2.0, 0.545, 0.380), // deep orange
        (-4.0, 0.500, 0.330), // rose / salmon
        (-6.0, 0.430, 0.270), // pink-magenta (civil dusk bloom)
        (-9.0, 0.360, 0.220), // violet / magenta
        (-12.0, 0.300, 0.180), // blue-violet (nautical)
        (-15.0, 0.250, 0.160), // deep blue
        (-18.0, 0.200, 0.150), // faint near-night blue
    ];

    // Section 3: reference sky illuminance (lux) by elevation, used in log space.
    private static readonly (double Elevation, double Lux)[] TwilightLux =
    [
        (0.0, 400.0),
        (-1.0, 250.0),
        (-3.0, 100.0),
        (-6.0, 25.0),
        (-9.0, 5.0),
        (-12.0, 1.5),
        (-15.0, 0.2),
        (-18.0, 0.002),
    ];

    // ----- Sun color & brightness -----

    // Section 1: solar elevation -> color temperature (Kelvin).
    public static double GetTemperature(double elevation)
    {
        if (elevation >= 0)
        {
            var t = Math.Min(elevation, 90) / 90;
            return Math.Min(2100 + 4400 * Math.Sqrt(t), 6500);
        }

        var tw = Math.Clamp((elevation + 18) / 18, 0, 1);
        return 1800 + 300 * tw;
    }

    // Section 2: Kelvin -> CIE 1931 xy (Planckian/daylight locus, CIE approximation).
    public static (double X, double Y) TemperatureToXy(double kelvin)
    {
        var t = Math.Clamp(kelvin, 1000, 25000);
        var t2 = t * t;
        var t3 = t2 * t;

        var x =
            t <= 4000
                ? -0.2661239e9 / t3 - 0.2343589e6 / t2 + 0.8776956e3 / t + 0.179910
                : -3.0258469e9 / t3 + 2.1070379e6 / t2 + 0.2226347e3 / t + 0.240390;

        var x2 = x * x;
        var x3 = x2 * x;

        var y =
            t <= 2222 ? -1.1063814 * x3 - 1.34811020 * x2 + 2.18555832 * x - 0.20219683
            : t <= 4000 ? -0.9549476 * x3 - 1.37418593 * x2 + 2.09137015 * x - 0.16748867
            : 3.0817580 * x3 - 5.87338670 * x2 + 3.75112997 * x - 0.37001483;

        return (x, y);
    }

    // Section 4: twilight xy gradient, desaturated toward the white point.
    public static (double X, double Y) GetTwilightXy(double elevation, double saturation)
    {
        var (x, y) = InterpolateAnchors(Math.Clamp(elevation, -18, 0));
        return DesaturateTowardWhite(x, y, saturation);
    }

    // Daytime color (xy) on the daylight locus, desaturated by the daylight intensity. The warm
    // low-sun color (deep orange near the horizon) is the least readable, so its saturation is
    // tapered down near the horizon, easing back to full by ~12 deg of elevation.
    public static (double X, double Y) GetDaylightXy(double elevation, double intensity)
    {
        var (x, y) = TemperatureToXy(GetTemperature(elevation));
        var lowSunTaper = 0.75 + 0.25 * Math.Clamp(elevation / 12.0, 0, 1);
        return DesaturateTowardWhite(x, y, intensity * lowSunTaper);
    }

    // Hue brightness (1..254) as a function of solar elevation (solar.py twilight_brightness).
    public static int GetSunHueBrightness(double elevation)
    {
        if (elevation <= NightThreshold)
            return 0;

        if (elevation < 0)
        {
            var bri = 1 + (HorizonBrightness - 1) * TwilightProgress(elevation);
            return (int)Math.Clamp(Math.Round(bri), 1, 254);
        }

        var t = Math.Min(elevation / 90, 1.0);
        var dayBri = HorizonBrightness + (254 - HorizonBrightness) * Math.Pow(t, 0.45);
        return (int)Math.Clamp(Math.Round(dayBri), 1, 254);
    }

    // Approximate outdoor illuminance (lux) from the Sun for the dashboard readout.
    public static double GetSunLux(double elevation)
    {
        if (elevation <= NightThreshold)
            return 0;

        if (elevation < 0)
            return Math.Pow(10, InterpolateLogLux(elevation));

        // Daytime: a simple clear-sky horizontal-illuminance estimate (~400 lux at the
        // horizon up to ~120k lux overhead).
        return Math.Max(400, 120_000 * Math.Sin(elevation * Math.PI / 180));
    }

    // ----- Dashboard readings -----

    // The intensities (0..1) desaturate each phase's color toward neutral white so it stays
    // readable on a monitor; the hue (e.g. dusk purple) is preserved, just paled.
    public static LightReading GetSunlight(
        GeoLocation location,
        DateTimeOffset instant,
        ColorIntensities intensities
    )
    {
        var elevation = SolarPosition.GetElevation(location, instant);
        var isUp = elevation > NightThreshold;

        var (x, y) =
            elevation >= 0 ? GetDaylightXy(elevation, intensities.Daylight)
            : isUp ? GetTwilightXy(elevation, intensities.Twilight)
            : DesaturateTowardWhite(
                InterpolateAnchors(-18).X,
                InterpolateAnchors(-18).Y,
                intensities.Twilight
            ); // below astronomical twilight: deepest blue, greyed out

        var phase =
            elevation >= 0 ? "daytime"
            : elevation >= -6 ? "civil"
            : elevation >= -12 ? "nautical"
            : "astronomical";

        return new LightReading(
            LightSource.Sun,
            phase,
            x,
            y,
            GetSunHueBrightness(elevation),
            GetSunLux(elevation),
            isUp,
            0
        );
    }

    public static LightReading GetMoonlight(
        GeoLocation location,
        DateTimeOffset instant,
        ColorIntensities intensities
    )
    {
        var altitude = MoonPosition.GetAltitude(location, instant);
        var fraction = MoonPosition.GetIlluminatedFraction(instant);
        var lux = MoonPosition.GetIlluminanceLux(location, instant);

        var hueBrightness = 0;
        if (lux > 0)
        {
            var ratio = Math.Min(1.0, lux / MoonReferenceLux);
            hueBrightness = (int)Math.Round(MoonMaxBri * Math.Sqrt(ratio));
        }

        var (x, y) = DesaturateTowardWhite(MoonXy.X, MoonXy.Y, intensities.Moonlight);

        return new LightReading(
            LightSource.Moon,
            "moonlight",
            x,
            y,
            hueBrightness,
            lux,
            altitude > 0,
            fraction
        );
    }

    // Which source currently drives the screen ("brightest wins", per natural_light_state).
    public static LightSource GetActiveSource(GeoLocation location, DateTimeOffset instant)
    {
        if (SolarPosition.GetElevation(location, instant) > NightThreshold)
            return LightSource.Sun;

        // Color intensity doesn't affect which source wins, so any value works here.
        var moon = GetMoonlight(location, instant, new ColorIntensities(1, 1, 1));
        if (moon.HueBrightness >= NightlightFloorBri && moon.HueBrightness > 0)
            return LightSource.Moon;

        return NightlightFloorBri >= 1 ? LightSource.Nightlight : LightSource.Off;
    }

    // ----- Screen output -----

    // Assemble the screen tint. Color follows the active natural source; brightness eases through
    // day -> twilight -> night so each phase has its own readable level (a monitor can't go dark
    // like a bulb). Each phase's intensity (0..1) independently desaturates its color toward
    // neutral so daytime, dusk, and night can be tuned for readability separately.
    public static ColorConfiguration GetScreenConfiguration(
        double sunElevation,
        double dayBrightness,
        double twilightBrightness,
        double nightBrightness,
        ColorIntensities intensities
    )
    {
        double dimFactor;
        double x;
        double y;

        if (sunElevation >= 0)
        {
            dimFactor = 1;
            (x, y) = GetDaylightXy(sunElevation, intensities.Daylight);
        }
        else if (sunElevation > NightThreshold)
        {
            dimFactor = TwilightProgress(sunElevation);
            (x, y) = GetTwilightXy(sunElevation, intensities.Twilight);
        }
        else
        {
            dimFactor = 0;

            // Cross-fade from the twilight end-color into the moonlight color over a few
            // degrees below the threshold, so dusk eases into night instead of snapping from
            // blue straight to amber. At -18 the color exactly matches the twilight end
            // (continuous), then fades to the moonlight tint as the sun sinks further.
            var (tx, ty) = GetTwilightXy(NightThreshold, intensities.Twilight);
            var (mx, my) = DesaturateTowardWhite(MoonXy.X, MoonXy.Y, intensities.Moonlight);
            var blend = Math.Clamp((NightThreshold - sunElevation) / MoonlightBlendDegrees, 0, 1);

            x = tx + (mx - tx) * blend;
            y = ty + (my - ty) * blend;
        }

        // Brightness curve through three anchors: day at the horizon (dimFactor 1), twilight at
        // mid-dusk (dimFactor 0.5), and night at the threshold (dimFactor 0).
        var brightness =
            dimFactor >= 0.5
                ? twilightBrightness + (dayBrightness - twilightBrightness) * ((dimFactor - 0.5) / 0.5)
                : nightBrightness + (twilightBrightness - nightBrightness) * (dimFactor / 0.5);

        return new ColorConfiguration(GetTemperature(sunElevation), brightness)
        {
            ChromaticityX = x,
            ChromaticityY = y,
        };
    }

    // ----- Internals -----

    // Twilight dimming progress: 1 at the horizon, 0 at the night threshold (log-lux based).
    private static double TwilightProgress(double elevation)
    {
        var logLux = InterpolateLogLux(elevation);
        return Math.Clamp((logLux - Math.Log10(0.5)) / (Math.Log10(400) - Math.Log10(0.5)), 0, 1);
    }

    private static (double X, double Y) DesaturateTowardWhite(
        double x,
        double y,
        double saturation
    ) =>
        (
            WhitePointX + (x - WhitePointX) * saturation,
            WhitePointY + (y - WhitePointY) * saturation
        );

    private static double InterpolateLogLux(double elevation)
    {
        for (var i = 0; i < TwilightLux.Length - 1; i++)
        {
            var upper = TwilightLux[i];
            var lower = TwilightLux[i + 1];

            if (elevation <= upper.Elevation && elevation >= lower.Elevation)
            {
                var span = upper.Elevation - lower.Elevation;
                var weight = span == 0 ? 0 : (elevation - lower.Elevation) / span;
                var logLower = Math.Log10(lower.Lux);
                var logUpper = Math.Log10(upper.Lux);
                return logLower + (logUpper - logLower) * weight;
            }
        }

        return Math.Log10(elevation >= TwilightLux[0].Elevation ? TwilightLux[0].Lux : 0.002);
    }

    private static (double X, double Y) InterpolateAnchors(double elevation)
    {
        for (var i = 0; i < TwilightAnchors.Length - 1; i++)
        {
            var upper = TwilightAnchors[i];
            var lower = TwilightAnchors[i + 1];

            if (elevation <= upper.Elevation && elevation >= lower.Elevation)
            {
                var span = upper.Elevation - lower.Elevation;
                var weight = span == 0 ? 0 : (elevation - lower.Elevation) / span;
                return (
                    lower.X + (upper.X - lower.X) * weight,
                    lower.Y + (upper.Y - lower.Y) * weight
                );
            }
        }

        var nearest =
            elevation >= TwilightAnchors[0].Elevation ? TwilightAnchors[0] : TwilightAnchors[^1];
        return (nearest.X, nearest.Y);
    }
}
