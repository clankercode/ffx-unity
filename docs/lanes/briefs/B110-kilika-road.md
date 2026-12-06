# Lane B110 `kilika-road`: Kilika's pilgrimage road: sea plants on a dry path, and flames that vanish and move

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- the underwater flora: `Runtime/Look/Flora/FloraUnderwater.cs`, how `FoliageRuntime` finds the room's water
  (`WaterLevel`, `WaterArea`, the `water ...` log lines) and where seagrass, kelp, coral and motes are placed;
  lane R9 `flora` and lane B100 `kilika-flora` (`.scratch/landed/flora/`; B100 is under review on
  `lane/kilika-flora`: its report names this bug: "In `klyt01` (`devsave=17`), `FloraUnderwater` places coral/seagrass
  on dry stone stairs (`water 101.8` bounding rectangle covers stairs at lower Y)");
- the Remastered fires: `Runtime/Look/Fire/` (`FireRuntime.StepDetection`, `FireDetector`, `FireReplacement`,
  `FireAnchor`); lane B97 `torch-bob` (`.scratch/landed/torch-bob/`: a 16-slot anchor pool, `MissCapturesToDrop=3`,
  anchors locked at rest). B97 landed in 066; it checked the dock, the square, the temple and klyt00, but not klyt01.

Write in English. One commit per step (or more).

## The bugs (owner, 2026-12-06)

> "foliage bug: kilika - pilgrimage road. map 65. my save 90. path covered in underwater grass and stuff (but it's
> not underwater)"
>
> "also on that same road, the flames are buggy. they sometimes don't appear, and they move around."

The owner played build 065 (before B97). Their log of that session (map 65 is `/map/klyt/klyt01/`) shows:
- foliage: `water 101.8`, `underwater 20343 seagrass + 2000 kelp + 686 coral + 1316 motes`;
- fires: 12 Remastered fires in the room (`klyt01-fp3..fp14`), and `ffxu fire: klyt01-fp13/fp14 is a Remastered fire`
  logged about 70 times each in that one visit (fp3..fp12 6-14 times each): the fires are being dropped and set up
  again over and over.

## What to do

1. **Sea plants on dry ground.** Find why klyt01's underwater flora covers the path: a water level or area taken from
   a box that is too big, the lake's water surface vs the path's height, or the placement not checking that a spot is
   actually under the water surface. Fix it at the cause so sea plants grow only where there is water above them (the
   water mesh over the spot, with some depth), in klyt01 and every other room. Check that real underwater rooms keep
   theirs (Besaid's lagoon and underwater fight, Kilika's dock water, Luca, Macalania).
2. **Flames.** First check on HEAD (066's B97 is in): load save 90, stand on the road and walk it, ×1 and ×4, both
   looks, with a per-frame log of each fire's slot and anchor. If fires still vanish, move or are set up again,
   find why (the 16-slot pool with 12 fires plus other effect cards, detection misses at distance or off screen, the
   camera's pan) and fix it. If HEAD is already right, say so with numbers and a clip, and stop at that.
3. Classic stays the game's own: its fires and its room untouched.

## Saves

The owner's save 90 (klyt01, the road) is `/data/projects/ffx-unity/.scratch/owner-2026-12-06/kilika-road-90/
ffx_090-kilika-road` (read-only: copy it into your own run folder for `--loadpack=`, never write or commit it, delete
your copies when done). Developer save 17 also reaches klyt01.

## Checks

- EditMode tests: a spot outside the water surface gets no sea plants (a box that covers dry ground); the fire pool
  keeps 12+ steady fires.
- Live on x-left, Remastered: pictures of the road before and after (the owner's spot on save 90) and of one real
  underwater room; a 60 fps clip walking the road with its flames, before and after (or HEAD only, if already fixed),
  with the count of fire set-ups per minute.
- Cost: room setup and frame (main-thread work, render thread, GPU, mean and p95/p99) in klyt01.
- `tools/unity.sh check`, `tools/unity.sh test EditMode <your filter>`.

## When done

Write `.scratch/kilika-road/REPORT.md` in the worktree, first line `ready <sha>`: both causes (with numbers), the
fixes, the pictures and clip, the cost, the EditMode totals. Commit it with `git add -f` as the last commit, and stop.
A review follows (RULES).
