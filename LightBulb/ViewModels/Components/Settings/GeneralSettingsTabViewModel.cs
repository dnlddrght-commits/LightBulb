using LightBulb.Localization;
using LightBulb.Services;
using PowerKit.Extensions;

namespace LightBulb.ViewModels.Components.Settings;

public class GeneralSettingsTabViewModel(
    SettingsService settingsService,
    LocalizationManager localizationManager
) : SettingsTabViewModelBase(settingsService, localizationManager, 0)
{
    public override string DisplayName => LocalizationManager.GeneralTabName;

    public double DayBrightness
    {
        get => SettingsService.DayBrightness;
        set
        {
            SettingsService.DayBrightness = value.Clamp(
                SettingsService.MinimumBrightness,
                SettingsService.MaximumBrightness
            );

            if (DayBrightness < NightBrightness)
                NightBrightness = DayBrightness;
        }
    }

    public double TwilightBrightness
    {
        get => SettingsService.TwilightBrightness;
        set =>
            SettingsService.TwilightBrightness = value.Clamp(
                SettingsService.MinimumBrightness,
                SettingsService.MaximumBrightness
            );
    }

    public double NightBrightness
    {
        get => SettingsService.NightBrightness;
        set
        {
            SettingsService.NightBrightness = value.Clamp(
                SettingsService.MinimumBrightness,
                SettingsService.MaximumBrightness
            );

            if (NightBrightness > DayBrightness)
                DayBrightness = NightBrightness;
        }
    }

    public double DaylightIntensity
    {
        get => SettingsService.DaylightIntensity;
        set => SettingsService.DaylightIntensity = value.Clamp(0, 1);
    }

    public double TwilightIntensity
    {
        get => SettingsService.TwilightIntensity;
        set => SettingsService.TwilightIntensity = value.Clamp(0, 1);
    }

    public double MoonlightIntensity
    {
        get => SettingsService.MoonlightIntensity;
        set => SettingsService.MoonlightIntensity = value.Clamp(0, 1);
    }
}
