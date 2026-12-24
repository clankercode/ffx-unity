ready a63333ae8

# mp-scene-actors: report

Branch `lane/mp-scene-actors` from `4c040b3e6`.

| Commit | What |
|---|---|
| `7d94c4cea` | 1: native lend, pose, give back, leader hide; C ABI |
| `782208fb0` | 2: interop, mod API 69 |
| `6fab6e532` | 3: docs, 13 EditMode tests |
| `06061ac6f` | 1: who had no motion gets none back |
| `ad3dc9bac` | 1: live test |
| `a63333ae8` | clippy: type names |

## Red, then green

- Native, on a skeleton: 3 passed, 19 failed. Now 24 passed (filter `scene_actors c_header_calls_the_library`).
- EditMode, API unwired: 12 of 13 failed. The budget test passed without the API, so it was made stricter; that
  version was never seen red.
- Live (devsave 7, Besaid): a gait pose left motion `0x51033` on somebody who had none. Fixed, with a unit test.
  A second failure was the test's: that script plays two motions in turn, seen with nobody lent. Now 1 passed.

## Checks at `a63333ae8`

- clippy, build linux, install-unity, build windows: exit 0. Export sets identical, 373 each.
- `unity.sh check`: exit 0. `check-test-filter.py`: ok. Privacy: clean.
- EditMode, the brief's filter, twice: 763 run, 762 passed, 0 failed, 1 skipped (needs `FFX_GAME_DIR`).
- **One of six runs of that filter failed** `TasksGoWithTheirModOverAHundredReloads` (at `6fab6e532`). BACKLOG lists it
  as a timing flake; its mod is API 23 and never gets these calls. Cause not proven.

## For the lead

- **Landing conflicts with `ffxu-dev`** in six files: `modding.md`, `game.rs`, the header, `ModHost.Api38.cs`,
  `ModManifest.cs`, `ModRuntime.cs`. Not merged here. Those I read are lines added at the same spot: keep both,
  `CurrentApi` 69.
- `mp-plugin-scene` must pass `clip_start`/`clip_end` only when its row has a clip: 0, 0 is refused.
- A game menu or a talk also gives everything back (`ended = "control"`).

## Not verified

- C# against the real library: EditMode uses a fake, the live test calls the C ABI. No player was run.
- How it looks: lent people, blends, cloth, the hidden leader.
- FFXU's Follow and First person cameras with the leader hidden: `CameraModes.FindLeader` skips who is not shown, so
  they may fall back to the game's camera (read in the source only).
- On the real game only the battle's give-back ran. Room change, lost control, title and the 10 s silence are unit
  tests.

Left in `.scratch/mp-scene-actors/`: the red logs, the last green ones, `native-all.sh`.
