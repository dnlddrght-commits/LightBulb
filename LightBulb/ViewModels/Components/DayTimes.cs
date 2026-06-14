namespace LightBulb.ViewModels.Components;

// Formatted sun event times for the dashboard: dawn and dusk are the astronomical-twilight
// bounds (sun 18 deg below the horizon), sunrise and sunset the horizon crossings.
public sealed record DayTimes(string Dawn, string Sunrise, string Sunset, string Dusk);
