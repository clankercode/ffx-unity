# B555 cactuar-autosave: a cute chibi cactuar that runs like one

Owner report, build 244, Remastered, Sanubia Desert (`bika01`). Read only its text, screenshot, `map.png` and
`snapshot.txt`; never load or copy the report's saves.

1. `.scratch/owner-2026-12-18g/reports/2026-12-18_1224_bika01/`: "The cactaur autosave image should: 1. look more like a
   cactaur 2. move like a cactaur (right now it moves more like a crab) 3. have the distinctive bent limbs (90deg
   joints) 4. be cuter, should be a chibi-esq cactaur. we need some xhigh work on this."

## What is known

- B526 made the desert indicator: `Runtime/UI/AutosaveChocobo.cs`, `AutosaveCactuarSprite` (code-drawn sheet, same
  size/cycle/painter as the chocobo; shown in `bika*` rooms). Now: an upright capsule body with a head nub, one arm
  up and one bent, two short swinging legs, flower on top. The legs swing sideways, so it reads as a crab walk.
- A cactuar's look (general, from the series): a tall green body, round black dot eyes and an open "o" mouth, three
  bristle tufts on the head, arms and legs bent at right angles (one arm up, one arm down, a knee raised high), and a
  stiff, posed sprint where the limbs swap between two angular poses.
- Owner rule: original art only; nothing traced or copied from the game's files or renders.

## Do

1. Design on Opus xhigh with a high aesthetic bar (memory: design work). Draw 3 chibi options (proportions about 1:1.4
   head-to-body, big face, short limbs with sharp 90° elbows and knees) and their run cycles.
2. Show them in a choice gallery that compares (per-option flip, the same background and size, the current sprite as
   option 0, each at its real on-screen size and at 4×), with 60 fps clips of the cycle. Post it to the owner through
   the lead; build the picked one.
3. Keep the indicator's rules: same window and fade as the chocobo, drawn on a worker, zero per-frame work or
   allocation, scales with UI scale.
4. Tests: the sheet builds with the expected frame count and size; no per-frame allocation (existing indicator tests).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "AutosaveChocobo|Autosave|AllocationWindowsRuleTests|UiOrderTests"`
  with `tools/check-test-filter.py`.
- Live hidden on x-boss, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cactuar-autosave`, a developer save in a desert room:
  a 60 fps clip of the indicator. List the gallery and clip in REPORT.md.
