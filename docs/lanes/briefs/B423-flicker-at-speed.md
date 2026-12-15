# B423 flicker-at-speed: Gagazet lights start flickering fast again a few seconds after speeding up

Owner reports, build 198, Remastered, ×2-×3. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16a/reports/2026-12-15_2344_mtgz07/` (Gagazet - Submerged Passage, `mtgz07`): "the lights here flicker too fast on
   high game speed. they should be tied to the 1x flicker setting like flames etc."
2. `.scratch/owner-2026-12-16a/reports/2026-12-15_2345_mtgz07/` (same room): "curiously, they don't flicker immediately, if i go back to 1x it self
   corrects, then speed it up to 3x, and it's fine, then after a few seconds it starts getting the flicker issue
   again."

## What is known

- Build 198 already has B331 light-flicker-1x (37fa82394, owner check 298). Its report
  (`.scratch/light-flicker-1x/REPORT.md`) found the mtgz07 lights: field programs `mtgz07-fp3/4/6..10` (crystal
  mushroom glows) on the ppp clock, and a detector (persistent stationary pulsing draw; CV/reversal thresholds) that
  puts them on the 1× clock.
- "Fine after switching, wrong again a few seconds later" points at the detector or its state: a candidate dropped
  after a re-measure at speed (at ×3 the oscillation is faster and may fail the thresholds, or a transient flare
  `15456_19...` resets the candidate), a hold/release timeout, or the speed change restarting the program.
- Setting: Settings › Game "Flickering lights at normal speed" (`UserSettings.AlwaysAtOne`, `Runtime/AlwaysAtOne.cs`).

## Do

1. Reproduce on a developer save in `mtgz07` at ×1 → ×3 for 60 s; log which draws are held at 1× each second.
2. Fix the class: once a draw is found to be a pulsing light, it stays held for the room (judged on its ×1-clock
   behaviour, not re-judged on sped-up samples); check the same for other rooms B331 covered (Besaid temple,
   Classic braziers).
3. Tests that fail first: a candidate measured at ×3 after a ×1 hold stays held; the transient flare doesn't drop it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "AlwaysAtOne|Flicker|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/flicker-at-speed`: mushroom glow period at ×1 and over 60 s at
  ×3 (must stay ~1.85 s), with the setting off for comparison; sweep `7 15 27`.

Runner: agy Neon.
