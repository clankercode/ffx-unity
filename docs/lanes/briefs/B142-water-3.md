# B142 water-3: the Remastered sea and its effects at the owner's Q-35

Owner bug (2026-12-08 16:1x): "remastered water still looks bad, my q-35 quicksave can be used to load in. the water
clouds / effects."

## What is known

- The owner allowed use of their quick save Q-35 for this bug. A read-only copy is
  `/data/projects/ffx-unity/.scratch/owner-2026-12-08/q35-water/` (`ffx_001` is the 0x6900-byte save, `preview.png`
  the owner's picture of the spot, `save.json` its details). It is map 22, a Besaid cliff path high above the open
  sea, with a big sky and clouds. Load it with `--loadpack=<your copy of ffx_001>`.
- Remastered water is lanes R11 `water` (205aac67) and B127 `water-2` (a316aa75): `Runtime/Look/Water/`
  (`WaterRuntime.cs`, `Water.hlsl`, `WaterRules.cs`, `README.md` with the survey of every water material). Settings ›
  Graphics › Water: Classic, Clear, Clear with reflections (default). Command line: `--water=classic|clear|reflections`,
  `--water-debug=floor|reflection`, `--look=classic`.
- The README's survey: Besaid's open sea is a cylinder (not level), the lagoon a refraction sheet. The game's own
  water effects (surf, foam, spray strips) are effect draws, not map meshes; R10 `falling-water` replaced only the
  falls.
- The owner's water gallery (`~/served-html/ffxu/water/`) is still waiting for picks; don't change its option ids.

## Do

1. **See what the owner sees.** At Q-35, take Classic and Remastered pictures (each Water setting) on x-left at the
   owner's view and two or three nearby camera angles, plus Besaid beach `bsil00` and one more sea view (Kilika
   `ptkl01` or Luca `lchb05`). Write down what reads wrong in Remastered next to Classic: the sea's colour and
   brightness, the sky and clouds it reflects (mirror versus cube, a non-level sea cylinder), the surf and foam
   effects drawn over or under the new water, banding, depth, seams at the horizon.
2. **Find the causes and fix them for every sea**, not only this one view (RULES: the class, not the instance).
   Keep Classic exact. If a choice between looks is a matter of taste, make two or three variants and put them in a
   small choice gallery (the `choice-gallery` skill, `~/served-html/ffxu/water-3/`, listed in
   `~/served-html/ffxu/galleries.html`) with Classic beside them, and make the best one the default meanwhile.
3. **Prove it.** Before/after pictures at Q-35 and the other views; cost (main thread work, GPU, mean and p95/p99) at
   Q-35 and `bsil00` on x-left `--exclusive`; `tools/unity.sh check`, `tools/unity.sh test EditMode Water` (plus
   filters for code you touch), the sweep on the saves your change can touch.

## When done

`.scratch/water-3/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): what was wrong, the causes, the fix,
pictures (Classic / before / after, copied under `.scratch/water-3/`), the gallery link if you made one, cost
before/after, files changed, tests run. Delete your copies of the owner's save on both boxes.
