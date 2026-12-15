# Review and fix B377 maproom-alloc (glm54, medium)

You own the independent review of lane B377 in `/data/projects/ffx-unity-wt/maproom-alloc` (branch
`lane/maproom-alloc`). The implementer reported ready at `a0d4ca75f`; its report is
`.scratch/maproom-alloc/REPORT.md`; the brief is `docs/lanes/briefs/B377-maproom-alloc.md`. The diff is
`git diff ffxu-dev...HEAD` (`Runtime/Map/MapView.cs`, `Map/README.md`, `MapFogTests.cs`, new `MapViewLoadRoomTests.cs`).
Small lane: keep it short.

## Do

1. Merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. **Behaviour unchanged.** `LoadRoom(game, s)` now asks `StateView3D.Instance.MapLevel == s.World.Level` and hands
   `mapIn` to `LoadRoom(game, s, mapIn)`; after the load completes it reads `StateView3D.Instance` again and returns
   early when it is null. Check that every path does what it did before: the early return can't leave `_data`/`_walk`
   set with no renderer, or `_loading` cleared so the room never builds; a room change mid-load still forgets; the
   place-names reload on a language change still happens.
3. **The allocation claim.** The new tests must fail on ffxu-dev's `MapView.cs` (revert that file in a scratch
   commit, run `MapViewLoadRoomTests`, restore) and pass after. They measure the way the zero-allocation tests do
   (`Allocations.LeastBytes`).
4. **Class check.** The report says the other map files are clean. Spot-check `MapFog`, `Minimap*`, the room map
   and Esc map views for closures or LINQ on per-frame paths.
5. **FogOfWar round-trip test** (`MapFogTests`): it really saves and loads the setting, not just the field.
6. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Map|Minimap|Fog|Alloc"`.
- No player run needed unless you change behaviour.

## Finish

Write `.scratch/maproom-alloc/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks and follow-ups. Commit it last (`git add -f` for
REVIEW.md only, then commit it), then stop and say so in one line.

## Rules

- Read `docs/lanes/RULES.md` first. Work only in this worktree. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- Read-only: `upstream/`, ffx-rust, ff33, the game folder. Never open `~/.config/unity3d/` or any owner save.
- Long jobs run in the background; wait on their exact PID. Never `pgrep -f`, `pkill -f` or `killall`. No subagents.
  Don't read images.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
