land with follow-ups
reviewed head 679dcaa6b

# B307 voice-hold-scope: independent review (Opus, high)

Lane head a2fd00367 (+ REPORT 020906967, REVIEW-PROMPT 79d49b067). ffxu-dev c56322770 merged as 679dcaa6b: no
overlap with msg_skip, MsgPages or the cutscene skip. Live runs came from the 79d49b067 player. Gates were rerun
on 679dcaa6b.

## Findings

1. **Scope: no story dialogue window seen losing the hold.**
   - Every voiced (`atel_type=0x2002`) open in this review's traces held:
     - 27 in map 70, the devsave 6 cutscene and pages;
     - 15 in map 75, Belgemine's field lines in the devsave 47 tutorial run.
   - All were `bank=0 atel_flags=0`, mode 0 or 0x10, so they pass `is_dialogue_window`.
   - Real windows that do lose the hold now, all by design:
     - any window opened while a `MENU_MAIN_MASK` bit is set (menus, the tutorial controller slot 0x16, the
       menu first-read bit 0);
     - `ATEL_BANK != 0`. Only `AtelEnterMenuCallback` sets it, so this is the menu and tutorial path. I found no
       other writer, so a non-tutorial bank-1 window is a menu window;
     - the dummy controller;
     - movie subtitles (`MESSAGE_WINDOW_MODE` 1);
     - battle;
     - choice/number windows (mode 0x62). A voiced question with a choice still waits for the player's choice, so
       holding its voice end changes nothing.
   - A script that sets a menu bit during a voiced field line would drop that line's hold. None of the traced
     rooms do this. Wider proof needs a census (follow-up c).
2. **B98 / B294 rules unchanged at the press.**
   - `is_eligible` is the old conjunction exactly: `is_dialogue_window` plus fast mode, no voice, the unvoiced
     bit, no auto-advance, `msg_auto_12 == 0` and `classic_ticks > 0`. I checked this term by term against
     ffxu-dev.
   - The press path (`on_get_message_status`) still re-reads `is_eligible` and `atel_state == 2` before acting.
3. **Per-tick drop is stricter (nit, benign).**
   - The old drop in `on_control_message_window` was battle/menu/movie/dummy/bank + `atel_flags` + mode. The new
     one is the full `is_dialogue_window`, which adds: state 1/2, `msg_in_use == 1`, sel fields 0 and the normal
     pad handler.
   - The drop is sticky. A transient flicker of one of those fields mid-window now ends B98 fast-dismiss for that
     window. Before, the press-time check only skipped that one press.
   - It can't skip or speed up anything; at worst a page is not fast-dismissed.
   - Live: B98 msg-skip PASS (devsave 27, 1/1 talk, 2 FAST_DISMISS) and B294 pages PASS. No test pins the per-tick
     drop (follow-up a).
4. **ABI: correct, one stale-value nit.**
   - Sizes match: `int32_t (ffxu_game*, uint32_t, int32_t)` in the header, `i32 (*mut Game, u32, i32)` in Rust and
     `int (IntPtr, uint, int)` in C#.
   - Window ≥ 8 returns -1. The value is capped at 4000 ms (`VOICE_HOLD_CAP_MS`), and both are tested.
   - It reads only the native Tracker, never game memory.
   - Its only caller is `MsgPagesTest`, which runs only under `--selftest-msg-pages`. With the self-test off,
     nothing is called per frame.
   - The C# side has an EntryPointNotFound fallback to -1.
   - Nit: with `closed=false` on an inactive slot, it falls back to `last_closed[win]`. `last_closed` is cleared
     only by `reset()` (game stop), not by a room change or load. Self-test only, and the test asks only about
     windows that are open now (state 1/2), whose slot is active. Follow-up b.
5. **Cutscene skip (B294 fix 39a95668a) holds.**
   - `voice_hold_allowed(e, cutscene_skip)` returns false while the skip runs. `on_snd_get_stream_state` also
     returns early on `CUTSCENE_SKIP_ACTIVE` before reading anything.
   - Skip runs: 0 VOICE_HOLD lines on x-left and on x-boss.
   - x-boss elapsed 9.61 s. B294 review figures: 9.84 s before the fix, 9.23 s after; this lane's own run was
     8.54 s.
