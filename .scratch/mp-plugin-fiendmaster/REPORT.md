ready 20a057ac33298aaae7e90f1c8f7446044a18e389

# mp-plugin-fiendmaster: some players command the party, others the fiends (stage 2, M3)

A Fiend Master battle works from the lobby's button to its end between made-up games in EditMode tests. **No two real games
have played one**, and players cannot reach it yet: like Co-op it needs B611 and ParityV2 merged. `mod.toml` is unchanged:
`api = 60`, `enabled = false`.

## What is there (`mods/multiplayer/`)

| File | What it does |
| --- | --- |
| `lib/fiend_master.lua` (new) | who gets the fiends, by each member's role |
| `lib/fiend_ui.lua` (new) | the window a fiend's player chooses in: moves, targets, time |
| `lib/seats.lua` | seats for monsters (slots 0x14 to 0x1B), and who inherits them |
| `lib/battle.lua` | a fiend's turn, its choice or instinct, a master who goes |
| `lib/lobby.lua`, `main.lua`, `lib/battle_hud.lua` | the mode, "Play the fiends", the fiends' row, frame prices |
| `lib/battle_proto.lua`, `lib/ffxu_announce.lua`, `lib/pose.lua`, `lib/room.lua` | who can play it; Pose bit 0x10 |

`Runtime/`, `native/`, `lib/chat*.lua` and `lib/marks.lua` are untouched.

## Fix round 1 (review 1's F1, F3, F4, F6, F9)

The final new tests, run on the mod before the fixes and after them (outside Unity): **67 of 83 failed, now 83 of 83 pass**.

| | What changed | Before | After |
| --- | --- | --- | --- |
| F1 | One player's seats a frame, priced at 1,500; Go after the last | 36 of 36 failed: 21,328 steps, 6 stopped | 36 pass: 16,762 |
| F3 | A Fiend Master battle's window is priced at 4,100 | 5 of 16 failed; up to 18,155 | 16 pass; up to 17,092 |
| F4 | The turn's timer goes by (turn, actor, point) | 9 of 9 failed: "Time -" | 9 pass: the second point has its own 10 s |
| F6 | `caps2` 0x10 only in a room of shared battles | 13 of 18 failed | 18 pass |
| F9 | `on.joined` closes both battle windows | 3 of 3 failed | 3 pass |

The 83rd is the price of replacing a silent player: 987 steps of 600 set aside, now 1,008 of 2,100.

**Where this differs from the brief:**

- **F3: a Co-op battle's window stays at 2,600.** It never takes more (2,585 with eight players). At 4,100 a committed Co-op
  flood test failed, with 257 messages waiting where 200 are allowed.
- **F3 needed a second price.** The worst frame of the six-master test was the battle's beginning, not the window. With eight
  players in a full room that takes about 10,100 steps and was priced at 8,800; it is 10,200 now.
- **F6 is stricter:** the claim also needs everybody in the room to have announced FFXU, and it goes at once when that ends.
  A desktop host's own Co-op or Fiend Master room would have seen it otherwise.

**The reviewer's own probes on the fixed mod:** `ZPace` 96 runs, none stopped, worst 16,913 (17 were stopped before); 60 of 60
rejoins; 12 of 12 bad-command floods; random battles: 1,000 of 1,000.

- Two seeds failed at first. 463 is the made-up game's own fault that the review names; I mended it in my copy.
- 928: the host took a silent player's seat while that player's last word was on its way, so the player who was put out differs in
  that one turn. **The unfixed mod does the same** (seeds 1076 and 1112 of 1001 to 2000). I changed the probe to excuse only
  words that the relay brought after the Seat; the players who stay are equal in all of them.

## Tests

- `tools/unity.sh test EditMode` with the brief's filter, at the commit above: exit 0, 742 total, 737 passed, **0 failed**,
  5 skipped (they need files or a relay binary named by an environment variable).
- `tools/unity.sh check`: exit 0, `FFXU compile ok`.
- `check-test-filter.py`: exit 0. `check-privacy.py`: clean.
- The run over B611's built `battle_sync` (286 passed) is from before this round and was not repeated.

## Steps in a frame

A mod is never stopped under 20,000 steps; the tests allow 18,000.

