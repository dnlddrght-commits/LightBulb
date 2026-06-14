using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LightBulb.Core;
using LightBulb.Core.Utils.Extensions;
using LightBulb.Framework;
using LightBulb.Localization;
using LightBulb.Models;
using LightBulb.PlatformInterop;
using LightBulb.Services;
using LightBulb.Utils.Extensions;
using PowerKit;
using PowerKit.Extensions;

namespace LightBulb.ViewModels.Components;

public partial class DashboardViewModel : ViewModelBase
{
    private readonly SettingsService _settingsService;
    private readonly GammaService _gammaService;
    private readonly HotKeyService _hotKeyService;
    private readonly ExternalApplicationService _externalApplicationService;

    private readonly IDisposable _eventSubscription;

    private readonly Timer _updateInstantTimer;
    private readonly Timer _updateConfigurationTimer;
    private readonly Timer _updateIsPausedTimer;

    private IDisposable? _enableAfterDelayRegistration;
    private ColorConfiguration? _configurationSmoothingSource;
    private ColorConfiguration? _configurationSmoothingTarget;

    public DashboardViewModel(
        SettingsService settingsService,
        LocalizationManager localizationManager,
        GammaService gammaService,
        HotKeyService hotKeyService,
        ExternalApplicationService externalApplicationService
    )
    {
        _settingsService = settingsService;
        LocalizationManager = localizationManager;
        _gammaService = gammaService;
        _hotKeyService = hotKeyService;
        _externalApplicationService = externalApplicationService;

        _eventSubscription = Disposable.Merge(
            this.WatchProperty(
                o => o.IsEnabled,
                v =>
                {
                    if (v)
                    {
                        // Cancel any activate 'disable temporarily' timers
                        _enableAfterDelayRegistration?.Dispose();

                        // Invalidate device contexts
                        _gammaService.InvalidateDeviceContexts();
                    }
                }
            ),
            // Refresh tray/labels when the language changes
            localizationManager.WatchProperty(
                o => o.Language,
                _ =>
                {
                    OnPropertyChanged(nameof(StatusText));
                    OnPropertyChanged(nameof(Sunlight));
                    OnPropertyChanged(nameof(Moonlight));
                }
            ),
            // Re-register hotkeys when they get updated
            settingsService.WatchProperties(
                [
                    o => o.ToggleHotKey,
                    o => o.ToggleWindowHotKey,
                    o => o.IncreaseBrightnessOffsetHotKey,
                    o => o.DecreaseBrightnessOffsetHotKey,
                    o => o.ResetConfigurationOffsetHotKey,
                ],
                RegisterHotKeys
            )
        );

        _updateConfigurationTimer = new Timer(
            TimeSpan.FromMilliseconds(50),
            () => Dispatcher.UIThread.Post(UpdateConfiguration)
        );
        _updateInstantTimer = new Timer(
            TimeSpan.FromMilliseconds(50),
            () => Dispatcher.UIThread.Post(UpdateInstant)
        );
        _updateIsPausedTimer = new Timer(
            TimeSpan.FromSeconds(1),
            () => Dispatcher.UIThread.Post(UpdateIsPaused)
        );
    }

