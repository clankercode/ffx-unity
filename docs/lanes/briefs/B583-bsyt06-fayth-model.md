# B583 bsyt06-fayth-model: small geometry or texture faults on the Besaid fayth statue

Owner report, build 270, Remastered. Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or copy a
report's saves.

1. `.scratch/owner-2026-12-20y/reports/2026-12-20_1713_bsyt06/` (Besaid · Fayth, map 387, cutscene): "some small geom or
   texture issues on this model (see either side of screen)". Screenshot: the fayth relief close up, light tan wedges
   at the left and right edges (around x 300 and x 1800 of 2000) breaking the dark carving.

## Do

1. Reproduce on a developer save (Besaid temple fayth scene, Story 3400 or the first visit) in both looks; decide
   whether the wedges are ours (missing faces, backfaces, wrong texture page, a 2D layer showing through, the
   upscaler) or the game's.
2. Fix the cause for the class (every fayth/cloister model if shared), with before/after pictures.

## Checks

`tools/unity.sh check`; filtered EditMode for what you touch; live pictures with
`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/bsyt06-fayth-model`, developer saves only; sweep `7 15 27` if drawing changes.
