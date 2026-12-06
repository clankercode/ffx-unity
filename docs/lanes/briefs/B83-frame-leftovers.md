# Lane B83 `frame-leftovers`: blob shadows, the foliage room set-up and `Actors()`, off the frame

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An agy lane.

## Why

REQUIREMENTS: above 100 fps everywhere, 160 fps Classic on the owner's machine, and the 1% low is the miss. Lane B71
`frame-audit` ranked what's left on the main thread (`docs/lanes/BACKLOG.md`, "Frame-audit follow-ups: the
update-frame spike"; numbers in `docs/performance.md`, "Unity's frame at HEAD (lane B71)"). Items 1, 2 and 5 are taken
(B76 effects capture, B77 character posing and map objects). This lane takes the other three:

- **Item 3, blob shadows:** 0.45-0.5 ms of every Classic frame at kami01 (`Look/GroundShadows/GroundShadowView.cs`;
  `docs/performance.md` "blob shadows (skeleton copy each frame)" 0.12/0.26 Besaid, 0.21/0.46 kami01, mean/p99).
  It copies each caster's skeleton every frame.
- **Item 4, the foliage room set-up:** on a Remastered room change, `FoliageRuntime.SetRoom`
  (`Look/Foliage/FoliageRuntime.cs`) takes 61 ms in one frame, next to 60-103 ms of async continuations. It's a
  visible hitch at every room change.
- **Item 6, `GameStateView.Actors()`:** rebuilt for each caller (`GameStateView.cs`, 0.06-0.07 ms a frame, p99
  0.11-0.13).

## What to build

1. **Blob shadows.** Keep each caster's bone transforms once per model. Read only the bones the shadow shape uses.
   Rebuild a shadow only on a game update or when its caster moved (the in-between frames reuse it, or blend it as
   B36's smooth 3D does: shadows must not step at 30 Hz while the bodies are smooth). The picture must stay the same.
2. **Foliage room set-up.** Spread `SetRoom`'s work over frames (a budget of about 2 ms a frame) or move the heavy
   parts behind the load (the loading screen, or a worker thread for the pure computation, with only the Unity object
   creation on the main thread). No frame of the room change over 16 ms from foliage. While it isn't ready, the room
   shows without foliage for those few frames, never a half-built patch that pops. Say how long until foliage shows.
3. **`Actors()`.** Build it once per frame (or once per snapshot) and hand the same list to every caller. Callers
   must not change it; make that impossible (a read-only view) rather than a comment.

## Checks

- **The numbers, before and after, same commit otherwise**, on x-left `--exclusive` (≤300 s each, two runs each):
  - Classic kami01 (developer save 52) and Classic Besaid (save 7): work mean/p95/p99, render, GPU (B71's bench);
  - a Remastered room change: the walk bench that changes rooms (B71's "Besaid walk, room change"), plus the worst
    single frame of the change and what's in it;
  - frame time is work, not the gap.
- **Pictures unchanged:** the sweep `tools/xleft.sh sweep 7 15 27` exact, plus Classic blob shadows on kami01 and
  Besaid before/after (stills, and a 60 fps clip of a walking character to show no 30 Hz stepping).
- **Foliage after a room change:** a 60 fps clip of the change, Remastered, before/after: foliage arrives cleanly.
- EditMode tests: the shadow rebuild rule (rebuild on update or move, reuse otherwise); the `Actors()` cache (same
  list within a frame, new list next frame, read-only); the foliage budget splitter on synthetic work.
- `tools/unity.sh check`, `tools/unity.sh test` (0 failed), `python3 -I tools/check-privacy.py`.

## Files you own

`Look/GroundShadows/GroundShadowView.cs` (and files beside it), `Look/Foliage/FoliageRuntime.cs` (and the foliage
files it needs for the split), `GameStateView.cs` (the `Actors()` cache only), tests, and a short section in
`docs/performance.md`.

Other lanes now:
- B76 fx-capture-cost (`Runtime/Effects/EffectDrawView*.cs`);
- B77 pose-cost (`StateView3D.cs` BoneDriver, `UpdateObjects`);
- B79 intro-pyreflies (`Look/Fire/`, `Effects/Remaster/PyreSmoke*`);
- B80 gear-compare (battle UI);
- B81 min-pause (`BackgroundPower.cs`, `OptionsPanel.cs`);
- B82 host-wakes (native patch);
- B78 il2cpp (build step);
- R10 falling-water;
- ops-help (`Operations/`).
If you need to touch a file another lane owns, name it in the report instead.

Merge `ffxu-dev` before you start and again before you say ready. Developer saves only.

## When done

Write `.scratch/frame-leftovers/REPORT.md` in the worktree, first line `ready <sha>`:
- what each of the three costs was and is now, with the before/after tables;
- how each fix works and why the picture is unchanged;
- the foliage arrival timing;
- the clips;
- the checks with their numbers.

Commit on `lane/frame-leftovers` (REPORT.md with `git add -f`; `.scratch` is ignored) as the last commit.
