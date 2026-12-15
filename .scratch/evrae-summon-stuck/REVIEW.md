land with follow-ups
reviewed head b0567f064

# B434 evrae-summon-stuck: review (Opus, high)

The implementer reported `ready 86af31248`. ffxu-dev was merged in at d6c317692; the game.rs conflict with B432 keeps
both module calls. Three bugs were fixed, each in its own commit with a test that fails first. A docs commit follows.

## Findings

1. **Summon wait carried into later waits (fixed, f3878a480).** `summon_wait`'s tracked wait was one process-wide
   record. Only an ask from an actor whose walk was not over cleared it. Two effects:
   - A released Evrae wait stayed released for that actor and kind. The next summon's pre-walk
     `GetTargetDist(1) <= 1.5` check got 0 and skipped the walk.
   - Two one-shot asks more than 60 updates apart (system_01 handlers 7, 13, 15, 61) counted as one stuck wait.

   The fix: a wait lives only while asks come every update (gap at most 4), as the script's wait loop asks. Load,
   flee, game over, a room change and the next command all start a fresh wait.
   Tests: `asks_far_apart_are_not_one_wait`, `a_release_never_carries_into_a_later_wait`.
2. **The forced end cut off healthy battles (fixed, f84ddcb7b).** END_KIND 5 fired 3 s after the first leave of any
   battle still busy. A Load pressed during a summon's entrance at ×1, or during an Overdrive, ended the battle instead
   of waiting.
   - A kami00 summon trace at ×1 keeps the cue busy for 490+ updates. Its command state still changes at least every
     86 updates (gaps 81, 86, 1, 1, 30, 86, 81).
   - The stuck Evrae summon held all of it still (open spans in the stuck runs; the longest still span in kami00 was
     1 update, `review/still.py`).

   The fix: an always-on observer hashes the battle's command state each host update (head bytes, shown numbers,
   every actor's command/effect/cleanup/motion/move/turn/stand/df2; FNV-1a, no allocation) and counts the updates it
   held. `force_end_rule` refuses below 120 updates. That is 4 s of game time at ×1 and 1 s of wall time at ×4, and it
   scales with game speed because it counts game updates. Pause, an unfocused hold and frame steps run no update, so
   they add nothing.
   Tests: `a_battle_at_work_never_reaches_the_force_end_bound`, `a_held_battle_reaches_the_bound_and_a_change_restarts_it`,
   `outside_a_battle_nothing_is_still`, the new rule case "a battle still at work", and
   `force_end_sets_end_kind_5_and_nothing_else` (refuses at 119, sets at 120).
3. **Cancel could strand the player past the battle (fixed, 859b75584).** Cancel on the loading screen dropped the load
   at any time. Once the leave (END_FORCED=3) or the forced end (END_KIND 5) had taken, the battle was already ending,
   so Cancel left the player in the field or on results with neither the battle nor the save.
   - Before the leave or forced end takes, Cancel drops at once.
   - After it, Cancel waits 0.5 s and drops only if the battle never started to end.
   - Once the end is underway (load code ≠ 3, or the battle seen active then not), Cancel is refused and the title
     stops offering "Cancel: stay here".

   Test: `CancelNeverStrandsThePlayerPastABattleItsLeaveEnded` (before/ending/racing/stays, plus the title without
   Cancel).
4. **Docs (b0567f064).** dev-tools.md now names the stillness bound and the Cancel rule.

### Checked, no change needed

- **Other MsGetTargetDist callers get the game's own answer.** The hook answers 0 only when all of these hold: the
  asker's walk ended, `+0xdf2` is held with command 3, and the distance has not shrunk for 60 updates of continuous
  asking. cdsp02_00 and cdsp07_00 call 0x7000 only, never the held-walk path. Battle AI and other commands don't hold
  `+0xdf2` with command 3. Field workers never reach the battle hook.
- **No false trigger.** The 60-update bound counts host updates, so it holds at every game speed. Pause, unfocused and
  frame steps add no updates. A summoner still arriving shrinks the distance, which restarts the count. kami00 at ×1
  and ×4 logs no `summon-wait` line.
- **Every stuck summon is covered.** Every per-frame `GetTargetDist` wait loop in system_01 goes through the same
  rule. The rule keys on the held walk ending short, not on hiku15, so any summon or summon-like command that waits in
  those loops is covered. Only the Evrae stage was seen to end short; no other stage was traced live.
