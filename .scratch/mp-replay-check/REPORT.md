ready 6a3f362ad

# B613 mp-replay-check: does FFXU play a desktop battle turn for turn?

**Yes, in every battle that could be compared: 9 of 9, all 157 turns, hash for hash.** This includes the rules 0x83
battle the plan waits for. FFXU played each one by the rules of its Start, with ParityV2 (B612) where they ask for it.

- `got` is FFXU's own hash and equals the desktop's `expected` in every row. No probe, and nothing of the desktop's is put
  into the hash.
- No difference was found that is the engine's.
- The evidence is narrow: two formations, very similar saves, nearly all commands are Attack, virtual clock. Five of the
  nine Starts are rebuilt. See "What this does not show".

## Item 5: Real ParityV2 Results (M4 Verdict)

**This lane's half of the M4 gate passes.** `PLAN.md` allows mixed battles (M4) only if `mp-replay-check` **and**
`mp-mixed-check` pass. The second, a live battle of a desktop game and an FFXU game, has not been run. This result is a
reason to run it, not yet a reason to open desktop battle rooms to FFXU.

| Battle | Rules | Turns equal | Commands given | The monsters' stream moved by turns, here and in the desktop's log |
|---|---|---|---|---|
| joint12 00010002 | 0x83 | **9 of 9** | 7 of 7 | 6 |
| coop5 00010001 | 3 | **15 of 15** | 10 of 10 | 6, 10, 13 |
| coop10 00010001 | 3 | **8 of 8** | 6 of 6 | 6 |
| L0b.RSsTRv, with its cheats | none | **78 of 78** | 28 of 28 | no ParityV2 |
| L0a.c3G5wb | none | **17 of 17** | 10 of 10 | no ParityV2 |
| L6.IsAFUE, with its cheats | none | **7 of 7** | 4 of 4 | no ParityV2 |

- `FFXU_DESKTOP_REPLAY_PROBE` was unset. The test asks the drive for the Start's own rules and fails if it refuses. It
  also checks that the battle is hashed under them and that the seed was put back at the barrier.
- Under ParityV2 the stream is part of each hash, so an equal hash means an equal stream.
- **ParityV2 is what was missing.** The same Starts split at turn 6 (joint12) and turn 10 (coop5) without it.
- A separate script read the hashes from the recordings again and compared them with these six tables: in all 134 turns
  `got` is what every player of the desktop battle sent.

### joint12 00010002, rules 0x83, rebuilt Start

| turn | actor, desktop | actor, here | expected | got | | streams apart |
|---|---|---|---|---|---|---|
| 1 | 4 | 4 | de302f48 | de302f48 | equal | [14, 24, 40] |
| 2 | 3 | 3 | 981e645a | 981e645a | equal | [2] |
| 3 | 21 | 21 | 3575c864 | 3575c864 | equal | [2, 4, 45] |
| 4 | 5 | 5 | a9689f6d | a9689f6d | equal | [2] |
| 5 | 22 | 22 | 282ba63b | 282ba63b | equal | [2, 4, 14, 30, 46, 62] |
| 6 | 4 | 4 | 86abb659 | 86abb659 | equal | [2] |
| 7 | 3 | 3 | 3416eea8 | 3416eea8 | equal | [2] |
| 8 | 5 | 5 | d458474e | d458474e | equal | [2] |
| 9 | 4 | 4 | 9145e6be | 9145e6be | equal | [2, 14, 24, 40] |

### coop5 00010001, rules 3, rebuilt Start

