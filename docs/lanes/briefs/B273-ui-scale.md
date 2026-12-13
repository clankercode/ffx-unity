# B273 ui-scale: a smaller default and a 30%-400% interface-scale slider

Owner bug report `2026-12-13_1355_kami00_a` (build 150, Remastered, 3440×1440). Read-only copy in
`/data/projects/ffx-unity/.scratch/owner-2026-12-13e/reports/2026-12-13_1355_kami00_a/`:

> at 100% interface scale, the UI is too big. Can we rescale it by 0.8x by default please, and allow UI scale in the
> menu to be set lower than 80% also. We should have a slider from 30% to 400% (semi-logarithmic so it's easy to
> choose and 100% is in the middle ish)

Today: `UserSettings.UiScale` (default 1, clamped 0.8-1.3 in `UserSettings.cs`), the Settings row "Interface scale"
in `OptionsPanel.cs` (steps of 5%), `Ui.SetScale` sets the main panel's `PanelSettings.scale`; `SkipFmvButton` and
`SkipTutorialButton` read it too.

## Do

1. **New 100%.** The new 100% draws everything at 0.8× of today's size: a base factor inside the code, so the setting
   still reads 100% and old settings files with `UiScale = 1` get the smaller size without a migration. Every place
   that reads `UiScale` (grep the tree, including the Lua `ffxu` API, bug reports and self-tests) goes through one
   function that gives the panel scale, so none is left at the old size.
2. **Range 30%-400%** in `UserSettings` (clamp, NaN guard) and everywhere it is clamped.
3. **A slider** in Settings for "Interface scale": semi-logarithmic (log scale over 30-400%, so 100% sits near the
   middle), snapping to round values (5% steps below 100%, 10% or 25% above), with the value shown, working with
   mouse drag, keyboard and pad left/right (follow how other Settings rows take input; a slider control may already
   exist in `OptionsPanel.cs`). The change shows live.
4. **Fit at the edges.** At 400% on 1280×720 and at 30% on 3440×1440, menus, the battle UI, the Esc menu, dialogue
   boxes and toasts must stay usable: nothing important off screen (clamp a view's scale to what fits, or scroll),
   and nothing unreadably small at 30% is fine (it's the owner's choice), but nothing may break layout or throw.
5. **Docs:** `docs/` settings notes and the Lua docs if the API exposes the scale.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<the touched classes>"`: tests for the base factor, the
  clamp, the slider's value↔position mapping (30%, 100%, 400% ends, monotonic, snapping) and an old settings file.
  Each fails without its change.
- Live, developer saves (`docs/dev-tools.md`): pictures of the Esc menu, Settings, a battle and a dialogue at 30%, 100%
  and 400%, at 16:9 (1920×1080) and 21:9 (3440×1440 or the widest the box takes), cropped where needed. Look at them
  yourself. Also old-vs-new 100% side by side.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ui-scale tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/ui-scale/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- what changed, every reader of the scale and how it now gets it;
- the pictures, the tests (each failing without its change), the sweep;
- an owner-check text.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "Lua first, grow
  the API") and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ui-scale`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git; pictures stay in `.scratch/ui-scale/`.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- You may use one subagent (Sonnet or Opus) if useful.
