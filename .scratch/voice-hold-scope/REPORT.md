ready a2fd00367
# B307 voice-hold-scope

## 1. Scoped voice hold (native `msg_skip`)
- **Cause:** `on_snd_get_stream_state` gated `hold_voice_end` only on `voice_hold_allowed(in_battle, cutscene_skip)`, holding menus and tutorials outside battle.
- **Change:** Extracted shared `is_dialogue_window(Eligibility)` in `native/ffx-unity-core/src/msg_skip.rs`, used by `is_eligible`, `on_control_message_window`, and `voice_hold_allowed(e, cutscene_skip)` (`!cutscene_skip && is_dialogue_window(e)`). Excludes battle (`BTL_STATUS`), menus/tutorials (`MENU_MAIN_MASK`, `MENU_DUMMY_CONTROLER_FLAG`, non-zero `ATEL_BANK`), movie subtitles, choices, and number entry; keeps hand-picked speeds and disables hold during cutscene skip. Stayed in Rust/C# (native hook + dev self-test; no Lua surface).
- **Tests (`tools/native.sh clippy` clean; `tools/native.sh test linux -p ffx-unity-core msg_skip` 18/18 passed, 0 skipped):**
  - `voice_hold_holds_eligible_dialogue_window` (×2 and hand-picked ×8; fails without `voice_hold_allowed` true, exit 101)
  - `voice_hold_does_not_hold_menu_window` (`MENU_MAIN_MASK`; fails without `!e.menu_active`, exit 101)
  - `voice_hold_does_not_hold_tutorial_window` (`MENU_DUMMY_CONTROLER_FLAG`/`TkMenuCtrlTuto`/bank 1; fails without `!e.dummy_controller`, exit 101)
  - `voice_hold_does_not_hold_in_battle` (`BTL_STATUS`; fails without `!e.in_battle`, exit 101)
  - `voice_hold_does_not_hold_while_cutscene_skip_runs` (×8 skip; fails without `!cutscene_skip`, exit 101)
  - `voice_x1_ms_tracks_active_and_last_closed_voiced_slots`
- **Mutation:** Reverted `voice_hold_allowed` to pre-B307 `!e.in_battle && !cutscene_skip`: exit 101, 3 passed / 2 failed (`voice_hold_does_not_hold_menu_window`, `voice_hold_does_not_hold_tutorial_window`).

## 2. `MsgPagesTest` voiced-line judging
- **Cause:** `MsgPagesTest` compared every unconfirmed `OpenedByPress` page against `--pages-min-ms` (1000 ms), marking valid short voiced lines closed by voice end ("Tidus: Yeah!", 0.60 s at ×1) as `FAST`.
- **Change:** Native `Slot::note_voice_end`/`last_closed` + C ABI `ffxu_message_voice_x1_ms` (`native/include/ffx_unity_msg_skip.h`, `FfxGame.MsgSkip.cs`) expose ×1 voice duration (`voice_end_ticks/30`, cap 4 s). `MsgPagesTest.IsFastPage` compares voiced lines against `voiceX1Seconds - 0.08` instead of `--pages-min-ms`, keeping `--pages-min-ms` for unvoiced pages (`docs/dev-tools.md` updated).
- **Tests:** `tools/unity.sh check` ok; `tools/unity.sh test EditMode "MsgPages|MessageSkip|MessageView|NativeExports"` 31/31 (`MsgPagesTests` 4/4, `NativeExportsTests` 1/1). Pre-B307 ablation fails 2/4 (`ShortVoicedLineClosedAtX1DurationPassesAtX1AndX2`, `UnheldVoicedLineClosingEarlyAtHighSpeedFailsAsFast`).

## Live & sweep (player `a2fd00367`, `nm -D` verified)
- Devsave 6 `--selftest-msg-pages --speed=2 --msg-trace`: **PASS (5 pages, 0 fast, 0 skipped)** on x-boss hidden ("Rikku!" `0.917s/0.900s`, "Blitzball!" `1.250s/1.233s`, 5 `VOICE_HOLD`) and x-left hidden (`log-scan: ok`).
- Devsave 82 `--selftest-msg-pages --speed=2 --pages-talk=11,13,14,3 --pages-seconds=200 --msg-trace` (x-left hidden): **PASS (17 pages, 0 fast, 0 skipped)** ("Yeah!" `0.617s/0.600s`, `log-scan: ok`).
- Devsave 6 `--selftest-cutscene-skip --msg-trace` (x-boss hidden): **PASS, 8.54 s** (≤ 9.23 s; 0 `VOICE_HOLD`, map 70 / story 113, `log-scan: ok`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/voice-hold-scope tools/xleft.sh sweep 7 15 27`: **3/3 PASS, 3 exact**, median/worst RGB 6.893/9.297.

## Cleanup & notes
- Both boxes cleaned (`--host x-left clean --all`, `--host x-boss clean --all`). Left in `.scratch/voice-hold-scope/`: `PROMPT.md`, `STATE.md`, `REPORT.md`, cited `.key` extracts, `sweep.out`.
- Known gaps: none; B294 follow-up 3 (×2 story time) untouched per brief.
