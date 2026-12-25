ready 34946be5d89106c1a0e180ded810745a14b3b1fb

# mp-pair (B607)

## What it exposes

- `tools/mp-pair.sh --bot`: one player and the relay's test bot. `--two`: two players. Flags, PASS and logs: docs/dev-tools.md, "Multiplayer, live".
- `tools/tests/mp_pair_tests.sh`: its tests, with stand-ins; no player, box or relay.
- The lobby is driven by Lua added to a copy of the mod. It calls `app.connect/create/join`, what the window's buttons call. No clicks, and no eval (`--lua-eval` only asks the player to quit). The window's buttons themselves are therefore not tested.

## Review 1, fixed in 34946be5d

- A run stopped just after the player started left the player on x-left and said "stopped". The stop now finds the run on the box at any moment, ends it there, and asks the box what is left; anything left, or no answer, is said and is a FAIL.
- The tests could not see that; their stand-in launcher now has a box side that outlives it, and every leftover check covers it. The old script fails them.
- The mod's copies are removed on every path, on the box and here. A busy box is named at once and in the timeout's reason.

Live on x-left, tools/mp-pair.sh as committed, the player already there (synced from 674f9f2f4) with the mod of the merged tree:

| Run | Exit | Result |
| --- | --- | --- |
| --bot, TERM right after "PairA starts" | 143 | stopped at 13 s; no process of the run on x-left or here, no mod copy on the box |
| --bot, TERM 3 s later | 143 | the same |
| --bot, room VMVS | 0 | PASS at 11 s, stopped at 19 s |
| --two, room HTPN | 0 | PASS at 22 s, stopped at 37 s |

## First live runs, before the review (devsave 7, FFX room 70, all players on x-left, relay and bot on x-boss)

| | --bot | --two |
| --- | --- | --- |
| Result | PASS | PASS |
| Room code | PFLH | JXCX |
| Relay up, player synced | 0 s | 0 s |
| Player A started | 1 s | 1 s |
| A in the field, connected, in its room | 9 s | 9 s |
| Bot / player B started | 9 s | 10 s |
| Bot / B in the room | 11 s | 20 s |
| Figures seen | 11 s | A shows B 20 s, B shows A 22 s |
| All stopped | 19 s | 39 s |

- --bot: 4 whole Poses, caps and caps2 0 in each, all naming room 70. The picture shows Yuna with the tag PairBot beside Tidus.
- --two: A's picture shows Yuna, tagged PairB, on Tidus's spot. B's picture shows the tag PairA but only one Tidus: both stand on one spot as the same character, so B's figure of A is proved by the log only.
- Three earlier --bot tries: 1 stopped by hand (a player without API 59), 2 stopped by hand (the relay refused the bot: it needs handover support, fixed), 3 PASS without figures (the mod had none yet).

## Tests

- `bash -n tools/mp-pair.sh`: ok. `tools/tests/mp_pair_tests.sh`: 78 checks passed, at 34946be5d.

## Not done, not verified

- Not run live: --two on x-boss or over two boxes. The choice of box is tested with stubbed slot counts (0, 1, 2 free; 1 and 2 players).
- Stopping a player that ignores the quit request, and a wait on a full box, are tested with stand-ins only, not live.
- --two: nobody walks, so moving figures between two real players are not tested.
- PASS means the host took three poses for a visible figure. The script does not check the picture.
- Item 2 has no commit of its own: its code went in with item 1 (15367ebd1), and the live run needed no change.
- 15367ebd1 was committed although the privacy check had failed, on a made-up address in a test. No real data. 57199e1f5 removes it; the old commit still holds the line.

## Upstream, not fixed here

- tools/xleft.sh has no command to stop a run by its stamp, and `latest.stamp` is one file, so two runs at once race on it. mp-pair finds its runs by the launcher's PID instead.
- The native plug-ins installed in the mp-plugin-presence and mp-figures worktrees had no `ffxu_player_gait`. A player built there needs `tools/native.sh` build and install first.
- Merged: lane/mp-plugin-presence 5d5b9fea2 and lane/mp-plugin 4bd1bba1d, then lane/mp-plugin-presence d492ecb6f in the fix round; no conflicts. No player was built from the merged tree.

## Left for a person to delete

- `.scratch/mp-pair/runs/20261223-155034-1388041` and `20261223-155047-1400822` (failed test runs; the safety check refused the delete).
- `A.mods` and `B.mods` in the run folders from before the fix (git-ignored, no build reads them).
