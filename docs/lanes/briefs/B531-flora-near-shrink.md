# B531 flora-near-shrink: flora never visibly shrinks as the camera comes close

Owner reports, build 235, Remastered, Lake Macalania Agency Front (`maca00`), Free camera, ×2. Read only their text,
screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-18b/reports/2026-12-18_0049_maca00/`: "Some of these crystals shrink when I get closer,
   which looks weird and i think is wrong."
2. `..._0049_maca00_2/`: "some down the bottom middle 1/3 of the screen are shrinking"
3. `..._0049_maca00_3/`: "and even more"; `..._0049_maca00_4/`: "and more shrinking"
4. `..._0049_maca00_5/`: "and now that rock is basically bare."
   The five shots step the Free camera closer along one line (camera x 364.9 → 302.0, same turn). Compare `_2` and
   `_5`: the crystal clusters on the rock left of the path and the ridge on the right lose most pieces.
5. `..._0046_maca00/` asks two questions to answer in the report, not to fix blindly: "I thought the ice of the lake
   had a big hole in it? it did recently I'm pretty sure. Does the extra scenery change the map at all or anything
   like that?"

## What is known

- The shrink is on purpose today. `Runtime/Look/Flora/Resources/FloraCrystal.shader` (B404 macalania-flora,
  lines ~60-78): each rooted piece scales to 0 once its size on screen (`FloraViewShare`) passes 12-24% of the view
  height, and motes shrink inside 30-80 m. `Runtime/Look/Foliage/Foliage.hlsl` has the same `FloraViewShare` fade for
  the other flora layers (`FLORA_VIEW_FULL`/`FLORA_VIEW_GONE`), so the class is every flora layer, not only crystals.
  `_FloraViewFadeOff` (`FoliageRuntime.cs`) turns it off.
- That fade was added so nothing stands in front of the path or the lens. Scaling to nothing while the player watches
  reads as a bug; the owner says so.
- Flora has no colliders (`Runtime/Look/Flora/`, `Foliage/`; the third-person camera's `RoomColliders` are the room's
  own triangles), so the extra scenery should not change walking or the game's map. Check this and say so.
- Lanes: B404 macalania-flora, R9 flora, B141 foliage-distance, B100/R12 Kilika flora.

## Do

1. Fix the class: no flora layer may visibly scale down as the camera approaches. Keep the path and lens clear by
   **placement** (the bake already knows the walk path and the room's camera path; exclude pieces that would block
   the view from the cameras the room actually uses) and, for Free/Third cameras that go anywhere, a short dithered
   fade (screen-door, a few frames, no size change) only for a piece that would cover the near plane. Pieces never
   pop or shrink on screen.
2. A test that fails first: a piece's drawn scale is constant across camera distance (shader maths mirrored in C#,
   as the existing flora tests do), and the per-layer near-fade is alpha/dither only.
3. Answer the owner's two questions in REPORT.md with pictures: maca00 Remastered vs Classic (F7) from the owner's
   0046 camera. Is anything of the lake missing or different in Remastered (a hole in the ice, water where the game
   has ice)? Does any FFXU layer change collision, walk mesh or the map? If something is missing, name the layer
   and fix it if small; otherwise write a follow-up.
4. Owner rule (12-18): the Macalania additions are visual only. No added piece may collide, block a walk, change
   the walk mesh, the camera's collision, the game's map or NavMap, or any game state. Add a test that pins this
   (flora and crystal objects carry no colliders and are on no physics layer the cameras or click-to-move use).

## Checks

- `tools/unity.sh check`; `python3 -I tools/check-test-filter.py`, then `tools/unity.sh test EditMode` with the
  filter it accepts (Flora|Foliage plus `AllocationWindowsRuleTests|UiOrderTests`).
- Live pictures with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/flora-near-shrink`, developer saves only: a Free-camera
  dolly in maca00 matching the owner's five steps (before/after strips; the rock keeps its crystals), mcfr00, and a
  Kilika/Besaid room for the other flora layers. Sweep `7 15 27`. GPU and main-thread cost before/after.
- The lead looks at the pictures: list them in REPORT.md.

## Not this lane

- The crystals' look itself (owner: "I'm not sure I like the look of these crystals") is B532 macalania-crystal-look,
  which starts after this lands.
