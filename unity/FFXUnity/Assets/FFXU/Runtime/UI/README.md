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

## Battle UI

`BattleHudView` (the turn order bar, the party's gauges, the damage numbers),
`BattleMenuView` (commands and targets) and `BattleEndView` (the results) share
`Battle/BattleData`: the native battle view (`ffxu_battle_view`) parsed once per
update, the battlers' names, and the results model. The models in
`Battle/BattleModel.cs` have no Unity types and are covered by
`Tests/EditMode/BattleUiTests.cs`.

- **Names.** A battler's name is the battle actor's own (the one
  `MsBtlReadMonster` copied in), decoded in the player's language. The game
  letters fiends only in its CTB icons; here two or more fiends that share a name
  get A, B, C in that same order wherever they are named.
- **The turn order bar** (`Battle/CtbBar`) lists the coming turns as the game's
  CTB window does, and while a command is being chosen the list that command
  would give. Each row has the game's purple bar (three bands of 20 ticks) with
  the avatar at the end of the first band, the ticks as a number, haste and slow
  badges, and during a preview how far the row moved. Rows slide to their new
  places in 0.18 s. Rows of possible targets can be hovered and clicked.
- **Avatars** (`Battle/BattlePortraits`) are the battlers' own models drawn at
  run time into one render texture with a command buffer: two live cells (who
  acts, who is aimed at) and one still per party member or kind of fiend,
  refreshed one at a time. Nothing of the game is stored.
- **The command window** names who is choosing, lists the game's commands or
  targets with the game's own cursor, and ends with the game's help line for
  what the cursor is on (`UiText.BattleHelp`). Under "Target" it names the one
  battler aimed at, or "All enemies" / "All allies".
- **The results** (`BattleEndView`) follow the game's own count, so Confirm, a
  click or a tap skips it as in the game. Each character has the bar to the
  next sphere level with a pip per level gained; "+N AP" and "+N gil" stay on
  screen and fill as they are counted. The game fades the battle out before
  this screen and draws its menu background, so the layer paints a backdrop of
  its own. When the gear won does not fit, the game's exchange runs: the gear
  held (rows from `ffxu_battle_view`, six shown as in the game, scrolled with
  the game's Up and Down) beside the gear won. "Done" sends the game's Select
  and "Back" its Cancel, as the scan codes of the game's default keys; the
  buttons carry no key name until FFXU has a binding table to read it from.
- **Layout.** Everything anchored to the screen sits in
  `Battle/BattleLayout.Container` (an element named `battle-safe` that fills the
  panel). A safe area for wide and narrow screens only has to size that element.

Player check: `--selftest-battle-ui --devsave=7 [--battle=F,G,N]` fights a
battle to its end and checks the bar, the names and the results;
`--battle-ui-shots=DIR` saves a picture of each stage, and `--battle-ui-cost`
measures what the bar costs per frame (run it on a real GPU). The exchange
opens only with 200 pieces of gear held, which no developer save has: with
pictures asked for, the check lays it out from a made-up state
(`BattleEndView.Staged`) and names those pictures `staged-`. They show the
layout, not the game.

Lato Regular by Łukasz Dziedzic is bundled under the SIL Open Font License,
version 1.1; see [Lato-LICENSE.txt](Lato-LICENSE.txt). Game text is decoded
at runtime; game artwork and font files are not distributed here.