| turn | actor, desktop | actor, here | expected | got | | streams apart |
|---|---|---|---|---|---|---|
| 1 | 4 | 4 | a1f53a8c | a1f53a8c | equal | [14, 24, 40] |
| 2 | 3 | 3 | c9b4a5b3 | c9b4a5b3 | equal | [2] |
| 3 | 21 | 21 | df5f1adc | df5f1adc | equal | [2] |
| 4 | 5 | 5 | d5ef9291 | d5ef9291 | equal | [2] |
| 5 | 22 | 22 | 3dd12929 | 3dd12929 | equal | [2] |
| 6 | 3 | 3 | 083064eb | 083064eb | equal | [2, 39] |
| 7 | 21 | 21 | eeb04d55 | eeb04d55 | equal | [2] |
| 8 | 5 | 5 | 10630344 | 10630344 | equal | [2] |
| 9 | 22 | 22 | a0500bc4 | a0500bc4 | equal | [2] |
| 10 | 3 | 3 | 8c8c154c | 8c8c154c | equal | [2] |
| 11 | 5 | 5 | 7ceb3f12 | 7ceb3f12 | equal | [2] |
| 12 | 22 | 22 | 3c0513b3 | 3c0513b3 | equal | [2] |
| 13 | 3 | 3 | 68bf7382 | 68bf7382 | equal | [2] |
| 14 | 5 | 5 | c01d3653 | c01d3653 | equal | [2] |
| 15 | 3 | 3 | 0a0afeeb | 0a0afeeb | equal | [2] |

### coop10 00010001, rules 3, rebuilt Start

| turn | actor, desktop | actor, here | expected | got | | streams apart |
|---|---|---|---|---|---|---|
| 1 | 4 | 4 | 7673521b | 7673521b | equal | [14, 24, 40] |
| 2 | 3 | 3 | e19a0b41 | e19a0b41 | equal | [2] |
| 3 | 21 | 21 | 6764c656 | 6764c656 | equal | [2] |
| 4 | 5 | 5 | d1fcc652 | d1fcc652 | equal | [2] |
| 5 | 22 | 22 | 324701da | 324701da | equal | [2] |
| 6 | 4 | 4 | 5becf8d9 | 5becf8d9 | equal | [2] |
| 7 | 3 | 3 | fc39fa16 | fc39fa16 | equal | [2] |
| 8 | 4 | 4 | e64bd926 | e64bd926 | equal | [2] |

### L0b.RSsTRv, `party-invincible@0-77,always-crit@0-77`

