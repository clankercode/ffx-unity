# Lane R8 `underwater`: FFXU's own underwater look in Remastered

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). Read the design spec's sections
7.5 and 7.6 (`docs/superpowers/specs/2026-12-03-ffx-unity-design.md`): what ships and what never does.

## Why

The owner, 2026-12-05, from `docs/lanes/BACKLOG.md` ("Strip the underwater screen texture; FFXU's own underwater
effect instead"):
- The game lays a texture over the whole screen when you're underwater: in battles, in some cutscenes, and at Baaj
  with the Sahagin. In Remastered it goes.
- In its place, a modern underwater look of our own: caustics on the world, depth fog with colour falling off over
  distance, light shafts, drifting particles and a gentle refraction wobble.
- Classic keeps the game's overlay exactly as it is.
- This supersedes "The underwater battle overlay stutters at high fps".

The owner also asked that every 3D animation be smooth, never stepping at the game's 30 Hz. Anything you add must
move smoothly at 60+ fps and at every game speed.

## Test saves

- **The owner's save 30**, read-only at `.scratch/owner-2026-12-05/baaj-underwater/ffx_030-baaj-underwater`. It reaches
  the fish-men scene underwater in Baaj after a short walk forward. Hand it over with `--loadpack`, and never edit it.
  Copy it to your box folder with `cp -p` and `chmod a-w`, and delete the box copies after use. Don't read any other
  owner save.
- **The underwater battle:** `--selftest-fx-pyreflies --devsave=7` already finds Besaid's underwater fight (see
  `Runtime/Effects/Remaster/FxSelfTest.cs`; `FxSandbox.cs` names it as "the underwater fight's water").
- **Under water at Besaid:** the swim at the start of Besaid (developer save 7 and the rooms around it) and its seabed,
  which foliage (R6) already treats as under water.

## What FFXU does now (read it first)

- **The game's screen passes:** `Runtime/Effects/EffectRenderPasses.cs` draws the game's fade, distortion grid
  (`DistortionView.cs`) and colour filters as full-screen passes. Find which of these, or which effect draw
  (`EffectDrawView*`), is the underwater overlay: a texture, a distortion grid or a filter. Read the game's own state
  from the captured frame, never a guess from the picture.
- **Being under water:** foliage's `FoliageRuntime.WaterLevel` and `WaterArea` find a room's water surface and its
  extent. Reuse them, or move them somewhere shared, rather than writing a second finder. Find what the game itself
  says about being under water: a battle or map flag, the underwater swim's control mode, or the overlay itself.
- **The Remastered look:** `Runtime/Look/` (`LookPasses.cs`, `README.md`), `Caustics/` (`Caustics.hlsl` projects
  caustics onto surfaces), `CausticGlass/`, `MaskedBlur/`, `ScreenPasses/`. Build on these.
- **The map's surface shader:** `Runtime/Shaders/ClassicSurface.hlsl`. Shadows (R7, under review) and foliage (R6,
  landed da8a520) add receive and wind terms behind keywords; keep yours behind its own keyword too.

## What to do

Make one commit for each step. If the next step turns out large, stop after the current one and say so in the report.

1. **Investigate and write the plan.** Write a short tracked note, `Runtime/Look/Underwater/README.md` (no local
   paths). It covers:
   - what the game's overlay is, and how FFXU hides it in Remastered only;
   - how FFXU knows the camera, or the scene, is under water: battle, field and cutscene;
   - each part of the look and its cost target. The parts are:
     - caustics on the world (map and characters);
     - depth fog with colour falling off over distance;
     - light shafts from the surface;
     - drifting motes;
     - a refraction wobble;
   - what stays the game's: its own bubbles and effects draw on top as before.
   Send the lead a short progress note after this step.
2. **First slice: the Besaid underwater battle.** The overlay is gone in Remastered and replaced by the new look.
   Classic is unchanged.
   - Add a Settings › Graphics row "Underwater": Off (the game's overlay) or On (FFXU's look), default On in
     Remastered.
   - Add `--underwater=off|on` for before-and-after runs.
3. **Baaj with save 30.** The same look in the field and in the cutscene, with the falling rocks and the Sahagin.
   Check that the scene's effects still read, and that nothing steps at 30 Hz.
4. **Live on the test box.**
   - Before and after pictures in Remastered: the Besaid fight and Baaj.
   - Classic unchanged.
   - A 60 fps clip of each place.
   - The cost, Off against On: one exclusive run of at most 300 s, frame-time mean and p95.

## Checks

- The 3-save sweep (7, 15, 27) stays exact at ×1.
- Classic is unchanged.
- The cost is well inside the >100 fps budget on x-left. The budget is a guide; report the numbers.
- Gates: `tools/unity.sh check` and `tools/unity.sh test` (EditMode, 0 failed).
- Owner rule: a quick check is enough for small follow-ups, but this lane is a whole feature, so do the checks above.

## Files you own

- new files under `Runtime/Look/Underwater/`;
- the overlay's hide in Remastered, kept small, in `EffectRenderPasses.cs` or wherever the overlay turns out to be;
- an underwater term in the map and character shaders, behind a keyword that Classic compiles out;
- one Graphics setting row, your flag and your tests;
- moving the water finder out of `FoliageRuntime` into a shared place, if you need to.

Other lanes now:
- **shadows (R7, under review):** `ClassicSurface.hlsl` and `ClassicLibrary.cs`. Keep your lines separate.
- **upscalers (B45)** adds a Graphics row.
- **results-glass (B50, under review)** touches `PcMenuBackdrop` and the battle end.
- **third-person-view (B41, under review)** touches the camera.
- target-axes, sensor, tutorial-text and room-aspect are in battle UI, text and the 2D rooms.

Merge `ffxu-dev` before you start, and again before you say ready. Unity re-saves settings assets during checks;
restore them before committing (RULES). Run players only through `tools/xleft.sh`: x-left for pictures, clips and cost
(`--exclusive` for the cost, 300 s at most), and x-boss hidden runs (`--host x-boss run --headless`) for quick checks.

## When done

Commit on `lane/underwater`, then message the lead "ready underwater <sha>" with:
- the plan's choices;
- the before-and-after pictures and the clips (paths);
- the cost, Off against On;
- the checks with their numbers;
- what still reads wrong.

A review follows every lane (RULES). The lead starts it.
