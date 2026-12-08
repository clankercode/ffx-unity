# B148 load-anywhere: load a save from a cutscene, a battle or anywhere

Owner request (2026-12-08 17:5x): "load saves from cutscenes: we need a way to do this. if need be, soft reset then
load. but restarting the game is annoying just to load a new save cause you get stuck in a cutscene or something. I
think we have existing research maybe? Not sure." In `docs/lanes/BACKLOG.md`.

## What is known

- **Today's rule.** Loading needs free control in the field, the title's idle menu, or the game's own Load screen
  held for FFXU. Native `load_eligibility` / `eligibility` in `native/ffx-unity-core/src/abi/saves.rs` (about lines
  113-176) set `LOAD_AVAILABILITY`; C# `Saves/SaveRules.LoadReason` turns codes into "Not during a cutscene" (2),
  "Not in battle" (3), "Not while the map is changing" (5), "The title is not ready yet" (6). Loads run as a
  boundary job: `ffxu_request_load_pack` → `load::load(exec, bytes, ...)`. UI: the Esc menu's Saves page
  (`UI/AnywhereLoadView.cs`, `Saves/SaveController.cs`), the title's Load, the F12 developer-save Load
  (`Debug/StateOverlay.cs:208`, `RequestDevSave` → native `Request::DevSave` through the host's request queue in
  `game.rs`; find out whether that one already works mid-cutscene and how).
- **Ways back to the title already found:**
  - `AtelJumpGameOver` (`JUMP_GAME_OVER` 0x0086_da10 in `abi/saves.rs`): back to the title as after a lost battle.
    Used today only by `ffxu_saves_test_hook(1)`, and only from free control.
  - Soft reset: writing `g_AtelResetRequest = 1` (B66 `room-warp`, `map_jump.rs` around `ROOM_SOFT_RESET` = 399,
    the game's own reset path). B66 refused it as a warp target; nobody has used it on purpose yet.
  - After either, the title's menu idles (`title_menu_idle`), where loading is already allowed (code 4 → 1).
- Events, movies (`MovieView`), battles, the game's menus, name entry, the save screen and FFXU overlays each hold
  state; the B14 `save-anywhere`, B95 `load-hold`, B106 `results-load-flash` and B18 movie lanes own parts of the
  load path. Undo: a load from the Esc menu first keeps current progress as a quick save when it can (in a cutscene
  it can't save: say so in the prompt).

## Do

1. **Find the cleanest route** from each blocked state (a cutscene with no control, dialogue waiting, a movie, a
   battle, a field menu, a map change) to a loaded save: a direct boundary load if the game survives it, else soft
   reset or game-over jump → title idle → load, held behind FFXU's loading cover so the title never shows. Try them
   on developer saves that start in cutscenes (22 Luca movie + scene, 6 Besaid arrival, 71/72 from B95) and in a
   battle (devsave 7 `--battle=8,0,4`). Write down what each leaves behind (music, sound, movie, effects, fades,
   battle state, FFXU overlays, the game's own pause) and fix the leaks.
2. **Make Load work everywhere** a player can open FFXU's Esc menu: the Saves page's Load and Load latest, the F12
   developer save, and the title. When the route is a reset, the prompt says so ("Leaves this cutscene; progress
   since your last save is lost"); no quick save is promised where one can't be made. Keep the loading cover up from
   the press to the loaded room's first picture (B95 rule). Keep refusing only where truly unsafe (a save being
   written), with the reason.
3. **Lua:** if loading is exposed to mods, the same rule applies; otherwise nothing.
4. **Prove it:** a self-test `--selftest-load-anywhere` that loads a developer save (or a save pack it made) from
   each state above and checks the loaded room, party and story value, the screen (no title frame, no black stall
   over the B95 cap), and that a second load right after works; 10 loads in a row without leaks (memory, effects,
   audio voices). x-boss hidden runs; `tools/unity.sh check`; native tests for new code (`cargo test` in
   `native/ffx-unity-core`, clippy clean); `tools/unity.sh test EditMode "Save|LoadHold|Anywhere"`; the sweep stays
   exact.

## When done

`.scratch/load-anywhere/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): the route per state and why, what
leaked and how it was fixed, the prompts, self-test results, files changed, tests run.
