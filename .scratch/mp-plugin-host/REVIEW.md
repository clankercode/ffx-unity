land
Reviewed at 0e8ad5d55b24abbf525d65b4a31603626d6d36f3 (Opus 5.6 xhigh independent review 1)

# mp-plugin-host, review 1

0 blockers, 0 majors, 5 minors. The judge, the retry of refused answers and the guards follow protocol 7.2 to 7.7. None of the
minors is a regression a player can meet in this version. Minor 1 breaks a written hard rule and is a one-line fix, so I would
take it before landing; that is the lead's call.

Paths: `MOD` = `unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer`, `T` = `unity/FFXUnity/Assets/FFXU/Tests/EditMode`.

## Findings

| # | Class | Where | What | Fix |
|---|---|---|---|---|
| 1 | Minor | `T/MultiplayerHandoverTests.cs:136` | A machine-specific absolute path (`/data/ff33-wt/mps-main/docs/handover-vectors.json`) in a tracked file. RULES hard rule 4 forbids it. `check-privacy.py` does not catch it: it only knows `/data/unity`, `SteamLibrary`, `extract` and `other`. | Delete the third entry. `net_relay_tests.sh` sets `FFXU_TEST_RELAY_VECTORS`, and the file beside it is found without the fallback. A plain `tools/unity.sh test` run then skips the two vector tests unless `FFXU_TEST_HANDOVER_VECTORS` is set. |
| 2 | Minor | `MOD/main.lua:24,511`; `MOD/lib/handover.lua:208-211`; tests at `T/MultiplayerHandoverTests.cs:624,657,679` | The 18,000-step margin does not hold for every flood. It did not before this lane either. See "Frame budget". The lane's flood tests only play a guest (`Crowd`), never a host, and `answer()` returns 0 for a HostAlive or HostCtx it sends. | Count those two sends in `answer()`'s result, add a hosting case to the flood tests, and lower `TAKE_WORK`/`WORK` by a few hundred. Best done once, after chat and marks are merged. |
| 3 | Minor | `MOD/lib/handover.lua:182-187` | Any `Error 9` clears the transfer latch while no HostPending has come, although the relay may have dropped a different message. 7.6 lets only the matching HostSettled, the epoch-0 refusal or leaving the room clear it. Reproduced: `transfer(7)`, then `Error 9`: `acts_as_host()` is true while the TransferHost may still be on its way. If the handover then ends "kept", `news()` is nil, so the player is not told why. | Keep the latch and clear it only after a time without a HostPending, or keep the target's name so that a later HostPending with reason 1 takes the latch up again. Nothing calls `transfer()` yet: fix it before a "Make host" button. |
| 4 | Minor | `MOD/lib/handover.lua:185,209` | After an `Error 9` a host sends HostCtx again in the next frame, with no delay. 100 errors gave 100 HostCtx, each adding to the rate that was exceeded. With a handover open, the relay also voids the open offer on every HostCtx (`on_ctx` in its `src/handover.rs`) and offers again. | Wait before saying it again, as `lib/ffxu_announce.lua` does (`AGAIN_MS`, 1 s). At most one goes out a frame, and our link's own limit (250 frames/s) is under the relay's (300/s), so this should be rare. |
| 5 | Minor | `.scratch/mp-plugin-host/REPORT.md:1-9,20`; `MOD/README.md:66` | The tracked report is out of date: it says `ready b15ed706a`, one failing test, exit 8 and a patch "not applied". 0e8ad5d55 applied that change and the suite is green. The README says the role is taken in a Wander room; with `overworld_fiends` on it is declined (why 3), which is right by row 6. | Update the report's head and results. Add "unless the room has overworld fiends on" to the README. |

## What was asked

- **Vectors:** all 57 cases ran, none skipped. `TheJudgeAnswersEveryVectorCaseByItsRow`: 57 of 57 on answer, why, echo and row,
  every row deciding at least one case. `EveryVectorCaseGoesThroughTheRoomToTheWire`: 51 compared as whole HostAnswer bodies.
  The other 6 are "not in a room", where nothing is sent, so for them there are no wire bytes to compare.
