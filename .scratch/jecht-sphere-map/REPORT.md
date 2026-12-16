ready 93c2147af

Lane B436 jecht-sphere-map, branch `lane/jecht-sphere-map`, ffxu-dev merged in (to 3cbff2ae5, B457).

**Lua API number: 37.** B445 took 34, B422 took 35 and B457 save-editor-4 landed with 36 first, so
this lane uses 37 (`ModHost.Api37.cs`, `ModdingApi37Tests.cs`, gate `Api >= 37`).

## What changed
- Mod API 37, `ffxu.map_markers`: `set`, `list`, `remove`, `clear`. A marker has a room, a field
  position, an icon (star, or the game's own shapes), a label, a state (`active` or dimmed `done`)
  and `pinned`. Each mod sees its own; 16 per mod, 64 in all. Drawn on the minimap and the room map
  under the game's Markers setting; fog hides it like a chest. Documented in `docs/modding.md`.
- `ffxu.jecht_spheres.here()` and `.progress()` over a new native reader. Positions come from each
  room's event script.
- Census: 9 spheres are type-1 workers placing the memory-sphere model; the tenth (S.S. Winno) has
  no flag or placement, so the count is n/9.
- Bundled mod Jecht Spheres, on by default. Settings › Mods › Collected spheres: Dimmed or Hidden.

## Found live, fixed
The minimap showed `0 mod marker(s)`: an unpinned marker beyond its round edge is not drawn.
Uncollected spheres are now pinned to the rim, as a chest is; a taken one is not.

## Tests (93c2147af's tree, before its commit)
- Native: clippy clean, `test linux jecht` 5 passed.
- `tools/unity.sh check` and `build linux64`: ok.
- Brief's EditMode filter: 569 total, 566 passed, 0 failed, 3 skipped; 9 `Api37*` tests.

## Live (x-left, developer save 91 only, `--mods`)
- Collected: save 91, room 244 Gagazet - Mountain Trail, both looks PASS; 0 mod markers on the
  minimap, as designed (taken: dimmed, unpinned, far off).
- Uncollected: save 91 + `--map-jump=235,0`, Moonflow - South Wharf, both looks PASS, 1 mod marker.
- Stills for the lead (not read by me): `.scratch/jecht-sphere-map/stills/{c37-rem,c37-cla,u37-cla,u37-rem}/`.

## Follow-ups
- B400 can share the flag read: `progress()`'s mask and the census table in `docs/modding.md`.
  `0xa92` is Cid's ship flag, not a sphere's.
- "Region count": the label's overall count (`Jecht Sphere n/9`).
- Automated runs need `--mods`. No developer save stands in a sphere room, so the uncollected case
  needs the jump; `--map-jump=17,0` lands broken.
- `ModdingApi37Tests.cs` has 40 lines over 120 characters.
- Two flakes, clean when rerun alone: a `unity.sh check` (licence token), a live run after a sync
  (minimap never showed).
