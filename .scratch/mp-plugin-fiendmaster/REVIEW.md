land
Reviewed at 534926ea3 (code ee6314f60), against 40f7d19cc (Opus 5.6 xhigh independent review 3)

# Review 3: mp-plugin-fiendmaster

**N1, N2 and N3 are closed. 0 blockers, 1 major, 3 minors, and none of them has to be fixed before this lane lands.**

The major (N5) is older than this lane: a flood can stop the mod from reading its messages, for good. It is in the presence base and
in the co-op lane too. It matters here because the host's Start now always goes out, but under a heavier flood than N1's the battle
may still never get going. N1's fix makes that more frequent in one narrow case. It needs an owner before Co-op or Fiend Master is
switched on.

As before, no player can reach any of this today (`enabled = false`, `parity2 = false`).

File names are relative to `unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/`. "Probe" means the lane's tests and made-up
game with my cases added, run outside Unity on copies of the committed mod.

## Review 2's findings

| # | State | Evidence |
|---|---|---|
| N1 | **Closed** | The new test on the mod of 40f7d19cc: 10 of 28 cases fail. Now all 28 pass: Start after 200 to 400 ms, worst frame 17,480, nothing stopped. With only the guard taken out, the same 10 fail again |
| N2 | **Closed** | Window without fiends: at most 2,720 of 2,750. The co-op flood tests pass, with at most 143 messages waiting (200 allowed). The report's sentence is corrected |
| N3 | **Closed** | A Co-op room whose Start has fiends now sets 4,100 aside and takes at most 4,051. With the old rule (the room's mode) put back, 3 cases fail |
| N4 | Open, not in the brief | Unchanged |

**More on N1:**

- Review 2's probes again, with two more kinds of traffic: 2,880 runs at 6 to 20 frames a second. The Start always came, after 1.3 s
  at most, and no link closed.
- **The look at the room keeps its pace** (108 runs before and after; 10, 30 and 60 frames a second). The longest gap between two
  looks is 250 ms at 60, 300 ms at 30 (267 before) and 500 ms at 10 (400 before). The number of looks is the same within one.

**More on N3:** the lane's first try (acdcb2c22) does fail the new test, as the report says. In 96 probe runs of battles one after
another, the window never took more than was set aside (up to 1,465 more before this round).

## New findings

| # | Class | Where | What |
|---|---|---|---|
| N5 | **Major, older** | `main.lua:633`, `639`, `640` | Under a flood a slow game can stop reading its messages for good |
| N6 | Minor | `main.lua:646` | No test covers "the next frame draws it" |
| N7 | Minor, older | `main.lua:462` | A Start that seats more than eight makes the window dearer than its price |
| N8 | Minor | `REPORT.md`, "Steps in a frame" | The worst frame of a settings flood is higher than stated |

### N5 (Major, older): the queue of messages can stand still

**What happens.** The relay's link table is priced at 8,000 steps. When it did not fit for a few frames, the next frame takes that
much less from the link. But the taking may fill up to 15,500 less what is set aside, while the reading has to end under 15,350 less
the same (`MOST_WORK - PRESENCE`). With enough traffic the table therefore misses by 150 to 300 steps, every time. Nothing behind it
is read any more: no Start, no Ready, no Go.

**What the player sees.** The host's Start is out, but the guests never read it, or the host never reads that they are ready.

**Probe:** full room of 16, everybody walking, one member sends role changes, before the battle or from its Start on. 16 runs a cell.
The table shows the runs in which not all three games were playing after 40 s:

| Frames a second | Role changes a second | 7bb941b9e | 40f7d19cc | Now |
|---|---|---|---|---|
| 8 | 30, 45 | 0 | 0 | 0 |
| 8 | 60 | 0 | 1 | **10** |
| 8 | 90 | 16 | 6 | **13** |
| 8 | 120 | 16 | 15 | 15 |
| 8 | 150 | 0 | 0 | 0 |
| 10 | 30 to 90 | 0 | 0 | 0 |
| 10 | 120 | 16 | 16 | 16 |
| 10 | 150 | 16 | 15 | 15 |
| All 192 runs | | 64 | 53 | 69 |

- At 12 and 15 frames a second every battle got going, up to 150 role changes a second.
- **What this round changed:** the row "8 frames, 60 a second" comes from N1's guard. Without it I get 1 of 16 again. The guard moves
  the moment at which the queue gets stuck; it is not the cause.
- **It needs no battle.** In a Wander room the base (8367fbdb4) stops noticing who joins, in the same way: at 8 frames a second from
  120 role changes a second, at 10 from 200. At 4 frames a second it happens without any flood.
- **The co-op lane (298439729) has it too**, at 8 and at 10 frames a second, though it prices the table by its length.

**A fix that worked on a copy:** take a little more off, `math.min(put_off + owed + 600, TAKE_WORK)` in line 633. Then all 192 runs
get going, after 4.3 s at most. The worst frame is 17,991, which leaves almost nothing under the tests' 18,000. Outside Unity
`MultiplayerFiendMasterTests` (319) and the Mod and Presence tests (194, 9 skipped) pass with it. I did not run the Co-op tests with it.

**Why I do not hold this lane for it:** the cause is in shared code that this lane did not write, and N1's own case is fixed. It is
best mended once, in the base or at the integration, with a test like the probe.

### Minor findings

- **N6.** With `battle_costs() <= drawing` taken out, all 319 of the lane's tests still pass. The line does work: without it my probe
  drew the window in the very frame that read a Start, for up to 638 steps more than was set aside (worst frame 17,964).
- **N7.** A made-up host that also seats those who watch (16 in all) makes the window take 3,903 of 2,750, or 5,240 of 4,100 with
  fiends. Worst frame 17,503. FFXU's own host never does this.
- **N8.** The report gives 19,240 for a settings flood as a battle begins. Review 2's other probe reaches 19,699 now, and 19,666
  before this round. Review 2 named only 19,098, so that was its mistake first. It is over the tests' 18,000 and under the 20,000 at
  which a mod may be stopped; none was.

## Scope

- Changed since 40f7d19cc: `lib/battle.lua`, `main.lua`, the lane's test file, `REPORT.md`, and one line in `lib/seats.lua`. The brief
  does not name `lib/seats.lua`, but it is the lane's own file, and N3's fix needs the line.
- `mod.toml` still has `api = 60` and `enabled = false`. Nothing changed in `Runtime/`, `native/`, `lib/chat*.lua`, `lib/marks.lua`,
  `README.md` or `upstream/`.
- **The report's merge notes hold:** `git merge-tree` gives the conflicts it names for co-op (27), chat (5), host (none) and marks (5).
  Its advice on N1's guard fits the co-op lane's `tick()` (read, not run).

## Checks run

| Check | Result |
|---|---|
| `git status --short`, before and after | clean, HEAD 534926ea3 |
| `python3 -I tools/check-privacy.py` | exit 0, `privacy: clean` |
| `python3 -I tools/check-test-filter.py ...` (the brief's) | exit 0, both changed test classes selected |
| `tools/unity.sh check` | exit 0, `FFXU compile ok` |
| `tools/unity.sh test EditMode "<the brief's filter>"` | exit 0: 777 total, 772 passed, **0 failed**, 5 skipped |
| of these, `MultiplayerFiendMasterTests` | 319 passed |
| of these, `MultiplayerCoopTests` | 203 passed, 1 skipped |
| Worst frame in EditMode that a test prints | 17,686 (limit 18,000) |
| 150 new random battles (probe) | all passed |

The five skipped tests need a relay binary or vector files named by environment variables.

## Not verified

- A battle between two real games, or anything over a real relay. That includes N5: how often a real game runs at 8 to 10 frames a
  second in a full room while somebody floods, I cannot say.
- N5's fix inside Unity, with the Co-op tests, or in the co-op lane.
- The merge with the co-op lane.
- How the windows look in a running game.

## Left in `/tmp/fm-r3.1IVsM1p5/`

The probes (`probes/*.cs`), their output and the Unity logs (`out/`), and the scripts. The copies of the mod and `asm/` are deleted: to
run a probe again, first copy `unity/FFXUnity/Library/ScriptAssemblies/*.dll` to `asm/`. N5 is `probes/r3b.cs` (`XStall`) and
`probes/r3q.cs` (`XQueue`); both also need `r2a.cs`.
