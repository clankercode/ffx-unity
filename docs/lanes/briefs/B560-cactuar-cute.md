# B560 cactuar-cute: make the desert autosave cactuar much cuter

The owner picked **Sprint** (option 1) on the cactuar gallery (2026-12-19 19:18) and wrote: "I think we need to make
it cuter. You can definitely make it cuter. It's gonna be looking mostly at the camera. I think the lens could be
bigger or adjusted. But yeah, definitely needs to be cuter. And make sure to search online for some images of
cactuars to make sure you get the right sort of look."

No new owner round: build the cuter Sprint and ship it. Design work: high aesthetic bar.

## Read first

- `docs/lanes/briefs/B555-cactuar-autosave.md`, `.scratch/landed/cactuar-autosave/REPORT.md` and its `design/`.
- Code: `Runtime/UI/AutosaveCactuarSprite.cs` (`Look.Sprint`, `Shipped`), `Runtime/UI/AutosaveChocobo.cs`.
- Gallery: `~/served-html/ffxu/cactuar-autosave/` (option 1 and the owner's note).

## Do

1. **Research the look first**: search the web for cactuar images (official series art, merch plushies, chibi fan
   art) and write down what makes it read as a cactuar and as cute: face-on, big round dot eyes set wide and low,
   small open "o" mouth, a fat rounded body with a short head, three spine tufts, limbs at sharp right angles, a
   bouncy posed sprint. Note sources by URL in REPORT.md; never copy or trace an image (original art only, drawn by
   code as now).
2. **Cuter Sprint, facing the camera**: front-on or three-quarter-front, bigger and better placed eyes ("lens":
   eyes larger, highlights, maybe a soft blush), rounder chubbier body and head, shorter limbs, a happy readable
   silhouette at the real on-screen size. Keep the stiff two-pose sprint with a hop and squash.
3. Make 2-3 variants yourself and pick the best by looking at them at real size and 4x next to Sprint as shipped;
   ship the best (`Shipped`). Record the pick and why. A small served-html page
   (`~/served-html/ffxu/cactuar-cute/`) with a compare viewer and a 60 fps clip of each, for the record.
4. Keep the indicator's rules: same sheet size/cycle/fade, drawn on a worker, zero per-frame work, scales with UI.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "AutosaveChocobo|Autosave|AllocationWindowsRuleTests|UiOrderTests"`
  with `tools/check-test-filter.py`.
- Live hidden on x-boss or x-left, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cactuar-cute`, a developer save in a desert
  room: a 60 fps clip of the indicator.

## When done

`.scratch/cactuar-cute/REPORT.md`, first line `ready <sha>` or `blocked <sha>`: research notes + URLs, variants,
the pick and why, page URL, tests.
