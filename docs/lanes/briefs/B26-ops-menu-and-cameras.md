# Lane B26 `ops-cameras`: an operations debug menu (double `\`) and camera modes

Read `docs/lanes/RULES.md` first; its rules apply here.

## Why

The owner, 2026-12-05:
- "add feature: debug menu for operations: toggle with double `\` tap."
- "add feature: camera modes: free cam, 3rd person, 1st person. can go in debug menu."

## What exists today

- **F12, the developer tools.** `Runtime/Debug/StateOverlay.cs` draws the panel: the game state, the
  automation, Save now, autosave copies and Snapshot. Shift+F12 shows the compact state.
- **The Developer page.** `Runtime/DeveloperPage.cs` adds the Developer page to Settings in dev builds; each
  feature adds its rows with one call (`DeveloperPage.Toggle`, `Number`).
- **FFXU's own keys.** `GameInput.OwnKey` (`Runtime/GameInput.cs:62`) lists the keys the game never sees. `\` is
  not one of them: it is DIK 0x2b (`ScanCode.cs:22`), and the game may bind it.
- **The camera.** `StateView3D` (`Runtime/StateView3D.cs` ~140-180) sets the Unity camera from the game's camera
  every frame: position, rotation, field of view, far clip, and an off-centre frustum. B22 added a check-only
  `CloseUp` override (:82). Every camera mode builds on that seam.

## What to build (in this order; ask the lead to land each part when it's green)

1. **The operations menu.**
   - Two taps of `\` within about 350 ms open it, and two more close it. One tap reaches the game as before. If
     the game binds `\`, find out what it does, and say what you chose.
   - The menu is the home for operations, separate from F12's state view. F12 keeps working.
   - **First rows:**
     - the camera mode (part 2);
     - the game speed;
     - pause and step one update (the N1 seams);
     - Save now and Load;
     - map jump, if it's enabled;
     - toggles for the FPS HUD and the state overlay.
   - It draws over the game. It shows the mouse cursor while it's open and hides it when it closes, as F12 does.
   - The arrow keys and Enter are the menu's while it's open, and the game doesn't see them.
   - It has the same look as the PC menu: FFXU's own UI, no Iggy.
   - **Every build gets it, not only dev builds.** Players who never tap `\` twice never see it.
   - New operations add a row with one call, the same pattern as `DeveloperPage`.
2. **Camera modes:** Game (the default, as today), Free, Third person and First person.
   - **Free:**
     - The camera leaves the game's view and the game is paused, using the N1 seams.
     - Move with WASD, Q/E for down and up, and the mouse to look; Shift goes faster.
     - On a gamepad, the left stick moves, the right stick looks, and the triggers go down and up.
     - The game sees none of those keys or sticks while free cam is on.
     - Leaving Free puts the game camera back, at the game's state when the pause began.
   - **Third person:** a camera behind and above the party leader, which follows them with smoothing and sits
     clear of walls.
     - The right stick or the mouse orbits it, and the wheel zooms.
     - The game keeps running. Movement must stay usable: the game steers by its own camera, so the player's stick
       and arrow keys must be turned into the new camera's frame before they reach the game. Do that in the
       Unity-side input, without patching the game.
     - Measure that walking forward walks away from the camera.
   - **First person:** at the leader's eye height, following their head bone or a fixed offset from it. The
     leader's own model is hidden while the mode is on, and the same input turning applies.
   - **The game's camera wins** during cutscenes, battles, movies and menus. If the game takes over the camera,
     the mode suspends to Game, and comes back when the game hands control back. Free stays as asked, since the
     game is paused anyway.
   - **Remembered:** the last mode is kept for the session, not across launches, so a player can't get stuck in a
     mode.

## Checks

- **A self-check for each mode:**
  - the double tap opens and closes the menu;
  - a single tap still reaches the game;
  - Free moves the camera while the game's update count stays fixed;
  - Third and First person follow the leader within a set distance as it walks;
  - in Third and First person, forward input walks away from the camera, measured by the leader's position;
  - entering a battle suspends to Game and leaving it returns.

  Each self-check fails in about 5 s when stuck (RULES).
- **EditMode tests:** the double-tap timing, the input turning, the camera's collision clamp and the suspend rules.
- **A 60 fps clip** of each mode on a developer save: save 7 on Besaid, or another open map.
- **Cost:** the modes add under 0.1 ms a frame.
- **x-left runs** with their GPU lines (the shared lock by default). No sweep: the default Game mode changes
  nothing. Prove that with a sweep of three saves.
- **Gates:** native tests, clippy, EditMode tests, the Unity check, a Linux build and the privacy check.

## Files

- **You own:**
  - a new `Runtime/Operations/` folder for the menu and its row API;
  - a new `Runtime/Cameras/` folder for the modes;
  - your self-checks and tests.
- **Small, named changes allowed in:**
  - `StateView3D.cs`: one seam, so a mode can replace the game's camera pose and projection;
  - `GameInput.cs`: `\` and the menu keys while it's open, the free-cam keys, and the input turning;
  - `UI/CursorPolicy`.
- **Coordinate:** `audio-buses` (B24) and `screen-passes` (B23) are running. Neither touches these files. The
  shatter pass copies the field picture, so a free camera is fine for it.

Commit in your worktree as `lane(ops-cameras): ...`. Before "ready", run a review-and-fix pass with an independent
Opus reviewer at effort high or medium (never xhigh). Report only at milestones, in at most 400 words.
