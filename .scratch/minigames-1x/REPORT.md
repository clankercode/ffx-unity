ready f747b96e

B170: two new reasons drop the speed to x1:

- 5, a game clock: a worker loop that sets window digits with MsgSetValue, then waits.
- 6, a blitzball match: the bltz event, which covers map 352.

Read only, no allocation after warm-up; B163's toast and 2 s restore are kept.

| Game | Worker | Marker | Live? |
|---|---|---|---|
| Calm Lands trainer | nagi0000 w82 | 5 | test only |
| Remiem race | lmyt0000 w35 | 5 | test only |
| Butterflies | mcfr0100 w37, mcfr0200 w26 | 5 | test only (room: no false hold) |
| Cactuars | bika0000-0300, hiku1500, ssbt0300 | 5 | test only |
| Blitzball | bltz0000/0002/0005 | 6 | live: 352 drops to x1 |
| Jecht Shot, Thunder Plains | swin, kami | 1 (B163) | unchanged |

No devsave reaches a clock game.

Thunder Plains is unchanged; its strike window is kami0000 w12 e1 (a `v24<12` PadIsPressedRaw loop).

Files changed:

- `minigame.rs`: the clock and blitz markers, and the profile.
- `abi/minigame.rs`, `ffx_unity_core.h`, `MinigameSpeed.cs`, `GameHost.cs`, `dev-tools.md`, new `MinigameSelfTest.cs`.

Tests:

- Native 396/0. The new tests fail without the fix: a census of exactly 10 clock workers, clock shape, blitz event, reason order.
- Clippy is clean, check compiles, EditMode 13/13, and sweep 7 15 27 is 3/3 exact.

Live at x2:

- devsave 28, warp to 352: "x1 for a blitzball match (state 0x00000006)". The restore wasn't seen live (the match outlasts the run).
- No false hold: Besaid walk 30 s, Garuda auto-battle 30/60/150 s, Macalania 30 s, the butterfly room 25 s, Calm Lands
  120 s.

Cost: observer main-thread time per update on x-left, over 600 updates, B163 markers only against B170:

| Run | Mean | p99 |
|---|---|---|
| Besaid | 48 → 41 µs | 245 → 152 µs |
| Garuda | 81 → 93 µs | 153 → 165 µs |

About +12 µs in battle, flat in the field.

Lua: the markers are read in native code on the host thread every update, and the drop is B163's C#. No UI changed.

Owner check: at x2, play a chocobo course, the Remiem race, a butterfly or cactuar hunt, and a blitz match. Each
should toast, play at x1, and return to x2 about 2 s after. Walking and battles stay at x2.
