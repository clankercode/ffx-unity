ready f610e862a

# B613 mp-replay-check: does FFXU play a desktop battle turn for turn?

**Yes, as far as these recordings can show.** Nine desktop battles could be compared:

- Six are equal on every turn, hash for hash: the four with a recorded Start (two of them only with the desktop driver's
  debug cheats switched on here too) and two rebuilt ones under rules 1.
- Three are under ParityV2, which this build does not have. One is equal on all 8 turns anyway. Two split where a monster
  draws from the private stream, and are equal to the end when they are given the desktop's stream (a probe, no replay).

No difference was found that is the engine's. Two limits matter:

- **The rules 0x83 battle the plan waits for has no Start in its recording.** The proxy logged only the length of large
  frames. It was replayed from a Start rebuilt from the desktop's log and a save dump. It splits at turn 6 without
  ParityV2, as expected. **The real answer needs B612 (item 5, open).**
- The evidence is narrow: two formations, very similar saves, nearly all commands are Attack. See "What this does not show".

## Verdicts

| Recording | Rules | Start | Verdict |
|---|---|---|---|
| `mp-hosthand` L0b.RSsTRv, `bot-HLBot.jsonl` | none | recorded | **equal for all 78 turns**, with the driver's two cheats on |
| L0b.RSsTRv, `proxy-24.jsonl` | - | no bytes | not comparable: no relayed message has its bytes |
| L0a.c3G5wb, `bot-HLBot.jsonl` | none | recorded | **equal for all 17 turns** |
| L0a.572f4Z, `bot-HLBot.jsonl` | none | recorded | **equal for all 14 turns** |
| L6.IsAFUE, `bot-HLBot.jsonl` | none | recorded | **equal for all 7 turns**, with the driver's two cheats on from turn 3 |
| `mp-mixed` joint12 00010002 | 0x83 | rebuilt | **equal up to turn 5 of 9**; the split is the missing ParityV2 |
| joint12, the 0xA3 duels | 0xA3 | no bytes | left out, as asked |
| joint12 00030002 (found in the file: 25 turns) | 0x83 | no bytes | not comparable: a guest's log, no dump of the host's save |
| coop13, all 4 battles | 3 | no bytes | not comparable: the same |
| coop5 00010001 | 3 | rebuilt | **equal up to turn 9 of 15**; the split is the missing ParityV2 |
| coop10 00010001 | 3 | rebuilt | **equal for all 8 turns** |
| coop6 00010002 | 1 | rebuilt | **equal for all 5 turns** |
| coop6 00080002 | 1 | rebuilt | **equal for all 4 turns** |

A scan of every `.jsonl` under the desktop project's notes found four files with a Start's bytes: the four bot logs above.

## What differed from the brief

1. **L0b: the bot's log, not the proxy's.** The 1 Start, 28 commands and 78 hashes are in `bot-HLBot.jsonl`.
2. **Cheats.** The desktop's test driver switched debug cheats on in L0b and L6. No message carries them, so a replay
   needs them named (`FFXU_DESKTOP_REPLAY_CHEATS`). Which ones and when comes from the driver's own files:
   - L0b: `invincible_ply` and `always_crit`, both answered ok (`battle-l0.json`). They were switched off when the driver
     gave up at 14:54:21Z, between turn 77 (14:54:20Z) and turn 78 (14:54:23Z).
   - L6: `invincible_ply` and `always_99999_dmg` (`pair.json`), after its mark at 15:58:07Z: between turn 2 (:06) and
     turn 3 (:08).
   - L0a.c3G5wb: both refused, so none. L0a.572f4Z: its driver crashed before writing that file; it is equal without.
3. **Rebuilt Starts.** The seed, label and rules come from the host's own log. In the four recordings that have both, the
   logged seed equals the one sent. The save block comes from a dump of the host's save:
   - joint12: dumped 18 s before the battle. coop6: dumped after the battle before it.
   - coop5 and coop10: joint12's dump, from another run that loaded the same save slot. Weaker, but turn 1 decides.
   - Assumed: no forced first strike and encounter bytes 0, 0, as in the four recorded Starts.
   - **Turn 1's hash was equal in all five.** It covers every actor's HP, MP, gauge, statuses and CTB, not the whole block.

## Splits: proven, and guessed

### joint12 00010002 (0x83), turn 6

```
FIRST SPLIT: turn 6
  actor 0x03 overdrive: desktop [21, 64], here [27, 64]
  actor 0x03 HP/MP: desktop [b9, 05, 00, 00, 02, 01, 00, 00], here [22, 05, 00, 00, 02, 01, 00, 00]
  actor 0x04 HP/MP: desktop [02, 0b, 00, 00, 46, 00, 00, 00], here [b8, 09, 00, 00, 46, 00, 00, 00]
  actor 0x05 HP/MP: desktop [f4, 06, 00, 00, fc, 00, 00, 00], here [00, 06, 00, 00, fc, 00, 00, 00]
```

