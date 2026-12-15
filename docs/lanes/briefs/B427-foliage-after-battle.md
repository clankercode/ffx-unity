# B427 foliage-after-battle: Remastered foliage pops in after a battle

Owner report, build 200, Remastered, ×3, auto battle on. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16a/reports/2026-12-16_0155_bsil07/` (Besaid - Village Slope, `bsil07`): "the remastered foliage pops in after a battle.
   It used to do this when loading but we fixed it."

## What is known

- The pop-in on room load was fixed by B83 frame-leftovers / B141 foliage-distance / B95 load-hold (foliage built
  before the room shows). Returning from a battle is a different path (B106 results-load-flash: return to the
  pre-battle room with a 0.5 s grace) and may rebuild or re-show foliage late.
- `Runtime/Look/Foliage/FoliageRuntime.cs`, `FoliageSelfTest.cs`.

## Do

1. Reproduce on a developer save in bsil07 (and one other flora room): battle → win → back to the field; record the
   first frames.
2. Foliage is kept through a battle (hidden, not destroyed) or rebuilt before the field shows, on every return path
   (win, flee, auto battle, game-over retry); same for grass, flora, moss.
3. A self-test that fails first: frames after the battle return show the same foliage as the frame before battle.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Foliage|Flora|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/foliage-after-battle`: frame strips before/after; cost of the
  kept foliage during battle; sweep `7 15 27`.

Runner: agy Neon.
