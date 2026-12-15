land with follow-ups
reviewed head 2fc17f707

# B371 map-fog: review (Opus, high)

Implementer ready ab66a9af4. Reviewed `git diff ffxu-dev...HEAD`: native `abi/map.rs` + header, `FfxGame.Map.cs`,
`MapFog`, `MapComposite.shader`, minimap / room map / Esc map, the Settings row, Lua API 19, and tests.
ffxu-dev was merged in twice: 90f8e2eee (before the fixes were checked live) and 2fc17f707 (B369 + B367 landed while
the review ran; no map, settings or native files changed).

## Findings

1. **Native read: safe.** `ffxu_map_fog` follows `g_YnMapSystem -> guide (+0x4) -> fog (+0x70)` and the model origin
   (+0x90/+0xa8 ×10). Every step goes through the bounded, null-checked guest reads. A null or unmapped guide gives
   `active = 0` (covers title, battle, movies, and a guide torn down between frames). It never writes guest memory.
   The 512-byte copy happens only when `active` is set and `generation != last_generation`. The generation goes up
   only when the cached bytes change (`next_fog_gen` skips 0). **Fixed:** there was no layout test. Both sides now
   check size 32 and offsets 0..28.
2. **Cell transform: matches the game.** The game computes `((x - ox*10) / 40, (oz*10 - z) / 40)`, then truncates
   and clamps to 0..63 (ffx-rust `guide.rs` / `minimap.rs`). The sign of z is the same. A negative value truncates
   toward 0 and then clamps to 0, which gives the same cell as floor-then-clamp, so the clamp hides the difference.
   The lane's transform tests cover negative and edge coordinates and fail on a planted off-by-one.
   **Fixed (41d0b73ce):** `MapView.IsFogRevealed` passed `(origin, cell, world)` into
   `IsWorldRevealed(world, origin, cell)`. Its only caller is the fog self-check's walk-goal picker, which could
   therefore aim at already revealed ground. The masks and markers use the correct order. New test
   `MapViewIsFogRevealedUsesWorldThenOrigin` fails without the fix.
3. **Which rooms: only the 4.** In the read-only sources, `rcbgGuideSetWalkFog` is the only writer of guide +0x70,
   and its only callers are maps 0x246 / 0x248 / 0x24e / 0x24f (sins02, sins04, omeg00, omeg01). In every other room,
   `active` stays 0: the `FFXU_MAP_FOG` keyword is never enabled, no mask texture is made and no blur pass runs.
   DrawRoom enables the keyword only while fog is active.
4. **Markers: FFXU differs from the game (stated).** The game's `rcbgGuideUpdateEx` fogs only the walk mesh
   ("RenderMiniMapFog"). It draws its markers with no fog test. FFXU additionally hides discovery markers (chests,
   primers, exits, save spheres, NPCs) in unrevealed cells, and always shows the player, objective, party and ping.
   The toggle-off pictures show what the extra hiding removes (in omeg00, the treasure and primer icons). This is a
   design choice, not a port bug. The owner should decide whether to keep it (follow-up 2).
5. **Toggle and save.** Settings › Interface › Map › Fog of war is `MapSettings.FogOfWar = true` by default. It is
   saved through the normal `UserSettings` JSON, and the `--minimap-fog` command-line option takes priority over it.
   Turning it off shows the whole map at once in all three views (live: `passWhenOff=False passWhenOn=True` and
   toggle-off pictures). FFXU only reads the fog bytes and never writes them; the game's own bitmap kept revealing
   during the hidden walk. **Fixed (7b46e1af3):** the masks went stale when fog came back on. While the toggle was
   off (or after a room change) the game kept setting bits, but `SetFog` kept the old Classic/Remastered masks marked
   ready, so turning fog back on showed the old reveal until the next bitmap change. Turning fog off now clears both
   ready flags. New test `MaskRebuildsWhenBitsChangedWhileFogWasOff` fails without the fix.
6. **Cost: the 64 B/f is older than the lane and is not fog code.** The base commit 093da8900 (before the lane)
   measures the same 64.0 B/frame in every phase, including "running, no map". An empty AllocCounter bracket reads 0.
   A probe narrowed it to `MapView.LoadRoom`: it contains two `FrameWorkers.Run(() => ...)` lambdas (MapView.cs
   ~472/484) that capture locals and parameters. The C# compiler therefore allocates their closure class when the
   method is entered, on every call, even when no load starts. About 64 B per call, every frame, in every room.
   The Remastered blur runs only when the bitmap changes or the look switches (`_fogSmoothReady`); the Classic 64×64
   point mask is rebuilt only on a change too.
7. **Pictures (own runs, developer saves, x-boss).** sins02 and omeg00: before, after a walk, and after a hidden walk,
   in both looks and all three views (minimap, room map, Esc map), plus reload and toggle-off. Remastered has a soft,
   cloudy edge. Classic has crisp 40-unit stepped cells. Only walked ground shows: the reveal grows along the
   walk-goal path; after reload it is the same (104 bits); with the toggle off the full map shows. In omeg00 Classic a
   faint dark stepped area outside the walk mesh appears in the "before" picture too. Those are bits the save already
   had set, over cells that have backdrop but no walk mesh (29 bits set at start, only 11 of them on walkable cells).
   That is the game's data, not a leak.

## Fixes (each with a test that fails before it)

- 7b46e1af3 `lane(map-fog): rebuild fog masks when fog comes back on`: `MaskRebuildsWhenBitsChangedWhileFogWasOff`
- 41d0b73ce `lane(map-fog): pass world point first to IsWorldRevealed`: `MapViewIsFogRevealedUsesWorldThenOrigin`
- 862f2de72 `lane(map-fog): test the fog info ABI layout on both sides`: `fog_info_layout_matches_header` (Rust)
  + `FogInfoLayoutMatchesNativeHeader` (C#); test-only
- merges 90f8e2eee, 2fc17f707 (ffxu-dev)

## Checks

- `tools/native.sh clippy`: EXIT 0. `tools/native.sh test linux`: 841 passed / 0 failed / 4 ignored (no native files
  changed after these runs)
- `tools/unity.sh check`: compile ok (on 90f8e2eee and again on 2fc17f707)
- `tools/unity.sh test EditMode "Map|Minimap|Fog|ModdingTests|BattleInfoTests"`: 416 / 413 passed / 0 failed /
  3 skipped (on 90f8e2eee and again on 2fc17f707); MapFogTests 12/12
- Live `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/map-fog-review`, developer saves, clean build of 90f8e2eee:
  sins02 PASS, omeg00 PASS (before 29, walk1 67, hidden walk2 104, reload 104; toggle off/on PASS)
- `tools/xleft.sh --host x-left sweep 7 15 27` on 90f8e2eee: 3/3 PASS, 3 exact map/update matches, EXIT 0
- Base vs. lane allocation bench (save 7): 64.0 B/frame in every phase on both (base 093da8900)

## Follow-ups

1. `MapView.LoadRoom` closure allocation (64 B/frame in every room, older than B371): move the two
   `FrameWorkers.Run` lambda bodies into their own methods (or static lambdas with explicit state), so the
   early-return path doesn't allocate.
2. Owner choice: keep hiding discovery markers in unrevealed cells (FFXU extra), or match the game, which draws
   markers through fog and fogs only the mesh.
3. Optional: a `UserSettings` JSON round-trip test for `Minimap.FogOfWar` (currently covered only by the shared
   settings serialisation).