| turn | actor, desktop | actor, here | expected | got | | streams apart |
|---|---|---|---|---|---|---|
| 1 | 1 | 1 | 57e3c664 | 57e3c664 | equal | [2] |
| 2 | 20 | 20 | 94a611ad | 94a611ad | equal | [2] |
| 3 | 22 | 22 | aedb9eb7 | aedb9eb7 | equal | [2] |
| 4 | 5 | 5 | ab6f7e83 | ab6f7e83 | equal | [2] |
| 5 | 21 | 21 | ab59b3fe | ab59b3fe | equal | [2] |
| 6 | 20 | 20 | d34067e4 | d34067e4 | equal | [2] |
| 7 | 1 | 1 | 29b890b7 | 29b890b7 | equal | [2] |
| 8 | 22 | 22 | a5cab3cb | a5cab3cb | equal | [2, 14] |
| 9 | 5 | 5 | 9e90fc8f | 9e90fc8f | equal | [2] |
| 10 | 21 | 21 | 7e08203a | 7e08203a | equal | [2] |
| 11 | 20 | 20 | ab93f41d | ab93f41d | equal | [2] |
| 12 | 1 | 1 | 898b7d33 | 898b7d33 | equal | [2] |
| 13 | 22 | 22 | b52d88fc | b52d88fc | equal | [2] |
| 14 | 5 | 5 | 08dd0dc1 | 08dd0dc1 | equal | [2] |
| 15 | 21 | 21 | 61a4c358 | 61a4c358 | equal | [2] |
| 16 | 20 | 20 | 0c0904e9 | 0c0904e9 | equal | [2] |
| 17 | 1 | 1 | e08505d4 | e08505d4 | equal | [2] |
| 18 | 22 | 22 | 4a774e60 | 4a774e60 | equal | [2] |
| 19 | 5 | 5 | f50e1bfa | f50e1bfa | equal | [2] |
| 20 | 21 | 21 | f243a5bf | f243a5bf | equal | [2] |
| 21 | 20 | 20 | fe7c83b5 | fe7c83b5 | equal | [2] |
| 22 | 1 | 1 | b5cf48de | b5cf48de | equal | [2] |
| 23 | 22 | 22 | a0aa548c | a0aa548c | equal | [2] |
| 24 | 20 | 20 | e8bfb0d3 | e8bfb0d3 | equal | [2] |
| 25 | 21 | 21 | 9909e99a | 9909e99a | equal | [2] |
| 26 | 1 | 1 | 21a46062 | 21a46062 | equal | [2] |
| 27 | 22 | 22 | 42aab8c8 | 42aab8c8 | equal | [2] |
| 28 | 21 | 21 | 4f1bea91 | 4f1bea91 | equal | [2] |
| 29 | 1 | 1 | 879b3b9b | 879b3b9b | equal | [2] |
| 30 | 22 | 22 | fc3b8432 | fc3b8432 | equal | [2] |
| 31 | 1 | 1 | 4a3a2d5a | 4a3a2d5a | equal | [2] |
| 32 | 21 | 21 | 0b515c9a | 0b515c9a | equal | [2] |
| 33 | 22 | 22 | 4b9aa0f2 | 4b9aa0f2 | equal | [2] |
| 34 | 1 | 1 | 8d6c1717 | 8d6c1717 | equal | [2] |
| 35 | 21 | 21 | b804be7f | b804be7f | equal | [2] |
| 36 | 22 | 22 | aa2e09ea | aa2e09ea | equal | [2, 4, 30, 62] |
| 37 | 1 | 1 | 2c54c76b | 2c54c76b | equal | [2] |
| 38 | 21 | 21 | 245fd72b | 245fd72b | equal | [2] |
| 39 | 22 | 22 | 42315f45 | 42315f45 | equal | [2] |
| 40 | 1 | 1 | 1af3fb2e | 1af3fb2e | equal | [2] |
| 41 | 21 | 21 | 740f979e | 740f979e | equal | [2] |
| 42 | 22 | 22 | faaf6923 | faaf6923 | equal | [2] |
| 43 | 1 | 1 | 8d64fb47 | 8d64fb47 | equal | [2] |
| 44 | 21 | 21 | 69e0b56f | 69e0b56f | equal | [2] |
| 45 | 22 | 22 | da96c9d3 | da96c9d3 | equal | [2] |
| 46 | 1 | 1 | ffdccbca | ffdccbca | equal | [2] |
| 47 | 21 | 21 | 343e2ca5 | 343e2ca5 | equal | [2, 4, 29, 61] |
| 48 | 22 | 22 | 9cfd17e9 | 9cfd17e9 | equal | [2] |
| 49 | 1 | 1 | 77c8f043 | 77c8f043 | equal | [2] |
| 50 | 21 | 21 | 172349ae | 172349ae | equal | [2, 4, 29, 61] |
| 51 | 1 | 1 | b33e81f3 | b33e81f3 | equal | [2] |
| 52 | 22 | 22 | 5ff47a15 | 5ff47a15 | equal | [2] |
| 53 | 1 | 1 | 575420d3 | 575420d3 | equal | [2, 21, 37] |
| 54 | 21 | 21 | 5640be0f | 5640be0f | equal | [2] |
| 55 | 22 | 22 | ee55ee32 | ee55ee32 | equal | [2] |
| 56 | 1 | 1 | ceebf82c | ceebf82c | equal | [2] |
| 57 | 21 | 21 | 3376a136 | 3376a136 | equal | [2] |
| 58 | 22 | 22 | 780ad6e6 | 780ad6e6 | equal | [2] |
| 59 | 1 | 1 | bcd9ed65 | bcd9ed65 | equal | [2] |
| 60 | 22 | 22 | 7a8d1162 | 7a8d1162 | equal | [2] |
| 61 | 21 | 21 | 48c91550 | 48c91550 | equal | [2] |
| 62 | 1 | 1 | b1dafdda | b1dafdda | equal | [2] |
| 63 | 22 | 22 | c04cc8c2 | c04cc8c2 | equal | [2] |
| 64 | 21 | 21 | 1f5f8993 | 1f5f8993 | equal | [2] |
| 65 | 1 | 1 | 07c8a0eb | 07c8a0eb | equal | [2] |
| 66 | 22 | 22 | c320456c | c320456c | equal | [2] |
| 67 | 21 | 21 | 65ddfc54 | 65ddfc54 | equal | [2] |
| 68 | 1 | 1 | 99d33766 | 99d33766 | equal | [2] |
| 69 | 22 | 22 | ac026f34 | ac026f34 | equal | [2] |
| 70 | 21 | 21 | 425de573 | 425de573 | equal | [2] |
| 71 | 1 | 1 | c234b5ff | c234b5ff | equal | [2] |
| 72 | 22 | 22 | 3f1755d4 | 3f1755d4 | equal | [2] |
| 73 | 21 | 21 | 1ad84312 | 1ad84312 | equal | [2] |
| 74 | 1 | 1 | 603e1b48 | 603e1b48 | equal | [2] |
| 75 | 22 | 22 | f4d6ff4e | f4d6ff4e | equal | [2] |
| 76 | 1 | 1 | 118f821b | 118f821b | equal | [2] |
| 77 | 21 | 21 | 9152f803 | 9152f803 | equal | [2] |
| 78 | 22 | 22 | d2efd530 | d2efd530 | equal | [2] |

