# B528 battle-free-cam: F works in battle, and the battle camera bar has a Free button

Owner report, build 235, Remastered. Read only its text, screenshot and `snapshot.txt`; never load or copy a report's
saves.

1. `.scratch/owner-2026-12-18a/reports/2026-12-17_2353_nagi05_a/` (Cavern of the Stolen Fayth battle, ×1.5): "free
   camera [F] toggle: it doesn't work in battle. It does work in the field. Also, we should add it as an option in the
   battle camera controller."

## What is known

- The owner's settings have "Battle camera controls" **on** and "Battle free camera" **off** (`BattleCameras: true`,
  `BattleFreeCamera: false`). B497 free-cam-keys made F in battle depend on both
  (`CameraModes.BattleFreeAvailable` = `BattleCameraBar.Enabled && UserSettings.BattleFreeCamera`), with the free
  camera off by default. So F did nothing, and nothing told the owner why.
- Code: `Runtime/Cameras/CameraModes.cs` (`BattleFreeAvailable`, `_battleFree`, `_battleControl`),
  `Runtime/UI/Battle/BattleCameraBar.cs` (B52 toolbar), `Runtime/UserSettings.cs` (`BattleFreeCamera`, command line
  `--battle-free-camera`), `Runtime/UI/OptionsPanel.cs` (the Game page rows). Lanes: B52 battle-cameras, B497
  free-cam-keys, B520 free-cam-nits (landing; merge it first).
- B497 owner decision still open (BACKLOG B497 item 1): Free entered another way (Mode row, `--camera=free`,
  `Ask(Free)`) holds the battle; F does not. RagdollSelfTest relies on that hold.

## Do

1. **F works in battle whenever the battle camera controls are on.** Turn the free camera in battle on by default
   (migrate old settings once, as B119 did for FSR 3 movies), or drop the separate setting if nothing needs it.
   Choose one, and say which in the report.
2. **When F is refused in battle, say why.** Battle camera controls off: a short toast names the setting
   ("Free camera in battle needs Settings › Game › Battle camera controls"). No silent refusals.
3. **A Free button on the battle camera bar.** Clicking it does what F does (toggle, same toast, same rule for
   holding or not holding the battle). Its label shows the bound key and it is lit while Free is on. It is reachable
   by mouse and by the bar's keyboard/pad cursor, in both looks, and it fits the bar at 1280×720 and at the owner's
   2738×1338 with UI scale 85%.
4. Tests that fail first: the default and the migration, the refusal toast, the bar button toggling, and the bar
   layout census.

## Checks

- `tools/unity.sh check`; `python3 -I tools/check-test-filter.py "<filter>"`, then `tools/unity.sh test EditMode
  "<filter>"` with the classes you touch plus `QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`.
- Live: one hidden x-boss battle on a developer save (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-free-cam`), with
  pictures of the bar with Free lit and unlit, in both looks, and one after F with the old settings file
  (BattleFreeCamera false). The lead checks the pictures.
- No sweep needed (no world drawing change).

## Not this lane

- The B497 "other ways into Free hold the battle" decision (owner's call).
