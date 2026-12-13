# B280 ui-scale-2: a better Interface scale that can go much smaller

Owner decision (2026-12-13, on B273's follow-up 1): "we don't need to go that high then. but we need a much better
scaling thing and it needs to be able to go way smaller in case people want that." / "it doesn't need to go bigger
really."

Lane B273 `ui-scale` (landed dd79bbcb6) made Settings › Interface › Interface scale a 30%-400% slider over
`InterfaceScale` (`unity/FFXUnity/Assets/FFXU/Runtime/UI/InterfaceScale.cs`): panel scale = 0.8 × setting, capped by
`FitPanel(w, h)` (1.3 on landscape windows, about 162%), on a `PanelScaleMode.ScaleWithScreenSize` panel. Its review
and evidence are in `/data/projects/ffx-unity/.scratch/landed/ui-scale/` (REVIEW.md, pictures). Read them first.

## Do

1. **The range is real at both ends.** No setting above what the window can show: the slider's top is the fit
   limit for the current window (today 162% landscape, 121% portrait), and the label never says "400% (fits at
   …)". The bottom goes much smaller than 30%: down to where body text is about 7-8 physical pixels tall on the
   current window (so a 4K window reaches a smaller percentage than 1280×720). Saved settings outside the new range
   are clamped once, kept in the file as the user's choice where possible.
2. **Scaling that holds up.** Every FFXU view scales together and stays laid out right across the whole range:
   Esc/PC menu and all its pages, Triangle menu pages, battle HUD/menus/CTB, dialogue and subtitles, toasts, Skip FMV
   and Skip Tutorial buttons, saves, name entry, shop, party picker, formation, sphere grid, blitzball UI, bug report,
   loading screen and save preview (decide for each "unscaled on purpose" view whether it should follow; say why).
   Text stays crisp (no blurry half-pixel text at small sizes), hit areas follow what is drawn, nothing overlaps or
   clips at the smallest size, scroll views still scroll. Fix the class (shared layout helpers), not view by view.
3. **The control.** The size updates live while dragging (B273 follow-up 2), with no hitch per step (measure). Keys,
   pad and wheel step in sensible increments across the new range. A Reset to 100% action. The Esc-box threshold
   (`LargeShellAbove`) works in portrait too (B273 follow-up 3).
4. **Settings are per window class only if needed.** If the same percentage looks wildly different between 1080p and
   4K, say so with pictures and propose (do not build) an option; the owner decides.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "InterfaceScale|OptionsPanel|UserSettings|SkipFmv|SkipTutorial|PcSettings|PcMenu"`
  and any class you touch. Tests for the range at both ends per window size, the clamp of old settings, the step
  table, live drag, and the layout of a few views at the smallest size (no overlap), each failing without its change.
- Pictures at 1280×720, 1920×1080, 3440×1440 and 3840×2160 (and one portrait), at the smallest size, 100% and the
  largest, for the Esc menu, Settings › Interface, battle (HUD + menu + CTB), dialogue, Triangle menu. Look at them
  yourself; put a contact sheet in `.scratch/ui-scale-2/`.
- Cost: dragging and holding the slider adds no per-frame allocation; main-thread work flat when not dragging.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ui-scale-2 tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/ui-scale-2/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- the new range rule, the views changed, the pictures, the tests (each failing without its change), the cost, the
  sweep;
- an owner-check text.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "Lua first" where
  it fits) and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ui-scale-2`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git; pictures stay in `.scratch/ui-scale-2/`. `upstream/`,
  ffx-rust and the game folder are read-only. No GPL/LGPL.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- You may use one subagent (Sonnet or Opus) if useful.
