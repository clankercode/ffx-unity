ready 76c282d0

## 1. Damage numbers on far or large targets (`50a868d5`)

**Cause (owner save 69, `ffx_069-sin-fin`).** A read-only probe ruled out a missing actor (`ActorOf(s, 23)` found `slot=9, id=0x1071, model=m113`) and timing (`Age 0..30`, `Life=30`). Sin's Fin (`m113`) has its origin underwater at `BodyPoint=(1.0, 20.0, 945.0)` while its mesh spans 571 units (`boundsCenter=(9.2, 68.0, 878.4)`, `head.y=+195.7`). `BodyPoint + 14*up` projected to `vp.y=0.109..0.117` (`top=633..641/720`), buried off the fin at the bottom edge on Wakka's Attack and Lulu's Thunder; `BattleHudView.Place` also lacked clamping and hid `at.z <= 0`.

**Fix.** `BattleHudView.cs` (`ViewportBox`, `PlaceNumber`, `PlaceFallback`) projects near-plane-clipped renderer bounds for huge/displaced targets onto the visible body (`visCenterX`, 60% height), keeps `BodyPoint + 14*up` for normal targets, directionally clamps off-screen and behind-camera hits inside safe margins without flipping or hiding, and falls back to PS2 coordinates when `ActorOf == null`. Added `--selftest-damage-numbers` (`BattleDamageSelfTest.cs`) and `BattleDamageNumberTests.cs` (7 tests).

## 2. Configurable widescreen UI layout (`8361660e`)

Added live **Settings > Display > UI layout** (`UserSettings.UiLayout`, CLI `--ui-layout=full|wide-hud|21:9|16:9`, alias `--ui-width`) across `SafeArea.cs`, `OptionsPanel.cs`, `UserSettings.cs`, `Ui.cs`, `SetupFlow.cs`, modal menu views (`SafeAreaRole.Menu`), `Runtime/UI/README.md`, and `ViewportTests.cs`:

- **Full width** (default): build 060 (`daa1e752`) at 4:3..32:9+ (corners for HUD/overlays, centred panels centred).
- **Wide HUD, 21:9 menus** (extra): full-width HUD/overlays, centred 21:9 box for Esc/Settings/Saves/Welcome/Name entry.
- **21:9 box**: lane B11 everywhere.
- **16:9 box**: centred 16:9 box on ultrawide.

Portrait (`<1:1`, margins below 9:16), below-4:3 sizing, 2D room fill, and command window width (16:9 unchanged) remain intact under every option.

## Pictures (`.scratch/battle-hud/`)

- Part 1: `part1/before-sinfin-{wakka-attack,lulu-thunder}-remastered.png`, `part1/sinfin-{wakka-attack,lulu-thunder}-{remastered,classic}.png`, `part1/normal-battle-damage-remastered.png`.
- Part 2: `before/{battle-remastered,battle-classic,esc,fieldmenu}/` (B11) and `part2/{full,wide-hud,box21x9,box16x9}-{battle,esc,fieldmenu}/`, `part2/{full,box21x9,box16x9}-overlays/`, `part2/{full,wide-hud}-settings/`, `part2/full-battle-classic/` (`1920x1080`, `2560x1080`, `3840x1080`, `1440x1080`, `540x1080`).

## Checks, Lua-first, known issues & cleanup

- Part 1: `tools/unity.sh test EditMode "BattleDamageNumberTests|BattleUiTests"` 61/61 passed; live save 69 Remastered & Classic (`finNumbers=2 visible=2`), Besaid `--battle=8,0,0` (`numbers=1 visible=1`).
- Part 2: `tools/unity.sh build linux64` 0 errors; full EditMode (`tools/unity.sh test`, shared code) 1433 total, 1426 passed, 0 failed, 7 skipped; all `--selftest-aspects` runs passed (0 missed sizes, 0 black).
- Post-merge (`76c282d0`): `tools/unity.sh check` passed; `tools/unity.sh test EditMode "ViewportTests|BattleDamageNumberTests|BattleUiTests|SavesMenuTests"` 137/137 passed (17+7+70+43, 0 failed, 0 skipped).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- **Stayed in C#:** per-frame 3D projection (Part 1) and root UI Toolkit `SafeArea`/`UserSettings` (Part 2).
- **Known:** pre-existing `AspectShotsTest` `esc` fade race on `--devsave=7` left `wide-hud-esc` over dark dim (`wide-hud-settings` shows live Besaid).
- **Left in `.scratch/`:** `.scratch/battle-hud/{PROMPT.md,REPORT.md,part1/,before/,part2/}`; remote folders, `.build/`, logs, and owner save copy deleted.
