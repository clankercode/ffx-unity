ready 98969d1df

# B602 mp-world-marks (mod API 62)

All four items are done, one commit each, and `ffxu-dev` (7155b5b17, with mp-net) is merged in.

| Commit | What |
| --- | --- |
| d583b5757 | Map markers: icons `player`/`ping`/`waypoint`, `heading`, `over_fog`, caps of 64 a mod and 128 together from API 62 |
| 6702c6ef8 | `ttl`: fades over the last second, then goes and frees its place |
| fe82baa5d | `ffxu.world.label{...}` with `:set{...}` and `:remove()`, 32 a mod |
| 9725040dd | docs/modding.md `## API version 62`, and a test that runs the page's own example |
| 98969d1df | Merge of `ffxu-dev`. One conflict, in ModHost.cs (`StopApi56` / `StopApi62`): both kept. `CurrentApi` stays 62 |

## Choices to check in review

- The three new icons stand exactly on their spot (the map's crowd spacing skips them) and are pinned to the minimap's
  rim by default.
- `ttl` runs on the host's clock, in real time: neither a pause nor the game's speed changes it.
- A 33rd label returns `false, why`. A marker past its cap raises an error, as API 37 already did.
- A label that would touch the HUD or a mod's anchored window is not drawn; it is never pushed aside.
- Labels fade over 0.2 s when control is lost (cutscene, talk). Every other reason hides them at once.
- Walls do not hide a label.
- Older mods keep 16 markers a mod and 64 together.

## Tests

- `tools/unity.sh check` on the merged tree: exit 0, compile ok.
- EditMode on the merged tree, filter `ModWorldMarks|ModdingApi|Modding|ModNet|MapFog|RoomMap|HudAnimAvoidance|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`:
  exit 0, 881 total, 867 passed, 0 failed, 14 skipped. 12 skips are mp-net's (they need tools/tests/net_relay_tests.sh),
  1 needs a graphics device and 1 needs the game folder.
- EditMode at 98969d1df with mp-bytes' tests, filter `ModBytes|ModWorldMarks|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`:
  exit 0, 113 total, 113 passed, 0 failed, 0 skipped.
- `tools/check-test-filter.py`: ok, selects all 4 changed classes.
- `tools/unity.sh build linux64` at 9725040dd (before the merge): exit 0.
- x-left, `--map-shots` at 9725040dd: exit 0, `ffx map: PASS`, 0 exceptions in the log.

## Frame cost

x-left (Radeon, Vulkan, headless, 1280x720), devsave 7, `--bench=field`, 20 s a run, player from 9725040dd, load 1-5 on
16 cores. Main-thread work minus waits; averages of the runs' own mean and p95.

| Mod | Runs | Mean ms | p95 ms | GPU mean ms | GC KB/frame |
| --- | --- | --- | --- | --- | --- |
| none | 3 | 4.302 | 6.748 | 3.234 | 1.64 |
| idle, with an update handler | 2 | 4.276 | 6.661 | 3.230 | 1.84 |
| 8 labels | 2 | 4.311 | 6.698 | 3.243 | 1.86 |
| 64 markers | 2 | 4.492 | 6.916 | 3.353 | 1.90 |
| 64 markers + 8 labels | 3 | 4.539 | 6.965 | 3.378 | 1.92 |

Both together cost +0.24 ms mean and +0.22 ms p95 against no mod. Nearly all of it is the 64 markers (+0.22 ms against
the idle mod). The labels' +0.035 ms is within the spread between runs of one kind (up to 0.045 ms). Most of the extra
GC comes with any mod that has an update handler. I did not try to make the markers cheaper.

## Pictures (not in git)

In `.scratch/mp-world-marks/pics/` of the worktree:

- `map-shots/minimap.png`: the brief's picture. Minimap with a player marker and heading, a ping and a waypoint, and one
  world label in the field.
- `map-shots/room.png`: the room map with the same three marks and their legend rows; the label is not drawn over it.
- `marks1.png`: the plain field at the normal minimap size.

## Not done or not verified

- Labels hidden in battle, a cutscene, a room load, the Esc menu and the field menu: rule tests only, not seen in a
  running player. Only the room map was seen live.
- The ping's fade was not watched on screen; its steps are tested with an injected clock.
- No IL2CPP build. No player was built or run after the merge.
- Two mods over the shared 128 cap were tested in EditMode only, and no real second player was involved.