"streams apart": the random streams that differ after that turn's update. They are not hashed. Stream 2 is the shared
word that ParityV2 takes the monsters off, and it is meant to be apart.

## Review 1

| # | What was done |
|---|---|
| m1 | `ffxu_battle_sync_submit` is declared with `point`. Each (turn, actor) counts its commands from 1. A command goes in once its turn is at most 64 ahead, so L0b's five commands after turn 64 are taken. An `UNFIT` event is printed with its turn, actor, point and reason, and ends the replay. None came. |
| m2 | `FFXU_DESKTOP_REPLAY_BLOCK` fails for a battle that is not hex, is not in the recording or has its own Start. Tried on the real recordings with `65538`, `0x00010002` and L6's battle: exit 101 each, with the reason. |
| m3 | `Hashed` keeps the stream. `differs` names it, and `cues_for` counts it under ParityV2. A `state` line of any other length is refused. |
| m4 | Each cheat write is checked when it is made. The end state is compared with what the last turn played asks for, after the table and the verdict. L6 with `party-invincible@3-9`, which panicked before, gives 7 of 7. |
| m5 | Added below, first point of "What this does not show". |
| m6 | `FFX_NO_STEAM=1` is asserted before a game starts, in the parent and in the child. |

m7 and m8 were not asked for and are not done. An ordinary run still shows the two skipped tests as passed; the SKIP lines
need `--nocapture`.

Also changed: one step may take 120 s of wall clock instead of 20 s, because this machine is often loaded.

## Verdicts

| Recording | Rules | Start | Verdict |
|---|---|---|---|
| `mp-mixed` joint12 00010002 | 0x83 | rebuilt | **equal for all 9 turns** |
| coop5 00010001 | 3 | rebuilt | **equal for all 15 turns** |
| coop10 00010001 | 3 | rebuilt | **equal for all 8 turns** |
| coop6 00010002 | 1 | rebuilt | **equal for all 5 turns** |
| coop6 00080002 | 1 | rebuilt | **equal for all 4 turns** |
| `mp-hosthand` L0b.RSsTRv, `bot-HLBot.jsonl` | none | recorded | **equal for all 78 turns**, with the driver's two cheats on |
| L0a.c3G5wb, `bot-HLBot.jsonl` | none | recorded | **equal for all 17 turns** |
| L0a.572f4Z, `bot-HLBot.jsonl` | none | recorded | **equal for all 14 turns** |
| L6.IsAFUE, `bot-HLBot.jsonl` | none | recorded | **equal for all 7 turns**, with the driver's two cheats on from turn 3 |
| L0b.RSsTRv, `proxy-24.jsonl` | - | no bytes | not comparable: no relayed message has its bytes |
| joint12, the 0xA3 duels | 0xA3 | no bytes | left out, as asked |
| joint12 00030002 (25 turns) | 0x83 | no bytes | not comparable: a guest's log, no dump of the host's save |
| coop13, all 4 battles | 3 | no bytes | not comparable: the same |