| Load, a full room of 16 | Worst frame |
| --- | --- |
| fiend floods | 17,643 |
| the co-op lane's battle floods | 17,070 |
| the lobby's own floods (`MultiplayerModTests`) | 17,957 (17,952 before) |
| five of eight never load, or leave at once; nobody floods | 17,685 (a guest's) |
| the same with a settings flood besides (probe, no test) | **18,680**, over the tests' limit (22,551 before) |

**Two flood cases are left out of the tests (F7):** "settings of 4 KiB at 10" and "roles at 10" frames a second. Both still fail
if put back:

- **Settings close the link after 14 to 21 s.** This is F2, the co-op base's A5 (46cf732b6), which `mp-plugin-coop-fix1` reworks.
  By the reviewer's sweep a Fiend Master battle with the lobby shut now closes the link at 18 to 19 s, **sooner than the 20 to
  21 s before this round** (the window's higher price). The other rows are as they were, within a second.
- **Of roles over 1,000 messages wait after 25 s.** No mod is stopped.
- After the merge put both back into `FloodsAndRates` and measure again.

## Faults found and mended on the way

- The lobby's window and kept poses cost more in a battle room than was set aside. That was so in Co-op too.
- With much to read, our own player's choice was taken a frame late, and with Take Turns that player dropped out.
- A press on the picker in the frame after its turn was over stopped the mod.

## Choices to know about

- **A departed master's fiends** are `"ai"`, as the brief asks, except one whose master had already chosen for it: that one is
  `"host"` until the choice is played. With `"ai"` the game never asks for the choice, and a game that was behind split from
  one that was ahead.
- When everybody wants the fiends, the host plays the party.
- Fiends go slot by slot to several masters. A master who goes is replaced by another master, else by nobody.
- A game that refuses even the instinct for its own fiend is asked again for 5 s and then leaves the shared battle.
- A role that changes during a battle counts from the next one.
- **The room setting `fiend_master` (the desktop mod's pinned player) is not read, as the lead has ruled:** only the players' own
  wish counts, nobody is made to play fiends, and with no volunteer they act on their own. `lib/fiend_master.lua` says so.

## Merging

### With `mp-plugin-coop` (for `mp-plugin-integrate`)

`git merge-tree` with 81bb22215: 26 conflicts (17 in `lib/battle.lua`, 4 in `main.lua`, 3 in `lib/seats.lua`, 1 each in
`lib/room.lua` and `lib/lobby.lua`).

- **`chosen()` breaks without a conflict.** Co-op keeps `b.held` by turn (`b.held[turn] = { ... }`); `chosen()` in
  `lib/battle.lua` still walks it with `ipairs(b.held)`. It would then miss a departed master's waiting choices or raise an error,
  and games ahead and behind could split. It has to walk every turn's list, for example
  `for _, of in pairs(b.held) do for _, m in ipairs(of) do add(m.actor, m.turn) end end`. The test for it is
  `WhatAMasterChoseBeforeGoingIsPlayedInTheGamesBehindToo`.
- Keep `next_out()`, `host_deadlines()` and `deadlines_price()` from here: co-op's own still gives all seats away in one frame, at
  no price.
- Keep `timer:open(turn, actor, ms, point)`; co-op's `turn_of` calls it without the point.
- Keep both window prices, `DRAWING_BATTLE` and `DRAWING_FIENDS`.
- `README.md` is untouched, as asked (F8). Its line on the Pose's claim needs F6's rule: only in FFXU's own battle rooms.

### With the others

Probed with `git merge-tree` before this round, not merged or run:

| Lane | Result |
| --- | --- |
| `mp-plugin-chat` 143a477af | no conflict |
| `mp-plugin-host` 904e1cce9 | no conflict |
| `mp-plugin-marks` 5580a52e0 | 3 conflicts in `main.lua`, 2 in `lib/room.lua`. **The co-op lane alone conflicts in the same five places** |

- **marks needs a merge by hand, best done by one of the two lanes** (it changed while this report was written):
  - It drops every relay over `room.longest` (512 bytes) unread. **A battle's Start is longer**, so in a room that shares
    battles Starts must still reach `battle:set_aside` (over 8 KiB) and `room:skim` (up to 8 KiB), or no battle is shared.
  - In `room:skim` keep both: its two kinds on an opened channel, and `room:listen`'s look at channel 3.
  - Of the prices keep this lane's block, and take its price for a MemberJoined (275) into it.
  - In the frame handler keep the battle's part, and its `backlog` in the line after it (`local less = ...`).
- `costs()` and `TAKE` are set by `battle.opened`, below the function chat changes. marks sets `TAKE` to 62 for Wander rooms;
  battle rooms keep 128.
- **Measure the floods again after every merge:** each lane adds work to the same frame.
- **B611 and B612:** `api = 61` or later and `shared_battle = true` in `mod.toml`, and `parity2 = true` in
  `ModHost.Api61.cs`, with ParityV2 in `KnownRules` and `ArmRules`. `fiend_seats` is true there already.
- **mp-plugin-host:** `fiend_capable` there means the overworld's fiends, so it stays false. As with Co-op, a host change ends
  the shared battle.

## Not verified

- A battle between two real games, or anything over a real relay.
- How the picker looks in a running game: its contents are tested, its look is not. It has no pad control, since mod windows
  have no pad cursor: mouse, or number keys while the pointer is over it.
- Real fiends: bosses with scripted turns, and a fiend with two menu points in one turn (only made up here).
- At 10 frames a second under a flood a turn takes seconds, in Co-op too, and a player far behind can be taken for silent.
- F5 (pad, and keys past the ninth move or target) is as the review found it; it was not part of this round.

Left in `.scratch/mp-plugin-fiendmaster/` (not in git): the quick runner, and the patches, scripts and logs behind the
figures above; this round's are in `fix1/`.
