# Review and fix B371 map-fog (Opus, high)

You own the independent review of lane B371 in `/data/projects/ffx-unity-wt/map-fog` (branch `lane/map-fog`).
The implementer reported `ready ab66a9af4`; its report is `.scratch/map-fog/REPORT.md` (evidence beside it); the brief
is `docs/lanes/briefs/B371-map-fog.md`. The diff is `git diff ffxu-dev...HEAD` (29 files: native `abi/map.rs` +
header, `FfxGame.Map.cs`, `MapFog`, `MapComposite.shader`, minimap / room map / Esc map, Settings row, Lua API 19,
tests).

## Do

1. First merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. **Native read.** `ffxu_map_fog` follows `g_YnMapSystem -> guide (+0x4) -> fog (+0x70)` and the model origin. Check
   every pointer step is bounds-checked and null-safe (title screen, room loads, battle, movies, a room whose guide
   is torn down mid-read), never writes, and that the generation counter really skips the 512-byte copy when
   unchanged. The ABI struct layout must match on both sides (size and offsets test).
3. **Cell transform.** The game's cell is `((x - ox*10) / 40, (oz*10 - z) / 40)` clamped 0..63 (`ffx-rust`
   `ffx-field/src/guide.rs` and `ffx-hook/src/minimap.rs`, read-only). Check FFXU's transform matches, including the
   sign of z, integer truncation vs floor for negative values, and the clamp; a test against the native formula with
   negative and edge coordinates must exist and fail on a planted off-by-one.
4. **Which rooms.** The lane says only maps 0x246/0x248/0x24e/0x24f keep fog. Confirm from the read-only sources that
   no other path sets `+0x70`, and that no-fog rooms do no mask work at all (no keyword, no texture, no pass).
5. **Markers.** The lane hides chests/primers/exits/save spheres/NPCs in unrevealed cells and always shows player,
   objective, party and ping. Check that matches what the game's own guide does (`rcbgGuideUpdateEx`), or say plainly
   where FFXU differs.
6. **Toggle and save.** Settings › Interface › Map › Fog of war: default On, survives restart, off shows the whole map
   immediately in all three views. Fog bits are the game's own save data: FFXU must never write them.
7. **Cost and allocation.** Main-thread allocation per frame in a fog room (the report says 64 B/f in the room map:
   find where it comes from, both fog and no-fog rooms show it, and say whether it predates this lane). Check the
   blur runs only when the bitmap changes.
8. **Pictures.** Take your own before/after of the minimap and Esc map in `sins02` and `omeg00` (developer saves only;
   the report used devsaves 105/108/109), both looks, and look at them yourself: soft edge in Remastered, crisp 40-unit
   cells in Classic, nothing revealed that the player hasn't walked.
9. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Map|Minimap|Fog|ModdingTests|BattleInfoTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/map-fog-review`, developer saves only.
- If you change product code: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/map-fog-review tools/xleft.sh --host x-left
  sweep 7 15 27` exact.

## Finish

Write `.scratch/map-fog/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f` for
REVIEW.md only, then commit it), then send the lead a short summary and stop. Clean your run folders on both boxes.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any owner save.
- Long jobs run in the background; wait on their exact PID and keep working. Don't end your turn while jobs run.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Players only via `tools/xleft.sh`; `--exclusive` (windowed runs only) at most 300 s.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
