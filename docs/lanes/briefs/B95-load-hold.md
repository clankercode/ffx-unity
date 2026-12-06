# Lane B95 `load-hold`: the loading screen stays up until the next room is ready, and the cutscene waits for it

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- the loading screen and the room reveal: `Runtime/Setup/LoadingScreen.cs` (lane B8: rooms 1 and 2, `Wait`, the
  showcase), `Runtime/StateView3D.cs` (`RevealHoldMs`, `HoldLimit`, the character hold before a map is shown,
  `--no-hold`), `MapPrefetch`, the classic library's import and read (`ClassicLibrary`), and the log lines
  `ffx: classic map ... imported at`, `read in`, `shown (characters held N ms)`, `first frame`;
- how FFXU holds the game: `PauseHolds`, the native pause/step seams (`docs/native.md` or the seams lane's notes),
  `GameHost` (parked updates), lane B42 resume-control.

Write in English. One commit per step (or more).

## The bug (owner, 2026-12-06)

> "when entering kilika (save 72 or 71), i had a loading screen up, but the cutscene started playing underneath
> before the loading screen was done. I guess because the game has progressive loading of some kind and we don't
> load it all fast enough to avoid the problem."

The owner's log of that session shows `/map/ptkl/ptkl01/` (Kilika's dock, map 43) imported, then "read in 1.32s
(86 textures)" before it was shown. The game itself had already moved on: its arrival cutscene runs on the game's
clock while FFXU still loads the room's picture.

## What to do

1. **Find the order of events with evidence.** On the owner's saves 71/72 (below), log with times: the game's map
   change, when the game's cutscene starts (its first event or camera command), when FFXU starts and finishes
   importing and reading the room, when the loading screen (or the room's black cover) lifts, and the first frame
   shown. Say which screen the owner saw ("a loading screen": the B8 loading screen, or the room-change cover) and
   what played under it (the game's script, its sound, the camera).
2. **Hold the game while FFXU loads a room.** While a new room's picture is not ready, the game must not advance
   past the point where the player would see something: hold its updates (the native seam FFXU already uses to
   park or step), or hold the room's events, with the loading screen or cover up, and release it the frame the room
   is shown. Sound must not run ahead either (the cutscene's voice). Keep the hold bounded (a limit, then show what
   there is and log it, as `HoldLimit` does) so a broken room never hangs the game.
3. **Load faster where it is cheap**, so the hold is short: start the room's import as soon as the game names the
   next map (`MapPrefetch`), read textures in parallel, and report the before/after time to the first frame for
   Kilika's dock and two other rooms.
4. **Keep the game's own timing exact otherwise:** the 3-save sweep must stay exact, and a room that loads within a
   frame must not be held at all.

## Saves

The owner's saves 71 and 72 (entering Kilika) are at
`/data/projects/ffx-unity/.scratch/owner-2026-12-06/kilika-71-72/` (`ffx_071-kilika`, `ffx_072-kilika`, read-only;
copy into your own run folder for `--loadpack=`, never write or commit them, delete your copies when done), with the
owner's `Player-owner.log` from that session (the dock from line ~170180). Developer saves for the rest.

## Checks

- An EditMode test for the hold rule (held while the room isn't ready, released on the first shown frame, the limit).
- Live on x-left windowed: the owner's save into Kilika, with a 60 fps clip before and after showing the loading
  screen lifting onto the cutscene's first frame (nothing played under it). Log lines with times.
- `tools/unity.sh check`, `tools/unity.sh test`, `tools/xleft.sh sweep 7 15 27` (exact).
- The cost of the hold: none when a room is ready in time (main-thread work unchanged, mean and p95/p99).

## When done

Write `.scratch/load-hold/REPORT.md` in the worktree, first line `ready <sha>`: the order of events before and
after (with times), how the hold works, the load times, the clip paths, the EditMode totals. Commit it with
`git add -f` as the last commit, and stop. A review follows (RULES).
