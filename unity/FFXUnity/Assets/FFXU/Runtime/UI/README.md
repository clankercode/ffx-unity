# Game UI

`Ui` owns one runtime UI Toolkit document on the game host. `ffxu.uss` sets
up a sea-glass palette with sand-colored cursor marks. The panel expands from
a 1280×720 logical reference, keeping the world's centre clear in battle.
`GameStateView` is authoritative for gameplay windows, values and selection;
`MenuList` sends discrete navigation keys through `GameHost.Tap` on pointer
hover or click, and waits for the game cursor before confirming a click. The
PC options shell owns only its own navigation and calls into the game for
parameter changes and boosters. Save rows and prompts come from the game's
Flash calls, not from files in Steam's save directory.

Use Esc for the PC menu, F10 for options, V for the field menu, B / Start for pause, and the
arrow keys and Enter / pad confirm to choose. System setting writes the UI
preferences to `ui-settings.json` in `--data-dir`. The intro preference is
available to the movie lane as `OptionsPanel.SkipIntro`. The startup notice
is drawn by Unity; no game or Unity logos play.

Script dialogue and battle help use the live window's native macro resolver
before snapshot publication, and stored alongside the held snapshot without copying its game state. `UiText.Message` retains TO formatting tokens
for `MessageView.Layout`; `UiText.Raw` and `UiText.BattleHelp` return plain
label text. Unity renders the text and choices, not the game's packets; it
maps pen colors and positions to rich text and does not replay timing or
button-icon packets. The field Configuration music row uses `UiText.TkLoc`
(GameCode); Flash and its former menu strings use UTF-8. These are distinct
source encodings even when a GameCode line happens to be valid UTF-8.

From the repository root, build with `tools/unity.sh build linux64`. Run the
player on a private display and under `timeout`, with `FFX_NO_STEAM=1` and an
isolated `--data-dir` under `.scratch/`. Player checks:

- `--selftest-menu --devsave=7`
- `--selftest-battle --devsave=7 --battle=3,0,0`
- `--selftest-ux --devsave=7`
- Add `--ux-shots=DIR` to save PNGs of the screens visited in that run; the
  same flag also captures opening, autosave, save/load, results and grid
  screens when visited manually. Use a fresh data directory per check.

Lato Regular by Łukasz Dziedzic is bundled under the SIL Open Font License,
version 1.1; see [Lato-LICENSE.txt](Lato-LICENSE.txt). Game text is decoded
at runtime; game artwork and font files are not distributed here.