Proven:
- The three party members' HP and Kimahri's gauge differ. These are the results of turn 5, the move of monster 0x16.
- In turn 5 the desktop's monster script drew once, and from the private stream (its log: `pby=[c3b2w7e2a22:1]`, the
  stream from 4fb72a95 to 2189c278, which is one step of the protocol's generator). It is the first private draw of the
  battle.
- This build has no private stream: such draws come from `brnd[2]`, which had another value here (stream 2 is apart).
- **That is all that is missing.** With `brnd[2]` set to the desktop's private stream before each turn
  (`FFXU_DESKTOP_REPLAY_PROBE=1`), the first 9 of 9 turns are equal (PROBE; the hash is compared with the desktop's stream in it).

Not proven: which of the two script calls it was, `Native_Random16` `0x00857680` or `Native_Random` `0x00857400`. The
desktop's design document says the first. Neither is at fault: both do what the original does.

### coop5 00010001 (rules 3), turn 10

```
FIRST SPLIT: turn 10
  actor 0x03 HP/MP: desktop [17, 05, 00, 00, 02, 01, 00, 00], here [6c, 06, 00, 00, 02, 01, 00, 00]
```

The same cause. The desktop's private draws are in turns 5, 9 and 12 (told at 6, 10 and 13). FFXU came out the same at the
first and not at the second. With the probe, the first 15 of 15 turns are equal (PROBE; the hash is compared with the desktop's stream in it).

coop10 is equal on all 8 turns without ParityV2, but **by luck**: the desktop's log has one private draw there too, in
turn 5, and FFXU's draw from `brnd[2]` came out the same. It is no evidence that ParityV2 can be left out.

### L0b and L6 without the cheats

- L0b split at turn 3: Wakka (4) lost HP here and not on the desktop. With the cheats on to the end it split at turn 78
  instead: Yuna (1) lost HP on the desktop and not here, just after they went off. With the right turns, 78 of 78.
- L6 split at turn 4: monster 0x14 died on the desktop and not here. With the cheats from turn 3, 7 of 7.

Proven: these cheats at these turns make every hash equal. In L0b, whether `always_crit` went off at turn 77 as well
makes no difference to the hashes.

### Random streams (not hashed)

Where the desktop's log has them, all 68 streams were compared too. Stream 2 is apart nearly always, as the design says.
Up to a split, the others are apart in single turns and equal again in the next. A likely reason, not proven: they are read here after
the whole update, and on the desktop at the hash.

## What this does not show

- Formations 00dd0002 and 00dd0000 only (kino01_02, kino01_00), and saves with nearly the same party.
- **Commands: 74 Attacks (0x3000), 4 Cures (0x3021, all in joint12 00010002) and one command with no entry** (coop6 00010002,
  turn 2, Kimahri). No attack magic, item, summon, switch or Overdrive.
- No Rally, Full party, Pursuers, forced first strike or duel.
- Virtual clock only. The desktop ran on its own real one.
- In the rules 3 and 0x83 battles this build cannot make the desktop's hash. There the hash is worked out from FFXU's
  state with the desktop's own private stream in it ("equal, with the desktop's stream"). `got` is FFXU's hash without it.
- The other battles of the coop5, coop6 and coop10 runs were not tried. The brief does not name these runs; one or two
  battles of each were taken as extra evidence.
- The save after the battle was not compared.

## Item 5: open, waits for B612

`lane/mp-ai-stream` is not in `ffxu-dev`. Once it is merged in here, run the 0x83 battle again without the probe. The test
then asks for the real rules by itself, and `got` must equal `expected` in all 9 turns. The test reads B612's longer
`state` line, checked with a made-up line only, not against that lane's build. Then coop5 (15 turns).

```
J=<notes>/mp-mixed/joint12/evidence/run.I1WdLhdB
FFXU_DESKTOP_REPLAY=$J/frames-24.jsonl FFXU_DESKTOP_REPLAY_TRACE=$J/module-full-24-L1.log \
FFXU_DESKTOP_REPLAY_BLOCK=00010002=$J/C1-post-24.bin \
tools/native.sh test linux --test desktop_replay -- --nocapture --test-threads=1
```

**Worth asking the ffx-multiplayer session for:** one 0x83 battle recorded by a proxy that keeps large frames, with attack
magic, an item and a switch in it. That removes the rebuilding and most of the limits above.

## Checks

- `tools/native.sh test linux --test desktop_replay`, on the committed file:
  - without the variable: `test result: ok. 7 passed; 0 failed; 0 ignored; 0 measured; 0 filtered out; finished in 0.00s`. The two tests that need a recording say SKIP and why.
  - with each recording above: exit 0 (15 runs with the one before, the probes included). The test prints its verdict and fails only on what it cannot read or play.
- `tools/native.sh clippy`: exit 0. `python3 -I tools/check-privacy.py`: clean.
- **`tools/native.sh test` (everything, no recording named) did not pass here: exit 101 in both of two runs**, on a machine
  with a load average of 47 to 136. This lane's tests passed in run 2; run 1 stopped before them.
  The failures are in files this lane does not change:
  - Run 1 stopped at `ap_share`: its battle was not over after the test's 120 s. In run 2 `ap_share` passed.
  - Run 2 (`--no-fail-fast`, to the end) failed in two tests of `battle_sync_drive`,
    `a_battle_held_at_the_barrier_begins_from_the_starts_seed` and `a_battle_is_replayed_from_its_start_and_its_commands`.
    Both ran into the 20 s of wall clock the test allows one `step`, while the game was loading.
  - `battle_sync_drive` once more by itself: exit 0, 12 of 12.
  - Load as the cause is likely, not proven: no run was made on the commit before this lane's.
- `desktop_replay` allows one step the same 20 s, so with a recording named it can fail the same way on a busy machine.
  It did not in the 14 runs here.
- No recording, save block or log is in the work tree or a commit. The tap's own recording goes to the temporary folder
  and is deleted with each run. `upstream/` is untouched.

## Tables

"streams apart": the random streams that differ after that turn's update.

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

### joint12 00010002, rules 0x83, rebuilt Start, no ParityV2 here

| turn | actor, desktop | actor, here | expected | got | | streams apart |
|---|---|---|---|---|---|---|
| 1 | 4 | 4 | de302f48 | affa5189 | equal, with the desktop's stream | [14, 24, 40] |
| 2 | 3 | 3 | 981e645a | cb0fb5ff | equal, with the desktop's stream | [2] |
| 3 | 21 | 21 | 3575c864 | 0c0c372d | equal, with the desktop's stream | [2, 4, 45] |
| 4 | 5 | 5 | a9689f6d | 701f7358 | equal, with the desktop's stream | [2] |
| 5 | 22 | 22 | 282ba63b | 18f291ea | equal, with the desktop's stream | [2, 30] |
| 6 | 4 | 4 | 86abb659 | e4475748 | DIFFERS | [2, 4, 14, 30, 46, 62] |
| 7 | 3 | 3 | 3416eea8 | 03db4c79 | DIFFERS | [2, 4, 14, 30, 46, 62] |
| 8 | 5 | 5 | d458474e | 168a66a3 | DIFFERS | [2, 4, 14, 30, 46, 62] |
| 9 | 4 | 4 | 9145e6be | 8f5cd6fb | DIFFERS | [2, 4, 14, 24, 30, 40, 46, 62] |

### joint12 00010002 with the probe (no replay)

| turn | actor, desktop | actor, here | expected | got | | streams apart |
|---|---|---|---|---|---|---|
| 1 | 4 | 4 | de302f48 | affa5189 | equal, with the desktop's stream | [14, 24, 40] |
| 2 | 3 | 3 | 981e645a | cb0fb5ff | equal, with the desktop's stream | [2] |
| 3 | 21 | 21 | 3575c864 | 0c0c372d | equal, with the desktop's stream | [2, 4, 45] |
| 4 | 5 | 5 | a9689f6d | 701f7358 | equal, with the desktop's stream | [2] |
| 5 | 22 | 22 | 282ba63b | 18f291ea | equal, with the desktop's stream | [2, 4, 14, 30, 46, 62] |
| 6 | 4 | 4 | 86abb659 | e2568965 | equal, with the desktop's stream | [2] |
| 7 | 3 | 3 | 3416eea8 | cc5a705c | equal, with the desktop's stream | [2] |
| 8 | 5 | 5 | d458474e | 0d0bdd3e | equal, with the desktop's stream | [2] |
| 9 | 4 | 4 | 9145e6be | a59f4b8e | equal, with the desktop's stream | [2, 14, 24, 40] |

### coop5 00010001, rules 3, rebuilt Start, no ParityV2 here

| turn | actor, desktop | actor, here | expected | got | | streams apart |
|---|---|---|---|---|---|---|
| 1 | 4 | 4 | a1f53a8c | 72935e50 | equal, with the desktop's stream | [14, 24, 40] |
| 2 | 3 | 3 | c9b4a5b3 | ebfaaf87 | equal, with the desktop's stream | [2] |
| 3 | 21 | 21 | df5f1adc | 0951f140 | equal, with the desktop's stream | [2] |
| 4 | 5 | 5 | d5ef9291 | 6965f4a1 | equal, with the desktop's stream | [2] |
| 5 | 22 | 22 | 3dd12929 | 5d6ca549 | equal, with the desktop's stream | [2] |
| 6 | 3 | 3 | 083064eb | 115a10dc | equal, with the desktop's stream | [2, 39] |
| 7 | 21 | 21 | eeb04d55 | 0045547a | equal, with the desktop's stream | [2] |
| 8 | 5 | 5 | 10630344 | 96762ad3 | equal, with the desktop's stream | [2] |
| 9 | 22 | 22 | a0500bc4 | 8d661e53 | equal, with the desktop's stream | [2] |
| 10 | 3 | 3 | 8c8c154c | 8b9fd937 | DIFFERS | [2, 46, 62] |
| 11 | 5 | 5 | 7ceb3f12 | adc248b1 | DIFFERS | [2, 46, 62] |
| 12 | 22 | 22 | 3c0513b3 | 707c8f50 | DIFFERS | [2, 46, 62] |
| 13 | 3 | 3 | 68bf7382 | 27685a80 | DIFFERS | [2, 46, 62] |
| 14 | 5 | 5 | c01d3653 | 5765ad29 | DIFFERS | [2, 46, 62] |
| 15 | 3 | 3 | 0a0afeeb | a8001f21 | DIFFERS | [2, 46, 62] |

### coop5 00010001 with the probe (no replay)

| turn | actor, desktop | actor, here | expected | got | | streams apart |
|---|---|---|---|---|---|---|
| 1 | 4 | 4 | a1f53a8c | 72935e50 | equal, with the desktop's stream | [14, 24, 40] |
| 2 | 3 | 3 | c9b4a5b3 | ebfaaf87 | equal, with the desktop's stream | [2] |
| 3 | 21 | 21 | df5f1adc | 0951f140 | equal, with the desktop's stream | [2] |
| 4 | 5 | 5 | d5ef9291 | 6965f4a1 | equal, with the desktop's stream | [2] |
| 5 | 22 | 22 | 3dd12929 | 5d6ca549 | equal, with the desktop's stream | [2] |
| 6 | 3 | 3 | 083064eb | 115a10dc | equal, with the desktop's stream | [2, 39] |
| 7 | 21 | 21 | eeb04d55 | 0045547a | equal, with the desktop's stream | [2] |
| 8 | 5 | 5 | 10630344 | 96762ad3 | equal, with the desktop's stream | [2] |
| 9 | 22 | 22 | a0500bc4 | 8d661e53 | equal, with the desktop's stream | [2] |
| 10 | 3 | 3 | 8c8c154c | 9df14435 | equal, with the desktop's stream | [2] |
| 11 | 5 | 5 | 7ceb3f12 | 86eac923 | equal, with the desktop's stream | [2] |
| 12 | 22 | 22 | 3c0513b3 | f4db91d2 | equal, with the desktop's stream | [2] |
| 13 | 3 | 3 | 68bf7382 | d0f4452f | equal, with the desktop's stream | [2] |
| 14 | 5 | 5 | c01d3653 | f11ab5da | equal, with the desktop's stream | [2] |
| 15 | 3 | 3 | 0a0afeeb | 8c3e0132 | equal, with the desktop's stream | [2] |

### coop10 00010001, rules 3, rebuilt Start, no ParityV2 here

| turn | actor, desktop | actor, here | expected | got | | streams apart |
|---|---|---|---|---|---|---|
| 1 | 4 | 4 | 7673521b | 7b3a06e3 | equal, with the desktop's stream | [14, 24, 40] |
| 2 | 3 | 3 | e19a0b41 | d194c0f1 | equal, with the desktop's stream | [2] |
| 3 | 21 | 21 | 6764c656 | c2ebdc3e | equal, with the desktop's stream | [2] |
| 4 | 5 | 5 | d1fcc652 | a62f7c12 | equal, with the desktop's stream | [2] |
| 5 | 22 | 22 | 324701da | 6f8c5eaa | equal, with the desktop's stream | [2] |
| 6 | 4 | 4 | 5becf8d9 | ba99906f | equal, with the desktop's stream | [2] |
| 7 | 3 | 3 | fc39fa16 | 9002a340 | equal, with the desktop's stream | [2] |
| 8 | 4 | 4 | e64bd926 | a570b070 | equal, with the desktop's stream | [2] |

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
