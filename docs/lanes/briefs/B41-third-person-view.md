# Lane B41 `third-person-view`: a nearer third-person camera, see-through scenery, keys for choices

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, player runs
only through `tools/xleft.sh`, commit messages without attribution lines). Words like "configurable" are defined in
`GLOSSARY.md`.

## Why

The owner, 2026-12-05 evening, playing the progress builds:
- "the 3rd person camera, before i said multiply the distance by 3, but i think that was a mistake and we should now
  divide by 3. it's very far away a lot of the time. but it is useful sometimes so we should let the third-person
  distance option go up to like 10x."
- "3rd person camera colliding with geometry is also pretty annoying btw, like it is quite distracting. perhaps we
  can instead do something like the minimap where we either don't see back faces or when objects are in the way they
  go mostly transparent so you can easily see through them."
- "when in 3rd/1st person camera, we might get text menus to make a choice from (eg whether to skip cloister of
  trials, or answering a question in conversation dialog). Pressing tab should unlock the mouse so it can be used to
  click on an option."
- "in 3rd/1st person camera, can you make 'e' trigger the normal confirm ('c' default) action please? 'q' can map to
  'x' (cancel), and 'r' to triangle ('v' defualt)."

## What FFXU does now (read it first)

`Runtime/Cameras/CameraModes.cs` (lanes B26 ops-cameras, B31, B35; the owner-bug fix cb3f812):
- **Distance:** `ThirdBoomHeights = 9.6f` leader heights at zoom 1 (was 3.2; cb3f812 tripled it).
  `MinZoom = .45f, MaxZoom = 2.6f`. The operations menu's Camera section has the row "Third-person distance"
  (`OperationRows.Number`, step .15). The wheel zooms by ×0.88 / ×1.14 (`Third`, about line 464).
- **Collision:** `Third` (about line 459) pulls the boom in at the walk mesh's floor edge when
  `StopAtFloorEdge` is on (off by default), and always in front of the room's own scenery: `RoomColliders.cs` builds
  MeshColliders on layer 30 from the room's triangles, and `_room.Reach` casts along the boom. Pulled in at once, let
  out slowly. `SceneryInTheWay` serves the self-check.
- **The minimap** (`Runtime/Map/Resources/MapSurface.shader`, `MapRenderer.cs`) fades what's above the floor and away
  from it (`_MapFade`), and keeps each material's own culling (`_Cull`).
- **The cursor:** `Lock(bool)` locks it while an own mode has the input (`LateUpdate`: focused, not captured, no
  operations menu, no pause screen, no name entry, no room map). Locked, the mouse turns the view (`Look`).
- **Choice windows:** the game's choices are drawn by `Runtime/UI/MessageView.cs` (`Choices`, a `MenuList` that
  drives the game while it holds the window open on its choice, lane B29). The cloister skip's offer is
  `Runtime/UI/Cloister/CloisterView.cs`, which takes clicks (`PointerOverPanel`).
- **Keys:** `Runtime/GameInput.cs` sends the player's keys to the game by scan code (`ScanCode.cs`; Tab is 0x0f).
  `OwnKey` lists FFXU's own keys. WASD already walks in Third and First (`WasdArrows`). Free mode uses Q and E for
  down and up (`Free`), and must keep them.

## What to do

One commit each; stop after any step if the next turns out large, and say so in the report.

1. **Distance.**
   - `ThirdBoomHeights` back to 3.2 (a third of now).
   - The distance option goes up to 10×: `MaxZoom` 10, and a step that suits 0.45 to 10, for example one that grows
     with the value. The wheel reaches it too.
2. **See through scenery instead of pulling the camera in.**
   - Scenery between the camera and the leader goes mostly see-through (about 20 to 30% left, soft edges), so the
     leader is always seen. Ideas, pick what reads best and say why:
     - a screen-door (dithered) fade in the room's shaders inside a capsule from the camera to the leader's chest
       (no sorting trouble, depth still written);
     - back faces of the room's shell not drawn from outside, as the minimap's materials keep their culling;
     - a fade per renderer hit by casts from the camera to the leader.
   - The camera no longer jumps in at scenery. It still keeps out of the floor below it (the walk mesh), so it never
     looks up from under the ground.
   - Keep the pull-in as a choice in the operations menu's Camera section ("Scenery in the way: see through / pull
     the camera in"), see-through by default.
   - Both looks (Classic and Remastered). Characters and NPCs in the way fade the same way, or say why not.
   - Cost: measure it on the test box (budgets are guides, RULES).
