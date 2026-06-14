using System;
using System.Text.Json.Serialization;

namespace LightBulb.Core;

public readonly partial record struct ColorConfiguration(double Temperature, double Brightness)
{
    // Optional CIE 1931 chromaticity. When set, the gamma is driven by this exact color
    // (e.g. the sun-rhythm twilight purples) instead of being derived from Temperature.
    // Not persisted: only transient sun-rhythm configurations carry it.
    [JsonIgnore]
    public double? ChromaticityX { get; init; }

    [JsonIgnore]
    public double? ChromaticityY { get; init; }

    [JsonIgnore]
    public bool HasChromaticity => ChromaticityX is not null && ChromaticityY is not null;

    public ColorConfiguration WithOffset(double temperatureOffset, double brightnessOffset) =>
        this with
        {
            Temperature = Temperature + temperatureOffset,
            Brightness = Brightness + brightnessOffset,
        };

    public ColorConfiguration Clamp(
        double minimumTemperature,
        double maximumTemperature,
        double minimumBrightness,
        double maximumBrightness
    ) =>
        this with
        {
            Temperature = Math.Clamp(Temperature, minimumTemperature, maximumTemperature),
            Brightness = Math.Clamp(Brightness, minimumBrightness, maximumBrightness),
        };
}

public partial record struct ColorConfiguration
{
    public static ColorConfiguration Default { get; } = new(6600, 1);
}
