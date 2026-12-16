ready e7eb6cefe

# B443 speed-fixes: speed restore after holds, skip taps open lines, smooth heavy fights at speed

Branch `lane/speed-fixes`, four code commits on c97e5e4fb. Native was touched (`cutscene_skip.rs`, `speed_up.rs`);
clippy, `test linux`, `build linux` and `install-unity linux` were run and passed.

## Item 1: bvyt11, speed back to "about ×0.25" (3d3458956)

Cause: while a mini-game or menu hold runs the game at ×1, the speed keys and the operations rows stepped from that
×1, so ×4 one step down became ×0.5 and was saved. A speed picked by hand during a hold was also lost: the hold gave
its old speed back over the player's pick.

Fix: `MinigameSpeed.PlayerSpeed` is the speed the hold will give back. `NoteHandSpeed` drops the hold's restore. Every
hand setter (speed keys, operations rows, Game page button, mods, developer panel) now steps from the player's speed
and tells the hold. The cloister and cutscene skip save the player's speed. The mini-game hold stands aside while
either of them holds the speed. Class: all six setters go through the one path (census in `PauseView`,
`BuiltInRows`, `OptionsPanel`, `CloisterView`, `MinigameSpeed`). `SpeedRestoreTests` replays the report.

## Item 2: dome04, skip waits on open lines (761b49fc5)

Cause: B344's pacer pressed only `MODE_WAITING` lines and unvoiced lines. An open voiced line sat waiting for
Confirm. The game's normal message pad advances on Confirm whatever the voice does, as mashing shows.

Fix: the pacer presses any open normal-pad line (in use, no timer, no auto-advance, no choice pad, state 1-3), voiced
or not. Choices, select and input pads, auto lines and CTRL_WORK still refuse, as in B344.
`--cutscene-skip-press=waiting` gives the old rule for A/B.

Live A/B, x-left headless, developer saves, open (new) vs wait (old):

| devsave | open taps | open s (r1 / r2) | wait s (r1 / r2) |
|---|---|---|---|
| 6 | 6 | 14.49 / 12.55 | 12.63 / 12.52 |
| 22 | 87 | 35.08 / 29.17 | 31.43 / 29.95 |
| 71 | 0 | 3.75 | 2.08 |
| 82 choice (worker 20) | 1 | FAIL r1, PASS r2 | PASS r2 |

All runs PASS except the first open choice-82 run. It stalled 5 s in "choice wait field" on nagi00 (windows: none, no
open line, so the new rule was not involved). The rerun passed both ways. The choice pad still refuses. Times are equal
within the noise of a busy box. The devsaves have no voiced line held open at a wait, so dome04 itself was not
reproduced live. Save 22 shows the new rule tapping 87 lines with no harm.

## Item 3: dome06, Yunalesca "framier" at high speed (ec8e339ea + e7eb6cefe)

Cause: at ×2 and above in the Yunalesca fight, each update folded 7-9 game ticks (`Sg_FrameSync` caps dt at 0.3 s =
9 ticks; the host needs about 10-12 ms a tick). That gave only 7-9 updates a second, so FFXU's blend drew straight
lines a quarter second long between poses. The extra ticks bought almost no speed.

Fix: `speed_up.rs` chains `Sg_FrameSync`. Above ×1, on a frame's first call and outside voice-synced scenes
(`g_SyncOn`), it caps dt so that one update's predicted host work stays within 60 ms (2-9 ticks). The per-tick cost
is timed around `updateFFX` itself (chained too) and divided by `g_VoiceHold`, the game's own count of ticks folded.
Light rooms never reach the cap. `--speed-fold=off|auto|N` (`FFXU_SPEED_FOLD`) is the A/B switch and logs a 5 s
tally. The first cut (ec8e339ea) learned the cost from the gap between updates, drawing and pacing included. A smaller
fold then made each tick look dearer, so the cap fell to 2 (44 ticks/s). e7eb6cefe fixed that, and it has a test.

Class: the cap sits in the frame sync every update passes through, so it covers every heavy room and fight, not just
Yunalesca. The Garuda census (devsave 7, ×4) runs 83.8 updates/s at 1.4-1.6 ticks each, so the cap never engages there.

Live A/B, Yunalesca ×4 (devsave 100, `--battle=72,0,0`, party `00020401030506ff`), x-left, 60 fps clips:

| | auto | off (game's 9) |
|---|---|---|
| updates/s | 13.0 | 8.0 |
| ticks per update | 5.08 | 8.72 |
| ticks/s | 65.8 | 69.4 |
| updateFFX ms mean / p95 | 53.6 / 63.4 | 102.0 / 122.0 |
| gap p50 / p95 | 79 / 94 ms | 126 / 157 ms |
| stepping effect draws | 12 | 57 |
| game clock | ×4.02 | ×4.09 |

The cap moves between 5 and 6 at about 10 ms a tick. It gives 60% more updates for about 5% of the ticks. Round 1
(gap-learned, superseded): auto 43.9 ticks/s at 2.02 per update. Frame time: the cost is the main thread's work
inside `updateFFX`, not the gap.

## Tests

- Native: clippy clean; `test linux` ALL-OK (27 result lines; core 850 passed / 0 failed / 2 ignored, incl. the new
  fold tests `a_smaller_fold_does_not_talk_the_cap_down`); `build linux` + `install-unity linux` succeeded.
- `tools/unity.sh check`: FFXU compile ok.
- EditMode `Speed|CutsceneSkip|GameFrames|Smooth|PauseView|QuitCodes|SelfTestRetapGuard|FloatSortGuard|`
  `AllocationWindowsRuleTests|UiOrderTests`: 357/357 passed (item 1 alone: 135/135).
- Sweep 7 15 27: PASS 3/3, map and update exact, mean RGB difference 9.256 / 6.897 / 6.681.

## Stills (`.scratch/speed-fixes/stills/`)

- `yunalesca-x4-off-vs-auto.mp4`: side by side, 60 fps, 232 frames;
- `yunalesca-x4-fold-auto.mp4`, `yunalesca-x4-fold-off.mp4`: each run alone at 60 fps;
- `yunalesca-x4-auto-0120.jpg`, `yunalesca-x4-off-0120.jpg`: frame 120;
- `skip-timings.txt` + `skip-runs/` (`open-*` / `wait-*` `.out` and `.lines`, r2 reruns): skip times and taps.

## Lua-first

Not Lua work: native frame pacing (a `Sg_FrameSync` / `updateFFX` hook) and the native skip pacer. The C# speed
holds are core state, not UI.

## Follow-ups

- No mode reaches ×4's 120 ticks/s on a heavy boss. The host's ~10 ms a tick is the limit (69 off, 66 auto).
  Cheaper ticks are a separate lane.
- The C# fallback path (mode 0x10) has no fold cap. It only matters where the native hook is off.
- dome04 itself was not reproduced live (no devsave holds a voiced line open). The owner should recheck it in a
  build.
- Choice 82 open r1 stalled 5 s in "choice wait field" with no window open. It passed on rerun; it looks like timing
  on a busy box, so log it as a flake.
- Garuda census: effect texture frames are skipped at 33% at ×4 (texture animations, not the fold).
- `.scratch/speed-fixes/REVIEW.md` is a tracked leftover from the old B190 lane ("land 03446d3f"). It is not a review
  of this lane, so the lead may delete it.
