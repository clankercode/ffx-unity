land

# mp-plugin-duels: review 3 (HEAD 3024d0de5, code c7a650289, review 2 at fd3ba8823, base 8367fbdb4)

0 blockers, 0 majors, 1 new minor. All four findings of review 2 are closed, and I found no regression. The new minor needs a
hostile crowd and a low, very steady frame rate. It can be fixed after landing.

"Probe" is a test of mine, run outside Unity on a copy. "Desktop" is the desktop mod's source, read, not run.

## Review 2's findings

| # | Status | Evidence |
|---|---|---|
| N1 Major | **Closed** | See below. |
| N2 | **Closed** | The code is unchanged, as review 2 allowed. The contract (`duels.lua:382-384`) says to send no Go within a round trip of the 120 s, and "Known" names the case. My probe still shows it: the challenger has called off, the accepter has won. |
| N3 | **Closed** | I compared the list with desktop's `StartProblem`, `TeamAPreviewProblem`, `OwnedGear` and `GearProblem`. Owned gear and its order, names, shared commands, bag and hidden pieces are all there now. `start()` says that a save changed after the preview gets the Start refused. |
| N4 | **Closed** | The lane's searches give the report's figures again: 9,007 steps for 64 messages, 11,413 for 100. My own search found less (8,981 and 11,041). `main.lua` takes 64 (`TAKE`, line 23). The report says plainly that 100 goes over. |

### N1 in detail

- **Noes to others use up neither limit.** The opponent's Declines with another duel's id are sorted out before anything is counted.
  A pick behind 8, 20 or 60 of them arrives. In a probe a whole duel reached "armed" with 57 to 63 of them ahead of the opponent's
  messages.
- **A real no still works.** The opponent's Decline of our own duel ended it in all seven phases before the fight, with 0 to 60
  other noes ahead of it, behind it or around it. A challenge that the opponent takes back is still forgotten.
- **Steps.** 98 noes and the 4,096-byte hollow stream cost 6,858 steps, wherever the stream stands. With 120 noes it is 8,310.
- **Desktop opponent, 120 to 290 challenges a second.** The lane's six cases all reach the preview. In my wider simulation 1,134 of
  1,152 duels did; the other 18 are N5.
- **The tests catch it.** On review 2's code 22 of the 293 tests fail, as the report says. 14 of my 15 mutants were caught. The last
  compares one byte less of the id, which does no harm.

## New finding

| # | Severity | Where | What | Fix |
|---|---|---|---|---|
| N5 | Minor | `duels.lua:922`; comment `:328-331`; `REPORT.md:41-42` | **Noes and a crowd together can still hold up the records, with fewer noes than the comment and the report say.** They say it takes over 16 noes in *every* frame. Every second frame is enough when the crowd sends 8 or more messages a frame. | See below. |

- **Cause.** The crowd puts the work off, so the next frame reads none of theirs. If that frame has over 16 noes, the work waits
  again, but the quiet is used up and the crowd counts again in the frame after. The two take turns until the 15 s are over.
- **Shown directly.** 10 and 20 noes in turn with 8 crowd messages a frame, at 20 fps: Decline 6 after 15.1 s. With 7 crowd messages
  the duel reaches the preview.
- **In the simulation** it took three or more members, about 250 challenges a second between them, and one of these pairs: ours 20 fps
  with desktop at 30 or 15 updates a second, or ours 30 fps with desktop at 15. Then up to three quarters of the duels ended.
  With 15 ms of jitter and frame times varying by 10 % either way, none did (576 of 576 got there).
- **Why minor.** The duel is called off, not lost, and review 2's code failed at far lower rates.
- **Fix I tried.** Keep the crowd quiet for another frame when only noes made the work wait: in line 922,
  `if crowded and (not hushed or (counts[duel.other] or 0) <= CALM) then`. Every failing case then reached the preview, all 293
  tests passed, and the dearest frame stayed at 9,007 steps. It needs a test with noes and a crowd in turn. Otherwise correct the
  comment and "Known".

## Remarks, no change needed to land

- The class takes about twice as long as before: 95 s in my run, 44 s of it in
  `TheOpponentsNoesToOthersInACrowdStayUnderTheFramesBudget`. Fewer combinations would do.
- For the battle layer: desktop also hides the challenger's pieces past sixteen of a kind when it loads the duel
  (`PvpApply.HideOverflow`). The contract gives the sixteen for the comparison only.

## Checks

| Check | Result |
|---|---|
| `git status --short`, before and after | clean |
| Scope since review 2 | only `duels.lua`, `MultiplayerDuelsTests.cs` and `REPORT.md` |
| `mod.toml` (`enabled = false`), `main.lua`, `room.lua`, `Runtime/`, `native/`, settings, packages, `upstream/` | untouched since the base |
| `REPORT.md` | 400 words, no machine path |
| `check-privacy.py` | clean, exit 0 |
| `check-test-filter.py`, the given command | ok, exit 0 |
| `tools/unity.sh check` | "FFXU compile ok", exit 0 |
| `tools/unity.sh test EditMode`, the given filter, with the vectors | exit 0; 547 tests: 543 passed, 0 failed, 4 skipped (no relay binary or relay vectors) |
| of those, `MultiplayerDuelsTests` | **293 passed, 0 skipped** |

## Not verified

- Nothing ran in a player, against a relay or in a live duel. The rates come from a simulation of desktop's rules, and the relay's
  300 messages a second is taken from the earlier reviews.
- The step counts are the worst found, not a proven maximum.
- Review 1's comparisons with desktop's codec and with zlib were not run again. The formats did not change.

For the fixer: probes in `/tmp/duels-r3/t/MultiplayerProbe*.cs` (`V9`, `S1`, `S2`, `R1` are N5; `R2` to `R5` are N1 and N4), the trial
change in `/tmp/duels-r3/try/`, mutants in `/tmp/duels-r3/mut.py`.
