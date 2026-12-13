# B282 subtitle-scale: a size setting for subtitles alone, on top of Interface scale

Owner request (2026-12-13, by message): "new feature request: scaling for just subtitles (on top of UI scaling)."
Owner: give it to agy.

Today one setting sizes everything: Settings › Interface › Interface scale (`UI/InterfaceScale.cs`, lane B273
`ui-scale`; lane B280 `ui-scale-2` is reworking its range and the shared layout helpers right now, see
`docs/lanes/briefs/B280-ui-scale-2.md`). Subtitles are drawn by `UI/MessageView.cs`: the bare lines (cutscene
subtitles, battle subtitles `win=0 kind=1`, speaker names, prompts) with the faces `SubtitleFont` /
`SubtitleBoldFont`, the optional band (lane B184, "Subtitle background"), the speaker style (lane B274,
"Subtitle speaker"); movie subtitles are drawn as such windows too.

## Do

1. **The setting.** Settings › Interface › "Subtitle size", next to "Subtitle background" and "Subtitle speaker":
   a percentage multiplied on top of Interface scale, default 100% (= exactly today). Range about 50%-200% in clear
   steps (keys, pad and wheel step it; a Reset to 100% like the other rows if the row type has one). Saved in
   `UserSettings`; `--subtitle-scale=N` (percent) overrides it for one run and greys the row like the other
   command-line rows.
2. **What it sizes.** Only subtitle text: cutscene and field subtitles, battle subtitles, movie subtitles, and their
   speaker names and band, everywhere they show (both looks, every aspect). Not menus, not dialogue boxes with a
   window frame (choices, shops, tutorials, the scout list, the bug report), not the HUD. Say in the report exactly
   which windows count as "subtitles" and why, from the code (the bare-line rule B184/B216 already use).
3. **Layout holds.** Bigger subtitles wrap and grow upward from the bottom edge, stay inside the safe area, never
   cover the battle party panel or the Skip FMV button more than today's 100% does at its largest, and the band
   grows with the text. Smaller subtitles stay crisp (no half-pixel blur). Line breaks follow the game's own breaks
   (no new mid-word wraps at 100%). Live: changing it mid-scene resizes the line on screen without a reload.
4. **One rule in one place.** A single effective-size helper (Interface scale × subtitle size, clamped to what fits),
   used by every subtitle path; no per-view copies. If B280 has landed when you start or merges in mid-lane, build on
   its helpers; if not, keep your change separate from `InterfaceScale.cs` so the two merge cleanly.

## Checks

- `tools/unity.sh check`;
  `tools/unity.sh test EditMode "MessageView|Subtitle|OptionsPanel|UserSettings|InterfaceScale"`.
  Tests for: 100% = today's sizes exactly, the multiply on top of Interface scale, the clamp, the CLI override, that a
  non-subtitle window keeps its size; each fails without its change.
- Pictures (developer saves, `docs/dev-tools.md`) at 50%, 100% and 200%, with Interface scale at 100% and its largest:
  a field cutscene subtitle with a speaker name, a battle subtitle with the party panel showing, a movie subtitle,
  both looks, 16:9 and 21:9. Look at them yourself; contact sheet in `.scratch/subtitle-scale/`.
- Cost: no per-frame allocation; main-thread work flat when the setting does not change.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/subtitle-scale tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/subtitle-scale/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- which windows count as subtitles, the change, the pictures, the tests (each failing without its change), the cost,
  the sweep;
- an owner-check text.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "Lua first" where
  it fits) and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/subtitle-scale`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git (no game text in tests); pictures stay in
  `.scratch/subtitle-scale/`. `upstream/`, ffx-rust and the game folder are read-only. No GPL/LGPL.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
