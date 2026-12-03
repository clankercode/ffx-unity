# Lane B12 `map`: the minimap and the room map, rebuilt

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- `docs/superpowers/specs/2026-12-03-ffx-unity-design.md` (sections 2a, 7.4, 8, 8.4, 10.2, 12);
- `native/include/ffx_unity_classic.h` (`ffxu_classic_map_game_data`: walk meshes, entrances, events, map files);
- `Runtime/StateView3D.cs` (the classic map and actors in Unity) and `Runtime/MapPrefetch.cs`;
- ffx-rust's `docs/formats/field.md` ("Minimap mesh", the guide map `Yn_GuideMapSetMapNo`, world units per
  minimap), `docs/renderer.md` ("Minimap") and `docs/formats/ui-draw.md` (the `fw1-a` minimap draws: panel, grid,
  player, save-sphere markers).

Write in English.

## Why

The owner, 2026-12-03:
> "I'd like to completely rebuild and redesign that section. Like the ps2 was graphically limited but we're not.
> Why don't we show a proper 3d render? Or anything more useful and creative ... Pressing 'm' can open a map for
> that room (and if the minimap is visible, then it can like scale the minimap up and bring it into primary view
> or something cool like that)."

The game's minimap is a flat mesh of the walkable floor, drawn top-down with a grid and two kinds of marker: the
player and save spheres. We don't port it. We replace it.

## Goal

A minimap that is beautiful and useful at a glance, and a room map (`M`) that grows out of it.

## Scope

1. **The minimap (corner, compact).**
   - **A live 3D render of the area,** viewed from an angled camera above the player, oriented with the camera
     heading or north-up (a setting). Show the walkable floor clearly, plus a simplified, stylised version of the
     surroundings (darkened, desaturated or with edge lines), so the shape reads instantly. Two ways to build it:
     - render the real classic map with a top-down orthographic or perspective camera into a small render texture,
       with a stylising pass (the real geometry, simplified look);
     - build a mesh from the walk mesh (`walkMeshes`, field space), extruded with soft edges, plus the map's
       silhouette.

     Choose what looks best and stays cheap. Probably a blend: the real map, darkened and outlined, with the walk
     mesh highlighted on top.
   - **2D rooms (146 maps):** use the walk mesh shape, plus the painting's own colours sampled at run time if that
     helps. Never ship anything from the game.
   - **Markers (real data only, nothing guessed):**
     - the player, with facing;
     - the party and NPCs (the snapshot's actors);
     - save spheres;
     - exits and entrances, from the map's `entrances` and events, labelled with the destination's name where the
       game has it;
     - treasure chests, if they can be read reliably from the map's events or objects (opened versus unopened from
       the save flags only if reliable);
     - the current objective's direction, if the game has it (the guide map's data).
   - **Fog of war:** none. FFX shows the whole room.
2. **The room map (`M`).**
   - Pressing `M` (and a pad button, the minimap's own) expands the minimap smoothly into a large centred view:
     the same live 3D scene, with the camera pulling out to frame the whole room (an animated ease of at most
     about 350 ms).
   - **In the room map, the player can:**
     - orbit and zoom (mouse drag and wheel, the pad's right stick, pinch on touch);
     - read the labels of exits and places;
     - see where they are.
   - `M` again, Esc or Back shrinks it back.
   - **Pause:**
     - the game holds while the room map is open, through N1's pause (`ffxu_set_paused`), as the Esc menu does;
     - `M` must not reach the game: add `Key.M` to `GameInput.OwnKey`, with a small named hunk, and check first that
       the game binds nothing to M;
     - lane B7's Esc menu owns the pause while it's open; coordinate through the lead so the two never fight.
   - **Later (not now):** a world map built from the room graph (design 10.2). Design the room map so a world
     layer can be added.
3. **Settings** (lane B7's Interface page; add keys to `UserSettings`): minimap on or off, size, opacity, rotation
   (heading-up or north-up), and markers on or off.
4. **Placement:** inside the UI safe area from lane B11 (`viewport`) once it lands. Until then use a corner
   container that B11 can move. Hide the minimap where the game hides its own (battles, cutscenes, menus, the
   game's minimap-off flag).

## Performance

- The minimap stays under 0.4 ms of GPU at 1080p. Re-render it at a lower rate (15-30 Hz) for the static parts, or
  use layers. The player marker stays at the full rate.
- The room map stays under 1 ms while open.
- No allocation per frame.
- Measure on the real GPU, on the isolation skill's Agent desktop.

## Checks

- EditMode tests: walk-mesh decoding into a mesh, marker placement (field to world space), and the open and close
  state.
- **Player pictures** in `.scratch/b12/` (`--language=en`):
  - the minimap at Besaid beach (`--devsave=7`), in a village and in a 2D room;
  - the room map open in each;
  - the open animation, as a contact sheet.
- **The visual-review-and-fix skill** until both of its reviews pass. The bar is "showcase", not "works".
- Linux and Windows builds. The privacy check passes. Nothing of the game in git.

## Files

You own `Runtime/UI/Map/` (or `Runtime/Map/`), its shaders and assets, and any native ABI file you need, with its
header block. You may make small, named changes in `GameInput.cs` (Key.M) and `UserSettings.cs` (your keys).
Report problems in other lanes' files instead of fixing them there.

Commit in your worktree, `lane(map): ...`. When a slice is green, ask the lead to land it. Report at most 400 words.
