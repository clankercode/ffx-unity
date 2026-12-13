ready 1d406d13b
# B311 msg-followups

## (a) Pin the per-tick drop (`msg_skip.rs`)
- **Decision (keep sticky):** Kept `!is_dialogue_window(elig)` sticky (`slot.eligible = false`) in `on_control_message_window`. Dropping reverts that window to unmodified Classic (never skips or speeds anything the game wouldn't) and releases `is_window_status_held` for `on_get_message_status`/`on_is_message_status3_pressed` (which do not re-read guest eligibility). Re-checking per press would let `ticks_open` advance during a menu/choice/bank-1 transition and risk an unintended fast-dismiss on return; no real unvoiced field dialogue flickers `is_dialogue_window` while open (`atel_state` 1→2, normal pad).
- **Tests:** Added `control_message_window_keeps_hold_for_state_2_and_normal_pad` and `control_message_window_drops_hold_on_menu_bank_and_choice_and_stays_sticky` driving `TO_CONTROL_MESSAGE_WINDOW` (state 1/2 + normal pad keep hold; `MENU_MAIN_MASK`, `ATEL_BANK=1`, choice `atel_flags`/`atel_mode`/`msg_sel_1e`/non-normal pad drop and stay sticky).

## (b) No stale voice length (`msg_skip.rs`, `MsgPagesTest.cs`)
- **Change:** `voice_x1_ms(win, false)` returns `-1` when `slots[win]` is inactive (never falls back to `last_closed`). Chained `TK_INIT_SCENE` (`0x0088_e070`) and `TK_MENU_JUMP_TO_LOADED_SCENE` (`0x008b_4ec0`) to clear `last_closed` on room change and load (docs updated in `abi/msg_skip.rs`, `ffx_unity_msg_skip.h`, `FfxGame.MsgSkip.cs`).
- **C# caller:** `MsgPagesTest` tracks `Page.SawVoice` (`PollVoice`) and `ResolveClosedVoiceX1Seconds`: on window close, queries `closed=false` first and falls back to `closed=true` only when `activeMs < 0 && sawVoice`.
- **Tests:** Updated `voice_x1_ms_tracks_active_and_last_closed_voiced_slots`; added `voice_x1_ms_clears_last_closed_on_room_change_and_load` and EditMode `MsgPagesTests.ResolveClosedVoiceX1HandlesInactiveMinusOneWithoutReadingStaleVoice`.

## (d) Sturdier double press (`MsgSkipTest.cs`)
- **Change:** Replaced wall-time `host.Tap` in `MsgSkipTest`'s double-press path (and Line 2 close) with update-paced `host.TapUpdates(ConfirmScan, 2)` via `DoublePressState` (`StepFrame` waits for edge 1 before queuing press 2 and stamps `_secondPressAt` on edge 2), keeping test semantics unchanged (`docs/dev-tools.md` updated). Added EditMode `MsgSkipTests.DoublePressDeliversTwoDistinctEdgesAcrossNormalAndBusyFrameRates` (60/15/10 fps). Stayed in Rust/C# (native hook + dev self-tests; no Lua surface).

## Gates & mutations
- **Native:** `clippy` clean; `test linux -p ffx-unity-core msg_skip` **21/21**; `test linux -p ffx-unity-core --lib` **621 passed, 0 failed, 2 ignored, 0 skipped**; `build linux` + `install-unity linux` ok (`sha256sum` verified, `nm -D` exports `ffxu_message_voice_x1_ms`).
- **Unity:** `unity.sh check` ok; `EditMode "MsgPages|MsgSkip|MessageSkip|MessageView|NativeExports"` **35/35**.
- **Mutations (restored):** M1 (disable per-tick drop) 20/21 (`control_message_window_drops_hold_on_menu_bank_and_choice_and_stays_sticky` failed); M2a (revert `voice_x1_ms` fallback) 19/21 (both `voice_x1_ms_*` tests failed); M2b (disable `clear_last_closed`) 20/21 (`voice_x1_ms_clears_last_closed_on_room_change_and_load` failed); M3 (revert `ResolveClosedVoiceX1Seconds` + `DoublePressHoldUpdates=1`) 6/8 (both new C# tests failed).

## Live runs (x-left, player `1d406d13b`)
- B98 `--selftest-msg-skip --devsave=27 --msg-skip-warp=77,0 --msg-skip-worker=12 --msg-skip-double-ms=50 --language=en --assume-focus --msg-trace`, **3/3 PASS in a row** (`log-scan: ok`): `20261214-082000-1567244`, `20261214-082025-1576680`, `20261214-082047-1586556` — each 2 distinct Confirm edges (`upd=104/108`), Line 2 held 602/604/601 ms, `FAST_DISMISS`, `PASS (1/1 talk, map=77)`.
- B294 `--selftest-msg-pages` (`log-scan: ok`):
  - Devsave 6 `--speed=2 --msg-trace` (`20261214-082001-1567469`): **PASS (5 pages, 0 fast, 0 skipped, 5 VOICE_HOLD)**; "Rikku!" `0.919s/0.900s`, "Blitzball!" `1.223s/1.200s`.
  - Devsave 82 `--speed=2 --pages-talk=11,13,14,3 --pages-seconds=200 --msg-trace` (`20261214-082059-1590924`): **PASS (17 pages, 0 fast, 0 skipped)**; "Yeah!" `0.619s/0.600s`.

## Cleanup
- Cleaned both boxes (`--host x-left clean --all` freed 521M; `--host x-boss clean --all` empty). Left in `.scratch/msg-followups/`: `PROMPT.md`, `STATE.md`, `REPORT.md`, and 5 cited `.key` extracts. Known gaps: none.
