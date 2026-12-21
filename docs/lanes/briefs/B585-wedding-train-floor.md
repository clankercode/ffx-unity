# B585 wedding-train-floor: Yuna's wedding train flickers and sinks into the Airship floor

Owner report, build 277 (`e9776b6c`), Remastered, field (map 374 `hiku19`, Airship bridge corridor, event `hi/hiku1900`).
Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-21a/reports/2026-12-21_1332_hiku19/`: "yuna's wedding dress tail/end does interact with
   the ground, but it's flickering a lot and clips into the ground a lot." The screenshot shows wedding Yuna on the
   right with the train on the floor.

## What is known

- The wedding outfit is B439 (4c224f315). Its cloth is B469 wedding-dress-cloth (9594532c8). The walk model is B514
  walk-model-yuna. B577 cloth-round (431f7bce2, BACKLOG line ~231) made the floor cut for maca01: the hem rests on
  the floor under it. B577 follow-up (c) notes that maca01 frames 314-315 draw part of the train darker
  (under-floor depth pass or shading?). Follow-up (f) names a hiku02 hem.
- Likely causes: the floor plane the cloth collides with is not the drawn floor (walk mesh height vs render mesh, or
  a floor taken once per room rather than under the hem); collision runs at the cloth step but drawing is blended
  between steps (B36 smooth-3d), so a resting hem pops through between updates; or z-fighting where the hem lies
  exactly on the floor (the flicker).

## Do

1. Reproduce in hiku19 (and the Airship rooms around it) with a developer save that has the wedding outfit or the
   outfit forced. Take a short 60 fps clip, not just stills: flicker needs time.
2. Fix the class for every walkable floor and every cloth that can touch it (wedding train, long hems, capes): a
   resting hem sits on the drawn floor with a small lift, never under it, never flickering. Tests fail first on
   today's rule: a hem point below the floor after a step, and drawn between steps.
3. Re-check B577's maca01 hem and its frames 314-315 darker part, the same cause or not; say which.
4. Cost: cloth `pose/actors_total`, paired interleaved runs (B577 follow-up (e)).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<cloth/walk-model classes>"` through
  `tools/check-test-filter.py`.
- Clips before/after in hiku19 and maca01: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/wedding-train-floor`, x-left, 60 fps.
  Developer saves only. Sweep `7 15 27`.
- Lane by Opus high (pictures and clips).
