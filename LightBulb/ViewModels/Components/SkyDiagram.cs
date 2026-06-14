using Avalonia.Media;

namespace LightBulb.ViewModels.Components;

// State for the dashboard's sky diagram: where to place the sun and moon markers on the
// sky-dome canvas (top-left pixel coordinates), each marker's color and opacity (dimmed when
// below the horizon), and the elevation labels. Geometry is computed in DashboardViewModel
// against the fixed canvas size used by DashboardView.axaml.
public sealed record SkyDiagram(
    double SunLeft,
    double SunTop,
    IBrush SunBrush,
    double SunOpacity,
    string SunElevationText,
    double MoonLeft,
    double MoonTop,
    IBrush MoonBrush,
    double MoonOpacity,
    string MoonElevationText
);
