# B281 always-sensor: an "always-on Sensor" setting beside AP share

Owner request (2026-12-13, by message): "new feature alongside AP share: always-on sensor".

Sensor in battle landed in lane B48 `sensor` (ad86671): `native/ffx-unity-core/src/sensor.rs` reads the game's own
rules (`MsMenuCheckLook` for party Sensor, `MsMenuCheckChrLook` for the per-fiend hidden-from-Sensor bit,
`MsMenuCheckChrLive` for Scan) and FFXU draws the aiming info window and help line (`UI/Battle/SensorModel.cs`,
`SensorView.cs`, `SensorSelfTest.cs`). AP share is the pattern to follow for the setting: `UI/ApShare.cs`,
`UserSettings.ApShare`, the Settings › Game row in `UI/OptionsPanel.cs`, `--ap-share=on|off`.

## Do

1. **The setting.** Settings › Game › "Sensor: Off / Always on", next to "AP share", default Off; saved in
   `UserSettings`; `--always-sensor=on|off` (bare flag = on) overrides it and greys the row like AP share's.
2. **The rule.** When on, the battle behaves as if a party member with Sensor is active: the aiming info window (HP,
   elements, statuses) and the help line show for every single fiend target, whoever is acting, even with nobody
   holding a Sensor weapon. Keep the game's other rules exactly: fiends with the hidden-from-Sensor bit stay hidden
   until scanned (as with a real Sensor weapon), group targets and `LIBRA_AUTO` behave as before, the help toggle
   is respected, Scan is unchanged. Put the rule in one place (native `sensor.rs` with a flag, or the C# model; say
   which and why) and test it.
3. **Display only.** Nothing is written to game memory; the game's own simulation is unchanged (the sweep must stay
   exact). Off = exactly today's behaviour.
4. Live toggle: changing the setting mid-battle takes effect on the next aim.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Sensor|ApShare|OptionsPanel|UserSettings"`; if native
  changed, `tools/native.sh clippy` and `tools/native.sh test`. Tests for: off = today, on without a Sensor holder
  shows info, on keeps hidden fiends hidden until scanned, the CLI override; each fails without its change.
- Live on a developer save with no Sensor weapon in the party (`docs/dev-tools.md`; `SensorSelfTest` modes may
  help): Off shows nothing, Always on shows the window; one picture of each, looked at yourself.
- Cost: no per-frame allocation added; main-thread work flat.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/always-sensor tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/always-sensor/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- where the rule lives, the change, the tests (each failing without its change), the pictures, the sweep;
- an owner-check text.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched") and
  `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/always-sensor`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git; pictures stay in `.scratch/always-sensor/`.
  `upstream/`, ffx-rust and the game folder are read-only. No GPL/LGPL.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
