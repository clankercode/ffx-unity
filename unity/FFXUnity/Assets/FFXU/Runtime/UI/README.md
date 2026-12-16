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

**Safe area & UI layout (lanes B11, B84).** Screens lay out in `Ui.SafeArea`
(`SafeArea.cs`, an element named `ui-safe`), not in the panel's root. Landscape
width follows **Settings › Display › UI layout** (live on change; command-line
override `--ui-layout=full|wide-hud|21:9|16:9`, alias `--ui-width`):
- **Full width** (default, build 060): full window width across every landscape
  aspect (4:3..32:9+), keeping edge-anchored UI (battle HUD, field menu, toasts,
  overlays) in the window corners and centred panels centred;
- **Wide HUD, 21:9 menus**: full window width for HUD, battle UI and overlays,
  with full-screen modal/PC dialogs (Esc, Settings, Saves, Welcome, Name entry)
  kept in a centred 21:9 box;
- **21:9 box** (lane B11): every screen capped at a centred 21:9 box;
- **16:9 box**: every screen capped at a centred 16:9 box.

Under every option, portrait windows (`< 1:1`, clamped 9:16..3:4 with vertical
margins on windows taller than 9:16) and windows between 3:4 and 4:3 keep B11's
behaviour. Full-window layers stay on the root: dimmers, the menus' blurred
backdrop, curtains, the movie and its bars, and the sphere grid. `Ui.Safe(root)`
finds the box for code that is handed the root. Full-screen dialogs make their
own menu-role box inside their dimmer with `SafeArea.Create(parent, SafeAreaRole.Menu)`.
World-anchored marks (damage numbers, target hands) stay on the root, because
they follow the 3D picture; damage numbers on large/far targets (lane B84) place
on the visible portion of the target's renderer screen box and clamp off-screen
or behind-camera targets into the safe area's margins rather than hiding them.

