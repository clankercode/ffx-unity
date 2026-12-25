land

# mp-plugin-polish, review 2 (fix 1)

Reviewed: `6b8b51844` (code at `e97eba3ea`) against review 1's `49f796681` and the base `351c14c44`. Reviewer model:
claude-opus-5-6. No tracked file was changed and nothing was committed.

**0 blockers, 0 majors, 1 minor.** Review 1's major is closed. The minor is optional and does not hold up the landing.

"Quick harness" means the tests' own sources, run on Mono outside Unity.

## Major 1: closed

**The code.** In `lib/battle.lua`, `judging()` answers 700 (`DROPPING`) for a score that finds its player full. `tick` and `needs()`
both take the price from there. `tick` then asks `may_count`: a score that can still count stays in the row, any other is dropped.
The check that was removed from `hear.score` is not missed, because `tick` is the only caller of `judge()` and asks first.

**The price.** Measured in `tick`'s own loop, a drop takes 422 to 598 steps and a score that is kept back at most 503. 700 covers both.

**The floods.** Review 1's 16 mixtures, 180 s each (2 or 3 players, 10 and 15 fps, with and without Take Turns; quick harness):

| Code | Host stays | Host out |
| --- | --- | --- |
| Base `351c14c44` | 12 | 4 (all with three players at 10 fps) |
| Review 1 `49f796681` | 6 | 10 |
| Fix 1 | 16 | 0 (at most 644 of 1,024 in the row) |

The four new flood tests pass in Unity. In the quick harness they fail on review 1's code (out after 135, 159, 98 and 65 s) and pass
on the base.

**Late links** (in Unity): 9, 20, 30 and 55 s late, 0 results lost, in step, at most 4 of one player in a frame. The base loses 4 or 5
in each (quick harness).

**Steps.** The most in any flood of results was 17,130. The most in any run was 17,861, in a test of `lib/overdrive.lua` alone that
Fix 1 does not touch. The limits are 18,000 in the tests and 20,000 in the game.

## Minor 1 (optional): players who are not heard any more still cost the full price

`lib/overdrive.lua:569` (`full`), used by `lib/battle.lua:604`.

- **What happens.** After eight impossible results a player is not heard any more in that battle. `full()` is false for them, so each
  further result costs 1,500 steps, though it is only thrown away.
- **Compared with the base.** Two players who send only impossible reels, Take Turns, 10 fps:

| Sent by each in 8.2 s | Base | Fix 1 |
| --- | --- | --- |
| 130 | stays for 600 s | stays for 600 s |
| 135 | out after 572 s | out after 555 s |
| 140 | out after 287 s | out after 269 s |
| 145 | out after 192 s | out after 176 s |

- **Why it is minor.** The base loses the same battles, a little later. It takes two hostile players, and the README says already that
  several members at once can put a player out.
- **A fix that worked in my scratch copy:** `return (self.looks[from] or 0) == 0`. All four rows above then stay for 600 s, with at
  most 77 in the row. The flood and late-link tests (57) and `MultiplayerOverdriveTests` (126) pass with it in the quick harness. I
  did not run the other classes or Unity with it.

## Other floods I tried (quick harness)

- **64 more mixtures**, 180 s, 150 from each player in 8.2 s: in 40 the host stays on both, in 16 only the base loses it, in 8 both do.
  None is lost on Fix 1 alone.
- **32 at lower rates**, Take Turns, 10 fps: 17 stay on both, 8 are lost on the base only, 6 on both, and 1 on Fix 1 only (the last
  row of minor 1, which the base loses 15 s later).
- **Where both lose the host, Fix 1 can lose it sooner.** The largest gap: three players who repeat reels that have their result, 10 fps,
  Take Turns, out after 59 s and not 132 s.
- **Full room of 16**, 5 to 60 fps, one or three who flood: 80 of 80 cases kept the mod running, at most 16,593 steps.

## Checks

| Check | Result |
| --- | --- |
| `git status --short`, HEAD | empty before and after; HEAD stayed `6b8b51844` |
| Files changed since `49f796681` | only `lib/battle.lua`, `MultiplayerBattleWiringTests.cs` and `REPORT.md` |
| `check-privacy.py` | clean, exit 0 |
| `git merge-tree --write-tree ffxu-dev HEAD` | exit 0 (`ffxu-dev` at `5598a824e`) |
| `mod.toml` | unchanged since `351c14c44`, `enabled = false` |
| `tools/unity.sh check` | `FFXU compile ok` |
| `check-test-filter.py --base ffxu-dev`, the five classes | **exit 1**: it leaves out `MultiplayerCoopTests`, which the lane changed |
| The same with `MultiplayerCoopTests` added | exit 0, all 4 changed classes selected |
| Unity: BattleWiring 128, Overdrive 126, Extras 77, Mod 156, Integration 7 | 494 of 494 passed, none skipped |
| Quick harness: Coop | 562 passed, 1 skipped (its start vectors were not set), at most 17,843 steps |
| Quick harness: FiendMaster | 367 of 367 passed |

Unity ran in a copy of the worktree on `/data`, with a real relay on 127.0.0.1.

## Not verified

- `MultiplayerCoopTests` and `MultiplayerFiendMasterTests` in Unity. I ran both in the quick harness only. The lane reports 563 and
  367 passed in Unity at `e97eba3ea`; I did not repeat that.
- The merged tree in Unity: I checked only that the merge has no conflict.
- `mp_pair_tests.sh`: not run again, Fix 1 does not touch it.
- No real player, x-left or public relay.

Probes, logs and the trial change are in `/tmp/r2-polish.vwreuZ` (`probes/`, `logs/`, `trial.diff`). I removed the copy on `/data`.
