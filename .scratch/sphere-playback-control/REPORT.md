# B444 sphere-playback-control: REPORT

## What changed and why
Yuna's sphere (`is/isho0000`, mihn01) plays through a hidden walker, lifted 50 units, with the game's menu off and control on. FFXU read this as the field: the player steered the walker and the rail camera with it.

New `Runtime/SceneHold.cs` holds a scene when all of these are true:
- control is on;
- no battle, room change or game menu;
- save availability is 2;
- no leader has been drawn for 10 updates in a row this room;
- all of the above for 30 updates.

While held, `PlayerControl` is false to cameras, viewport, click-to-move, map, CutsceneSkip, bug reports and Lua. Directions are suppressed and the game's camera takes over.

Live, the game drew the walker on the room's first frame, which latched "leader seen". The 10-update rule (779f2afd5) fixes that.

## Tests (red, then green)
- `xml/red.xml`: 3/7 failed with no rule.
- `xml/red2.xml`: the first-frame-draw test failed on the old latch (10/11).
- `xml/green2.xml`: the brief's filter plus CutsceneSkip, MapView and BugReport, 551/551.
- `xml/full.xml`: full EditMode, 0 failed.

## Live evidence (x-boss headless, devsave 93, warp 381)
- Before (`20261216-132256`): never held; 247 probe lines read "control True".
- After (`20261216-152542-3077829`, PASS):
  - "scene hold: on at map 381" about 30 updates in;
  - no "off" line through the 150 s watch (updates 53 to 4533);
  - mtgz06 never held.
- `live-fix/` holds stills (the game's rail camera on Wakka and Yuna) and a 600-frame clip. The clip came out upside down; `sphere-playback-upright.mp4` is flipped.
- Cost: one actor pass per update, 0 allocations.

## Census (owner snapshots)
- 13 frames have control on and no leader: 12 with the main menu open, 1 the sphere.
- Held before: 0/13. Held after: 1/13 (the sphere), and 0 of 147 field frames.

## Lua
Lua `control` and its event follow the hold. The rule stays in C# because GameHost needs it before input is read.

## Follow-ups
- The other sphere scripts turn control off and don't lift a walker. Not checked live.
- Watch clips come out flipped vertically (clip tool).

## Owner check
Watch Yuna's sphere at the Mi'ihen agency:
- WASD and clicks do nothing;
- the game's camera frames the scene;
- the minimap stays off;
- a bug report says cutscene;
- walking in the field afterwards works.
