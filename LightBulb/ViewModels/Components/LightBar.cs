using Avalonia;
using Avalonia.Media;

namespace LightBulb.ViewModels.Components;

// A single natural-light source rendered as a bar on the dashboard: its label, the actual
// color as a background, the red/green/blue channels that mix to make that color (as bar
// widths, in pixels), the brightness level and lux equivalent, whether the source is above
// the horizon, and whether it is the source presently driving the screen.
public sealed record LightBar(
    string Label,
    IBrush Background,
    double RedWidth,
    double GreenWidth,
    double BlueWidth,
    string Brightness,
    string Lux,
    bool IsUp,
    bool IsActive
)
{
    // A source below the horizon is dimmed; the active source gets a highlight border.
    public double DisplayOpacity => IsUp ? 1.0 : 0.45;

    public Thickness BorderThickness => IsActive ? new Thickness(3) : new Thickness(0);

    public IBrush BorderBrush => IsActive ? Brushes.White : Brushes.Transparent;
}
