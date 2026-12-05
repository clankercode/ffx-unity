# Lane B42 `resume-control`: no control after loading the owner's save 41

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, player runs
only through `tools/xleft.sh`, commit messages without attribution lines).

## Why

The owner, 2026-12-05 evening: "when i resume save 41 (mine), i can't control the character. if i change to 3rd
person i can, tho. i can just cycle through modes in camera debug panel and back to normal game camera and then it
works again."

So after this load, in the game's own camera, the leader doesn't answer the player. Switching the camera mode in the
operations menu (`\` twice, Camera section) to Third person gives control, and going through the modes back to the
game's camera keeps it.

## The owner's save (read-only)

- The save: the main tree's `.scratch/owner-2026-12-05/control-41/ffx_041-no-control` (an FFXU save, 26880 bytes).
- Copy it into your lane's run folder and load it with `--loadpack=<copy>`. Never write to the original. Delete
  every copy (x-left and x-boss) when you're done.
- How the owner loaded it ("resume") isn't known: try the title's Continue/Load, the PC menu's Load in play, and
  `--loadpack`, and say which shows the bug.

## Where to look (ideas, not answers)

- **Owner bug 74** (cb3f812, build 034): on the owner's KDE desktop Unity said "focus lost" at frame 1 and never
  "gained", so the game's keys were held back while FFXU's own keys worked. A key pressed in the window now counts
  as focus (`GameHost`). Is this the same, a focus state that only the camera modes' path ignores?
- **What a mode change resets.** `CameraModes.Enter`/`Leave` (`Runtime/Cameras/CameraModes.cs`, about line 360):
  `GameInput.Turn` back to identity, `GameInput.HoldAll` and `BlockHeldInput` (leaving Free), the pause hold
  (`HoldPause`, Free), the cursor lock, the hidden leader. Third person also sets `GameInput.Turn` each frame. A
  stale `Turn` (zero or NaN from a frame with no game camera), a pause hold left on, `HoldAll` or `_pcCaptured`
  left on by the load, or blocked keys (`_blockedKeys`, `WithholdUntilReleased`) would each fit "Third works, Game
  doesn't, cycling fixes it". Check which.
- **What the load leaves behind:** the save screens and the PC menu (`Runtime/UI/`), `GameInput.SetPcCaptured`,
  `PauseHolds.cs`, the loading screen, held keys from the confirm that started the load.
- **The game's own state:** is `PlayerControl` set after the load? Is the leader's actor the one the input moves?
  The log line `ffx cameras: ... gives way to the game's camera: <why>` and the snapshot say.

## What to do

One commit each; stop after any step if the next turns out large, and say so in the report.

1. **Reproduce** with the owner's save on the test box (windowed on x-left, or hidden on x-boss with a self-test that
   presses keys). Log what holds the input: focus, captured, `_pcCaptured`, `HoldAll`, the pause holds' owners,
   `Turn`, blocked keys, the game's `PlayerControl`. Find the one that differs between "no control" and "control
   after the mode change".
2. **Fix the cause**, not the symptom: whatever is left stuck by the load is cleared when the load ends, or never
   set. Tests for the rule (EditMode).
3. **A self-check** that fails loudly: load a save the way the owner did, hold the up arrow for a second in the
   game's camera, and fail if the leader didn't move (about 5 s when stuck, RULES). Run it on the owner's save and
   on developer saves 7 and 33-like cases (`--list-devsaves`).

## Second bug: a black screen after the Wakka and Lulu movie (added 2026-12-05 evening)

The owner: "after watching FMV with wakka and lulu in besaid (at >1x) it is just giving me a black screen. if i toggle
esc menu it shows me something briefly under the black overlay ... game camera shows as 'movie'. my save 44 is the
closest i have. from that save, one needs to go talk to wakka, yuna (cutscene) then, wakka and choose sleep, then FMV
plays."

- **The owner's save (read-only):** the main tree's `.scratch/owner-2026-12-05/movie-black-44/ffx_044-before-wakka-fmv`,
  and their player log of that run, `Player-owner.log` beside it (read-only; quote only what you need).
- **What the lead read in the log:** the movie is `ILL_us.webm` ("opened ILL_us.webm (open 1)", scenario flag 194).
  The window lost focus right after it opened, and the game's update stood still for about 13 minutes while the owner
  was away (two "slow: update ... has run for" runs of 400 s and 760 s; the game pauses itself when unfocused). After
  focus came back, "plays at most at ×2 (asked ×4)" shows the movie running again. There's no later movie line, and
  the operations menu kept saying "movie": `MovieView.PictureVisible` stayed true. So FFXU's movie view most likely
  never closed. Its black backdrop (`_back`) stayed up over the game, and Esc showed the world for a moment.
- **Where to look:** `Runtime/Media/MovieView.cs` `LateUpdate`: the close event (`!e.opened && e.player ==
  _active.player`), the early return when the state's player or open count no longer matches the active movie (about
  line 185, which leaves the view up for good), the end tail (`_tailUntil`), and what a long unfocused pause or ×4 does
  to them. The native movie events (`game.MovieEvents()`, `MovieState()`) may drop or reorder a close.
- **Reproduce** with the save (owner, later: "it loads into the cutscene and there's a short 3d sequence before the
  FMV plays"; so load it and wait) at ×4, once straight through
  and once with the window unfocused for a minute during the movie (`--assume-focus` off, or the focus hold the
  self-tests use). Then fix the cause: the view closes whenever the game's movie is gone, whatever happened to the
  events.
- **A self-check** that fails loudly when a movie's view outlives the game's movie by more than a few seconds.
- One commit per bug; say in the report which commit is which.

## Checks

- The 3-save sweep (7, 15, 27) stays exact at ×1.
- `--selftest-ops-cameras` still passes.
- Gates:
  - `tools/unity.sh check`;
  - `tools/unity.sh test` (EditMode, 0 failed);
  - native tests and clippy if native changed, and the plug-in's export count in the report.

## Files you own

- The load path's input and focus state: `GameHost.cs` (focus), `PauseHolds.cs`, the save screens' hand-back of the
  input, and the smallest fix in `GameInput.cs` (holds, captured, blocked keys; not `Turn` or the key aliases).
- If the fix belongs in `CameraModes.cs`, keep it to `Enter`/`Leave`/`Update` and tell the lead first: lanes B39
  (first-person-turn) and B41 (third-person-view) work in that file.
- Your tests and self-check.

Other lanes now: first-person-turn and third-person-view (`Runtime/Cameras/`, `GameInput.cs` turn and key aliases);
shadows (light and shadow shaders); always-1x (texture and light animations); foliage (`Runtime/Look/Foliage/`);
rikku-goggles (`HiddenParts.cs`, character materials); ctb-portraits (battle avatars); cloister-all (the cloister
code); the Kiro sphere-grid job. Don't edit their files.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Commit on `lane/resume-control`, then message the lead "ready resume-control <sha>" with:
- for each bug: the cause in one or two sentences, and how the game reached it;
- the fix;
- the self-check's result on the owner's save and the developer saves;
- the checks with their numbers.
