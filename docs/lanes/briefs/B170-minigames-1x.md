# B170 minigames-1x: every timed mini-game runs at ×1

The owner (2026-12-08, swin02): "during the jecht shot challenge (possibly other moments in the game too), if the
game speed is set to >1x, we should reset it to 1x for the duration of that minigame." B163 `small-fixes` built the
rule (`native/ffx-unity-core/src/minigame.rs`, `ffxu_minigame_state`, `Runtime/UI/MinigameSpeed.cs`) from the game's
own markers:
- a raw-pad polling loop (the Jecht Shot, Thunder Plains);
- an Overdrive window;
- the booster's excluded maps (blitzball, the chase of Sin, Home's escape);
- the booster's excluded battle magic.

Its review (`.scratch/landed/small-fixes/REVIEW.md`, findings 1-2) found the rest undetected: the chocobo races
(Calm Lands trainer, Remiem), the butterfly hunt (Macalania), and the cactuar and aeon rides. The build README lists
them under Known. Read `docs/lanes/RULES.md` first.

## Do (fix the class, not each game)

1. **List every timed mini-game in the game**, from the game's data, not from memory. Use a census over the 329 event
   scripts and the battle side, and look for what such games share:
   - an on-screen timer or counter the game draws;
   - a timer native;
   - a race or catch state;
   - a worker that waits a fixed number of updates for input.
   Start from the reviewer's list and add any the census finds (e.g. the Calm Lands trainer games, the cactuar
   hide-and-seek, the Bikanel or Macalania timed events). For each one, write down the room(s), the worker and the
   marker the game itself uses.
2. **Detect them from that marker** in `minigame.rs`, as one or more new reasons after the existing ones. Prefer one
   general marker, such as "the game's mini-game timer is on screen", over a per-room list. Only read: write nothing
   to the game, and keep the per-update read cheap, as B163's observer is (no allocation after warm-up).
3. **Keep B163's behaviour:**
   - a toast;
   - the player's own speed comes back after the game, unless they changed it mid-game;
   - the setting is never written;
   - a 2 s tail after the marker clears.
   Add the new reasons to the toast and log text.
4. **Leave Thunder Plains as it is.** Whether it holds ×1 only during a strike window is the owner's call (B163
   follow-up 1). Note what the strike-window marker would be if you find it.

## Saves

Developer saves only (`--devsave=N`, `native/ffx-import/src/main.rs` `devsaves`). Use the room warp (`--warp=MAP` or
the debug launcher) to reach the rooms. If no developer save can reach a game, say so, and prove its detection with a
native test on the recorded worker and state instead.

## Checks

- Native: `tools/native.sh clippy`, `build linux`, `install-unity linux`, `test` (new tests for every new reason,
  including one each that fails without the fix).
- `tools/unity.sh check`; `tools/unity.sh test EditMode "Minigame|GameSpeed|UserSettings|PauseView"`.
- Live on x-boss at `--speed=2`:
  - each reachable game drops to ×1, and the speed comes back after it;
  - no false holds: 30 s each of the Besaid walk (devsave 11), a Garuda auto-battle (devsave 7 `--battle=8,0,4`) and
    the Calm Lands and Macalania rooms walked without a game running.
- `tools/xleft.sh sweep 7 15 27` exact.
- Cost: the observer's main-thread time per update, before and after.

## When done

Write `.scratch/minigames-1x/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`). Include:
- the census table: each game, its rooms, its marker, and whether it was checked live or only by test;
- the files changed, the tests, the live logs and the cost;
- the owner-check text.
