# Fork notes — sun/moon rhythm

This fork replaces LightBulb's stock day/night color-temperature model with a port of a personal
Philips Hue "sun rhythm" program: screen color and brightness are driven by the real solar (and
lunar) position. Authoritative source for the math: `Sunlight/sun_rhythm/solar.py` (kept outside
this repo).

## How it works (behavior)
- **Color (CIE xy, rendered via per-channel gamma multipliers):**
  - Sun ≥ 0°: daylight locus from `2100 K` (horizon) → `6500 K` (overhead), with a low-sun taper
    that eases the warm dawn/dusk orange for readability.
  - −18° < sun < 0°: hand-tuned twilight gradient (amber → purple → deep blue).
  - sun ≤ −18°: warm "moonlight" amber, cross-fading in over the few degrees below −18°.
- **Brightness:** full while the sun is up, easing down to a readable night floor (a monitor
  can't go dark like a bulb).
- **Three intensity knobs** (Daylight / Twilight / Moonlight) desaturate each phase toward neutral
  white for readability; the hue is preserved.
- **Location is required** (everything is driven by the computed sun/moon position).
- **Dashboard:** a top-down sky compass (azimuth + elevation) with sun & moon markers, RGB-mix
  bars for the Sunlight/Moonlight colors, and sunrise/sunset + dawn/dusk (−18°) times.

## Files

### New (additive — never conflict on merge)
- `LightBulb.Core/SunRhythm.cs` — the unified sun/moon color + brightness model.
- `LightBulb.Core/SolarPosition.cs` — solar elevation + azimuth.
- `LightBulb.Core/MoonPosition.cs` — lunar altitude, azimuth, phase, illuminance (Meeus).
- `LightBulb.Core/CieColor.cs` — CIE xy → RGB (shared by gamma + dashboard).
- `LightBulb/ViewModels/Components/SkyDiagram.cs`, `LightBar.cs`, `DayTimes.cs` — dashboard records.
- `LightBulb.Core.Tests/SunRhythmSpecs.cs` — tests for the curves + lunar checks.

### Removed
- `LightBulb.Core/Cycle.cs`, `LightBulb.Core.Tests/CycleSpecs.cs` — the stock day/night
  interpolation model (no longer used).

### Modified (re-verify these after each upstream merge — conflicts land here)
- `LightBulb.Core/ColorConfiguration.cs` — optional `ChromaticityX/Y` (xy color).
- `LightBulb.Core/SolarTimes.cs` — added `CalculateTwilight` (−18° dawn/dusk).
- `LightBulb.Core/CycleState.cs` — removed `GameMode`.
- `LightBulb/Services/GammaService.cs` — render xy via `CieColor.XyToRgb`.
- `LightBulb/Services/SettingsService.cs` — added Day/Night brightness + 3 intensities;
  removed stock day/night, transitions, manual sunrise/sunset, game-mode + temperature-offset
  hotkeys.
- `LightBulb/Utils/Extensions/ColorConfigurationExtensions.cs` — preserve chromaticity in `StepTo`.
- `LightBulb/ViewModels/Components/DashboardViewModel.cs` — the big one: screen config from
  `SunRhythm`, the `Sky`/`Times`/bar readouts, removed game mode + temperature offset.
- `LightBulb/ViewModels/Components/Settings/*SettingsTabViewModel.cs` (General, Advanced, HotKey,
  Location).
- `LightBulb/Views/Components/DashboardView.axaml` — sky compass + bars + times.
- `LightBulb/Views/Components/Settings/*SettingsTabView.axaml`, `LightBulb/Views/MainView.axaml`
  (window height 350 → 560).
- `LightBulb/Localization/LocalizationManager.cs` + `.English.cs` — new strings (other languages
  fall back to English; their files are untouched).

## Keeping current with upstream (Tyrrrz)
Upstream's default branch is **`prime`** (not `master`).
```
git fetch upstream
git checkout sun-rhythm
git merge upstream/prime    # resolve conflicts in the "Modified" files above, then rebuild + test
git push origin sun-rhythm
```
Keep `prime` as a clean mirror: `git checkout prime && git merge --ff-only upstream/prime`.

## Build / test
Requires the .NET 10 SDK.
```
dotnet test LightBulb/LightBulb.Core.Tests
dotnet run --project LightBulb/LightBulb
```
