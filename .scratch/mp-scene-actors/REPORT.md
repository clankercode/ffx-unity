ready d1b919f8c

# mp-scene-actors: fix round 1

All 8 findings of `REVIEW-R1.md` fixed, `ffxu-dev` `d71fcf605` merged (`1089f66f8`, `CurrentApi` 69).

- **M1** (`e33cb8ad3`): the script's own motion is in the record while scripts run, the pose's while the character is
  stepped. A script waiting for its motion's end waits until the give-back.
- **M2, m7**: range, frame, rounds and wait byte come back exactly, blended over at least 4 ticks.
- **M3**: `[clip_start, clip_end)` plays; `loops = 1` holds the last whole frame.
- **M4, m6** (`8ca52c8fa`, `d1b919f8c`): `FfxGame.IsLeaderHiddenByMod`, used by `CameraModes` and `SceneHold`.
- **m5**: what a freed hidden leader carried is shown again.
- **m8**: live test, below.

## Red, then green

| | Old behaviour | Fix |
|---|---|---|
| native unit | 11 of 31 failed | 33 passed |
| live | 3 of 3 failed (one check changed later) | 3 passed |
| EditMode, three classes | 5 of 37 failed (two tests changed later) | 37 passed |

## Checks at `d1b919f8c`

- clippy, both builds, install, `unity.sh check`, `check-test-filter.py`: exit 0. Exports identical, 384 each.
- EditMode, the brief's filter plus four classes: 899 run, 898 passed, 0 failed, 1 skipped (needs `FFX_GAME_DIR`).
  The editor hung after writing its results; `unity.sh` ended it and judged by the file.
- Privacy clean; `merge-tree` with `d71fcf605` exits 0.

## On the real game

- Live test, save 7 slots 2-6: 150 ticks of gait 12 each, frames 0-27 one by one; parts 5-16 looped, 8-12 once.
- Live test, save 8 slot 8 `[29..73]`, save 26 slot 3 `[76..126]`: exact range, rounds and next frame back.
- Probe, 9 saves: 50 people walked, 0 broken, including finding 1's eight. 48 came back with the same motion; save 20
  slot 3 and save 23 slot 6 with their script's next one, as also happens with nobody lent.

## For the lead

- Edited files of other lanes: `CameraModes`, `SceneHold`, `GameHost`, `GameStateView`.
- A lent character the game starts to animate by a raw clip is given back.

## Not verified

- No player was run: blends, cloth, cameras and WASD with a hidden leader were not looked at.
- C# ran against a fake library only. The Windows library was not run.
- Unit tests only: room change, lost control, title, silence, moved or freed motion groups, a freed leader.

Left in `.scratch/mp-scene-actors/`: both rounds' logs, `final-fix1.sh`, `results.py`, `probe/`.