- **Game loop only:** HostAnswer and HostAlive are built only in `handover:answer()`. Its one caller is the `frame` handler
  (`main.lua:511`), which the host fires from `ModRuntime.Tick`. The link's thread only queues bodies. No timer, no task.
- **Refused sends:** the offer is kept and judged anew each frame. Own checks: a refused accept became "decline, unable" once the
  game was on its way out. After RoomLeft, HostSettled or another HostPending nothing was sent. (`offline` is refused only
  before the first session. While the link resumes it takes frames, and the judge then says not_yet, row 3.)
- **`acts_as_host()` and `transfer()`:** not to self, not to a non-member, not when not host, pending or latched; 5 s stale
  check. `reset()` runs on joined and on left, and a lost link or session goes through `room:lost` to left. A stopped mod's
  Lua is gone with its link. The one hole is finding 3.
- **Hostile frames:** 20,000 rounds of random, cut, bit-flipped and out-of-range handover frames with Errors 1, 6, 9 and 10
  between: the mod never stopped, and a fresh room afterwards answered its offer correctly. (It did so once the test link's
  clock was moved: that clock stands still, so the fuzz had used up the 250 sends.)
- **Scope:** `enabled = false`, `mod.toml` unchanged, nothing changed under `Runtime/`, `native/`, `Settings/`, `Packages/`.

## Frame budget

The limit that matters is `ModBudget.FreeSteps`, 20,000: below it a call is never stopped for its time. 18,000 is the tests' own
margin. In the suite the worst frame is 17,973, as reported. I also ran 60 random flood mixes for each role, 150 frames each,
with the link's inbox kept at 120 messages or more:

| Role | This lane: worst, mixes at or over 18,000 | Before the lane (8367fbdb4) |
|---|---|---|
| Guest, no handover traffic | 18,328, 6 of 60 | 18,659, 10 of 60 |
| Guest, an offer every frame | 18,257, 2 of 60 | 18,267, 2 of 60 |
| Host, probed every second frame | 18,377, 9 of 60 | 18,183, 9 of 60 |
| Host, probed, its battle changing every frame (needs a hook this version lacks) | 18,696, 21 of 60 | not run |

- No mix reached 20,000. The lane makes guests no worse; the host's worst rose by 194 steps.
- Work per frame without an offer is small. `facts()` and the judge run only while an offer is open, but again in every frame
  while the link refuses the answer; that is counted.
- An answer took 2,095 to 5,605 steps and was counted as 2,502 to 6,507, so the count is on the safe side.
- With 27 steps left under the tests' limit, almost any addition to the frame will fail them. Expect that at the chat and marks merges.

## Checks run

| Check | Result |
|---|---|
| `git status --short`, before and after | clean |
| `python3 -I tools/check-privacy.py` | clean, exit 0 (see finding 1) |
| `python3 -I tools/check-test-filter.py --repo ... "Multiplayer\|QuitCodes\|..."` | ok, exit 0, selects all 3 changed classes |
| `tools/tests/net_relay_tests.sh "MultiplayerHandover\|MultiplayerMod\|MultiplayerPresence\|QuitCodes\|..."` | exit 0: **297 total, 297 passed, 0 failed, 0 skipped** |
| of these | Mod 146, Presence 77, Handover 43, UiOrder 11, QuitCodes 9, SelfTestRetapGuard 8, FloatSortGuard 2, AllocationWindowsRule 1 |
| `TestRelayHandsTheRoleFromGameToGame`, real relay on loopback | passed, most 6,381 steps |
| `git diff --check 8367fbdb4..HEAD` | ok |

The relay run needs `FFXU_TEST_RELAY_BIN`; I set it to the relay's release build, and `FFXU_TEST_PRESENCE_VECTORS` too. Results:
`.scratch/unity-EditMode.H54OGrHv.xml`. Both helper processes were gone afterwards.

## Limits of this review

- The mixes, the fuzz and the reproductions ran in a throwaway harness outside Unity (Unity's Mono, the compiled FFXU assemblies,
  the Lua of each commit), not in the EditMode runner. I did not run the lane's own tests in it to compare step counts. Its source
  and the sweep output are in `/tmp/mp-host-r1`.
- No player was run, `tools/unity.sh check` was not run separately (the EditMode run compiled the tree), and the merges with chat
  and marks were not tried.