- **State per battle.** With fix 1, a wait ends when its asks stop. Battle start, flee, game over, Load and room
  change all stop them.
- **Thread safety, 0 B/frame.** Both observers run on the game main thread at the frame boundary. The state sits in a
  `Mutex` that is only ever taken on that thread. `STILL` is an atomic. Neither allocates per update.
- **END_KIND 5 is the right exit.** It goes END_STEPS → MsSetSaveData → MsBattleFree → AtelBattleEndCallback, then
  back to the field (the soft reset's own path, minus the window close of kind 6). The party's state is saved back by
  MsSetSaveData. The load then replaces the party, the flags and the music anyway.
- **Soft-reset guard.** It mirrors `MsCheckSoftResetOk` and is unchanged.
- **No double-fire with B148 or B106.**
  - B148's leave sets END_FORCED only when not busy, and the forced end is a separate later request through the same
    LoadWait.
  - B106's `LoadingWaitRule` only decides whether the loading screen counts a wait. It writes no battle state.

## Checks (on f84ddcb7b + 859b75584; b0567f064 is docs only)

- `tools/native.sh clippy` OK; `test linux` 939/0/4 (934 before the fixes); `build linux` and `install-unity linux` OK.
- `tools/unity.sh check` OK; player build (linux64) OK.
- EditMode `LoadRoute|LoadAnywhere|Saves|Summon|Battle|SmartAutobattle|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`:
  474 total, 471 passed, 0 failed, 3 skipped.
- Live, headless on x-left, developer saves only (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/evrae-summon-stuck-review`):
  - Evrae ×1 (devsave 106, battle 52): PASS. `summon-wait … 31.89`; the aeon is drawn from update 449.
  - Evrae ×4: PASS. Same summon-wait line; the aeon is drawn from update 179.
  - kami00 ×1 (devsave 12, battle 34): PASS. The aeon is drawn from update 381; no summon-wait line.
  - Load-stuck-after (`--no-summon-wait --pose-summon-load=20`): PASS.
    - The leave answers "busy" for 3 s; then `ForceEnd at 3.0 s`, "The battle is stuck: ending it…".
    - The battle frees at 3.1 s and the load lands in hiku00 7.1 s after it was asked.
  - Ordinary summon with Load mid-animation (kami00 ×1, `--pose-summon-load=4`; asked 11 s in, aeon not yet drawn):
    PASS.
    - The leave ended the battle through the game's own end-of-battle path (END_FORCED=3).
    - The screen showed "The battle is ending…".
    - No ForceEnd and no `END_KIND 5` line; the load landed in slik04 6.0 s after it was asked.
  - kami00 ×4 with `--pose-summon-load=2`: the aeon came at update 200, before the load trigger, so this counts only as
    an ordinary ×4 summon (PASS).
- Sweep `tools/xleft.sh --host x-left sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches, worst mean RGB 9.2/255.

## Follow-ups

- Cancel after a leave has only the EditMode test. A live run that presses Cancel during "The battle is ending…" should
  show the title without "Cancel: stay here" and the load continuing. This is an owner try-in-a-build item.
- END_KIND 5 also leaves the battle's end-kind byte at `+0xd0 = 5` for the field. It is harmless before the load,
  because the load replaces it. It matters if a future path ends a battle this way without loading.
- The stillness bound (120 updates) is set from kami00 gaps of at most 86 updates. Aeon Overdrives and Grand Summons at
  ×1 were not traced. One trace with `--summon-trace` and the still.py report would confirm the margin.
- The forced-end log line `battle force end: END_KIND 5 set …` goes to the native results log, not the Unity log. The
  Unity log shows only `ForceEnd at …`. Mirroring it would make runs easier to read.

## Stills

No pictures were taken (headless self-tests). The evidence is in the run logs in `.scratch/xleft/`:
- `20261216-093843-3606429.log` (Load-stuck): from line ~2447, the busy answers, then `ForceEnd at 3.0 s`.
- `20261216-093843-3606431.log` (kami00 load mid-summon): from line 2194, `ended as an escape through the game's
  end-of-battle path`, then "The battle is ending…", and no ForceEnd.
