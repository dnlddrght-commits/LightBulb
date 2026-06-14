using System;
using FluentAssertions;
using Xunit;

namespace LightBulb.Core.Tests;

public class SunRhythmSpecs
{
    // Default intensities for tests where the exact color doesn't matter.
    private static readonly ColorIntensities Half = new(1, 0.5, 0.5);

    [Theory]
    [InlineData(-18, 1800)] // night threshold -> warm ember
    [InlineData(0, 2100)] // horizon -> warm amber
    [InlineData(90, 6500)] // overhead -> cool daylight
    public void Temperature_hits_the_reference_endpoints(double elevation, double expectedKelvin)
    {
        SunRhythm.GetTemperature(elevation).Should().BeApproximately(expectedKelvin, 1);
    }

    [Theory]
    [InlineData(6, 3100)]
    [InlineData(20, 4100)]
    [InlineData(45, 5200)]
    public void Temperature_follows_the_daytime_curve(double elevation, double expectedKelvin)
    {
        // The spec lists these only as approximate ("~") reference points.
        SunRhythm.GetTemperature(elevation).Should().BeApproximately(expectedKelvin, 200);
    }

    [Theory]
    [InlineData(2000, 0.526, 0.413)]
    [InlineData(2700, 0.460, 0.411)]
    [InlineData(4000, 0.380, 0.377)]
    [InlineData(5000, 0.345, 0.352)]
    [InlineData(6500, 0.313, 0.329)]
    public void Temperature_maps_to_the_expected_chromaticity(
        double kelvin,
        double expectedX,
        double expectedY
    )
    {
        var (x, y) = SunRhythm.TemperatureToXy(kelvin);

        // The polynomial tracks the Planckian locus; the spec's listed points are rounded
        // (e.g. its 6500K y is the D65 daylight value, ~0.005 off the pure locus).
        x.Should().BeApproximately(expectedX, 0.008);
        y.Should().BeApproximately(expectedY, 0.008);
    }

    [Theory]
    [InlineData(0, 130)] // horizon
    [InlineData(-3, 103)]
    [InlineData(-6, 76)]
    [InlineData(-9, 45)]
    [InlineData(-12, 22)]
    [InlineData(-15, 1)]
    public void Sun_hue_brightness_matches_the_reference_curve(double elevation, int expected)
    {
        // Matches the Hue 1..254 brightness values listed in the spec.
        SunRhythm.GetSunHueBrightness(elevation).Should().BeCloseTo(expected, 1);
    }

