# Backlog: owner requests not yet assigned to a lane

The lead keeps this list. Each entry gives the owner's request, its date, and where it goes. When a lane takes an
entry, move it into that lane's brief and delete it here.

## Battle UI

- **Commands the game has locked aren't greyed out** (owner, 2026-12-04, build 017: "some tutorial sequences lock
  what the player does, but the greyed-out status for menu stuff isn't applied, so you can't tell what you're meant
  to do"). `Runtime/UI/BattleMenuView.cs` builds its rows from `Menus.BattleIds` alone (the ids, `u16` each) and
  passes no enabled list to `Menu.Present`, so every row looks usable. Find where the game keeps each row's usable
  state: the battle command window's record, the per-command flags, the tutorial's lock, and what the game uses to
  draw a row grey. Add it to the snapshot (`Api/GameStateApi.g.cs`, native), then grey those rows as
  `BattleEndView` already does with its `_heldEnabled` list. Check the same in the field menus and the shops.
  Prove it in the battle tutorial at the start (Zanarkand, Sinspawn) and in Besaid's first battle.
- **Overdrive and Trigger commands have no sign** (owner, 2026-12-04: "overdrive isn't indicated as available when
  it is, and I assume trigger commands will similarly lack UI"). The snapshot has each member's `LimitCharge` and
  `LimitChargeMax` (shown only in the field menu's text), but the battle HUD shows no overdrive gauge and nothing
  marks it full. FFXU's battle menu shows the game's ids, so whether "Overdrive" (and the boss fights' Trigger
  commands) appear in the list at all, and how the game switches the menu to them, needs checking. Wanted:
  - an overdrive gauge per party member on the battle HUD that glows when full;
  - the Overdrive command visible and marked in the command list when ready, and reachable the way the game reaches
    it;
  - Trigger commands shown and marked when the game offers them.
  Read the game's battle menu code (ffx-rust `ffx-battle`, `ffx-pcui`) for how it draws these. Goes with the item
  above to one battle-UI lane.

## UI polish

- **The autosave indicator becomes a running chocobo** (owner, 2026-12-03, "eventually"). Replace the autosave
  notice and label with a small, cute, chibi-style chocobo running happily. It must be FFXU's own original art: an
  animated sprite sheet or a small stylised 3D model, made by us, with nothing from the game. It should be short
  and unobtrusive, and play while the save is written. Goes to a UI-polish lane after B7, B8 and B10, or to the
  remaster art pass.
- **The full import shows its files too** (B8 part 2's review, 2026-12-04). The welcome's "Preparing your game."
  screen, during the optional full import (`ffxu_setup_import_all`: hundreds of maps and characters over minutes),
  still shows only a progress bar. Have `ffx_import::setup::import_all` report each job's name into the classic
  library's recent-files ring, and show the same file list there as the loading screen does (no showcase model:
  nothing is loaded yet). About 1-2 h with the native change, tests and pictures. B8 part 3, after part 2 lands.
- **Log unsupported game-text pen arguments once each** (B13's review, 2026-12-04). `MessageView.Clean` drops
  `{07:xx}` codes it doesn't support without saying so. Log each unsupported argument once, as it already does for
  other unhandled codes. The reviewer left draft tests for this, plus a warm-capture allocation check for
  `message_text`, in `.scratch/followups/text-vars-pen-args-and-alloc-tests.patch` (not applied: the logging isn't
  written yet). Small; it goes to the next lane that touches `MessageView`.
- **One list of self-ending flags** (B6's review, 2026-12-04). The flags that make a run end itself are listed three
  times: `Boot.SelfEndingFlags`, `FpsHud.AutomationPrefixes` and `GameHost.IsToolRun`. Have `FpsHud` and `GameHost`
  call `Boot.IsSelfEnding`. Small; it goes to the next lane that touches `Boot` or `FpsHud`.

- **Opening quotes point the wrong way** (owner, 2026-12-04, Zanarkand, Auron's "We called it "Sin.""). Both
  double quotes come out as the closing curly quote (U+201D), so the opening one faces the wrong way. Find where
  the game's quote code becomes a character (the native message text or `MessageView`), then either open and
  close by context (after a space, a line start or an opening bracket: U+201C, otherwise U+201D; the same for
  single quotes) or draw a straight `"`. Add a test on that line. Small; it goes to the next lane that touches
  `MessageView` or `message_text`.

## World and movies

- **No sky in any Zanarkand room** (owner, 2026-12-04, build 010 on the bridge: "sky black, some bg buildings and
  water arches visible"; build 017, New Game: "no sky in Zanarkand", and asked which rooms, "all of them"). The
  owner's build-010 log shows `znkd13` and `znkd12` drawn as "2D layers only", then `znkd08`. The build-017 log
  shows the game loading `znkd10`'s `znkd10_sky.dds` and `znkd10_sky01.dds`, so the textures are read and the sky
  is lost in FFXU's drawing: a missing layer or mesh, or the draw order. Check every `znkd` room against the
  reference pictures and fix it in Classic and Remastered. Goes to the suborchestrator's queue (2026-12-04).
  - **Owner's hint:** it may be clipping. Sometimes a dark green colour shows where the sky should be, and stars do
    show in the flashback on the bridge with Bahamut's fayth after Sin attacks. So check first whether the sky
    mesh or dome lies beyond the camera's far plane, or is culled by its bounds, before looking for a missing
    layer. Compare the far-clip distance FFXU's camera uses in those rooms with the game's own.
- **The game's text entry draws nothing** (owner, 2026-12-04, build 017, New Game: naming Tidus is a black screen).
  FFXU spots the game's name entry (menu slot 0xe, `PauseView.NameEntryMask`) and sends keys to it as letters, but
  never draws it. The owner wants FFXU's own text box instead: a modal over the scene with the default name filled
  in ("Tidus"), the same for every naming moment (the aeons too). Find whether ffx-rust can set the name directly,
  or whether FFXU must type it into the game's screen. Goes to the suborchestrator's queue (2026-12-04).
- **Ctrl+Shift+Right skips a cutscene** (owner, 2026-12-04). A new FFXU shortcut beside Ctrl+Shift+Up/Down (the game
  speed chord, `GameInput.SpeedChord`). It skips a movie through `MovieView.Skip()`. In-engine scenes have no
  generic instant skip in the game (ff33's skip spec, `docs/research/ff33-knowledge-index.md`), so it fast-forwards
  them at the top speed until the scene gives control back or asks for a choice, and never skips a choice or a
  name entry. Goes to the suborchestrator's queue (2026-12-04).
- **Movies in a codec every player decodes** (owner, 2026-12-04: AV1 copies exist). ffx-wasm-lead's notes: their
  AV1 copies (x-alpha, 1280×720, 29.97 fps, picture only, made with `ffmpeg libsvtav1 -preset 6 -crf 30 -g 300`)
  have no sound; their online copy is encrypted packs only their runtime can read, so it's not usable here. The
  robust path is a first-run local transcode from the player's own movies (plain WebM under
  `FFX_Data/GameData/PS3Data/Video/`) into a codec Unity's VideoPlayer decodes everywhere (H.264 or VP9), keeping
  the sound, with progress shown in B8's first-run screen. Nothing is shipped; the cache lives in the player's
  data folder. Check first whether Unity's own VP8 path already shows every movie on Linux and Windows (the
  owner's "skipped" opening was the intro option, not a decode failure). Goes to B6's follow-up or B8 part 2.
- **Movies at the game's speed, with pitch-true sound** (owner, 2026-12-04: Yuna's movie after the cloister played
  at ×1, jumping half a second every half second, at game speed ×2). `MovieView` plays at ×1 and only seeks to
  follow. Brief: `briefs/B18-movie-speed.md` (high-quality time-stretch, no GPL/LGPL).
- **Room animations that never run, and candles that flicker at high fps** (owner, 2026-12-04: the cloister of
  trials' wall, `bsyt04`; room 146's candles, `bsyt03`). Both rooms are drawn from 2D layers only, and FFXU never
  plays a room's `textureAnimation.ags`. Brief: `briefs/B19-room-animations.md`.
- **Hair, tassels, sleeves and weapons at wrong angles; Valefor not shown** (owner, 2026-12-04, pictures kept in
  the main tree's `.scratch/owner-2026-12-04/9.png`, `10.png`). Brief: `briefs/B17-character-pose.md`.
- **Dragging the room map in a large room is close to its GPU budget** (B12's bench, 2026-12-04). In Besaid
  Village (79 parts, 53 blended layers) the room map costs 0.96 ms of GPU time while the room is redrawn every
  frame, against a 1 ms budget; a larger room may go over. The minimap there also costs 0.33 ms on the main
  thread against the 0.3 ms aimed for. Numbers and method: the Cost section of `Runtime/Map/README.md`. Find the
  heaviest rooms first (bench a few large ones), then cut the redraw's cost (draw at a lower resolution while
  dragging, or cull parts outside the view). Goes to the next map round.

## The game's memory

- **Carry the host heap fix** (the owner, 2026-12-04: "yes"). The game stops after about 19 room loads because
  ffx-host's heap only grows (`docs/upstream/ffx-host-resource-leak.md`). The patch there fixed it in a scratch
  build on x-alpha: the heap stayed at 118 MB over 35 loads, and every room loaded its characters, cloth and sound.
  FFXU now carries it:
  - `upstream/` stays read-only and untouched. The native build (`tools/native.sh`) builds against a patched copy
    of the pinned ffx-rust revision: a generated checkout under `.build/` with every patch in a carried list
    applied. The build fails loudly if a patch doesn't apply. Choose the mechanism that keeps one shared Cargo
    target for every lane, and check that ffx-rust's licence allows it.
  - Record which patches are carried and why, in `docs/upstream/README.md`.
  - Checks before landing: native tests, and the four-rooms-in-turn pose run (`--selftest-pose --pose-then=...`,
    `docs/dev-tools.md`) on x-left, passing 19 loads with no memory warning. Also the Besaid smoke, the reference
    sweep and the movie checks: the patch changes heap addresses and leaves old bytes in reused blocks (the
    write-up's "What the patch changes besides memory").
  - Goes to the suborchestrator's queue, high priority: it's the owner's crash.

## Saves

- **An empty save after a quit** (lead, 2026-12-04: the owner's Classic autosave was 0 bytes). The game truncates a
  save before writing it. Given to B14's follow-up round, before its new features (keep a last good copy, restore
  an empty slot, FFXU's own writes atomic, an upstream write-up).

## Assigned elsewhere (kept here until landed)

- **The opening Zanarkand movie's natural end** (N2's review, 2026-12-04): `OPL_us` (movie 88, event `znkd0801`)
  takes the same voice read as Luca's, so the N2 fix covers it, but no developer save reaches the prologue: save 22
  stands in. Check it on the first real run through the prologue (a New Game test, or a save made there).
- **The underwater battle overlay stutters at high fps** (owner, 2026-12-03): given to lane R1 (fx-remaster), as a
  cheap correct fix now. Recreating it waits for the underwater remaster.
- **Close the sweep to at least 100/110** (owner, 2026-12-03): lane B15 (classic-fidelity), 2026-12-04.

## Found while landing B7 (2026-12-04)

- **The UX self-check stops at the choice** (B7's review). `--selftest-ux` times out in phase 4 on map 46 (the
  game's choice, before any menu step) on ffxu-dev's own build 012 too, so it's older than B7. Phases 1-3 move the
  choice cursor with mouse and touch through `MessageView`'s choice rows; phase 4 waits for the touch pick to close
  the choice. Find which landed change broke it (the choice rows, the pointer path, or focus: the run had
  `focus False`), fix it, and keep the self-check in the landing checks. Next lane that touches `MessageView` or
  `UiSelfTest`, or a small fix lane.
- **A 3-4 ms spike on the first frame after the game parks** (B7's review, x-left GPU). In `StateView3D` and
  `Effects`, with or without the menu; it shows as a slow menu open. Goes to the world and effects owners (R1's
  follow-up, or a world-fixes lane). R3's traces (2026-12-04) put it in the late-update scripts phase of the open
  frame, about 4.0 ms of 7.5 ms, with rendering at about 1 ms, whatever the menu's background.

## Remaster look

- **Switch between the original and new graphics while playing** (owner, 2026-12-04: "some remakes have a toggle
  where you can switch between old and new graphics. That would be cool for us to do, too, and it would allow you
  to preserve a vanilla look for comparison to the baselines").
  - **One key, live, and in the menu.** It flips the whole picture between Classic and Remastered at once:
    materials, lighting, post, effect replacements (R1's footprints and pyreflies) and, later, upscaled textures.
    It's also a setting in B7's Graphics page. Design section 7 already plans F7, as in gd-ffx.
  - **No pause, hitch or reload on the switch.** Both paths stay resident, the game keeps running, and the frame
    after the press is already the other look. A short cross-fade is optional.
  - **Classic is a whole-game state, not a set of individual switches.** `--look=classic` and the in-game Classic
    both draw exactly what the sweep measures, so a player's Classic picture is the baseline picture. That needs
    one shared "Look" state that every remaster feature reads, replacing today's start-up-only `--look=classic`
    (`GameSettings.ForceClassic`). The sweep keeps forcing it and checking that it holds.
  - **A side-by-side or wipe view** (dev menu first) helps the comparison: split the screen at a draggable line.
  - **Done when:**
    - the switch is instant on the real GPU (no frame over 16 ms at the press);
    - a sweep save shot with the live toggle set to Classic matches one shot with `--look=classic` within the
      run's own noise.

  Goes to the Remastered-look lane (R2), or sooner as a small lane once R1 lands, since R1's footprints are the first
  remaster feature that needs it.
- **Upscaling and anti-aliasing that work** (from B7's review, 2026-12-04). B7 hid its Upscaling and
  Anti-aliasing rows because neither worked: StateView3D turns camera post-processing off, which URP's FXAA, SMAA,
  TAA, FSR and STP all need. Make them real in the Remastered look (R2), with proof that the Classic picture at
  scale 1.0 with AA off is unchanged (one sweep save under 0.5/255), then show the rows again.

- **Caustic glass: what R3 left** (R3 landed 2026-12-04 as ea06d35; `Runtime/Look/README.md`). The masked blur costs
  0.43 ms GPU per application on x-left against the brief's 0.35 ms goal. The brief's "blur over a captured still"
  variant under the glass was neither built nor measured (the camera keeps drawing behind the menu). Not run:
  Windows, and the Developer page with a real pad or mouse beyond the UX check. Next lane that touches the look.

- **KO'd fighters ragdoll** (owner, 2026-12-04: "when they're KO'd we should just let them ragdoll"). Drawing
  only: a KO'd party member falls as a physics body and stays down instead of getting up to run off for an aeon. An
  aeon's arrival and big hits push bodies, monsters and the aeon shove them, and on revive the body gets up where it
  lies and runs back to its spot before the game needs it. Remastered only, with a setting to turn it off; the game's
  outcomes and timing are unchanged. Brief: `briefs/R5-ragdolls.md`. Next lane when fewer than 8 agents are running,
  after battle-ui's slice 2 (it shares the target marker).

## Design

- **A full UI design pass** (owner, 2026-12-03): today's menus, subtitles, HUD and screens are functional first
  versions; "we'll definitely need to redo them at some point later". One visual language across the welcome,
  the Esc menu, the field menu, messages and subtitles, the battle UI, saves, the map and the overlays: type,
  colour, motion, sound and controller focus. Starts after the functional lanes (B7, B8, B10, B12, B13, B14) land,
  as its own lane with a written design and mock-ups for the owner first. Lane B11's safe area is its frame.
  - **Its look starts from the owner's boss and fiend bars** (owner, 2026-12-04: "maybe we could have an entire UI
    designed with this kind of aesthetic"). The ff33 mod's bars: a name between gold flourish lines, a segmented bar
    with phase ticks, the numbers below, per-boss themes and titles. Effects worth rebuilding with real shaders: the
    ember damage chip trailing the bar, the form-change transition and the crimson "final form" ride with its
    watermark, HP colour tiers (theme, orange under 50%, red-orange at 25%), the Overdrive full pulse and kill
    floats. References (ff33-chief, all original work, no game art): code in the ff33 repository under
    `mod/control/` (`HpBars*`, `HpHerald.Pure.cs`, `FiendBars*`, `McpOsd.HpBars.cs`, `McpOsd.FiendBars.cs`), the
    "Hpbars" section of its `docs/control/control-mod.md`, and the owner's galleries with their picks
    (`ff33/epic-bossbar/`, `multiboss/`, `bosshelpers/`, `bossodbar/`, `fiendbars/`, `killfloat/` on the served
    pages), including Yunalesca's three forms and the form transition clips. Port ideas and look, not ImGui code.
