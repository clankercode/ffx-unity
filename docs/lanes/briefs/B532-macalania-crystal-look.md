# B532 macalania-crystal-look: Macalania's crystals that the owner likes

Owner report, build 235, Remastered. Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or copy
a report's saves.

1. `.scratch/owner-2026-12-18b/reports/2026-12-18_0046_maca00/` (Lake Macalania Agency Front, Free camera): "I'm not
   sure I like the look of these crystals." In the shot: large flat blue faceted shards with a busy speckled texture
   in the foreground left and right, and many thin pale spikes along the ridge, reading as stuck-on and plasticky next
   to the game's own painted crystal.

2. `.scratch/owner-2026-12-18c/reports/2026-12-18_0155_mcfr02/` (Macalania Woods - North, game camera, build 236):
   "The textures for the remastered plants and things in macalania are a bit off and noticeable." In the shot: the
   blue leaf/flower sprays on the left and bottom read as flat paper cut-outs with banded stripes across them, and
   pale low-res speckle; the green crystal spikes on the right look cleaner. Treat the plant textures (not only the
   shards) as part of the look: no banding, no visible low-res cut-outs, at the game camera.

## What is known

- B404 macalania-flora (`Runtime/Look/Flora/FloraMacalania.cs`, `Resources/FloraCrystal.shader`) cuts leaves, sprays,
  flowers, shards and motes from the room's own crystal textures, with a soft glow. Owner check 461.
- B531 flora-near-shrink changes how pieces leave near the camera; start from ffxu-dev after it lands.
- Design work: high aesthetic bar (owner, 12-17). Match the game's art direction for Macalania (pale, icy, softly lit
  crystal growing out of the ground and trees), not generic gems.

## Do

1. Three or four distinct looks, all in maca00 at the owner's camera plus mcfr00/mcfr03 at the game camera, same
   frames for each: e.g. fewer and larger clusters rooted in the ground with depth-faded translucency; frosted ice with
   a rim light and no speckle; the room's own crystal kept and only small accents added; the current look as baseline.
2. Put them on a choice gallery (choice-gallery skill, served at x-boss:10435, listed in
   `~/served-html/ffxu/galleries.html`) and let the lead hand the owner the link. Build the pick after the answer.
3. Fix the class: whatever changes applies to every room the Macalania biome covers (list them), with a census.

## Checks

- `tools/unity.sh check`; filtered EditMode (Flora|Foliage + `AllocationWindowsRuleTests|UiOrderTests`).
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/macalania-crystal-look`, developer saves only; sweep `7 15 27`;
  cost before/after (GPU and main thread).

## Owner rule

The Macalania additions are visual only (owner, 12-18): no colliders, no walk-mesh, camera-collision, map or
game-state change from any design.