## What this does not show

- **Only joint12, coop5 and coop10 test ParityV2.** In none of the six other battles did a monster draw at random in its
  action handler, so they could not have split for want of it. All four recorded Starts are 00dd0002, where no monster
  does so by the desktop's design document. In the two coop6 battles monster 0x16, the one that draws, has no turn.
- **Those three have five private draws between them**, all by that one monster in one formation (00dd0000).
- **No ParityV2 battle has a recorded Start.** Their three Starts are rebuilt (see below).
- Formations 00dd0002 and 00dd0000 only (kino01_02, kino01_00), and saves with nearly the same party.
- **Commands: 74 Attacks (0x3000), 4 Cures (0x3021, all in joint12 00010002) and one with no entry** (coop6 00010002, turn
  2, Kimahri). No attack magic, item, summon, switch or Overdrive. No (turn, actor) has two commands, so a second menu
  point is tested with made-up commands only.
- No Rally, Full party, Pursuers, forced first strike or duel.
- Virtual clock only. The desktop ran on its own real one.
- Nothing went over a network, and no desktop game took part live.
- The save after the battle was not compared.

**Worth asking the ffx-multiplayer session for:** one 0x83 battle recorded by a proxy that keeps large frames, with attack
magic, an item and a switch in it. That removes the rebuilding and most of the limits above.

## How the replays are set up

1. **L0b: the bot's log, not the proxy's.** The 1 Start, 28 commands and 78 hashes are in `bot-HLBot.jsonl`.
2. **Cheats.** The desktop's test driver switched debug cheats on in L0b and L6. No message carries them, so a replay
   needs them named (`FFXU_DESKTOP_REPLAY_CHEATS`). Which ones and when comes from the driver's own files:
   - L0b: `invincible_ply` and `always_crit`, both answered ok (`battle-l0.json`). They were switched off when the driver
     gave up at 14:54:21Z, between turn 77 (14:54:20Z) and turn 78 (14:54:23Z).
   - L6: `invincible_ply` and `always_99999_dmg` (`pair.json`), after its mark at 15:58:07Z: between turn 2 (:06) and
     turn 3 (:08).
   - L0a.c3G5wb: both refused, so none. L0a.572f4Z: its driver crashed before writing that file; it is equal without.
   - Without them L0b split at turn 3 and L6 at turn 4.
3. **Rebuilt Starts.** The proxy logged only the length of large frames. The seed, label and rules come from the host's own
   log. In the four recordings that have both, the logged seed equals the one sent. The save block is a dump of the
   host's save:
   - joint12: dumped 18 s before the battle. coop6: dumped after the battle before it.
   - coop5 and coop10: joint12's dump, from another run that loaded the same save slot. Weaker, but every turn is equal.
   - Assumed: no forced first strike and encounter bytes 0, 0, as in the four recorded Starts.

```
J=<notes>/mp-mixed/joint12/evidence/run.I1WdLhdB
FFXU_DESKTOP_REPLAY=$J/frames-24.jsonl FFXU_DESKTOP_REPLAY_TRACE=$J/module-full-24-L1.log \
FFXU_DESKTOP_REPLAY_BLOCK=00010002=$J/C1-post-24.bin \
tools/native.sh test linux --test desktop_replay -- --nocapture --test-threads=1
```

## Without ParityV2 (items 1 to 4, before B612)

joint12 split at turn 6 and coop5 at turn 10, each right after monster 0x16's move:

```
FIRST SPLIT: turn 6
  actor 0x03 overdrive: desktop [21, 64], here [27, 64]
  actor 0x03 HP/MP: desktop [b9, 05, 00, 00, 02, 01, 00, 00], here [22, 05, 00, 00, 02, 01, 00, 00]
  actor 0x04 HP/MP: desktop [02, 0b, 00, 00, 46, 00, 00, 00], here [b8, 09, 00, 00, 46, 00, 00, 00]
  actor 0x05 HP/MP: desktop [f4, 06, 00, 00, fc, 00, 00, 00], here [00, 06, 00, 00, fc, 00, 00, 00]
```