3. **Tab locks you into your camera** (replaces "Tab frees the mouse"; owner, 2026-12-05 evening: "in 1st person
   mode, we should let tab toggle locking us to 1st person and not use the scene camera. Maybe we can make this a
   toggle for both 1st and 3rd person in this way: if there is a reason to control the camera (cutscene camera) or
   unlock the mouse (like an input dialog) then we do, that would be with lock off, and tab toggles lock so that it
   locks you in to the camera."). One toggle, for Third and First person:
   - **Lock off (the default, as now):** the game's camera takes over when the scene wants it (a cutscene or talk,
     `!PlayerControl`: `CameraMath.Effective`), and the cursor is freed whenever there's something to click: a
     choice window (`MessageView.Choices`), the cloister skip's offer, any input dialog. It locks again when that
     closes. So with lock off a choice is clicked without pressing anything.
   - **Lock on (Tab):** you stay in your own camera through cutscenes and talks, and the cursor stays locked (keys
     and E/Q answer choices). Only what can't be drawn from your camera still wins: a battle, a movie, a full-screen
     menu, a 2D room, a room change, no leader. Say in the report which reasons you kept and why.
   - Tab again turns it off. A short line says which ("Camera locked: Tab to let scenes take over" / "Camera follows
     scenes: Tab to lock"), and the operations menu's Camera section shows it as a row too.
   - Check whether the game itself uses Tab (its key table); in Third and First Tab becomes FFXU's.
   - Pure rules in `CameraMath` with tests (which reasons win with lock on and off; when the cursor is free).
4. **E, Q and R** in Third and First person only:
   - E presses the game's confirm (whatever key the player bound to it; C by default);
   - Q presses cancel (X by default);
   - R presses triangle, the menu button (V by default).
   - Read the bindings from where `GameInput` and `ButtonGlyphs` already read them, so a rebound key still works.
   - Find what E, Q and R do in the game's default table; if the game uses any of them, say so in the report.
   - The operations menu's hint for Third and First names the new keys.
   - Free keeps Q/E for down and up. Game mode is untouched.

5. **The wheel sets Free's field of view** (owner, 2026-12-05 evening: "in freecam, scrolling should change FoV
   (otherwise it's just stuck on whatever it already was)"). Free mode starts at the game camera's field of view
   (`_freeFov`, taken in `LateUpdate`) and nothing changes it. In Free, the wheel narrows or widens it smoothly, for
   example 20° to 100°; the operations menu's Camera section shows it as a row ("Free camera field of view") that sets
   it too. Entering Free again starts from the game's view as now.

## Checks

- The 3-save sweep (7, 15, 27) stays exact at ×1 (Game mode, nothing changes).
- `--selftest-ops-cameras` passes; give it a stage for each new thing (see-through: the leader's chest is seen from a
  camera behind a wall; Tab: lock on keeps the mode through a talk, lock off gives way and frees the cursor at a choice; E/Q/R: a press reaches the game as confirm, cancel and
  triangle). It stops in about 5 s when stuck (RULES).
- Live, developer save 7 (Besaid beach) and save 8 (the village, huts and the temple): pictures in Third person
  behind a hut wall and a palm, both looks, and a 60 fps clip of walking through the village with scenery passing
  between camera and leader. A talk with a choice answered with the mouse (lock off) and with E (lock on); the cloister skip's offer counts.
- Gates:
  - `tools/unity.sh check`;
  - `tools/unity.sh test` (EditMode, 0 failed);
  - native tests and clippy if native changed, and the plug-in's export count in the report.

## Files you own

- In `Runtime/Cameras/CameraModes.cs` and `CameraMath.cs`: the zoom constants and row, `Third`, `Lock`, the Tab camera lock and its give-way rule (`Effective`), the Camera
  section's new row. `Runtime/Cameras/RoomColliders.cs`.
- In `Runtime/GameInput.cs`: the E/Q/R aliases and Tab in own modes.
- A see-through shader include (new file under `Runtime/Shaders/` or `Runtime/Cameras/`) and the smallest hook in
  each room shader that needs it.
- Your tests and self-test stages.

Other lanes now, don't edit their parts:
- **first-person-turn (B39)** also works in `CameraModes.cs` (`First`, the turn) and the turn bits of
  `GameInput.cs` (`Turn`). Keep to your functions; merge `ffxu-dev` when B39 lands and resolve any overlap in its
  favour for the turn.
- **shadows (R7)** edits the room and character shaders (`ClassicMap.shader`, `ClassicSurface.hlsl`,
  `ClassicCharacter.shader`, `ClassicCloth.shader`). Keep your shader change to an include plus one call per pass, so
  a merge stays small.
- **resume-control (B42):** focus, holds and input after a load (`GameHost.cs`, possibly `GameInput.cs`).
- **always-1x (B43):** texture and light animations.
- foliage: `Runtime/Look/Foliage/`; rikku-goggles: `HiddenParts.cs` and character materials; ctb-portraits: battle
  avatars; cloister-all: the cloister code; the Kiro sphere-grid job.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Commit on `lane/third-person-view`, then message the lead "ready third-person-view <sha>" with:
- what the distance, the see-through, Tab and E/Q/R do now, and what you chose where the brief gave a choice;
- what E, Q, R and Tab did in the game before;
- the cost;
- the pictures and the clip (paths);
- the checks with their numbers.
