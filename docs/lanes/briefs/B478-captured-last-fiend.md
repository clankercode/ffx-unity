# B478 captured-last-fiend: the CAPTURED word shows for the battle's last fiend too

Owner report, build 214, Remastered. Read only its text, screenshot and `snapshot.txt`; never load or copy a report's
saves.

1. `.scratch/owner-2026-12-16i/reports/2026-12-16_1858_kino01_a/` (Mushroom Rock Valley, map 92 `kino01_a`, battle,
   ×4): "sometimes, the CAPTURED status text doesn't come up. It seems to happen a lot on Garuda. Maybe because it's
   the only fiend? Or because it's the last fiend so the battle is 'over' after that (preventing CAPTURED text or
   something), and there's like a race condition?"

## What is known

- The word is B412 capture-float + B452 capture-count (`CAPTURED n/10` over the fiend), drawn from the
  capture-helper mod through `ModHudView` float words (`Runtime/Modding/ModHost.Api32.cs`, `ModRuntime.cs`,
  tests `CaptureFloatTests.cs`, `ModHudFloatWordTests.cs`, self-test `CaptureHelperSelfTest.cs`).
- B452's follow-ups name the likely causes: (4) "the grace is 1 s real time, a longer hitch drops the word"; and a
  fiend that just left the screen. At ×4 the last fiend's death, the battle end and the results/fade come within a
  few real frames; the battle-end path (battlers cleared, HUD torn down, results screen) may drop or never draw a
  word queued in that window.
- Garuda in kino01_a is a single-fiend battle, so every capture there is a last-fiend capture.

## Do

1. Reproduce on a developer save with a capture weapon in a one-fiend battle (and a two-fiend battle, killing the
   last one) at ×1 and ×4. Log when the capture is seen, when the word is queued and drawn, and when the battle ends.
2. Fix the class: a capture seen in the last update of a battle still shows its word for its normal time (over the
   results or the fade-out if needed, or held until it has been seen for a minimum time), at every speed and with
   any hitch. Captures in middle-of-battle kills must stay unchanged.
3. Tests that fail first: last-fiend capture with the battle ending in the same update; a long hitch over the grace.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "CaptureFloat|ModHudFloatWord|CaptureHelper|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/captured-last-fiend`, developer saves only: a last-fiend capture
  at ×1 and ×4, pictures of the word on the last frames.
