land
Reviewed at 361f50deb (Opus 5.6 xhigh independent review 2, focused on `dd9c67b9d..361f50deb`)

**0 blockers, 0 majors, 0 minors.** M1, m1, m2 and m3 of review 1 are fixed, and I found no regression in the diff.

## Findings of review 1

| # | State | Evidence |
| --- | --- | --- |
| M1 | fixed | Same rule in native and C#; the reels that are up must have run; live Attack Reels battle equal |
| m1 | fixed | `State::open` takes the early result first, then decides `remote`; unit test failed before the fix |
| m2 | fixed | `docs/modding.md`, "A miss", agrees with the game's code |
| m3 | fixed | Trial merges and gate names agree with the report |

### M1. All four of Wakka's reels

- **The rule.** `Outcome::reel` (`overdrive_sync.rs:126`) and `OverdriveSyncCodec.Refusal` both want four spins of three, each
  all 0..10 or all 0xFF, at least one run. I modelled both as written and compared them on all 16,777,216 patterns of the
  values 0, 10, 11 and 0xFF: they always agree, and accept exactly the 6,560 expected. Twelve 0xFF and mixed spins are refused.
- **Review 1's real results** (Element, Attack, Status, Aurochs) pass both models, and each fits only its own reels.
- **The reels that are up.** `on_bwakk_start` reads the kind with the game's own `MsGetChrReelKind` (actor 4 `+0xf5c` less
  0x3074). A result for other reels answers INVALID and the hold stays; an early one is dropped as the reels open, and the
  real one still counts afterwards. `ModHost.Api64.cs` passes the refusal on with a reason that names it.
- **Live, my run.** The owner's Attack Reels gave `ffffff 050506 ffffff ffffff`. The watcher refused the same symbols moved to
  the next spin (-1), was still held 30 updates later, then took the real ones.

| Attack Reels | Turn hashes after the Overdrive |
| --- | --- |
| owner | `34afbb23`, `5086162b` |
| watcher | `34afbb23`, `5086162b` |
| timeout (another result) | `c2832dab`, `76c39f83` |

In all five live battles (Swordplay, Bushido, Fury, Element, Attack) owner = sync off = watcher, in every turn hash and HP, and the
timeout run differs.

### m1. An early result and a moved seat

A queued result makes the window remote whoever has the seat. The unit test covers Tidus, Auron, Lulu and Wakka: nothing to press,
the event says `remote` and `FROM_OWNER` (so it is not sent again), and the next window is the local player's. An early result for
other reels does not take the window from the player here.

### m2 and m3. Docs and merge notes

- **m2.** The game divides by twice the limit only for characters 0 and 2 (`limit.rs`, `+0xd26`), as the docs say. The docs also say
  which misses are sent and advise a long `timeout` in mixed rooms.
- **m3.** B611 has `BattleRefusal(m)` and a fixed `overdrives = false`; `mp-encounters` has `SharedBattleRefusal(m)`. The conflicts were
  as listed for the commits the report was written against.

**For the lead, not a finding:** the other branches have moved since. At 06:20 the trial merges conflict in:

| Branch | Files |
| --- | --- |
| `ffxu-dev` d2199ceb3 | `docs/modding.md`, `game.rs`, and now `ffx_unity_core.h` |
| `lane/mp-battle-api` c1393215b | `ffx_unity_core.h` |
| `lane/mp-encounters` ddefd93fb | `docs/modding.md`, `ffx_unity_core.h`, and now `game.rs` |

## Checks run

| Command | Result |
| --- | --- |
| `git status --short` | clean, before and after |
| `python3 -I tools/check-privacy.py` | clean, exit 0 |
| `tools/native.sh clippy` | exit 0, no warnings |
| `tools/native.sh test linux --lib -- overdrive_sync` | 20 passed, 0 failed, 0 skipped |
| `tools/native.sh test linux --test overdrive_sync -- --test-threads=1` | 7 passed, 0 failed, 0 skipped (669 s) |
| `tools/unity.sh check` | `FFXU compile ok`, exit 0 (through the editor) |
| `tools/unity.sh test EditMode` (the brief's filter) | 684 passed, 0 failed, 1 skipped |
| `OverdriveSyncTests` within that run | 28 passed |
| `tools/check-test-filter.py "OverdriveSyncTests"` (extra) | ok, exit 0 |
| Exports, Linux and Windows, sorted | 372 == 372, identical |
| Trial merges with `git merge-tree` (extra) | as above |

- The skipped test is `Api41EveryFieldResolvesByItsBattleMapWhenTheGameIsThere`, which needs the game folder. It is not this lane's.
- I extracted the exports again from the lane's own builds of 01319da77; I did not rebuild them. Only `REPORT.md` changed after that.

## Not checked

- **Live:** Status and Aurochs Reels, and an early result with a moved seat (both unit tests only); the underwater reels.
- **Elsewhere:** the desktop mod, which by review 1 still has the old symbol rule, so mixed rooms need the change there too.
- **Builds:** an IL2CPP player, a mod in a running player, the merged trees.
- `battle_sync_live` was not run again; the lane reports 4 passed at 01319da77.

My logs are in `/tmp/mp-overdrive-r2.UojWlLLH`. I first put them in `.scratch/mp-overdrive/r2/`, outside the two files the brief
allows, and moved them out within minutes. The Unity runs left their usual ignored log and results file in `.scratch/`.
