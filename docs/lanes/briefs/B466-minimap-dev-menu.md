# B466 minimap-dev-menu: a developer menu inside the room map, first tool a drag-and-drop teleporter

Owner request, 2026-12-16: "when the minimap is big, [~] keypress doesn't trigger the normal dev menu. Let's take
advantage of this to introduce a minimap dev menu. It should be integrated with the minimap, with a design quality
meeting or exceeding the existing quality set by the minimap. It must be sleek, well animated, and easy to use. The
first tool that we should include is a tool to let you pick up the player's icon and drop it somewhere else on the
minimap. Basically an easy to use precision teleporter that is drag-and-drop + easily toggled. We should have a toggle
switch to enable/disable this functionality. Pressing [~] while the minimap dev menu is open should close it. So [~]
toggles it, but the menu must be nicely animated."

Then: "Astra is welcome to add any other tools that it thinks would be useful to this minimap dev panel."

## What is known

- **The room map** ("the minimap when big") is `unity/FFXUnity/Assets/FFXU/Runtime/Map/MapView.cs` (lane B12; read
  `Map/README.md` first). `M`, a left click on the minimap or the pad's right stick grows the corner minimap into a
  centred panel. It holds the game, has a title, a legend, a compass, a "game held" badge, orbit/zoom/pan, a scene
  blur behind it (`MapBackdrop`, B96), and close on `M`/Esc/Backspace/`X`/B/Start or a click outside. Its input is
  `ReadInput` → `Decide` (about line 980); `MapView.Active` is true while it is up or holding the closing keys.
- **Why [~] does nothing there:** `Debug/Launcher/DebugLauncher.cs` (about line 100) opens the debug launcher only if
  `MayOpen(..., RoomMap.MapView.Active, ...)` allows it, and the room map refuses. `~` is `FfxuAction.DebugLauncher`,
  fixed and withheld from the game (`FfxuKeys.cs:108`). The room map must take `~` while it is up (`FfxuKeys.Pressed`
  plus the room map's own capture), and the launcher must still never open over it.
- **Markers:** `Map/MapMarkers.cs` (`MarkerKind.Player` is the gold arrow), `GameMarkers` in `MapView.cs` (about
  line 1186). The map already maps screen points to the room: `MinimapTarget`, `Picture`, `MapCamera.cs` and
  `WalkGeometry.cs` (walk mesh). Mouse picking on the map is already there for orbit/pan/clicks (`minimap-mouse` lane,
  owner check 363).
- **Moving the player:** find the cleanest existing seam rather than writing raw memory. Read lane B70 click-to-move
  (owner check 72: the player walks to a clicked point; it knows walk-mesh triangles), lane B66 room-warp (owner check
  66: `map_jump` re-enters rooms), `GameStateView.cs` (the actor/position snapshot) and the native core
  (`native/ffx-unity-core`) for an actor position write. If a native op is needed, add it with native tests. The
  teleport must put the player on the walk mesh (snap to the nearest walkable triangle, with its height), set the
  game's own position fields the way the game does (the actor's position and its walk-mesh triangle index, so the
  next step walks from there), and leave the camera and party followers sane.
- **Developer only:** the debug launcher, F12 panel and editors are developer tools (`BuildFlavor.IsDev`). This menu is
  too: in a release player `~` stays as it is now (nothing). Say in the report how a release player is kept out.

## Do

1. **The menu.** `~` while the room map is open slides a dev menu into the room map's panel, for example as a slim
   side drawer or a docked card beside the legend. It should use the room map's own look (glass, type, colours, the
   corner radius and motion it already uses), with eased open and close animations (no snaps, about the room map's own
   timing). `~` again, Esc or a click on its close mark closes the menu only; the room map's own keys still close the
   map. The menu works with mouse, keyboard and pad (Up/Down/confirm; a pad button you choose and show).
2. **Tool 1: teleporter.** A toggle switch row "Drag to teleport" (off by default; remembered for the session or in
   settings, your choice, say which). While it is on:
   - hovering the player's arrow shows it can be picked up (cursor/halo); press and drag lifts it, and a ghost arrow
     and a target ring follow the pointer, snapped to the walk mesh. Places that are not walkable show as refused
     (red ring, and no drop);
   - releasing on a walkable point moves the player there, with a short confirmation flourish (the arrow settling and
     a toast or the ring pulsing), and the map's markers follow. Esc or right click during a drag cancels it;
   - orbit drags must not move the arrow, and with the switch off the arrow is never draggable;
   - give a keyboard/pad route too (for example: select "Place player", move a cursor with the stick or arrows,
     confirm);
   - for precision, show the target's room coordinates beside the ring while dragging, and allow a finer drag (for
     example Shift to slow the pointer, or a zoom on the target).
3. **More tools (your call, the owner invited them).** Add a few that are genuinely useful to a developer looking at a
   room and that fit the menu's design. Ideas only: toggle overlays (walk-mesh triangles, exit/trigger volumes,
   marker labels or IDs), copy the room or the player's coordinates, face the player a chosen way, jump the player to
   a chosen exit or save sphere. Every tool must be safe, refuse in battle/events, and be in the report with why.
4. **Safety.** The teleporter acts only in the field with the player in control, never in a battle, event, cutscene,
   movie, menu or room load. It cannot drop the player off the walk mesh or into another room. It writes nothing to a
   save on its own.
5. **Tests that fail first:** EditMode tests for the pure parts (the walk-mesh snap and refusal, the `~` routing
   while the room map is open versus closed, the menu's open/close state and animation progress, the toggle gating
   the drag). Native tests for any native op.
6. **Self-test:** a `--selftest-minimap-dev` (or similar) run that opens the room map, opens the menu with `~`, turns
   the switch on, drags the arrow to a walkable point, checks that the game's player position moved there, tries a
   non-walkable drop (refused), and closes the menu with `~` (the room map stays open).
7. **Pictures and a clip:** stills and a 60 fps clip of the menu opening and closing, a drag and drop, and a refused
   drop, at 1280×720 and 1920×1080. Look at them yourself and say what each shows.

## Checks

- `tools/unity.sh check`.
- `tools/unity.sh test EditMode "Map|Minimap|RoomMap|DebugLauncher|FfxuKeys|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|TextCoreTestFontsTests"`
  plus your new tests.
- Native (if touched): `tools/native.sh clippy`, build, install, test.
- Live on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/minimap-dev-menu`, developer saves only: the self-test
  in two different rooms (one small interior, one large outdoor), and the stills and clip above.
- Cost: with the menu closed, the room map and minimap cost nothing new (0 B a frame, no new per-frame work). Say what
  the open menu costs.

## Not this lane

- The debug launcher itself and the F12 panel. Don't move their tools here.
- Room-to-room warping (B66 has it).

Runner: gpt-6.3-astra (owner's pick, one-off, outside the agent caps).