    public LocalizationManager LocalizationManager { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive))]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool IsEnabled { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive))]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool IsPaused { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsActive))]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial bool IsCyclePreviewEnabled { get; set; }

    public bool IsActive => IsEnabled && !IsPaused || IsCyclePreviewEnabled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TargetConfiguration))]
    [NotifyPropertyChangedFor(nameof(CycleState))]
    [NotifyPropertyChangedFor(nameof(Sunlight))]
    [NotifyPropertyChangedFor(nameof(Moonlight))]
    [NotifyPropertyChangedFor(nameof(Sky))]
    [NotifyPropertyChangedFor(nameof(Times))]
    public partial DateTimeOffset Instant { get; set; } = DateTimeOffset.Now;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOffsetEnabled))]
    [NotifyPropertyChangedFor(nameof(TargetConfiguration))]
    [NotifyPropertyChangedFor(nameof(CycleState))]
    public partial double BrightnessOffset { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    public partial ColorConfiguration CurrentConfiguration { get; set; } =
        ColorConfiguration.Default;

    // Sunrise/sunset times, kept only for the "disable until sunrise" convenience command.
    public SolarTimes SolarTimes =>
        _settingsService.Location is { } location
            ? SolarTimes.Calculate(location, Instant)
            : new SolarTimes(new TimeOnly(07, 00), new TimeOnly(19, 00));

    public bool HasLocation => _settingsService.Location is not null;

    // Sunrise/sunset and the twilight (dawn/dusk) bounds, formatted for display.
    public DayTimes Times
    {
        get
        {
            if (_settingsService.Location is not { } location)
                return new DayTimes("—", "—", "—", "—");

            var solar = SolarTimes.Calculate(location, Instant);
            var twilight = SolarTimes.CalculateTwilight(location, Instant);

            static string Format(TimeOnly time) => time.ToString("t", CultureInfo.CurrentCulture);

            return new DayTimes(
                Format(twilight.Sunrise),
                Format(solar.Sunrise),
                Format(solar.Sunset),
                Format(twilight.Sunset)
            );
        }
    }

    public double CurrentElevation =>
        _settingsService.Location is { } location
            ? SolarPosition.GetElevation(location, Instant)
            : 0;

    public bool IsOffsetEnabled => Math.Abs(BrightnessOffset) >= 0.01;

    // Live readout of the two natural light sources, shown as bars on the dashboard.
    public LightBar Sunlight => BuildBar(LocalizationManager.SunlightLabel, GetSunlightReading());

    public LightBar Moonlight =>
        BuildBar(LocalizationManager.MoonlightLabel, GetMoonlightReading());

    // ----- Sky diagram (sun + moon position at the current location) -----
    // Top-down compass plot: zenith at the center, horizon at the rim, azimuth around.
    // Canvas geometry below must match DashboardView.axaml's sky canvas.

    private const double SkyCenterX = 75;
    private const double SkyCenterY = 75;
    private const double SkyHorizonRadius = 58;
    private const double SkyMarkerRadius = 8;

    private static readonly IBrush SunBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xC9, 0x3C));
    private static readonly IBrush MoonBrush = new SolidColorBrush(Color.FromRgb(0xE6, 0xEA, 0xF5));

    public SkyDiagram Sky
    {
        get
        {
            if (_settingsService.Location is not { } location)
            {
                // No location set: park both markers at the horizon, dimmed, with no value.
                var (hx, hy) = MarkerPosition(0, 0);
                return new SkyDiagram(hx, hy, SunBrush, 0.35, "—", hx, hy, MoonBrush, 0.35, "—");
            }

            var (sunElevation, sunAzimuth) = SolarPosition.GetHorizontal(location, Instant);
            var (sunLeft, sunTop) = MarkerPosition(sunElevation, sunAzimuth);

            var (moonAltitude, moonAzimuth) = MoonPosition.GetHorizontal(location, Instant);
            var (moonLeft, moonTop) = MarkerPosition(moonAltitude, moonAzimuth);

            return new SkyDiagram(
                sunLeft,
                sunTop,
                SunBrush,
                sunElevation >= 0 ? 1.0 : 0.5,
                $"{sunElevation:F1}°",
                moonLeft,
                moonTop,
                MoonBrush,
                moonAltitude > 0 ? 1.0 : 0.5,
                $"{moonAltitude:F1}°"
            );
        }
    }

    // Top-left pixel position of a marker on the compass plot, from its elevation and azimuth.
    // North is up, east right, south down, west left; the center is the zenith and the rim is
    // the horizon (radius grows as elevation drops). Below-horizon bodies sit just outside the
    // rim (radius clamped so they stay on the canvas).
    private static (double Left, double Top) MarkerPosition(
        double elevationDegrees,
        double azimuthSouthDegrees
    )
    {
        // Azimuth measured clockwise from north (north = 0, east = 90, ...).
        var azimuthFromNorth = (azimuthSouthDegrees + 180) * Math.PI / 180;
        var radius = SkyHorizonRadius * Math.Clamp((90 - elevationDegrees) / 90, 0, 1.13);
        return (
            SkyCenterX + radius * Math.Sin(azimuthFromNorth) - SkyMarkerRadius,
            SkyCenterY - radius * Math.Cos(azimuthFromNorth) - SkyMarkerRadius
        );
    }

    private ColorIntensities ColorIntensities =>
        new(
            _settingsService.DaylightIntensity,
            _settingsService.TwilightIntensity,
            _settingsService.MoonlightIntensity
        );

    public ColorConfiguration TargetConfiguration =>
        IsActive && _settingsService.Location is not null
            ? SunRhythm
                .GetScreenConfiguration(
                    CurrentElevation,
                    _settingsService.DayBrightness,
                    _settingsService.TwilightBrightness,
                    _settingsService.NightBrightness,
                    ColorIntensities
                )
                .WithOffset(0, BrightnessOffset)
                .Clamp(
                    _settingsService.MinimumTemperature,
                    _settingsService.MaximumTemperature,
                    _settingsService.MinimumBrightness,
                    _settingsService.MaximumBrightness
                )
            : ColorConfiguration.Default;

    public CycleState CycleState =>
        this switch
        {
            _ when CurrentConfiguration != TargetConfiguration => CycleState.Transition,
            _ when !IsEnabled => CycleState.Disabled,
            _ when IsPaused => CycleState.Paused,
            _ when CurrentElevation >= 0 => CycleState.Day,
            _ when CurrentElevation > SunRhythm.NightThreshold => CycleState.Transition,
            _ => CycleState.Night,
        };

    private LightReading? GetSunlightReading() =>
        _settingsService.Location is { } location
            ? SunRhythm.GetSunlight(location, Instant, ColorIntensities)
            : null;

    private LightReading? GetMoonlightReading() =>
        _settingsService.Location is { } location
            ? SunRhythm.GetMoonlight(location, Instant, ColorIntensities)
            : null;

    // Longest the red/green/blue mix bars get (pixels) when a channel is fully on.
    private const double ChannelBarMaxWidth = 110;

    private LightBar BuildBar(string label, LightReading? reading)
    {
        if (reading is null)
            return new LightBar(label, Brushes.Transparent, 0, 0, 0, "—", "—", false, false);

        var (r, g, b) = CieColor.XyToRgb(reading.X, reading.Y);
        var background = new SolidColorBrush(
            Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255))
        );

        var brightness = (reading.HueBrightness / 254.0).ToString("P0", CultureInfo.CurrentCulture);

        var active =
            _settingsService.Location is { } location
            && SunRhythm.GetActiveSource(location, Instant) switch
            {
                LightSource.Sun => reading.Source == LightSource.Sun,
                LightSource.Moon or LightSource.Nightlight => reading.Source == LightSource.Moon,
                _ => false,
            };

        return new LightBar(
            label,
            background,
            r * ChannelBarMaxWidth,
            g * ChannelBarMaxWidth,
            b * ChannelBarMaxWidth,
            brightness,
            FormatLux(reading.Lux),
            reading.IsUp,
            active
        );
    }

    private static string FormatLux(double lux) =>
        lux >= 1000 ? $"{lux:N0} lux"
        : lux >= 1 ? $"{lux:N1} lux"
        : $"{lux:N3} lux";

    public string StatusText =>
        Program.Name
        + Environment.NewLine
        + (
            IsActive
                ? CurrentConfiguration.Temperature.ToString("F0")
                    + " / "
                    + CurrentConfiguration.Brightness.ToString("P0")
                : LocalizationManager.TrayTooltipDisabled
        );

    private void RegisterHotKeys()
    {
        _hotKeyService.UnregisterAllHotKeys();

        if (_settingsService.ToggleHotKey != HotKey.None)
        {
            _hotKeyService.RegisterHotKey(
                _settingsService.ToggleHotKey,
                () => IsEnabled = !IsEnabled
            );
        }

        if (_settingsService.ToggleWindowHotKey != HotKey.None)
        {
            _hotKeyService.RegisterHotKey(
                _settingsService.ToggleWindowHotKey,
                () => App.Current?.ToggleMainWindow()
            );
        }

        if (_settingsService.IncreaseBrightnessOffsetHotKey != HotKey.None)
        {
            _hotKeyService.RegisterHotKey(
                _settingsService.IncreaseBrightnessOffsetHotKey,
                () =>
                {
                    BrightnessOffset += Math.Min(
                        0.05,
                        _settingsService.MaximumBrightness - TargetConfiguration.Brightness
                    );
                }
            );
        }

        if (_settingsService.DecreaseBrightnessOffsetHotKey != HotKey.None)
        {
            _hotKeyService.RegisterHotKey(
                _settingsService.DecreaseBrightnessOffsetHotKey,
                () =>
                {
                    BrightnessOffset += Math.Max(
                        -0.05,
                        _settingsService.MinimumBrightness - TargetConfiguration.Brightness
                    );
                }
            );
        }

        if (_settingsService.ResetConfigurationOffsetHotKey != HotKey.None)
        {
            _hotKeyService.RegisterHotKey(
                _settingsService.ResetConfigurationOffsetHotKey,
                ResetConfigurationOffset
            );
        }
    }

    private void UpdateInstant()
    {
        // If in cycle preview mode, advance quickly until the full cycle has been reached
        if (IsCyclePreviewEnabled)
        {
            // Cycle is supposed to end 1 full day past the current real time
            var targetInstant = DateTimeOffset.Now + TimeSpan.FromDays(1);

            Instant = Instant.StepTo(targetInstant, TimeSpan.FromMinutes(5));
            if (Instant >= targetInstant)
                IsCyclePreviewEnabled = false;
        }
        // Otherwise, synchronize the instant with the system clock
        else
        {
            Instant = DateTimeOffset.Now;
        }
    }

    private void UpdateConfiguration()
    {
        var isSmooth =
            !IsCyclePreviewEnabled
            && CurrentConfiguration != TargetConfiguration
            && _settingsService.IsConfigurationSmoothingEnabled
            && _settingsService.ConfigurationSmoothingMaxDuration.TotalSeconds >= 0.1;

        if (isSmooth)
        {
            // Check if the target configuration has changed since the last transition started
            if (
                _configurationSmoothingTarget != TargetConfiguration
                || _configurationSmoothingSource is null
            )
            {
                _configurationSmoothingSource = CurrentConfiguration;
                _configurationSmoothingTarget = TargetConfiguration;
            }

            var brightnessDelta = Math.Abs(
                _configurationSmoothingTarget.Value.Brightness
                    - _configurationSmoothingSource.Value.Brightness
            );

            var brightnessStep = Math.Max(
                brightnessDelta
                    / _settingsService.ConfigurationSmoothingMaxDuration.TotalSeconds
                    * _updateConfigurationTimer.Interval.TotalSeconds,
                0.08
            );

            var temperatureDelta = Math.Abs(
                _configurationSmoothingTarget.Value.Temperature
                    - _configurationSmoothingSource.Value.Temperature
            );

            var temperatureStep = Math.Max(
                temperatureDelta
                    / _settingsService.ConfigurationSmoothingMaxDuration.TotalSeconds
                    * _updateConfigurationTimer.Interval.TotalSeconds,
                30
            );

            CurrentConfiguration = CurrentConfiguration.StepTo(
                TargetConfiguration,
                temperatureStep,
                brightnessStep
            );
        }
        else
        {
            CurrentConfiguration = TargetConfiguration;
            _configurationSmoothingSource = null;
            _configurationSmoothingTarget = null;
        }

        _gammaService.SetGamma(CurrentConfiguration);
    }

    private void UpdateIsPaused()
    {
        bool IsPausedByFullScreen() =>
            _settingsService.IsPauseWhenFullScreenEnabled
            && _externalApplicationService.IsForegroundApplicationFullScreen();

        bool IsPausedByWhitelistedApplication() =>
            _settingsService.IsApplicationWhitelistEnabled
            && _settingsService.WhitelistedApplications is not null
            && _settingsService.WhitelistedApplications.Contains(
                _externalApplicationService.TryGetForegroundApplication()
            );

        IsPaused = IsPausedByFullScreen() || IsPausedByWhitelistedApplication();
    }

    public override Task InitializeAsync()
    {
        _updateInstantTimer.Start();
        _updateConfigurationTimer.Start();
        _updateIsPausedTimer.Start();

        // Hack: feign property changes to refresh the tray icon
        OnAllPropertiesChanged();

        return Task.CompletedTask;
    }

    [RelayCommand]
    private void DisableTemporarily(TimeSpan duration)
    {
        IsEnabled = false;
        _enableAfterDelayRegistration?.Dispose();
        _enableAfterDelayRegistration = Timer.QueueDelayedAction(
            duration,
            () => Dispatcher.UIThread.Post(() => IsEnabled = true)
        );
    }

    [RelayCommand]
    private void DisableUntilSunrise()
    {
        var now = DateTimeOffset.Now;
        var timeUntilSunrise = SolarTimes.Sunrise.NextAfter(now) - now;
        DisableTemporarily(timeUntilSunrise);
    }

    [RelayCommand]
    private void Toggle() => IsEnabled = !IsEnabled;

    [RelayCommand]
    private void ResetConfigurationOffset() => BrightnessOffset = 0;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _eventSubscription.Dispose();

            _updateInstantTimer.Dispose();
            _updateConfigurationTimer.Dispose();
            _updateIsPausedTimer.Dispose();

            _enableAfterDelayRegistration?.Dispose();
        }

        base.Dispose(disposing);
    }
}
