# Game UI

`Ui` owns one runtime UI Toolkit document on the game host. `ffxu.uss` sets
up a sea-glass palette with sand-colored cursor marks. The panel expands from
a 1280×720 logical reference, keeping the world's centre clear in battle.
`GameStateView` is authoritative for gameplay windows, values and selection;
`MenuList` sends discrete navigation keys through `GameHost.Tap` on pointer
hover or click, and waits for the game cursor before confirming a click. The
PC menu is drawn and navigated in Unity; it never sends Escape to the game.
Change parameters calls the game's debug functions only at the held boundary;
the special features use its F-key path on resume. Save rows and prompts come
from the game's Flash calls, not from files in Steam's save directory.

Use Esc or pad View for the PC menu, F10 to go directly to Settings, V for
the field menu, and B / Start for the separate cutscene pause. Arrow keys
and Enter or D-pad and pad confirm navigate the PC menu. Mouse and touch
can select actions, adjust sliders, and scroll. Settings are saved in
`settings.json` in `--data-dir`; the previous `ui-settings.json` is read only
when the new file does not exist. `--language`, `--speed`, `--frame-limit`,
`--vsync`, `--render-scale`, `--master-volume`, `--mute`, and `--skip-opening`
are run overrides, not saved preferences; their rows say "(command line)". The
intro preference is exposed as `OptionsPanel.SkipIntro`; the startup notice is
drawn by Unity. The opening plays by default in every build; a saved Skip
intro still wins. Self-ending runs (`Boot.IsSelfEnding`) and `--devsave` skip
it unless `--skip-intro=off`, a run override that is never saved. `[` / `]`
and Ctrl+Shift+Down / Up step the game speed (saved like the Game page's row)
and show it for about 1.5 s.

### The PC menu (lane B7)

- **What Escape does** is decided in one place, `PcMenuRouting.Route`. During
  play (the field, cutscenes and battle, where the game's own Esc menu opened
  too) it opens the PC menu. On the game's screens with a back action (the save
  and load screens, the title's Load page, the field menu and its sub-screens,
  shops, name entry, battle results, the sphere grid) it sends the game's
  cancel (X, Cross). On an FFXU screen that holds the input (the setup flow) it
  does nothing, and the screen handles its own back. On the title it opens
  Settings; the title also shows a Settings choice. F10 opens Settings
  everywhere. Pad View/Back opens the menu only during play; elsewhere it stays
  the game's Select (name entry uses it).
