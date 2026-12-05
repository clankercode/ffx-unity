# Lane B61 `background-power`: use far less CPU and GPU while minimized or in the background

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An Opus lane.

## Why

The owner, 2026-12-06 02:20: "i have a minimized version of FFXU atm and it is using 75% of a core and i think still
rendering at 90fps. When minimized, the game client should use significantly fewer resources. It can lower fps,
render at lower resolution, etc."

## What FFXU does now (read it first)

- `ProjectSettings.asset` has `runInBackground: 1`, so the player keeps running when it loses focus or is minimized.
  That is wanted: the game keeps its clock, audio keeps playing at the Background volume, and the owner can come back
  to where they were.
- The frame limit is the player's setting (`UserSettings.FrameLimit`, `Settings › Display › Frame limit`, 30-240 or
  Unlimited; `VSync`). `OptionsPanel.ApplyFrameLimit` sets `QualitySettings.vSyncCount` and
  `Application.targetFrameRate` and nothing ever lowers them. So a minimized window draws at the full limit.
- Focus: `GameHost.SetFocused` / `OnApplicationFocus` (and `FocusChanged`). Unfocused already means: held keys let go,
  the game told `SetFocus(false)`, audio at the Background share (lane B34 focus-audio). Read lane B20
  (`window-focus`, the KDE focus-flap notes in `GameHost.cs`) before trusting a single focus event: on the owner's
  KDE desktop Unity has reported "focus lost" while keys still arrived.
- The game core runs its own clock and thread in the native plug-in; Unity's frame draws the newest update. Read how
  the host advances the game (`GameHost.Update`, the native tick) before deciding what may slow down.

## What to do

1. **Know the window's state:** focused, unfocused but visible, and minimized (iconified) or fully hidden. Unity has no
   portable "minimized" event. On Linux (X11 and XWayland; the owner runs KDE) find a cheap, reliable signal: for
   example `Screen` size going to zero, the X11 window's `_NET_WM_STATE_HIDDEN`/`WM_STATE` Iconic, or no frame
   presented. Windows: `IsIconic` on the player's HWND. Poll at most a few times a second, not every frame. Say in the
   report which signal you used and why.
2. **Throttle while minimized or hidden:** draw at a low rate (for example 5-10 fps, or skip rendering entirely with
   `OnDemandRendering.renderFrameInterval`), and drop any per-frame work that only feeds the picture (effects decode,
   look passes, HUD). The game must keep running at its own speed: game time, music and ambience, movies' sound, and
   the autosave clock do not slow down or stutter. Coming back restores the player's limit and picture on the first
   frame, with no black frame, no resize flash and no lost input.
3. **Unfocused but visible** (another window on top): a milder step, such as capping at 30 fps, behind a setting.
   Decide the default from the measurements. Never change anything while focused.
4. **A setting:** Settings › Display › "In the background": Full speed / Save power (default Save power), on the
   Display page next to Frame limit. Command line `--background=full|save`. Self-checks and `--assume-focus` runs
   must not throttle unless a test asks for it.
5. Lower render resolution while hidden is allowed if it saves real work, but only if restoring it is instant and
   leaves no artefact. Measure before adding it.

## Checks

- **The owner's number first:** measure CPU use of the player process (`/proc/<pid>/stat` utime+stime over 30 s) and
  GPU busy (the GPU-others line from `tools/xleft.sh`) on x-left with a windowed run: focused, unfocused-visible and
  minimized, before and after. The goal is minimized well under 10% of a core and the GPU near idle. Minimize from the
  box's window manager (`xdotool windowminimize` on x-left's display through `tools/xleft.sh`'s helpers, or the
  equivalent the tool offers; ask the lead if the tool lacks a way).
- A self-check (`--selftest-background`) that simulates minimize and restore through the same code path the real
  signal takes: frames drawn per second while minimized, the game's update count still advancing at its rate, audio
  still playing, and the first frame after restore within one frame time of the limit.
- The 3-save sweep (7, 15, 27) stays exact.
- Gates: `tools/unity.sh check`, `tools/unity.sh test` (EditMode, 0 failed; tests for the state machine and the
  setting), native tests and clippy if native changes.

## Files you own

- New: a small runtime component for the window state and the throttle (for example `Runtime/BackgroundPower.cs`),
  its self-test and EditMode tests.
- `UserSettings.cs`: the setting and its command-line override.
- `OptionsPanel.cs`: one row on the Display page. Lane `ui-small` adds a row on the Graphics page and lane
  battle-cameras one on the Battle page at the same time: keep your edit to your one row and merge carefully.
- `GameHost.cs`: only a hook to read the focus state, if `FocusChanged` isn't enough.
- `docs/dev-tools.md`: the setting and the self-check.

Other lanes now: battle-cameras (Opus; `BattleHudView.cs`, native battle reads, an `OptionsPanel` Battle row),
debug-launcher (Opus; `FfxuKeys.cs`, `Runtime/Debug/`), ui-small (agy; `OptionsPanel` Graphics row, the battle
subtitle), flora, intro-fire, and the sphere-grid, blob-shadows and map-chests reviews.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Write `.scratch/background-power/REPORT.md` in the worktree: the window-state signal and why, what is throttled in
each state, the before/after CPU and GPU numbers (work, not the gap; cite the GPU-others line), the self-check's
result, the checks with their numbers, and anything left. Commit on `lane/background-power`.