6. **Tests fail without their change.**
   - Mutation M1: `voice_hold_allowed` → `!cutscene_skip && !e.in_battle`, dropping the scope.
   - Result: 16 passed, 2 failed (`voice_hold_does_not_hold_menu_window`, `voice_hold_does_not_hold_tutorial_window`).
   - Source restored; `git diff` clean.
   - The 4 `MsgPagesTests.IsFastPage` cases pin the voiced (×1 minus 0.08 s jitter) and unvoiced rules.

## Fixes

None needed: no finding changes behaviour a player would see.

## Checks (all mine)

- **Native:**
  - `tools/native.sh clippy` clean;
  - `test linux -p ffx-unity-core msg_skip` 18/0, on 79d49b067 and again on 679dcaa6b;
  - `install-unity` ok; `nm -D` shows `ffxu_message_voice_x1_ms`.
- **Unity:**
  - `unity.sh check`: compile ok;
  - EditMode `MsgPages|MessageSkip|MessageView|NativeExports|Tutorial`: 62/62 on 79d49b067, 73/73 on 679dcaa6b
    (the new TutorialMachines tests came with the merge).
- **Live (79d49b067 player):**
  - devsave 6 `--selftest-msg-pages --speed=2 --msg-trace` (x-left): PASS, 5 pages, 0 fast, 0 skipped,
    5 VOICE_HOLD. "Rikku!" 0.893 s vs 0.866 s ×1; "Blitzball!" 1.215 s vs 1.200 s ×1.
  - devsave 6 `--selftest-cutscene-skip --msg-trace`: PASS on x-left (18.85 s, loaded box) and on x-boss
    (9.61 s), 0 VOICE_HOLD, end at map 70 / story 113.
  - devsave 6 natural ×2 (`--selftest-cutscene-skip=natural --skip-natural-speed=2`, x-boss): PASS, 35.45 s,
    5 VOICE_HOLD. B294 had 35.57 s and 5.
  - Menu/tutorial with voice at ×2: devsave 47 `--selftest-tutorial=play --battle-win --speed=2` (trace `sc=2.00`):
    PASS, 89 steps, 0 VOICE_HOLD. 17 tutorial windows opened with `bank=1`.
  - B98 msg-skip (devsave 27): FAIL on x-left. "only 1 distinct Confirm rising edge": the box ran 3 hidden players
    at 15-17 fps, so the 50 ms double press merged into one edge. PASS rerun alone on x-boss: 1/1 talk, map 77.
  - log-scan ok on every run.
- **Sweep** `xleft.sh sweep 7 15 27`: 3/3 PASS, exact map/update, means 9.18 / 6.90 / 6.68.
- **Clean-up:** both boxes cleaned (x-left 670 MB, x-boss 352 MB).

## Cost

- At ×1 the hold path returns before any eligibility read. Only `note_voice_end` runs, a few field writes per
  candidate.
- Above ×1, with voiced candidates only: up to 8 `read_eligibility` reads per `SND_GET_STREAM_STATE` call,
  about what B294 already did.
- The per-tick drop reads the full eligibility record for each eligible slot, a few more guest reads. No
  per-frame managed work.

## Follow-ups

- a. A native test driving `on_control_message_window` that pins the per-tick drop: menu bit / bank / choice drop;
  state 2 and the normal pad keep it. Decide whether the sticky drop should be re-evaluated per press instead.
- b. `voice_x1_ms`: return -1 for `closed=false` on an inactive slot. Alternatively, clear `last_closed` on room
  change or load.
- c. A census of voiced opens across story devsaves with `--msg-trace`: count any `atel_type & 0x2000` window
  with bank, menu bit or flags non-zero, to prove no story line loses the hold.
- d. On a busy box the B98 msg-skip self-test is fragile: the 50 ms double press can merge into one edge. Hold
  the press for two updates instead.

## Owner check

At ×2, voiced story lines (devsave 6, the Rikku/Blitzball talk) stay up as long as at ×1, as since B294. Voiced
lines in field talk (Belgemine before her aeon tutorial) still hold. Windows in menus and tutorial panels (the
aeon tutorial's own boxes, Esc menus) no longer wait for any voice: one Confirm moves on at once. The cutscene
skip is no slower than before. Try ×2 in a tutorial panel: it should not hang on after a sound ends.
