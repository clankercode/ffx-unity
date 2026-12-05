# Lane R7 `shadows`: real-time shadows in the Remastered look

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test box through `tools/xleft.sh`, commit messages without attribution lines). Read the design spec's sections
7.5 and 7.6 (`docs/superpowers/specs/2026-12-03-ffx-unity-design.md`): what ships and what never does.

## Why

The owner, 2026-12-05: "add support for shadows." The entry in `docs/lanes/BACKLOG.md`:
- Real-time shadows in the Remastered look: the sun or the room's key light casting from characters, fiends and props
  onto the room and onto each other.
- Soft and stable, with no shimmer when the camera moves.
- A Settings › Graphics quality row (Off / Low / High).
- The classic maps carry no light rig of their own, so the light's direction comes from the room: its lighting, or a
  per-map choice.
- Classic keeps the game's blob shadows.
- Budget the cost against >100 fps on x-left.

## What FFXU does now (read it first)

- **Characters, fiends and props never cast or receive shadows:** `ClassicLibrary.cs` (about line 213) sets
  `shadowCastingMode = Off` and `receiveShadows = false` on every renderer.
- **The map:** drawn by `Runtime/Map/` with the classic surface shader (`Runtime/Shaders/ClassicSurface.hlsl`). Its
  colours are the game's baked lighting. Find out whether it samples any light at all.
- **The URP asset** (`Assets/FFXU/Settings/PC_RPAsset.asset`) already has main-light shadows on: 2048 map, 4
  cascades, distance 50, soft shadows. Read how `OptionsPanel.ApplyGraphics` copies the pipeline asset at run time
  before changing it per setting.
- **The game's own blob shadows** are drawn as part of the map's or the characters' draws. `MapRenderer.cs` names
  flat dark textures as shadows (`ShadowLight`). Find where the blobs come from.
- **The Remastered look's passes:** `Runtime/Look/` (`LookPasses.cs`, its README).

## What to do

One commit each; stop after any step if the next turns out large, and say so in the report.

1. **Investigate and write the plan.** Write a short tracked note, `Runtime/Look/Shadows/README.md` (no local paths),
   covering:
   - **Receivers:** how shadows land on the map. The map's shader multiplies the main light's shadow attenuation into
     the baked colour, softened, with a strength per room, so lit ground darkens and already-dark ground hardly
     changes. Say what you pick, and how the characters receive (their own shader).
   - **Casters:** characters, fiends, weapons, props and map objects. Not effects, not UI. What about the map's own
     geometry: trees, walls, roofs? Probably off at first, because the baked lighting already has them, but say why.
   - **The light's direction:** a rule that works in any room. For example:
     - from the room's baked lighting (the brightest side of lit vertical surfaces);
     - from the game's own character light, if the game has one; check ffx-rust (`upstream/ffx-rust/crates/`) for a
       per-map light the characters use;
     - a default sun, with a small per-map table for exceptions.
     Interiors and night rooms may want weaker or no shadows: a strength per room.
   - **Stability:** stable-fit cascades, and texel snapping as the camera moves. The game's camera cuts must not pop
     the cascades badly.
   - **Blob shadows:** in Remastered with shadows on, hide the game's blobs or fade them under the real shadow. Say
     which.
   - **Cost:** shadow-map size, cascades and distance for Low and High, measured.
2. **The first slice: Besaid.** Characters and props cast onto the map and onto each other in the Remastered look,
   with the rule from step 1:
   - beach (developer save 7), village and temple;
   - one interior and one night or dark room, to prove the strength rule.
   - A Settings › Graphics row "Shadows" (Off / Low / High), with `--shadows=off|low|high` for before and after.
   - Classic stays exactly as it is.
3. **Live on the test box.**
   - Before and after pictures of each room in step 2, in Remastered.
   - Classic unchanged: a picture or the sweep's picture check.
   - A 60 fps clip of walking in the sun on the beach and in the village, with the camera moving, to show there's
     no shimmer.
   - The cost of Off, Low and High: an exclusive run of at most 300 s, frame-time mean and p95.
4. **Then wider:** run it across the developer saves `tools/sweep.py` names. List the rooms where the rule's light
   reads wrong, then fix the rule or add table entries.

## Checks

- The 3-save sweep (7, 15, 27) stays exact at ×1. The sweep's picture check runs in its own look; say how you kept it
  comparable if it draws Remastered.
- Classic unchanged.
- Cost: High stays well inside the >100 fps budget on x-left. The budget is a guide; report the numbers.
- Gates: `tools/unity.sh check`, `tools/unity.sh test` (EditMode, 0 failed).

## Files you own

- new files under `Runtime/Look/Shadows/`;
- the shadow lines in `ClassicLibrary.cs` (casting/receiving) and in `ClassicSurface.hlsl` / the map's shader (the
  receive term, behind a keyword so Classic compiles it out);
- the pipeline asset's shadow settings as `ApplyGraphics` changes them;
- one Graphics setting row;
- your tests.

Other lanes now:
- **foliage (R6)** adds its own foliage shaders and a Graphics row too. Keep your row and its code separate. Tell the
  lead if foliage should receive or cast shadows, and the lead passes it on.
- **rikku-goggles** may touch the material choice in `ClassicLibrary.cs`: keep your lines small and separate.
- **smooth-3d:** `StateView3D.cs` blending; don't edit it.
- ctb-portraits, the battle-polish review, first-person-turn, cloister-all and the Kiro sphere-grid job.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Commit on `lane/shadows`, then message the lead "ready shadows <sha>" with:
- the plan's choices: receivers, casters, the light rule, the blobs;
- the before/after pictures and the clip (paths);
- the cost for Off, Low and High;
- the checks with their numbers;
- the rooms that still read wrong.

Send a short progress note to the lead after step 1.
