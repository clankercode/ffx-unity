# Quick review of B340 final-form-blur (agy Gemini 4 Neon, high)

You own the independent review of lane B340 in `/data/projects/ffx-unity-wt/final-form-blur` (branch
`lane/final-form-blur`). The implementer reported `ready d28e07562`; its report is `.scratch/final-form-blur/REPORT.md`;
the brief is `docs/lanes/briefs/B340-final-form-blur.md`. The diff is `git diff ffxu-dev...d28e07562`: a soft-SDF
watermark atlas (`ModFontRegistry.ResolveWatermark`), `ModHudView.PlaceLabel` changes, a TextCore letter-spacing unit
fix and GPOS off for boss epithets, `ModHudAnim`, and the boss-bars mod. The lead has looked at
`.scratch/final-form-blur/compare-sheet.png` and the look matches the reference.

Quick review (owner, 2026-12-14: quick reviews for small UI lanes): a static read for real bugs, no new live runs
unless a fix needs one.

## Do

1. The watermark atlas: built once and cached (not per battle or per frame), freed on quit/look switch, no leak per
   boss; the OVERKILL and FINAL FORM paths both still right.
2. The letter-spacing fix: only boss-bar labels change; menus, subtitles, battle HUD and other mods' labels using
   `letterSpacing` are not shifted (grep every `letterSpacing` use and say which take the new unit path).
3. The long epithet fits the plate at 16:9 and 4:3 and in narrow plates (the shrink rule); no per-frame allocation.
4. Fix only real bugs, each with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BossBar|Modding|HudAnim|Font|Text"`.

## Finish

`.scratch/final-form-blur/REVIEW.md`: line 1 `land`, `land with follow-ups` or `not ready`; line 2
`reviewed head <sha>`; then findings, fixes with commits, checks, follow-ups. Commit it last (`git add -f` for
REVIEW.md only) and stop.

## Rules

- Read `docs/lanes/RULES.md` first. Work only in this worktree; never edit the main tree, never push, never run
  `tools/wt.sh land`. Long jobs in the background; wait on their exact PID; never end your turn to wait.
- Never `pgrep -f`, `pkill -f` or `killall`. Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`,
  `ProjectSettings/*.asset` and `unity/FFXUnity/Packages/`; `git add`, `python3 -I tools/check-privacy.py`, commit.
