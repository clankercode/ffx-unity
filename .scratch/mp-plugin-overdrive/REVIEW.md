land

# Review R2: `mp-plugin-overdrive` at 691b400d6 (code f6888935d; R1 was at b093dcb6c, base 8367fbdb4)

All six findings of review 1 are fixed and nothing regressed. One new minor, which does not hold up the landing.

`overdrive.lua` below is `unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/lib/overdrive.lua`. "Rooms" are 300 random
rooms a row, half with Take turns, slow links and leaving players, run outside Unity over the tests' made-up native side.

## Review 1's findings

| # | Now | Evidence |
| --- | --- | --- |
| M1 Take turns flood | **closed** | In Unity at the game's 2 ms, 6 senders, 60 runs each: 24 messages 8,334 steps, 200 messages 14,430, no stops. 200 frames of flood in a row: 14,463 at most. The actors are worked out at most **twice** in a flood tick, not once as the report says: `judge()` needs them before it hands a result on (line 468), `tick()` does the rest (581). It cannot grow, since one result a tick is judged. |
| m2 mute after one | **closed** | Muted at the 8th malformed result, whether they came at once, one a frame or one every 50 frames; others stay heard. 400 stale, early, foreign and wrong-size messages: 0 flaws, and the next good result counts. |
| m3 refused result | **closed** | Rooms with a member who sends reels of the wrong kind: 0 split, 0 stuck, with 2,227 and with 13,896 false reels. The old code in the same test: 22 split, 148 stuck. When the false reels come from the players at turn themselves: 2 split and 1 stuck (before: 122 and 257), and with a false reel every fourth frame 26 and 19 (before: 110 and 297). In each of these somebody had sent more than four at once and lost results, as designed and logged. The four-spin rule is unchanged (`spins()`, line 28). mp-overdrive's refusal is **committed now** (01319da77) and says what this file expects. |
| m4 standby | **closed** | Asks at ticks 1, 3, 7, 15 ... 255, 511, 767: gaps of 2, 4 ... 256. Let go every frame for 1,500 frames: 12 asks. A battle that began unheld answers `false` and sets `off`. `status` missing, raising, or answering nil, a number or `{}`: `false`, no crash. |
| m5 lost results | **closed** | One line a player and battle, also after a seat moves (`told` is cleared only with the battle). |
| m6 flood tests | **closed** | Take turns with six senders is tested, at 24 and 200 messages and with 32 own events. |

Broken `deps` were tried too: `overdrive_sync` false, empty, without `disarm`, `poll` or `status`, and with calls that raise or
answer nonsense. The mod went on running each time.

## New finding

| # | Severity | Where | What |
| --- | --- | --- | --- |
| 1 | minor | `overdrive.lua:389`, `399`, `407`; `AFrameThatHasMuchToTellStaysSmallToo` | 17,840 steps is not the worst case with own events. |

- The test's own events are Lulu's. With **Wakka's**, the same frame takes 18,892 steps: over the lane's bar of 18,000, under the
  free 20,000, no stops in 20 runs.
- Only `tick()` takes fewer events in a flood. `on_seats_changed()` and `on_turn()` still take 16, `on_battle_end()` 32. One of
  these in the same frame as 200 messages and 32 own Reel events: 25,763 to 26,987 steps, and the mod is stopped in most runs.
- Play does not get there. It takes four or more own mini-games between two ticks, which no other player can cause. With one
  own mini-game, a moved seat and a turn in the frame: 7,335 steps at 8 messages (what `main.lua` reads a frame, `READ`) and
  12,773 at 30, 0 of 60 stopped.
- The old code took more steps in all 55 combinations I compared, and never stopped less often. If it is ever touched: `self.spent and FEWER or EVENTS` in
  `on_seats_changed()` and `on_turn()` too.

## For `mp-plugin-integrate`
- **Hand `on_wire` only kinds 11 and 12.** Any other message uses up one of the sender's four looks a tick: four others first in
  a frame, and that player's result is lost.
- **Act on `false` from the host's `on_battle_start`.** The host then plays every Overdrive itself and sends none, while the
  guests hold theirs for 60 s and take a miss. The battle should not go on as shared, or the guests must be told.
- Do not read a full load of messages in the frame that calls `on_battle_end()`.

## Still for the lead to decide (from review 1, unchanged by this round)
Under Take turns a member can send a well-formed result for the mini-game somebody else is playing. If that player has stopped
theirs already, their game goes on with another result than the rest. Rooms with one such member: 67 of 300 split, the same
number before and after this round. The brief asks for this rule; the report lists it under M4.

## Checks

| Check | Result |
| --- | --- |
| `git status --short`, before and after | clean |
| Scope since R1 | `overdrive.lua`, `MultiplayerOverdriveTests.cs`, `REPORT.md` only. Since the base also the two `.meta` files. `mod.toml` (`enabled = false`), `main.lua`, `Runtime/`, `native/`, `upstream/` untouched |
| `check-privacy.py` | clean, exit 0 |
| `tools/unity.sh check` | `FFXU compile ok`, exit 0 |
| `check-test-filter.py --base 8367fbdb4` | ok, exit 0 |
| `tools/unity.sh test EditMode`, the filter asked for | 374: 370 passed, 0 failed, 4 skipped; `MultiplayerOverdriveTests` 120 of 120 |
| the lane's tests over mp-overdrive's built API 64, outside Unity | 120 passed |

## Not verified
- No real game, no relay, no player. API 64's C# was the real one in the last check; the native side was made up in all of them.
- The report's known limit (a host's battle called not shared within 256 ticks of a new hold) was read in the two native hooks,
  not provoked. The battle tap does tell of the start before the Overdrive sync counts it, both within one call of the game.
- The 47 planted faults and the red runs were read in the lane's logs, not run again. The two missed faults do remove doubled
  guards.

The probes are in `/tmp/ovr-r2/h/Probe.cs` (run with `/tmp/ovr-r2/h/run.sh <name>`).