Use Esc or pad View for the PC menu, F10 to go directly to Settings, F11 to
toggle between windowed mode (restoring the last windowed size and place) and
borderless fullscreen at the monitor's size (fixed on Settings › Controls,
saved like Settings › Display), V for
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
it unless `--skip-intro=off`, a run override that is never saved. Skip intro
skips only the start-up: the opening story movie (the Otherworld match,
`OPN_us`) is part of the story and plays unless the run is automated,
`--skip-intro=on` or `--skip-opening` (`MovieView.SkipsOpeningMovie`). During
skippable intro phases (the startup autosave notice, `0x15c` `memochek` logo,
`0x15d` `loopdemo` campfire opening/attract after launch, Game Over, Soft Reset,
or title idle) and skippable FMVs, pressing a non-skip key, pad button, or mouse
click shows a bottom-right skip hint (`IntroSkipHintView`, lane B323) naming the
player's live skip binding and device (`B` / `Menu` / `Options` for intro,
`FfxuAction.SkipMovie` / pad Start for FMVs) and withholds the non-skip press so
nothing leaks into the Title menu. `[` / `]`
and Ctrl+Shift+Down / Up step the game speed (saved like the Game page's row)
and show it for about 1.5 s. Ctrl+Shift+Right skips a playing movie (via
`MovieView.Skip()`) or fast-forwards an in-engine cutscene at top game speed
(×16, lane B344; ×8 before) with a "Skipping…" notice until control returns, restoring the player's
previous speed without overwriting saved settings; it stops before choices,
name entry, menus, battles or movies, and Esc or Ctrl+Shift+Right cancels it.
A speed chosen by hand while it runs (the operations menu's Speed row, a
mod's speed request, the developer panel's field) stays when the skip ends:
those three tell the skip (`PauseView.NoteHandPickedSpeed`). The skip does not
depend on the window's focus (lane B322; lane B215 held it while unfocused).
While it runs `PauseView` takes the host's auto-input hold
(`GameHost.HoldAutoInput`) and gives it back the moment the skip ends, however
it ends (a stop, the chord again, Esc, the PC menu, the game stopping, the view's
end), so its speed and its Confirm taps go on in an unfocused window exactly as
in a focused one. Two more ends are the host's own: when it fails it does not
tick again, so `GameHost.Fail` drops every hold itself, and quitting drops it
with the game (review of lane B322). Four things stood in the way: the skip's
own focus check, `GameInput`'s (taps only while focused), the taps let go at a
focus loss, and the native game, told its window is inactive, answering its
DirectInput with "another application has priority" until the focus returns
(`platform.rs`, `the_keyboard_reads_only_with_the_focus`). The hold tells the
game its window is active while FFXU sends input; `GameInput.Gates` keeps the
player's own keys, mouse and pads waiting for the real focus, and FFXU's hotkeys
too (`GameHost.Focused` is not changed). The keys' decision for a frame is
`GameInput.KeyThisFrame`, apart from the native game, so EditMode tests check
that FFXU's tap goes and a player's key does not. `Poll` itself needs the native
game, so its wiring (only the player's gate lets keys, WASD, mouse and pads go)
is pinned by a test that reads `Poll`'s source, as `EffectsWireTests` reads the
shaders'; the live runs show it working.
The background frame limit (lane B61) is lifted for an unfocused window while
FFXU sends input and is back after it (`BackgroundPolicy.Plan`'s `autoInput`):
the game updates on its own thread and is not slowed by the cap, but the skip
decides its taps once per Unity frame, so 30 frames a second would pace them.
A minimized window keeps the rules of lanes B69 and B81. Lua: nothing is
exposed; the hold is a host service another C# view may ask for
(`CloisterView`'s own gate still reads `host.Focused`).
The tutorial stall stop (10 s without a change in the tutorial's state) counts
the game's running time only (lane B322: while the game stands still, no new
update for a quarter of a second, as minimized with "Pause while minimized", the
clock waits) and the running event's frame only while no window is open: the frame goes up every
update an event runs, so with a window open only the state counts, and a
tutorial line that never advances stops the skip (lane B215). The state is the
map, the story, the running event's name, the menus, the grid, and every open
window's state, mode, flags, choice, pick and text bytes; a closed window is no
state. It is the same key the self-test's stall check uses (lane B213).

**Faster skip and the Skip cutscene button (lane B344, owner reports 1010 + 1542).** The skip runs at ×16
(`CutsceneSkip.SkipSpeed`, the speed list's top; the cloister skip and the test helpers that borrowed it keep ×8 as
`CloisterSkipSpeed`), and the player's speed comes back exactly however it ends. Its Confirm for plain lines no longer
comes from Unity's frame (one tap per 8 updates after two snapshots, which at ×16 left most lines waiting): the native
pacer (`native/ffx-unity-core/src/cutscene_skip.rs`) holds Enter in the keyboard state the game polls on every other
update, down one update and up the next, so every press is a new edge and never a held key. On every update, before
it presses, it reads the game's windows again and refuses when any open window is a choice or a number entry
(`g_AtelMsgWindows +0x1d` bits `0x62`, a choice count in `+0x16 >> 8`, a text box record with rows, or the pad
handler `TOFuncPadMessageSelect` / `TOFuncPadMessageInputValue`), when a battle runs or is pending, a menu slot is
open (name entry, save points, the tutorial's screens), the Triangle menu, Esc menu or pause runs, the message bank
is not the field's, the map is the title/boot room or a Blitzball match (0x17, 0x15c, 62: the match HUD reads as
open messages), C# holds it (`ffxu_set_cutscene_skip_ui_hold`: a movie plays or FFXU's own UI is up, pushed each
frame so the updates before C#'s next frame never press), or the player has control. Each skip has its own press
count (`started()` bumps a generation; a stop and restart inside one update starts from 0), and the native active
flag is cleared when a game stops (`msg_skip::reset`), so a new game never starts with the skip on. One Confirm on
a choice picks its row, which is why the check is on the update itself and not a Unity snapshot; it is also
reported (`ffxu_cutscene_skip_choice_seen`) and the skip stops as `StopReason.Choice` and hands the choice back.
While the skip runs the per-page lock of `msg_skip` is waived (no 1/10 lock, no 150 ms floor, in Classic too): a line
ends as soon as the game takes the press, and a page with another
after it still turns one page per press. C# keeps the tutorial path (the pacer leaves the menu slots alone), the stop
rules and the speed, and taps a plain line itself only when one waits `NativeFallbackUpdates` (32) with no native
press; with an older plug-in (`-1` presses) it taps as before. `CutsceneSkip.IsChoice` now counts mode `0x40` (number
entry) as well. `Taps` is the pacer's presses plus C#'s own.

**The Luca Theater** (map 184, the movie-sphere room; lane B435): the Skip FMV button never shows over a film the
player picked there. For its first 8 s, and again while the mouse moves, a line in its place reads "X / B cancels"
(`SkipFmvButton.Offer.CancelHint`), as the intro's skip hint names its key: there the cancel key ends the film (the
owner, 2026-12-16). A working button would have to send a blind cancel tap, which can answer a film's own question
instead (B347), so it is hidden rather than made to work. Elsewhere a skip the engine refused once takes the button
away for the rest of that film (`MovieView.SkipRefused`).

"Skip cutscene" (`SkipCutsceneButton`, styled and placed like Skip FMV, lower left) shows over an in-engine cutscene
that has run 4 s (`Controller.MinSceneSeconds`; a blink under 0.5 s, a choice closing or one frame of control, is
the same scene) and only while the mouse moves, hiding after Skip FMV's idle delay (`CursorPolicy.HideAfter`). It
never shows while a movie plays or the Skip FMV or Skip tutorial button is up, while a skip runs, or where the skip
itself would refuse to start (`CanStartInEngine`, the tutorial, a load). A click starts the same skip as
Ctrl+Shift+Right (`PauseView.StartCutsceneSkipFromButton`, which never cancels a running one). Subtitles keep clear
of it as of Skip FMV (`MessageView.SkipFmvRect`). Settings › Graphics › Movies › "Skip cutscene button" (on by
default) turns it off; `--skip-cutscene-button=on|off` overrides. Lua: nothing new is exposed. The pacer must run on
the game's own update, under the native core's observer, which Lua cannot reach; the button is one more lower-left
Skip button beside two C# ones, driving the C# skip controller.
Lane B385 (owner reports 2026-12-15: "skip cutscene button comes up in blitzball intermission screen", "skip cutscene
can show up in the airship menu too"): the scene rule (`CutsceneSkip.CanStartInEngine`) takes a cutscene to be "no
control, nothing asked", which is what a game screen or a menu page is too. The half-time score card (212) and the
team menus (347) between their windows are blitzball, so the button came up on the card after 4 s and the chord would
have started a x16 skip through it. For rooms that are never a story cutscene the skip reads one named set,
`CutsceneSkip.NoCutsceneRooms` (in map order, each room with the reason a running skip ends with there): every room
whose event is `bltz*` (62, 212, 340, 347, 352, 354, 355, 356, 359; `StopReason.Blitzball`) and the airship's menu room
(382, `hiku2100`: its three options List, Input and Search, the destination list, the password and search entry, and
the airship helper's windows over it; `StopReason.Menu`). The button, the chord and the stop reason read the set
(`CutsceneSkip.NotCutsceneReason`) and the rule behind it: a running `bltz*` event (`MessageView.IsBlitzEvent`) is
never a cutscene in any room. The lane's review found the ninth blitzball room (354, a match the team menus end into)
missing from the hand-written list. The
story scenes around Luca's match are the stadium's own events (`lchb08`, `lchb13`, `lchb06`, `lchb00`) and the
airship's other rooms keep their own scenes (Cid's talk on the bridge, 194; the rides, 374 and 375): both stay
cutscenes. The pacer's map list above still names the pool alone: no skip can be running when the game comes into
another blitzball room, and C# stops it on its next frame. A room is the wrong rule where a game runs inside a room
that also has its own scenes: the live census found the button up for half a minute on the Bevelle conveyor (room 306:
control off, no window, no choice, no menu slot, the pad read by the script), and a skip would have run at x16 through
the trial. There the skip reads the native mini-game marker (`minigame.rs`, `FfxGame.MinigameState`):
`CutsceneSkip.MinigameLoop` is true for its loop reasons (1 a raw-pad loop, 5 a clock, 6 blitzball, 7 a challenge, 8 a
patrol, 9 the conveyor) and not for the booster's tables (3, 4) or the lightning dodge (10): that reason is a worker
that reads the pad for the rest of the room, so counting it made the Thunder Plains' scenes unskippable (the lane's
review; live on developer save 51 it read 10 for every logged second). The button and the chord
get the marker from `SkipCutsceneButton.MinigameReason`, and a skip that is running when a loop begins ends as
`StopReason.Minigame`. Not covered: the seconds before a loop begins while control is already off (the start of the
conveyor's ride) still look like a scene.

### The PC menu (lane B7)

- **Settings button groups (lanes B318, B357).** Short fixed-choice enums and booleans in `OptionsPanel` use
  `ChoiceRow(...)` (`PcMenuChoiceRow`) so every option is visible at once without cycling through `‹ value ›`. Keep
  `Choice(...)` steppers only for actions ("Open", "Reload"), numeric/percentage steps, dynamic lists (resolutions,
  monitors), or lists exceeding ~6 choices / 2 wrapped lines at 1280×720. On **Settings › Mods**, each mod renders as an
  animated card (`PcMenuModCard`) with a checkbox, version, optional `mod.toml` description, error banner, disclosure
  arrow, collapsible settings drawer (with `PcMenuChoiceRow` for `bool`/`choice` mod settings), and an animated off-mod
  warning when open while disabled.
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
- **Graphics.** The Classic defaults are render scale 100 %, no game upscaling
  and no AA: the reference picture (`--look=classic` keeps the Classic picture
  bit-identical to the reference sweep). Render scale below 100 % uses the
  selected GPU upscaler (`Runtime/Look/Upscale/`, lane B45) when Apply to is
  "Movies and the game", or a plain bilinear stretch otherwise. Anti-aliasing
  (`Runtime/Look/AntiAliasing/`, lane B63; `--aa=off|fxaa|smaa|msaa2|msaa4`)
  is Remastered-only and defaults to SMAA: Settings › Graphics › Anti-aliasing
  steps through Off / FXAA / SMAA (plus MSAA 2× / MSAA 4× on backends with
  hardware MSAA depth resolve, such as Vulkan) with immediate effect and no
  black frame; in Classic the row is greyed out as "Off (Classic look)". A
  `settings.json` saved before B63 (no `AntiAliasingVersion`; its
  `AntiAliasing` 0 came from the dead row, not a choice) moves to SMAA once. FXAA
  and SMAA run as standalone RenderGraph passes on `LookPasses` at
  `AfterRenderingPostProcessing - 1` (leaving `renderPostProcessing = false` on
  `ClassicCamera`, before UI Toolkit and movies so text and FMVs stay sharp).
  Render scale, real-time Shadows and MSAA apply to a runtime copy of the
  pipeline asset, never the tracked one. Brightness multiplies the decode by
  `_PcBrightness`. At 1.0 (the default, also the shader property's default) that
  is an exact float identity, so the decode is bit-identical to the classic one.
- **Warm-up.** `PauseView.WarmUp` runs from the first `Ui` frame after the game
  starts, whether Ui was built at scene load or deferred after setup. It shows
  each page at opacity 0.01 for a frame (an opacity-0 tree is skipped by the
  renderer, so it would warm nothing), warms the remaining Lato glyphs and
  active Western language glyphs in small slices (`WarmGlyphSliceSize`) over the
  existing `_warmStep` updates so no single update spikes, draws fallback
  symbols once, and runs one hidden backdrop capture. Escape opens the menu only
  once it is warm. A menu that opens while glyphs are still queued (the game's
  own menus, a shop, a save screen or name entry in the ~20 updates after boot
  or a language change, or Esc after a language change) warms the rest in one
  call before its layout (`PauseView.FlushGlyphWarm`).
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
  the Mono heap growth with the GC disabled, the shared `AllocCounter`'s allocated bytes,
  the UI Toolkit and GPU times, and the growth per phase. The allocation gate
  is 0 growth. The counter (B133) reads Boehm's cumulative total in the Mono and IL2CPP players and the editor,
  never a fake 0; the collector-off window stays because heap growth is a different quantity (live heap,
  allocations minus reclaimed) from cumulative bytes allocated. `--pc-menu-alloc-trace` adds per-system growth and
  the slow systems around each open, to find allocators.

### Interface scale (lanes B273, B280)

- **Settings › Interface › Interface scale** is a logarithmic slider over the
  current window's own range, with a "100%" button that resets it. Left/Right,
  the pad and the mouse wheel step one stop; confirm (Enter, the pad's South)
  resets to 100%. Keys, pad and wheel apply each stop at once. A held drag
  shows each stop it reaches (knob and value) and applies it when the drag
  rests on it for 0.2 s or ends: a new size is a relayout of the whole panel
  (about 34 ms at 1080p, 50 ms with the Esc menu up, measured on test-box), so
  applying every stop the pointer passes was a hitch per stop. The row reads
  the pointer itself against the track's place on the screen (re-read after
  each mid-drag apply), so a new size never moves the stop under the pointer.
  A move within a stop costs nothing. `PcMenuScaleRow`.
- **The range is the window's** (lane B280, `InterfaceScale`):
  - top: what fits, `FitPanel(w, h) / 0.8`. The panel scales with the screen
    (Expand), so every landscape window has the same layout area and stops at
    162%; a 9:16 window stops at 121%.
  - floor: body text (22 panel units, `.ui-game`) at 7 physical pixels, so a
    bigger window goes smaller: 40% at 1280×720, 27% at 1920×1080, 20% at
    3440×1440, 14% at 3840×2160, 36% at 1080×1920.
  - stops: 1% below 20%, 2% to 50%, 5% to 100%, 10% above (each 4-10% of the
    size), with the window's floor and top as the ends.
  - stored: `UserSettings.UiScale` is clamped once on load to 5%-162% and kept
    inside it as the user's choice; a window draws it held to its own range
    (`InterfaceScale.Shown`) and the row shows what is drawn. B273's 400% loads
    as 162%.
- **The new 100% is 0.8× the size before** (owner, 2026-12-13): an old
  settings file reads 100% and gets the smaller size, with no migration.
- **One function gives the panel scale**: `InterfaceScale.Panel(setting)` =
  0.8 × the setting the window shows. `Ui` re-applies it each frame, so a
  resized window gets its own range. `Ui`, `SkipFmvButton`,
  `SkipTutorialButton`, the loading screen and the save-page preview read it;
  the bug report writes both the setting and the panel scale. The loading
  screen follows it down but stops at panel scale 1 (`LoadingView.MaxPanelScale`):
  its list fills 484 of 504 units there and would clip above.
- **Boxes sized in window percent follow the scale** (`ScaledBox`, lane B280):
  below 100% a box keeps its 100% size in panel units, so the whole view
  shrinks as one and lays out as it does at 100%; above 100% it grows with its
  rows up to ~96% of the window. Users: the Esc menu's shell
  (`PauseView.FitShell`, each open frame; it replaces B273's fixed
  `LargeShellAbove` 0.85, which did not know a portrait window), the
  Operations, debug launcher and test helper boxes, the battle's status line
  and the dialogue box's 68% width cap (below 100% only). Sizes in panel units
  (the Triangle pages' `max-width: 1120px`, rows, fonts) scale already.
- **Not scaled by it, on purpose**: the developer overlays (F9, F12, FPS:
  `DevPanelScale`, their own setting), the state overlay, the movie view (a
  picture, not UI), the setup flow (first run, before settings exist) and the
  mods' panels (mods place them in their own units).
- Self-test flags that take a UI scale (`--ui-scale`, `--gear-ui-scale`, `--pages-ui-scale`,
  `--blitz-ui-scale`, `--tutorial-ui-scale`, `--portrait-ui-scale`) take a
  percent (`150`, `150%`), a factor (`1.5`) or `min`/`max` (the window's floor
  or top). With `--selftest-ux --ux-shots=DIR`: the Esc menu, every Settings
  page and a dialogue choice; `--selftest-battle`: a battle; `--selftest-menu`:
  the Triangle menu. Tests: `Tests/EditMode/InterfaceScaleTests.cs`.

### Subtitle size (lane B282; default 140% since lane B322)

- **Settings › Interface › Subtitle size** (beside Subtitle background and
  Subtitle speaker) is a semi-logarithmic slider from 50% to 200% (100% at the
  middle; 5% steps below 100%, 10% steps above) with a Reset button (and Confirm
  resets too). Saved as `UserSettings.SubtitleScale`. The default is 140%
  (`SubtitleScale.Default`, the owner 2026-12-14; 100% before lane B322): new
  settings start there, Reset and Confirm return to it, and a `settings.json`
  saved before the change that still holds the old default 100% moves to 140%
  once (`UserSettings.SubtitleScaleVersion`, as `MovieFrameGenVersion` does).
  Any other saved value was the player's pick and stays, and 100% chosen after
  the move stays too.
  `--subtitle-scale=N` (percent or factor) overrides it for one run and greys
  and locks the row (`--subtitle-scale=100` draws exactly as before B322). Its self-test takes
  `--subtitle-window=WxH` for pictures in a window of that shape (4:3: `960x720`).
- **One effective-size helper (`SubtitleScale`)**: multiplies the active
  `InterfaceScale` panel scale by `SubtitleScale` and clamps to what fits the
  window's safe area (`MaxCombinedScale = 2.0`, width-fit `MinCharsAcross = 24`,
  and an 8 px physical readability floor). At 100% (`SubtitleScale.Unscaled`, a
  size of its own now that the default is another) the multiplier is strictly
  `1.0` and all inline overrides stay `StyleKeyword.Null` (identical to before
  lane B282); that is the fast path (`IsUnscaled`). At other sizes, the default
  included, body/speaker font sizes and panel coordinates snap to whole
  physical pixels so smaller subtitles stay crisp without half-pixel blur. The
  inline style is written when the size, the pixel scale or the speaker style
  changes, never per frame; `MessageView.SubtitleScaleNow` (asked every frame)
  works the pair out only when an input changes (the setting, the panel scale,
  the window size, the UI layout) and compares otherwise, so the default costs
  a frame what 100% did, when the helper returned before the fit clamp.
- **Scope (`MessageView.IsSubtitleWindow`)**: scales only plateless subtitle
  windows (`IsBare`: kinds 1 and 2 with no choice rows), excluding blitzball
  2D-aligned stat-row name tags (`blitz && IsCornerAnchor`), pitched blitzball
  logs (`UsesGamePitch`), and non-movie 2D route-map borderless labels
  (`IsBorderlessLabel`). Scales body text, stroke/fill layers, speaker names
  (all styles), soft band outsets (kept ≥ `BandFeather`), and page-break marks;
  updates live mid-scene with zero per-frame allocation when unchanged. Plated
  dialogue boxes, choices, tutorials, shops, menus, and HUD are untouched.
- **Layout**: grows upward from the bottom edge inside `SafeArea`, wraps inside
  the safe width, clears `#battle-party` in battle (`ClearObstacle`), and clears
  `SkipFmvButton` during movies (`ClearLeftObstacle`).
- Tests: `Tests/EditMode/SubtitleScaleTests.cs`.

### The left rail's map and place (lane B111)

Under the wordmark the rail shows where the player is (`PauseInfoView`, filled
at each open and never while the menu is shut): the room's map as the room map
draws it (the leader with facing, the exits and the other markers the player has
on), then two lines: the place as the game's save screen names it, with the
map number and the room's code ("Kilika · Pilgrimage Road · map 65 `klyt01`"),
and the play time with the Saves page's "Last saved" line. A 2D room, or one
whose map is not in, gets the text only; a battle says "Battle" with the room
it is in. The block is absolute in the rail, so the Settings categories keep
their place (it stands aside on the Settings page); the map's box keeps 5:3 of
the rail's width and gives way when the lines need the room (4:3, and every UI
scale).

The map is a still: `MapView.DrawStill` draws the room, once per open, into the
renderer's own still targets (`MapRenderer.DrawStill`; the minimap's are not
touched), on the first frame after the open, once its box has its size (again
when the box changes size: a resized window). `PauseView` asks `Ui` for the
lines (`ReadInfo`) and the still (`DrawStill`); the text is `PauseInfo`'s (pure:
`Tests/EditMode/PauseInfoTests.cs`). It stays in C#, not Lua: it lives in the
warmed menu tree, which no Lua overlay can join, and it needs the map renderer's
targets.

The first open is as warm as the rest of the menu's: the warm-up shows the
rail's lines with their sample text (their glyphs and font sizes are made
then, not at the first open), `PauseInfoView.SyncClosedLayout` keeps the
off-screen rail block and map frame laid out when the window or UI scale
changes while closed, and `MapView.KeepStill` pre-warms the room's still off
the open frame (lane B129; all `PcMenuBackdrop`, `MapBackdrop`, and
`ResultsBackdropCapture` targets also stagger-prepare and resize off the open
frame, at most one target per frame). The game's place name is read
on a worker as soon as the game names the place, a few frames into a room
(`Ui.PlaceNow`: the game's first read opens its macro dictionary, which is not
a frame's work, under the lock the text calls take: asked for only at an open, it
held that open's frame for 8 ms on test-box); if it is still being read at an open,
the rail takes its lines again when it has come (`PauseInfoView.Refresh`).
The PC menu bench's open gate (the menu's own share ≤ 1 ms) leaves the still's
time out of frame +1 and gates `still_ms` separately (≤ max(3, gate) ms) across
cold, warm and post-UI-scale opens.

The **bug report** box (`Runtime/Debug/BugReports.cs` (`FFXU.Runtime.BugReports`, the Insert key) is the
Esc menu's neighbour: `docs/dev-tools.md`, "In-game bug report". The box is dragged by its title row (the move cursor and
a grip say so), its note or its own empty area (lane B409): the dim clears while it is dragged and stays light once it has
been moved, and where it was left is where it comes up again in the same run (`pc-report-dragging`, `pc-report-moved` in
`pc-menu.uss`; never by the field or the buttons, which keep the focus where it was).

### The Saves page (lane B14)

The Esc menu's Home page has a **Saves** row after Resume. It shows FFXU's save
screen (`AnywhereLoadView`, "menu mode") in place of the menu's box while the
menu stays open: the game is held, the input is the menu's, and the backdrop
stays up. `PauseView` only has the hooks (`SavesPage`, `SavesInput`,
`SavesBusy`, `CanQuickSave`, `QuickSaveAndQuit`, `LeftQuit`); `Ui` owns the
page. While a save or load from the page is on its way the menu stays open
(the pad's View button waits for it).

- **Above the list:** Quick save, Load the latest quick save, and a quiet line
  in game time ("Last saved 12 min ago (quick save)"; it counts the autosave,
  quick saves, sphere saves and saves FFXU made or kept, and after a load with
  no save since it says "Loaded a save N min ago, not saved since").
- **On the highlighted save:** Load, Keep as a save, Rename, Pin / Unpin, Delete.
  What is shown and enabled is one table, `SaveRules.Actions`. Load and Quick
  save follow the game's own answers (`FfxGame.LoadAvailability` and
  `SaveAvailability`): allowed with free control in the field or on the world
  map, and Load also on the title. Elsewhere they are shown disabled with the
  reason on the button ("Load · Not in battle", "Load · Not during a
  cutscene"). Browsing, details, keeping, renaming, pinning and deleting work
  everywhere the menu opens, battle included.
- **Keep as a save** copies the autosave or a quick save byte for byte, with its
  sidecar and picture, to the next free numbered slot of the same book
  (`SaveLibrary.KeepAsSave`), then highlights the new row. Books never mix: the
  Classic autosave becomes a Classic save; the Anywhere autosave and every quick
  save become Anywhere saves.
- **Rename** writes the sidecar's label, never the game's file. An empty name
  gives "Save N" or "Quick save" back. A named save keeps its name when saved
  over. **Delete** asks first; a deleted numbered save's bytes stay beside its
  old place as `ffx_NNN.bak` until the number is used again. The autosave can't
  be renamed or deleted: the game writes it again.
- **Undo a load.** A load from this page first writes a quick save "Before
  loading <name>" when Anywhere saves are on, saving is allowed here and the
  game was played since the last save or load (`SaveProgress`; play is
  counted in game updates, with 60 of tolerance for the updates the held game
  spends on requests). The autosave never counts here: the room a load enters
  writes it again, so it is no copy of the progress. The confirmation then says
  the progress is kept. If that save fails, nothing is loaded. These saves are
  marked as such when made (`SaveEntry.undo`, never judged by their label) and
  rotate among themselves (the newest 3), so loading again and again never
  pushes out a quick save the player made, and the rotation never removes the
  save being loaded.
- **Short names and rotation** (lane B103): every quick save (including "Before
  loading …" undo saves) gets a monotonic short name `Q-<sequence>` from
  `SaveEntry.sequence`, persisted atomically in `anywhere/quick/counter.txt` so
  numbers never repeat across rotations or deletions while existing saves keep
  their numbers. `Q-N` is shown in the load list (`Q-23  ·  <label or place>`),
  the quick-save toast (`Quick saved: Q-24`), the details pane, and the Load /
  Keep / Rename / Pin / Delete dialogs and statuses; numbered game saves keep
  "Save N". Rotation goes by `SaveEntry.sequence`, never by the clock, and never
  removes the save just written.
- **Controls** are the save screen's: arrows or the d-pad move, C / Enter / pad
  South choose, Left and Right switch the book (and pick Cancel or the action
  in a confirmation, along with Tab), X / Esc / pad East go back one step
  (cancelling an open confirmation popup first, then leaving the page). Up from
  the first save reaches the bar; Confirm on a save reaches its actions. In menu
  mode nothing on the page takes UI Toolkit's focus (every press comes from the
  menu), except the rename box: there Enter renames and Esc cancels.
- **Confirm popup, double-click load, `[×]` close, and details polish** (lane B390):
  every confirmation in `AnywhereLoadView` (load, overwrite, delete, rename)
  draws as an overlaid popup card (`#save-confirm-card`) over a dimmed scrim so
  the page keeps its exact size and nothing shifts under the cursor. Mouse
  clicks place the popup with its default button (Load for loads; Cancel for
  delete/overwrite) centred under the pointer, clamped inside the viewport, and
  ignore the release of the click that opened it. Double-clicking a save row
  opens the load popup under the cursor (so one more click in the same spot
  loads), or loads immediately when nothing can be lost (title Load screen, or
  when the prompt says nothing has changed since the last save); refusals and
  damaged saves still refuse. Keyboard/pad opens the popup centred on the list.
  A top-right `[×]` button (`#save-close`) leaves the page directly without dual
  use. The details panel draws larger 16:9 pictures, a header + Play time / Gil
  bar, and a right-aligned party table (Name, S.Lv, HP, MP). Verified live by
  `LoadPopupSelfTest` (`--selftest-load-popup=shots|mouse|keyboard --devsave=7`).
- **Settings › Controls** (lane B54) has two columns: **Gameplay**, the game's keyboard and pad actions, and **FFXU**, FFXU's own keys (`FfxuKeys.Table`: quick save, Settings, game speed, FPS display, room map, sound replacements, movie skip, click to move / talk, the bug report, and the camera keys), each row with its key and pad button and each column with its Reset to defaults. Above the columns sit **First person turns the leader** (lane B39) and **Click to move** (lane B70, on by default; `--click-to-move=on|off`). Enter or a click on a row takes the next key; one the other column holds is refused with the action holding it (a game action never lands on a key FFXU keeps from the game, and the reverse). Esc, `\` (the operations menu), the Ctrl+Shift chords, Click to move / talk (`Left click · Tap`) and F9/F12 are fixed (greyed). Left and right move between the columns. The keys named in this README are the defaults.
- **F6 is the quick save key** during play by default (`FfxuAction.QuickSave`, rebindable; `GameInput.OwnKey` keeps it from the game; the game's
  default tables bind nothing to it, and F5 stays the game's HUD toggle). The
  save is packed at the next frame boundary and written on a worker, and its
  notice (top right) carries the save's picture; the page's Quick save shows the
  same toast at the right end of the page's title row, inside the panel. Older
  notices give way to the page. Where saving is off the notice
  says why. The key is off in self-ending runs, like the speed keys.
- **Quit page:** a third row, "Quick save and quit", where a quick save can be
  made. It quits only after the save is written; a failure stays on the page
  with the reason. Leaving the page (or the menu) before the save is written
  cancels the quit; the save itself is still made.
- **Settings, Game page:** "Save anywhere" (`UserSettings.AnywhereSaves`; "Off ·
  pure run" hides Quick save, Keep as a save, the F6 key, the save before a load
  and "Quick save and quit", never the list or Load) and "Quick save slots"
  (`UserSettings.QuickSlots`, default 10: how many unpinned quick saves rotate;
  lowering it removes nothing at once, since each new quick save removes at
  most one old one).

Script dialogue and battle help use the live window's native macro resolver
before snapshot publication, and stored alongside the held snapshot without copying its game state. `UiText.Message` retains TO formatting tokens
for `MessageView.Layout`; `UiText.Raw` and `UiText.BattleHelp` return plain
label text. Unity renders the text and choices, not the game's packets; it
maps pen colors and positions to rich text and does not replay timing or
button-icon packets. The field Configuration music row uses `UiText.TkLoc`
(GameCode); Flash and its former menu strings use UTF-8. These are distinct
source encodings even when a GameCode line happens to be valid UTF-8.

The colours are the game's (lane B376). A colour code's low nibble, less one,
is the pen's face; its high nibble, less four, the echo behind it. The game
tints each face nibble from its own table (FFX.exe `0x00b5f890`: white, grey,
yellow, red, white, dark, pink, cyan) and FFXU's flat text takes the same
colour: grey for a dimmed name or a choice not open, yellow for every heading,
red for the opposing team's side, pink for a known Al Bhed letter. `{0a:b1}`
is a white face over the cyan echo, the game's "highlighted in blue" (a
blitzball technique the player can still learn): such a line is drawn
`#9cf6fb`, between white and that echo. Another echo behind a white face
leaves the text plain (`MessageView.Palette`, `Tint`).

From the repository root, build with `tools/unity.sh build linux64`. Run the
player on a private display and under `timeout`, with `FFX_NO_STEAM=1` and an
isolated `--data-dir` under `.scratch/`. Player checks:

- `--selftest-menu --devsave=7`
- `--selftest-battle --devsave=7 --battle=3,0,0`
- `--selftest-ux --devsave=7`: the choice (mouse hover, touch pick), then the PC menu. Once the save has
  loaded, a step that hasn't advanced for 5 s fails at once and lists what it waited for (the choice cursor,
  player control, the menu's warm-up, the open windows); so does free control on a map other than the beach.
- `--selftest-speed --devsave=7`: the speed hotkeys' step alone (up one, saved and
  named, back one, the notice hidden); the UX check runs the same step after the menu's.
- `--selftest-cutscene-skip [--devsave=N] [--skip-walk=MAP] [--skip-shot=PATH] [--skip-trace[=S]]
  [--skip-plant-stall] [--skip-unfocused] [--skip-plant-hold] [--skip-plant-cap]`, `--selftest-cutscene-skip=natural`, `=movie`,
  `=choice` and `=button` (lane B344: the Skip cutscene button hidden before 4 s, shown in the lower left after with the
  mouse moving, clicked once, the skip at ×16 back to the 1.5× it started from): cutscene skip
  (`Ctrl+Shift+Right`) for movies and in-engine scenes, verifying the "Skipping…" notice, cancel/restore, and state
  equivalence against a natural run. With `--devsave=N` the scene is the save's own (`--devsave=6`, Besaid's arrival):
  the check waits for it past the title's map (and skips a movie that plays before it) and starts when the skip's own
  rule lets it; 5 s after that with control back, or nothing to skip, it fails and says which. While the skip and the
  natural run wait for the scene to end, a plain line that stays open for Confirm fails in 5 s whatever the event's
  frame counter does: only the scene's state counts there (the map, the story, the running event's name and every
  open window's state, text, choice and cursor); with no window open, the event's frame is the motion, since a scene
  may play on in silence. A window no tap of the check's can end (a voiced line, a timed caption, a choice) and a
  movie are the game's own waits: held for at most 60 s of one still stretch. `--skip-plant-stall` drops every
  Confirm tap (`GameInput.DroppedTapScan`, reset when the check ends), so the check must fail that way: its live
  proof is `--devsave=7 --selftest-cutscene-skip=choice --choice-worker=7 --skip-plant-stall` (worker 7's first
  line waits for Confirm; the check fails in 5 s with `CutsceneSkip stalled for 5 s in step choice skip phase 2`).
  `--skip-unfocused` (lane B322; the plain mode and `=choice`): right after the skip starts the window loses the
  focus as a window manager takes it (`GameHost.ForceFocusForTest(false)`: the desktop's own focus is never touched)
  and stays unfocused for the whole skip. The skip must keep its speed, its notice and its input hold through the
  cancel and the restart (plain mode) or up to the choice (`=choice`), end as it does focused, and give its hold
  back; the PASS line says how long it was unfocused and how many Unity frames, game updates and taps that took. The
  plain scenes of `--devsave=6` and `22` have no line that waits for Confirm (0 taps focused too): the tap proof is
  `--devsave=7 --selftest-cutscene-skip=choice --choice-worker=7 --skip-unfocused`, where only the skip's tap brings
  the choice up. With `--background=save` (which gives the run the background frame limit) the check also sees 1.5 s
  after the skip that the limit lifted for it is back. `--skip-plant-hold` refuses the host's auto-input hold, as
  before lane B322, so the check must fail that way. `--skip-plant-cap` leaves the unfocused frame limit on during
  the skip, so the PASS line says how fast the game ran under it (next to the lifted run).
  `--skip-trace[=S]` logs the scene's state every S seconds (0.25). `=choice` needs a talk that shows a plain
  waiting line before its choice; on `--devsave=7` (Besaid Beach) no worker 0-79 does (lane B213: workers 3-7 give
  lines that end with control, 18 opens a choice at once, the rest do not talk), so there it only serves the
  planted-stall proof.
- `--selftest-pc-menu-bench --devsave=7` (the real GPU only: see above; its open gate leaves out the rail's map still, which it logs as `still_ms`)
- `--selftest-bug-report [--bug-report-when=field|battle|menu|cutscene] [--battle=F,G,N] [--bug-report-drag=DX,DY]`: the bug
  report's box, its drag (lane B409) and its files (`docs/dev-tools.md`)
- `--selftest-saves-menu --devsave=7 [--battle=3,0,0]` and
  `--selftest-saves-menu=quit --devsave=7`: the Saves page (see `docs/dev-tools.md`)
- `--selftest-battle-cameras --devsave=7 --battle=6,0,0`: the battle camera toolbar (lane B52,
  `Battle/BattleCameras.md`): every camera of the battle stepped through twice, one attack with a pick held,
  auto, then a step again. `--camera-shots=DIR`, `--camera-clip=DIR` for pictures and a 60 fps clip.
  `--camera-cost=8` (the same battle, without `--battle-cameras`) measures the toolbar's cost: main-thread work,
  render thread and GPU, off against on, then its own code per update and per frame.
- Add `--ux-shots=DIR` to save PNGs of the screens visited in that run; the
  same flag also captures opening, autosave, save/load, results and grid
  screens when visited manually. Use a fresh data directory per check.

## Battle UI

`BattleHudView` (the turn order bar, the party's gauges, the damage numbers),
`BattleMenuView` (commands and targets) and `BattleEndView` (the results) share
`Battle/BattleData`: the native battle view (`ffxu_battle_view`) parsed once per
update, the battlers' names, and the results model. The models in
`Battle/BattleModel.cs` have no Unity types and are covered by
`Tests/EditMode/BattleUiTests.cs`. While the Esc menu is open (its glass dims
only a little), `BattleHudView.Cover` moves `battle-safe` off screen and hides
the damage numbers, and `BattleMenuView.Cover` hides the target marks.

- **Damage numbers at speed** (lane B330). A number's age and life are game
  ticks, so above ×1 `BattleHudView` times each number on FFXU's real clock and
  keeps its own copy of one the game dropped until the clock reaches its life:
  the 29 ticks it has at ×1. Numbers are tracked from one update to the next
  (battler, value, word, colour, style, an age that does not go back), so a new
  number of the same text is another number, stacking over the copies (draw
  order: the copies, the oldest first, then the game's numbers). At most 32
  copies, the oldest going first; a room change or the battle's end clears all;
  the look switch ends the copies. The clock holds while the game gives no update
  for 0.05 s or twice the longest gap between two updates it has seen (about
  0.1 s at ×8), and under the game's own menu. At ×1 and below a number is the
  game's own, dropped when the game drops it. `BattlePopLingerTests` covers the
  rule.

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

  **Coverage-mask outline and supersampling (lane B87).** Models draw into a
  4× MSAA `R16G16B16A16_SFloat` canvas cleared to zero alpha (`a = 0`), at
  `max(2 × bigSlot, 128)` px for party slots (capped at 256 px) and 2× slot
  size for fiends, then `PortraitOutline.shader` downsamples (1-tap bilinear up
  to 2×, 4-tap bilinear box above 2×) and composites the outline behind the
  model in one pass into the single-sampled opaque `B10G11R11_UFloatPack32`
  atlas (`PortraitOutlineMask`, no colour key). Measured on the same RX 5700 XT
  at 1920×1080 fullscreen (dev save 12, battle `9,0,0`, 7 avatars): Vulkan
  avatars on minus off is +0.498 ms mean / +0.562 ms p95 on the render thread
  and +0.667 ms mean / +0.212 ms p95 on the GPU (+0.020 ms GPU over no-outline,
  0.453 ms own main-thread work, 0 B); OpenGL core is +0.407 ms mean / +0.224 ms
  p95 on the render thread (0.563 ms own, 0 B).
  **Held weapons belong to their holder (lane B108).** A held weapon is its own
  actor (`Actor.Parent` chains, resolved by `ActorGroup.HolderOf` /
  `StateView3D.GroupRenderers`). `BattlePortraits` draws each battler's active
  held weapons alongside the battler's own model into the same supersampled
  canvas slot (queue-sorted with the body's draws) so depth testing and
  `PortraitOutline.shader` outline both as one shape, while `Aim` frames
  strictly on the battler's own model so long weapons never shrink or shift the
  face. `BattleTargetOutline` outlines the union of holder and held weapons via
  `GroupRenderers`, and `BattleMenuView.PickBodies` adds separate per-weapon
  screen boxes so hovering or clicking a weapon picks its holder without
  inflating the body AABB. `--no-weapon-group` disables grouping for
  before/after checks; `--no-offscreen-portraits` disables posing camera-culled
  CTB battlers on `HiddenLayer` (which keeps off-camera enemy and party avatars
  animating without drawing into the main camera, shadows, outlines, or cloth);
  `--old-midpoint-framing` restores B37's middle-80% crop (replaced by 2% trim,
  99th-percentile top keep, and ≤84% height/width fill so big round bosses like
  Sinspawn Geneaux show their top silhouette and outline).
  `--selftest-weapon-group=battle|field|boss|offscreen` verifies all four.
- **The command window** names who is choosing and lists the game's commands or
  targets with the game's own cursor. Under "Target" it names the one battler
  aimed at, or "All enemies" / "All allies". Lane B21:
  - **The game's grid.** The list is the open level's record as the native
    battle view reads it (`ffxu_battle_view` version 3: the columns, each cell,
    whether the game greys it, and the number it draws). Lists the game lays out
    in two columns (Item, Magic, Skill) are drawn in two columns, because the
    keys go to the game as they are: Down moves its cursor a whole line of
    entries and Right one (ffx-rust's `dpad_move`). A long list shows whole lines
    around the cursor (`ListWindow.Top`: eight rows, or five lines of a grid)
    with a line above and below saying how many more there are.
  - **Picks by pointer** walk the game's cursor from where the game has it
    (`CommandList.Step`: the column first while the cell it reaches exists, then
    the rows). Each tap is planned again from the game's cursor; a tap that took
    it further from the row asked for ends the walk instead of swinging. A hover
    picks only when the pointer itself moves (`PointerMoveEvent`), never when rows
    move or change under a still pointer.
  - **Empty cells** (`0x00ff`, and `0xffff`/`0xfffe`) are blank and can't be
    picked. A kernel id with no name reads as hex only in development builds
    (`UiText.Kernel`).
  - **Counts.** An item's count (or a spell's MP, by the list's own part) sits at
    the row's right, as the game draws it; no count where the game draws none.
  - **The help line** for what the cursor is on (`UiText.BattleHelp`) is a box of
    its own above the window, always two lines high, so the window never changes
    size as the cursor moves.
  - **Greyed rows** are the cells the game greys (`TOCheckBtlCommandUse` below
    0: a tutorial's locked command, too little MP, nothing left). They can be
    hovered but not confirmed.
  - **The status line** at the top centre is the game's `g_BtlSimpleHelpMes`:
    line 0, its message cue ("Stole Grenade!", first strike, gil), else line 1,
    the sign window naming the item or ability in use. It lives in the battle's
    safe area, so it hides under the Esc menu with the rest of the battle UI.
  - **Overdrive and Trigger.** Each party row has an Overdrive gauge (the battle
    actor's `+0x5bc` of `+0x5bd`) that glows when full. When the game would open
    its left page for the one choosing (`MsCheckLeftWindow`), a tab over the
    window says "Overdrive", "Trigger" or both; Left, or a click on the tab,
    opens it. On that page each row says whether it is an Overdrive (it costs
    the gauge) or a Trigger Command. Proven in play: the Overdrive tab in the
    Sinspawn tutorial (field 86 from developer save 1, where the game fills
    Tidus's gauge). The Trigger half is proven only by the native and EditMode
    tests: at Tros (developer save 4, `--battle=4,0,0`) the game did not offer
    Pincer Attack (`MsCheckLeftWindow` 2, not 3), and no developer save tried
    reaches a Trigger battle.
  - **Sensor and Scan** (lane B48, `Battle/SensorModel.cs`, `Battle/SensorView.cs`,
    `ffxu_battle_sensor`). Read from the game's live rules on each battle update
    (`MsMenuCheckLook`, `MsMenuCheckChrLook`, `MsMenuCheckChrLive`,
    `TOBtlCtrlInfoWin`, `TOBtlCtrlInfoWinMes`, `TOBtlDrawLibraWindow`): while
    aiming at a single fiend with an active, able party member or aeon holding
    Sensor (`+0x6bc` bit 0, e.g. Valefor or a Sensor weapon) — or at a fiend
    previously hit with Scan (`+0x616` bit 0) — the targeted fiend's HP / Max HP
    appears right-aligned in its target row, and its elemental affinities
    (Weak/Absorb/Immune/Half), active statuses and Sensor help text
    (`MsGetMenuChrInfo(chr, 1)`) appear in the help box above the target window.
    Fiends hidden from Sensor (`+0x5b8` bit 3) keep HP/affinities/statuses hidden
    until Scanned; nothing is revealed without Sensor or Scan. When Scan is cast
    (`LIBRA_STATE` 2..=6), the Scan popup shows name, HP / Max HP, STR, MAG, all
    four elemental rows, status immunities (`g_LibraLines`) and full Scan help
    (`MsGetMenuChrInfo(chr, 2)`), styled for both Remastered and Classic looks.
    The overkill threshold (lane B319): wherever that HP shows, the help box's
    first row shows the fiend's overkill threshold (`Overkill 1234`, the
    monster record's `overkill` value: the killing action's HP damage must
    reach at least it; `MsCalcCommand` resets a counter to it per action, so
    the line shows the fixed threshold, not the counter). Hidden when the
    threshold is 0 or the battle runs with `NO_OVERKILL` (`0x0112a914`) set,
    so no blank gap or empty box appears. The Scan popup lists the same number
    as a third stat (`OVERKILL`) after STR and MAG.
    Self-check: `--selftest-sensor[=none|on|scan]` (`Battle/SensorSelfTest.cs`).
  - **Hover highlights only, exact pixel picking, click-to-aim and confirm lock (lane B85).**
    Hovering a 3D battler, a target-list row or a CTB row highlights that battler in ice-white
    without moving the game's cursor or battle camera. Clicking a non-current target aims the
    game's cursor there (first click on the opposite side swaps and aims); clicking the current
    target (or any member of a whole-side aim) confirms. From the confirming click until the
    target pick closes or the action starts, `AimWalk.ConfirmLocked` sends the game no further
    aims, and press-to-release drift keeps the body under the mouse press (`InputSystem.onEvent`
    rising-edge position). Body picking reads a quarter-resolution `R8_UNorm` `TargetId` buffer
    (`AsyncGPUReadback`, one frame late, box fallback only before the first readback) rendered
    through the same vertex/cloth/hidden-part/depth path as the battle outlines.
  - **Depth-tested battle outlines with cloth, hidden parts and underwater wobble (lane B85).**
    Every battle character/cloth/map/water shader carries custom `FFXU_TargetMask` and
    `FFXU_TargetId` passes using the renderer's own material, cloth displacement (`ClothView`),
    `_AlphaThreshold` hidden parts, alpha clip, and scene depth (`ZTest LEqual` against the
    camera depth buffer, including transparent water). When underwater refraction is active
    (lane R8 `_UwWobble`), both the outline composite and ID-buffer sampling apply the exact
    wobble UV warp so outlines stay locked to what the player sees.
  - **Party swap button and live reserve list (lane B85).** `ffxu_battle_view` version 6
    carries the choosing actor's Change (`0x3002`) availability (header byte 51) and live
    reserve party records after B92's target lists (header byte 71 = count, 24-byte header +
    status strings per member). The tab row shows a `Party` button on depth-0 and depth-1 side
    pages (`0xc`/`0xd`) — greyed with the reason when swapping is disallowed (`no reserve`,
    `locked`, `aeon`) — driving the game's own swap key (`A` on main, `S`/L1 on side pages).
    When the Change window (`0xa`) opens, `BattleMenuView` renders live reserve rows with staged
    3D headshots (`BattlePortraits.AssignReserve` on `HiddenLayer`), HP/MP bars and decoded
    statuses; clicking a row confirms through the game's own Confirm.
  - **`‹ Back` tab (lane B85).** At index 0 of the fixed-height (`24 px`, `flex-wrap: nowrap`)
    tab row whenever Cancel steps back one level (Party `0xa`, Items, Magic, Skill, Special,
    Summon, depth-2 Weapon/Armor/Overdrive/Trigger, and the Target window; hidden at depth 0
    and depth-1 `0xc`/`0xd`), clicking `‹ Back` sends the game's own Cancel once.
  - **Cost.** The help and status lines are read again only when the game's
    update changes. `--battle-ui-profile` logs the native battle read's
    game-thread time. Measured on test-box (exclusive, Tros, save 4) with the
    20-cell Item list open: the whole read averaged 249-284 µs a game update
    (375 µs at most). The list's per-cell checks were 24-27 µs (45 µs at most)
    and `MsCheckLeftWindow` 8-9 µs. With no list open the read is 120-150 µs:
    the turn order and the preview were there before this lane.
  - **Checks.** `--selftest-battle-ui --battle-ui-walk` walks the lists in
    columns. `--battle-ui-item` adds an item use, and `--battle-ui-command=Steal`
    uses that command instead, found among the top commands or in their lists.
  - **Battle list fit, 2-row status chips with hover tooltips, opening quotes, Sphere Grid magic headers, and Mods version tags (lane B424).**
    - Battle command/item/magic/skill/gear lists (`MenuList.FitLongLabels`, `Battle/BattleListRowFit.cs`) reserve `.ui-count`, `.ui-cursor` and `.ui-gear-mark` (`flex-shrink: 0; text-overflow: clip`) so counts and MP costs are never cut; long names progressively step down in font size / letter-spacing and wrap to two compact lines before any ellipsis.
    - Battle status chip strips (`Battle/BattleStatusChipStrip.cs`, shared by `#targets` and `SensorView`'s `#sensor-status-pills`) pack greedily across up to two saturated rows (accounting for Yoga trailing margins and post-layout geometry verification) before appending `+N`, and hover tooltips (`Battle/BattleStatusTooltip.cs`) show full status names on every chip and all hidden statuses on `+N` with the tooltip's bottom-left corner aligned at the mouse pointer and lifted above the chip strip so neither the cursor nor any chip is covered.
    - Every native display text export (`ffxu_decode_text`, `kernel_name`, `kernel_help`, `grid_node_name`, `place_name`, `weapon_name`, `loc_text`) decodes through `Classic::decode_for_display` (`message_text::display`, lane B16b) as the single source of truth for context-based opening quotes, leaving `Classic::decode` lossless for editors and avoiding C# double conversion in `MessageView.Markup`.
    - `SphereGridView.PanelHeaderText` maps every Sphere Grid panel index to its `eiAbmStart` list (panel 4 = `WHITE MAGIC` / kind `0x45`, panel 5 = `BLACK MAGIC` / kind `0x44`).
    - `.pc-mod-title-row` and `.pc-mod-title-left` (`pc-menu.uss`) enforce `flex-wrap: nowrap` with `flex-grow: 1` and `flex-shrink: 0` on `.pc-mod-version` / `.pc-mod-badge` so version chips stay on the mod name line at every UI scale.
    - Live check: `--selftest-battle-ui-small --devsave=82 --mods --assume-focus --ui-scale=85|150 --battle-ui-small-shots=DIR` (`SelfTests/BattleUiSmallSelfTest.cs`).
  - **The label measure lives beside the list, never in it (lane B486).** A `FitLongLabels` list measures names on a hidden
    label (`MenuList._measure`). It is a child of the list's parent, not of `Root`: inside a wrapping grid (`SetColumns`) an
    absolutely placed child still joined the flex-wrap layout and made every row as tall as the grid (build 220: 98.9 px against
    48.2 px at 631x1343, UI 75 %). Tests: `BattleMenuGridRowHeightTests`.
  - **Target names whole, rows of one height (lane B441).** A Target row's parts lie in a body that wraps
    (`#targets .ui-row-body`, `MenuList.WrapUnderName`): a fiend's HP line and status chips that have no room
    beside its name go under it, and a name is never cut with an ellipsis while a smaller size shows it whole
    (`BattleListRowFit`). Every row is one height whatever the aim shows (a 41 px body: a name's line of 26 px over
    the HP's of 15 px), so the list keeps its shape as the aim moves. Where a row has wrapped, its chips fill one
    row and the rest sit behind `+N` (`TargetStatusStrip.UpdateRowLimit` in `BattleMenuView.cs`, decided from the
    parts' room as laid out). The view is drawn once a game update, not once a frame, and a text new in that
    update is laid out a frame later: the rule is asked again whenever the layout moves the name, the HP line or
    the strip (`TargetStatusStrip.OnPartGeometry`), and nothing in it measures a text (a label the panel has not
    laid out yet measured as nothing, or with another text's width); else a row that just got a long name kept
    two chip lines over its HP until its next update. A name too long for any one-line size (none of the game's
    in eight languages; a mod's) wraps onto two lines in a row 10 px taller. A name is measured for its size on
    one label of the list's, kept at the full size (`MenuList.BaseWidth`): measured on a row's own label at
    whatever size it showed, the estimate changed with the size it was asked from, and a row whose two answers
    differed changed shape on every layout pass for good (the lane's review). A size the layout finds too wide
    for a name is not given to it again while the room is the same (`Row.FitFloor`). The check after a layout
    is told by the size the label shows against its tier's, not by the size at its last applying (a list shown
    twice over at one size was never checked again, and the game's longest Japanese name stayed one size too
    large at UI 100 %); at a list's first layout, where no label has a width to measure with yet, no size is
    chosen (`BaseWidth` gives 0) until the next one. Checks:
    `BattleMenuTargetNameTests` (every fiend name of every language, UI 85/100/150 %, 16:9 and 4:3, the widest
    party names, and a row in the update its name and HP change); live: `--selftest-battle-ui-small` stages such
    rows (`BattleMenuView.StagedTargets`), asks each frame from the 8th to the 90th, fails with the rows as then
    laid out, and takes `06b-target-names`.
    The pass needs proof the action ran, and every status line is logged and
    pictured ("Steal", then "Stole Grenade x3!" at Tros, developer save 4,
    `--battle=4,0,0`). `--battle-ui-full-gauge=N` has the native library fill
    party actor N's gauge at the first turn menu. That is for self-checks only:
    it is refused without a `--selftest-` argument (no developer save has one
    full). `--battle-ui-stop-after-item` ends the check there.
  - **Known issues** (lane B21's re-review, for later):
    - The profile's `left` timer also covers growth, gear and the CTB window
      (`battle::read`), so it overstates `MsCheckLeftWindow` a little.
    - A click on the Overdrive/Trigger tab taps Left directly, outside
      `MenuList`'s blocked and intent path, so it can interleave with a walk
      the pointer started.
    - `first_turn_menu` is any top-page menu, not only the battle's first.
    - A deferred full-gauge job waits for as long as no battle runs.
    - `MenuList.Pump`'s exits (wrong way, stall) have no EditMode test; the
      live walk check covers them.
    - Opening battles whose results list no character (field 85) end the
      battle check by timing out on the results, and a battle the Attack-only
      check loses (battle 34 from developer save 12, the summon fight) times
      out on the title after its walk passed.
  - **Check:** `--selftest-battle-ui --battle-ui-walk --devsave=7` opens every
    top command and, in each list in columns, picks the 1st, 2nd, 3rd and last
    entries by key and by pointer, holds the pointer still while the keys move
    the cursor away, and checks every shown cell; it fails 5 s after the walk
    stops moving, saying where.
- **The results** (`BattleEndView`) follow the game's own count, so Confirm, a
  click or a tap skips it as in the game. Each character has the bar to the
  next sphere level with a pip per level gained; "+N AP" and "+N gil" stay on
  screen and fill as they are counted. Size, row, spoils-tray, and page
  changes (member joins/leaves, dense/tight switches, gil counting, and the
  gear exchange) animate smoothly in real time with `ResultsSizeAnimator` (one
  cubic Hermite ease-in-out curve, C1 retargeting, frame-drop `dt` clamping,
  fixed numeric widths, zero settled layout rebuilds). Before the results open, `MsBattleProcess`
  fades the battle to black (`Sg_FadeOut(10)`, held as an opaque black screen
  filter until `TkBtlEndCtrl` state 8 calls `Sg_FadeIn(15)`) and frees the
  battle (`MS_BATTLE_FREE`). While `TkBtlEnd` runs inside `TkMenuMainLoop`,
  `Sg_MainLoop` skips its world `update` and `draw` passes; `AtelExecMenuCtrl`
  reloads the field map and characters in the background mid-results, but
  `PhyreScene`'s camera matrix (`+0xfa04`) stays on the battle arena and the
  field characters are not drawn (`0/0`) until results close. Because neither
  the live field nor the live battle is drawable during `TkBtlEnd`,
  `ResultsBackdropCapture` captures one pre-fade frame at
  `BeforeRenderingPostProcessing + 1` (before `ScreenPass`'s shatter and fade):
  the overworld frame on the first frame a battle starts from a clean field room
  (giving the overworld camera behind the glass), falling back to the battle's
  last unfaded frame when the battle-end fade starts (for cutscene or chained
  battles), and keeping the sea-glass gradient when nothing can be captured or
  in Classic. When the gear won does not fit, the game's exchange runs: the gear
  held (rows from `ffxu_battle_view`, six shown as in the game, scrolled with
  the game's Up and Down) beside the gear won. The exchange needs the panel's
  height, and the AP is counted by then, so the characters' rows fold to name
  and AP, two or three to a line. When a page is still too tall, only the
  spoils give way. "Done" sends the game's Select
  and "Back" its Cancel, and each button names the key bound to it
  (`GameInput.BindingName`).
  Lane B461 (the owner, 2026-12-16: the exchange "can change size when scrolling"):
  the held list keeps one height from the top of the list to its bottom. On the
  first laid-out frames of an exchange every held row is presented once (the box
  clips all but the first) and `GearRowParts.RefreshLayout` reads the whole list;
  a row that needs two lines anywhere makes every row two-line (`ForceLines`) for
  the rest of the open, and the list is read again only when the column grows
  narrower than it was read at and then stands still. A row's rects are NaN before
  the first layout pass, which the reading's guard holds back (it used to let NaN
  through and read every row as one line). The gear-full banner settles at its
  label's measured height at every UI scale (`FullMeasuredMinH`, one line for the
  estimate and for the Tick's reading): a label under 24 px, as at a small UI
  scale, was asked for at its estimate by `Render` and at its own height by the
  `Tick`, each frame, and the banner, with the panel under it, shrank for seconds
  after the exchange opened. Checks: `BattleEndGearExchangeTests`
  (`TheHeldListKeepsOneHeightFromTheTopOfTheListToItsBottom`, and
  `EveryShownHeldRowEndsWhereTheMoreLabelBeginsOnEveryFrameOfAScroll`: the list
  scrolled down row by row and back, a frame each, no row shown past either
  "more" label). The live self-test (`--selftest-gear-exchange`) reads its rules
  once the view's own animations have ended and judges a row by what is shown of
  it: while the panel opens, the spoils row's height animation leaves the held
  box a pixel shorter than its rows for some frames (release 224 as well), and
  the box clips them.
- **3D spoils** (lanes B107 / B121, `Battle/SpoilsModel.cs`, `Battle/SpoilsModelStage.cs`):
  on by default in both the Remastered and Classic looks (Settings › Interface › "3D spoils";
  `--spoils-3d=on|off` wins in both looks),
  dropped equipment in "Equipment won" renders as small, slowly turning 3D
  models (all 41 party weapon models `w001..w065` and 33 party armour models
  `w066..w098`, resolved at run time from `w_name.bin` via `ffxu_weapon_model`)
  in a tray strictly below the gear text rows (tiles under 64 px omit captions
  so labels do not truncate). Pending drops are pre-imported
  during the battle victory sequence via `BattleView.SpoilModels`
  (`ffxu_battle_spoil_models`, a call of its own so the `ffxu_battle_view`
  bytes stay as other lanes extend them), loaded and instantiated
  asynchronously through `ClassicLibrary`, and drawn into one shared 4× MSAA
  render-texture atlas by a `CommandBuffer` on
  `RenderPipelineManager.beginContextRendering` (studio lighting matching
  `LoadingView` and `BattlePortraits`). Closing the results screen or toggling
  the setting off releases every render texture, command buffer, and model
  instance.
- **2D item icons** (lane B121, `ItemIcons.cs`): item rows on the battle
  results screen (`BattleEndView`), battle Items list (`BattleMenuView`), field
  Items menu (`FieldMenuView`), item shops (`ShopView`), and Sphere Grid
  Use-Sphere list (`SphereGridView`) draw the game's own 2D icons from
  `menu_us/d3d11/icon.dds.phyre` (sheet `0x3dc0`, 17 icons per row of 15 × 18
  logical texels over 256 × 128), mapped per item id from `item.bin` byte
  `+0x14` via `ffxu_item_icon`. The atlas is decoded once asynchronously on a
  worker thread and cached for the session (zero per-frame decode or allocation).
  - **Check:** `--selftest-drops-3d --devsave=7 --battle=8,0,4` with
    `--drops-3d-shots=DIR`, `--drops-3d-survey=DIR`, `--drops-3d-clip=DIR`,
    `--drops-3d-cost`, or `--drops-3d-leak=20` (fastest with `--speed=4`, about
    160 s; at ×1 the check allows 240 s plus 35 s per battle, so give the run 1000 s).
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
  `Battle/BattleLayout.Container` (an element named `battle-safe`), which fills
  the UI safe area (`Full width` in landscape by default, or the player's chosen
  `UI layout` in Settings › Display; portrait and below 4:3 keep B11's margins).

Player check: `--selftest-battle-ui --devsave=7 [--battle=F,G,N]` fights a
battle to its end and checks the bar, the names and the results;
`--battle-ui-shots=DIR` saves a picture of each stage, and `--battle-ui-cost`
measures what the bar costs per frame (run it on a real GPU;
`--battle-ui-stop-after-cost` ends the run with its result once measured). The exchange
opens only with 200 pieces of gear held, which no developer save has: with
pictures asked for, the check lays it out from a made-up state
(`BattleEndView.Staged`) and names those pictures `staged-`. The same goes for
what only a late save would show: the exchange and the results with seven
characters, and a command list of fifteen rows (`BattleMenuView.StagedIds`).
They show the layout, not the game.

Lato Regular by Łukasz Dziedzic is bundled under the SIL Open Font License,
version 1.1; see [Lato-LICENSE.txt](Lato-LICENSE.txt). Game text is decoded
at runtime; game artwork and font files are not distributed here.

### Name entry (`NameEntryView`)

When the game opens its name-entry screen (menu slot `0xe`, `Menus.MainMask & 0x4000`,
for Tidus, an aeon, or the airship password) and enters input state 4, the native core
(`native/ffx-unity-core/src/abi/name_entry.rs`) reads the active target, prompt text,
default name, `MenuItem_CellTable` character cap, and the exact allowed key tables for
the active language. `NameEntryView` polls `FfxGame.NameEntrySeq()` with zero per-frame
allocations while closed, opens a modal over the scene pre-filled with the default name,
captures game input so keys never leak to the game, and supports direct keyboard typing,
mouse clicks, and gamepad navigation over a built-in on-screen keyboard. Submitting
validates against the game's length and character rules (falling back to the default
name when blank for character targets), writes the tokenized 4-byte entries to
`g_TkMenuItemKeyUse`, and advances the window to state 5 so `MenuNameEntry_Commit`
writes the save name, sets the default-match flag, unlocks aeon achievements, chains
the Magus Sisters (`15..=17`), and closes the screen cleanly.

Player check: `--selftest-name-entry` (with `--devsave=N` or `--loadpack=PATH`, or
`=newgame` from the title) drives to a naming moment, checks the default name and live
rules, captures `--name-entry-shots=DIR`, submits a custom name (default `Blitz`,
override with `--name-entry-value=NAME`), and verifies `Save.Members[target].Name`.

### Direct character & aeon rename (`CharacterRenameView`, `StatusPage`)

Players can rename Tidus, all other party members (`0..=7`, including guest Seymour),
and all 10 aeons (`8..=17`: Valefor through Mindy) at any time once a save is loaded,
from two menu entry points:

- **Esc › Rename characters** (`PauseView` Home row + `CharacterRenameView`): opens a
  categorized Party / Aeons list over the paused menu backdrop, defaulting to
  joined/unlocked characters with a **Show all** toggle (`Tab` / gamepad `Y`/`△`) to
  view or pre-rename all 18 slots.
- **Triangle › Status › Rename** (`StatusPage`): a **Rename** button in the Status
  footer (or pressing `R`) renames the currently viewed party member or aeon directly.

Both open `NameEntryView` in cancellable manual mode using the active language's
allowed key tables and byte/character limits from `ffxu_char_rename_catalog`. Applying
a name (`ffxu_char_rename_apply`) writes the 20-byte `g_SaveChrNames` slot (setting
`+0x12` language and `+0x13` default-match flag; blank text or the default name
restores the default) and mirrors it to active battle RAM (`actor + 0x540`) without
triggering story aeon achievement unlocks. Changes persist on the next save.

Player check: `--selftest-char-rename --devsave=N [--rename-shots=DIR] [--rename-name=NAME]`
(`Runtime/SelfTests/CharacterRenameSelfTest.cs`): opens Esc › Rename characters,
verifies the "Show all" toggle (all 18 targets), renames row 0 through the manual
modal so the `Default: …` subtitle renders beside the name, fails when the
subtitle's bottom is more than 1 px off the name's, captures both Remastered and Classic looks when `--rename-shots` is set,
and closes cleanly back to field control.

### Key hints: a message that only names keys is a block of badges (lane B361)

A game message whose every line is one button icon, a separator (`:`, `：` or space) and non-empty words after it is
drawn as one left-aligned block, not marked-up rich text: a column of key badges (`.message-key`, the intro skip
hint's key look, with `.message-keys-classic` square badges in Classic look) and beside it a column of the words
(leading separator stripped), one row each. In bare heavy windows (`kind=1/2`), each word row uses a stroke label
and a sibling `.message-fill` white fill overlay so the words stay legible over dark or bright scenes. Bottom-right
hints (such as Baaj's `{09:30}\n{0a:41}{0b:33}: Surface\n{0b:32}: Dive{0a:41}` at `(400, 400)`) anchor bottom-right
inside the safe area with a 28 pt corner margin (`MessageView.KeyHintMargin`) across 16:9, 21:9, 4:3 and all
Interface scales. The rule is `Text/KeyHintRows.Parse`: every non-empty line begins with a button icon FFXU knows,
followed by a separator and non-empty words; blank lines, `{09:..}` and a colour code back to the default are
skipped; non-button text short-circuits with zero allocation, and any other code, two keys on a line, missing
separator (e.g. Japanese sentences) or empty words leaves the text as it was. `MessageView.Window.SetKeyHint` caches
by string value (`StringComparison.Ordinal`) so steady updates never re-parse or rebuild, and `MessageView.Tick`
re-labels badges immediately when `ButtonGlyphs.Version` or `LiveLook.Classic` changes. Tests: `KeyHintTests`.
Live: `--selftest-swim-hint --devsave=104` (dev-tools.md). FFXU's own menu help lines (`[Esc] Close    [Enter]
Confirm`) are a different style and are not key hints.

### Key icons in plain labels: help lines draw badges, not `[X]` (lane B465)

Help boxes, kernel help, results hints and other plain `Label`s show decoded game text, so a `{0b:XX}` key used to
show as `[C]`. One shared path now draws the same badges there as message windows do (lane B403's `KeyRunText`).
- **Decode**: `MessageView.Clean` still returns plain text with `[label]` for each key, so logs, search, widths and
  callers that compare strings keep working. When it writes a key, it records the key's character span with
  `KeyRunText.Remember(plain, spans)`. The trimmed text is recorded too. The registry is locked and keeps at most
  1024 texts. Every `UiText` cache (raw, kernel help, per-update battle help) goes through `Clean`, so every
  keyed game text is registered.
- **Show**: `Ui.Text(label, text)`, the shared setter, calls `KeyRunLabel.Show` first.
  - A text with no `[` on a label that never had badges takes a fast path that does no work and allocates nothing.
  - A registered text switches the label to rich text: each key becomes `KeyRunText.Rich`'s glyph run (no-break
    spaces round a bold label, a thin space between adjacent keys, `<` escaped).
  - A `GeometryChangedEvent` lays the badges out. `KeyRunText.Wrap` breaks the lines at the label's width, then
    `KeyRunText.Place` puts each badge round its run on the text baseline. `Place` is the same function message
    windows use (`MessageView`'s `PlaceRuns`).
  - Badges are painted with Painter2D in `generateVisualContent` before the label's own text: rounded
    `#84c8ba`-edged boxes in Remastered, square `#c8d8f0` boxes in Classic. They follow `LiveLook` and
    `ButtonGlyphs` without a new decode.
  - Showing the same text again does no work. A text without keys detaches the label and restores its old
    rich-text and paint settings. `[Esc]` in FFXU's own help is not a game key and stays as written.
- **Tests**: `KeyRunLabelTests` cover all 18 census arguments on 3 devices, the game's help texts through their
  caches, the baseline and line count at Interface scales 0.85-1.5, at widths 600 and 230 and in both looks, zero
  allocations on a repeat, look and device changes, detaching, and `Clean`'s spans.
- **Live**: `--selftest-button-prompt --prompt-help` (dev-tools.md) takes a battle help box and a menu help box
  for 3 devices in 2 looks.

### Fast unvoiced message skip (`MessageSkip`, lane B98)

Long unvoiced field dialogue lines are locked by the game's `TOTextScrollStep` text
crawl (2 chars/tick) compounded by `{01}` page breaks that `MessageView` already shows
in one box from tick 0. **Settings › Game › Message skip** (`UserSettings.ClassicMessageSkip`,
default **Fast (1/10)**; command line `--message-skip=fast|classic`) pushes the mode
live to the native core (`ffxu_set_message_skip` in `native/ffx-unity-core/src/msg_skip.rs`).
In **Fast (1/10)** mode, eligible unvoiced field dialogue (`0x3002` / `0x7002`, outside
battle/menus/tutorials, with no active voice, choices, or number entry) can be dismissed
after `ceil(N / 10)` game ticks (scaling with game speed) with a 0.15 s real-time floor
so an instant double press cannot skip two consecutive lines; a Confirm press inside the
lock finishes the current page's crawl without closing early. **Classic**, voiced lines
(`Native_SoundWait` `0x00d8`/`0x00d9`), timed auto-close captions (`0x7043`/`0x70a9`,
`0x2002`), choices, number entry, tutorials, battle messages, and runs with no Confirm
press are left untouched.

Player check: `--selftest-msg-skip --msg-skip-worker=W [--msg-skip-warp=MAP,ENT]
[--msg-skip-talks=N] [--msg-skip-first-ms=MS] [--msg-skip-press-ms=MS]
[--msg-skip-double-ms=50 --msg-skip-double-talk=K] [--msg-skip-clip=DIR]
[--message-skip=fast|classic] [--msg-trace]`. Working two-line double-press run:
`--selftest-msg-skip --devsave=27 --msg-skip-warp=77,0 --msg-skip-worker=12 --msg-skip-double-ms=50 --language=en --assume-focus`.

### Full-party AP share (`ApShare`)

**Settings › Game › AP share** (`UserSettings.ApShare`, default **Off**; command line
`--ap-share=on|off` or `--ap-share`) pushes the switch live to the native core
(`ffxu_set_ap_share` in `native/ffx-unity-core/src/ap_share.rs`). When **Off**, the
native hook exits after one atomic load with zero guest memory reads or writes. When
**On**, a pre-hook chained onto `MsBtlGetTerm` (`0x0079_8b70`) marks every eligible
party member (`0..8`, present in the battle party `+0x10 != 0`, not KO'd `+0xdcc == 0`,
not petrified `+0xdce == 0`, and having accumulated `AP > START_AP`) in `g_BtlTookPart`
and `g_BtlCountsBattle` (skipping Game Over and Soft Reset), so all party members appear
on the results screen and receive AP through the game's own `MsBtlGetTerm` and
`BtlEnd_CountApSteps` pipeline as if they had participated.

### Always-on Sensor (`AlwaysSensor`, lane B281)

**Settings › Game › Sensor** (`UserSettings.AlwaysSensor`, default **Off**; choices
**Off** / **Always on**; command line `--always-sensor=on|off` or `--always-sensor`)
pushes the switch live to the native Sensor observer (`ffxu_set_always_sensor` in
`native/ffx-unity-core/src/sensor.rs`). Display-only: nothing is written to game memory.
When **Always on**, targeting a single fiend behaves as if a party member with Sensor is
active (HP, elemental affinities, active statuses, and Sensor help show without a Sensor
weapon). In the battle aiming HUD, fiends with the hidden-from-Sensor bit (`+0x5b8` bit 3)
stay hidden until Scanned, and group targets, `LIBRA_AUTO`, the battle help toggle, and
Scan are unchanged. (Lua mods' `revealed` flag mirrors `PartySensor`, matching a real
Sensor weapon.)

### Triangle-menu Formation page (`Formation/`, lane B117)

FFX's Formation page (main menu option id 6) does not open a separate slot in
`g_TkMenuMainActiveMask`; the mask keeps bit `0x2` (slot 1) while `TkMenuCtrlMain`
runs in states `0x0a..=0x18` on `g_TkMenuMainRecord + 0x1c`. The native observer
(`native/ffx-unity-core/src/formation.rs`, `ffxu_formation_state`, `"FXFM"` v1)
reads `g_TkMenuPlayers`, `g_TkMenuPlayerPartyMask`, `g_TkMenuPlayerListMax`/
`ListMax2`, `g_TkMenuMainSwapFrom`/`SwapTo`, per-row `ply_save + 0x2c` flags
(`PlyJoin` bit 0, `PlyFix` bit 2, `PlyJoined` bit 4), and `g_TkMenuHelpMessage`
only while Formation is open (lock-free, zero allocation while closed).

`FieldMenuView` hosts `FormationView` (backed by `FormationModel` and
`FormationDriver` + `ffxu-formation.uss`, both Remastered and Classic looks):
active three on top, reserve below, each row showing name, HP/MP, and S.Lv,
with pending first pick highlighted and story-locked (`PlyFix`) or absent
(`!PlyJoin`) members greyed. Hover highlights via CSS only; mouse clicks walk
the game's wrapping cursor with shortest-path Up/Down taps and Confirm, never
writing party memory directly, and Back cancels a pending pick before closing
the page.

Player check: `--selftest-formation --devsave=N [--party=HEX]
[--formation-shots=DIR] [--formation-cost=S]`.

### Triangle-menu Equipment page (`FieldMenu/Equipment*.cs`, lane B153)

FFX's Equipment page (`MainMask` bit 4 / `0x10`, slot 4, `TkMenuCtrlEquip`) reads
its live state once per update via `ffxu_equipment_state` (`"FXEQ"` v1,
`native/ffx-unity-core/src/equipment.rs`, lock-free and zero allocation while
closed): slot cursor (`g_TkMenuEquipAltMode`), worn Weapon & Armour records with
names/abilities/slots, list window (`EQUIP_WINDOW`, `MENU_ITEM_LIST`) in game
order including Armour's unequip row, `equipped_by` wearer, celestial flags,
read-only `MsSetSaveParam`-exact stat previews, HP/MP drop confirmation dialog
(`YES_NO_WINDOW`), L1/R1 member order (`g_TkMenuPlayers`), and `g_TkMenuHelpMessage`.

`EquipmentPage` (backed by `EquipmentState`, `EquipmentModel`, `EquipmentDriver`,
and `ffxu-equipment.uss`, both Remastered and Classic looks) reuses lane B80's
`GearCompareModel` for abilities/slots/power/crit/formula comparisons beside
colour-coded stat deltas, a clickable L1/R1 member strip, and a scrollable gear
list. Hover updates only the comparison pane and stat preview; clicks walk the
game's cursor with scan codes and confirm (B29).

Player check: `--selftest-equipment-page --devsave=N [--party=HEX]
[--equipment-shots=DIR] [--equipment-cost=S]`.

The slot cards' ability cells (lane B435, the owner's "Victorious" report) are two fixed rows (`equip-slot-row`) of two
19 px cells (`equip-slot-ab`: one line of 13 px text each, cut with an ellipsis; a name of 20 letters or more, which
does not fit half a card at UI 150 %, takes 11 px instead, `equip-slot-ab-long` (the review of the lane); empty ones
hidden) inside the card's
fixed height, for weapons and armour alike. Before, one wrapping row laid each line 36 px tall and, in the player, one
cell a line, so a third name fell off the card.
`EquipmentMarksSteadySizeTests.GearSlotCardsKeepTheirAbilitiesInTwoColumnsInsideTheCard` lays the cards out from
1280×720 to 3840×1080 at 80-150 %, both looks.

### Triangle › Status and Overdrive (lane B162)

`StatusPage` (`MainMask` bit 6, `TkMenuCtrlStatus`) and `OverdrivePage`
(`MainMask` bit 21, `TkMenuCtrlLimit`) under `Runtime/UI/FieldMenu/` draw the
full pages in both Remastered and Classic looks (`ffxu-status-overdrive.uss`)
with lane B150's member strip atop each page and compact responsive layout at
720p and below:

- **Status (`FXST` v1, `ffxu_status_state`)**: HP/MP/AP/S.Lv/Overdrive vitals,
  grouped level-free stats with equipment bonuses, elemental affinities (weak,
  half, immune, absorb, weapon strike), current/auto/SOS statuses, armour status
  immunities and wards, equipped weapon and armour with auto-abilities, learned
  abilities counts, and the game's Confirm-opened ability sub-pages.
- **Overdrive (`FXOL` v1, `ffxu_overdrive_menu_state`)**: Overdrive gauge and
  current mode header, two-tab bar (`Overdrives` / `Overdrive Modes`), all 17
  Overdrive modes with learned/equipped markers and learning progress bars
  (`ply_save.bin` initial counters vs live remaining counters), plus the
  member's Overdrive techniques (or Yuna's unlocked Aeons). Clicking a learned
  mode drives the game's own inputs via `OverdriveDriver` without writing save
  or party memory (lane B29).

Player check: `--selftest-status-page --devsave=N [--status-shots=DIR]
[--status-cost=S]`.

### Triangle menu single-line headers & layout-driven arrow navigation (lane B293)

- **Single-line headers (`ffxu-sphere-grid.uss`, `SphereGridView.cs`, `ffxu-equipment.uss`, `EquipmentPage.cs`, `ffxu-items.uss`, `ffxu-abilities.uss`, `ffxu-status-overdrive.uss`, `ffxu-formation.uss`, `ffxu-party-picker.uss`)**:
  Every Triangle menu header row, member tab strip, sphere-count strip, and stat bar sets `flex-wrap: nowrap` so fractional `scaledPixelsPerPoint` under `ScaleWithScreenSize + Expand + InterfaceScale.Panel` never spuriously wraps an auto-width flex row onto a second line on wide windows (21:9, 32:9, or arbitrary ultrawide aspect ratios). At narrow logical widths (4:3 or 16:9 at 162%–200% Interface scale, ~985 panel units), `SphereGridView` (`sg-topbar-compact` < 1140 px, `sg-topbar-tight` < 860 px) and `EquipmentPage` (`equip-header-compact` < 960 px) tighten font sizes, paddings, and margins before overflowing or wrapping. Verified in EditMode by `TriangleHeaderLayoutTests` (real Unity UI Toolkit Yoga layout across 4:3, 16:9, 21:9, 32:9 and owner window sizes at 30%–200% scale).
- **Sphere Grid extra sphere stock row (`SphereGridStock.cs`, `SphereGridView.cs`, `ffxu-sphere-grid.uss`, lane B358)**:
  The Sphere Grid top bar's second row (`#sphere-topbar-subrow`) pairs the selected character's stats row on the left with a right-aligned, wrapping chip bar (`#sphere-extra-stock-bar`) showing every held (`count > 0`) non-basic sphere item discovered from the game's `item.bin`/`sphere.bin` snapshot (`SphereGridBoard.Spheres`). Items are classified by `sphere.bin` behaviour/range/special fields (never a hard-coded item list), grouped Special / Key / Attribute (+ Clear) / Movement / Other in stable order, coloured to match their board node glyphs, named at run time from `UiText.Kernel` with shared sphere-affix stripping and full-name + count hover tooltips (`#sphere-stock-tooltip`), and cached for zero per-frame allocation. Verified in EditMode by `SphereGridLabelLayoutTests` and live by `--selftest-sphere-grid=stock`.
- **Layout-driven arrow navigation (`MenuListWindow.cs`, `GameInput.cs`, `OverdrivePage.cs`, `OverdriveDriver.cs`, `PartyPickerView.cs`, `PartyPickerDriver.cs`)**:
  Every FFXU list that redraws a game grid or list in another shape routes directional controls through one shared helper (`MenuLayoutNav.FindTarget` + `MenuNavRepeat`) while `GameInput.SuppressDirectionalInput` withholds raw directional keys/D-pad/stick from the game (keeping Confirm/Cancel/L1/R1 and driver taps active, with a release barrier on exit):
  - **Overdrive › Set Mode**: FFXU draws all 17 modes (learned + unlearned progress cards) in 2 columns over FFX's packed learned-only `LIMIT_WINDOW2`; Up/Down/Left/Right move to the nearest learned mode in our drawn 2D grid and walk `LIMIT_WINDOW2` via `OverdriveDriver.FocusMode` without confirming.
  - **PartyPicker (multi-row)**: when `PickerLayout.Fit` wraps party cards onto 2 rows (4:3 / narrow), Up/Down move between rows and Left/Right along each row via `PartyPickerDriver.Focus` without confirming (single-row keeps `GameInput.HorizontalListNav`).

Player check: `--selftest-menu-lines --devsave=N [--menu-lines-shots=DIR]
[--menu-lines-label=TAG] [--menu-lines-overdrive]`.

### Monster Arena (`Arena/`, lane B289)

All Monster Arena capture-list and training/fight screens run inside FFX's
`sa_menu` engine under `TkMenuCtrlHelp` (`MainMask` bit 11 / `0x800`, slot
`0xb`, `SA_MENU_SBIN == 8`, `mon_boku`); no Monster Arena `.swf` exists. The
Arena Keeper's dialogue and choices use `MessageView`, and his weapon and item
shops (`0x2e` / `0x2d`) use `ShopView` (lane B102).

- **Native observers**: `arena_captures.rs` (`ffxu_arena_captures`, `"FXAC"` v1,
  shared with lane B291 `capture-helper`) reads the 139-entry monster list
  (`0x00c86708`), save capture counts (`MsGetMonsterCapture`), and unlock flags;
  `arena.rs` (`ffxu_arena_state`, `"FXAR"` v1) evaluates the active `sa_menu`
  page's visible records, expanded localized strings, capture counts, battle
  fees, shifted modal dialogs, and 8-way navigation links purely read-only on a
  private copy-on-write `Overlay` (zero work while slot `0xb` is closed).
- **UI**: `FieldMenuView` hosts `ArenaPage` on bit 11 (`ArenaState`,
  `ArenaModel`, `ArenaDriver`, `HelpDiagramCache`, `ffxu-arena.uss`) in both
  Remastered and Classic looks: Monster Arena 2-column Area Select, 1-column
  Fiend Lists (pre-unlock capture list, per-area fiends with `x/10` counts and
  Gil fees, Area/Species Conquest and Original creations), Prev/Next pager,
  Confirm Yes/No & Notice modal dialogs, plus full Sphere Monitor (`sbin == 11`,
  all 12 world tutorial helper consoles) and Triangle › Help (`sbin == 5`)
  support (lane B304): single-column menus, 2-column topic grids (`Basic Terms`,
  `Overdrive Modes`), diagram-only pages (`Basic Controls`), side-by-side and
  stacked illustrated articles with runtime-loaded localized `helpgra` diagrams
  (`help5`–`help16`), 2×2 callout cards (`Battle Mode`), and rich-text prose.
  Mouse clicks walk the page's live navigation graph via BFS and scan-code taps
  (B29/B85), never mutating guest memory.

Player check: `--selftest-arena=probe|preunlock|unlocked|shops|help --devsave=82
[--arena-shots=DIR]` and `--selftest-tutorial-machines=calm|kilika|help
--devsave=82 [--tutorial-machines-shots=DIR]`.

## FFXU's own input in an unfocused window (lanes B322, B332)

A run of FFXU's own input goes on while another window has the focus. Its owner keeps an `AutoInputHold`
(`Runtime/AutoInputHold.cs`) in step each tick: `Sync(host, want)` takes the host's auto-input the tick the run
starts and gives it back the tick it ends, is cancelled, is blocked or its view closes. While it is held the
native game is told its window is active and the run's taps go (`GameInput.Gates`); the player's own keys, mouse
and pads still wait for the window. The host drops every hold when it fails.

A failure of the UI's tick that goes on keeps the views after its line from ever ticking, so a run there
could never let its hold go. Two ticks failing in a row switch FFXU's own input off and drop every hold
(`GameHost.DisableAutoInput`); a failure that stands alone switches nothing off (the views all tick
again), and after `GameHost.AutoInputRecoveryTicks` (60) clean ticks the input is allowed again, a run
that still goes taking its hold on its next tick. Each tick tells the host it began first thing in its
try (`UiTickBegan`), so a room load's early returns are clean ticks; the catch asks `UiTickFailed`,
which does not look at the once-only flag the battle's followers share with the tick. The log has the
exception that tripped the switch, then
`ffx input: FFXU's own input is switched off (the UI's tick failed two ticks running)`, and later
`ffx input: FFXU's own input is allowed again`.

Owners, each through its own `AutoInputHold`: the cutscene skip (`PauseView`; taken by an edge of its
own in B322), every goal of the Sphere Grid driver (`SphereGridView.Pump`), the cloister skip
(`CloisterView.Tick`, `CloisterRules.SendsInput`), auto Tech Copy (`Ui`, while the match record says the
core holds Confirm), the opening's logo skip with Skip intro (`OpeningView`) and a load's way out of the
game's menus (`SaveController.TickPending`).
The opening's view does not tick while the PC menu is up (`Pause.Blocking`): that tick lets its hold go
(`OpeningView.NotTicked`) and the view's next tick takes it again if the logo is still being skipped.

A run is input sent long after the player's last action at the window (a sweep takes up to two minutes, a skip or a
Tech Copy needs no click at all). The answer to a click (a list's walk to a row, a tab or a button's one tap) is
not a run: it is bounded to about two seconds by its driver and follows a click at the window, so it keeps waiting
for the focus. Click-to-move's stick is the player's steering and stops at a focus loss as before.

Checks: `AutoInputRunTests` (EditMode); live, `--selftest-sphere-grid=upgrade --grid-unfocused` and
`--selftest-cloister=skip --cloister-unfocused` (`--grid-plant-hold`, `--cloister-plant-hold` plant the old
behaviour). The host logs `ffx input: FFXU's own input held by ...` and `... let go by ...` on each change, and F12's
input line names who holds.

## Menu directional hold-repeat (lane B359)

Every FFXU menu (`PauseView`, `OptionsPanel`, `Ui` Saves/Stopped, `MenuNavRepeat`, `StatusPage`, `NameEntryView`,
`OperationsMenu`, `DebugLauncher`, `TestHelper`, `AtelView`, `RoomGraphView`) and every native FFX repeat path
(`Pad_RepeatButton`, `TOMenuGetPadStatus`, `TOGetPadStatus`, `AbmapReadPad`, `InputManager_UpdateHoldTimers` /
`Virtuos_InputManager_isRepButton`) shares one real-time repeat profile (`Runtime/MenuRepeat.cs` mirrored in
`native/ffx-unity-core/src/input_timing.rs` via `ffxu_set_menu_repeat_speed`), keeping B333's single-tap invariance
across ×1–×16 while accelerating on long holds:

- **Normal** (`0`): 233 ms delay, 100 ms base (10.0 Hz), after 1.00 s -> 50 ms (20.0 Hz).
- **Fast** (`1`, default): 200 ms delay, 75 ms base (13.3 Hz), after 0.90 s -> 37.5 ms (26.7 Hz).
- **Fastest** (`2`): 170 ms delay, 50 ms base (20.0 Hz), after 0.75 s -> 33.3 ms (30.0 Hz).

Settings › Controls › **Menu repeat speed** (`PcMenuChoiceRow`, live-applied, persisted in `UserSettings.MenuRepeatSpeed`,
overridden by `--menu-repeat=normal|fast|fastest`). On the real clock, `TkMenuListWindowCtrl`, `TkMn2CtrlSelItemsWindow`,
and `MenuItem_ListWindowCtrl` cut short their 1-row scroll timer when a vertical repeat arrives so held repeats are not
dropped at ×1. Virtual-clock runs (sweep, replays) remain untouched.

Checks: `MenuHoldRepeatTests` (EditMode); native `input_timing::tests` and `platform::tests::bridge_key_and_pad_latches_add_at_most_one_poll_to_first_repeat`; live `--selftest-hold-repeat`.

## Party chooser poses, draw order & FFX-2 retargeting (lane B382)

- **Highlighted member drawn in front (`PartyPickerView.cs`)**: `PickerEnsembleLayer` draws all visible party-chooser 3D quads in one batched element behind the stat plinths in `PickerDrawOrder.Build` order (unhighlighted in lineup order, then secondary highlight, then the active highlight on top for mouse hover, keys, and pad) while preserving card flex layout and CSS transitions.
- **Per-character camera yaw & pitch (`PartyPickerStage.cs`)**: `CharacterPitchOffset` elevates the camera `+0.10` for FFX-2 Rikku (`x2_c026`/`x2_c202`) so her pose reads modest alongside her draped scarf chains. (Lane B426 replaced B382's `CharacterYawOffset("c001") = -8°` and `MaxInwardYawFor` foreshortening turns with uniform camera-facing yaw across all members and framing-based weapon fitting below.)
- **FFX-2 Yuna & Rikku FFX idles & weapons (`RetargetClipPose.cs`, `PartyPickerStage.cs`, `ReserveGearStage.cs`, `StateView3D.cs`)**: when FFX-2 replacements are active, both the party chooser / `MemberStrip` and battle swap-party reserve avatars retarget the FFX battle idles (`c002` `0x1047`, `c007` `0x1000`) onto the X-2 skeletons via `RetargetClipPose` and attach FFX weapons/armour via mapped sockets and joint-chain followers (`MatchFollowElements`/`PoseFollowJoints`). Live Settings toggles invalidate `PartyPickerView.RenderCore` via `ModelDetailSettings.Revision`.

## Party chooser native-resolution rendering & uniform camera-facing framing (lane B426)

- **Screen-pixel atlas sizing, single-cell MSAA canvas & 1:1 texel alignment (`PartyPickerStage.cs`, `PartyPickerView.cs`)**: `PartyPickerView` passes the largest drawn physical quad height (`modelHeight * CursorScale * scaledPixelsPerPoint`) to `PartyPickerStage.SetDesiredCellHeight`, and `PickerFraming.CellHeight` sizes atlas cells to meet or exceed it (removing the 520 px ceiling, bounded by `SystemInfo.maxTextureSize`). `_canvas` is a single-cell 4× MSAA linear HDR RT resolved cell-by-cell into an `R8G8B8A8_SRGB` atlas (cutting MSAA VRAM 8× and atlas bandwidth 2×), `PartyPickerStage.Uv` uses exact cell edges (no half-texel inset), and `PickerEnsembleLayer` snaps quads to physical pixels for 1:1 texel-to-pixel sharpness.
- **No foreshortening turns (`PartyPickerStage.cs`)**: `EnsureCellExtent` drops inward edge-foreshortening yaw turns so every member (including Tidus in first or last slot) stays within the shared camera-facing semicircle arc (`CharacterYawOffset` = `0°`), fitting protruding weapons by `PickerFraming.FitScreenScale` pull-back (feet anchored via `floorAnchor`) and `FitCellHorizontal` off-axis frustum shift.
- **Lineup height from measured gear (`PartyPickerView.cs`, `PartyPickerModel.cs`)**: a single-row lineup stands at its heroic height (78% of the cards area) unless a member's measured body+gear span (`PartyPickerStage.RawExtent`) would need more than `MaxLineupPullBack` (1.25×) pull-back at its slot; then the whole lineup shortens only to `PickerModelElement.GearFitModelHeight × 1.25`. No fixed card-aspect cap: a lineup without a long weapon at a screen edge is never shrunk. The fit is held at its lowest until the layout changes, so it cannot oscillate.

Checks: `PartyPickerTests` (`AtlasCellHeightMeetsOrExceedsDrawnSizeAt2394By1347`, `TidusYawIsWithinOtherMembersRangeInEverySlot`, `CellHeightScalesAcrossResolutionsAndRespectsMaxTextureSizeAndScreenScaleFitsWeapons`, `TidusLeftEdgeStaysOnPlinthAt16By9WithoutShiftingOntoWakka`, `HighlightedCardDrawsInFrontOfNeighboursForCursorAndHover`, `TidusFacesCameraMoreAndRikkuUsesModestCameraAngle`, `X2ModelsUseFfxBattleIdleAndKeepFfxWeaponsWhenRetargeted`), `ReserveIdleTests` (`RetargetClipPoseDrivesRenumberedSkeletonAndResolvesWeaponSockets`); live `--selftest-party-picker --picker-all-cards` and `--selftest-battle-ux=part2-swap`.
