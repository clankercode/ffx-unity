# Lane B7 `pc-menu`: FFXU's own PC menu (Esc), with no Iggy

Read, in order: `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree),
`docs/superpowers/specs/2026-12-03-ffx-unity-design.md` (sections 2a, 8, 12),
`unity/FFXUnity/Assets/FFXU/Runtime/UI/README.md`, the current `PauseView.cs`, `OptionsPanel.cs`, `Ui.cs`,
`MenuList.cs` and `ffxu.uss`, `native/ffx-unity-core/src/esc.rs`, and ffx-rust's `docs/formats/pc-ui.md` ("Esc
menu pop-ups", the escmenu.swf calls) and `docs/harness.md` ("Two kinds of input"). Write in English.

## Why

The owner, 2026-12-03: the game's Esc menu is horrible. It uses Iggy (Flash) and it lags. Recreate it completely,
with nothing of Iggy, and make it very fast (it's a menu). Redesign it as you see fit. Settings differ where the
engine differs (video above all).

Today Esc is sent to the game. The game opens its own Iggy menu (`g_FFEscMenu`, `escmenu.swf`), and our
`PauseView` draws over it. Opening waits for game updates, and Change parameters goes through the movie's AS3
callbacks (`esc.rs` wraps `FFEscMenu_update`). All of that goes.

## Goal

Esc (and a pad button) opens FFXU's menu on the same frame as the press. The game holds still at its frame
boundary until the menu closes, and the game's Iggy menu never opens. Every page is ours: layout, look and
settings. The game stays the authority only for what is truly the game's: Change parameters runs the game's own
functions, and the boosters change through the game's own path.

## Scope

1. **Opening and closing.**
   - Escape never reaches the game: `GameInput` withholds it like F7-F12 (`OwnKey`). Before that, find every place
     the game reads scan `0x01` and the pad word's Esc bit (harness.md: Esc also gives pad bit `0x1`), and keep any
     use other than opening its PC menu working.
   - Pick a pad button for the menu (the View/Back button is a candidate). Show it in the help line, with glyphs for
     the device in use.
   - If the game opens its own menu anyway (`s.Menus.EscMenu`), close it at once and log it; this must never show.
   - The menu closes on Esc or Back from the home page, on Resume, and on a click outside the panel.
   - On resume, the game sees no stray input: any key or button held when the menu closes is held back from the
     game until it is released.
2. **Pause.** While the menu is open the game holds at its frame boundary: no updates, game time stops, its audio
   pauses or holds. Use N1's `ffxu_set_paused` (lane `native-seams`; it lands on `ffxu-dev`, so merge `ffxu-dev`
   when it does). Until then, build against a stub that logs the call. The game's own pause (Start in a cutscene,
   `s.World.Paused`) is a different screen: keep it, restyled to match.
3. **Change parameters** (every item, every ability, the most gil) without Iggy:
   - A native request that runs on the game thread at a frame boundary and calls the game's own functions:
     `MsDebugFullItem`, with achievements 0x19 and 0x18, then `MsDebugFullCommand`; or `MsDebugFullGill`.
     It must run while the game is paused (agree the boundary hook with N1 through the lead).
   - Its availability, `parameters_enabled` in `esc.rs` (the scenario flag's low bits, no movie fading, not an
     Eternal Calm map), as its own call.
   - Our own confirmation ("This can't be undone"), with the game's texts (0x2b6.., 0x2c9..) where they exist.
   - Retire `esc.rs`'s `FFEscMenu_update` wrapper and the `ffxu_esc_*` calls. Update the header, the C# wrapper,
     `Interop/README.md` and the export count.
   - Keep your native changes to `esc.rs`, your own ABI file and one block in the header. N1 is changing `abi/core.rs`
     and `classic.rs`.
4. **Special features** (the F1-F4 boosters: speed, supercharge, encounters, auto battle). Show the current state
   from the snapshot. Changes go through the game's own booster path (its F-key handling, applied when the menu
   closes, or a direct call if you find a safe one).
5. **Settings, ours.** One settings model saved to `Paths.Data/settings.json`. It's applied at start-up before the
   first frame; command-line flags override it for one run without saving. Changes apply live where the engine
   allows. Settings that need a restart are marked, and the restart is never forced. Fold `OptionsPanel`'s
   `ui-settings.json` into it (read the old file once and migrate it). Pages (cut or merge them as the design
   wants):
   - **Display:** resolution, window mode (fullscreen, borderless, windowed), monitor, vsync, frame limit
     (30 / 60 / 120 / 144 / 160 / 240 / unlimited; the default keeps 160 reachable).
   - **Graphics:** render scale and upscaler (URP's STP or FSR 1; upscaling is on by default per the owner),
     anti-aliasing, glow, brightness. A Classic / Remastered choice appears only once Remastered exists (M5).
   - **Audio:** master, music, sound effects and voice volume, using B6's mix calls (lane `audio-movies`). Until
     they land, wire only master.
   - **Game:** game speed, skip the intro (debug builds default on, release off), text and voice language (restart
     marked), subtitles if the game has a switch.
   - **Controls:** keyboard and pad bindings, remapped in our input layer (`GameInput`, scan codes and pad bits),
     with reset to defaults. The game's own key-binding page and its "incomplete" pop-ups go.
   - **Interface:** UI scale and the mouse cursor's auto-hide.
   - The in-game PS2 Config (cursor memory, ATB, and so on) stays in the field menu. It's the game's.
6. **Quit.** Quit to desktop stops the core cleanly (N1's bounded `ffxu_stop`), then quits. Offer "Quit to title"
   only if the game has a safe path (report what you find).
7. **Look and feel.**
   - The B4 theme (`ffxu.uss`), redesigned as you see fit: categories on one side, content on the other, a help
     line with device glyphs.
   - Mouse, touch, keyboard and pad on every control: hover, click or tap, drag for sliders, scroll.
   - Transitions of at most 150 ms that never block input.
   - Behind the menu: the paused frame, dimmed and blurred. Capture and blur it once on opening; don't re-render
     the scene every frame. On pages whose settings change the picture (Display, Graphics), show the live scene so
     the change is visible.
   - F10 opens Settings directly. Use the `visual-review-and-fix` skill on the screenshots.

## Performance gate (measured, numbers in the report)

- **Open:** the menu is on screen in the frame after the key press (frame count from press to first drawn frame
  ≤ 1), with no first-open spike: build the tree and warm the text at start-up.
- **While open:** 0 B of managed allocation per frame in steady state (`ProfilerRecorder` "GC Allocated In Frame"),
  UI Toolkit main-thread time under 0.3 ms at 1920x1080, and GPU time well below the game's own frame (with the
  frozen background, far below it).
- **Close:** the game moves again on the next update, with no input leaking into it.
- Measure on the real GPU through the isolation skill (`$FFXU_GUI_ISOLATION`, given in your spawn prompt), not on
  Xvfb's llvmpipe.

## Checks

- `--selftest-ux --devsave=7` drives the new menu:
  - open with Esc;
  - every page;
  - change a setting, close, reopen, and see it persist;
  - Change parameters: cancel, then confirm gil, and the gil changes;
  - resume, with no stray input reaching the game;
  - the game's update number stays still while open (logged).
- Rewrite the pause steps of `UiSelfTest`. B4's lane owns the rest of that file: change only the pause part, and
  say so.
- EditMode tests for the settings model: load, migrate, clamp, override.
- Linux and Windows builds. The privacy check passes, and nothing of the game is in git.

## Files

You own `Runtime/UI/PauseView.cs` and `OptionsPanel.cs`; replace or rename them as you like (lane B4 has handed
them over). You may add new files under `Runtime/UI/` (a `PcMenu/` folder is fine), the settings model under
`Runtime/`, and native changes as above. `GameInput.cs`: the Esc withholding and remapping, kept to a small
surface. Report problems you find in other lanes' files; don't fix them there.

Commit in your worktree, `lane(pc-menu): ...`. When a slice is green, ask the lead to land it. Report at most 400
words: what was built, the measured numbers, what is known not to work.

## Addendum (the owner, 2026-12-03): Esc is "back" on menu screens

"from main menu > load, on that page you can press esc to open the pause menu but it probably should just go back."

Escape opens FFXU's menu only during play: the field, and battle if the game allows its menu there. Wherever a
screen has a back action, Escape (and pad Back) means back: the title and its Load page, the field menu and its
sub-screens, the save screen, shops, naming, and FFXU's own screens. That means:
- the game's cancel input, for the game's screens;
- the screen's own back, for FFXU's screens.

On the title, the menu's settings stay reachable through a "Settings" choice on the title (FFXU draws the title's
choices). Add a test for each case.
