# Lane B73 `atel-breaks` Report

## Built & seams

- **Carried patch (`docs/upstream/ffx-script-debug-hooks.patch`, `ffx-script-debug-hooks.md`, `carried-patches.txt`):** Rust-ported `Script_Run` bypasses `Table`; added zero-cost-when-off `ffx_script::vm::bridge::debug_hook` on stores (`0x20`/`0x21`/`0x23`/`0x24`), script natives (`0x35`/`0x58`), opcode `0x40`, and `atel_remove_ctrl_work` (one relaxed load unarmed).
- **Watch (`atel_breaks.rs`, `abi/atel.rs`, `ffx_unity_atel.h`):** Parameterized `(storage0_offset, width, target)` (`0x0a00`, `u16` = `g_SaveData+0x0bec`; any `0x0000..0x0fff` storage-0 variable works). Catches stores, script natives (`symbols/ffx.sym`), and engine writes (1 read/boundary). Hits park the boundary (`request_break_pause`); `AtelView` auto-opens and claims `GameHost.HoldPause`.
- **Instruction breakpoints:** Opcode `0x40` table (`ctrl+0x64`, 4/ctrl). Applied under boundary lock when parked or next boundary when running; suppresses `mode==3` secondary passes and polling-native re-breaks; masks `0x40` in worker/disasm reads. Restores bytes exact on clear, room change (`atel_remove_ctrl_work` + boundary), close, and stop.
- **Unity & docs (`FfxGame.Atel.cs`, `AtelViewModel.cs`, `AtelView.cs`, `AtelBreaksSelfTest.cs`, `AtelViewTests.cs`, `README.md`, `docs/dev-tools.md`):** Watch bar (`Break on story change`, `becomes`, `S0+`, width, `Story: N`), gutter (`B`/`F9`, pad `Select`/`R3`), `BREAKPOINTS (N/4)` list, hit banner.

## Checks & evidence (`5371a09e`, merged `ffxu-dev`)

- **Patched `ffx-script`:** `cargo test -p ffx-script` (9+3 passed), clippy clean.
- **Native (`FFX_GAME_DIR` set):** `tools/native.sh build linux && install-unity linux && test && clippy`: **283+3 passed, 0 failed**, clippy clean (watch store, unarmed idle, byte-exact restore across clear/room-change/close).
- **Unity:** `tools/unity.sh check` ok; `tools/unity.sh test`: **1254 passed, 0 failed, 7 skipped** (8 `AtelViewTests`); `check-privacy.py` clean.
- **Self-tests (`--selftest-atel-breaks --devsave=7 --assume-focus --mute`; watch save 6 Besaid cutscene; save 24 also hits `427->430`):**
  - x-boss hidden (`logs/xboss-selftest.log`): PASS. 0 unarmed polls; save 7 BP `ctrl 0 @ 0x46f0` (`0x957d2a4bab2ec97d -> 0x85e772742efcdbe5 -> 0x957d2a4bab2ec97d`, 69,728 B exact), hit `w#6 (e26) #129` (`shots/s7/01-bp-hit.png`), stepped (`129->130`), resumed; save 6 watch hit `111->112`, `ctrl 0 w#19 (e2) @ 0x7153 (popv v0) #1590` (`shots/s7/02-watch-hit.png`).
  - x-boss `--selftest-atel-view --devsave=7`: PASS.
  - x-left `--exclusive --breaks-cost=4` (`logs/xleft-exclusive-cost.log`; GPU others 2.5% avg/3.4% max, shader 800–2020 MHz, mem 500–875 MHz, box CPU 28% avg/35% max): PASS.
- **Cost (x-left `--exclusive`, 1861×1024, main work mean/p95):** `unarmed_closed` 4.219/9.721 ms (0 polls, render 0.854, GPU 2.926, gap 4.455); `watch_armed_closed` 4.143/9.496 ms (render 0.858, GPU 2.903, gap 4.429); `watch_armed_open` 4.606/11.846 ms; `unarmed_closed_after` 4.153/9.349 ms (0 polls).
- **Sweep (`tools/xleft.sh sweep 7 15 27`):** **3/3 PASS**, exact matches, median/worst RGB diff 6.905/9.351.

## Notes & next slice

- Watches pause at the writing update's boundary for consistent snapshots; breakpoints pause before the replaced opcode runs.
- **Next slice (file-mod editing):** clear breakpoints before saving/reloading a modded `.ebp`.

## Left in `.scratch/`

- `.scratch/atel-breaks/{PROMPT.md,REPORT.md}`, `shots/s7/{01-bp-hit.png,02-watch-hit.png}`, `logs/{xboss-selftest.log,xleft-exclusive-cost.log,xleft-exclusive-cost.gpu-others.txt}`. Remote folders cleaned.
