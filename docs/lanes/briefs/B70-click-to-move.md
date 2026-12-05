# Lane B70 `click-to-move`: click or tap to walk, click a person or thing to talk to it

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An agy lane.

## Why

REQUIREMENTS.md: "Full mouse (and tap) support". The design's section 8.4
(`docs/superpowers/specs/2026-12-03-ffx-unity-design.md`): "In the field: click/tap to move (a path over the walk
mesh, A* plus funnel over its triangles and links, fed as stick input toward the next corner; any key or stick input
cancels), click to talk or examine the target under the cursor." Menus, battle commands, targets and the room map are
already clickable. Walking in the field is not, so a mouse-only player can't play yet.

## What is known (read it first)

- **The walk mesh is already in Unity.** `Runtime/Map/MapData.cs`: `WalkMesh` (field space, seven words a triangle:
  three vertices, three neighbours, the kind; `Blocked()` for kinds 1 and 14), and `MapRoute.Find(mesh, from, to)`,
  a breadth-first way through edge middles that the self-tests use to walk the player to a door. `WalkGeometry`
  (`Runtime/Map/WalkGeometry.cs`) builds the floor in Unity space, with a floor field (distance to the walkable floor
  and its height per texel) that the cameras already use. `MapView` has the player's position (`PlayerAt`) and the
  room's data (`RoomData`).
- **How the self-tests steer.** `PopInTest.Steer` / `MapSelfTest.WalkNear`: arrows held through `game.ScanInput`,
  picked by the direction against the game camera's forward and right (`StateView3D.ClassicCamera`), with a
  stuck-and-dodge rule. That works but is 8-way and keyboard-only. For a player, feed the **left stick** instead (an
  analog direction, so the walk is smooth), through `GameInput` (`Runtime/GameInput.cs`): add one seam there for a
  synthetic stick that the real pads' state is merged with (a real stick or key press wins and cancels the walk).
  B26's `GameInput.Turn` shows where the stick is turned for the camera modes; the walk must work in Game, Third and
  First person (the direction is the walk's, the turn applied after).
- **The mouse already reaches the game** (`GameInput.MousePoll`: motion, wheel, buttons). Find out what the game
  itself does with a left click in the field (likely nothing, or Confirm); a click that FFXU takes for a walk must not
  also reach the game as a press.
- **Who owns the pointer.** FFXU's menus, the PC menu, the battle UI, the room map, the debug launcher and the
  operations menu all take clicks. A field click walks only when no FFXU or game window is open, the player has
  control (`World.PlayerControl`), no message window is up, and no camera mode holds the mouse (Free; Third/First while
  the mouse is locked for looking). Find how the existing views claim the pointer (e.g. `GameHost.Capture`,
  `PcMenuRouting`) and use the same gate.

## What to build

1. **A walk to a clicked point.** Left click (or a tap, one finger, short) on the floor: cast the pointer's ray
   against the walk mesh's open triangles (the floor in Unity space; the nearest hit), find a path (A* over the
   triangles with the funnel or string-pull for corners, so the walk takes straight lines, not edge middles), and feed
   the left stick toward the next corner each frame until the player is there (within a small radius), stuck (no
   progress for about 1 s: stop, don't dodge forever), or cancelled (any key, stick, pad button, another click, a
   menu opening, the player losing control, a room change). A click on blocked floor or off the mesh walks to the
   nearest open point if it is close, else does nothing.
2. **A marker.** A small ring where the walk is going (both looks; Classic: a plain, game-like marker), gone on
   arrival or cancel. A held click (drag) keeps re-aiming at the pointer, like a "follow the mouse" walk.
3. **Click to talk or examine.** Hovering an NPC, a chest, a save sphere or another thing the player can talk to
   (whatever the game's own "talk" check would pick at that spot; `docs/formats/` and ffx-rust's field docs say how
   the game picks a talk target) shows a pointer change or a small outline. A click walks into talk range, turns to
   face it, and presses Confirm once. If the game's own check would pick something else from there, say so in the
   report rather than forcing it.
4. **A setting**, Settings › Controls › "Click to move" (on by default), and its row in the Controls list (B54's
   `controls-extra` shows how FFXU's own controls are listed).
5. **Docs.** A README in the new folder and a short section in `docs/controls.md` (or wherever B54 put the controls
   page's doc).

## Checks

- EditMode tests: the path (a recorded walk mesh from a test fixture, or a small synthetic one: a corridor, an L
  turn, a blocked middle; the funnel takes the corner, never crosses a blocked triangle), the ray hit, the stick
  direction from a corner and the camera turn, cancel rules.
- A self-test `--selftest-click-move --devsave=7 --assume-focus`: clicks a far point on Besaid's floor (through the
  same pointer code a real click takes), walks there, checks arrival; clicks a point behind a wall and checks the walk
  goes round; presses a key mid-walk and checks it stops; clicks an NPC and checks a talk starts. A picture each step,
  and a 60 fps clip of one walk on x-left (`--clip`). Then the same on save 18 (Kilika woods) and one 2D room (a save
  in a pre-rendered room, e.g. Luca or the Al Bhed ship) where the camera looks down at a slant.
- Game, Third and First person (in First person the click is on the screen's centre ray or not offered: decide and
  say which).
- Cost: nothing per frame when no walk is running and the pointer doesn't move (no allocation, no ray cast); with a
  walk, main-thread work per frame (work minus waits, mean and p95; RULES' frame-time rule).
- `tools/unity.sh check`, `tools/unity.sh test` (0 failed), `python3 -I tools/check-privacy.py`.
- The sweep (`tools/xleft.sh sweep 7 15 27`) stays exact (the walk never runs unless clicked).

## Files you own

- A new `Runtime/Field/ClickToMove/` folder (or `Runtime/Map/` additions if the path code belongs beside
  `MapRoute`), its tests, its README.
- One seam in `Runtime/GameInput.cs` (the synthetic stick and the click take-over), kept small.
- The settings row and its Controls list entry.

Other lanes now: live-look (B67; `GameSettings`, every remaster feature: add your setting in its own place and keep
both sides on a merge), hidden-power (B69; native frame pacing, `BackgroundPower.cs`), atel-view (B68;
`Runtime/Debug/AtelView/`), room-warp (B66, review; `Runtime/Debug/RoomGraph/`), falling-water (R10;
`Runtime/Look/FallingWater/`). If you need a hook in their files, say so instead of editing them.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES). Developer saves only; never an owner save. Nothing of the game in the
repository: no walk-mesh dumps in tests (build test meshes in code, or read the developer save's room at run time as
other tests do).

## When done

Write `.scratch/click-to-move/REPORT.md` in the worktree: how a click becomes a walk (ray, path, stick), what the game
does with a field click and how FFXU keeps it from the game, the pictures and the clip, the self-test runs on each
save, the camera modes, the cost numbers, the checks with their numbers, and what is left (tap gestures beyond one
finger, pad-cursor walking). Commit on `lane/click-to-move`.