- **A screen that closes on Escape itself** (B12's room map) sets
  `PcMenuRouting.EscapeClaimed` (a `Func<bool>`, for example from
  `MapView.Active`). While it returns true, Escape and pad View route to that
  screen and F10 does nothing, so one press never closes the screen and opens
  the menu too.
- **Why withholding Escape is safe.** Per the lane's review search, the game reads
  scan 0x01 in only two places: `FFEscMenu_update` and the pad map's pair 40
  (bit 0x1000000, which harness.md notes as the pad word's Esc echo). So
  withholding Escape loses nothing else. Minus is withheld too (B9's FPS
  HUD); the game binds nothing to it.
- **Quit to title** is not offered. N1 found no safe path to the title from an
  arbitrary game state (see Interop/README.md on map jumps).
- **Pause.** The menu holds the game through `GameHost.HoldPause`, its own
  owner of the shared native pause, so it never resumes another holder's pause.
- **Audio.** Master and Background volume go to `AudioListener.volume`: the
  game's mix, the replacement tracks and the movies all play through it, so
  nothing is scaled twice. Music, Sound effects and Voice go to the game's own
  levels (`FfxGame.SetAudioVolume`), at start-up and on change only. Movies sets
  `MovieView.Volume`.
- **Graphics.** The defaults are render scale 100 %, no upscaler and no AA:
  the reference picture. The Upscaling and Anti-aliasing rows are not shown.
  They return once the classic camera's post path is proven: StateView3D sets
  `renderPostProcessing = false` on that camera, and URP's FSR, STP and AA all
  need it (turning it on would also apply the pipeline's default volume).
  Render scale stays: below 100 % it is a plain bilinear stretch, and its row
  says "stretched". It applies to a runtime copy of the pipeline asset, never
  the tracked one, and the copy's upscaling filter is left as shipped.
  Brightness multiplies the decode by `_PcBrightness`. At 1.0 (the default,
  also the shader property's default) that is an exact float identity, so the
  decode is bit-identical to the classic one.
- **Warm-up.** `PauseView.WarmUp` runs from the first `Ui` frame after the game
  starts, whether Ui was built at scene load or deferred after setup. It shows
  each page at opacity 0.01 for a frame (an opacity-0 tree is skipped by the
  renderer, so it would warm nothing), adds the menu's glyphs to the font atlas,
  and runs one hidden backdrop capture. Escape opens the menu only once it is warm.
- **Showing and hiding.** The menu's layers (the dim, the box, the cutscene
  pause) stay in the tree, displayed, and move on or off screen with a
  translate on `DynamicTransform` elements. `display:none` throws away a
  subtree's render data, which is rebuilt (and allocates) when shown, and
  `visibility` is inherited, so it restyles the whole subtree.
- **Measuring.** `--pc-menu-metrics` logs the first two frames' panel phase
  after each open. `--selftest-pc-menu-bench --devsave=7` (on the real GPU, at
  1920×1080) logs one `ffx pc-menu ...` line per phase and exits 1 if a gate
  fails. It first measures a reference window, `closed_paused`: the game paused
  the way the menu pauses it, with the menu shut. Then it opens the menu cold
  (gate: frames +0 and +1 within 1 ms of the pre-open mean), waits 30 frames
  (`after_open`, reported, not gated: B14's one-time pre-menu save thumbnail
  readback lands there), idles 300 frames, moves on Home 300 frames, cycles
  through Settings 300 frames, then opens warm and idles again. Each window has
  the Mono heap growth with the GC disabled, Boehm's allocated bytes (Linux),
  the UI Toolkit and GPU times, and the growth per phase. The allocation gate
  is 0 growth. `GC.GetAllocatedBytesForCurrentThread()` reads 0 on the players'
  Mono, so it is not used. `--pc-menu-alloc-trace` adds per-system growth and
  the slow systems around each open, to find allocators.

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
- `--selftest-speed --devsave=7`: the speed hotkeys' step alone (up one, saved and
  named, back one, the notice hidden); the UX check runs the same step after the menu's.
- `--selftest-pc-menu-bench --devsave=7` (the real GPU only: see above)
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
  run time into one render texture with a command buffer. Every battler in the
  bar has one slot, drawn again every frame at the size it has on screen, and
  all rows of that battler show it. Nothing of the game is stored. The draws
  are handed to the frame's render context
  (`ScriptableRenderContext.ExecuteCommandBuffer`); running the buffer at once
  (`Graphics.ExecuteCommandBuffer`) cost the main thread three times as much.
  Measured on a Radeon RX 5700 XT at 60 fps, a 1861×1024 window, dev save 7,
  battle 3,0,0 with a target being chosen (12 rows, 4 avatars):

  | | Vulkan | OpenGL core |
  |---|---|---|
  | The bar's own main-thread code, a frame | 0.078 to 0.082 ms, 0 B | 0.094 to 0.102 ms, 0 B |
  | The same with the buffer run at once | 0.253 ms | not measured |
  | GPU, bar on minus bar off | −0.01 to +0.14 ms | no GPU timing |
  | Before (one avatar a frame, the acting one at about 29 a second) | 0.095 ms | 0.121 ms |

  The GPU figure moves by about ±0.1 ms between runs (five of them), so it
  says only that the avatars stay far under 0.5 ms. The cost
  follows the models, not the number of battlers: four piranhas with the party
  (6 avatars) took 0.093 ms, Sahagin Chiefs (5) 0.082 ms, and the Sinscales
  of field 85 (5) 0.168 ms, the dearest seen and not looked into.
- **The command window** names who is choosing, lists the game's commands or
  targets with the game's own cursor, and ends with the game's help line for
  what the cursor is on (`UiText.BattleHelp`). Under "Target" it names the one
  battler aimed at, or "All enemies" / "All allies". A list longer than eight
  rows (items, magic) shows eight around the cursor (`ListWindow.Top`) with a
  line above and below saying how many more there are, so the window never
  grows off the screen.
- **The results** (`BattleEndView`) follow the game's own count, so Confirm, a
  click or a tap skips it as in the game. Each character has the bar to the
  next sphere level with a pip per level gained; "+N AP" and "+N gil" stay on
  screen and fill as they are counted. The game fades the battle out before
  this screen and draws its menu background, so the layer paints a backdrop of
  its own. When the gear won does not fit, the game's exchange runs: the gear
  held (rows from `ffxu_battle_view`, six shown as in the game, scrolled with
  the game's Up and Down) beside the gear won. The exchange needs the panel's
  height, and the AP is counted by then, so the characters' rows fold to name
  and AP, two or three to a line. When a page is still too tall, only the
  spoils give way. "Done" sends the game's Select
  and "Back" its Cancel, and each button names the key bound to it
  (`GameInput.BindingName`).
- **A battle started from the F12 panel.** The open panel holds the player's
  keys, so it closes once a battle it asked for runs. A request that fails
  leaves it open with the reason, and one that gets no answer while the game's
  update number stands still says the game is not updating. In build 010 a
  battle won this way ended on a black screen with only the old results box,
  until Confirm: the game fades the battle out there and nothing else was
  drawn. The results screen's own backdrop ends that. Whether it was the black
  screen the owner reported (2026-12-03) is not proven: that session's log is
  gone, and theirs came right after a softlock that lane N2 has since fixed.
- **Layout.** Everything anchored to the screen sits in
  `Battle/BattleLayout.Container` (an element named `battle-safe` that fills the
  panel). A safe area for wide and narrow screens only has to size that element.

Player check: `--selftest-battle-ui --devsave=7 [--battle=F,G,N]` fights a
battle to its end and checks the bar, the names and the results;
`--battle-ui-shots=DIR` saves a picture of each stage, and `--battle-ui-cost`
measures what the bar costs per frame (run it on a real GPU). The exchange
opens only with 200 pieces of gear held, which no developer save has: with
pictures asked for, the check lays it out from a made-up state
(`BattleEndView.Staged`) and names those pictures `staged-`. The same goes for
what only a late save would show: the exchange and the results with seven
characters, and a command list of fifteen rows (`BattleMenuView.StagedIds`).
They show the layout, not the game.

Lato Regular by Łukasz Dziedzic is bundled under the SIL Open Font License,
version 1.1; see [Lato-LICENSE.txt](Lato-LICENSE.txt). Game text is decoded
at runtime; game artwork and font files are not distributed here.