```
FIRST SPLIT: turn 10
  actor 0x03 HP/MP: desktop [17, 05, 00, 00, 02, 01, 00, 00], here [6c, 06, 00, 00, 02, 01, 00, 00]
```

The desktop's monster drew from the private stream there and FFXU from `brnd[2]`. With the desktop's word put into
`brnd[2]` both were equal to the end, which pointed at ParityV2 before it was here. The probe still works on the merged
code: joint12, the first 9 of 9 turns are equal (PROBE; the hash is compared with the desktop's stream in it).

coop10 was equal without ParityV2 by luck: its one private draw came out the same. The tables are in this file at
65d0e0d05.

## The merges

- `lane/mp-battle-drive` at c804d29f5: no conflict.
- `lane/mp-ai-stream` at d73911e84: one conflict, the comment of `ffxu_battle_sync_arm` in `ffx_unity_core.h`. It has the
  first lane's sentences on turn counting and the second's "Returns 1, or 0 ...". `after-merge.patch` is in the same
  merge: `battle_sync_ai_stream.rs` declares `point` and passes the recording's.

## Checks

On the merged code, with `desktop_replay.rs` as committed (every log has the same sha256):

- `tools/native.sh clippy`: exit 0.
- `tools/native.sh test linux --test desktop_replay`, no variables: exit 0, 10 passed. The two that need a recording did nothing.
- `tools/native.sh test linux --test battle_sync_ai_stream -- --test-threads=1`: exit 0, 3 passed. One of them, the real-clock test, only says SKIP: it needs `FFXU_AI_STREAM_REAL_CLOCK`.
- The nine battles, L6 with the longer cheat, and the joint12 probe: exit 0, 11 runs.
- `python3 -I tools/check-privacy.py`: clean.
- **Not run on the merged code:** the whole native suite, `battle_sync_drive` by itself, `tools/unity.sh check`. The whole
  suite did not pass before the merges either (exit 101 twice, load 47 to 136): `ap_share` ran past its 120 s, and two
  `battle_sync_drive` tests past the 20 s they allow a step. Each passed in another run. Load as the cause is likely,
  not proven.
- No recording, save block or desktop log is in the work tree or a commit. The tap's own recording goes to the temporary folder
  and is deleted with each run. `upstream/` is untouched.
- Left in `.scratch/mp-replay-check/`, not in git: the logs of these runs (`item5/`), those of items 1 to 4 (`final/` and the
  loose ones) and the scripts that made them (`item5.sh`, `more5.sh`, `recheck.py`, `report5.py`).

## Tables of the other battles

### L0a.c3G5wb

| turn | actor, desktop | actor, here | expected | got | | streams apart |
|---|---|---|---|---|---|---|
| 1 | 1 | 1 | 9a5b192d | 9a5b192d | equal | [2, 21, 37] |
| 2 | 4 | 4 | 4f2260cb | 4f2260cb | equal | [2] |
| 3 | 5 | 5 | c2ebaf10 | c2ebaf10 | equal | [2] |
| 4 | 20 | 20 | be0eb9d4 | be0eb9d4 | equal | [2, 4, 14, 28, 44, 60] |
| 5 | 1 | 1 | 60298adb | 60298adb | equal | [2] |
| 6 | 4 | 4 | 05b72009 | 05b72009 | equal | [2] |
| 7 | 22 | 22 | daefddc4 | daefddc4 | equal | [2] |
| 8 | 5 | 5 | cc7cfefc | cc7cfefc | equal | [2] |
| 9 | 21 | 21 | 430fbcca | 430fbcca | equal | [2] |
| 10 | 1 | 1 | 851debc7 | 851debc7 | equal | [2] |
| 11 | 4 | 4 | 6268553c | 6268553c | equal | [2] |
| 12 | 22 | 22 | ea8d7470 | ea8d7470 | equal | [2] |
| 13 | 5 | 5 | 650c0250 | 650c0250 | equal | [2] |
| 14 | 21 | 21 | 7e421377 | 7e421377 | equal | [2] |
| 15 | 4 | 4 | 2020e98b | 2020e98b | equal | [2] |
| 16 | 22 | 22 | 16359793 | 16359793 | equal | [2] |
| 17 | 21 | 21 | 133d3210 | 133d3210 | equal | [2] |

### L6.IsAFUE, `party-invincible@3-,damage-99999@3-`

| turn | actor, desktop | actor, here | expected | got | | streams apart |
|---|---|---|---|---|---|---|
| 1 | 20 | 20 | 3ea7aa73 | 3ea7aa73 | equal | [2, 4, 14, 28, 44, 60] |
| 2 | 1 | 1 | 47c3d007 | 47c3d007 | equal | [2] |
| 3 | 4 | 4 | 6eddf1d0 | 6eddf1d0 | equal | [2] |
| 4 | 22 | 22 | f798b0a3 | f798b0a3 | equal | [2] |
| 5 | 21 | 21 | 9f966920 | 9f966920 | equal | [2] |
| 6 | 1 | 1 | f664be4e | f664be4e | equal | [2] |
| 7 | 4 | 4 | f700371f | f700371f | equal | [2] |

### L0a.572f4Z

| turn | actor, desktop | actor, here | expected | got | | streams apart |
|---|---|---|---|---|---|---|
| 1 | 20 | 20 | 0d251a60 | 0d251a60 | equal | [2, 4, 14, 28, 44, 60] |
| 2 | 1 | 1 | 86528fa5 | 86528fa5 | equal | [2] |
| 3 | 4 | 4 | 4f60da42 | 4f60da42 | equal | [2] |
| 4 | 22 | 22 | 437b4fc2 | 437b4fc2 | equal | [2] |
| 5 | 5 | 5 | 0c76b0c0 | 0c76b0c0 | equal | [2] |
| 6 | 21 | 21 | 2b99276c | 2b99276c | equal | [2] |
| 7 | 20 | 20 | 4d5835b1 | 4d5835b1 | equal | [2] |
| 8 | 1 | 1 | 66f9fd15 | 66f9fd15 | equal | [2] |
| 9 | 4 | 4 | e55e2790 | e55e2790 | equal | [2] |
| 10 | 22 | 22 | fc365e87 | fc365e87 | equal | [2] |
| 11 | 21 | 21 | d8fd3a9c | d8fd3a9c | equal | [2] |
| 12 | 4 | 4 | bf0ea878 | bf0ea878 | equal | [2] |
| 13 | 22 | 22 | 5d3a3246 | 5d3a3246 | equal | [2] |
| 14 | 21 | 21 | f748a395 | f748a395 | equal | [2] |

### coop6 00010002, rules 1, rebuilt Start

| turn | actor, desktop | actor, here | expected | got | | streams apart |
|---|---|---|---|---|---|---|
| 1 | 4 | 4 | 87b186f4 | 87b186f4 | equal | [] |
| 2 | 3 | 3 | 4eab5aec | 4eab5aec | equal | [2] |
| 3 | 21 | 21 | 769107f8 | 769107f8 | equal | [2, 4, 45] |
| 4 | 5 | 5 | b749eb9a | b749eb9a | equal | [2] |
| 5 | 4 | 4 | 3a4e0b7a | 3a4e0b7a | equal | [2] |

### coop6 00080002, rules 1, rebuilt Start

| turn | actor, desktop | actor, here | expected | got | | streams apart |
|---|---|---|---|---|---|---|
| 1 | 4 | 4 | db0096f6 | db0096f6 | equal | [14, 24, 40] |
| 2 | 3 | 3 | 70647880 | 70647880 | equal | [2] |
| 3 | 5 | 5 | d182ab37 | d182ab37 | equal | [2] |
| 4 | 4 | 4 | 47e4c4fd | 47e4c4fd | equal | [2] |