    [Fact]
    public void Sun_hue_brightness_is_zero_below_the_night_threshold()
    {
        SunRhythm.GetSunHueBrightness(-18).Should().Be(0);
        SunRhythm.GetSunHueBrightness(-30).Should().Be(0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    [InlineData(90)]
    public void Screen_brightness_is_full_day_brightness_while_the_sun_is_up(double elevation)
    {
        // dayBrightness=1, nightBrightness=0.6: full whenever the sun is up.
        SunRhythm
            .GetScreenConfiguration(elevation, 1.0, 0.8, 0.6, Half)
            .Brightness.Should()
            .BeApproximately(1.0, 1e-9);
    }

    [Fact]
    public void Screen_brightness_bottoms_out_at_the_night_floor()
    {
        SunRhythm
            .GetScreenConfiguration(-18, 1.0, 0.8, 0.6, Half)
            .Brightness.Should()
            .BeApproximately(0.6, 1e-9);
        SunRhythm
            .GetScreenConfiguration(-30, 1.0, 0.8, 0.6, Half)
            .Brightness.Should()
            .BeApproximately(0.6, 1e-9);
    }

    [Fact]
    public void Screen_brightness_decreases_monotonically_through_twilight()
    {
        double Bri(double elev) => SunRhythm.GetScreenConfiguration(elev, 1.0, 0.8, 0.6, Half).Brightness;

        Bri(0).Should().BeGreaterThan(Bri(-3));
        Bri(-3).Should().BeGreaterThan(Bri(-9));
        Bri(-9).Should().BeGreaterThan(Bri(-15));
        Bri(-15).Should().BeGreaterThanOrEqualTo(0.6);
    }

    [Theory]
    [InlineData(0, 0.560, 0.410)] // amber / orange (horizon)
    [InlineData(-9, 0.360, 0.220)] // violet / magenta
    [InlineData(-18, 0.200, 0.150)] // faint near-night blue
    public void Twilight_gradient_matches_the_anchor_colors(
        double elevation,
        double expectedX,
        double expectedY
    )
    {
        var (x, y) = SunRhythm.GetTwilightXy(elevation, 1);

        x.Should().BeApproximately(expectedX, 0.001);
        y.Should().BeApproximately(expectedY, 0.001);
    }

    [Fact]
    public void Twilight_gradient_collapses_to_the_white_point_when_desaturated()
    {
        var (x, y) = SunRhythm.GetTwilightXy(-9, 0);

        x.Should().BeApproximately(0.3127, 0.0001);
        y.Should().BeApproximately(0.3290, 0.0001);
    }

    [Fact]
    public void Screen_configuration_carries_chromaticity_at_all_times()
    {
        SunRhythm.GetScreenConfiguration(45, 1.0, 0.8, 0.6, Half).HasChromaticity.Should().BeTrue();
        SunRhythm.GetScreenConfiguration(-6, 1.0, 0.8, 0.6, Half).HasChromaticity.Should().BeTrue();
        SunRhythm.GetScreenConfiguration(-30, 1.0, 0.8, 0.6, Half).HasChromaticity.Should().BeTrue();
    }

    [Fact]
    public void Night_tint_is_warm_and_desaturates_toward_neutral()
    {
        // Full moonlight intensity -> the moonlight amber; zero -> neutral white point.
        var warm = SunRhythm.GetScreenConfiguration(-30, 1.0, 0.8, 0.6, new ColorIntensities(1, 1, 1.0));
        warm.ChromaticityX.Should().BeApproximately(0.502, 1e-6);
        warm.ChromaticityY.Should().BeApproximately(0.412, 1e-6);

        var neutral = SunRhythm.GetScreenConfiguration(-30, 1.0, 0.8, 0.6, new ColorIntensities(1, 1, 0.0));
        neutral.ChromaticityX.Should().BeApproximately(0.3127, 1e-6);
        neutral.ChromaticityY.Should().BeApproximately(0.3290, 1e-6);
    }

    [Fact]
    public void Night_color_eases_from_twilight_into_moonlight()
    {
        var intensities = new ColorIntensities(1, 1, 1);

        // Continuous at the threshold: night begins exactly where twilight ended (no jump).
        var atThreshold = SunRhythm.GetScreenConfiguration(-18, 1.0, 0.8, 0.6, intensities);
        var twilightEnd = SunRhythm.GetTwilightXy(-18, 1);
        atThreshold.ChromaticityX.Should().BeApproximately(twilightEnd.X, 1e-6);
        atThreshold.ChromaticityY.Should().BeApproximately(twilightEnd.Y, 1e-6);

        // Mid blend-band sits between the twilight end and the moonlight amber.
        var mid = SunRhythm.GetScreenConfiguration(-20.5, 1.0, 0.8, 0.6, intensities);
        mid.ChromaticityX!.Value.Should().BeInRange(twilightEnd.X, 0.502);

        // Well past the band it has fully reached the moonlight amber.
        var deepNight = SunRhythm.GetScreenConfiguration(-40, 1.0, 0.8, 0.6, intensities);
        deepNight.ChromaticityX.Should().BeApproximately(0.502, 1e-6);
        deepNight.ChromaticityY.Should().BeApproximately(0.412, 1e-6);
    }

    [Fact]
    public void Moon_illuminated_fraction_is_near_full_at_a_known_full_moon()
    {
        // 2024-12-15 09:02 UTC was a full moon.
        var instant = new DateTimeOffset(2024, 12, 15, 09, 02, 00, TimeSpan.Zero);
        MoonPosition.GetIlluminatedFraction(instant).Should().BeGreaterThan(0.98);
    }

    [Fact]
    public void Moon_illuminance_is_zero_when_the_moon_is_below_the_horizon()
    {
        var location = new GeoLocation(40, -74);
        var instant = new DateTimeOffset(2024, 12, 15, 09, 02, 00, TimeSpan.Zero);

        if (MoonPosition.GetAltitude(location, instant) <= 0)
            MoonPosition.GetIlluminanceLux(location, instant).Should().Be(0);
        else
            MoonPosition.GetIlluminanceLux(location, instant).Should().BeGreaterThan(0);
    }
}
