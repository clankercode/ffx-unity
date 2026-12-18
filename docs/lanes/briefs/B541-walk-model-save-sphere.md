# B541 walk-model-save-sphere: the chosen walking model stays through a save sphere

Owner report, build 243, Remastered, Omega Ruins, walking model mod on (Yuna in her wedding dress). Read only its
text, screenshot, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-18f/reports/2026-12-18_1052_omeg00/`: "walking model doesn't stay the same for save
   spheres (but should)". The snapshot is mid-event (the game has control, no leader found).

## What is known

- B525 walk-model-keep replaced the B483 gate: the walker ends only without control, in the same room, in a scene
  (a window open AND a present leader playing a non-field motion). A save sphere is a game event with a window (the
  save menu) and possibly the leader's touch-sphere motion, so it counts as a scene.
- B525 follow-ups: (c) the kami03 walk harness dies on random encounters.

## Do

1. Find what the save sphere does (worker, motions, window) and why the gate reverts. Fix the class: interactions that
   are not story scenes (save spheres, chests, shops, talk, the airship menu) keep the walker; story scenes still
   hand back. Census those interactions over the developer saves you have.
2. Fix B525 (c): the kami03 walk harness survives random encounters.
3. Tests that fail first: the gate's rule for a save-sphere-shaped event and a story-scene-shaped one.

## Checks

- `tools/unity.sh check`; check-test-filter, EditMode with `WalkModel|Rooms3D|StateView3D|Modding|AllocationWindowsRuleTests|UiOrderTests`.
- Live on x-boss hidden, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/walk-model-save-sphere`: a developer save next to a save
  sphere, walker on, touch the sphere, close it: the walker never changes. Stills in REPORT.md.
