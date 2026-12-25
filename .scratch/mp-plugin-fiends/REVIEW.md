land

# Review 2 (focused): mp-plugin-fiends at b2e094620 (fix round 899ec60e5..b2e094620)

0 blockers, 0 majors, 1 minor (does not block). Both majors and all minors of review 1 are fixed, and I found no regression.
No tracked file was changed. b2e094620 differs from 2de4ac9c6 only in REPORT.md, so the runs below count for both.

## Findings

| # | Severity | Where | What happens | Evidence | Suggestion |
|---|---|---|---|---|---|
| 1 | minor | `lib/fiends.lua`, `field:follow` | Above about 120 ms each way, a fast Wander guest can still get no battle from a fiend that caught them. This is beyond the 20 to 80 ms asked for. | Guest running away at 63 units/s: no battle in 2 of 40 runs at 150 ms and 40 of 40 at 200 ms; none missed at 100 and 120 ms. At 37 units/s none missed up to 200 ms. | More time should not help: the fiend runs to an old pose and the guest sees it late (my reading of the code, not tested). Aim ahead by the Pose's speed, or accept it. |

## Review 1's findings

| R1 | State | How checked |
|---|---|---|
| Major 1, facing | fixed | The desktop's source writes `atan2(dx, dz)`. 1,623 recorded Sets through `Fiends.decode`: 96.9% of 1,562 moves face the way the fiend walks, within 0.2 rad. 64 of 64 of our own chases have `atan2(dx, dz)` in the raw bytes. First strike with hand-written Sets, four walking directions: "party" from behind only, none from either side or the front. |
| Major 2, Wander catch | fixed | Two real `Fiends` instances, up to 40 ms of jitter, 5% of poses lost: a battle in 40 of 40 runs at each of 20, 40, 60 and 80 ms, at 37 and at 63 units/s. One battle each, none for the host, and the fiend goes afterwards. Review 1's own probe: 24 of 24 in all 12 rows. The rest after a battle is held by a test that fails without it. |
| Minor 3, no floor | fixed | 12 fiends, floor not read yet: 0 units, 0 turns. They walk again once there is a floor. One that chases still turns to its target. |
| Minor 4, Typing | fixed | 15 Pose states, fiends and Hunt: only 0 and 64 are caught; 64 with any other bit protects as that bit does. |
| Minor 5, `field.still` | fixed | Off by "game", "player" and "gear": no catch in a Hunt, no battle for a Wander guest or a co-op host; they come back when it is on again. |
| Minor 6, `fought` | fixed | Kept while Sets name the id, dropped by the first Set without it. |
| Minor 7, `off()` | fixed | Left, joined, stop, fault and rule change, with every removal raising: random battles are asked back first, no figure stays. A `false` from `encounters.set(true)` is not retried. That is harmless: FFXU answers it only when the mod is stopped or lacks the permission, or network mods are off, which drops the wish anyway. |
| Minor 8, comment | fixed | 7-word comparison with the desktop's source, tests and docs: 20 matches, all common code idioms. |
| Minor 9, `host_zone` | removed | No trace left. All Sets of 0 to 32 fiends, plain and targeted, are still read (66 of 66). |
| Hunt pin | fixed | Same hunter as `lib/follow.lua`'s rule in 240 of 240 rooms (host, pin, who wants it, who watches). The desktop ignores a pin on the host too. The host never pins itself. |

## Checks

| Check | Result |
|---|---|
| `git status --short` before and after | clean |
| `tools/check-privacy.py` | "privacy: clean", exit 0 |
| `tools/unity.sh check` | "FFXU compile ok", exit 0, at b2e094620 (same code as 2de4ac9c6) |
| `check-test-filter.py --base 8367fbdb4 "MultiplayerFiends\|MultiplayerMod"` | exit 0, selects the 1 new class |
| `tools/unity.sh test EditMode`, the requested filter with the recording | 356 tests: **353 passed, 0 failed**, 3 skipped (`MultiplayerModTests`: two need a relay program, one the relay's vectors) |
| `MultiplayerFiendsTests` alone | 179 passed, 0 skipped, the recording test included |
| New tests against the old libraries, outside Unity | 35 failed, as the report says |
| 10 rules broken one at a time, outside Unity | all 10 caught |
| 6,000 damaged bodies (review 1's probe) | no fault, at most 16 figures |

## Notes

- A step test's tolerance went from 1,000 to 1,070 steps, for the new question about the floor.
- Cost, one run each on a loaded machine (Mono outside Unity): 0.08 to 0.33 ms a frame before, 0.08 to 0.30 ms after.
- Two Wander guests side by side can both get a battle from one fiend. That was mostly so before the fix too.
- Still for the integration: `battle_sync.begin` must refuse while the host is in a menu, a talk or a cutscene. The lane calls it then when another player is touched.

## Not verified

- Nothing ran in a player, between two games or against a desktop client. The Wander results are simulations.
- The lane's 23 broken rules were not repeated; the 10 above are my own run.

Probes: `/tmp/fiends-r2/q` (temporary), run with `PROBES=<file.lua>[:...] ./run.sh ZR1` in `/tmp/fiends-r2`.
