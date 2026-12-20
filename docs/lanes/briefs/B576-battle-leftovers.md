# B576 battle-leftovers: Yuna runs away forever after the Magus Sisters, Shiva's ice scenes flicker

From the 2026-12-20 report audit (`.scratch/report-audit-2026-12-20/AUDIT.md`). Owner reports, Remastered. Read only
their text, screenshots, `map.png`, `snapshot.txt` and `player-log-tail.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16c/reports/2026-12-16_0648_mtgz08/` (Mt. Gagazet, Sanctuary Keeper, build 202): "Yuna runs
   away forever in sactuary keeper if you summon magus sisters." Screenshot: Sanctuary Keeper at full HP, Yuna's turn
   (party Yuna/Wakka/Rikku), Yuna not on screen.
2. `.scratch/owner-2026-12-14-e/reports/2026-12-14_1757_lmyt01_a/` (Lake Macalania, build 176): "when shiva is
   summoned, some of the scenes of ice have flickering of textures/faces (hard to capture in screenshot, need like
   60fps recording)".

## What is known

- Magus Sisters: B428 magus-sisters-deaths (deaths only); B434 evrae-summon-stuck (a summon that never returns, a
  stuck battle; its fix and self-test are the closest pattern); B502/B519 aeon KO bodies. Yuna "runs away" after a
  group summon likely means her summoner exit/return motion loops (the walk-off before the aeons enter, or the
  walk-back after they leave), drawn by our model layer (B132 anim layer, B172 clip overrides) or the game's own
  state never finishing.
- Shiva: B271 summon-looks (check 264), B383 summon-fx (fixed the upside-down face in the reflection). The flicker
  is unreproduced; likely z-fighting between the ice set and our reflection/water passes, or two effect captures
  alternating frame to frame.

## Do

1. Reproduce the Magus Sisters case on a developer save (Gagazet or the Monster Arena/Remiem with the Sisters; any
   boss works if the cause is general): summon, dismiss/let them leave, every way they can leave (dismissed, KO'd,
   battle end). Find what keeps Yuna's exit running and fix the class: every summoner exit/return motion ends
   (all aeons, single and the Sisters). A self-test like B434's.
2. Record Shiva's summon at 60 fps in Remastered (and Classic as the reference) on a developer save, step it frame by
   frame, find what alternates, and fix it. Check Ixion/Bahamut/Yojimbo/Anima/the Sisters' summon scenes for the same.
3. Tests that fail first where the cause is code.

## Checks

`tools/unity.sh check`; `python3 -I tools/check-test-filter.py "<filter>"` then `tools/unity.sh test EditMode
"Summon|Aeon|Magus|BattleModel|Reflection"` (adjust); live clips with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-leftovers`
(x-left, 60 fps), developer saves only; sweep `7 15 27` if drawing changes.
