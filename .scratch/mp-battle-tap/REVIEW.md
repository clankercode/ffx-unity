land with follow-ups

Lane B603 mp-battle-tap (native, read-only: watches a battle, hashes each turn, records it). Stepped-workflow review,
agentType opus-5-6. This file was written by the next lead session from the review files; the verdicts are the reviewer's.

- Round 1 at 2cf25e611: fail, 2 majors (a disarm during the battle's start; a load told as an escape) + 4 minors
  (review-1.txt). Fixes in d6be526a1.
- Round 2 at 83138b3f4: pass, 0 blockers, 0 majors, 2 minors (review-2.txt). Re-run by the reviewer: clippy clean; the whole
  native suite 0 failed, 4 ignored; battle_sync_live 4 passed, 13 of 13 turns equal in two runs; the disarmed battle A/B
  events byte-equal; EditMode with BattleSyncInteropTests 32 passed, 0 failed.
- ffxu-dev has gained no native change since this lane's base (156367325), only mp-figures in C#. The post-land check runs
  the whole native suite on the merged tree.

Follow-ups (BACKLOG):
(a) battle_sync.rs on_battle_exe: a disarm between the ARMED read and the generation read still leaves one battle marked as
    running (reproduced with gdb, a window of two short copies). Read both under one lock, keep the lock-free check in front.
(b) Header and docs/multiplayer-battle-tap.md: say that turns are always counted as under ParityV1. The desktop counts every
    call under legacy rules.

Not verified: a real flee or defeat live, boss, aeon and story battles, a player run, the Windows library loaded, FFXU
against the desktop game.
