# Developer tools

- **Sound in automated runs.** A headless run makes no sound unless asked: batch mode (`-batchmode`), the null graphics device (`-nographics`), or a self-test, benchmark or shot flag (`--selftest*`, `--bench`, `--shot`, `--ux-shots`, `--world-frame-times`) mutes it. `--audio` (or `--unmute`) turns sound on for such a run; `--mute` mutes any run, and also leaves the game's mix unplayed (the core's feeder follows the wall clock, which the sweep and bench rely on). Other muted runs still run the game's mix at the normal pace, and only the output is silent: Unity's listener volume is 0, and the game mix, sound replacements, a movie's soundtrack and the self-test tone are muted. Under xvfb without those flags a run counts as a normal one. The log's `FFXU audio: muted (headless)`, `muted (--mute)`, `on (--audio)` or `on (default)` line says which rule applied (`AudioPolicy`). Unity's own engine audio starts before this rule exists, so automated runs still go through `tools/headless-env.sh` (docs/building.md, "Every automated player run goes through `tools/headless-env.sh`").
- **-** toggles the compact FPS HUD (top left; 107×32 reference units) with two text tabs: **FPS** (frame rate and a 240-sample graph) and **TK/S** (game ticks a second at the current speed — 30 a second at 1× — with the same 0.5 s smoothing, red bars when ticks stall behind the expected rate). Clicking a tab switches to it; clicking the plot swaps the active tab between the rate and its time form (FPS ↔ MS, TK/S ↔ MS/TK; `144 FPS` becomes `6.9 MS`, `30 TK/S` becomes `33 MS/TK`). Both choices last the session. A click on the tabs or the plot never reaches the game or click-to-move, and nothing is pickable while the card is hidden. On by default in dev builds, off in release; `--fps`/`--no-fps` override it for one run, and F9 hides it. `--fps-card=[fps|ticks][,rate|time]` opens it on that tab and view (tab first), for screenshots that cannot click.
- **F9** toggles display frame timings: the last 240 samples, FPS, mean, p50, p99, and worst. The line chart has guides at 6.25 ms (160 fps) and 10 ms (100 fps). The chart clips at 16.7 ms; the numbers do not.
- **Shift+F9** (and `~` › **Frame telemetry**, lane B433, `Runtime/Debug/FrameTelemetry.cs`, `FrameTelemetryView.cs`) toggles the detailed **Frame telemetry** panel, keeping F9 untouched as a lightweight gap chart.
  - Shows a top verdict line (`game ticks/s … (expected 30 at ×1) · game-thread busy …% · missed deadlines …/s · display … fps · main work … ms`), a 600-frame stacked main-thread bar chart (`GameHost`, `World`, `Effects`, `Pose & Cloth`, `Cameras`, `UI`, `Mods`, `Render Record`, `Other`), a 30 Hz game-thread update lane (`updateFFX`, `game render`, `boundary/flip`, `sleep`; red when exceeding `33.3 ms / speed`), and per-part + per-mod Lua statistics (`last`, `mean`, `p95`, `p99`, `max`).
  - Native host-cost hooks (`native/ffx-unity-core/src/host_cost.rs`) are always chained at boot behind one relaxed atomic flag (`ffxu_telemetry_set_enabled`): off = zero recording and 0 B/frame; opening the panel enables the lock-free 512-row ring on demand with no `--host-cost` needed.
  - Hover or click any bar in either chart to freeze and inspect every part; `Shift+P` pause/resume, `Shift+1`/`2`/`3` window (`0.5s` / `2s` / `10s`), `Shift+E` export CSV (to `<data>/telemetry/`), `←`/`→` step frozen bars, `Shift+Tab` or pad `LB+RB` for keyboard/gamepad toolbar focus. Draggable by its title bar (position saved in `settings.json`), both Classic and Remastered looks, scaled by `DevPanelScale`.
  - `--telemetry` opens the panel at start-up; `--telemetry-csv=PATH` records the rings without opening the UI and writes the RFC-4180 CSV on exit. Bug reports (`Insert`) include a `## Game thread` summary block right after `## Frame times` (and `== GameThread ==` in `snapshot.txt`).
  - `--selftest-telemetry=x1|cost|shots [--telemetry-out=DIR] [--telemetry-seconds=S]` measures ×1 across Besaid field (save 7), Baaj (save 1), Kilika woods (save 15), Besaid battle (save 7, `3,0,0`), and Besaid arrival cutscene (save 6); measures panel closed vs open frame work (`cost`); or captures Remastered/Classic field and battle stills + CSV (`shots`).
- **FFXU's own keys** (lane B54, `Runtime/FfxuKeys.cs`) are one table, listed on Settings › Controls in the **FFXU** column beside the game's **Gameplay** column, and rebindable there (saved as `FfxuKeyBindings` in `settings.json`; each column has its own Reset to defaults). Rebindable: Quick save F6, Settings F10, Game speed `[` `]`, FPS display `-`, Room map M (pad R3), Sound replacements F8, Skip a movie End, and the camera keys: Camera lock Tab, Confirm/Cancel/Field menu E/Q/R (Third and First person), Walk / fly W/A/S/D (Third, First and Free), Free camera down/up Q/E, Free camera on / off F (lane B497; in a battle, with Settings › Game › Battle free camera on, the camera's controls) and Pause game P (Free only) (the keys named are the defaults). Fixed: Esc (the way back from every screen, this page included), `\` (the operations menu, kept from the game), the Ctrl+Shift chords (speed and the scene skip) and the developer keys F9, F12 and `~` (the debug launcher). The conflict rule spans both columns: a key FFXU keeps from the game can't be a game action's or one of the game's extras (F1-F4, F5, A, Q, Home, End), and the reverse; camera keys share game keys (only their modes read them) but not each other's within the same mode. A refused key names the action holding it, and the capture goes on until another key or Esc. A rebound action's new key is kept from the game and its old key reaches the game again. `--bind=id:Key[,id:Key]` rebinds for one run, never saved and not checked for conflicts (ids: `quick-save`, `settings`, `speed-down`, `speed-up`, `fps`, `room-map`, `sound-replacements`, `skip-movie`, `camera-lock`, `own-confirm`, `own-cancel`, `own-menu`, `move-forward`, `move-left`, `move-back`, `move-right`, `free-down`, `free-up`, `free-camera`, `pause-game`; keys are the Input System's names: `K`, `PageUp`, `Minus`).
  - `--selftest-controls --devsave=7 --assume-focus [--controls-shot=DIR] [--bind=fps:KEY]` opens Settings › Controls with F10 (a picture of the page with `--controls-shot`), asks the FPS display's row for C (refused, naming Gameplay: Confirm), binds K and checks it was saved; with `--bind=fps:KEY` it leaves the page and uses the run's key. Back in play, through a virtual keyboard, `-` must no longer toggle the FPS display and the new key must, twice. Each step fails after 5 s without progress.
- **Click to move** (lane B70, `Runtime/Field/ClickToMove/`): left click or single-finger short tap on the field floor casts a ray onto the open walk mesh, routes via A* + funnel, and feeds an analog left stick (`GameInput.SyntheticStick`, rotated by `GameInput.Turn` for Game, Third and First person). Holding left click drags/re-aims; hovering a talkable NPC, chest, save sphere or examine trigger (from read-only `ffxu_talk_targets`) outlines it and changes the cursor; clicking walks into talk range, faces it and confirms once, only if the game's own talk check would pick that worker from there (otherwise no Confirm: it would talk to whoever the game picks). Any key, stick, pad button, menu, loss of control, room change or ~1.1 s stall cancels the walk. Controlled by Settings › Controls › **Click to move** (default on; `--click-to-move=on|off`) and listed in the FFXU column as **Click to move / talk** (`Left click · Tap`, fixed). Free camera and mouse-locked Third/First person do not accept mouse clicks.
  - `--selftest-click-move --devsave=N --assume-focus [--click-move-dir=DIR] [--clip] [--click-move-cost=S]` tests floor click + arrival, obstacle detour, mid-walk key cancellation, click-to-talk on a talkable NPC/object, and Third/First person camera-mode steering & locked-cursor refusal, saving step pictures (and a 60 fps walk clip with `--clip`) under DIR and measuring idle + walking main-thread work minus waits. Review stages first: the hover cost (the pointer sweeping the screen: controller time, native talk queries, at most one per game update), no synthetic pad packet before the first click (so no device-arrival message for a player who never clicks), and floor clicks under the operations menu, the debug launcher, F12's panel, the game's field menu (no walk; the game's own menu still gets the press) and a focused text field (B74's hotkey gate). Stage targets keep their paths out of the room's water (the highest level surface drawn with the Classic water shader), since Tidus swimming hands control to the game. `--click-move-pad` adds a virtual pad in slot 0: the walk is merged into it and its stick cancels the walk. Each step fails after 5 s without progress.
- **Menu repeat speed** (lane B359, `Runtime/MenuRepeat.cs`, `native/ffx-unity-core/src/input_timing.rs`): one shared real-time hold-repeat profile across every FFXU menu and every native FFX repeat path, keeping B333's single-tap invariance across ×1–×16 while accelerating on long holds. Controlled by Settings › Controls › **Menu repeat speed** (`Normal` / `Fast` [default] / `Fastest`, button row, live-applied and persisted as `MenuRepeatSpeed`; `--menu-repeat=normal|fast|fastest` overrides for one run).
  - `--selftest-hold-repeat --devsave=82 --shop-warp=307 --shop-actor=8241 --shop-choice=1 --assume-focus [--hold-seconds=2.0] [--hold-repeat-clip=DIR] [--hold-repeat-clip-speed=4]` measures directional hold-repeat delay, steady rate, and rows moved at ×1 and ×4 across all 8 menu kinds (Shop buy list, Items, Abilities, Equipment, Sphere Grid list, Settings, Battle command/target lists, and Name entry grid), verifies single-tap invariance at ×8, and with `--selftest-hold-repeat=clip --hold-repeat-clip=DIR` records a 60 fps shop hold clip.
- **Shift+F12** toggles compact field/battle state. **F12** opens the developer panel (also from the debug launcher, `~`). It captures game input while open and provides actor and snapshot views, developer-save and battle requests, and native speed. Hold and Next lock or refresh the view only: they do not stop or single-step the native game. Both the developer panel (F12 / Shift+F12) and the F9 frame-time panel use `DevPanelScale` (`Runtime/Debug/DevPanelScale.cs`, lane B101): `ConstantPixelSize` at 1.0 up to 1080p height and `sqrt(height / 1080)` above 1080p (capped at 2.0; ~1.12 at 2580×1343, ~1.15 at 1440p, ~1.41 at 4K), kept inside the B11 safe area and multiplied by Settings › Developer › **Developer panel size** (75% / 100% / 125% / 150%, default 100%; `--dev-panel-scale=` for one run).
  - **Win this battle** (lane B92, gated class-wide by lane B310, dev builds only, `BuildFlavor.IsDev`): button on the F12 panel and CLI flag `--battle-win` (or `--battle-win=N` to win the first N active battles). Ends the active battle cleanly as a victory through the game's own end-of-battle path (`ffxu_request_battle_win` → `Native_7034_BtlSetEndForced(2)`, advancing battle status from 1 to 2 so the game runs its normal victory end: victory fanfare and poses, the results screen and the post-battle script, `MsAtelRequestSystemCheckExe` 0 — never by editing HP). Gated both in `FfxGame.RequestBattleWin()` (`FFXU_RELEASE` builds compile it out and return `false`) and in native `Game::request_battle_win` / `battle::win_battle` (fail-closed unless `ffxu_enable_dev_battle_win` is called right before `ffxu_start`; the start takes that permission, one-shot). A release player given `--battle-win` logs `ffx battle-win: refused: forced battle wins are for development builds only` and does nothing. No foe dies, so the results show no spoils: AP, gil and drops come from each foe's death (`MsGetItem` in `MsDamageCheckDeath`), and a boss's own on-death script steps don't run either. Refused outside an active battle; clicking the F12 button closes the panel on success and shows the refusal reason otherwise.
  - `--selftest-multipart` (lane B92): checks multi-part / spawning battles (e.g. `--loadpack=SAVE` on Sin's Fin with `--multipart-win-first` or `--battle-win=1` to advance into Sinspawn Echuilles, or `--devsave=N --battle=F,G,N` for Echuilles `9,1,0`, Sin's Fin `9,0,0`, Sinspawn Geneaux `11,0,0`, Tros `4,0,0`). Opens Attack › Target, checks that every foe the game lets you aim at is listed in the game's cursor order with name and letter, aims and confirms a hit on a listed minion/part, verifies every CTB row has a live 3D avatar, and saves screenshots (`--multipart-shots=DIR`). Fails after 5 s without progress. A scripted battle whose dialogue keeps the command menu closed (a tutorial, e.g. Garuda `8,0,4`) is skipped after 5 s: `ffx selftest multipart: SKIP (...)` names the battle and its open windows, the run exits 0, and nothing was checked (a release check that needs this run's PASS line still fails on it).
  - `--selftest-battle-info=not-target --devsave=N --battle=F,G,N [--battle-info-enable-encounters] [--not-target-expect]
    [--not-target-mines] [--not-target-trigger] [--battle-info-shots=DIR]` (lanes B292, B334): in that battle, at the
    command window, every non-combat-target monster (cursor flag 0, e.g. Cid, Fire Rifles; empty monster slots `0xffff`;
    or event objects with `STAT_EVENT_CHR` `+0xddd != 0`, e.g. Spectral Keeper's glyph circles `m146`, Crane `m133`,
    Gate Locks `m162`/`m171`) must be missing from `ffxu.state.battlers`, the `encounters` HP labels, `boss-bars` fiend
    plates and the enemy Overdrive gauges, and every living target must be listed. Checked three times, with pictures
    `not-target-remastered.png` and `not-target-classic.png`; `--not-target-expect` also fails when the battle had no
    hidden monster; `--not-target-mines` (Spectral Keeper `--battle=71,0,0`) passes party turns with Defend until a
    mined circle enters the CTB turn order, verifies it stays hidden from labels/plates/gauges, logs active effects, and
    captures `mines-remastered.png` and `mines-classic.png`; `--not-target-trigger` opens the active fighter's Left
    Trigger Command, verifies at least one `NotTarget` event prop appears in `TargetList.Build` (`MonsterTargets`), and
    confirms it (`Move`, `Use crane`, `Open lock`). Bevelle's Fire Rifles: `--battle=53,0,0`.
  - `--selftest-revive-targets` (B92 review, owner bug "Phoenix Down doesn't list the KO'd"): in a developer-save battle the party KO's its own members with Attack aimed at them until `--revive-ko=K` (default 2) are KO'd and one stands, then opens Item › `--revive-item=NAME` (default Phoenix Down) and passes when every KO'd member is a row and targetable, read once with the cursor where the game puts it (the first KO'd member) and again after the cursor is walked onto a living member (a revive item takes the living too). `--revive-fallback` builds the list as an older native library (no FXBV v5 target lists) would; pictures `LABEL-listed.png` / `LABEL-missing.png` in `--revive-shots=DIR` (`--revive-label=LABEL`). K KO'd need a party of K + 1: `--devsave=12 --battle=34,0,0 --party=01000405ff020306` (Tidus, Yuna, Lulu).
  - `--selftest-gil --devsave=109 --battle=34,0,0 --party=01000405ff020306 --assume-focus [--gil-shots=DIR] [--gil-no-bribe] [--gil-start=Stray|Keys|Mouse|Max]` (lane B374, `Runtime/SelfTests/GilSelfTest.cs`): the battle gil entry (Pay, Bribe). Tidus or Wakka tries Special › Bribe once: the panel's ▲ buttons set 100 gil and its Bribe button sends it (noted, not failed, when no one has Bribe). Yuna then summons Yojimbo, and his turns run in order: a stray Enter at 0 gil must be held back (the owner's bug: 0 dismissed him), Up + Enter pays 1 (keyboard), ▲ clicks and Pay pay a mid amount (mouse), Max and Pay pay the most. Each round passes only when the gil the game took equals the amount shown. Pictures `gil-NN-STEP.png` go to DIR. `--gil-start` begins at one round (a battle Yojimbo wins ends the run of rounds there; the next round reloads the developer save). The log line is `ffx selftest gil: PASS|FAIL`.
  - `--selftest-battle-ux=MODE` (lane B85, `Runtime/UI/Battle/BattleMenuUxSelfTest.cs`): automated checks for battle outlines, hover-only / click-to-aim / confirm-lock, Party swap button & reserve list, and the `‹ Back` tab (`--battle-ux-shots=DIR`, `--battle-ux-tag=TAG`, `--battle-ux-clip=DIR`, `--battle-ux-actors=...`, `--battle-ux-cost-seconds=S`). Modes: `outlines` / `before-69` / `before-52`, `part1-click`, `part1-sin-fin`, `part1-cost`, `part1-lock`, `part2-swap`, `part2-disabled`, `part3-back`. Each step fails after 8 s without progress. Lane B145: `part2-swap` also shoots each look twice (`part2-list-TAG-remastered`/`-b`, `-classic`/`-b`), fails unless every reserve member with an idle clip moved between the two, and fails if any reserve idle plays after the swap screen shuts; `--battle-ux-reserve-cost-seconds=S` instead measures the open swap screen with the idles playing and held (main-thread work, render, GPU: mean/p95/p99) and stops. Lane B284: that cost line also gives the reserve gear's own work (ms and bytes per frame); `--battle-ux-swap-reopen` makes `part2-swap` open the list again on a later turn and fail unless the member just swapped out is listed and every reserve portrait draws its worn gear (`part2-reopen-TAG-remastered`/`-classic`); it then wins the battle and fails unless every reserve gear piece was destroyed with it (review B284).
- **Hide the sky** (lane B88): F12's panel has a toggle, **Hide the sky**, and `--no-sky` starts a run with it on.
  The room's sky stops drawing and the camera clears to flat neutral grey (sRGB 64/64/64) instead of the look's
  background, so water and falls in front of the sky can be seen. It switches live, in the field and in battle, in both
  looks; it is off by default and not saved (as the FPS HUD). No key: no developer key is free. What counts as sky is
  read from the map, not room names (`Runtime/SkyToggle.cs`, `IsSky`): never water and never flat; the game's far
  background class (`m_DObjKind == 1`) when 30% of the room's width or wider (smaller kind-1 pieces are distant scenery,
  such as Zanarkand's city), or a UV-scrolled mesh centred on the room and 75% of its width or wider (cloud domes the
  game doesn't mark, such as Besaid's falls, `bsil05`). 2D painted rooms keep their paintings. The log names each
  room's sky (`ffx: sky: LEVEL: N sky mesh(es)`). `--selftest-sky --devsave=N [--sky-jump=MAP,ENTRANCE] [--sky-walk=MAP,...]
  [--battle=F,G,N] [--sky-shots=DIR] [--sky-tag=NAME]` takes a picture with the sky, switches it off live and takes
  one without (Besaid's falls: `--devsave=11 --sky-walk=20,21/22,22`, the room check's walker; the battle there: `--devsave=7 --battle=8,0,4`).
- **`\` opens the operations menu** in every build (single tap, lane B343), and pressing `\` again (or Esc, pad B, or a click on the X at its top right) closes it. Its rows: the camera mode and the third-person distance, the game speed, Pause and Step one update (the native frame-boundary seams), Save now and Load (the Esc menu's Saves page), and toggles for the FPS HUD and the compact state view. ↑↓ (or W/S, the d-pad) pick a row, ←→ (A/D) change it, Enter (Space, pad A) applies it. While it is open the game gets none of the player's keys, mouse or pad; it does not hold the game (its Pause row does). `\` (DIK 0x2b, unbound in the game's default key table) is a fixed FFXU key in `FfxuKeys`, kept from the game entirely and reserved so no Gameplay action binds to it. While another screen holds the input (name entry, the Esc menu, the save screens, the room map, F12's panel) a `\` is that screen's and the menu doesn't open (a `\` typed into a name still types). Save now and Load refuse while the menu's Pause or the free camera holds the game: both wait for a native frame boundary. A feature adds a row with one call, as for the Developer page: `OperationRows.Toggle("Section", "Name", get, set)` (also `Number`, `Choice`, `Button`, `Add`; `OperationRows.Say` puts a line under the rows). No map-jump row: room warping lives on the Room Graph (`~` › Room graph, dev builds only). The debug launcher (`~`, dev builds) opens it too.
- **`~` opens the debug launcher** (lane B44; dev builds only, as F12): a start menu of the debug features, at the lower left in the operations menu's style, a name and one line each: Developer panel (F12), Operations menu (`\`), Room map (M), FPS HUD (`-`), Frame times (F9) and the Test helper. ↑↓ (W/S, the d-pad) pick one, Enter (Space, pad A, a click) opens it; `~`, Esc, Backspace, pad B, the mouse's back button or the X at its top right close it. Choosing an entry closes the launcher and opens the feature on the next frame (the press that chose it never reaches it); a toggle (the FPS HUD, the frame times) flips in place and shows On/Off; an entry that can't open now (the room map outside the field) says why under the list. While it is open the game gets none of the player's keys, mouse or pad, and the keys still held when it closes stay away from the game until they are let go. It doesn't open over a screen that holds the input (name entry, the Esc menu, the save screens, the room map, F12's panel, the operations menu). `~` is the `` ` `` key, DIK 0x29: the game's default key table binds nothing to it, and it is a fixed row of `FfxuKeys` (greyed on Settings › Controls), kept from the game and reserved (no rebind of either column can take it). A feature adds its entry with one call, from where it is built: `LauncherEntries.Add("id", "Name", "One line.", open, canOpen)` (`canOpen` returns why not, or null), or `LauncherEntries.Toggle("id", "Name", "One line.", get, set)`.
- **The test helper** (lane B44; from the launcher): a window of test shortcuts, with tabs along the top (←→ or Tab change the tab, ↑↓ pick a row, Enter runs it; Esc, `~` or the X close it). A tab is added with one call: `TestHelperTabs.Add(new MyTab())` (a `TestHelperTab`: a title, its rows, a line of help). A row may start a job (`TestHelper.Run`, one at a time): while it runs the helper lets go of the input (the game and its views run as for the player), the window shows what it is doing, Escape stops it, and a step that doesn't complete in its time is a red line in the window and an error in the player log (`ffx test helper: ...`). A job also fails as soon as the game stops updating for 5 s, or a walk makes no progress for 5 s.
  - **Cloisters** (the first tab): the six Cloisters of Trials, each with its state in the game's save (the trial open, done or not yet open by the story value, as the native skip decides: open from the trial's `unsolved_from` up to its done value, so Macalania's solved pass on the way in to Seymour at 1530 is "not yet open" (lane B268); the Destruction Sphere by its Anima bit in `g_SaveData + 0xc5c`), and for the chosen one: **Warp to it**, **Warp + skip (no Destruction Sphere)**, **Warp + skip (with Destruction Sphere)** and **Keep this cloister**. The heading says how a warp would get there now.
  - **How a warp works.** First choice, a save pack: one given to the run (`--cloister-warp-pack=name:PATH[,name:PATH]`, read only) or one kept in FFXU's data folder (`debug/cloister-warps/<name>.pack`), loaded through the native save load (as the Saves page loads; the game takes it from free control in the field). It lands exactly where the pack was made, in a state the game itself saved. Otherwise the nearest developer save and a walk over the room's walk mesh (lane B38's routes and walker, confirming dialogs on the way): Kilika from save 18, Djose 46, Macalania 58, Bevelle 71, Zanarkand 98. On arrival the warp keeps a pack of the room, so the next warp there is a load. Besaid has no developer save on the way (saves 8 and 9 are at story 134 and 200; the cloister needs 154-163): stand in its first room once from your own save and choose Keep this cloister. Not the native map jump: `ffxu_request_map_jump` (used by the Room Graph) sets no story flag itself (only the target room's own event runs), so a cloister warp still uses a save pack or a walk to reach a state the game made itself. The kept packs are made by the player's own game in their data folder and are never shipped.
  - **The skips** are the cloister skip's own (`CloisterView.PickChoice`, the offer panel's choices 1 and 2), and the job checks the game after: the room left, the story at or past the trial's done value, the speed back at 1×, and the Anima bit set with the sphere (no other bit changed) or the bits unchanged without it. A trial already done in the save, or "with sphere" where the panel greys it, fails at once with the reason.
  - `--selftest-debug-launcher --devsave=7 --language=en --assume-focus [--launcher-cloisters=besaid,macalania] [--cloister-warp-pack=besaid:PATH] [--launcher-shots=DIR]` presses `~` on a virtual keyboard (the launcher must open and hold the input, list its six entries, close on a second `~` and give the input back, and open again on a third), chooses Test helper, shows the Cloisters tab, and runs Warp + skip (with Destruction Sphere, or no Destruction Sphere when suffixed with `:no-sphere`, e.g. `kilika:no-sphere`) for each cloister listed, checking the bits as above (the next warp starts from wherever the game then stands: Besaid's skip ends in the Valefor scene and movie). Pictures with `--launcher-shots`: `launcher.png`, `helper-cloisters.png`, `after-<name>.png`. Each step fails after 5 s without progress; the run after `--selftest-timeout` (420 s). Besaid needs a pack (`--cloister-warp-pack`, a copy in the run's own folder, used through that run's data folder and deleted after); without one its warp must refuse at once with a red line, and the check expects that.
  - `--selftest-cloister=prize|skip|manual|none|probe|reach` (`Runtime/UI/Cloister/CloisterSelfTest.cs`, dev builds only): runs a cloister skip choice after optional `--cloister-walk=MAP[,...]`, verifying story (`--cloister-expect-story=N`, `--cloister-max-story=N`), destination room (`--cloister-expect-room=N`), Anima bits, restored speed, and optionally waiting up to S seconds for a post-skip battle to start (`--cloister-expect-battle=S`, capturing `battle.png` alongside `panel.png`/`end.png` under `--cloister-shots=DIR`). For Zanarkand (`--devsave=98 --cloister-walk=320`), the skip stops at `dome0200` (room `317`, story `2775`) so Spectral Keeper still plays. `--cloister-expect-room`, `--cloister-max-story` and `--cloister-expect-battle` take a whole number of at least 1; any other value fails the run at once (never "no check"). Each cloister has its own developer save. Bevelle's skip needs save 71: `--devsave=71 --selftest-cloister=skip --cloister-walk=306 --cloister-expect-room=226` (room `306->226`, no battle). Save 98 is Zanarkand's. `--cloister-menu-confirm` (with `--cloister-linger`) logs the game's open menu slots (`linger: game menu slots 0x0->0x20000`) and presses Confirm about once a second while a menu slot or the Sphere Grid is open during the linger, which is what a player does at the battle results. The scene after Spectral Keeper fades to black and opens the battle results (menu `0x40010100`, slot `0x11`) for the player to confirm, so a linger after `--battle-win` without the flag ends at story 2780; with it the run logs `room 320->318 story 2780->2785`.
  - `--selftest-cloister-manual [--devsave=7 | --loadpack=PATH] [--cloister-site=kilika|macalania|djose] --language=en --assume-focus --mute` (lane B139): with `--devsave=7`, opens the Besaid Beach save sphere's ordinary choice window, navigates rows with arrow keys, cancels via keyboard, clicks the window and presses `LeftArrow`, then verifies zero hidden focusable UI Toolkit controls, no stale text focus, `Esc` (PC menu open/close), `M` (room map open/close), and pad `Start` (pause/unpause). It then warps to the cloister (default `kilika`, or starts directly there with `--loadpack`), chooses "Play it myself" at the cloister offer via arrow keys + `Enter`, interacts with a cloister sphere/pedestal choice window via arrow keys + `Enter`, presses `LeftArrow`, and verifies `Esc`, `M`, pad `Start`, zero hidden focusable controls, zero stale text focus, and zero Unity `"Layout update is struggling"` warnings. Fails after 5 s without game updates; the whole run gets 300 s (`--selftest-timeout=S`), and each line carries `[t=...s]` since start-up. Dev builds only.
  - **How each skip works**: [cloisters/](cloisters/README.md) — per cloister: script entries, save writes, checks.
  - `--selftest-cloister=skip --devsave=71 --cloister-walk=306 --cloister-expect-room=226 --cloister-unfocused` (lane B332) drops the window's focus when the skip starts and keeps it unfocused until it ends: the skip must run to the end with the host's auto-input held and its Confirm taps going (the PASS line says how long it ran unfocused and how many taps it sent), and the hold must be gone after it. `--cloister-plant-hold` refuses the hold, as before the lane, so the check must fail. Any `--selftest-cloister` mode takes both flags.
  - `--selftest-sphere-grid=autofill --devsave=109 --assume-focus --sphere-shots=DIR` previews and runs
    Auto-fill for the joined character with most S.Lv (or `--grid-chr=N`). Checks activations, S.Lv, every sphere
    count and the landing against the preview. In the grid, click a node and choose Auto-fill or press G when
    unbound. Confirm to start; Pause/Resume, Cancel or Esc during playback. Auto-fill skips missing activators
    and only spends keys when a level has enough for all its locks and opening the lock adds gains.
  - `--selftest-sphere-grid=upgrade --devsave=N --grid-unfocused` (lane B332) does the same for the Sphere Grid's live Move & Sweep: the window loses the focus one tick after the sweep starts, before its first tap is sent and must stay unfocused to its end (the log says how long it ran and how many frames), with the host's auto-input held throughout and let go after; the sweep's own checks (nodes activated, locks unchanged) still apply. `--grid-plant-hold` refuses the hold, so the check must fail.
  - `--selftest-sphere-grid=upgrade --devsave=N --grid-long [--grid-hitch=MS:EVERY] --assume-focus` (lane B417): `--grid-long` runs the live Move & Sweep to the affordable target with the longest walk instead of a short one, so many cursor steps are exercised; `--grid-hitch=MS:EVERY` holds the main thread MS ms every EVERYth Unity frame while the sweep runs (every frame when EVERY is 1 or left out), as on a loaded machine at ×3: a frame of 67 ms or more keeps a tapped direction key down for 6 game updates, and the game's own repeat moves the cursor a second time. The log has every cursor step (`ffx sphere grid: step ...`) and how the goal ended (`ffx sphere grid: goal ended ...`); the sweep must finish in Browse with one confirm per stop whatever the load. A step logged `via #N (planned for a repeated key)` was planned two nodes long, because the game had just repeated a key; a step that lands off the route also says where two nodes on would have landed (`two nodes on would be #N`). When the repeated keys do not bring the cursor to the node (at x3 with an 80 ms hitch the game moves it two and three nodes, to nodes the board does not predict, and it can go back and forth between two nodes) the sweep stops in Browse with one notice that says the game repeats every cursor key, and never reopens the confirm card. The `upgrade sweep finished` line's `ran=`, `frames=` and `worstFrameMs=` say the load the sweep ran under, `confirmCards=N/M` counts the game's confirm-move cards against the sweep's move ops and `strayCards=K` those on a node no move goes to (any stray card fails the check; each card is logged with its node). The mid-sweep still `04-sweep-running.png` is taken while the game is on a cursor walk; when it never is, it is named for the screen it shows (`04-sweep-<screen>.png`), so the game's own yes/no card for a move's target is never titled a running sweep.
  - `--selftest-sphere-grid=labels --devsave=N --assume-focus --sphere-shots=DIR` (lane B348): opens the Sphere Grid from the field menu, navigates to a multi-unlocked node if needed, verifies no passive floating box appears without pointer hover while explicit pointer hover still displays the tooltip, and captures Remastered and Classic pictures (`01-footer-nofloat-remastered.png`, `02-hover-unlocked-remastered.png`, `03-footer-nofloat-classic.png`, `04-hover-unlocked-classic.png`).
  - `--selftest-sphere-grid=stock --devsave=N --assume-focus --sphere-shots=DIR` (lane B358): opens the Sphere Grid from the field menu, logs every held sphere from `item.bin`/`sphere.bin` and every extra stock chip in the top bar, captures Remastered, hover-tooltip, Use Sphere panel, and Classic pictures (`01-stock-remastered.png` .. `04-stock-classic.png`), uses a held sphere live, verifies its count drops, and captures `05-stock-after-use.png`.
  - `--selftest-sphere-grid=mouse --devsave=N --assume-focus --sphere-shots=DIR` (lane B388): opens the Sphere Grid from the field menu, exercises Lock Activate (and unlocks a lock live when a Key Sphere is held), verifies the collapsed-by-default empty-node fill section (expanding and placing a fill sphere live), opens the Command menu via the mouse-only `Command` button, steps the `Use` list by one row via the mouse wheel, previews a long grouped sweep with short spheres highlighted in red and toggles "Stop before a skipped node (missing sphere)" (on by default since lane B398), capturing Remastered and Classic pictures (`01-lock-activate-*.png` .. `10-long-sweep-halted-remastered.png`).
  - `--selftest-sphere-grid=stats --devsave=N --assume-focus --sphere-shots=DIR [--mods]` (lane B515): opens the Sphere Grid, checks the statistics panel (T key or the Stats toolbar button; collapsed by default, remembered in user settings) agrees with `SphereGridStats.Compute` for the current character, taps the real T to close and open the panel while the title names it (lane B569: with `--mods` Smarter Autobattle is on and T is still the grid's; the title, the button and Auto-fill name a key only while it is the grid's, and while somebody else holds T in the saved settings the tap leaves the panel alone. `--bind=` does not reach that rule: it changes where an action listens in this run only, so with `--bind=free-camera:T` the grid and the free camera both read T and the round fails), expands every per-amount type, switches character and re-checks, and captures Remastered and Classic pictures (`01-stats-collapsed-remastered.png`, `02-stats-allexpanded-remastered.png`, `03-stats-allexpanded-classic.png`, `04-stats-allexpanded-switched.png`).
  - `FFXU_CURSOR_SOUND_TRACE=all` (lane B476 review): in any live run, names every sound effect the game starts
    while a quiet window is open (the cursor SE is dropped, every other passes). The gil and sphere grid self-tests
    print the cursor sound hook's counters per walk (`cursor sounds played P, dropped D, quiet windows A`) and on
    their PASS line: one walk of the player's sounds once.
- **Room graph and room warp** (lanes B64/B66/B72/B137; `~` › **Room graph**, dev builds only, `Runtime/Debug/RoomGraph/README.md`): full-screen 3D (default) and 2D graph of Spira's field rooms linked by script exits, usable with mouse, keyboard, or gamepad. The 3D view draws stylized Spira plateaus on a dedicated layer (layer 29) and URP Base camera (`depth = 50`, zero work when closed or in 2D) while the game keeps running underneath; **Tab**, pad **LB** (`L1`), or the top-bar button switches between 3D and 2D while keeping the shared selection and open details card. Opening the graph selects the current room (gold beacon + hover card); arrows/WASD/D-pad/left stick pick the nearest room within ±45° in screen space across regions while following near the edge, mouse left/middle-drag pans on the ground plane and right-drag / `Q`/`E` / right stick orbit in 3D with map-viewer "grab the world" directions (in 2D left/middle-drag or right stick pans), wheel (toward pointer), triggers or PageUp/PageDown (numpad `+`/`-`) smoothly zoom across **Spira** → **Region** → **Room** levels (`-` stays the FPS display's key), `F`/pad West fits all of Spira, `C`/pad RB centres on the current room (R3 stays the room map's), and `/` or pad North focuses search. Each exit's Atel `story_progress` condition (`ffx_import::exits::exit_conditions`) is evaluated against the live save into **Open**, **Locked** (crimson), or **Unknown** (never guessed), alongside live save visit/airship flags (`ffxu_room_graph_save_state`) and native warp refusals (`ffxu_map_jump_refused_rooms`). Enter/Space/pad South (or a click) pins the details card with a **Warp here** button (plus an entrance picker only when script exits know more than one entrance for that room; otherwise entrance 0) and a notice that the room's own event runs as if you walked in and can change story progress (the only undo is a save from before the warp, since the game rewrites its autosave on arrival). Pressing **Warp here** closes the graph, releases input at once, queues `ffxu_request_map_jump` (`AtelSetEventJump2` on the game thread at the frame boundary), and tracks arrival (room change within 10 s and leader control regained, or a red banner if stalled for 5 s).
  - `--selftest-room-graph --devsave=7 --assume-focus [--room-graph-shots=DIR] [--graph-keys|--graph-pad|--room-graph-cost]` checks the 3D default view, Spira/Region/Room zoom levels, Tab 3D↔2D switch, cache, and pictures (default), keyboard-only 3D navigation (`--graph-keys`), virtual gamepad 3D navigation (`--graph-pad`), or 1080p frame-work profiling (`--room-graph-cost`).
  - `--selftest-room-warp --devsave=7 --assume-focus [--room-warp-shots=DIR] [--warp-keys|--warp-pad]` opens the Room Graph on Besaid beach, checks that refused room 3 fails both pre-check and `RequestMapJump` with its native reason, warps to Besaid village (`bsvr00`, map 17) and then to Luca Square (`luca01`, map 104; override with `--room-warp-second=MAP`), verifying arrival, picture capture, and leader movement control after each warp. `--warp-keys` runs a keyboard-only warp (`/` search → `↓` walk matches → `Enter` jump → `Enter` warp); `--warp-pad` runs a virtual gamepad warp (pad North search + East cancel, D-pad + South walk along card exits to map 17, South warp, arrival with leader control). `--room-warp-list=M1,M2,...` runs a matrix sweep of each listed map id from the chosen `--devsave=N` (reloading the save before each jump) and logs arrival, control, and any anomalies.
- **When the game stops** (lane B220; every build): when the native game thread ends on its own (a crash, an unported
  address, a failed check), a full-screen page says **The game stopped** and the reason, with **Load a save**,
  **Return to title**, **Copy report** and **Quit**: keyboard, mouse and pad, both looks. The two recovery choices
  start the player again, since the core runs once per process. **Return to title** relaunches with `--skip-opening`,
  **Load a save** with `--loadpack=<file>` and `--loadpack-book=classic|anywhere`; both keep the run's persistent
  flags (`--look=`, `--language=`, `--data-dir=`, ...) and the game folder, drop the one-shot flags (`--devsave`,
  `--loadpack`, `--stop-game-at`, warps, shots, self-tests) and start with the environment the player was started
  with, not the one its flags changed since. The new player starts before the old one exits; when it cannot start,
  the page says why. In the Editor the page refuses: stop Play Mode and restart the Editor. While stopped, every way
  to save answers `Saving is unavailable: the game stopped.`; Esc, F10 and Insert still open their screens.
  `Runtime/UI/GameStoppedView.cs`, `docs/upstream/ffx-prender-scene-thunks.md`.
  - `--stop-game-at=SECONDS` stops the game thread on purpose SECONDS after boot, to see the page.
  - `--selftest-game-stop --stop-game-at=4 --devsave=7 --assume-focus` (dev builds) walks the page: the reason line,
    the save and warp refusals, both looks, Esc twice, F10 open and close, Load a save and Back, the arguments and
    environment of both relaunches (its `relaunch environment:` line: `FFXU_STOP_GAME_AT` is set in this process and
    absent from the relaunch), Insert.
    Add `--stop-sizes=WxH,...` (and `--stop-ui-scales=1,1.5`, `--stop-shots-dir=DIR`) to show a long made-up caller
    chain at each size, scale and look, save `stop-WxH-uiS-LOOK.png` and check the layout (lane B266): headline at most
    two lines, report box at least 40 px tall and scrolling, buttons and key hints inside the panel with no overlap.
    The headline is short (`GameStoppedRules.ShortReason`: no caller chain, at most 80 characters); the full chain is
    in the report box and in Copy report. Below 600 px of layer height the four buttons sit in a 2×2 grid.
  - `--selftest-farplane --loadpack=PATH --assume-focus` (dev builds) proves the Farplane entrance on a save that
    stands before it: holds Up, lets the entrance scene play to control on map 257, walks South out. It fails when
    the game stops on the way. `PATH` is a save given to the run; none is shipped.
- **Enemies & Formations editor** (lane B134; `~` › **Enemies editor**, dev builds only, `Runtime/Debug/EnemyEditor/README.md`): full-screen editor over `ffx-monster`, `ffx-kernel`, and `ffx-battle` with a turning 3D monster model preview (`EnemyModelPreview`), original values shown beside edited values, per-field / per-monster / whole-mod revert, battle-field/group/formation editing, and a **Fight it** button (`RequestBattle`). Saves exclusively into `<data>/mods/ffxu-editor/files/...` (creating `mod.toml` on first save), never the game folder. Monster files (`mNNN.bin`) and formation files apply immediately on the next battle via the live overlay hook; boot-read files (`btl.bin`, kernel `monster1`–`3` text) take effect on next start.
  - `--selftest-file-mod-hp --devsave=7 --battle=3,0,0 [--expect-enemy-hp=N] [--mods --mods-dir=PATH | --no-mods]` proves boot-time file mods replace monster files when mods are on and leave them untouched when mods are off or in automated runs.
  - `--selftest-enemy-editor --devsave=7 --assume-focus --mute [--enemy-editor-shots=DIR]` opens `Enemies editor` via `~`, captures list/record/3D-preview/formations/edited screenshots, saves an HP edit, fights battle `8,0,0` (Besaid Beach, devsave 7's current map) via **Fight it** and verifies live HP changed, wins the battle, deletes the mod via **Revert Whole Mod**, fights again and verifies original HP restored.
  - `--selftest-model-closeups --closeup-models=m016,c008 [--closeup-shots=DIR] [--closeup-size=N] --devsave=7` (lane
    B174) draws each `chr/` model through the enemy editor's preview at four turns and writes `DIR/NAME.png` under the
    data folder: top row every material at Cull Back (FFXU before B174), bottom row as built (the game's own cull).
    The log names how many materials each model draws from both sides.
- **Kernel tables and Text** (lane B138; `~` › **Kernel tables** and **Text**, dev builds only): two more windows on
  the Enemies editor's base (`Runtime/Debug/Editors/GameEditorWindow.cs`: built at the first open, nothing per frame
  while closed, Esc or `~` closes) and its backend (one JSON call, `ffxu_editor_call`, `native/ffx-unity-core/src/
  {kernel_editor,text_editor,editor_mod}.rs`). Both save only into `<data>/mods/ffxu-editor/files/...`.
  - **Kernel tables**: every table of `ffx_kernel`'s schema, grouped as ffx-studio groups them; a filter over tables,
    a search over rows (id, name, any text of the record), an Edited toggle; each field with its meaning, references
    shown by name (an item, a command, a status), the archive's value beside an edited one, Save / Revert record /
    Revert table, and unknown bytes behind a toggle. The game reads every kernel table once at start
    (`MsBattleInit`), so the window says each edit applies after a restart.
  - **Text**: every message table of the player's language (scene and battle messages, `menumain`, the macro
    dictionary, the kernel's `*_txt` tables), with a search over all of them, the other languages beside each line,
    and control codes as tags (`{01}`, `{c:41}`, `{raw:ff}`) that save back byte-exact (a table that wouldn't is
    read-only). Scene and battle lines apply the next time that scene or battle loads; menu, macro and kernel text
    after a restart.
  - `--selftest-kernel-text-editor=edit --devsave=7 --language=en --assume-focus [--mods-dir=DIR] [--kte-shots=DIR]
    [--kte-power=N]` measures the frame's work with the windows closed, opens each from `~` cold and warm (main-thread
    ms logged), saves the Potion's power (default 10) and Keepa's Besaid Beach lines with a marker, reloads the save
    and checks Keepa's message shows the marker. `=revert` reverts the whole mod from the Text window and checks
    Keepa's line and the Potion are the archive's again. Both, and `--selftest-enemy-editor`, refuse a mods folder that
    holds an `ffxu-editor` no check made. `=heal` beside `--selftest-battle-ui --battle=8,0,0
    --language=en --battle-ui-walk --battle-ui-item --mods --mods-dir=DIR --kte-expect-heal=N` logs the battle's heal numbers and
    checks one reads N (kernel edits need that second start; the item step runs only after the walk, and
    `--battle-ui-stop-after-item` would quit before the number shows).
- **Camera modes** (the operations menu's first row; kept for the session only, so a launch starts in Game):
  - **Game**: the game's camera, as always.
  - **Free**: the game is held at its frame boundary and gets no input; WASD move, Q/E go down/up, the mouse looks, the wheel narrows or widens the field of view (20° to 100°, eased; lane B41; also the menu's "Free camera field of view" row; entering Free starts from the game's), Shift is ×4; on a pad the left stick moves, the right stick looks, the triggers go down/up and L3 is fast. Leaving Free lets the game go on from the update it was held at, with its own camera.
    - **F and P** (lane B497): F (Settings › Controls › "Free camera on / off") asks for Free, or from Free for the mode asked before it (Game, Third or First), through the same `CameraModes.Ask` as the menu's Mode row (the same line is said). Not while another screen holds the keys (the Esc menu, name entry, the room map, the operations menu) or a text field has the focus. P ("Pause game (free camera)", counted only while Free is drawn, in the field or a battle) lets the held game run on with the camera still free and the player's input still kept from it (`GameInput.HoldAll`), and holds it again. In the field F (or the menu) turning Free on pauses the game, the same as P (owner, 2026-12-17); in a battle F leaves it running. Leaving Free lets go of Free's own pause only: if P let the game run on, F off leaves it running. While it is held a toast stays under the F7 look toast, top centre: "[P] Game paused: P lets it run on", the key drawn as a key cap as bound now (`FreeCamToast`, allocation-free).
    - **In a battle** (lanes B497/B528): with Settings › Game › "Battle camera controls" on (whose bar is the way back; there is no separate setting any more: lane B528 dropped B497's "Battle free camera", whose old field in a saved settings file is simply unread). `--battle-free-camera=on|off` still forces it for a run. F gives the battle's camera to the player, drawn as Free from the battle camera's pose: the mouse looks, WASD/QE/Shift move it, and those keys, the mouse and the pad stay from the battle and its menus (`GameInput.HoldAll`, the cursor locked, no body picking) while the battle runs on (F does not pause it; P pauses and resumes it as in the field). A toast says "[F] Battle free camera controls on: F to turn off". F again gives the menus back with the camera left where it is; the bar's indicator says "Camera · free", and a pick, Auto or the step key goes back to the battle's cameras. The battle's results, a game over or leaving the battle drops it. The effects follow it as they do Free's (the cull bypass and the drawn camera's matrix), and the KO framing leaves it alone. With the option off F does nothing in a battle, and a battle reads nothing more than before.
  - **Third person**: behind and above the party leader, 5.3 leader heights at 1× (lane B41: a third of the distance before; the leader's height now counts only the elements its skin follows, so 9.6 old heights are about 16 new ones), following with smoothing. The distance runs 0.45× to 10×: the wheel (×0.88 / ×1.14 a notch) and the menu's "Third-person distance" row (steps of 2^(1/5), about 15%, meeting 1×, 2×, 4× and 8×). The mouse or the right stick orbits. The boom keeps clear of the floor below it (the walk mesh), and "Boom stops at the floor's edge" stops it at the walkable floor's edge too.
    - **Scenery in the way** (menu row; lanes B41, B104, B115): **See through** (the default) leaves the boom whole and fades what stands between the camera and the leader: a screen-door fade in the room and character shaders (`Runtime/Shaders/SeeThrough.hlsl`, called from `ClassicSurface.hlsl`'s fragment and `FloraMossSurface.hlsl`'s depth pass). Pixels nearer the camera than the leader's chest (less a 0.45-leader-height margin so the leader stays whole) inside a soft-edged, pixel-round on-screen circle centred on the leader's chest (height-normalized basis `right/tanY`, `up/tanY`, round in pixels at every aspect ratio, sized in leader heights at the leader's depth and clamped on screen) are dropped in a 4×4 ordered pattern, keeping a quarter of what is in the way. Upward-facing ground near or below the leader's feet (oriented toward the camera, up-facing ramp 0.45..0.65, height ceiling 0.15 leader heights above the feet with a 0.25-height blend band) stays whole so the floor never dithers away while walls, trunks, pillars, roofs and overhangs fade. The **See-through size** row under it (`--see-through-size=small|normal|large`, mapping B104's "Half the view" to Normal) sets the circle's world diameter and upper screen-area clamp: **Small** (4 leader heights, max 6% of the view), **Normal** (6 leader heights, max 11%, default) or **Large** (9 leader heights, max 20% = B104's Small), with a lower radius floor of 8% of the shorter viewport edge so a wall right in front of the leader still fades at max zoom. The passes stay opaque, so nothing sorts differently and depth is still written. Rooms and water fade, in both looks (they share the Classic shaders); characters, NPCs and their cloth never do (the leader, the party and the people in front stay whole). It is set per camera as it renders (`SeeThroughFade`): only the world camera in Third person; Game mode, the room map, portraits and reflections see radius 0. **Pull the camera in** is the old way: the drawn room's own triangles stand as mesh colliders on layer 30 (baked off the main thread once a room, colliding with nothing else, removed when the mode ends), a sphere cast from the leader stops the boom at them, and it is let out again over about a third of a second.
  - **First person**: at the leader's eyes (the highest bone their drawn skin follows; the snapshot also sends elements no skin uses, which stood about a foot above Tidus's head), the leader's model and what they hold hidden; the mouse or right stick looks. Standing, the leader turns to face where the view looks (lane B39; Settings › Controls › "First person turns the leader", on by default; `--first-person-turn=on|off` for a run). FFXU asks for the view's heading each frame (`ffxu_set_player_heading`, `native/include/ffx_unity_heading.h`). At the frame boundary the native core writes it as the player's direction (`+0x168`, what `Ch_SetDir` sets). It writes only while the player has the control (the script context's control bit, as the snapshot's `PlayerControl`, and no battle), stands (speed 0) and has no stick or d-pad level up and no fixed direction. The game then turns the facing to it at its own standing rate (`Ch_MoveMotion`). Walking, the game's own steering sets the direction from the turned input, so he faces the walk: forward is the view, and a strafe faces the strafe until he stops. A suspended First person (a menu, a message, a scene, a battle) and every other mode ask nothing, so he keeps his heading. Entering First person starts the view where he faces.
  - In Third and First person the player walks as usual: the game steers by its own camera, so the arrows, the d-pad and the left stick are turned into the game camera's frame before the game reads them (`GameInput.Turn`). The stick turns exactly; the arrows and d-pad go to the nearest of the eight directions the game reads (within 22.5°).
  - The game's camera wins in battles, scenes without the player's control, movies, menus, rooms drawn in 2D and room changes: Third and First person show the game's camera there ("game camera: battle" in the row) and come back half a second after the game hands the control back. The mouse is locked while a mode other than Game looks with it.
  - **Keys in Third and First person** (lane B41): E presses the game's confirm, Q cancel and R triangle (the field menu): the actions C, X and V send, whatever key the player bound to them. WASD walks. Tab toggles the **camera lock**: off (the default), a talk or cutscene gives way to the game's camera as above, and the cursor is freed while a choice window or the cloister skip's offer is up, so a choice is clicked without pressing anything; on, Third and First stay through talks and cutscenes (only a battle, a movie, a menu, a 2D room, a room change or no leader still give way: what can't be drawn from the player's camera), and the cursor stays locked (E and Q answer). A line low on the screen says which, and the menu's "Camera lock (Tab)" row shows and sets it. The game's default key table (`ffxKeyBinding`, `FFX.exe` 0x00c8a538) binds nothing to Tab, E or R; Q is its PC button 39 (bit 0x10000000, with A, Home and End the PC extras), which Third and First take over as they take A for walking. In Game and Free these keys are as before.
  - **What the own cameras show** (lane B35): the game hides characters for its own camera (`Ch_CullByDistance` sets hide bits 0x08, outside its view, and 0x20, beyond the character's clip distance `+0x174`, only when nothing else hides them). In Free, Third and First person a character hidden only that way is drawn (`GameStateView.CulledByGameCamera`); every other reason the game has still holds (the script's hide byte, `flags2` 0x20, alpha, a parked matrix, magic 0x13c/0x280/0x245/0xa8 and character 0x5075), and Unity's frustum culling decides the view. Distance: everything the game keeps loaded is drawn; the game's clip distance is not applied from our camera. Scene meshes need nothing: their `drawn` (the draw link) is set by the group mask, `setMeshVisible` and the 2D layers, never by the camera, whose frustum test runs later in the renderer. With the game's camera nothing changes. `--game-camera-cull` keeps the old rule in every mode. `--selftest-camera-cull --devsave=8 --assume-focus [--cull-clip=DIR] [--cull-cost=S]` (Besaid village) turns Third person to the side where most game-culled characters are in view and takes pictures with the old rule and the new at the same update (they must differ by at least 200 pixels), then in Free (turned to its best view the same way), and keeps every frame of a walk with the view turned; it also checks, every frame of the run, that no game-culled character is drawn against the mode drawn (the mode is decided in `CameraModes.Update`, before the characters are shown). Bones and motion stay live for a culled character (`Ch_CalcMain` clears 0x08/0x20 before its motion step), but the game runs no cloth for it (`Ch_DrawMain`'s last walk skips a nonzero hide byte), so its hair and cloth hang skinned until the game's own camera sees it.
  - `--selftest-ops-cameras --devsave=7 --assume-focus [--ops-clip=DIR] [--ops-cost=S] [--battle=F,G,N]` checks the lot on the game: a single tap of `\` opens and closes the menu without ever reaching the game and keeps the arrows and Enter from the game, Free moves the camera with the update fixed, Third looks all around the leader (8 directions) and, with `--ops-pull-in` (the old way), the room never stands between the camera and the leader, Third and First follow the leader and walk forward away from the view turned a quarter from the game's, and a battle suspends Third person and its end brings it back. Lane B41's stages: the boom at 1× is about 5.3 leader heights and the distance row reaches 10×; R, Q and E reach the game as triangle, cancel and confirm (never as their own codes); Tab toggles the lock with its line and never reaches the game; at the save sphere beside the start, lock on keeps Third person through the talk with the cursor locked at its choice, lock off gives way and frees the cursor, and a virtual mouse clicks the choice's last row; see-through turns Third all around (16 views at 2.5×) and wherever the room stands between the camera and the leader's chest, the boom is not pulled in and the chest's pixels differ from the same frame drawn without the fade (judged only where the picture without the fade really hides the leader: the room's colliders can catch a frond's cut-out edge). Every step fails after 5 s without progress. The stages also checks First person turning the leader (lane B39; `--ops-no-turn` leaves this part out). Standing, a view turned 90° and then 180° must turn him to within 6° without a step. Confirm with the view turned away from the nearest person must start nothing, and turned to them it must start a talk. After a walk, Game and Third person must show him facing where the view looked. With the setting off he must not turn. `--ops-clip` adds `turn-third/` (the turn seen from Third person) and `turn-*.png`. `--ops-clip` keeps every frame at 60 fps of each part, `--ops-cost` the modes' cost per frame.
  - `--selftest-ops-cameras=quick --devsave=7 --assume-focus` (lane T1, `OpsCamerasQuickTest`) is the progress build's short version: the operations menu opens and closes, F asks for Free (the paused toast up), it moves with the game held, P lets the update counter run on (no toast) and P again holds it, F goes back to Game and the game runs on after, then F, P, F leaves the game running (F off resumes only its own pause; `--camera-shots=DIR` saves `field-free-paused-<look>.png`), and Third and First person are drawn, the leader walks and they leave for Game (First hides the model). Each mode once, no battle and no look-around, in well under 90 s; the same 5 s stall rule. Lanes changing the cameras run the full check.
  - `--selftest-operations-layout --devsave=7 --assume-focus [--look=classic] [--ops-layout-dir=DIR]` (lane ops-help, `OpsLayoutTest`) opens the operations menu with Third person asked (its long line under the rows) and puts the cursor on Camera Mode, Load and the last row. At each stop it checks that the line covers no row, the heading, the X or the hints, that the cursor's row is in the scrolled view, and that the line kept its place and height. It saves a picture of each stop (DIR, default `ops-layout` in the data folder); a hidden run's blank read-backs are retried. Same 5 s stall rule.
  - `--selftest-camera-cutscene` (lane B221, `Runtime/SelfTests/CameraCutsceneSelfTest.cs`; with `--loadpack=SAVE` or `--devsave=N`, and `--assume-focus` on a hidden run) measures a cutscene or an event (the game has the control) with the game's camera and with an own camera, and checks the rule that the own camera costs no more than the Game camera: the scene's main-thread work a frame (ProfilerRecorder "Main Thread" less `Gfx.WaitForPresentOnGfxThread` and `WaitForTargetFPS`; a full-screen movie's frames are never the rule's, and Free gives way to Game while one plays) in the own mode must stay within 1 ms of the Game camera's, in the mean and in the p95 (the p95 is judged once both have 200 scene frames; before B237's review only the mean was). `--camera-cutscene-modes=game,first` (or `third`; default `game,first`) are asked in turn, one window each; `--camera-cutscene-lock` keeps the own camera through the scene (Tab's lock). Options: `--camera-cutscene-window=S` (2), `--camera-cutscene-settle=S` (0.5), `--camera-cutscene-seconds=S` (40), `--camera-cutscene-limit-ms=S` (1), `--camera-cutscene-walk=MS` (holds up, right, down and left, MS each, until the game takes the control, and walks again when the control comes back: for a save that stands before the scene), `--camera-cutscene-tap=S` (0.45; taps the game's confirm so a talk goes on; `--camera-cutscene-no-tap`), `--camera-cutscene-route=STEPS` (arrow steps `u|r|d|l` with seconds each, e.g. `u2.5,r1.5,u8`, instead of the four directions; in an own camera the arrows go by the view, and the log gives the leader's place after each step), `--camera-cutscene-look=DEG` (before the walk: turns the first own camera asked in place by DEG a step, a counted window at each direction, for a room where the cost depends on the view), `--camera-cutscene-exits[=I,J]` (instead of the arrow walk: logs the room's exits and walks to each, or the ones listed, by click to move's path over the walk mesh, until the game takes the control or the room changes: the scene at the door is then the one the windows time), `--camera-cutscene-tour=x,z|x,z` (places to walk to with the game's stick and stand at: a counted window with the Game camera and one with the first own camera asked turned to each of four sides at every place: which places and views of a room cost), `--camera-cutscene-talk-all` (lane B237: walks to each non-player character in the room in turn, by click to move's talk walk or with the game's stick, and taps Confirm so an event of many talks like the Great Hall goes on into its scene: two rounds over the room's people at most, a round counting only once it has walked to someone (a walk the game cuts short by taking the control back before it arrives is no talk: the character is walked to again, and the run taps only by a character it has walked to or while the game has the control, lane B239), and a talk counts only when the walk arrived (lane B240: the walker confirmed, or the stick walk brought the leader into the character's talk range, where the walker turns him and confirms; without a walk mesh the walker cannot run, and the stick walk's arrival is the arrival, as before lane B240); a walk that ends anywhere else taps nothing, leaves the character un-talked, is logged with its start and end, and is made again over a clear path once the leader is more than 15 units from where it ended. The farthest character whose path is clear is next: the walker cannot reach a corner of its path that stands within 9.5 units of another standing character (the game keeps the leader 8.5 units off him, in the Great Hall Auron's), so such a path is left for later; a character already within talk range has no path to be unclear; and when nobody un-talked has a clear path, one talked to before is walked to again, each once between two talks, when from where that walk ends (the first point of its path in the character's talk range) one of them has a clear path (in the Great Hall c003 by the door leads round to c005); only when nobody does is the farthest un-talked tried all the same, one that never failed before one that did. (lane B244: who was talked to stays so across a round in the same room, so a control gap that ends a round makes nobody walked to again; each path search is made once a pick and asked none again while the leader stands within 0.5 units of that place in the same room, where a pick made O(people squared) of them; and a stick walk in under 1 s that did not arrive is a failed walk from that place too.) A character whose walk failed is never left out: over a clear path it is walked to again once the leader is more than 15 units from where its walk ended, and while the leader stands nearer and nobody else is left, a character talked to before is walked to again to bring him away from that place, each once, and failing that the character itself, all the same (the room may have changed): talk-all never stands still while somebody is un-talked, until more walks in a row fail, nobody talked to between, than there are people not talked to and three more: then it gives the room up (its line says `giving up` and names who was never reached), for from there each walk ends as the last did; the room is started over when the game comes to another event part of it, or another room (lane B240's review). The first line of each walk says the path's corners; starting over in a room the run comes into; the room's things are the game's talk targets too (on Besaid beach the nearest is its save sphere) and are skipped, each said in the log, since their Confirm opens a menu; it is for scenes of long talks: where each talk is one line (Besaid beach, 0.3 to 1.5 s) every window is cut at once and a camera gets under 30 scene frames, so the run fails as not checked; without `--camera-cutscene-until-movie` the run ends when the rounds are done and the control is back), `--camera-cutscene-until-movie` (lane B237, with `--camera-cutscene-talk-all`: the run goes on until a full-screen movie has opened and closed, and fails if none does; its `movie opened` and `movie closed` lines give the movie's two frame rates, the game's movie clock and the decoder's, and how far the picture is held behind that clock for its sound, a hold by design and no lip-sync measure; the run still ends at `--camera-cutscene-seconds`, so give it the whole scene, with `--selftest-timeout` above that: from a save before the Great Hall's proposal the scene is about 230 s of talks and a 78 s movie, `--camera-cutscene-seconds=360 --selftest-timeout=420`), `--camera-cutscene-walks=N` (8: how many walks into a scene a run makes), `--camera-cutscene-control-wait=S` (30), `--camera-cutscene-pause=S --camera-cutscene-pause-at=S` (a hold like the bug report's, S seconds, S seconds in), `--camera-cutscene-fps` (Unity's frame counter on), `--camera-cutscene-no-probes`. Every window logs `ffx camera-cutscene: window N asked A drawn D at T s, control %, event frame F: ...`: Unity's fps, the game's updates and ticks a second, the work mean/p95/p99/max, the render thread, the GPU, the gap between frames, the actors shown, the effect draws, the cull checks the own camera bypassed, BenchProbe's largest probes, the camera code's own cost a frame (`cameras`: `CameraModes.CostMs`, the modes' LateUpdate; 0 with the Game camera; then `rendered`, the cameras the pipeline drew a frame and their names, and a frame's draws, batches, setpass calls and triangles from Unity's render counters where the player keeps them (lane B244: a release player keeps three of the four and the Editor the same three: Total Batches Count is kept nowhere, and B240's and-of-four read them all as none; each is read where it exists and says `n/a` where not, and a player that keeps none says `counters: n/a (release)` instead of zeros); `cloth`, the cloth simulation's own cost a frame, `EffectsRuntime`'s `ClothCpu`, with the C# cloth's surfaces and vertices a frame, its own parts (pose, job, write) and the atlas upload; lane B240) and, with `--host-cost`, the game thread's own parts. Two probes bracket what none of ours covers: `frame/late` (from the end of the Update phase to the start of rendering: the late update, Unity's animation, the camera) and `render/frame` (the render pipeline's own main-thread time: culling, the passes' recording, the submission); the work beyond both is the update phase and the frame's end. The end logs `ffx camera-cutscene: mode X: ...` for each mode drawn, then `ffx camera-cutscene: rule: the scene in X (N frames) costs A ms ... against the Game camera's B ms (M frames): +d ms (limit 1.00) within|OVER; p95 P vs Q (+d ms, limit 1.00: within|OVER)`, and the run passes or fails with it; the p95's verdict reads `not checked: N and M scene frames, under 200` when a side has fewer; a mode with under 30 frames in the scene is not checked and fails the run. Free holds the game still, so its scene frames lack the game's update: when its windows ran the game at under a tenth of the Game camera's updates a second, its line adds `; not like for like: Free held the game still (...)`, and a pass on that shows little (an OVER stands).
  - `--camera=game|free|third|first` starts in a camera mode and `--camera-lock` starts with Tab's lock on (lane B221; for the checks above and for a run that should begin in First person).
  - `--own-camera-shows-all` (lane B221 diagnostic A/B): with Third, First or Free drawing, show every character the game's camera culled, wherever it stands, as before the lane. Without it the own cameras pose, clothe and hair only the game-culled characters whose padded box (35 units around the root) meets the drawn camera's frustum (`GameStateView.ShowsInOwnCamera`; the leader the own camera follows stays shown wherever it stands): an own camera in a cutscene costs by what it shows, as the game's camera does (`--selftest-camera-cutscene` checks it). Unity's own culling still decides the view; a character hidden by the script, by a fade or by anything else the game hides for stays hidden.
- `--selftest-resume-control` (with `--loadpack=SAVE` or `--devsave=N`, and `--assume-focus` on a hidden run) waits for the field with the player's control and the game's camera, holds the up arrow for 1 s through a virtual keyboard and fails if the leader walked under 2 units. Each step logs what holds the input (`GameHost.InputState`: focus, captors, pause holds, `GameInput`'s captured, HoldAll, Turn, blocked keys). `--resume-cycle` retries a stuck walk after the camera modes are cycled (Free, Third, Game). Lane B42: `GameInput.Turn` started every session as the zero vector (it was set from `TurnIdentity` before that was initialised), which turned every arrow into nothing in the game's camera until a camera mode's change.
- `--selftest-movie-close` (with a save that reaches a movie: `--loadpack=SAVE --pose-watch=S --pose-tap`, e.g. the Wakka and Lulu movie `ILL_us` from just before it, at `--speed=4`) watches FFXU's movie view against the game's own movie and fails when the view stands more than 3 s after the game's movie went; it passes once the view closed and the game ran 10 updates on. `--movie-unfocus=S` takes the window's focus for S seconds a few seconds in (`GameHost.ForceFocusForTest`, which works under `--assume-focus`). `--movie-trace` logs the view's and the game's movie state every second (2 s before lane B223). Lane B42: the view now also lets its movie go when the game names another movie or none for 1 s, or stops it before its picture came up (`MovieView.GoneFromGame`): before, either left the black backdrop over the game for good.
- `--selftest-movie-close` options of lane B223 (`movie-black`), for a save that reaches its movie through talks:
  `--movie-walk=STEPS` walks a route into the scene; `--movie-talk-all` walks up to every character drawn (the nearest
  first) and taps Confirm by each once, two rounds (`--movie-tap=S` between taps, `--movie-stand=S` by a character);
  `--movie-unfocus=S` takes the window's focus away for S seconds, from `--movie-unfocus-at=S` seconds into the movie
  (3) or from the first talk on (`talk`: the movie opens unfocused); `--movie-skip=S` clicks Skip FMV S seconds after
  the open; `--movie-trace` a line each second with the sound the picture follows. The rule: the picture shows within
  5 s of the open while the game's movie plays, and the view closes with the game's movie; it fails when the view
  closes over a movie of its own that still plays (a false ending). The check's faults (they act only in a run of
  `--selftest-movie-close`, never in a player's own run, whatever its command line says): `--movie-import-delay=S`
  holds the stock file's import S seconds; `--movie-hold-first-frame=S` (the lane's review) makes the view act as a
  decoder that is started and gives no first frame until S running seconds into the movie, so the watch starts it
  again (at 3 s and 6 s). A fault that lasts past the limit must end the movie by `MovieView.NoPictureLimit` (10
  running seconds, the same at every game speed) and close; a shorter one (4) must still show its picture within the
  5 s. `--movie-no-watch` turns the view's watch off (the A/B: the view then stands black until the file comes). The
  view's close line, `ffx: movies: closed NAME (open N; picture shown True from 0.04 s after the open)`, says whether
  the movie's picture ever came, not whether it is up at the close.
  Lane B226 (`movie-watch`) adds to the same check: while the game's movie plays on without its picture the view shows
  a still (a frame kept from the picture the moment the picture goes or stands still, else the dark card with the
  movie's name from its first second without one), a stock read is told slow from lost by its bytes (one that brought
  none for `MovieView.ImportLimit` s, 4, is ended and asked for once more; one that keeps bringing them is waited for),
  and the picture is watched after its first frame (no new frame for `MovieView.FrameStallLimit` s, 2, while nothing
  holds it: the decoder is started again, and the movie ends 10 s after the frame stood; a pause, the movie's last frame
  and a picture ahead of its sound do not count, and a seek in flight holds the watch for one seek's time, 1 s, since
  the frame last stood and no longer: a decoder that answers none of the view's seeks is a stall too). The faults, as the
  others only in a run of this check: `--movie-import-delay=S` with S of 4 or more is the lost read; `--movie-slow-import=S`
  one that brings its bytes slowly for S seconds; `--movie-stall-frame=S[:E]` makes the decoder give no new frame from
  S running seconds into the movie to E (to its end without E); `--movie-refuse-end` stands for a game that does not
  end the movie when the view asks (use it with a lost read); `--movie-fill-pool=S` (30) fills the thread pool from
  the moment the save's room is up, before its movie opens (every worker the pool has, and each it adds while filled,
  stands on a blocking task, 40 more wait in its queue; the line at the end says how many workers that was: some 50,
  where the pool's own count of free workers says some 1550; the stock file is asked for on a thread of its own: the
  picture must still come within 5 s), and `--movie-import-on-pool` with it asks for the file on that pool, as before
  lane B223 (a read that brings nothing, ended by the limit; take S well past that, 40 or more, so the pool is still
  filled when the movie ends); lane B347: `--movie-reload-at=S` (0.5) loads the run's developer save (`--devsave`)
  again S seconds after its movie opened, while that movie's stock file is still read (use it with
  `--movie-slow-import=6`, which keeps the read going), as the owner's quick load over `SIN_us` did; the view closes
  over the read, the save's movie opens again and the check's rules then hold for it (its picture must come). Before
  the lane the gate of the one ask stayed shut for the rest of the run and the second open showed its card and ended
  at 10 s. A movie open 3 s (`MovieView.AskWatchSeconds`) with no read of its file going on, no replacement and its
  decoder not asked to prepare logs `open N s with no read of its stock file going on (...)` with the gate's state and
  asks for the file anyway (never beside a read still going on); `--movie-shots=DIR` asks for pictures of the window
  while the still shows (`NAME-still-Card.png`, `NAME-still-Frame.png`), of the picture that follows it
  (`NAME-picture-after-the-still.png`), without a still, of the picture a second in (`NAME-picture.png`) and, with
  `--movie-fill-pool`, of the window 2 s after the fill ended (`after-the-fill.png`); the
  check goes on meanwhile and fails if one of them is not on disk when it ends. The still card is read off the
  window half a second after it came (off `NAME-still-Card.png`, or a picture of the temporary folder without
  `--movie-shots`): the check fails when the card's name is empty, when the card is light (the mean grey over its
  box is 128 or more), when its box shows no writing (under 40 pixels far from the card's own grey), or when the
  picture is black all over (including while `--movie-fill-pool` fills the pool; lane B235 moved frame/room-load work
  off the .NET thread pool onto `FrameWorkers` and has `OpeningView`'s boot curtain and `LoadingScreen` yield to
  `MovieView.Showing`).
  `--movie-quit-after-picture=S` (0.1) asks the player to quit S seconds after the movie's picture first showed,
  as the game's own Quit does (`MovieView.Quit`, which the pause menu and the stopped view call): a seek in flight
  lands first (no other is asked for meanwhile; at most 3 s after it was asked, `MovieView.QuitSeekMost`: a slow
  machine's lands late, lane B229), then a movie that shows is closed and its
  decoder stopped, and the player quits on the next frame. A seek that did not land in its own 1 s is still in flight
  at that stop, and the player then quits 0.25 s after it (the lane's runs: stopped so and quit on the next frame,
  0 of 4 ended; 0.25 s later, 10 of 10); a second ask meanwhile is left to the first. A seek the decoder never reports
  landed is given up 3 s after it was asked (the decoder is then stopped with it in flight and the player quits
  0.25 s later), and no quit over a movie holds the player for more than 3.35 s (`MovieView.QuitBound`). The check says so if the player
  is still running 5 s later. Before that, asked 0.1 s after a picture that came late, after a second without one,
  the player did not end in 6 of 7 runs (3 of 3 also with the decoder stopped first and the quit on the next frame):
  its main thread was held by no thread and no lock, it ran on in the player's own teardown with every other thread
  asleep. With `--devsave=22` (its movie `LCI_us`) no route is needed; `--movie-skip=S` ends the runs that must be
  survived.
  `--movie-quit-menu=S` (1.5) has that quit made as a player makes it (the review of lane B226: the lane's quits were
  the check's own call): the Esc menu is opened at the quit moment, as Escape does, and its Quit to desktop is
  confirmed S seconds later through the menu's own input, which calls `MovieView.Quit` itself. The view's line
  `ffx: movies: quitting over NAME: ...` says which way that quit took: no seek in flight, the seek in flight landed
  after N s, or it did not land within its wait (the decoder is then stopped with it in flight and the player quits
  0.25 s later). `--movie-quit-seek-unlanded` has the check's own quit wait on a seek that never lands (no real one
  is: the view is only told one was asked for), to run that third way: its line, and the player ending about 3.4 s
  after it was asked.
- **Quits from outside over a movie** (lane B229): the movie view hooks `Application.wantsToQuit`. With no movie's
  decoder busy the quit goes through at once, as before. Over a movie (a decoder busy, or one stopped with a seek still
  in flight under 0.25 s ago) the first ask from outside, a window's close or a stop signal (the Linux player raises
  the hook for SIGTERM and SIGINT too), is refused and the same quit as the pause menu's is begun; a second ask while
  that one is under way is left to it, and the hook never refuses for good (two begun over one movie, then the next
  goes through as it is). A script's raw `Application.Quit` over a movie is raised through the same hook: it is
  refused and begun again, and the exit code it asked for is gone (measured: asked 1, ended 0), so that one ends with
  `Environment.ExitCode` when non-zero, else 1 when the run logged a failing check's verdict (a line naming the player,
  `ffx` or `FFXU`, whose first verdict word is `FAIL`), else 0. Every self-test, bench and failure quit under `Runtime/`
  ends through `SelfTestExit.Quit(code)` instead (`Runtime/SelfTests/SelfTestExit.cs`, enforced by `QuitCodesTests`,
  lane B236), which sets `Environment.ExitCode` (in built players) and keeps the code through `MovieView.Quit`. The lines:
  `ffx: movies: quit asked from outside (...): refused: ...` or `let through ...`, then
  `ffx: movies: quitting over NAME (...)`. The check's switches for it: `--movie-quit-ready=S` (0.1) has it write
  `movie-quit-ready` into the run's data folder S seconds after the picture; it passes (a `ffx selftest: PASS` line) as
  soon as the movie view reports that ask from outside refused and begun the safe way, and fails if the player still
  runs 8 s later (the run script closes the window or signals the player meanwhile); `--movie-burn-cpu=N` spins N
  threads of the player from the picture while the view's seek is unlanded (at most `--movie-burn-seconds`, 5), a
  stand-in for a slow machine's seek; `--movie-quit-hook=off` has the hook let every quit through, as before the lane
  (the A/B); `--movie-quit-raw[=CODE]` has the check's own quit be a raw `Application.Quit` with that code instead of
  `SelfTestExit.Quit`; `--movie-quit-code=N` (lane B236, default 0) sets the exit code passed to `SelfTestExit.Quit`
  without logging a FAIL line. A movie's close line ends with its longest seek in seconds.
- **A close while the window is minimized** (lane B238): no hang, and the same lines. With a movie playing, the window
  minimized by its PID (`xdotool windowminimize`; on x-left only with `--api glcore`, since the default Vulkan window
  there is a Wayland client no X11 tool sees) and closed from outside 2-3 s later, the Mono player ended with exit
  code 0 in 1.06-2.06 s on x-left (18 runs: a plain run, Save power, "Pause while minimized"; mean 1.57 s) and in
  0.85-1.12 s on x-boss (3 runs). FFXU's part is short: the hook runs 0.04-0.18 s after the close (the loop is at
  30 Hz hidden, 10 Hz paused) and the game thread has ended 0.09-0.31 s after the close. The rest is Unity's own
  shutdown: from the game thread's end to its first cleanup line (`[Physics::Module] Cleanup`) it takes 0.37-0.45 s
  with the window shown or on x-boss, and 0.45-1.45 s on x-left with the window minimized, where the main thread
  waits on a futex while `UnityGfxDeviceW` sits in `poll` on the X server or the compositor (samples of
  `/proc/PID/task`; x-boss's KWin has no such wait). So neither a throttled loop nor the paused decoder is the
  cause. Restoring the player's own frame pace in `OnApplicationQuit` made no difference (8 + 8 runs: mean 1.52 s
  against 1.51 s) and is not kept. The IL2CPP player behaves the same (1.23-1.55 s, 3 runs).
- **Ending a hidden run from a script** (x-boss; measured in lane B229): the player's PID is in tmc's run state
  (`game_pid`), and only that one is signalled. SIGTERM and SIGINT end it through the hook above (tmc ends a run at its
  run limit with SIGTERM, which the run tool reports as exit 124). A window is closed the way a window manager does it:
  `_NET_CLOSE_WINDOW` for it is sent to the root window of the run's display, and KWin closes it. A `WM_DELETE_WINDOW`
  ClientMessage sent straight to the window (the ICCCM form, with a time stamp) was not seen by the player on tmc's
  KWin + Xwayland display.
- **Self-test stall rule and `--selftest-stall=S`** (lane B128, `Runtime/SelfTests/SelfTestProgress.cs`): every self-test reports its step and what moves in it (a game update, a position, a counter, a frame count) to `SelfTestProgress`. A step or motion change restarts the window; 5 s of neither fails the test with the step and what it waited for. Long waits (room loads, movies, imports, measurements) pass an explicit per-step limit; `--selftest-stall=S` changes the default, and the overall `--selftest-timeout` remains the last resort. `--selftest-plant-stall` is the hidden live proof: a check that never moves and must fail in the configured window. The self-ending run prefixes live once in `Boot.SelfEndingFlags` and are read through `Boot.IsSelfEndingArg` by `FpsHud`, `SetupDiscovery` and `GameHost`; GameHost alone skips `--selftest-firstrun`, which deliberately drives the real setup flow.
- **The rates line of a failing check** (lane B467, `Runtime/SelfTests/SelfTestRates.cs`): a run that ends through `SelfTestExit.Quit` with a non-zero code logs `ffx selftest rates: updates/s <n>, fps <n>, over the last <s> s (and since start: updates/s <n>, fps <n> over <s> s)` right after its FAIL line, so a timeout on a starved box (few frames a second, as the B456 save 72 skip test at about 1.3 fps) reads apart from a real hang; the readings are taken once a second in check runs only, so a player's own launch measures nothing. A check run starts with a flag of Boot's `SelfEndingFlags` (or `--selftest-firstrun`), of `BackgroundPolicy.CheckFlags` or `LoadingScreen.PictureFlags` (for example `--look-test`, `--fx-sandbox`), or with a probe that ends the player itself (`--farplane-probe`, `--falling-water-probe`, `--shadow`, `--loading-check`); `SelfTestRatesTests` keep every check the player has in on that list, and a run that fails through `SelfTestExit.Quit` with none of these flags says `ffx selftest rates: not measured (this run kept no readings)`.
- **Self-test input timing and `--fps-cap=N`** (lane B118, `Runtime/SelfTests/SelfTestInput.cs`): self-tests that drive virtual keyboard or gamepad input share `SelfTestInput`, which times holds and releases in real seconds (`DefaultHoldSeconds` 0.05 s, `DefaultReleaseSeconds` 0.04 s, `GameHoldSeconds` 0.12 s for keys sampled by the 30 Hz native core) instead of frame counts, and waits for effects (`TapAndWait`, `WaitUntil`) with real-time timeouts across both slow boxes and fast 300 fps boxes. Lane B135 adds `SelfTestInput.ScanTapRetry` (update- and real-time-paced retries for DirectInput `TapUpdates` presses that may land during a menu fade-in, bounded by `SelfTestProgress`) and `SelfTestInput.SendPointer` (mouse hover via `PointerMoveEvent` matching `MenuList`, plus touch/mouse clicks), and makes `GameInput.TapUpdates` hitch-safe so an unpaused game-thread stall does not drop a held press or merge two queued presses. `--fps-cap=N` (1..1000, enforced by `SelfTestFpsCap` with VSync off; self-tests only — warns and is ignored on normal runs, benchmarks, cost runs, background-power checks, or invalid values) caps a self-test run to `N` fps to reproduce slow-box timing (e.g. `--selftest-ops-cameras=quick --devsave=7 --assume-focus --fps-cap=15`).
- **A lost battle fails its self-test at once** (lane B565, `Runtime/SelfTests/SelfTestGameOverWatch.cs`): every
  `--selftest`, `--selftest-...` and `--selftest=...` run has the one game-over watch (`selftest-gameover: shared`;
  `SelfTestGameOverCensusTests` keep it the only one, and every battle self-test a self-test run). It ends the run
  with `ffx selftest: FAIL (game over in battle F,G,N (devsave N): the party lost it, so nothing more can be
  checked)` as soon as the game's load code is 11 inside a battle, and a new battle self-test gets that without a
  hand edit. A flee, a won battle and a story loss the script goes on from never trip it.
  `--selftest-gameover --devsave=7 --battle=3,0,0` proves the other half (PASS `battle 3,0,0 won and left`). With
  `--selftest-wipe` the watch plants a party wipe instead: the game ends the battle as the party falling
  (`ffxu_request_battle_lose`, dev builds only, and only with that flag; refused while a command is queued or
  damage numbers are up, so it is asked again every 20 frames), and the run must FAIL with exit 1 and one FAIL
  line.
- **Host memory.** The F12 panel shows what the host has used of the game's memory (`ffxu_host_memory`): how far its 512 MB heap reaches (`heap_used`: the high-water mark, since the pinned host never gives heap space back; with the host patch of the write-up below it is the heap's own figure and can fall, and `heap_from` says which), the address space, and how many cloth set-ups the game built without vertices. The log warns once when the heap passes 85% (`ffx: host memory is filling up`) and once when it is full; past that point loads fail and the game thread ends ([docs/upstream/ffx-host-resource-leak.md](upstream/ffx-host-resource-leak.md)). A cloth set-up the game builds with a piece without vertices is noted with the vertex buffer's create and map answers (`ffxu cloth:`).

## Display and the load prompt

A chosen resolution, window mode and monitor are kept in `settings.json` (`Width`/`Height` 0 and `WindowMode`/`Monitor` -1 mean Current: the window is left as it opened). Unity's own screen prefs are kept on that saved choice, so the next start opens there instead of flashing, and they do not override `-screen-width`. The command line wins for that run and is not written back: `-screen-width`, `-screen-height`, `-screen-fullscreen` (0 windowed, 1 borderless), `-monitor`, and `--width=`, `--height=`, `--fullscreen=`, `--window-mode=` (`windowed`, `borderless`, `fullscreen`, `current`), `--monitor=`.

A check (`--selftest-*`, `--bench*`, `--shot*` and the others of `SelfTestRates.IsCheckRun`) without a `--data-dir` keeps its settings changes in memory and never writes `settings.json` (`UserSettings.HoldsFile`), so a check on your own profile leaves it as it was. With `--data-dir` it writes that folder's file.

On `tools/xleft.sh run`, `--size WxH` passes `-screen-width W -screen-height H` (and `-screen-fullscreen 0` unless a window mode flag is given after `--`) on windowed x-left runs as well as `--headless` runs. Omitting `--size` on a windowed run leaves x-left's default desktop window size unchanged (1861×1024 on Vulkan/Wayland, 1861×1011 on `--api glcore`) so cost numbers stay comparable; `--headless` still defaults to 1280×720. On x-left's 1920×1080 desktop, windowed sizes above the work area (e.g. `1920x1080` or `2560x1440`) are clamped by the compositor to 1861×1024 on Vulkan/Wayland and 1861×1011 on `--api glcore`/XWayland (where the title bar also subtracts 37 px, e.g. `1280x720` → `1280x683`). Pass `-screen-fullscreen 1` after `--` for full 1920×1080 borderless on x-left, or use `--headless --size WxH` so `tmc` grows KWin's virtual display to fit. Set `FFXU_XLEFT_GPU_LOCK` only when testing `tools/xleft.sh` itself on a scratch lock file.

`--selftest-display --no-game --data-dir=DIR` logs `ffx: display: window WxH` once the window has settled. `--display-choose=1600x900` saves that size the way Settings does. `--display-shot` also writes `load-prompt.png` in the data folder (Load selected). A load confirmation starts on Load; Esc and B still cancel. Delete, overwrite and rename still start on Cancel.

## Window shape and live resize (lane B11)

`Runtime/Viewport.cs` holds the one aspect policy. At 16:9 the picture is the game's own frame, unchanged. Wider windows show more at the sides (Hor+); windows narrower than 4:3 keep the 4:3 box's width and show more above and below (Vert-). The PS2's 4:3 box is always on screen. 2D rooms follow the same rule through `MapLayers` (layer scale, side fill). UI prerender overlays (`uiOverlay`, e.g. `hiku21` Airship NavMap and Spira route maps) draw in `ClassicPost.UiOverlayPass` (`AfterRenderingTransparents + 3`, after 3D main/DTT VFX and before screen fades, zero cost when inactive); at ultrawide (`scaleX < 1`) overlays with a full-height left sidebar dock their left HUD layers (`_LayerOffsetX = scaleX - 1`) and borderless help text (`MessageView.AnchorBorderless`) flush to the left edge without stretching while keeping open-viewport controls centred, and single-layer full-screen overlays expand to full viewport width (`scaleX = 1`). In a cutscene on a window wider than Settings › Display › Cutscene width (16:9, 21:9 or Full; `--cutscene-width=16:9|21:9|full` for one run), the strips past that width are dimmed and blurred (`CutsceneCap`, a post pass on the world camera). The projection does not change, so nothing pops when a cutscene starts or ends. Movies narrower than the window get a dim, smooth blurred wash of the movie behind their bars (`MovieSideFill` / `FfxuMovieFill.shader`: progressive ½ → ¼ → ⅛ Dual-Kawase downsample, 13-tap separable Gaussian blur, and 4-tap cubic B-spline upsample with 0.30 darkening and subtle fixed spatial dither; `--movie-fill=off` gives plain black, `--movie-fill=legacy` gives the old 48×27 single blit). F11 (`FfxuAction.Fullscreen`, fixed on Settings › Controls) toggles between windowed mode (restoring the last windowed size and place) and borderless fullscreen at the monitor's size, saving the mode as Settings › Display does (`--selftest-f11-fill` with `--f11-field`, `--f11-movie`, `--movie-fill-bench`). The UI lays out in a safe area, clamped to 4:3..21:9 (portrait 9:16..3:4); see `Runtime/UI/README.md`.

A live resize used to show black frames on Linux. Unity's X11 window keeps ForgetGravity, so the X server clears the window on each configure until Unity draws at the new size. `ResizeGuard` sets NorthWest bit gravity and background None on our window, through its own xcb connection, at start and after a window-mode change. The log says `ffx: display: resize guard: window 0x… bit gravity 0 -> 1 and background None`. `--resize-guard=off` leaves it as Unity sets it.

Player check: `--selftest-resize --devsave=7 --assume-focus [--resize-count=100] [--resize-via=wm|unity] [--resize-drag] [--resize-guard=off] [--resize-strict] [--resize-shots=DIR]`. It waits for a lit scene, then resizes the window N times, either jumping through six sizes or dragging in 33 ms steps. It watches two things. Unity's own frame: each end-of-frame capture is read back at 64×36. The X window: the middle row is read every 1 ms through xcb. It fails on any black frame on either. A dark strip at a growing edge (the area the window gains, until Unity draws at the new size) is counted and logged; `--resize-strict` fails it too. Removing it would need `_NET_WM_SYNC_REQUEST`, which Unity's X11 window doesn't implement. It works only on an X11/XWayland window (x-boss hidden runs, or `--api glcore`), not under `-force-wayland`.

Pictures at every shape: `--selftest-aspects --assume-focus --aspect-scene=field|battle|esc|movie|cutscene|overlays|devpanel|devpanel-compact [--devsave=N] [--battle=F,G,N] [--aspect-sizes=WxH,...] [--aspect-shots=DIR]`. It waits for the scene, then sets each size in turn and saves `SCENE-WxH.png` (in DIR, which is relative to the data folder unless absolute; `aspect-shots` by default). The default sizes are 4:3, 16:9, 21:9, 32:9, 1:2 and 9:16, at most 1920×1080. Each size logs an `ffx aspects:` line with the viewport frame, the safe area and the cutscene cap's strength (`devpanel` also logs the panel scale, checks B11 safe-area containment, and clicks the panel's Snapshot and Actors buttons through a virtual mouse at scaled screen coordinates). Field, battle and Esc pictures hold the game, so every shape shows the same moment; with `esc`, `--battle=F,G,N` opens the menu in that battle. For the welcome screen, use `--selftest-firstrun=shots` with `--size`. With `settings`, `--settings-page=N` reopens Settings on page N, and `--settings-pages=A,B,...` shoots every listed page at every size (`settings-PAGE-WxH.png`) and logs an `ffx aspects: settings layout` line per page and size (rows, described, the most lines a description wraps to, and any that overlaps or is clipped; a bad one fails the run; lane B406 review).

## Character pose check

`--selftest-pose --devsave=N` waits for the field and logs, per character, what the snapshot gives its model (`ffx pose:` lines): shown or hidden, position, the root matrix's scale, which bones are posed, which cloth surfaces the cloth frame matches, what a weapon is bound to, and where the character is in the camera's view. Each report also logs the pose time, the host's memory, and the people and objects the game itself has hidden, with its flags and their positions (`not shown by the game`): a model missing from a report has its reason there. Cutscene saves without player control (e.g. save 22) and scripted tutorial battles whose command window stays closed (e.g. Garuda `8,0,4`) fail fast with a clear message (5 s on dialogue that waits for a press, 3600 game updates (120 s of game time) on a cutscene that plays on without giving control, 15 s on an unopened command window) instead of running to `--selftest-timeout`; use `--pose-watch=S` for cutscenes. Options:

- `--battle=F,G,N` (and `--party=HEX`, eight bytes, the battle party first): the same in that battle. `--pose-summon` then has Yuna summon her first aeon and reports while it arrives. Developer save 12 with `--battle=34,0,0 --party=01000405ff020306` gives Yuna, Tidus and Wakka. `--pose-summon-aeon=N` and `--pose-summon-exit=...`: see "Aeons that stand off the stage" (lane B576).
- `--pose-then=N[,N...]` loads those developer saves one after another in the same process (`--pose-repeat=K` runs the list K times): a long session.
- `--pose-walk=MAP[,MAP...]` walks the player through the exit to each map number in turn: a room change as a player makes it.
  With `--pose-watch=S` (lane B447) it walks each room in turn first, then watches: a scene on the way plays (a warp skips it). `--pose-clip-fade` (with `--pose-watch-actor=MODEL` and `--pose-clip=N`) starts
the 60 fps clip on the update the game starts fading that actor (a cutscene death), during the walk too.
- `--pose-watch=S` follows a `--loadpack` scene for S seconds instead, with a report after each map change (`--pose-tap` confirms through the talking). With `--pose-tap`, `--pose-fight` also has each fighter attack the first target in a battle, to watch a scene past it. It changes what the game does, so it is opt-in and for a run's own data folder only. It fails within 5 s if a command window stops responding to its presses.
- `--pose-shots=DIR` saves a picture with each report. A headless run needs `--assume-focus` for the harness's key presses to reach the game.
- `--pose-garments[=MODELS|all]` (lane B247): with each report, measures the cloth surfaces of the named characters
  (default: those shown; `all`: every actor) the way the shader draws them, `lerp(skinned, atlas, w)`, against their
  bind pose. `ffx pose: garments <model>#<slot>` names the drivers; one line per surface follows: its driver (the
  atlas base, or skinned with none), the vertices the atlas moves and holds part way, the pins and how far the
  farthest left its own skin, the greatest and least edge stretch, and the greatest gap at a seam (vertices that
  share a bind position drawn apart). Distances in bind units. `--garment-old` draws a cloth surface that nothing
  moves with the weights the model came with and lets the low-poly cloth take a high-detail surface's own pins:
  the look before lane B247, for a before picture.
- `--pose-gear` (lane B252): for each bound weapon or armour, logs its elements' frames in its holder's element frame, from the game's own matrices (`ffx pose: gear ...`), next to the rest frame the model's own data gives. It shows where the game puts gear, e.g. to check the party picker's placement.
- `--pose-size` also measures each shown fiend's and aeon's size every 2 s: the spread of its posed bones in the game against the spread of the bones drawn (`ffx pose: size ... ratio R ... ok|DIFFERS`). The run fails if any ratio is more than 10% from 1, or if no fiend or aeon was measured. With `--pose-size`, the run also fails within 5 s if the game's update counter stops.
- `--pose-spikes=S` (lane B160, `SpikeCensus`): in the battle, S seconds of every monster's bones, as the game holds
  them each update and as FFXU draws them each frame, fighting (Attack on the first target). It counts **game** faults
  (the game's own element matrices jump, turn, mirror or collapse for one update) and **drawn** faults (FFXU's bones do
  it while the game's did not). Lane B191 added: a drawn bone whose size (its matrix's determinant) falls under 5 % of
  both its neighbours' for a frame (`Dips`, any signs); the game's own **hand switches** (a bone's matrix turning into
  its mirror image between two updates); and, per drawn fault, the game's determinants at the two updates blended and
  the blend's alpha. `--pose-idle` runs it without fighting (the monsters idle; a boss's opening talk does not hold it
  up), and `--pose-battles=F,G,N;F,G,N;...` runs one battle after another in one process, leaving each as an escape
  (or a win when it cannot be escaped), with one summary per battle and a total (`ffx pose: idle census battle ...`).
  `--pose-spikes-all` (lane B203) extends `SpikeCensus` to all drawn actors with bones in both field (`--pose-watch=S`)
  and battle runs (HD field models, identity retargets, clip overrides).
  The summary also counts held steps (B203 review): a bone drawn still on one frame and moved on another within one
  game update (`steps X in Y moving bone-update(s) (G game hand/collapse, O other)`), split into steps the game causes
  (a hand switch or collapse on the bone or an ancestor) and any other; O should be 0. Up to 12 `step ...` lines follow.
  It also logs every monster bound to another (`bound part in battle ...`). Every battle after the first starts from the
  run's `--devsave` loaded again: the field after an escape never starts the next requested battle (`no battle after 600
  updates`), so pass `--devsave`. A battle that does not start within 20 s is skipped. `.scratch/battle-models/census-battles.txt`
  in lane B191 is a 224-battle list covering all 330 battle monster models.
- `--pose-clip-still` (lane B191, with `--pose-closeup=MODEL --pose-clip=N --pose-shots=DIR`): the close-up clip holds
  the camera still at the model's front quarter, framing its whole body, instead of turning round its head: a monster's
  idle as the bar or the battle shows it, every frame at 60 fps.
- `--pose-clip=N` (lane B40, with `--pose-closeup` and `--pose-shots`): the first close-up also keeps N frames at 60 fps (`clip-NAME/NNNN.jpg`, read back without stalling the game, with `clip.csv` giving each frame's update and real time), the camera turning half way round the head; make a video with `ffmpeg -framerate 60`. Run it windowed on x-left (the GPU box). With `--pose-watch=S` (and `--pose-shots`, no `--pose-closeup`), `--pose-clip=N` keeps N frames at 60 fps of the scene itself (`watch-clip/NNNN.jpg` and `clip.csv`), and `--pose-watch-actor=MODEL` writes a per-update bone and cloth trace (`trace-MODEL.txt`).
- `--pose-warp=MAP,ENT` (lane B227, with `--pose-watch=S`): once the developer save's own field is ready, jump to room `MAP`
  through entrance `ENT` and follow it there instead, so a developer save can stand in for a save in another room (the run
  fails when the room gives no field control with its models posed within 60 s). `--pose-warp-scene` (lane B275) is for a
  room that is a scene (a recorded sphere's own `??mm????` map plays with the game holding the control): the warp ends
  once its models are posed, control or not. A close-up (`--pose-closeup=MODEL`) waits
  until nothing covers the screen (the game's own fade, the effects' fade, FFXU's loading screen), 20 s at most, and logs it
  (`ffx pose: close-up ... waits for the screen`, then `... the screen cleared after N s`): a clip taken under the game's
  own fade-in starts dark. If a cover outlasts `--pose-watch` before a close-up has been taken, the watch waits within the
  20 s bound for it to clear and fails instead of passing without a close-up (lane B230). `--pose-closeup-under-cover` keeps
  the old timing for a before picture; `clip.csv` has the four cover values of every frame.
- `--pose-wait-max-hp=N` (lane B325, with `--battle=F,G,N` and `--pose-shots=DIR`): fights through multi-phase bosses with
  Supercharge, AutoBattle and 8x speed until a living enemy reaches `MaxHp >= N`, turns AutoBattle off, waits for the
  phase transition to finish and the command window to open, freezes the update, and shoots `wide`, `face` and `eyes`
  stills in both Remastered and Classic at the same frame (`--pose-closeup=MODEL` selects the actor; `--pose-closeup-bones=A,B,...`
  aims at the midpoint of those game element indices; `--pose-phase-speeds=1,2,4` adds unpaused speed-sweep stills).
- `--selftest-motion-blend --devsave=7 --assume-focus --mute` (lane B157, `MotionBlendSelfTest`): waits for field control, logs the leader and one NPC's motion id, frame, speed, hokan (`+0x73a`), next hokan (`+0x73c`), remaining hokan countdown (`+0x752`), live clip start/end/length (`+0x718`/`+0x71c`/`+0x720`, 8.8 fixed), and loop counts (`+0x724`/`+0x726`) across stand → walk → stand, and verifies that the hokan countdown runs down across a motion change and the clip range matches the active motion. Off and zero-cost when not passed.

**Character size.** A model is drawn at the size in its root matrix, as the game's own drawing does (`StateView3D.RootScale`). Checked in a picture on a real GPU: Valefor, 4.00, beside Yuna in battle 34. Known, not verified in a picture: `f010` in `mcfr11` (developer save 80), whose root matrix gives 1.30. A bone the game doesn't pose in an update (its element left at the identity) is put back to its rest pose, and its children are placed under that pose. It doesn't keep the last pose it was given. Klikk (`m158`) poses element 1 in Baaj's cutscene but not in its battle; keeping the stale pose drew it about twice its size, or off screen at near cameras. The Al Bhed's guns, whose bones are never posed, were drawn only in part the same way. A zero element (the game hides that part) shrinks to a point at its place.

**Mirrored and collapsed bones** (lanes B191, B203). Between two game updates FFXU blends each bone's place, size and turn
through one shared helper (`PoseBlend` in `Runtime/PoseJobs.cs`, used by `NativePose.Interpolate`,
`StateView3D.Pose.Interpolate`, `RetargetJob.Blend`, `RetargetState.ElementFrame`, `RetargetRigView`, and
`ReserveIdle.Clip.Sample`). A bone the game turns into its mirror image between two updates (its matrix's determinant
changes sign: the Ipiria's tongue bones, elements 107-110 of m023, several times a second in its idle) has no blend that
keeps its size: a size lerp from +s to -s passes through 0 and collapses vertices onto a point for a frame. Likewise, a
bone whose game matrix collapses to near zero (`|det| <= 1e-6` or sheared flat `|det| < 1e-4 * |x||y||z|`) is substituted
with `HiddenScale` when degenerate and marked snap-only along with its descendants (`NativePose.SnapOnly`,
`StateView3D.Pose.Snap`, `RetargetElement.Snap`), so parent and child snap together at `t < 0.5 ? a : b` instead of
exploding by the parent's inverse `HiddenScale`. Bones of one solid hand blend as before.

**Hidden parts.** The game hides a character's model parts with each model's hide flag (`Ch_ModelSetHide`: Rikku's face with goggles after Klikk, `Native_7080_ChrSetAltParts`, and any part with `Native_5054_ChrSetPartHide`). The state API's snapshot has no such flag, so the native core reads it for the drawn update (`ffxu_hidden_parts`, `native/include/ffx_unity_parts.h`). `HiddenParts` then cuts away the submeshes of those model ids (the importer's `ffx_model_id`) with a per-submesh `_AlphaThreshold` above any alpha. The pose reports log `hidden models ... (applied ...)` and each part's state (`parts [model on|off bounds]`).

**Goggle lenses** (lane B40). A character material of the game's blended glass variant (`ALPHA_ENABLED` with `SPECULAR_SUGIMOTO`: Rikku's goggle lenses, c041 material 1, and eleven more across the cached models) is drawn as the game's `Transparent` pass draws it: blended (SRC_ALPHA, INV_SRC_ALPHA) with depth write, after the opaque character parts, and still cut at its `AlphaThreshold` (`ClassicMaterials.IsCharacterGlass`, the `FFX_CHAR_GLASS` variant of the character shader). The lens texture's alpha runs 0.51 to 1, so the eyes show through tinted glass; before, the lenses were drawn solid. Every other character material, the other 86 `ALPHA_ENABLED` ones (hair cards among them) included, stays opaque with the alpha test, as gd-ffx draws them, except the cards (next paragraph).

**Character cards** (lane B225). A character material whose mapped pass the game blends (`ALPHA_ENABLED` hair and fringe cards: 1225 materials in 609 models) or draws with alpha-to-coverage and a program that does not read `AlphaThreshold` (110 materials in 22 models, the high-detail hair and head parts among them) is a card (`ClassicMaterials.IsCharacterCard`): drawn blended with its own alpha (`FFX_CHAR_GLASS`), depth written, the pass's culling, cut at the pass's `AlphaThreshold` or, for a coverage pass, at `CoverageFloor` (0.125). Each card of a model gets its own render queue (`CardQueue`, 3020-3099, in model order, under the map's blended band), so cards over cards keep the model's order; the lenses are left out of it and stay as "Goggle lenses" says (queue 3100, off the shadows). Cards cast and receive the real-time shadow with their body, as while they were drawn opaque (B225 review: without the caster the 142 models made of cards only lost their shadow on the ground), and take no SSAO (they draw in the transparent band), except the party's hair (lane B227): the material of a hair submesh loses its caster and keeps taking the shadow, because a hair card's shadow fell on the hair under it. Where another submesh of the model (on the same or another renderer, lane B230) draws with that material too
(standard Tidus, Auron and Lulu) the hair slots draw with an asset-owned copy that has no caster (`ClassicLibrary.Asset.StopHairCasting`,
returned by `Asset.MaterialsOf` so texture animations drive it too). Displaced hair cards on swapped high-detail models
(Wakka `c105`, Rikku `c107`) stop casting too while opaque displaced parts keep casting. The opaque head under the hair still casts, so the shadow on the ground keeps head and body. `--shadows-hair-casts` (dev builds) lets hair cast as before, for before-and-after pictures. A `MASK` material whose pass neither cuts nor covers keeps the cut (55: their textures hold transparent texels, so the pass data cannot be whole there); maps keep their rule. The model close-up viewer (`--selftest-model-closeups`) draws from its own materials and does not show the difference. Reached in the field and in battle: the pose check's dump (`--selftest-pose --pose-closeup=<model>`, line `ffx pose: close-up materials`) and the
portrait check's dump (`ffx portraits: materials`) list every card `b=5/10 ... GLASS` with its queue; the pose check's line also marks the close-up model's hair slots
`HAIR no cast` (lane B227), and that run fails when a hair slot still casts.

**Cards without a core** (lane B459). Lane B336 draws a blended card in two passes: an opaque core (`FFXU_CardCore`, queue 2450, depth written, texels at alpha × `MaterialColour.a` ≥ `CardCoreCut` 0.9) and a fringe with no depth write. A card whose core is under `CardCoreMinShare` (1 %) of the texels its cut leaves (`ClassicMaterials.HasCardCore`, from the decoded texture's alpha histogram, `ClassicMaterials.AlphasOf`, made once on the decode worker) would draw nearly all of itself as fringe, and every later blended draw would paint over it: the map's blended sheets, the game's water at 3790/3800 and FFXU's Remastered water. Such a card keeps the game's own single pass instead: blended, depth written, core pass off, in its `CardQueue` slot. Census over 857 character models: 12 of 1,310 two-pass cards (1,221 blended, 89 coverage): 6 with no core texel (the airship map's route arrow `f176`, `s022` materials 0/4/5/6, `w075`) and 6 with a token core of 0.03 % at most (`w074`, `w092`, `m020` materials 0/2/3/4); the smallest real cores are 2.3 % (`m016`, `m232`, `m241`). Their shadow casting does not change: an enabled core pass already counted as a depth write (`ShadowSettings.Material`).

## Turn-bar avatars

Each battler in the turn-order bar is its own model drawn live into a disc (`BattlePortraits`). The party are framed on
their head bones. Every fiend and aeon gets one of four framing modes (lane B37, `PortraitFraming`), decided once per
model and logged as `ffx portraits: chr mNNN framed MODE (by shape|by model; ...)`:

- **humanoid**: head and shoulders, for a body taller than it is long with its head on top (Qactuar, Sinspawn Echuilles).
- **quadruped**: the head and the front of the body, seen from the side and a little in front, for a long body with its
  head towards one end (Dingo, Melusine, Kusariqqu, Condor).
- **midpoint**: the middle 80% of the body each way, for round or odd bodies (Larva, flans, Aerouge, Buer, Lord Ochu,
  Geosgaeno, Sinspawn Geneaux); a head point on the body (a flan's face) stays in the picture.
- **frame-all**: all of it, for bodies whose drawn parts fill little of their box (the elementals' orbs), and for a tall
  curve whose head point is its tip (Geneaux's tentacles).

Shape decides from about 190 of the model's own vertices, posed each frame: height against length, where the game's head
point lies along the body and up it, and how much of the body's box its parts fill. A short table by model id
(`PortraitFraming.ByModel`) names the owner's two: the Larva (m209, midpoint) and the Gold Element (m080, frame-all). The
picture is then fit to the mode's part of the posed body as the portrait camera sees it, so it is centred on it. Every
avatar, the party's and the aeons' included, has a light outline against its flat backdrop built from draw coverage in
the canvas alpha channel (lane B87, `PortraitOutlineMask`, no colour key). Party slots render at 2× the large slot size
with a 128 px floor into a 4× MSAA `R16G16B16A16_SFloat` canvas and box-downsample for small rows so thin sub-pixel parts
(such as Lulu's hair pins) stay outlined on every frame; fiends render at 2× their slot size on the same mask.

**Parts pictured by their body** (lane B191). A monster bound to another battler's actor (`Actor.Parent`,
`MsBindChrToChr`) whose own drawn box is under 5 % of that body's (`BattlePortraits.PicturedByBody`) is only an anchor:
Sinspawn Gui's head (m160, a 0.5-unit box on the 186-unit m117 whose face it stands for). Its avatar draws the body's
model, centred on the part's place (the game's head point, else the anchor's own box) at 22 % of the body's size
(`PartFrame`), logged as `framed part of its body`. A real separate part (the Gui's arms, m161, half the body's size)
keeps its own model. Parts that never take a turn (the arms) have no turn-bar row and no avatar; the portrait check
lists them as `not in the turn bar`, and so does any battler in the game's turn order but not in the bar's rows yet
(Tanker at the first window). Only a battler with a row and no picture fails it.

`--selftest-portraits --devsave=N --battle=F,G,N [--portrait-large] [--portrait-shots=DIR]` starts that battle, waits for
every avatar, and saves each one as the bar shows it (`DIR/F-G-N-INDEX-NAME.png`), the avatar texture and the screen.
It logs each slot's framing (`framed MODE`, the body's box and where the head point is in it) and how the model fills
its disc: the share, by quarter, where the filled pixels' middle is (in radii from the centre) and how far they span.
Developer save 51 with `--battle=34,0,0` is the owner's Thunder Plains picture (the Larva and the Gold Element); `34,0,1`
to `34,0,7` hold Melusine, Kusariqqu, Aerouge, Buer and Qactuars. For comparing:

- `--portrait-mode=humanoid|quadruped|midpoint|frame-all` frames every fiend and aeon in one mode;
- `--portrait-mode=legacy` keeps lane B28's framing (face part, else head point);
- `--no-party-outline` outlines the fiends only, and `--no-portrait-outline` nobody;
- `--portrait-frames=N [--portrait-actor=NAME]` captures N consecutive idle frames of one avatar (post-outline PNG and
  linear pre-outline canvas dump) to check temporal stability;
- `--portrait-cost=SECONDS` measures per-frame work (main, render thread, GPU) with avatars off, no-outline, and on;
- `--portrait-until=NAME` (lane B402) waits until a battler whose name contains NAME is in the turn bar with its
  picture ready (one who joins later, the Mimic); the party attacks its first target meanwhile. The run times out
  (`--selftest-timeout`, 150 s) in phase 1 if NAME never joins;
- `--no-portrait-crop` (lane B402) leaves out the crop to the drawn pixels and the dark fiend's extra light, for
  before pictures. Without it each fiend's read-back logs `battler N's drawn pixels ... crop ..., light xL`: the
  drawn share and box (in disc radii), `at the edge` when the box touches the slot's edge (no crop then), and the
  crop and light chosen.

## Character outfits

Settings › Graphics › Character models (lanes B302, B439, `Runtime/Look/ModelDetail/README.md`): Yuna is
FFX / FFX-2 / Wedding dress, Rikku FFX / FFX-2. `--yuna-outfit=ffx|x2|wedding` (alias `--x2-yuna=...`; a bare
`--x2-yuna` means FFX-2) and `--x2-rikku[=on|off]` pick them for a run and lock the row; `--no-x2-data` acts as if
`FFX2_Data.vbf` were missing (the FFX-2 buttons grey out; the wedding dress is FFX data and stays).

## Ragdoll check

KO'd fighters fall as ragdolls in the Remastered look (lane R5, `Runtime/Battle/Ragdolls/README.md`). The setting is "KO'd fighters: Ragdoll / Classic" on the Game page; `--ragdolls=on|off` overrides it for a run, and `--look=classic` always keeps the game's own behaviour.

`--selftest-ragdolls` checks it in battle 34 with Yuna, Tidus and Wakka, on the test box only:

```sh
tools/xleft.sh run --headless --timeout 300 -- --devsave=12 --language=en --assume-focus --selftest-ragdolls \
  --battle=34,0,0 --party=01000405ff020306 --ragdoll-shots=r5
tools/xleft.sh fetch <stamp>/data/r5
```

- **The KO is drawing-only.** FFXU draws Tidus as KO'd; the game's Tidus is not KO'd and fights on. The check never writes to the game. It drives the battle as a player would: the menus and the game's own boosters.
- **Steps:** the fall, where it checks that the body rests on the floor inside the arena and each weapon stays in its hand. Then ragdolls off and on again while the body lies. For the fall that follows, the first fall's last weapon is treated as hidden by the game until the revive (drawing only; `--ragdoll-no-hidden-weapon` turns that off), so the revive takes it up on the way back. Then Yuna summons Valefor: the body must stay put and be pushed when Valefor lands. Then Valefor is dismissed and the party comes back. Then the revive: the body gets up where it lies and runs back. The weapons' switch to the game's pose of their parts and the hand-back's jump are measured, each weapon on its own; a weapon the game never shows on the way back must stay in the hand to the end (the game hides it at the hand-back); the hidden weapon must have followed the body and been judged at the hand-back; and the hand-back must come before Tidus's next command. Last, the battle goes on to its end with the boosters.
- Once a second it logs the game's state (`game update ... time ... battlers ... order ... the game's positions`): the update, the game's clock, HP, CTB, the turn order and the game's positions. The switch checks compare the game's clock over 2 s before and after each switch. The update number is no measure of pace: on the real clock the game runs 10 to 30 updates a second at a steady 1.0 game-seconds a second. Each check prints `check ok:` or `check FAILED:`, and the run ends with `PASS` or `FAIL`.
- `--ragdoll-clip=DIR` saves every drawn frame of the fall, the switch, the aeon's landing and the way back as JPEGs. The frame rate is capped at 60, so there is one picture per 16.7 ms of game time. Each frame's game time is in `DIR/frames.csv`; its first line says whether the rows were read bottom first (Vulkan: flip them). Encode a clip with `ffmpeg -framerate 60`.
- `--ragdoll-cost=S` KOs all three fighters in the drawing instead. At 60 fps, where a frame carries one physics step, it measures the ragdolls' own time a frame and what they allocate. It splits that time into `Physics.Simulate`, the pushers and bounds, and the rest, first while the bodies fall and come to rest, then while they lie. The check fails at 0.4 ms or more (the brief's 0.3 ms budget; the owner accepted 0.316 ms as measured on 2026-12-04; under water it was 0.7 ms from B462 to B488, and is 0.4 again). It also logs the slowest frame and the first KO's first two physics steps: the session's first takes about 3 ms, a known one-off. Then, uncapped, it measures the frame time over S seconds with ragdolls on and S with them off. Use it on a GPU run. On x-left, `--size 1920x1080` alone gives a 1861×1024 window, so add Unity's own arguments: `tools/xleft.sh run --timeout 150 --size 1920x1080 -- -screen-width 1920 -screen-height 1080 -screen-fullscreen 1 ...`. The run's log gives the window's real size.
- `--ragdoll-census[=low]` (lane B345) KOs each of the party's fighters in the battle in turn, in the drawing only. With `=low` each is first brought under half its HP by the party's own Attacks (on the lowered fighter's own turn it hits the healthiest other party fighter instead, and a fiend only when none stands), smallest HP first, and measured at once, so its fall starts from the game's low-HP pose (a `census-bN-low-hp` picture); one the game KOs first is skipped and logged, and the run fails if fewer than half are measured. For each fall it takes 5 pictures 0.5 s apart from 0.1 s (`--ragdoll-shots=DIR`), waits for the body to rest (3 s; under water the drift's 9 s plus 1), then logs one `census:` line (how far the most bent joint is past its own limits about the rest pose, `RagdollRig.Over`: its twist about the joint's axis against the twist limit and the swing left against the swing limit; trunk, mean and most bend; spread; hips above the floor; lowest point; inside the arena; in the camera's view) and a "rest" picture, then revives it. It fails a rig made without the rest pose (it can't be judged) and a body still curled (a joint 10° or more past its limits); under water, one touching the floor, above 1.6 body sizes, out of view or out of the arena; in air, one not on the floor. With `--ragdoll-rest=fall` (the joints about the fall pose, as before B345) it only measures. `--ragdoll-medium=air|water` forces the medium (otherwise the battle's own underwater flag chooses it). Underwater battles: devsave 7 with `--battle=67,0,0` (mtgz07_a, Wakka's trial), and the others in `Look/Underwater/README.md`. Low HP with Rikku: `--devsave=58 --battle=8,0,0 --party=06010500020304ff` (Rikku, Yuna, Lulu; add `--x2-rikku --x2-yuna` on x-boss, which has the FFX-2 data). `--ragdoll-afloat` (lane B462) holds each census body 11 s after its rest line before the revive: under water it sways in the current with its eyes shut, and at 3 s the camera goes to Free and at 6.5 s back to Game (the overlay must not ease across either switch); with `--ragdoll-clip=DIR` the hold is recorded as `afloat-bN`. The `--ragdoll-cost` lines also give the drift's own time a frame (the floating bodies' current, tether and waves; mean and p99), part of the ragdolls' time. `--ragdoll-closeup` (B462 review) takes face stills from in front, about 0.6 m out at eye height, to check the KO eyes (lids shut, or the closed-eye frame): before each census fighter falls, five of it standing 0.1 s apart (`face-bN-alive-1..5`: eyes open, or a blink in one), and after its rest picture three of its KO'd body 0.5 s apart (`face-bN-ko-1..3`: shut in all three). Each still has a log line with the fighter's HP, the drawing-only KO bit, how far its lid bones are closed (and the KO part of that) and whether the closed-eye frame is drawn.
- Lane B425: each census line also gives the lowest part and the highest part's bottom above the floor under them,
  whether the body sleeps, how often it was woken off the floor, whether every part is in the drawn frame, and the
  KO framing's state (`back`, `wider`, what it needs, frames adjusted). In air the census also fails a body lying
  with a part held up: lowest part more than 3% of its size (+0.25) above the floor, or any part's bottom more than
  35%. `--ragdoll-shove=N` throws each drawing-only KO sideways along the camera's right (N body sizes a second), so
  it lands out of the shot and the framing can be seen keeping it in view (`--ko-framing=off` to compare).
- Lane B441: the KO framing keeps a lying body a modest margin inside the frame and clear of the command menu: an
  eighth of the body's own size (`KoFraming.MarginFor`: 2.25 units for a fighter of the usual 18), taken from the
  bodies' real bounds. Before it was 8 % of the frame at every edge (lane B425), with at most three body sizes of
  step back and then a wider shot. In the shot the tests take for the owner's (18.2 degrees, about 188 units to the
  party, a fighter of the usual 18) that was 8.6 units across the view's sides and 4.8 above its bottom, and the
  rule went the whole 54 units back and widened the view by 6 to 24 %, which left a body beside the command menu
  12 to 14 units clear of it. For the same bodies the rule now steps back 16 to 38 units, unwidened, and leaves
  them 2.25 units clear (`KoFramingMarginTests` keeps a copy of the old rule for that comparison). A `census:`
  line's KO framing state (its `back`, `wider` and what it needs) tells how far the camera went for it.
- `--selftest-aeon-ko=body` (lanes B502, B519) KOs a party member for real (the party's own Attack aimed at it; `--aeon-ko-body-victim=N`, default the first that is not Yuna; `--aeon-ko-body-two` KOs a second member that is not Yuna too, and checks that both bodies stay drawn and opaque through the aeon, both lie with their actors when the party is back, and the second still lies after the first is revived (Yuna cures herself on her turns under 60% while the two go down; run it on a stage whose formation places all three, such as `--battle=34,0,0`: on 9,1,0 the third member `--party` adds has no place and stands at the origin); `--aeon-ko-body-place=X,Z` then carries the settled body, lying, to that ground point, for a run that must cross Yuna's summon run: no stage's formation puts a body on it), heals Yuna, summons, lets the aeon Attack until a hit while it is out pushes the body, dismisses it, waits for the party, then revives the body with Item › Phoenix Down. It checks: the lying body drawn at full opacity on every frame from the summon to the revive (frames counted; the game's own hiding or fading of the fighter is counted beside it), a runner's kick, the aeon's landing push, a hit's push while the aeon is out, the body still with its actor after the party is back and where the aeon fight left it, and the revive getting up from there. Each check logs `check ok:` or `check FAILED:`; the run ends with `PASS` or `FAIL`. Stills go to `--aeon-ko-shots=DIR` (`aeon-ko-body-1-ko` to `-9-up`). `--aeon-ko-clip=DIR` keeps every frame from the summon to the revive as JPEGs at 60 fps (`DIR/frames.csv`, `ffmpeg -framerate 60`). `--aeon-ko-cost` logs the frames while the aeon is out: main-thread work less its waits for present, render thread, GPU (mean, p95, p99) and the ragdolls' own time and physics steps. `--aeon-ko-f7` switches to Classic and back while the aeon is out (the bodies go, then fall again). `--ragdoll-aeon=before` runs the ragdolls as before B519 (red run and cost baseline). Example: `--devsave=12 --battle=9,1,0 --party=01000405ff020306 --selftest-aeon-ko=body --aeon-ko-body-place=-11.7,-90 --aeon-ko-shots=b519` (on 9,1,0 Yuna runs from (-20, -120) to about (-4, -64)) (a water stage; `--battle=34,0,0` is Omega's dry one).
- Lane B488, `--ragdoll-afloat`'s hold in numbers: every 0.25 s it logs where the body's hips are drawn and how far
  they are turned from the start (`afloat trace <model> battler N: <s> s hips (x, y, z) turned <deg>° ..., asleep and
  swaying` or `simulated`, then what kept a simulated body so: still settling, its joints' limits easing, a wave coming
  for it, or a pusher's capsules within reach of its), a still every 2 s from 1 s (`afloat-bN-01s` to `afloat-bN-09s`,
  then `afloat-bN-end`), and at the end one `afloat` line: the sway's size (the hips' way about their mean, level, rms,
  in units and in body sizes), the farthest they are from where the hold began, their mean turn rate, for how much of
  the hold the body was asleep and swaying, and of the rest what kept it simulated. `--ragdoll-sway=sim` keeps a settled
  underwater body awake and simulated, as before B488, only to compare:
  run the census with and without it and set the two `afloat` lines side by side (the sway's size is the same within 20%).
  Every 2 s an `afloat joints <model> battler N` line gives the root's turn in each joint it has with a child of its
  own (swing and twist from the rest pose against the joint's limits), as drawn and as the bodies are. Under
  `--ragdoll-sway=sim` the census also keeps, beside each simulated body, three sways it would be drawn by had it fallen
  asleep (by the share its own inertia gives, at 0.28 and at 0.6): every 0.25 s an `afloat shadow <model> battler N:
  <s> s` line gives the root's turn from the step the body would have slept, simulated and drawn at each share, and at
  the end one `afloat shadow <model> battler N: over N samples` line gives, for each share, the mean and most degrees
  between the drawn root and the simulated one, where each ends, and the hips' sway and greatest distance beside the
  simulated body's. Judge a drawn sway by these, in one run: two runs settle into different poses, so their `afloat`
  lines differ by a few degrees before any change.
  Under water a body now sleeps where it floats once it has been about its rest height for a second and nothing reaches
  it, and is drawn swaying in the current (`Runtime/Battle/Ragdolls/README.md`); with every body asleep no physics step
  is made. The `--ragdoll-cost` lines say for how many of the floating bodies' steps each was asleep and swaying, and of
  the rest what kept each simulated.
- `--ragdoll-verify` (lane B278) checks every ragdoll body, capsule, joint and the floor before each physics step and logs the first bad value with its owner (`ffx ragdolls: verify: <model>#<slot> body <n> (bone <name>): at (NaN, ...)`, at most 24 a session). Off, it costs nothing. The guard itself (`RagdollGuard`) is always on: a rig PhysX can't take is dropped and the fighter keeps the game's own pose (`ffx ragdolls: ... left to the game's own pose`). `--ragdoll-guard=off` turns it off, only to reproduce a crash with `--ragdoll-verify`.

## Shadows check

Real-time shadows in the Remastered look (lane R7, `unity/FFXUnity/Assets/FFXU/Runtime/Look/Shadows/README.md`). The setting is "Shadows: Off / Low / High" on the Graphics page; `--shadows=off|low|high` overrides it for a run, and `--look=classic` always draws none.

`--selftest-shadows --devsave=N --assume-focus` holds the game in each room and takes pictures with Off, Low and High at the same update (`shadow-shots/<room>-off|low|high.png` in the data folder), logs the room's light (`ffx selftest shadows: <room> ...: travel ... elevation ... strength ...`), and fails when a room with a strength above 0.05 changes fewer than 200 pixels. `--shadow-rooms=MAP,...` walks on to those map numbers (the room check's walker) and repeats there. `--shadow-walk=S` holds the forward key for S seconds in Third person with the view orbiting, every frame kept as a JPEG at a 60 fps cap (`shadow-shots/walk-<room>/`). `--shadow-cost=S` measures S seconds each of Off, Low, High and Off again, uncapped and held (`ffx shadows: cost` lines, `shadow-shots/cost.txt`): use it on an `--exclusive` GPU run.

`--selftest-underwater --devsave=7 --assume-focus` (lanes R8, B93) checks the underwater look in Besaid's fight: the game's overlay left out (by its id or found by kind), the look at strength, the clock steady; `--underwater=off` and `--look=classic` expect the game's overlay instead (`--underwater-expect=off`). `--battle=F,G,N` starts another fight (Echuilles: dev save 12, `--battle=9,1,0`). `--underwater-dry=MAP` warps to that room and passes only if it stays dry (Kilika's tavern and inn: `--devsave=13 --underwater-dry=151` or `152`). `--underwater-cost=S` measures Off, R8, Clear and Atmospheric for S seconds each (an `--exclusive` run). `--underwater-preset=r8|clear|atmospheric` draws that preset whatever the setting; `--underwater-probe` logs the screen layers and the water bits. Lane B381: `--underwater-census=DIR --underwater-census-rooms=SAVE:MAP[@X/Z][+swim],... [--underwater-census-looks=rem,cla]` measures, per room and look, what the look drew (and how much of the view above the surface) and whether anything over the screen flashes (`rooms.tsv`, a frame log and a 16x9 brightness grid a frame; MAP may be a room code such as `lchb05`); `--underwater-gate=off` draws the look without the surface gate. More in `Assets/FFXU/Runtime/Look/Underwater/README.md`.

`--selftest-water --look=remastered --assume-focus` (lane R11) checks the Remastered water in the room the save opens (or `--loadpack=` a save): the room's water and mirror plane are found; Classic leaves the game's material as it was; Clear turns on the clear-water keyword; Clear with reflections draws the mirror on every frame at ×1, ×2 and ×4 and keeps the game's own mirrored land drawn under it (lane B296; `--water-hide-baked` hides it as before); F7 gives everything back. `--water-shots=DIR` keeps a still per option (Classic, Clear, clearer, planar High/Low, screen-space), `--water-clip=S` adds S seconds of 60 fps frames, `--water-cost=S` measures each option (an `--exclusive` run), `--water-warp=MAP` jumps to another room first, by map number or room code (Luca's harbour: `--devsave=7 --water-warp=lchb02`; Kilika Port: `--devsave=7 --water-warp=ptkl01` — note `--devsave=71` loads `bvyt04`, not Kilika) and `--water-cam=fx,fy,fz,ax,ay,az` places the camera (several, separated by `;`). It also fails when Classic looks different after the mirror drew than before it (a picture taken while no mirror had ever been drawn, compared block by block at one held moment). Run flags: `--water=classic|clear|reflections`, `--water-quality=low|high`, `--water-reflect=planar|ssr`, `--water-clarity=default|clearer`, `--water-debug=floor|reflection`, `--water-f0=F`. More in `Assets/FFXU/Runtime/Look/Water/README.md`.

`--shadows-classic-map-only` (dev builds) counts only `FFXU/Classic/Map` materials as map casters, as before lane
B65, so a planted room's props drop out after Shadows Off then On (`bsvr00`: 6 casters instead of 21). It exists
for before-and-after pictures.

`--shadows-legacy-plants` (dev builds) keeps the pre-B401 plant rule: cut grass and leaf cards drawn blended don't
receive the room's shadow, the foliage copies of them don't cast, and plants inside room-sized parts aren't drawn
into the shadow map. It exists for before-and-after pictures (Calm Lands `nagi00`).
`--shadows-sun=DEG` (dev builds) holds the shadow light at that elevation (5-85°, the room's bearing kept), for
pictures with the sun low and high.

## Opening campfire check

`--selftest-intro-fire=DIR` (dev builds) starts a New Game, waits for the opening campfire and keeps four pictures
(black credits, halfway fade, fire off, fire on). With `--intro-fire-bench=FILE` it then measures the fire off, on
and off again (`--intro-bench-seconds=S` a phase, uncapped; use `--exclusive`): main-thread work minus waits, the
render thread and the GPU (mean/p95/p99), as `ffxu intro-fire bench` log lines and JSON. `--intro-bench-reaches=56,30`
measures the fire on once per firelight reach (lane B65; 56 is the old pass, 30 the default). `--fire-light-reach=N`
sets the campfire's reach for a whole run.

`--selftest-intro-skip-hint` (lane B323, `Runtime/SelfTests/IntroSkipHintSelfTest.cs`): with `--skip-intro=off --language=en --assume-focus [--intro-hint-wait-campfire] [--intro-hint-ui-scale=PCT] [--intro-hint-shot-dir=DIR]` tests the cold-start intro (`0x15c`/`0x15d`), verifies the bottom-right hint is hidden until a non-skip press, shows the live keyboard (`B`) and pad (`Menu`) badges, refreshes without stacking, and skips cleanly to the idle Title menu with zero leaked input; with `--devsave=7 --language=en --assume-focus` triggers Game Over (`SavesTestHook(1)` / `AtelJumpGameOver`) and verifies the same flow on the re-entered intro; with `--intro-hint-fmv --devsave=22 --language=en --assume-focus [--intro-hint-ui-scale=PCT] [--intro-hint-shot-dir=DIR]` tests the FMV phase (keyboard badge `End`, mouse-click suffix with `Skip FMV` visible bottom-left, and pad Start skip).

`--selftest-torch-bob=DIR` (dev builds, lane B97) logs per-frame Remastered fire bases and raw capture bounds across
game speeds (`--torch-bob-speeds=1,2,4`, `--torch-bob-always1x=both|on|off`, `--torch-bob-frames=N`,
`--torch-bob-map=M,E`, `--torch-bob-campfire`) to `DIR/frames.jsonl` and `DIR/summary.txt`. Add `--torch-bob-clip` to
save 60 fps JPEGs per speed under `DIR/clip-<phase>/` for `ffmpeg -framerate 60`.
Lane B178, battle weapon fire: with `--battle=F,G,N`, `--party=HEX16` sets the party, `--give-firestrike=CHR[,CHR]`
(save indices: 0 Tidus, 2 Auron, 5 Lulu; self-checks only, also under `--selftest-overdrive`) puts Firestrike on their
equipped weapons, and `--torch-bob-weapon-shots=N` (`--torch-bob-weapon-gap=S`, `--torch-bob-attack` to confirm each
turn's Attack) pauses N times and writes `DIR/weapon-census.txt` (the game's weapon-fire draws by owner with drawn and
unset vertices, every held weapon and whether it is shown, each Remastered flame base and its distance outside the
weapon) and `DIR/shot-NN-remastered.png` / `shot-NN-classic.png` of the same held frame. `--weapon-fire=blade,gear`,
`blade`, `gear`, `none` or `classic` picks which weapon kinds get the Remastered flame (default all).
Lane B291 adds a second grant of the same kind: `ffxu_selfcheck_give_capture` (C# `SelfCheckGiveCapture`) puts
Capture (0x807a) on characters' equipped weapons the same way, refused unless `--selftest-capture-helper` runs (its
`--give-capture=CHR[,CHR]`, below). Both grants write only the save's ability words, so the game itself applies them.
Lane B253: `--blade-fire-style=sheet|plumes` picks how a blade burns: `sheet` (the default) is one fire along the whole
blade, rising from its edge and trailing the swing; `plumes` is lane B178's row of up to 4 upright plumes. A sheet's census
line adds `sheet half=` (world units from its middle to each end) and `lean=` (the tops' trail), and its
`outside-weapon=` is the worst of its middle and both ends.
`--torch-bob-weapon-cost=S` then measures S seconds each of weapon fire off, on, off, on in the running battle
(VSync off; attacks go on with `--torch-bob-attack`): main-thread work less present waits, render thread and GPU
(mean/p50/p95/p99), as `cost weapon-fire=` lines in the census and the log.
Lane B276: a weapon flame sits on the weapon's own mesh as drawn (a blade's sheet along the mesh's long axis, gear's plume
on its centre; the game's sprites give only how far along the blade the fire runs) and its trail runs on game time, the
same at every speed and frame rate. `--weapon-flame-legacy` keeps B253's sprite-measured place and frame-clock trail
(for before clips). `--torch-bob-weapon-track=N` films it: N frames at each of `--torch-bob-speeds` (default 1,1.5,2;
attacking with `--torch-bob-attack`, 60 fps JPEGs with `--torch-bob-clip` under `DIR/clip-weapon-xS/`), writing
`DIR/weapon-track.jsonl` (per frame and weapon: the drawn grip and tip, the flame's ends, lean and height, each end's
distance from the blade in units and pixels, the blade's and flame's speeds) and a per-speed summary
`DIR/weapon-track.txt`. `--torch-bob-weapon-live` then checks it live: F7 to Classic and back (the flame is back on
the blade within 2 frames) and a won battle re-entered (no lean carried in), writing `DIR/weapon-live.txt`.

**Fires by source (lane B110).** Remastered replaces each live field-program fire one for one: the plug-in reads the
room's field-program table (`g_FpData`, `ffxu_fx_fp_entries`) and `Look/Fire/FireCatalogue.cs` lists the fire programs
(room key, program index, fire type; one recipe per type). A room missing from the catalogue keeps the game's fires.
`--selftest-fire-census=DIR` (dev builds) visits rooms (`--fire-census-saves=18,17`, `--fire-census-warps=SAVE:MAP[:ENTRANCE],...`),
stands in the Game camera, pans in Third person and writes `DIR/census.tsv` (expected fires by type, drawn, doubled,
missing, distance from the game's own draws, set-ups per fire, VFX-cull bypasses, the room's water and underwater
plants); `--fire-census-legacy` runs the old look-based detection for a before picture, `--fire-census-shot=MAP,...`
keeps pictures, `--fire-census-dwell|pan|return=S` sets the phases. Candle rules (`FireRule.OneFirePerEntry`) keep one fire per field-program entry: the stacked-entry merge (same program within 3 u,
`FireCatalogue.StacksWith`) is for mirrored halves of one big fire only (lane B224: guad06's three-wick candelabra). In Third, First and Free person the game's own
effect culling against its camera is bypassed (`native/ffx-unity-core/src/vfx_cull.rs`); `--no-vfx-cull-bypass` keeps
it for A/B runs, and `--torch-bob-vfx-cull-check` / `--torch-bob-vfx-cost=S` measure it.

**What each fire shows on screen (lane B136).** Remastered fire strength comes from what the game's fire draws, not
from its vertex colours. `Look/Fire/FireScreenProbe.cs` renders each catalogued fire's own Classic draws, with the
game's materials, into a 48 px tile, once over black (the light it adds) and once over grey (opacity, darkening, grey
smoke), and reads both back without waiting (`AsyncGPUReadback`). Each fire gets six probes once its slot settles, at
most one batch of two fires per frame and one batch in flight; the medians lock for the visit (log line
`ffxu fire-screen:` gives the frames). `FireCatalogue.ApplyStrengthRule` is one rule over these numbers; smoke is
added only where the game's fire darkens or shows grey. `--no-fire-screen` turns the probe off (the vertex rule then),
`--fire-rule=b131` keeps B131's rule (with its faint-wisp smoke guess) for before/after runs from one build, and
`--fire-hue=game` tints Remastered flames toward the hue the game's fire shows (orange stays the default,
OWNER-CHECKS 127). The census adds a screen comparison (off with `--fire-census-no-screen`): from one paused frame it
grabs Remastered, Remastered firelight only, the bare room twice (pixels that move on their own are left out) and
Classic, and writes `DIR/fire-screen.tsv`: per fire, the probe numbers (`pr_*`), Classic (`cl_*`) and Remastered
(`rm_*`) added light mean / 95th percentile, coverage, hue and saturation in the fire's box, and the rule's outputs.
Classic is compared with the bare room, Remastered with its firelight-only picture, so lit ground is not counted as
flame. `--fire-census-shot-levels=klyt05,...` keeps `screen-map*-{classic,remastered,nofire}.png` per room.

**Field pyreflies (lane B197).** `--selftest-field-pyreflies=DIR` (dev builds) loads each room of
`--fp-rooms=SAVE[:MAP[:ENTRANCE]],...` (default `47:105`, genk01's cutscene), dwells `--fp-dwell=S` (6) at
`--fp-speed=X`, then pauses and writes `DIR/census.tsv` (each pyrefly-art draw: program, kind, texture and folder,
quads, hidden or not), `DIR/rooms.tsv` (cards, flies, cards left to the game, draws hidden) and `DIR/groups.tsv`
(per-key head spread over the dwell updates for `PyreflyCardTracker.ScatteredHeads`), with
`<label>-<map>-remastered.png` and `-classic.png` from the same paused frame. `--fp-clip=N` keeps N 60 fps frames of each
room in the look being run (`--pyreflies=classic` for the game's) under `DIR/clip-<label>-<look>/`, and
`--fp-clip-both` adds N more frames of the game's own cards with the same camera; `--fp-cost=S` measures the first room Classic / Remastered / Classic again
(main-thread work, render thread, GPU: mean and p95) into `DIR/cost.txt`; `--fp-cam=fx,fy,fz,ax,ay,az[,fov]` holds a
free camera (`--fp-cam=auto` aims one at the densest group of cards for the clip and the pictures and logs it as a fixed `--fp-cam` for the other look). It fails when a draw that is not pyrefly art is hidden, when cards have no flies, or when a fly is more
than 0.75 units from its card.
`--fp-jobs-ab` (lane B202) builds the held frame's PyreSmoke mesh both ways, the managed reference and the Burst jobs,
keeps `<label>-<map>-managed.png` and `-jobs.png`, logs the largest attribute difference, the largest move in
pixels and where the nearest fly is on screen, and fails when the meshes' counts or indices differ, an attribute
differs by more than 0.02 or a vertex moves more than half a pixel. The same A/B runs in a death burst
(`--selftest-fx-pyreflies --fx-jobs-ab --shot-dir=DIR`: `<effect><tag>-ab-managed.png` and `-jobs.png`) and in the
opening (`--intro-pyrefly-bench=FILE --intro-jobs-ab`: pauses one second after the start frame, keeps
`opening-ab-managed.png` and `-jobs.png` next to FILE).

**Pyrefly census (lane B581).** `--selftest-pyre-census=OUT.tsv --pyre-census-battles=SAVE:F,G,N;SAVE:F,G,N;...`
(dev builds, `PyreCensusSelfTest`) loads each developer save, starts the battle, waits for the monsters' models and
4 s more, then samples every monster's posed body as a death would (`BodySampler`) and writes one TSV row per monster:
battle, slot, model, points, bulk radius, AABB radius, flies before B581 (the 64 cap) and after. It harms no one, so a
boss that ends in a cutscene is measured too. A battle that cannot be reached is a row with its reason
(`devsave_refused`, `battle_timeout`, ...). Passes when at least one body was measured; log lines `ffx pyre-census:`.

**Farplane probe (lanes B249, B262).** `--farplane-probe=DIR` (dev builds) waits for the room of a `--loadpack` or
`--devsave` save with the player's control (optionally warping first with `--farplane-warp=MAP[:ENT]`, dwelling with
`--farplane-dwell=S`, or proceeding without control via `--farplane-no-control`), or with
`--farplane-event=ik/ikai0101:1000` holds a cutscene at that frame of that event (the game's camera), traces
`--farplane-trace=S` (12) and pauses. `--farplane-cam=fx,fy,fz,ax,ay,az[,fov]` holds a fixed camera standing at `(fx,fy,fz)` and looking at the world point `(ax,ay,az)` (a look-at point, not Euler angles; optional `fov` in degrees, default 30, range 10–120);
`--farplane-walk=x,z` first walks the leader to that place with the game's stick, in the camera's frame (an Anywhere
save loaded with `--loadpack` starts at the room's entrance). `DIR/flies.tsv` has one row per tracked fly per game
update (place, speed, width, light, the nearest drawn actor and its distance, screen position), `DIR/groups.tsv` the
capture's pyrefly draws per key (head quads, trail quads, how far apart the heads are), `DIR/actors.txt` the actors,
the camera and each drawn actor's renderers (on, visible, viewport box, materials with their blend, `_ActorAlpha` and
`_FaderDepthOn`); `DIR/<look>.png` is the held frame, and with FFXU's pyreflies on `DIR/cards.png` the same frame
with the game's own cards.

**Decal flicker probe (lane B503).** `--selftest-decal-flicker=DIR` (dev builds) measures flicker at the Omega Ruins
glyph (report 2026-12-17): a pixel flickers when it moves more than 8/255 in a channel between consecutive frames.
`--flicker-warp=MAP[:ENT]` jumps first (a map number or a room code, e.g. `omeg00`), then one mode runs:
- `--flicker-mode=third` (default): FFXU's own Third camera with its boom pinned on the report's eye
  (`--flicker-eye=x,y,z`, `--flicker-rot=x,y,z` degrees; the defaults are the report's; fov is Third's own, 50°),
  zoom `--flicker-zoom=F` (1). It holds still for 240 frames, pans ±25° twice, and dollies 0.8× to 1.2× twice
  (`--flicker-seconds=S`, 3, per half-sweep). The glyph is a world-space disc at a fixed measured point. Files:
  `DIR/third.tsv` (per frame: near, far, flickering px in the crop, in the disc, and `pose_err`, the drawn camera's
  distance to the orbit the probe posed), `DIR/crops/`, `DIR/stills/third-verify.jpg`.
- `--flicker-mode=owner`: the game camera at the report's eye and rotation with `--flicker-fovy=F` (31) and the
  game's near plane. It must find the cyan glyph and FAILs if it does not. Files: `DIR/identify.tsv`,
  `DIR/glyph.txt`, `DIR/stills/`, `DIR/pulse.tsv` (the glow's fade, Remastered and Classic at ×1 and ×2) and
  `DIR/owner.tsv` (glyph- and overhang-masked counts; `--flicker-pan=F` degrees half-span (3),
  `--flicker-dolly=F` units (2)).
- `--flicker-mode=closeup`: `StateView3D.CloseUp` at exact distances around `--flicker-at=x,y,z`
  (`--flicker-dists=7,15,27`); `DIR/counts.tsv`, `DIR/summary.tsv`.
- `--flicker-mode=boom`: Third at its tightest zoom and First person, each frame's distance to the nearest scenery
  against the near plane; `DIR/booms.tsv`, `DIR/shots/`.
`--flicker-speed=F` (0.25–8, default 1) is the game speed for the clips; what the player ran at goes back after.
Every mode logs one `contrast` line (the same pose with every effect draw held back for one frame; 0 changed pixels
in the whole frame is logged as inconclusive; always-at-×1 parts are not held back). PASS means every clip counted
the frames it asked for and, in third mode, that every frame was drawn from the posed orbit. A FAIL is final, and a
run that counted no clip cannot PASS (`DecalFlickerVerdictTests`). The numbers are the finding.

**Faded characters (lanes B249, B262).** A character the game fades (ActorFader) blends its front surface only: before
the transparent pass its opaque parts draw their depth into a private full-resolution texture (ActorFadeDepth; four
faded characters at once, matching the colour target 1:1 so silhouette edges do not double-blend; the others fade as
before the lane) and its fade clones drop the fragments behind it. `--no-fade-depth` draws them as before the lane.
`--no-far-fly-fade` draws a far field pyrefly as before B249 (its glow held at 13 px with all its light and its cool
near-fly palette instead of warming toward the game's golden-green hue at distance).

**PyreSmoke's build (lane B202).** Every PyreSmoke user (deaths, the opening, field pyreflies) builds its mesh with
Burst jobs (`Effects/Remaster/PyreSmoke.Jobs.cs`). `--pyre-smoke-managed` draws with the managed reference build
instead (before/after costs from one player), and `--pyre-smoke-verify` builds every frame both ways and logs
`ffxu pyre-smoke verify:` every 600 builds (count or index mismatches, vertices off by more than 0.001, the largest
attribute difference); it costs the managed build again, so never measure with it.
`--probe-alloc` (lane B202) makes every `BenchProbe` span also count the bytes the shared `AllocCounter` saw
between its Begin and End; the field self-test's `cost spans` line then shows them per frame after each span's
times (`probe/smoke.build 0.225/0.283 0B`). Off by default, since it reads the counter twice a span.

## Stills from a chosen camera (dev builds)

`--selftest-view-shot=DIR` (lane B552, `Runtime/SelfTests/ViewShotSelfTest.cs`) takes one moment of a room from a
chosen camera in both looks. With `--shot=FILE --hold-shot` it runs at the held update.
`--view-pose=NAME,EX,EY,EZ,TX,TY,TZ[;NAME2,...]` gives free-camera poses (eye and look-at in scene coordinates)
and `--view-fov=F` the free camera's vertical field of view (its own 60 degrees without it). Each pose writes
`NAME-remastered.png` and, when the look can switch, `NAME-classic.png` into DIR. Without `--shot`,
`--view-wait-camera=EX,EY,EZ,RADIUS` (and `--view-wait-seconds=N`, 90 without it) lets the game run until the game
camera is within RADIUS of that point, holds the view there and takes `game-remastered.png` and
`game-classic.png`. With neither it only logs the scene's cameras and takes no picture.

To reach a moment the save does not start in: `--view-jump=MAP,ENTRANCE` (decimal or `0x..`) asks the game to jump
to that map and entrance once the save is in the field and waits for that room (several jumps, one after the other:
`MAP,ENTRANCE;MAP,ENTRANCE`), and
`--view-wait-event=EVENT,FRAME` waits until that event runs at that frame or later (with `--view-wait-camera` both
must hold; alone, only the event). `--view-wait-seconds=N` is 240 after a jump. `--view-pose` may be given with a
wait: the poses are then taken at the held moment, after the game camera's pictures. `--view-draws=FILE` writes the
effects capture's draws at the held moment (texture, flags, depth test, blend, position box) as a tab-separated file,
and `--view-objects=FILE` the room's map objects (drawn, layer, morph, place, material).

To reach a moment a jump does not start, such as a cutscene behind a trigger: `--view-walk=X,Z[;X,Z]` walks the
leader through those field points with the game's stick (each passed within 1.5) once the game gives the player the
control (it waits 20 s for it, and gives up walking after 90 s, `--view-walk-seconds=N`). The walk ends when the last
point is reached or when the game takes the control; with `--view-after=UPDATES` the view is held that many game
updates after the game took the control (0 without), so a cutscene that starts at the trigger is held a chosen time
into it. `--view-walk-keys` holds the arrow keys a keyboard player would hold (eight directions) instead of the
stick: some rooms (the Remiem temple door, lmyt00) do not move the leader for the synthetic stick.
`--view-workers=FILE` writes the event's live script workers at the held moment.
`--view-probe=FILE` measures every flat effect card against the room's own surfaces at a 9 x 9 grid of points on it,
looked at from the camera's side: a positive distance is a surface behind the card (the card is drawn there), a
negative one a surface in front of it (the card is cut there by the depth test). It reads geometry only, so it does
not see what a shader does to the card's depth.
`--view-depth` (dev builds) writes the depth buffer the effects draw into beside each picture, as `NAME-depth.f32`
(32-bit floats, bottom row first on OpenGL) and `NAME-depth.txt` (size, screen, pixel rect, graphics device and
whether the depth is reversed, the projection and view matrices), so that the rasterised depth can be compared with
where the surfaces really are. `--view-depth-cards` adds that the overlays write depth, so the dump shows an
overlay's own depth wherever it is in front of the surface under it; the effect passes write it out after each pass.

## Live look check

F7 (or Settings › Graphics › Look) switches the whole game between the Classic and the Remastered look while playing
(lane B67, `unity/FFXUnity/Assets/FFXU/Runtime/Look/README.md`, "Live look"). `--look=classic` or `--look=remastered`
pins the look for a run; the sweep runs with `--look=classic`, so F7 can't switch it.

`--selftest-live-look=DIR` (dev builds) proves the switch against the pinned looks. With the sweep's own hold
(`--devsave=N --shot=FILE --hold-shot --hold-update=U --hide-actors`), at the held update it takes `start.png`, presses
F7 on a virtual keyboard and takes the press frame (`press.png`) and the second frame after it (`after2.png`), then
F7 again (`back-press.png`, `back2.png`). It fails when the press frame and the second frame differ (the switch took
more than one frame), when the start and the way back differ (something wasn't restored), or when F7 changed a pinned
run's picture. Run it three times per save, unpinned, `--look=classic` and `--look=remastered`, and compare the
unpinned run's `press.png` with the Classic run's `start.png` (and `back2.png` with the Remastered one's) using
`tools/compare-refs.py`.

`--live-look-cost=N` (with `--selftest-live-look=DIR`, no hold) waits for the field (`--live-look-campfire`: the
opening's campfire from a New Game), runs uncapped and presses F7 N times a second apart. `DIR/cost.txt` and
`ffxu look cost:` lines give, per look and for the press frames, the player loop's work (the profiler's "Main
Thread"), the main thread's frame time minus its named waits, the render thread and the GPU (mean, p95, p99, max; the
GPU's worst of the press frame and the three after it, its timings arriving late), then every frame over 16 ms with
its distance to the nearest press. Use an `--exclusive` GPU run. `--live-look-markers` (diagnosis, off by default)
also logs the biggest main-thread profiler markers on the slow frames after a press.
`--live-look-steady=S` instead holds the start look S seconds with no press and adds the memory in use at the end
(process resident, Unity's own, the graphics driver's, managed); with `--look=classic` (nothing Remastered built) and
unpinned with `--live-look-start=classic` (everything resident, switched off) it gives what keeping the Remastered
parts loaded costs in Classic.

`--selftest-look-switch-mesh=DIR` (lane B188, dev builds) switches looks repeatedly with F7 (`--lsm-switches=N`,
default 100; `--lsm-jump=MAP,ENT`, default `127,0` for `mihn08`; `--lsm-extra-rooms=MAP1,MAP2`, default `18,70`;
`--lsm-battle=F,G,N`; `--lsm-high-detail=on|off`) across paused/free-camera, standing and walking at ×1 and ×2,
High-detail field model swaps (including cross-room pooled `c001` from `mihn07` into `mihn08`), mid-transition room
changes, and post-battle return. Every switch frame and settled frame is audited for wild vertices via `SkinnedMeshRenderer.BakeMesh`
bounds/edge lengths and bone/bindpose checks, live `ClothView` `MaterialPropertyBlock` (`_ClothBase`) and `_ffx_cloth`
atlas range/distance checks, map/foliage mesh bounds checks, and same-look rendered-frame pixel diff checks; any bad
frame is saved to `DIR/BAD_*.png` and fails the run.

**Hair prepared on a worker** (lane B246). The rebuilt hair of Yuna, Rikku and Kimahri (lane B245) is prepared once per
model and variant. The main thread reads the meshes and writes them back one small step at a time (`HairPrepBudget`: 1 ms
a frame while an actor waits for it, 0.25 ms for a prewarm nobody waits for); everything between runs on a worker. A dev
player logs once per prepared variant `ffx hair prep: done <model> <variant>: capture=.. ms, shapes=.. ms, upload=.. ms,
materials=.. ms; worker solve=.. ms, build=.. ms` (the main thread's steps first, the worker's time apart), and an
`ffx hair prep: frame` line for each frame that spent 0.25 ms or more of its main thread on hair. `--hair-sync` (dev
builds) takes the old synchronous path instead: the reference `HairColdPrepTests` compares the worker path with, on the
real models (`FFXU_HD_CENSUS_DIR`). Lane B258 moves garment rebinding (`GarmentSkin.Hang`) off the main thread for models
without a hair profile too (`ClassicLibrary.Asset.EnsureGarmentAsync`), caches "nothing to change" per source mesh so
models such as `c005`/`c105`–`c107` skip subsequent passes, drops staging arrays (`HairSource`, `SubdividedMeshData`,
expanded blend shapes, UV2/4/5 and instance `ClothView.Binding[]`) from `HairPrepared` once uploaded, and syncs all
staged `ClassicLibrary.Instance` views (`PartyPickerStage`, `LoadingView`, `SpoilsModelStage`, `EnemyModelPreview`,
`StateView3D`) through one shared helper (`StageDetailSync`).

### The wipe view (designed, not built)

A dev-menu "Look wipe" that splits the screen at a draggable line, Classic left, Remastered right, needs both looks in
one frame. The look is global state today: the `FFXU_SHADOWS` keyword, the foliage's shared-material swap, the
effect capture's skip list and the pipeline asset's shadow and MSAA fields are per frame, not per camera. The design:
a second camera that renders the world into a half-width target only while the wipe is open, with
`RenderPipelineManager.beginCameraRendering` putting the Classic state in place for that camera (keyword off, the
game's materials through a per-renderer `MaterialPropertyBlock`-free swap list, the classic effect mesh) and
`endCameraRendering` putting the Remastered state back; a final pass composites the two at the line. Its cost is a
second world render (about the Classic frame's GPU time again) and two material swaps per frame, which is why it
waits for its own lane.

## Benchmarks

Build a Linux player (`FFXU_UNITY_SOURCE=head tools/unity.sh build linux64`) and set `FFXU_GUI_ISOLATION` to the directory of the `isolating-gui-runs` skill. Then:

```sh
tools/bench.sh besaid
tools/bench.sh besaid-walk luca battle
```

The runner uses a private 1920×1080 KWin session, Vulkan and a private data directory. It refuses software-rendered and wrong-resolution results. On a machine with a dedicated Agent desktop, `FFXU_BENCH_AGENT=1` permits fallback to that desktop. Do not run it on a desktop that lacks the dedicated Agent desktop. Set `FFXU_PLAYER_DIR` to use a different build root.

Standalone options: `--bench=besaid|besaid-walk|luca|battle|field|summon` and optionally `--bench-json=PATH`. A ready scene settles for 4 seconds, then records a 10-second VSync-off, uncapped window. JSON under `.scratch/b5/bench/` contains wall frame timing, budget misses, GC counts and available Unity counters. `-1` means the counter was unavailable, not that its cost was zero.

Lane B71 added:
- **Scenes.** `field` measures whatever room `--devsave=N` opens (52 is kami01, a pre-rendered 2D room), with
  `--bench-map=M` to wait for another map. `summon` needs `--devsave=N --battle=F,G,N`: it drives Yuna's Summon row and
  starts the window once an aeon is drawn (B71 used `--devsave=12 --battle=34,0,0 --party=01000405ff020306`, Valefor).
  `--bench-seconds=S` (at most 60) changes the window.
- **The work, not the gap.** `main_work` runs from the end of `TimeUpdate.WaitForLastPresentationAndUpdateTime`
  (Unity's frame-limit sleep and present wait) to the end of `PostLateUpdate`. `main_work_minus_present_wait` also
  drops the main thread's `Gfx.WaitForPresentOnGfxThread`; cite that one. Each is
  `{samples, mean, p50, p95, p99, max}` in ms, as are `render_thread`, `gpu_frame` and `frame_gap` (the time between
  frames, only beside them).
- **Update frames.** `work_update_frames` and `work_between_frames` split the work by whether the frame took a new
  game update (30 a second).
- **Other fields.** `gc_per_second` and `gc_alloc_kb_per_frame` (B133: the shared `AllocCounter`'s cumulative
  Boehm total in the player, so it is a real number in release players too; `-1` when a build has no source).
  `slowest_frames` lists the 8 slowest frames with
  every loop system and probe of at least 0.25 ms in them. Each `main_thread_costs` entry has its own `p99_ms`.
- **BenchProbe.** `BenchProbe.Begin()`/`End(name, t)` (`Runtime/Debug/BenchSamples.cs`) times a named main-thread
  span during a bench (reported as `probe/NAME`). The release player has no per-script profiler markers, so a
  diagnosis wraps the suspects in probes in a scratch build and removes them after.

- **Allocation census (B133).** `--selftest-alloc-counter --no-game --data-dir=DIR` plants a known 8 MiB allocation
  and logs what each old counter reads (the profiler recorder, the thread counter, Boehm's total, heap growth with
  the collector off) and the shared `Runtime/Debug/AllocCounter.cs` source. It passes when the shared counter's
  delta is within 5% of the planted bytes. The helper reports `allocation: not measurable in this build` when a
  build has no source, never a fake 0.

Lane B76 added:
- **Battle with effects.** `battle` takes `--battle=F,G,N` (default 3,0,0) and honors `--devsave=N` (default 7; field-map boss battles such as Echuilles `--devsave=9 --battle=9,1,0` on `/map/slik/slik11/` are supported, and a save whose dialogue waits for a press with no player control fails after 8 s; a cutscene that plays on is waited for), and `--bench-auto-battle` lets the game's auto-battle fight it, so the window holds attacks and their effects (`--devsave=7 --battle=8,0,4`).
- **Probes by frame kind.** Each `probe/NAME` entry has `update_frames` and `between_frames`
  (`{samples, mean, p50, p95, p99, max}`), the span's time on the frames that took a game update and on the frames
  between. `fx_draws_mean`, `fx_vertices_mean` and `fx_indices_mean` give the effects capture's size, so runs of a
  scene can be compared.
- **Effects capture probes.** `EffectDrawView` keeps its probes (one branch each while no bench runs): `fx.tick` (the
  whole Tick), `fx.read-native`, `fx.read-decode`, `fx.owners`, `fx.blend-begin`, `fx.build-all` (`Build`, with
  `fx.build-primitives`, `fx.build-material`, `fx.sanitise`, `fx.starts` and `fx.upload` inside it),
  `fx.atone-frame` and `fx.atone-take`.
- **`--fx-verify`.** Runs the effects capture's steps as they were before lane B76 beside the fast ones on every
  capture (the decode, each draw's primitives, Sanitise, the blend's starts) and compares them bit for bit. It logs
  `ffx fx-verify: N captures, M blended starts, K mismatches` every 120 captures and `ffx fx-verify: MISMATCH ...`
  for the first 20 that differ. The same total is logged once more when the player ends (a self-test's finish, a
  window's close, the PC menu's quit), followed by ` at the end of the run`, and with 0 for every count when no
  capture was compared: the last `ffx fx-verify:` line of a log always sums up the run (lane B315). A check, not a
  bench: it costs what the old paths did.

Lane B585 (review: a cloth lane benched without its cloth):
- **Replacement-model cloth has to be drawn to be measured.** The C# cloth (dresses, skirts, costumes, the wedding
  train) runs only for a replacement model, and the bundled walk-model mod ships `enabled = false`. A bench of a cloth
  change copies that mod into its own folder, sets `enabled = true` in `mod.toml` and the walker in `main.lua` (for
  example `yuna-wedding`), and passes `--mods --mods-dir=<copy>`. The log's `ffx cloth skin:` and `ffx cloth floor:`
  lines show the cloth ran; without them the run measured Tidus.
- **Read the cloth's own span.** The cloth tick is `probe/pose/cloth`, outside `probe/pose/actors_total`; cite both,
  with main work minus waits and the GPU (mean/p95) and `gc_alloc_kb_per_frame`.
- **Against ffxu-dev, on the same box.** Run the last published player (or an ffxu-dev build) and the lane's player
  alternately (A B A B, two rounds each) with `--exclusive` on x-left, at the same save (`--devsave=107` is hiku19 with
  Yuna on the Airship's deck plating). Lane B585's `.scratch/wedding-train-floor/r3/bench.sh` is a working example.

## Developer-save sweep

See [the reference oracle](reference-oracle.md) for the required Classic map-only manifest and images. With the Linux build ready:

```sh
tools/sweep.sh 7 22
tools/sweep.sh all
```

The sweep runs once per save, serially in CPU-rendered Xvfb. The local Markdown and JSON reports (`.scratch/sweep/`) distinguish successful captures from exact map/update matches. Mean difference is a diagnostic, not a PASS threshold; compare exact matches first. Missing images and timed-out games are reported, not silently skipped. Use `--timeout SECONDS` to change the per-player deadline.

## Load from a title reached after play

`--selftest-title-reload --devsave=7` (with `--language=en --assume-focus` and a fresh `--data-dir`, as `tools/xleft.sh run` gives) checks the owner's bug of 2026-12-04: Load refused on a title reached again after play.

1. In the field it makes a Classic save and an Anywhere quick save, and loads each there, so both books also get an autosave. (The game skips the autosave of the first map entry after a visit to the title.)
2. Four times over it returns to the title the way a game over does (`FfxGame.SavesTestHook(1)`: the title's first visit, the logo, the opening, Start), opens the title's own Load page and loads through FFXU's save screen: Classic slot 1, the Anywhere quick save, the Anywhere autosave, the Classic autosave.
3. Every load must be accepted and reach the save's map with the right book active. A refusal prints the native reason.

It takes about four minutes; `--selftest-timeout=S` changes its 420 s limit. The native test `headless_real_clock_and_besaid_devsave` covers the same path without a player: three titles, both books, through the title's Load screen and from the idle menu, and it checks that nothing is loadable while the title is on its way in.

## Load from anywhere

Lane B148: a save loads from every place the Esc menu opens: free control, the title, a cutscene, dialogue, a movie, the
game's menus, a battle and a map change. The Saves page's Load and Load the latest quick save, the title's Load and
F12's developer save all take the same route (`Saves/LoadRoute.cs`, from the native `ffxu_load_availability`):

| Place | Code | Route |
|---|---|---|
| Free control, the title, the game's Load screen | 1 | the stock load |
| A cutscene, dialogue, a movie, a menu | 7 | the load's map jump takes control, as the developers' loader does |
| A battle | 3 | `ffxu_request_battle_leave` ends it as an escape (the game's own end of battle), asked again while it is still opening or a command is queued; a scripted battle's camera is released and its results closed with Confirm, then the load |
| A map change, the title fading in | 5, 6 | waited out, then the load |
| The game's own save screen or active save write | 8 | refused: "Not while the game's save screen is open" |
| Name entry | 9 | refused: "Not during name entry" |
| Blitzball match | 10 | refused: "Not during a blitzball match" |
| Battle game over | 11 | refused: "Not during game over" |

A movie playing is skipped first, through the game's own skip, and the load fires once the game has closed its player:
a load under a movie leaves the player running behind the loaded room, with its picture over the field and the main menu
held shut. The game's own main menu (Triangle) is closed first the same way, with its Cancel a level at a time: the
load's map jump would wait behind the open menu.

Where the load leaves something, its prompt says so and promises no quick save ("Load Save 3? Leaves this cutscene;
progress since your last save is lost."). The loading screen covers the whole route, from the press to the loaded
room's first picture (`Saves/LoadCover.cs`), at once when a battle or a scene is left, and the abandoned battle or
scene's mix is faded out only until the loaded room's map change begins (`LoadCoverRule.DuckAudio`, lane B279: normal
title and field loads never duck sound). The Esc menu closes while a battle is left (the game's own updates end it). Mods have no load call, so the
Lua API is unchanged.

`--selftest-load-anywhere --devsave=7` (a fresh `--data-dir`, `--language=en --assume-focus`; `--battle=F,G,N` picks
the battle, 8,0,4 by default) makes a quick save and loads it from a cutscene (developer save 22), dialogue (6), a
movie (22), the field menu, a battle and a map change (71), each twice, then ten times in a row from a cutscene. It
checks the map, story value and party, that no title frame shows, that the screen is never black past B95's cap, and
that memory, effects, screen filters and music are where they were after the ten loads.
`--load-anywhere-places=FieldMenu,Battle` runs only those places (names: Cutscene, Dialogue, Movie, FieldMenu, Battle,
MapChange), then the ten loads.

**A battle that stays busy** (lane B434). The leave answers "busy" while a command is queued or its numbers show. A
command that never ends keeps the battle busy (the owner's Evrae summon, before the summon fix below). 3 s after the
first leave (`LoadWait.ForceEndSeconds`) the load asks `ffxu_request_battle_force_end` instead (log `ffx: saves: load:
the battle stayed busy 3 s after the leave; ending it`, then `battle force end: END_KIND 5 set ...`). It sets the end
kind a soft reset sets, 5 (back to the field) rather than the reset's 6, which closes the window. It does this only
where the game's own `MsCheckSoftResetOk` would allow a reset: status 1, no game over, no file read or sound transfer,
no reset hold, no petrify shatter, no effect motion (`battle::force_end_rule`). It also needs the battle to stand still:
the actors' command state (`summon_trace::command_signature`, the bytes `--summon-trace` logs) unchanged for 120 host
updates (`FORCE_END_STILL_UPDATES`, 4 s at ×1; pause and frame steps add none). A long animation, an Overdrive or a
summon at ×1 changes it at least every ~90 updates, so it ends on its own. Otherwise it is refused and asked again
every 0.5 s; the 30 s limit still fails the load with "The battle did not end". Quit to Start Screen takes the same way out.
After 1 s of waiting the loading screen's title says what the load waits on ("Waiting for the battle to end…",
"The battle is stuck: ending it…", "The battle is ending…", a movie, a menu, a map change), followed by "Cancel: stay
here" while Cancel can still keep the player where they were. Cancel (the game's Cancel key or button) drops the load or
the quit at once before the leave or forced end took; after it, it waits 0.5 s and drops only if the battle did not start
to end; once the battle is ending, Cancel is refused and the screen stops offering it (`LoadWait.CanCancel`).
Checks: `--no-summon-wait` turns the summon bound below off, which keeps Evrae stuck. `--load-no-force-end` keeps the
old wait, which fails at 30 s. `--selftest-pose --pose-summon --pose-summon-load=S` asks for developer save `--devsave`
(or the start screen, with `--pose-summon-load-title`) S seconds into a summon whose aeon has not come. It passes when
the load lands (`ffx selftest pose: PASS (load from the held summon landed ...)`).

## Save in a cutscene

Lane B546 (the 12-05 lane `cutscene-saveload`'s idea, on today's code): a scripted event that owns the screen in a
playable room takes a quick save. The native rule (`abi/saves.rs`, `scene`) reads what the game reads: the event on and
the player without control (the `ctrl` byte's low two bits `01`), the field menu enabled, no game menu open, no map
jump queued, no screen fade (`g_FadeActive`'s screen slot only: a motion blur or a colour filter stays on through whole
scenes), nothing held (a movie fade, the pause, a movie, a reserved menu), not a movie, not the Eternal Calm, no
mini-game loop, and not a no-scene or opening room. It answers save code 7. The pack is made from the live state and
the save loads at the room's entrance, so the room's event starts over. Still blocked, with their reasons: a plain
movie ("Not during a movie"), a game menu, a map change, a screen fade, a mini-game, the opening (code 2, "Not right
now"), a battle, the title, the game's own save screen, name entry, a blitzball match.

The frontend's rule is one function (`Saves/SaveRules.cs`: `SaveReason`, `CanSave`), asked by F6, F12's Save now, the
Esc menu's Saves page, the Quit page's "Quick save and quit" and the mods' `request_quick_save`. A save made in a
cutscene is known by its details (`"scene":true` in the sidecar's metadata, `SaveEntry.MadeInScene`): its row's details
say "Made in a cutscene: it loads at the room’s entrance, where the scene starts over.", its toast is "Quick saved:
Q-24  ·  The save resumes at the room’s entrance." (two spaces around the dot, as the page's other toasts), and its
load's question ends the same way. Undo-a-load keeps its rules: a load from a cutscene makes no quick save first.

`--selftest-cutscene-save --devsave=6` (a fresh `--data-dir`, `--language=en --assume-focus`) waits for each
developer save's cutscene (save code 7, at most `--cutscene-save-wait=60` seconds; `--cutscene-saves=6,22,71`, the
booted save first) and makes a save there three ways, loading it after each: F6; Esc › Saves (Quick save enabled, the
new row's details and its Load, the load's question, the load through it); F12's Save now. Each load must reach the
room with its story value and party and put it back at its entrance (the room comes up at the event frame it came up
at the first time; the scene plays again from where it began), with no title frame and no black stall past B95's cap.
A developer save with no cutscene is named in the verdict and not saved in: 71 has none (free control as soon as its
room is up; lane B148 uses it as a map change). With no cutscene anywhere the check fails.
`--cutscene-save-ways=Key,Page,Now` picks the ways; `--cutscene-save-shots` writes stills
`cutscene-save-<save>-<way>-<scene|toast|page|prompt|again>` to `selftest-shots/` in the data folder.

## Summons that never arrive (lane B434)

At Evrae (`hiku15`) the summoner's walk to her spot (`system_01` battle script, handler 3, `ChrMoveToTarget`) ends more
than 12 from it, and the script waits for `GetTargetDist(1) <= 12` before it starts the summon and releases the command
(`0x7000`). The battle then waits forever on the command's hold (`+0xdf2`, `MsBattleProcess_ChrDamage`). The native hook on
`MsGetTargetDist` (`summon_wait.rs`) answers 0 once an actor's walk has ended with its command held and the distance has
not shrunk for 60 updates. The log line is `ffxu summon-wait: actor 0x1 walk ended N frames ago D from its move-kind-1
spot ...`. A summon whose walk arrives never meets the rule.

`--summon-trace` (or `FFXU_SUMMON_TRACE=1`) logs the battle actors' command states (`+0xdf0`, `+0xdfb`, `+0xdea`,
`+0x432`, move kind, `+0xdf2` hold) each update they change, as `ffxu summon-trace u<update>: ...`. Use it to find
what a stuck command waits for. Evrae: `--devsave=106 --battle=52,0,0 --party=01000405ff020306`; a normal summon:
`--devsave=12 --battle=34,0,0 --party=01000405ff020306`.

## Aeons that stand off the stage (lane B576)

`MsSetRamChrData` gives each aeon battle place kind 4 with index `actor - 8` (Valefor 0 ... the Magus Sisters 7, 8, 9).
A stage's position file has its own count of aeon spots per group, and an index past it reads as nothing: the aeon stood
at the stage's origin, and the summoner's spot (taken from the aeons' places) with it. At Sanctuary Keeper (stage 68,
seven spots) the Sisters stood about 1600 units from the party and Yuna walked there "forever" (report mtgz08). The
native hook on `MsSetRamChrData` (`aeon_place.rs`) moves every aeon index outside its group's table into it (`index %
count`); indices the table holds are never touched. Later place writes (push/pop, exchange, a KO, battle end) copy from
this one, so every way an aeon leaves uses the fixed place. The log line is `ffxu aeon-place: group G has N aeon
spot(s); aeon places past it moved in: 0xf 7->0, ...`. `--no-aeon-place` turns the fix off (for before clips).

The pose check's `--pose-summon` now logs every drawn aeon's place (`ffx pose: summon places:`) and fails when one
stands more than 400 units (flat) from the party's centre before the summon. Options:

- `--pose-summon-aeon=N`: summon row N of the aeon list (N presses down from the first row); fails unless the aeon
  the confirmed row lists comes on the field (the log: `ffx pose: summon: aeon battler ...`): battler 8+N for a
  single aeon, battlers 15-17 for the Sisters' row. The list shows only the aeons a save owns, so row N is another
  aeon's on a save without all of them. Only aeon bodies count, not a summon's props: the ten models under
  `chr/sum`, ids 0x3001-0x3004 and 0x3006-0x300b (`SummonPlaces.IsAeonId`).
- `--pose-summon-exit=dismiss|fight|win`: then make the aeon leave (its Dismiss command; Attack until the fight ends;
  the dev battle win). Gone = no aeon body drawn for 60 updates in a row (`SummonPlaces.Gone`). When the party's
  window is back, Yuna must be within 40 of her start; when the battle ends instead, only "never more than 400 away"
  is checked.

Sanctuary Keeper with the Sisters: `--devsave=109 --battle=68,0,0 --party=01000406ff020305 --selftest-pose
--pose-summon --pose-summon-aeon=7 --pose-summon-exit=dismiss`.

## A save is never left empty

The game writes a save by opening it, which empties the file, and then writing it. The owner's Classic autosave was 0 bytes after a session of build 011 (2026-12-04). Three things now protect a slot:

- **A backup before every write of the game's.** The native guard copies the slot to `ffx_NNN.bak` (one per slot, beside it) when it holds a good save, before the game's writer opens it. A write that leaves the slot empty or short gets that copy back at once, with a notice over the game.
- **A repair at start-up and whenever the save list is read** (`SaveLibrary.Repair`). A slot that is empty or not 26,880 bytes long is restored from its `.bak`, with a notice. A slot with no usable backup stays in the list as "Damaged" and can't be loaded.
- **FFXU's own writes go through a temporary file and a rename** (numbered saves, autosave copies, quick saves, pins): flushed to the disk first, so a stop leaves the old save or the new one. Saving over a numbered save keeps the old one as the slot's `.bak`.

The checks, on a box (`tools/xleft.sh run --headless`), with one data folder for both stages:

1. `--selftest-save-guard=stop --devsave=7 --language=en --assume-focus`: makes Classic save 1 and loads it four times. It checks the backup before the second autosave, makes the third write fail after its open (the autosave must come back, with a notice), and stops the game between the open and the write of the fourth: the autosave is then 0 bytes on disk and `ffx_000.bak` is the save from before. It also leaves an empty `ffx_005` with no backup.
2. `--selftest-save-guard=restart --language=en --assume-focus --data-dir=<the same folder>`: the autosave must be restored at start-up with a notice, the title's Load page must list save 5 as damaged and refuse to load it, and loading the restored autosave must reach its map.

Pictures of the notices and the damaged row go to `selftest-shots/` in the data folder. The native test `tests/save_guard.rs` is the same gate without a player.

## The Esc menu's Saves page

Two checks, each on a fresh data folder (`tools/xleft.sh run --headless -- ...` gives one), with `--language=en --assume-focus`. They drive the page with the menu's own presses (`PauseView.HandleOpenInput`).

1. `--selftest-saves-menu --devsave=7 --battle=3,0,0`:
   - In the field: the quick save key (its notice must carry the save's picture), then Esc → Saves → Quick save → Keep as a save → Load. The kept save must be Anywhere save 1, byte-identical to the quick save, with its sidecar and picture. That load asks "Nothing has changed since your last save" and makes no extra save.
   - After a few seconds of play, the same load again: the confirmation must say the progress is kept, and a quick save "Before loading Save 1" must be there afterwards.
   - In the battle: the key and the page refuse to save with "Not in battle" (Quick save), Load and Load the latest quick save stay usable (lane B148: the battle is left first), and Keep as a save, Rename and Delete still work. With "Save anywhere" off, Quick save and Keep are hidden and the list, Load and Rename stay. The Quit page has no "Quick save and quit" row there.
   - Without `--battle` the run ends after the field part.
2. `--selftest-saves-menu=quit --devsave=7`: the Quit page's third row, "Quick save and quit", must write one quick save and end the run.
3. `--selftest-saves-menu=note --devsave=7` (lane B473): the field part up to Keep as a save, then Note on the kept save: the box with the typed
   note (`saves-menu-note-typing`), and after Accept the note under the name and in the details (`saves-menu-note`); the sidecar must hold it and
   the status line say "Save 1: noted.".

Pictures go to `selftest-shots/` in the data folder: `saves-menu-field`, `saves-menu-battle`, `saves-menu-kept`, `saves-menu-battle-kept`, `saves-menu-rename`, `saves-menu-load-prompt`, `saves-menu-quick-toast`, `saves-menu-quit`, `saves-menu-note-typing`, `saves-menu-note`. The first check takes about three minutes; `--selftest-timeout=S` changes its 420 s limit.

### Both books after any load (lane B187)

Every save list is newest first by when the save was written: in the Anywhere tab quick saves, numbered saves and the
autosave are mixed by time, not grouped by kind (ties: quick saves first, then the higher Q number or slot;
`SaveRules.NewestFirst`). A save sphere's screen opens on the book the game is in and switches books with Left/Right
or the tabs, so a Classic save can be made after an Anywhere load and the reverse (the save goes to the book on screen;
F12's Save now still writes the game's book).

`--selftest-save-books --devsave=7` (fresh data folder, `--language=en --assume-focus`): quick save, load it (the game
is now in the Anywhere book), talk to the sphere (Confirm; a walk to it if that brings no choice) and save on the
Classic tab, then on the Anywhere tab; Esc → Saves
must list the Anywhere tab newest first with the sphere's Save 1 above the older quick save. Then the reverse: load
Classic Save 1 and save at the sphere on the Anywhere tab. Finally, enter a battle, load the Anywhere quick save from
battle (load-anywhere), and save on the Classic tab at the sphere (verifying book isolation and no Classic `.png`).
Pictures: `save-books-classic-tab-after-anywhere`, `save-books-anywhere-tab-after-anywhere`, `save-books-anywhere-tab`,
`save-books-anywhere-tab-after-classic`, `save-books-classic-tab-after-battle-load`; 400 s limit (`--selftest-timeout=S`).

### The party table lists everyone who joined (lane B420)

The details table of every save screen (the title's Load, a save sphere's Save, the Esc menu's Saves page, both books)
lists the whole party from the save body: the front line, a thin rule, then the reserve and any member who is away
with the story; aeons never. The PC header's bytes +5..+0xc are not the party (the game menu's player list when the
save was packed: sometimes the front line only), so they are not read for it. The details pane keeps the table's
columns: in a roomy pane (the body 385 px or taller, as at 16:9 85%) the picture takes the height the table leaves
(143 px with seven rows); in a shorter one (16:9 150%) the rows tighten and the picture sits beside the head, 84 px
tall, so all seven rows are in view.

`--selftest-save-party --devsave=N [--party-ui-scale=85] [--save-party-expect=7] [--save-party-classic]` (a fresh data
folder under `.scratch`, `tools/xleft.sh run --headless --size 1920x1080 -- ...`): in the field of the developer save
N the quick save key writes a save; the log says what its header holds beside the save body's front line and reserve.
Esc → Saves must list `--save-party-expect` members with the whole table inside the details pane, and a picture is
taken (`save-party-devsaveN-PERCENT-anywhere.png`). With `--save-party-classic` the same bytes go into the Classic
book's slot 1 and its tab is checked and pictured the same way. With `--save-party-screens` (which includes the
Classic book) the check goes on after the menu: Back, Back leaves it, then the save sphere's Save screen on its own
(slot 1: `...-save-screen.png`) and the title's Load screen (the quick save: `...-load-screen.png`) are checked the
same way. The interface scale is set in memory only.
Good developer saves: 10 (early: four members), 31 (mid-game: six), 109, 110 or 82 (late: all seven).

`--selftest-sphere-load --devsave=N --start-entrance=S` (lane B254; fresh data folder, `--language=en
--assume-focus`) checks that a sphere save loads at the sphere. Developer save N must be made at a sphere: it
loads there, and the leader's place and entrance are the sphere's. S is another entrance of the same room. The
check turns encounters off and enters by S, so the entrance used differs from the sphere's. Then it walks to the
sphere and saves on the Classic tab. The file's return point (+0xf8/+0xfa) must be the sphere's map and entrance.
It enters by S again and loads the save from Esc → Saves, then once more from the title's Load page. After each
load the arrival must be the sphere's entrance, with the leader within 6 units of the sphere. Every distance is
logged. Then it checks quick saves (B254 review): a quick save right after the title load must load at the entrance
the party stands by, and one made after entering by S (away from the sphere) must load at S, not at the sphere; the
file's +0xf8/+0xfa are checked before each load. Rooms used by B254: `--devsave=53 --start-entrance=2` (Thunder Plains North, sphere entrance 3),
`--devsave=51 --start-entrance=0` (Thunder Plains South, sphere entrance 3),
`--devsave=46 --start-entrance=0` (map 82, sphere entrance 7). Pictures: `sphere-load-0-devsave`,
`sphere-load-1-esc`, `sphere-load-2-title`, `sphere-load-3-quick`; 600 s limit.

## Room animation check

`--selftest-room-anim=DIR` (with `--devsave=N`) walks to a room and writes what every drawn frame showed, at each frame rate cap asked for. Room 146 (bsyt03, the Monks' Chamber and its lamps) from developer save 8, on the test box's GPU:

```sh
tools/xleft.sh run --timeout 420 -- --devsave=8 --language=en --assume-focus --selftest-room-anim=r146 \
  --room-anim-walk=17/83,42/84,146 --room-anim-fps=30,144,0 --room-anim-seconds=6 --room-anim-shots=12 \
  --room-anim-picture-every=100000
tools/xleft.sh fetch <stamp>/data/r146
```

- `--room-anim-walk` lists the rooms to walk through by map number (`/` between alternatives when the story picks the event); the walk is the room map check's, over the walk mesh, and it confirms dialogs on the way.
- The walk never presses on at something it cannot pass. It fails at once, with where it stopped and a picture (`DIR/walk-stopped.png`), when the player is no nearer after 5 s of control (it first tries the keys' left and right the other way round, once, after 2 s), when three scenes take the control with no step nearer between them (a guard turning the player back: the story does not open that way yet), or when one scene lasts 60 s (`WalkGuard`). Give a run a `--timeout` that fits its walk (about 60 s to start, 30 s a room).
- The Cloister of Trials (bsyt01, map 122) cannot be walked to from developer save 8: at story 140 the temple's guard turns the player back at the stairs of the great hall, and no developer save starts between there and story 200.
- `--room-anim-fps` lists the caps to measure at (0 is uncapped). Reading the picture back every frame holds the frame rate near 50, so `--room-anim-picture-every=N` reads only every Nth; the last `--room-anim-shots` frames of each cap are always kept as pictures.
- `DIR/fps-N.csv` has one row per frame: the game's update, the effect capture shown (update, draws, vertices), what was drawn, the frame each of the room's texture animations shows (`tex_frames`, `|` between them, -1 while a material still has its own texture), and the picture's mean brightness in a 16 x 9 grid.
- It fails when Unity refused a mesh upload (`Mesh.vertices is too small`): that is an effect capture drawn with the last capture's vertices, which made build 011's lamps flicker.

A room with texture animations (developer save 52 starts in kami01, whose 2D layers have six of 16 frames; save 7 in bsil00, whose 3D map has one of 32, a ripple texture blended over the shallows), as a clip of every rendered frame:

```sh
tools/xleft.sh run --timeout 300 -- --devsave=52 --language=en --assume-focus --selftest-room-anim=kami01 \
  --room-anim-fps=60 --room-anim-seconds=8 --room-anim-shots=300 --room-anim-shot-scale=2 \
  --room-anim-picture-every=100000 --room-anim-expect-frames=4
```

- The check logs the room's animations (name, frames, materials) once their frames' textures are read.
- `--room-anim-expect-frames=N` fails unless some animation showed N different frames in one measurement. It then holds the game for 1.5 s and fails unless no frame changes meanwhile and one changes again after: the animations run on the game's clock.
- With `--minimap=on`, the summary says how often the minimap's own materials took another texture, and `--room-anim-expect-map=N` fails below N: the minimap's materials follow an animated surface (bsil00's ripples). That counts texture changes; from save 7's camera the ripples are too faint to see change in a picture, in the room or on the minimap, so kami01's lamps are the room to look at.
- `--room-anim-shots` goes up to 600 and `--room-anim-shot-scale=N` keeps every Nth pixel each way. Reading every picture back slows the player below the cap, so check the CSV's `dt` of the kept frames before encoding: a clip is real speed only when they are 16.7 ms apart (`ffmpeg -framerate 60`) or 33.3 ms apart (`-framerate 30`).

Measure frame rates with a GPU run on x-left (the plain `run` above): hidden runs share the GPU, so their frame rates say nothing.

### Always 1× (lanes B43, B331)

`Runtime/AlwaysAtOne.cs` keeps flickering lights and listed effects playing at the game's normal 1× rate (30 ticks a wall second) whatever the game speed:
- **General flickering-light rule (lane B331, `Runtime/Effects/FlickerLightClassifier.cs`):** automatically picks static map field-program effects (`<level>-fp<n>`, never `magic-*` battle spells, unowned draws, `FrameBuffer`/`VideoTexture` refraction programs, far-coordinate/zero-size draws, or `PlacedByMatrix` `0x10f` actor-attached/script-placed effects) that draw predominantly additive light geometry (excluding flat horizontal water sheets `> 80 u` and UV-scrolling/drifting flat water ripples while keeping stationary static-UV floor/table light pools), stay stationary in world space, and loop in emitted brightness (`MinSamples = 10`, `MinReversals = 2`, `MinCv = 0.06`, `MinEffCv = 0.035`, `MinPeakSwingRatio = 0.15` with extremum-tracking hysteresis), via either a persistent fixed-vertex-count pulsing light draw or a compact stationary additive emitter (`<= 32 u`). Works in both Classic and Remastered (Remastered falling-water, underwater overlay, whole-ID `EffectReplacements`, and per-draw `EffectDrawFilter` such as `FieldPyreflies` keep priority before `AlwaysAtOne`, so nothing double-draws), with zero per-capture allocations and GPU-blended `_atMesh` updates (uploaded once per 30 Hz state bracket instead of every rendered frame).
- **Held for the room (lane B423):** a light found pulsing stays on the 1× clock until the room changes, whatever the speed does after. Its particles are new ppp objects (a new draw key each), and one drawn in the update it dies, or born and gone between two updates, has no owner (fxowner resolves owners at the update's end). Such a draw belongs to the effect whose owned draws of the same ppp program (the key's low word) came nearest, from a per-room place map built from every capture while the setting is on, at ×1 too. A speed switch or a newly found light keeps it; only a room change clears it. B331 kept the particles' own keys instead (512 at most, never pruned, cleared on every switch): in `mtgz07` at ×3 the set was full within a second, and from then on each new particle of a held glow went to the game's clock (1895 frames of 60 s), which is why ×1 and back "fixed" it for a few seconds.
- **Hand list (`AlwaysAtOne.Entries`, lane B43):** kept for what the rule cannot see — the Besaid falls (`bsil05_a-fp*` in battle, `bsil05-fp*` in the field) alongside the Besaid temple entries (`bsyt03-fp0`..`fp4`).

An effect's id is `<level>-fp<n>` (its room or battle map, and its field program); the room check lists every drawn effect's id, its draws, vertices, textures, hand-list membership, and flicker-rule status. Settings › Game › "Flickering lights at normal speed" (default on) switches both the rule and the hand list; `--always-1x=on|off` sets it for a run.

```sh
tools/xleft.sh --host x-boss run --headless --timeout 300 -- --loadpack=PACK --language=en --assume-focus \
  --selftest-room-anim=garuda --battle=8,0,4 --room-anim-speeds=1,1.5,2,4 --room-anim-fps=60 --room-anim-seconds=5
```

- `--room-anim-speeds=1,4` measures each cap at each game speed. Each measurement reports the game's clock, the logic ticks an update, the light values' changes, and the listed effects' source: how many game ticks a wall second it advanced, its estimated real-time flicker period (in seconds and Hz), and how often it jumped to the newest state. The check fails when a speed's listed rate differs from ×1's by more than 10%, when the game's clock did not take the speed, or when nothing on the list was drawn.
- `--room-anim-atone-log` (lane B423) logs once a wall second what the 1× clock holds (effects the rule picked, program places, unowned draws of a held light and how many went to the game's clock, clock starts and jumps), and adds the flicker period per 10 s window to each measurement. The check fails when any draw of a held light went to the game's clock above ×1.
- `--room-anim-warp=MAP[,ENT]` warps directly from the loaded developer save (once the starting room settles) to map `MAP` (optional entrance `ENT`) before measuring. `--room-anim-probe` logs per-effect draw/vertex/motion/luminance summaries at the end of each measurement. `--room-anim-objects=ID,...` writes per-frame game vs drawn transforms (`xS-fpsN-objects.csv`) for those map object IDs; `--room-anim-cam=ex,ey,ez,tx,ty,tz[,fov]` overrides the camera during measurement.
- `--selftest-flicker-census=DIR` (dev-only) surveys `--flicker-census-all` (shardable with `--flicker-census-shard=K/N`, dwell `--flicker-census-dwell=S`) or `--flicker-census-rooms=SAVE:MAP[:ENT],...` and writes `rooms.tsv`, `effects.tsv`, and `texanims.tsv`.
- `--battle=F,G,N` asks for that battle (the encounter table's field record, group and formation) once the walk is done, and measures in it. The Valefor and Garuda battle (`bsil05_50`) is `8,0,4`: field 8 is bsil05, whose one group lists formations 0, 1, 2, 3, 50, 51, 52. `--room-anim-battle-wait=S` waits S seconds after it starts (default 6; 0 records the opening camera sweep). `--room-anim-battle` measures a battle the run starts in.
- The walk from developer save 8 to room 146 stops at bsvr02 (Tidus against a bed in a hut, step 10) since early December. The owner's save 7 (the great hall) with `--room-anim-walk=146` gets there, but lanes never
  take an owner save themselves: only the lead hands one over (RULES). Without it, measure the Besaid falls from
  developer save 7 with `--battle=8,0,4`.

## Game frames at speed

`--selftest-game-frames=DIR` (with `--devsave=N`) records what every drawn frame showed at each game speed and frame rate cap, to see what steps above ×1. A battle from developer save 7, old drawing against new at each speed:

```sh
tools/xleft.sh run --timeout 330 -- --devsave=7 --language=en --assume-focus --selftest-timeout=310 \
  --selftest-game-frames=ab1 --frames-seconds=4 --frames-clip=180 \
  --frames-plan=7b@1@60@old,7b@1@60,7b@2@60@old,7b@2@60,7b@4@120@old,7b@4@120
tools/xleft.sh fetch <stamp>/data/ab1
```

- `--frames-plan` lists runs as `save[b]@speed@fps[@old]`: it loads each developer save, `b` starts a fresh battle there (Besaid's 3,0,0, which `--frames-battle=F,G,N` changes), and `@old` draws that run as before this work: the newest update each frame, effects not blended, the fixed cut limits (the flags `--no-frame-cursor`, `--no-fx-blend` and `--fixed-cut-limits` do the same for a whole run). Without a plan, `--frames-speeds`, `--frames-fps`, `--frames-walk` (rooms as in the room animation check) and `--frames-battle` set one save's runs.
- `DIR/LABEL.csv` has one row per drawn frame: the update drawn and the newest, the blend alpha, logic ticks, the effect capture shown (update, draws, vertices, centre, UV sum, texture hash), the game clock, texture animation frames, camera, a character and a bone, map objects moved, cuts and characters blended.
- The summary line per run gives updates per drawn frame, effect captures drawn of those made, effect texture frames skipped, how often each track stood still while moving (the step measure: a track that moves every other frame is still in half its moving frames), logic ticks per update, the host's update time (mean and p95), and the speed asked, running and the game clock's rate.
- `--frames-clip=N` keeps the first N frames (at most 1200) as pictures, at half size (`--frames-clip-scale=1` for full size); with `dt` 16.7 ms apart they encode at real speed with `ffmpeg -framerate 60`. `--frames-clip-from=F` starts keeping at drawn frame F (picture 0000 is frame F of the CSV).
- Lane B36 (smooth-3d) finds what still steps. `--frames-movers` records where every drawn thing is in each frame:
  - every map object part (`obj<id>/<mesh>`);
  - every character's root and the middle of its bones (`chr<slot>:<model>/root`, `/bones`);
  - every effect draw (`fx<key>#<n>:<vertices>`, at the positions drawn);
  - any other enabled renderer (`r:<path>`).

  The summary gains a `movers:` part per kind: how many moved, how many step (still in over a third of their moving frames), and the worst. `DIR/LABEL-movers.csv` has one row per mover (moving and still frames, still share, path length, first and last frame). `DIR/LABEL-tracks.csv` has the drawn place frame by frame of the six movers of each kind that went furthest, plus every mover whose name starts with a prefix in `--frames-track=fx41b,fx41c`.
- `--frames-forward=MS` holds the up arrow for MS milliseconds of the measurement while the player has the control (owner save 30: the walk to Baaj's falling rocks). `--frames-confirm` confirms a scene's lines. `--frames-supercharge` (lane B265's review) has the battle's auto-battle turn on the game's F2 Supercharge booster too, so a party that would lose a long boss fight (owner save 284's Seymour) reaches its later phases.
- Measure on x-left with the GPU shared, or `--exclusive` (at most 300 s) for a cost figure.
- `--frames-ab=N` switches the drawing fixes off and on every N drawn frames of one measurement (one battle, one box load for both). The summary gives the effects' CPU time a frame for each, and `DIR/LABEL.csv` gains `ab_off`, `ab_first` (the frame after a switch, left out), `fx_blended` (effect draws blended) and `fx_ms`, to split the step measures and the cost by state. The effect geometry track reads the positions drawn (the blend's while blending).
- What the run measures, above ×1 only (at ×1 and below, and paused, the newest update is drawn each frame as before and the cut and warp limits are the one-tick ones): effects and texture animations step through the updates one a drawn frame, at most one behind the newest; the camera's turn and field-of-view limits and the warp limits scale with the game ticks an update folds (at most 9). The camera's distance limit (100 units) does not: a cut moves it further than it moves in 9 ticks.
- Matched effect draws blend their positions and colours (never UVs) from the capture shown before at every speed, ×1 included (lane B36). A particle (a quad of a draw made of quads; a whole draw otherwise) any of whose vertices moved more than 50 units times the ticks folded since that capture is drawn as the game has it, while the rest of its draw still moves: a respawned particle or a teleport doesn't smear (review of B36: the first check took a whole draw's middle, which one respawned particle in a batch of ten barely moves). `--no-smooth-3d` blends the effects above ×1 only, as lane B27 left it (the before clip). `--no-fx-blend` never blends them.
- Both looks blend the same (lane B36): Classic and Remastered draw the same effect geometry, characters, camera and map objects between updates. What steps on purpose, in both: texture animation frames and effect UVs (a flipbook frame is a picture, not a place; halfway between two frames is a third picture the game never drew), and a cut or a jump past the warp limits. Measured at ×1, 60 fps, on x-left (lane B36): Baaj's falling rocks (owner save 30) still in 66% of their moving frames before, 16% after (the rest is the host's own updates, 3.5 a second in the slowest 2 s of the fall, about 180 ms each); Besaid's Swordplay effect draws 411 of 411 stepping before, 0 of 202 after; cost on minus off +0.058 ms a frame at ×1, +0.008 ms at ×4 (exclusive).

### Damage numbers at speed (lane B330)

A damage number's age and life are game ticks (30 a second, a life of 30, the fade over the last 5), so above ×1 it
used to leave the screen in a fraction of its ×1 time (measured on x-left: 950 ms at ×1, 468 at ×2, 269 at ×4, one
frame at ×8; with the rule and the GPU to the run: 986 ms at ×1, 1008 at ×2, 1014 at ×4, and at ×8 1165 ms on
the lane's build, then 1104 and 1155 ms after its review). At ×1 and below nothing changed. Above ×1
`BattleHudView` times every number (the digits, and the
words MP, Miss, Immune and Overkill) on FFXU's real clock, and once the game drops a number it keeps its own copy
until the clock reaches the number's life: the 29 ticks the number has at ×1. A new number of the same text is
another number, stacking over the copies; at most 32 copies, the oldest going first; a room change or the battle's
end clears every number. The clock holds (the numbers stay as they are) while the game gives no update for
0.05 s or twice the longest gap between two of its updates that the clock remembers (about 0.1 s at ×8, where
they come about 58 ms apart: a pause, a load, a stall), and all the time under the game's own menu. The clock
watches the game's pace every frame, numbers on screen or not, so the first number of a battle finds it known.

`--selftest-damage-numbers` times each number's real on-screen life at any `--speed=` (take battle `6,0,0`:
`8,0,4`, Garuda, never reaches a command menu for this self-test). Measure with `--exclusive` (at most
`--timeout 300`) to quote a figure: other players on x-left slow the game thread and the frames, and the hold
then follows the game's own pace:

```sh
tools/xleft.sh run --exclusive --timeout 240 -- --devsave=7 --battle=6,0,0 --selftest-damage-numbers --speed=4 \
  --assume-focus --language=en
```

- One `ffx dmg: LIFE n=.. battler=.. text='..' u=a..b t=.. span=..ms frames=.. clock=..ms held=..ms updates=..
  gameAge=a..b maxGap=..ms [SHORT]` line a number: its first to its last drawn frame. `span` is its real
  on-screen time; `clock` the number's own clock over it (at ×1 the game's ticks, above ×1 FFXU's real clock,
  which holds while the game gives no update for longer than 0.05 s or twice the longest gap between two of
  its updates that the clock remembers, about 0.1 s at ×8); `held` the rest: the frames at the number's two
  ends, a pause, a stalling game, and a gap longer than twice the game's usual frame. `maxGap` is the longest
  time between two of the game's updates over the number: one long gap is a stall or a hitch, many short
  ones with a large `held` is the clock holding in every gap (what a fixed 0.05 s did at ×8 before the
  review). A copy stays listed, at opacity 0, until the game's next update after its clock reaches its
  life, so at ×8 up to one of the game's frames of a span is invisible. `SHORT` marks a span under
  `--damage-linger-min-ms` (850). A number's place is judged at the first frame its label is laid out.
  Measured on the review's build (x-left, windowed, the GPU to the run but a headless browser on the box
  at 13-15% of it): `span=937ms clock=928ms held=9ms maxGap=210ms` at ×1,
  `span=1069ms clock=961ms held=108ms maxGap=217ms` at ×4 and
  `span=1104ms clock=992ms held=112ms maxGap=240ms` at ×8 (two runs each at ×4 and ×8, within 20 ms). The game's
  updates came 78-85 ms apart over those numbers (25 at ×4 and 20 at ×8 in the lane's runs: the box was shared), and
  every run has one gap of 210-280 ms, at ×1 too: the self-test's own screenshot (a GPU read-back, a PNG encode and
  a file write on the main thread) is taken while the number is on screen, and at ×4 and ×8 it is that gap the clock
  holds for.
- The PASS/FAIL line ends in `lives=.. closed=.. short=.. first=..ms clock=..ms held=..ms min=..ms mean=..ms
  max=..ms speed=..`. The first number must reach the minimum, so a run above ×1 fails where numbers leave at the
  game's pace.
- One `ffx dmg: ALLOC life=1 frames=.. changed=.. bytes=.. steady=.. bytes=.. busy=.. at=[..]` line comes before
  the first LIFE line: what the numbers' code allocated from the first number's second frame (its label is built by
  then) to its last, frame by frame, counted by the player's `AllocCounter` (the collector's total over every
  thread) on the battle view's reading, clock and placing of numbers. A `changed` frame made a label, set its text
  or hid it (a number born or gone). A new label costs its making and its first two style writes, UI
  Toolkit's, about 3.5 KB once, in the frame that makes it: the numbers' code makes those writes there, so
  a label's first placing does not; its first hide costs one more (the first write of `display`), in the frame
  the number ends. A `steady` frame did none of that and allocates nothing.
  `busy` counts the steady frames with bytes (another
  thread's) and `at` lists the first as `frame:bytes:number`. Measured (x-left, exclusive): `changed=0 bytes=0
  steady=134 bytes=0 busy=0` at ×4, and the same with 130 frames at ×1 and 133 at ×2. On the review's build,
  where a new label's first style writes are paid where it is made:
  `changed=1 bytes=480 steady=132 bytes=0 busy=0` at ×8. The `changed` frame is the one both numbers end in
  (two labels' first hides, 240 B each as the lane measured); the lane's build read one steady frame with
  240 B at ×8.

## Sound buses at game speed

The game's mix comes out one bus at a time: music, ambience (a `loop`-group event whose wave loops: the game's own loop test), voice, effects and the movie's stream (the carried patch `docs/upstream/ffx-sound-mix-buses.patch`). Above 1× the music and ambience buses mix `1600 / speed` frames an update and play in real time, at their own tempo and pitch, unless Settings > Audio's "Music speed" or "Ambience speed" is "Game speed". Voice, effects and the movie are time-stretched to the game's speed, one stretch each (`native/ffx-unity-core/src/buses.rs`). `--selftest-audio` checks them:

- `--media-buses` adds the bus verdict: each real-time bus's frames mixed over the frames Unity played, over at least 3 s from when it was first heard (within 0.5% of 1 with Normal; above 1.05 with Game speed when the game runs faster than 1×); no bus silent while it had sound; and at 1× the output equal to the buses' sum (worst difference at most 1e-6). It fails within 20 s if the buses are off.
- `--music-speed=normal|game` and `--ambience-speed=normal|game` set the two settings for one run (the Settings rows then say "(this run)").
- `--esc-music=play|pause` (lane B356) overrides Settings › Audio › "Music in the Esc menu" (**Keeps playing** by default / **Pauses**) for one run. When set to Keeps playing, the Esc menu holds voice, effects and movie via a per-bus native pause mask (`ffxu_audio_set_paused_buses`) while music and ambience (including replacement music/looping ambience clips) keep playing without dipping; "Pause while minimized" still holds all buses, and releasing it while the Esc menu is open restores music only. `--selftest-esc-music --audio --devsave=7 --language=en [--esc-music=play|pause] [--esc-music-seconds=5] [--esc-music-wait-bus=voice|effects] [--esc-music-shot=FILE] [--esc-music-wav=FILE] [--esc-music-minimize]` measures per-bus and listener output RMS before, during and after the Esc menu (and optionally minimized).
- `--media-keep-sea` keeps Besaid's own sea loop instead of the synthetic stand-in, so the ambience bus has something to carry in the field (developer save 7).
- `--media-whole-mix` turns the buses off: the whole mix is stretched as one (B18 slice 2's way), the A/B baseline.
- `--audio-bus-dump=S` writes S seconds of each bus's input and the output to `bus-dump/<bus>.f32` and `out.f32` in the run's data folder (raw stereo float at 48 kHz), from the sample's start; with `--media-whole-mix`, `effects.f32` holds the whole mix as it came in. Fetch them with `tools/xleft.sh fetch STAMP/data/bus-dump`.

### Voice cues of a run (lane B510)

- `--voice-log` writes the voice cues to the player log, one `ffx voice:` line each: every cue the script's sound side
  queued (`read id=`, `start id=`, `stop id=` with the line's id) and `show:` when a speech window's text or state
  changes (the speaker, the first page of the line, each window's state). A line starts with the update, the event
  frame and the story flag, and ends with `mix=`, the RMS of the game's mix since the previous line. The flag also
  switches on the native notes of the sound side (`ffx-unity: audio command`, `ffxu fmod trace`).
- `--mute-pull` goes with it in a muted headless run: the mix is still pulled, so the sound engine's clock follows
  the game's speed as in an audible run. `--mute` alone leaves it at x1, and a voice line's start and end hang on it.
- A line that was read and never started was dropped; a start whose read lies long before it played under another
  subtitle. The voice cue guard (native `voice_cue.rs`, lane B510) releases a line whose window closes before its
  start: the next line is read instead of being ignored, and the released line's late start is refused (it played
  under another's subtitle, and the line on standby started twice). With `--voice-log` the guard notes what it saw,
  one `ffxu voice-cue:` line per standby, window, start, release and refused late start.

### Room holds keep the sound playing (lanes B190, B279)

The room-load hold (B95, `RoomLoadHold`) and the foliage reveal hold (`FoliageRevealHold`) hold only the game's update
boundary while FFXU finishes a room, so new cutscenes and voice lines never start unseen. They never pause the mix or
Unity's `AudioListener` (`Runtime/AudioPause.cs` logs every actual holder and duration): music and ambience play on
through loading screens and transitions, as in the base game. Only owner-initiated pauses (the Esc menu and "Pause while
minimized") hold `AudioPause`. `--selftest-results-load-flash --rlf-music-gaps` counts the mix's pauses and underruns
across battle start, battle end/results (`startPauses`, `endPauses`, `startUnderruns`) and cold room changes
(`--rlf-mode=room`), and fails on any.

Empty results after a flee are skipped (lane B402, `Runtime/UI/Battle/EmptyResultsSkip.cs`): when the game's results
have nothing on them (no AP, gil, items, gear or level-up) and nothing was gained in the battle (a steal), FFXU hides
its results view and taps Confirm only where the game's own results states wait for it (`0x13`, `0x1a`), never
writing game memory, and never while a script page is up (the game's message windows read Confirm themselves; lane B411
review). `--selftest-results-load-flash --rlf-mode=flee` checks it: each battle's line adds `view=` (FFXU's
results view opened) and `skipped=` (the empty results were skipped); a flee gains nothing, so `view=0,skipped=1`.
`--selftest-battle-ui` with `--battle-ui-command=NAME` and `--battle-ui-then-flee` (e.g. `--devsave=82
--battle=6,0,0 --party=00060301020405ff --battle-ui-command=Steal`, Rikku in the party) uses that top command on its
first target (characters without it Attack), then flees,
and passes only when the battle was fled, not won, and the results were shown exactly when the battle gained
something (`results shown True, skipped 0` after a steal; `results shown False, skipped 1` when nothing was gained).
It saves `flee-results.png` while the results show.

Stolen goods on the results (lane B430, `Runtime/UI/BattleEndView.cs`): the results list what the party stole under a
STOLEN heading of their own, apart from the drops and never in the 3D spoil tray: one row per thief and item (the
thief's name, the item, `×count`; at most 8 rows, then `+N more`) and one row per thief for gil taken with Mug (`name`,
`N gil`), which is never added to the gil won. The rows come from the game's own steal records (`ffxu_battle_stolen`:
thief, item, count and gil for every steal and Mug, taken by a hook on the command calculation, `MsCalcCommand`,
because the game clears its steal flags within an update; the records stay through the results screen, which the game
shows once its battle state is gone, until the next battle), not from the bag's counts, so a steal into a stack of 99
shows too. A battle with only a steal keeps its results: the empty skip counts the recorded steals. With
`--battle-ui-command=Steal` the self-test's line ends `stolen N, listed R (...)` (`results-*.png` of a won battle and
`flee-results.png` show the STOLEN card (lane B461: a card of the spoils row between the items and the equipment won, each row its item and, under it, its thief; never a band across the panel; a chest's gear exchange lists none of a battle's results); `--look=classic` and `--ui-scale=P` give the other look and sizes).
`--battle-ui-then-load` (lane B430's review), with `--battle-ui-command=Steal`, makes a quick save in the field before
the battle, and once the command's steal is recorded, loads that save from inside the battle (the battle is left first,
lane B148). Back on the field it sets the battle party of `--party` with the thief swapped for the first reserve, asks
for the same battle again and fights it out with Confirm to its results, and passes only when that battle's first
command window shows no steal in the view and its results list none (`next-battle-results.png`): a load, like a flee or
a win, must not carry the steals of the battle before into the next one, and the thief out of the party keeps the next
battle from taking a new one. The quick save goes to the run's own save folder; allow about 400 s
(`--selftest-timeout=400`).
`--rlf-census=DIR` (lane B248 review, the colour-bar flashes after battles) adds a texture census: from the battle's
end until 3 s after the field is back it logs, each frame, every texture created since the end began and every render
texture whose surface was re-made, reads each new 2D colour render texture back at the end of that frame and saves it
with its share of strongly saturated pixels, and logs the same share for every finished field frame (frames over 0.2%
saved). All in `DIR/census.csv`; costly, for diagnosis only.
`--selftest-room-entry=DIR` (lane B479) is the same census on room entries: `--room-entry-rooms=SPEC,...` with each
SPEC `SAVE:MAP[:ENT]` (load the developer save, jump to MAP by entrance ENT), `SAVE>MAP` (walk out of the save's room
into MAP) or `SAVE:FROM[:ENT]>MAP` (jump to FROM, then walk into MAP); a map may be a room code (`kami04`). Each entry
runs once per `--room-entry-looks=rem,cla` and `--room-entry-speeds=1,1.5`, from the first frame of the new room until
`--room-entry-seconds=S` (3) after it is shown. Per entry, `DIR/TAG/` holds the texture census and flagged frames with
their effect draws (`fx-flagged.txt`), `DIR/frames-TAG.tsv` a frame log (capture, growth-held and undrawn
vertices, cover, whole-view brightness), `DIR/cells-TAG.tsv` a 16x9 brightness grid; `DIR/rooms.tsv` one line per entry
(flagged frames, new textures, cell flicker, and `spike_frames`/`spike_max`: frames after the room is shown where a cell
differs from both the frame before and after by 12+ the same way, i.e. one-frame flashes; a neighbour within 12 of
it is skipped for the frame beyond, so a bad capture held for two drawn frames counts too). Walks turn encounters off
(F3) first. `--room-entry-clip=N` keeps the first N frames as a clip (with `--fps-cap=60`).

### Summon bench and effect diagnostics (lane B271)

`--bench=summon` drives Yuna's Summon row; it starts from `--devsave=N` or, like `--bench=field`, from
`--loadpack=SAVE` (that save's own party and aeons). `--bench-aeon=NAME` picks the aeon by name; `--bench-aeon=N` by
row, 0 = the first (N presses down from the list's first row, so it reaches rows past the visible ones). Each press is
logged as `summon press` with the list's rows, so check that line: a lost cursor press summons another aeon.
`--bench-summon-after=MODEL` lets Yuna summon only once that model is drawn (Seymour's Anima, `m125`); until then every
fighter attacks. `--bench-fast-speed=S` plays the fight before the summon at speed S and gives the run's own speed back
once the Summon row is offered. `--bench-summon-wait=SECONDS` (default 200) is how long the summon scene may take to
become ready. With `--bench-auto-battle` the summon run fights only once its window has opened.

`--bench-clip=DIR` saves the window's frames (60 fps) with `frames.csv` (`frame,update,real_time_s`); the clip starts
when the aeon is chosen, or with `--bench-clip-model=MODEL` once that model is drawn, and `--bench-clip-frames=N` sets
its length. While it records, the log has a `clip frame … speed asked …, running …` line whenever either speed
changes. `--bench-fx-census=FROM-TO` writes `fx-census.txt` for those clip frames: every shown effect draw (key,
texture, look, colour ranges, held vertices), the screen distortion grid, the screen clips in force and the drawing
camera; `--bench-fx-census-verts` lists every vertex and each draw's index list.

Two switches change effect draws for one run, to find which draw makes a fault. `--fx-skip=TEXT` leaves out of the
effect build every draw whose texture name contains TEXT (e.g. `--fx-skip=14112_19`); always-1x draws (`AtOne`) and the
falling-water shapes still draw. `--fx-hold-last-only` turns off the B271 and B296 exceptions of `GrowthHold`, so every
growth is held for one update, as before. Use it for the "before" of a flicker or cost check. `--fx-blend-unwritten`
(lane B479) lets the effect blend start from vertices that no drawn primitive uses (slots the game has not finished
writing), as before B479, for the "before" of a one-frame flash check (kami04's mist rows). B296's exception covers
quad batches that cross-fade by pairs, such as the Bevelle waterfall-foot splashes. For those effects, use
`--falling-water-probe` with `--falling-water-warp`, `-probe-ids`, `-probe-trace`, `-probe-dump` and `-probe-clip`
(see `Runtime/Look/FallingWater/README.md`).
`--fx-overlay-pull=off|always|SHARE` (lane B552) is for a lit overlay the game lays exactly on a wall or door (the
emblems on the Remiem temple door). Such an overlay is depth-tested and writes no depth, and the game puts it on the
surface under it, so the two rasterise to depths that differ only by interpolation noise and the overlay is cut off
along a ragged edge. It is therefore drawn nearer the camera by the larger of 16 steps of a 24-bit depth buffer and
0.05 world units, so that it wins the tie: the shader slides the vertex along its own line to the camera by that
distance turned into a share of its own distance (`steps * dist / (2^23 * |P[2][3]|)` for the steps, 0.062 units at
the 180 units of the Remiem door, 0.034 % of the distance; the floor takes over below about 160 units, where a depth
step has shrunk to nothing and the door and the card are no longer the same surface), which leaves the card where it
is on screen. A draw that writes depth, or one that is not depth-tested, is not moved.
`off` draws the overlays where the game puts them (the behaviour before B552) and `always` draws them without a depth
test (what an overlay that nothing hides looks like), which gives the "before" and the "whole" of a cut-off overlay
check; `SHARE` (a number, such as `5e-4`) draws them that fixed share of their distance nearer in place of the
shipped rule.
`--view-depth --view-depth-cards` (above) show what the rasteriser really put in the depth buffer under the overlay
and at the overlay.

## Master and Background volume

Settings > Audio's Master, and Background (the share kept while the window doesn't have the focus), act in two places
that never both scale one sound. The listener volume (`AudioListener.volume`) scales the clip sources: movies and
replacement tracks. `GameAudio.Gain` scales the game's own mix, inside GameAudio's filter, eased over 0.1 s
(`GainRamp`). Unity applies the listener volume to a source before its filters run, so it never reaches the mix
GameAudio writes in `OnAudioFilterRead` (lane B34, measured on x-left: the same output level at listener volume 0.406
and 0.055, which is why Background did nothing). GameAudio's source also sets `ignoreListenerVolume`, so the mix is
scaled once even where Unity applies the listener volume after the filters.

`--selftest-focus-audio --audio --devsave=7 --language=en` (a GPU run on x-left, sound on, no `--assume-focus`)
sets Master 0.406 with Background 0.135, then 1, for the run only. It sends the window's focus events and measures
`AudioListener.GetOutputData` against each source's raw level: a bare filter-written tone (the gotcha, logged only),
a clip tone, and the game's mix. It passes when the clip and the game leave Unity at Master × (focused ? 1 :
Background), within 15% (`ffx focus-audio:` lines in the log).

```
tools/xleft.sh run --timeout 240 -- --devsave=7 --language=en --audio --selftest-focus-audio --selftest-timeout=200
```

## Volume sliders and buses (lane B470)

FFXU mixes the game's sound one bus at a time (lane B24). Each bus is scaled by one of the player's sliders in FFXU's
own mix (`AudioQueue::fill_at`, on Unity's audio thread), so a slider or mute applies at once, also while the game is
held by the Esc menu or Settings. The game's own volume commands (0x43-0x45) stay at 100 in this mode, so nothing scales
twice. A level change ramps over 5 ms. Master scales everything after the buses (`GameAudio.Gain`, above).

| Bus | What plays on it | Slider |
|---|---|---|
| music | every event of `sound_pc/music/` and `music_ps2/` (178 events) | Music |
| ambience | the sound effects' looping events in their `loop` group (1,894) | Sound effects |
| voice | `voice/` (18,112 events) and the Shout bank | Voice |
| effects | all other sound effects: `nonloop` (13,104) and the `loop` group's one-shots (74) | Sound effects |
| movie | the game's own movie stream | Master only |

The counts are the native census (`buses::level_census`, 1,260 FEV projects). It fails when a music-like sound
(a music folder, or a group named for music or BGM) lands on a bus that the Music slider does not reach. Replacement
tracks (F8, Unity clips) use the same levels: `AudioReplacementView` reads the player's levels
(`ffxu_audio_holds` → `levels`) and reapplies them when Settings changes one, without waiting for a game update.
Movies has its own slider for a replacement movie's soundtrack (`MovieView.Volume`).

Whole-mix mode (`--media-whole-mix`, no buses) keeps the old path: the game's 0x43-0x45 commands carry the levels,
applied at the game's next update.

`--selftest-audio-volumes --audio --devsave=N [--audio-volumes-seconds=2] [--audio-volumes-cutscene]` waits for audible
music, then sets Music full / 0 / muted / full through the Audio page's apply path, first with the Esc menu open on
Settings › Audio and then in play. It logs the music bus at the mix output for each (`ffx audio-volumes:` lines) and
passes when 0 and muted are under 2% of full and full comes back. The mix output per bus is the state's
`audio_bus_level_heard` (`FfxGame.State.AudioBusLevelHeard`), after the player's levels; `audio_bus_level_out` is the
bus before them (the stretch's output, which the stall checks use), logged as `in=`. With `--battle=F,G,N` it asks for
that battle once the field has control (the flag alone starts no battle) and measures the battle's music.

A headless run is always muted (`--mute`), so this check runs as a GPU run on x-left:

```
tools/xleft.sh run --timeout 240 -- --devsave=73 --language=en --audio --selftest-audio-volumes --selftest-timeout=200
tools/xleft.sh run --timeout 280 -- --devsave=22 --language=en --audio --selftest-audio-volumes \
  --audio-volumes-cutscene --selftest-timeout=240
tools/xleft.sh run --timeout 280 -- --devsave=7 --language=en --audio --selftest-audio-volumes --battle=8,0,4 \
  --selftest-timeout=240
```

### Soundtrack toggle self-test (`--selftest-soundtrack-toggle`, lane B517)

`--selftest-soundtrack-toggle --devsave=N [--battle=F,G,N]` (`Runtime/SelfTests/SoundtrackToggleTest.cs`) checks the
Settings › Audio "Soundtrack: Arranged / Original" row and its native switch. The value is the save's
`g_SaveData + 0x5ec` `soundtrack_type` (0 Arranged, 1 Original); a change writes that exact byte and calls the game's
own `iMusicRefreshBgmType` (`0x008cc170`) once on the game thread at the frame boundary, the config menu's way
(`MenuConfig_SetBgmType`). Calling it switches the music playing now: the game's switch (`MUSIC_SWITCH_BGM`, FMOD
command `0x2e`) selects the other bank and restarts the track. Refused (row greyed, reason in its description) with
no game, on the title screen, while loading, or during a movie; allowed in the field, in battle and in the Esc menu.
The native audio log (`FFX_AUDIO_LOG=1`, or `--audio-log` for that run) adds a `ffx-unity: soundtrack bank arranged|original (type N)` line for each
bank switch, and `ffxu_soundtrack_bank` returns it (`FfxGame.SoundtrackBank()`). The self-test waits for field control
(or asks for the `--battle` and waits for the battle), switches to the other value and back, logging the save value
and music bank before and after (`ffx soundtrack-toggle:` lines), then with the game held in the Esc menu on
Settings › Audio checks that the row reads the save, steps it, and both the save and the bank follow.

## In the background (lanes B61, B69, B81)

Settings › Display has three rows for background behaviour:

- **"In the background"**: **Save power** (default) or **Full speed**; `--background=full|save` for one run.
- **"Pause while minimized"** (lane B81): **Off** (default) or **On**; `--minimized=pause|run` for one run.
- **"Frame limit when unfocused"** (lane B81): **30 fps** (default; choices 15, 30, 60, 90, Unlimited); `--unfocused-fps=N|unlimited` for one run.

With Save power and Pause while minimized Off (the defaults), Unity's frame is paced down while the window isn't in
front, and the game runs on: its thread in the native core, its mix on Unity's audio thread, and its autosave keep
their pace.

- **Minimized or hidden (Pause Off):** Unity's player loop runs at 10 Hz and draws one picture a second
  (`OnDemandRendering`; 30 Hz, still one picture a second, while a movie is open, whose decoder Unity's frame paces).
  With Save power, the native core stops its picture work too (`ffxu_set_hidden`, lane B69: the particle fills, mesh
  draws and shadow pass that feed the null device; docs/performance.md). A save made while minimized keeps the last
  picture drawn in the same stretch of field play, up to two pictures (about 2 s) old, as its thumbnail.
- **Minimized or hidden (Pause On, lane B81):** while `WindowState.Hidden` (minimized only — never unfocused/visible),
  the game is held at its update boundary (`GameHost.HoldPause`, shared with the Esc menu, F12 and Free camera) and its
  sound is held in place (`AudioPause`, shared with the Esc menu for both `AudioListener.pause` and
  `FfxGame.SetAudioPaused`). Both release at once on restore; any other active holder (such as an open Esc menu or F12)
  keeps its hold. Under Save power Unity's loop stays at 10 Hz / 1 picture per second (including during a paused movie),
  and `ffxu_set_hidden` is not set because 0 updates run while parked.
- **Quitting while minimized** (lane B238): a close from outside ends the player in 1.06-2.06 s on x-left and
  0.85-1.12 s on x-boss, with the usual quit lines. Unity's own shutdown waits on the X server for a minimized window
  on x-left; see "A close while the window is minimized" above.
- **Behind another window (Unfocused, visible):** with Save power, capped to "Frame limit when unfocused" (default
  30 fps, never above the player's own Frame limit; Unlimited keeps the player's own limit and VSync), VSync off when
  capped. Never paused.
- **Focused:** the player's frame limit and VSync, untouched. Coming back restores them in the same frame; no resolution
  is changed, so there is nothing to flash, and the last picture stays up until the next one.

`BackgroundPower` decides; `WindowWatch` reads the window's state on its own thread every 250 ms (100 ms while hidden):
on X11 and XWayland a private xcb connection reads the window's `WM_STATE` (Iconic) and `_NET_WM_STATE_HIDDEN`, and the
root's `_NET_ACTIVE_WINDOW`; on Windows `IsIconic` and the foreground window. A native Wayland window
(`-force-wayland`, x-left's Vulkan runs) can't be read: there only Unity's focus counts, so minimized runs as
"behind another window". Unity's focus counts too, but a "focus lost" throttles only after 0.5 s, never while
the window system says the window is active, and never within 2 s of a key, click, pad button or stick in the window
(the KDE focus flaps of lane B20). A frame limit or VSync another part of FFXU sets (a bench, a check) while focused
becomes the pace to come back to. A "focus gained" or a key restores at once. Self-checks, benches and picture
checks (`--look-bench`, `--map-bench`, `--screen-bench`, `--look-test`, ...), `--assume-focus` runs, the editor and
batch mode never throttle unless the run passes `--background=`, `--minimized=`, `--unfocused-fps=` or
`--selftest-background` (an unknown value is ignored with a warning). The log's `ffx: background:` lines give each change.

`--selftest-background --devsave=7 --language=en --frame-limit=90 [--background=full|save] [--minimized=pause|run]
[--unfocused-fps=N|unlimited] [--background-seconds=S] [--background-sim]` (a windowed run on x-left, no
`--assume-focus`) measures S seconds (30) each of focused, unfocused (focus lost through GameHost, the window system
set to "another window active") and minimized (the player asks the window manager to iconify its own window, as
`xdotool windowminimize` does, and the watch must see it; simulated when it can't, or with `--background-sim`; the PASS
line says which), then restores it. Each phase (`ffx background: phase`) logs the process's CPU from `/proc/self/stat`
(% of a core) and its busiest threads, frames and pictures a second, the main thread's work (less the limiter's sleep
and the present wait), the render thread's and the GPU's time per drawn picture (the frame-timing counters; "n/a" where
the player has none, as Linux OpenGL gives no GPU time; `FrameTimingManager` is no fallback, with Frame Timing Stats
off it gives these same counters' numbers, lane B239), the game's update rate, update count, clock and pause
state, the mix pulled a second, heard frames and underruns, and the game's picture work (frames
run hidden; fills, mesh draws and shadow passes skipped), with wall-clock stamps to match the GPU log. With Save power
it fails when unfocused runs above the configured unfocused limit (default 30, never above the player's limit), when
unfocused is paused, when minimized runs above 10 frames or 1.5 pictures a second, when the first picture after the
restore isn't the next frame, at the player's pace, within a frame time plus the focused phase's p99 frame work (at
least 5 ms) of the change, or when a real restore is seen later than 400 ms after asking. With `--minimized=run`
(default), it fails if the game's update rate or clock moves more than 1% from focused while minimized (2% unfocused)
or the mix more than 2%, underruns appear, or the game doesn't skip its picture work on nearly every minimized update
(or skips any while shown). With `--minimized=pause`, it fails if more than 1 in-flight game update runs while
minimized, if underruns appear or the heard position moves, or if game updates and audio don't release on the restore
frame and resume promptly. The PASS line names the minimize (real or simulated), the restore's delays, and whether the
mix was checked (not under `--mute`, where the mix isn't pulled). With `--background=full` it only measures the frame
pace.

```
tools/xleft.sh run --api glcore --timeout 300 -- --devsave=7 --language=en --frame-limit=90 --selftest-background
tools/xleft.sh run --api glcore --timeout 300 -- --devsave=7 --language=en --frame-limit=90 --selftest-background --minimized=pause
tools/xleft.sh run --api glcore --timeout 300 -- --devsave=7 --language=en --frame-limit=90 --selftest-background --unfocused-fps=15
tools/xleft.sh run --api glcore --timeout 300 -- --devsave=7 --language=en --frame-limit=90 --selftest-background --background=full
```

## Characters ready before a room shows

A room is not shown until every character the game is drawing in it has its model (or the model failed, or 8 s have passed). The previous picture stays up meanwhile, and the loading screen, once its delay has passed, stays up with it. When those characters are already in the snapshot, the room shows on the same frame the map is ready. A map that was already loaded is ready before the event jump places anyone, so that entry waits a moment for them (at most about a second and a half) and then for their models. `--no-hold` is the old reveal, for comparison.

The loading screen keeps the next showcase model instantiated and hidden during play (one spare). The screen's first frame draws it. `--no-showcase-spare` loads it only when the screen appears, as before.

`--selftest-popin --devsave=8 --language=en --assume-focus` (on x-left) walks the classic map from the lodge into a Besaid hut and a temple side room, and fails if a placed character draws after the room's first frame. It also checks a long load's first frame. Pictures go to `--popin-dir` (under the run's data folder): one frame per picture at a 60 fps cap. A walk that does not move for 5 s fails at once.

## Message windows

The game's message windows fade by the game's own opening and closing: the drawn rectangle of the game's window over its full one, eased between the game's 30 Hz updates. `--message-fade=step` draws the old fixed steps, for comparison. Al Bhed windows draw the game's own conversion (`TOConvAlbhedWord`, with the letters known). A button icon in the text (`{0b:c}`) is drawn as the key bound to that button, or the pad's button (Xbox or PlayStation names) after a pad was last used. The shared lookup is `Runtime/UI/Text/ButtonGlyphs.cs`, and the codes are in `ButtonCodes.cs`.

- `--selftest-message-fade --language=en --assume-focus [--fade-clip=DIR] [--message-cost]` starts New Game from the title and confirms each choice window of the opening after it has been open 1 s. It fails when a window's opacity steps more than 0.25 in one frame. `--fade-clip` keeps every frame (at a 60 fps cap). `--message-cost` logs the message view's own time per frame while a window is up (`ffx: message-cost:` mean, p50, p95, max), the render and per-frame parts, and the six slowest frames). On x-left with the exclusive lock (2026-12-05) it was 0.051 ms a frame, against 0.050 ms with `--message-fade=step`. Nearly all of it is the render on game updates, and one frame is the first window's first layout (4.5 ms).
- `--selftest-albhed --devsave=N --language=en --assume-focus [--albhed-lines=K] [--albhed-seconds=S] [--albhed-watch] [--albhed-shots=DIR]` logs every window the game marks Al Bhed with the letters known, the drawn text and the stored text. It passes after K Al Bhed lines (2 by default), with a picture of each. It fails when a line is drawn as stored while letters are unknown. `--albhed-watch` only watches, for when another check drives the scene.
  `--albhed-test-mask=HEX` (with `--selftest-albhed` only) draws the text as if the letters in HEX were known (bit n the nth letter; `--albhed-test-switch=-1|0|1` sets the game's force switch too), read-only: the game's own letters are not changed. Known letters and names are drawn in colour 6 (pink), the others in the window's plain colour (lane B47).
- `--selftest-swim-hint --devsave=104 --language=en --assume-focus [--swim-hint-seconds=S] [--swim-hint-dump] [--swim-hint-shots=DIR]`: lane B361. Swims on from a developer save in water (104: Baaj's hall, where the game's swim hint, Square: Surface and Cross: Dive, opens in its bottom-right window about 14 s on; developer save 1 showed none in two runs) and logs each message window (fields, frame, drawn rect, raw codes, plain text). Once a window whose text names buttons is open, it switches keyboard, Xbox and PlayStation (`ButtonGlyphs.UseForTest`), plus Classic look, logs the key block (badge and word rects, fill visibility and corner margins) and takes `swim-hint-<device>.png` plus `swim-hint-classic.png`. Passes when every device's badges are its keys, the block is left-aligned with a visible white `.message-fill` overlay and 20–40 pt bottom-right edge margins; fails when no such window opens in S seconds (60) or the hint closes before the pictures. `--swim-hint-dump` also logs the lower half's texts when they change and the scene (control, battle, place) every 2 s.
- `--selftest-airship-helper=shot-only --airship-helper-primers --devsave=108 --mods --assume-focus [--airship-helper-shots=DIR] [--airship-helper-prefix=PREFIX]`: lane B399. Bundles Primer Helper beside Airship Helper and, on the NavMap (map 382), wants the Primer Helper window folded on arrival, clear of the Airship Helper window and of the game's destination list (its left edge right of 42% of the panel), folded and unfolded; pictures `-01b-primers-folded` and `-01c-primers-open`. Run it at 16:9 and 21:9 (`tools/xleft.sh run --headless --size 1680x720`) in both looks (`--look=classic|remastered`).
- `--selftest-completionist --devsave=108 --mods --assume-focus [--completionist-shots=DIR] [--completionist-cost=S]`: lane B400. The bundled completionist mod as shipped (no folder overrides): its Esc › Mods action opens the checklist over the field (the folded title logged, then `01-checklist-folded`), a click unfolds the first group (`02-checklist-open`), a second press closes it again; with `--completionist-cost=S` it measures S seconds with the window open (main-thread work minus waits, render thread, GPU: mean/p95, the gap beside it). The NavMap window's pictures come from `--selftest-airship-lang --devsave=108 --airship-rows=N1,N2 --airship-shots=DIR` (the mod logs `nav <region> rows N: …` once per region change).
- `--selftest-ability-curator --devsave=108 --mods --assume-focus [--curator-shots=DIR]`: lane B431. Runs the bundled Ability Curator (enabled on a copy) with cheat mods on: Triangle › Abilities greys the action on a refused row, offers it on an allowed one (pictures in both looks), needs a second press, unlearns, and the open list loses the row; then saves, loads (the game gives the bit back from the Sphere Grid, the kept list clears it again), lists the ability on Esc › Mods (both looks, then locked with cheats off), learns it again with "Learn again", and last starts a battle where an edit is refused as "not in battle" (the run ends there: FFXU.Modding may not ask for a battle win). Pictures `01`-`10` in `curator-shots/`.
- `--selftest-room-flags --devsave=73 --mods --assume-focus [--room-flags-shots=DIR]`: lane B445. Runs the bundled Room Flags mod (enabled on a copy) with cheat mods on, on a developer save in the Via Purifico gate room (map 198, bvyt09; devsaves 73-75): checks `ffxu.save.room_flags` lists the gate flag save+0x1f8 (the game's own one-way flag: line sensor w65 sets it behind the player, gate in map group 8 closes, nothing in the room clears it), then on Esc › Mods clicks the gate row's "Set 1 & reload" (the room re-enters by the save's entrance, gate closed) and "Set 0 & reload" (gate open), checking the save byte and that map group 8 (the gate) moved between the two. Pictures `01`-`05` in `room-flags-shots/`, with `03b-*`/`05b-*` of the doorway from two fixed free-camera spots (one each side), and a check that the closed gate sits lower than the open one.
- `--selftest-net[=refused] --net-relay=URL --allow-network-mods --mods [--selftest-timeout=S]`: lane B595, mod API 56.
  A throwaway mod with `net = true` links to a relay on this machine (an automated run takes only a loopback one), asks
  for the room list, makes a room and wants all 256 byte values back; the PASS line names the scripting backend.
  `=refused` is for a `wss://` peer with a self-signed certificate: it passes when the link ends because of the certificate.
  `FFXU_TEST_RELAY_BIN=<ffx-multiplayer-server> tools/tests/net_relay_tests.sh --player` starts the relay and the TLS
  peer and runs it over tcp, ws and the refused wss in the player last synced to x-boss
  (`FFXU_XLEFT_DIR=... tools/xleft.sh --host x-boss sync`). Without `--player` the script runs the EditMode network
  tests against the same relay.
- `--selftest-primer-helper --devsave=32 --language=en --mods --assume-focus [--primer-lines=K] [--primer-seconds=S] [--primer-shots=DIR] [--primer-prefix=PREFIX]`: lane B365. With an explicit `--data-dir` (it refuses without one: it writes saves), on a developer save that knows some primers, it writes four saves made from the game's own packed save of it with other primer words (Anywhere slots 200 and 250, Classic slot 472 and the Classic autosave: beyond the game's own compilation-sphere list), scans through the mod API and logs the time, checks the bundled Primer Helper window (title, the rows of saves holding a missing primer), the cheat-mods-off refusal (one toast, the letters unchanged), **Learn all primers from my saves**, **Learn all 26** (the window then says all 26 are known), and that a quick save and reload keeps all 26. With `--primer-lines=K` it then plays the reloaded scene, confirming what the game waits on, and wants K Al Bhed lines drawn in full (`letters 0x3ffffff`, drawn as stored); without it that part is skipped. Pictures `primer-helper-01-window` .. `-05-albhed-N` go to `primer-helper-shots/` in the data folder; `-01g-guide-open` (lane B399) is the window with the guide's first region opened. It fails when a step does not hold or within its time limit (60 s to the field, 120 s for the reload). With `--primer-copies=N` (lane B396) it then writes N copies of the save (Anywhere slots 1000 and up), scans them from Esc › Mods and from the window (Primer Helper must keep running; at most 8 rows plus `... N more saves`), runs `slow-poke`, a test mod it writes into the mods folder, until its time budget stops it (the toast must read "Slow Poke took too long and was stopped; see Mods › Logs"), shows its error in Esc › Mods › Logs and turns it on again; pictures `-05-many-window` and `-06-logs`.
- `--selftest-tutorial-text --loadpack=<copy of an owner save> --assume-focus [--tutorial-battles=N] [--tutorial-seconds=S] [--tutorial-max-shots=K] [--tutorial-shots=DIR]` logs every message window (id, state, mode, flags, captured X/Y, the game's TO frame: anchor, position, rect) with its drawn box, and takes a picture of each. On Besaid road (`bsil07`, the owner's save 47) it walks to the Wakka and Lulu battle tutorials and plays them; it passes after N battles (2). `--tutorial-watch=S` only watches (and confirms) for S seconds, for a field scene. `--oaka-check` picks Lend at O'aka (owner's save 58) and passes after pictures of the number entry's digit mark on two digits. It fails after 5 s without progress. `--old-message-place` draws battle message windows at the script's point as before lane B47 (for before and after pictures).
- `--selftest-tutorial=play|skip|auto --devsave=47 --battle-win [--tutorial-skip=on] [--look=classic|remastered] [--tutorial-shots=DIR] [--tutorial-cost=S]` (lane B196) checks a story tutorial (the game's tutorial controller, menu slot 0x16). From developer save 47 it jumps to Calm Lands' Belgemine (`--tutorial-map=0x4b --tutorial-entrance=0 --tutorial-worker=11`, the defaults), talks to her, takes her duel (`--battle-win` wins it), confirms the results screen, and waits for the aeon-skill tutorial. `play` answers each step, `skip` presses "Skip tutorial", `auto` presses nothing and needs `--tutorial-skip=on`. It fails on any frame over 1 s where no FFXU page draws the step (a blank tutorial), takes a picture per step (up to 60), and logs `ffx selftest tutorial: STATE ...` (story, map, gil, items, key items, AP, commands): the hash must match across the three modes. `--tutorial-cost=S` logs main/render/GPU for S seconds on the field and again inside the tutorial. It fails after 60 s without progress. Guadosalam's Customize tutorial: `--devsave=49 --tutorial-map=0x87 --tutorial-worker=29` (the event plays on entering `guad00`; no duel).
- `--selftest-aeon-pages --devsave=N [--aeon-shots=DIR] [--aeon-cost=S] [--customize-id=N] [--aeon-need=aeons,customize]` (lane B211, `AeonPagesSelfTest`) checks the styled Triangle › Aeons and Customize pages (`AeonsPage`, `CustomizePage`). From the field it opens Aeons by the game's own cursor and confirm, checks the panel lies inside the screen and both looks (pictures `aeons-remastered.png` / `-classic.png`), clicks every aeon in the roster (the game's L1/R1) and logs what the model tile shows (`tile=model`, or `initial` when the export is missing), checks that hover only highlights, opens Attributes and Abilities by their tabs (a tab the game refuses, Abilities for Yojimbo and the Magus Sisters, must be greyed and its click send nothing; the test then shows an aeon that can learn), hovers a row (its sphere and count), steps the list with the wheel and the game's own Down/Up, clicks a stat the party can afford and answers the game's yes/no with No (the stat must not change), and leaves with Back. Customize (found by name, else option id `--customize-id`, 7): a piece the game won't customise (flags 2/4/8 or no empty slot) is greyed and its click brings the game's own notice, answered No; a customisable gear row's click opens its abilities (cost card, the B80 compare pane), a usable ability's click is answered No (the piece must not change), Back. After the menu shuts, the save's HP/MP and eight stats of every aeon must equal what the page drew. `--aeon-cost=S` logs main-thread work less waits, render, GPU, the pages' own ticks, the whole frame's GC and the bytes the pages' own render calls allocated (`pages-gc`) for S seconds shut and S open: the pages must not run at all while shut. `--aeon-need` fails a run where that section is missing (else it is a note). Every step fails after 5 s without progress; a driven click logs each change of the game's place, cursors and the taps sent (`<step>: Tabs tab 1/3 … tap 0x1c`).
  Lane B373 adds a tab storm: on an aeon whose Abilities tab the game allows, 20 clicks alternating
  Abilities and Attributes, one every 12 frames. Every tap the driver sends is logged with the control
  state it read (`!` marks a tap at a state the game does not wait at). The run fails on such a tap, on
  a pick in a list reaching the game (any control state after one, or the game's yes/no or notice window
  up during the storm), or on Aeons closing under the clicks. Under the story tutorial the storm is
  skipped, as a note.
  Lane B392 adds startup background preloading of all ten aeon models (`AeonModelCache`, `--no-aeon-preload`
  to disable for comparison), logs preload time and memory, verifies 0 placeholder-letter frames across
  two fast-scroll laps, verifies Yojimbo / Magus Sisters' reachable Abilities tab ("can't learn abilities")
  and clean Back, verifies mouse-only prev/next aeon switching inside Attributes, and checks keyboard-only
  and gamepad-only tab switching, roster scrolling, and 1-Back exit from the Status/Roster view.
  Lane B410 adds `--aeon-skip-aeons` (runs Customize only) and checks that every Customize gear row names its
  owner character, marks worn pieces, and carries sell prices from `arms_rate.bin`.
  The tutorial pages: Triangle › Aeons (slot 7) and Customize (slot 9) are drawn from the game's state (`ffxu_extra_menus_state`), and any other tutorial step gets a frame with its help line. "Skip tutorial" (lower left, End, pad L3) ends the tutorial through the cutscene skip's tutorial path. Settings › Game › "Story tutorials: Skip" (default) skips each one as it opens; command line `--tutorial-skip=on|off` (automated runs default to off).
- `--selftest-button-prompt --language=en --assume-focus [--prompt-line=TEXT] [--prompt-shots=DIR]` takes pictures of a button prompt for the keyboard, an Xbox pad and a PlayStation pad, and fails when a label is missing. Use `--prompt-line='{09:30}{0b:32}: Go down.'`, which draws that line in the check's own window at the title. Without it, the check plays from New Game until a prompt appears, which the opening does not reach within its time limit.
  Lane B403: add `--prompt-bare` to draw `--prompt-line` as a plateless heavy line instead (a line whose text
  names keys among its words is then drawn with a badge behind each key, on the line's baseline), and
  `--prompt-line` may hold several lines (a real newline between them): the Zanarkand Dome's warp list,
  `{09:30}`, a blank line, then `{07:e4}{0b:41}: Chamber of the Fayth` and more such lines, is drawn as the key
  hint's block (lane B361's, as the swim hint is). Still names stay `prompt-{keyboard,xbox,playstation}.png`;
  `--look=classic|remastered` picks the look. Add `--prompt-pitched` to draw the line in a window laid out at the
  game's line pitch, as a blitzball list's window is.
  Lane B465: add `--prompt-help` to draw two plain help labels instead, a battle help box
  (`{09:30}Press {0b:31} at the right time!`) and a menu help box (`{0b:30}: Display Status`), lower left at
  the title. Both go through `MessageView.Clean` and `Ui.Text`, as the game's help lines do. The check
  takes `help-{remastered,classic}-{keyboard,xbox,playstation}.png` (6 pictures). It fails when a label still
  shows `[` or draws no badge.
- **Button code census (lane B403): `tools/button-codes.py`.** Run it as
  `tools/button-codes.py --game-dir "$(tools/find-game.sh)" [--check] [--shapes] [--json PATH]`: it reads
  every shipped text table straight from the game's archive (read-only: the event and battle message tables
  and the kernel string areas, 8 languages) and counts each button icon code (`{0b:c}`: 2622 in 18 arguments,
  all one FFXU draws an icon for). `--check` exits 1 when the game uses a code FFXU does not know
  (`ButtonCodes.cs`), so a new table can never add one unseen; `--shapes` counts the codes by how their line's
  keys sit (a key-hint block, a list in columns, a sentence). Nothing is written outside `--json`.


## Battle results backdrop check

`--selftest-results-glass --devsave=7 --battle=6,0,0 --language=en --assume-focus` (lane B50) fights a battle to the results screen and checks the Esc-style backdrop (`PcMenuBackdrop` over `ResultsBackdropCapture`'s pre-fade overworld or battle-end frame):

- `--results-glass-shots=DIR` saves screenshots for Glass, Blur and Dim on the real results screen (plus a staged gear exchange in Remastered, and verifies Classic keeps the sea-glass gradient with `--look=classic`).
- `--results-glass-clip=DIR` caps at 60 fps and captures every frame from the battle-end fade through the results opening (0.2 s fade-in), animated caustic glass, and closing (0.2 s fade-out) back into the live overworld (`frames.csv` + JPEGs; encode with `ffmpeg -framerate 60`). Lane B504: it also writes `panel-alpha.csv` next to them — the results panel's glass fade, content fade, height, the view's frame ring and the backdrop (mode, fades, dim alpha) per frame; the results' filled frame is logged too.
- `--results-glass-cost` measures 3 rounds × 4 s of gradient baseline (`off`), `glass-x1` and `glass-x9` uncapped on the live results screen (run on x-left with `--exclusive` for GPU times).

`--selftest-results-smooth --devsave=79 --battle=17,0,1 --language=en --assume-focus` (lane B314, `ResultsSmoothSelfTest`) checks that the battle results screen animates every size, row and page change smoothly with `ResultsSizeAnimator` (no single-frame pop larger than 1/8 of a row's height outside an active curve), across both a live battle end and staged member join/leave, dense/tight, gil-counting, spoils-tray, and gear-exchange transitions (works in both Remastered and `--look=classic`):

- `--results-smooth-clip=DIR` and `--results-smooth-staged-clip=DIR` capture 60 fps `FrameClip` sequences (`frames.csv` + JPEGs).
- `--results-smooth-log=FILE` writes per-frame rect deltas and pop flags to CSV.
- `--results-smooth-observe` logs every jump without failing (for baseline before/after comparisons).
- `--results-smooth-cost` runs 3 rounds × 4 s uncapped for settled and animating states, reporting `BattleEndView` own time, main-thread work minus waits, render/GPU times (mean/p95/p99), and managed bytes/frame.

## Auto battle results

Settings › Game › "Skip battle results in auto battle" (default On; lane B411) makes the battle results go on by themselves while auto battle (F4) is on: Confirm is tapped where the game's results controller reads it (the AP count, the AP and level-up page, the gil panel, the gil count and the closing wait), so the pages and counts pass at once and the room comes back without a press. Nothing the player must answer is taken for them: with the equipment full the gil count and the closing wait are left, so the equipment exchange and its choice are the player's, and the exchange itself is never tapped — with one exception (lane B536): when the equipment is full and every piece won is marked for sale (its own sale mark, or for sale by auto-mark), the skip goes past the exchange without swapping, by the game's own Select, leaving the pieces behind as the game does, and logs one line naming them. Any won piece not marked for sale (or no mark data) and the results stop at the exchange as before; that is the only case the exchange is skipped. In the exchange layout itself, every spoils card that is not Equipment held or Equipment won (gil, items, Stolen) hides, by the one rule in `ExchangeCards`. A script page up at the time (a dialogue, a yes/no) stops the taps too: the game's message windows read Confirm themselves, so nothing is sent while one shows. Off, or with auto battle off, the results wait as before.

- `--auto-battle-results=on|off` overrides the row for one run. A run that ends itself or loads a developer save has it Off unless asked, like `--tutorial-skip`: checks that turn F4 on tap Confirm through the results themselves. With `--bench-auto-battle`, pass `--auto-battle-results=on` to see the skip.
- Each results the skip goes through logs `ffx results: auto battle tapped Confirm at 0xc 0xe 0x18 0x1a; open for N game updates` when it closes; when it left the exchange (above) a second line follows: `ffx results: auto battle left the gear exchange (every won piece for sale); left behind: <pieces>`. While the results are up the host logs `ffx input: FFXU's own input held by the auto-battle results skip`, then `let go by`: the skip's taps reach an unfocused window (lane B332).
- `--selftest-results-load-flash --rlf-mode=auto` (with `--auto-battle-results=on`) fights `--rlf-battles=N` battles with auto battle and never taps in the results: it fails if one stays open 15 s or reaches the equipment exchange with the gear not full. `--rlf-mode=autooff` (with `--auto-battle-results=off`) checks the results wait 6 s with no press, then taps on as a player would. Each battle's line adds `autoTaps=` (the skip's Confirm taps), `resS=` and `resUpdates=` (how long the results stayed), `items=`, `gear=`, `levelUp=` and `ok=`.

## Auto-mark gear for sale (lane B449)

Settings › Game › "Auto-mark gear for sale" (default On) remembers each piece the player marks for sale by what it is
(the `ffxu.equip_marks` fingerprint without its slot: name, owner, weapon or armour, slots and auto-abilities) and marks
the next piece like it for sale as soon as it is in `g_Equipment`: a battle drop, a chest, a purchase, the equipment
exchange, Bribe or Steal alike. No source is hooked. Native keeps `g_Equipment` as the newest update left it
(`ffxu_equipment_watch`, `ffxu_equipment_stamp`, `ffxu_equipment_table`, `ffxu_equipment_record` in
`native/include/ffx_unity_equipment.h`) with a stamp that moves only when a slot changes which piece it holds; the C#
watch (`Runtime/EquipmentMarks/AutoSaleWatch.cs`, driven by `AutoSaleMarks.Tick`) compares the stamp each frame (0 B),
reads the 4,400-byte table only after a change, and marks remembered gear that arrives.

- What is an arrival: a piece the table holds more of than before, in a slot that was empty. That is every path but one,
  since the game puts new gear in the first free slot. A list rebuilt or sorted moves a piece without a copy gained: not
  new gear. The one other path is the results gear exchange (gear won with the inventory full,
  states `0x1c..0x29`): a slot that comes to hold a piece the table had fewer of when the exchange began, that is the
  won piece swapped in where a held piece stood. A held piece swapped out and back is not new gear.
- Never marked: a favourite, gear somebody wears, a slot the game does not count as owned, gear already held when the
  baseline was taken, and any piece that changes where it lies outside the exchange: a piece customized or renamed
  there, an ability taken off it, a list moved up by a sale.
- A kind leaves the remembered list as soon as one piece of it is unmarked or made a favourite (a mod's `set` alike);
  selling pieces keeps it, which is the point of the list. More than 24 slots changing at once is a new inventory:
  only the baseline moves.
- A baseline is taken after the game has stood still a few frames, and again after every load, new game or change of
  save. A table that changes while the game is not still (a map or a scene loading, a map jump, the title), while the
  game's save machine runs, or from the press of a load to the loaded room being shown (the load cover), is never
  compared: the watch waits and takes a new baseline. The log says so once each time (`ffx auto-sale: the
  equipment table changed while ...; not compared, the next table is a new baseline`).
- Gear that arrives while the game is not still (a story gift in a room change, say) is not marked either: that table is
  never compared. The player marks it in the Equip page as before.
- Limit: a full-inventory exchange of a won piece identical to the held one (same name, owner, slots and abilities)
  leaves the table byte for byte the same, and the game's swap state is the cancel's too, so the watch cannot see it
  and nothing marks it; its results row shows `$` all the same.
- The battle results list shows `$` on gear won that will be marked, on the first frame (gear not yet in the inventory
  has no slot to mark, so the row shows what the remembered list will do).
- Each marking logs `ffx auto-sale: N piece(s) marked for sale: slot 40 (name 0x0021)`. The marks file is version 2
  (`remembered` beside `entries`). A version 1 file loads with its for-sale marks as the list and is written as
  version 2 at once; a version 2 file is never seeded again. A file that does not load, or one from a newer FFXU,
  gives what it can and an empty store otherwise, and the next write replaces it.
- Cost: the native watch reads nothing while nobody asks for it (one atomic load an update), and is asked for only
  while the setting is on and something is remembered; then an update with nothing changed is one 4,400-byte read and
  a stamp (about 2,400 ns on x-boss; the native test `an_update_with_nothing_changed_costs_microseconds`), and a frame
  is one native call for the stamp (26-42 ns in two runs; `--selftest-auto-sale` logs it).
- Lua: `docs/modding.md`, "API version 33" (`ffxu.equip_marks.set`, `remembered()`, `remember`, `forget`,
  `equip_mark_changed`).
- `--selftest-auto-sale --devsave=79 --battle=17,0,1 --assume-focus [--auto-sale-shots=DIR]`, run twice
  (`Runtime/SelfTests/AutoSaleSelfTest.cs`). The first run fights an equipment-dropping battle (the results row
  shows no glyph while nothing is remembered), marks the piece won on the Equip page the way a player does, and
  passes when the mark made the kind remembered; its log gives the kind as a
  `--auto-sale-remember=NAME:OWNER:ARMOR:SLOTS:A0:A1:A2:A3` argument. The second run takes that argument (the
  remembered list as the first run's marks file left it), fights the same battle (this first battle drops the same
  piece in every run), and passes when the results list shows `$` on the piece won from its first frame, the piece
  is marked for sale by itself as it arrives, and the Equip page shows it marked. Lines start
  `ffx selftest auto-sale:` (each results row and Equip row with its slot and mark, and the stamp call's cost).

## Manual save round trip

Run two player processes sequentially under `timeout` in private GUI isolation. For both, set `FFX_NO_STEAM=1` and use the same explicit `--data-dir` below `.scratch` (empty before the first run). With private Xvfb pass `--assume-focus`; without a window manager the native input device may not acquire focus. Run `--selftest-saves` first to write a manual Besaid save, then `--selftest-saves=load` to check loading that save from the title menu. Keep the resulting private test folder out of git.

## Battle Sensor and Scan check

`--selftest-sensor[=none|on|scan]` (`Runtime/UI/Battle/SensorSelfTest.cs`, lane B48) verifies Sensor and Scan in FFXU's battle HUD (both Remastered and `--look=classic`):

- Default (`--selftest-sensor --devsave=10 --battle=6,0,0 --party=01000504ff020306 --language=en --assume-focus`): aims at a fiend without Sensor (fails if HP or help shows), then summons Valefor and aims again (fails unless HP/MaxHP and Sensor help show).
- `--selftest-sensor=none --devsave=7 --battle=6,0,0`: aims without Sensor and verifies nothing shows.
- `--selftest-sensor=on --always-sensor=on --devsave=7 --battle=6,0,0`: verifies Always-on Sensor (lane B281) reveals HP and Sensor help on a save with no Sensor weapon in the party (`--always-sensor=on|off` or bare `--always-sensor` overrides Settings › Game › Sensor).
- `--selftest-sensor=always-toggle --devsave=7 --battle=6,0,0`: aims without Sensor (asserts hidden), cancels aim, opens Settings › Game, toggles the Sensor row from Off to Always on, resumes, and aims again (asserts HP and Sensor help show live without a restart).
- `--selftest-sensor=on`: verifies Sensor on a battle that already has a Sensor weapon (e.g. `--devsave=12 --battle=34,0,0`) or a `--loadpack` save (e.g. save 51 `bsil05_50` Valefor vs Garuda, with `--sensor-walk`).
- `--selftest-sensor=scan --devsave=52 --battle=34,0,0 --party=03010504ff000206`: casts Kimahri's Scan, checks the Scan popup window, closes it, and checks that aiming at the scanned fiend afterwards shows HP, affinities, active status and help.
- Lane B387: the Scan popup has an X at the top right (`#battle-scan Button.scan-close`) whose click taps the game's Confirm, as this check's own close step does, once per showing of the window (the game reads that key only once the window is fully in: `SensorTests.ScanXSendsOneConfirm…`, a click while it slides in is answered then, one while it slides out sends nothing); and wherever a battle status chip shows Doom, it reads `Doom (N)` with the battler's countdown (`BattleStatuses.DoomChipCount`, the count B375's over-head badge reads): the aiming box's pill and the target list's tag. Both are EditMode checks (`SensorTests.ScanWindowHasAnX…`, `BattleStatusChipTests`); a plain `Doom` means the count is not known (a view from before the counters, or 0).
- Overkill line (lane B319): wherever the checks read the HP they also read the overkill line. Each aim's `ffx sensor:` log line carries `overkill=<threshold> line='Overkill <n>' noOverkill=<bool> monster=<id> kernel=<n> box=<w>x<h>`, and the Scan popup's carries `overkill=<n> line='Overkill <n>'`. The check fails when the line is not what the state formats, when the overkill row's visibility disagrees with whether a line is shown, and, unless the battle has `NO_OVERKILL`, when the threshold differs from the aimed fiend's monster record: its `overkill` value is read from the game's files by the enemy editor's reader (`FfxGame.EditorMonsterGet`, on a worker, at most 15 s). Pass `--sensor-cycle` to step the aim to a second fiend, verify its overkill and assert the box width stays unchanged (`sensor-on-2-<look>.png`). A `--loadpack` that edits that record therefore fails the check.

Pictures go to `--sensor-shots=DIR` (under the data folder). Fails in about 5 s if updates freeze or an open menu stalls.

## Battle cameras (lane B52)

The game has no idle camera cycle: a battle's formation script switches on the lowest present actor's id and sets one
static shot (one per aeon and a default for the party, which is last in the list), so the "ambient cameras" a battle
has are those shots (Besaid's `bsil07_00`: nine). `Runtime/UI/Battle/BattleCameras.md` says how the native side reads
them and how a pick is made.

- `--battle-camera-trace` logs, per battle, the list once and every change of the shot showing (the pick, the eye, a
  request waiting, a move under way).
- **A duel's camera** (lane B624, `Runtime/UI/Battle/BattleCameras.md`): `--duel-camera=off` leaves a run the game's own;
  `--duel-camera-trace` logs the least room anybody had to the picture's edge in each action, and
  `--duel-camera-shots=DIR` saves four pictures a second.
- **Battle camera controls** (Settings › Game, Off by default; `--battle-cameras=on|off` for a run): a small indicator at
  the top middle of a battle ("Camera 3 / 9", "Camera · auto"); hovering or clicking it opens a slim bar with previous,
  the camera's number and who it was made for, next and Auto. `.` and the pad's L3 step forward (Settings › Controls).
  With the setting off nothing of the battle's cameras is read, written or drawn. The bar's Free button (and `F`, as
  bound) turns the free camera on; the bar says "Camera · free" whenever the battle's camera is the player's, a Free
  asked in the field and carried into a battle included, and Auto or a picked camera gives it back (lane B547).
- `--selftest-battle-cameras --devsave=7 --battle=6,0,0` (the flag turns the toolbar on) steps through every camera
  twice, the first two steps through the key and the pad's L3 pressed on devices the check adds: the second time each is
  checked against where it was learned, by the module, by the state API's camera and by the scene's. It then holds the last camera through one attack, checks the pick is back when the attack ends, sets auto
  and checks the game's own camera returns, then that a step works again. `--camera-shots=DIR` saves a picture of each
  camera and of the toolbar open (their names take `--camera-tag=NAME`); `--camera-clip=DIR` records every frame at
  60 fps (`frames.csv` + JPEGs; encode with `ffmpeg -framerate 60`). Fails in about 5 s when a step or a window stalls
  (40 s while a battle opens, a message window waits or an action plays).
- `--camera-cost=SECONDS --devsave=7 --battle=6,0,0` (instead of the check's flag, and without `--battle-cameras`: it
  switches the setting itself) measures what the toolbar costs in a battle that waits for a command: four phases (off, on,
  on with the bar open, off again), each SECONDS uncapped, logging per phase the main thread's work (its time less its
  waits), the render thread's and the GPU's, each as mean, p95 and p99 (`ffx camera-cost: ...`), then the toolbar's own
  code per update and per frame. Run it on x-left with `--exclusive` and cite the run's `GPU during the run` line.
- `--selftest-battle-free-camera --devsave=7 --battle=6,0,0 --assume-focus` (lane B497; the flag turns the toolbar on,
  and since lane B528 that is all the free camera in a battle needs) checks the battle's free camera once the battle waits for a command: F (on the check's own
  keyboard) turns its controls on (Free drawn from the battle's pose, the toast up, the input withheld, the battle's
  update counter still running, not paused), W moves it, P pauses it (the paused toast) and P again resumes it, F again turns the controls off (the camera stays, no toast, the bar says
  "Camera · free"), confirm and cancel open and close the battle's menu, Auto gives the camera back, and (lane B528)
  the bar's Free button turns the controls on (lit) and off again the same way. With the controls off, or with
  `--battle-free-camera=off`, F is refused and a short line low on the screen says why.
  `--camera-shots=DIR` saves `battle-free-{toast,moved,paused,controls-off,menu}-<look>.png`; `--free-camera-cost=SECONDS`
  first logs the main thread's work with the option off, on (controls off) and off again
  (`ffx selftest battle-free-camera: cost ...`).

```
tools/xleft.sh run --timeout 170 -- --devsave=7 --battle=6,0,0 --language=en --assume-focus \
  --selftest-battle-cameras --camera-shots=camera-shots --camera-tag=besaid6
tools/xleft.sh run --timeout 170 -- --devsave=7 --battle=8,0,0 --language=en --assume-focus --width=960 --height=720 \
  --look=classic --selftest-battle-cameras --camera-shots=camera-shots --camera-tag=garuda8-4x3
tools/xleft.sh run --exclusive --timeout 200 -- --devsave=7 --battle=6,0,0 --language=en --assume-focus --camera-cost=8
```

## Level import (editor only)

An editor tool for finding a room's meshes, materials and textures (lane R6 uses it to find Besaid's foliage). It runs
`ffx-import --out .scratch/level-import map <level>` on the game found by `FFX_GAME_DIR` (else `tools/find-game.sh`),
then loads the room's `.glb` with glTFast into a new untitled scene, with the player's classic materials
(`ClassicMaterials.Apply`), at the player's map scale. Each renderer is named `<mesh> [mat N: <texture file>]`.
The importer is `FFXU_IMPORT_BIN`, else the shared Cargo target's `release/ffx-import` (build it with
`cargo build --release -p ffx-import` in `native/`). The code is the editor-only assembly
`Assets/FFXU/Editor/LevelImport/` (`FFXU.Editor.LevelImport`).

- **FFXU › Level import › Import room...** asks for a level path or name (`/map/bsil/bsil03/`, `bsil03`) and opens the
  browser when the import is done.
- **FFXU › Level import › Browser** lists the room's materials: index, texture, effect, alpha mode, blend, two-sided,
  triangles, renderers, a thumbnail and the foliage census class when `.scratch/foliage/census/<room>.json` exists
  (`tools/foliage-census.py`). A text filter and a "Foliage only" toggle narrow the list; **Select** selects the
  renderers that use a material and frames them in the Scene view. The list is kept in memory only: after a script
  reload, import the room again.
- **Batch:** one line per material (index, texture, census class, alpha, triangles) and a summary line
  (`FFXU level import: <room> (<level>): N materials, ...`), then the editor exits 0 (1 on a failure). Through the
  locks, as `tools/unity.sh` runs the editor (use its mirror, `.scratch/unity-mirror/FFXUnity`, when the project is
  open in an editor):

  ```
  flock .scratch/unity.lock tools/capped.sh nice -n 15 unity run <project> --log-file .scratch/level-import.log --no-tail -- \
      -nographics -executeMethod FFXU.Editor.LevelImport.ImportBatch -ffxuRoom /map/bsil/bsil03/ [-ffxuOut <dir>]
  ```

**It never ships.** Everything the import writes is in the ignored `.scratch/level-import/` (an `-ffxuOut` under
`Assets/` is refused), the scene is never saved, and every imported object, mesh, material and texture is marked
not to be saved. The build guard (`LevelImportBuildGuard`, an `IPreprocessBuildWithReport`) fails any player build when
an asset under `Assets/` is a `.glb`, `.gltf`, `.dds` or `.ktx2`, or when a scene or anything a scene uses has a path
through `level-import` or `.scratch`; on a pass it logs `FFXU build guard: no imported level in the build`. The
EditMode tests `LevelImportGuardTests` cover the rule (`LevelImportGuard.Forbidden`), check the project, and read a
sample census.

## Foliage census (lane R6)

`tools/foliage-census.py --out .scratch/foliage/census --import-dir <dir of .glb>` (or room `.glb` files as arguments)
reads rooms exported by `ffx-import map` and scores every material by what it does (alpha cut, blend, two-sided),
what its texture looks like (the share cut away, how ragged the cut's edge is, the share of green and yellow-green
texels, saturation) and the shape of its meshes (how upright, how tall). It writes per room a JSON list of every
material with its measures and class (`leaf-card`, `frond`, `grass-card`, `ground-grass`, `other`), a contact sheet
of the candidates' textures, and `summary.json`. The thresholds are the runtime's (`Runtime/Look/Foliage/FoliageRules.cs`):
keep them in step. Everything it writes is derived from the game: keep it under `.scratch/`. The level import's
browser shows the class next to each material when the room's census JSON exists.

```sh
export FFX_GAME_DIR="${FFX_GAME_DIR:-$(tools/find-game.sh)}"
for r in bsil/bsil00 bsil/bsil03 bsvr/bsvr00; do .build/cargo-target/release/ffx-import --out .scratch/foliage/import map /map/$r/; done
tools/foliage-census.py --out .scratch/foliage/census --import-dir .scratch/foliage/import/map
```

## Scene census (lane B404)

`tools/scene-census.py --out .scratch/scene-census [room ...]` sorts every material of every 3D room (or the rooms
named) into kinds of surface: sky, painted backdrop, water, light; ground by type (soil, grass, sand, rock, crystal,
ice, wood, paving); wall, trunk, mound, canopy, crystal tree, crystal foliage, undergrowth, prop. It is the offline twin
of `Runtime/Look/Flora/SceneClassifier.cs`: the same facts and thresholds in the same order (keep them in step). Per
material it reads what the material draws as (water, additive, blended, scrolling, the game's ice shader, the runtime's
sky test), its texture (`tools/foliage-census.py`'s measures), and where its geometry sits: height range, upright
share, level area, welded islands, and its distance and height from the walk mesh (`ffx-import gamedata`). It writes
`rooms/<key>.json`, `summary.json` and, with `--sheets`, a contact sheet per room with the textures grouped by kind.
Battle maps (`/btlmap/`) are skipped: they have no walk mesh. After a rule change, `--reclassify` applies the rules to
the saved facts in seconds and prints every material whose kind changed; `--table docs/scene-census.md` rewrites the
census tables (numbers and names only). Everything else it writes comes from the game: keep it under `.scratch/`.

```sh
export FFX_GAME_DIR="${FFX_GAME_DIR:-$(tools/find-game.sh)}"
tools/scene-census.py --out .scratch/scene-census --sheets          # every 3D room, about 15 minutes at 6 jobs
tools/scene-census.py --out .scratch/scene-census --reclassify      # after a rule change
tools/scene-census.py --out .scratch/scene-census --table docs/scene-census.md
```

## Foliage check (lane R6)

`--selftest-foliage=DIR --devsave=N` (dev builds, on the test box): in each room it reaches, the same held frame in
the classic look and the foliage look (`NN-room-classic.png`, `NN-room-foliage.png`), and `report.txt` with what the
rules found. `--foliage-walk=20,41` walks on to those maps first (a picture pair in each); `--foliage-turn=DEG` turns
the third-person camera for the pictures; `--foliage-clip=S` keeps every frame at a 60 fps cap for S seconds while
the leader walks (`clip/0000.jpg`..., `ffmpeg -framerate 60`); `--foliage-cost=S` measures the look on against off,
S seconds a phase, uncapped (use `--exclusive`). Fails when a Besaid room has no plant. See
`Runtime/Look/Foliage/README.md`. `--foliage-r12` (lane R12) captures `classic`, `before-r12` (R9 Remastered),
`path-only`, and `after-r12` (full R12) pictures plus `paving` and `vines` views and measures R12's incremental
`classic` / `before-r12` / `+path-detail` / `+vines` cost (mean, p95, p99); `--foliage-orbit-clip=S` captures S seconds
at full resolution and 60 fps while orbiting the third-person camera (`orbit-clip/0000.jpg`...); `--vines=on|off` and
`--path-detail=on|off` override those live Graphics rows for a run.
Lane B141: every room line also gives `pop-in Nf uncovered before the reveal (hold M ms)`: the frames the room was
drawn, not covered, before its foliage appeared, and how long the reveal hold kept the game under the cover.
`--foliage-popin-check` fails a planted room with N above 0; `--no-foliage-hold` turns the hold off (the before run).
Lane B404: in a room with a region set (Macalania's crystal pieces), `--foliage-cost` adds a last `+crystal` phase:
the set is off in every phase before it, so `+crystal` minus `+detail` is the set's own cost. `--flora-crystal=off`
(the set off), `--flora-set=default` (the general flora in a region that has its own set) and `--flora-set-log` (one
`ffx flora set:` line per material: kind, facts, pieces) are in `Runtime/Look/Foliage/README.md`.
Lane B578: the Moonflow (`genk*`) has its own set: `--moonflow-look=native|lush|field` (the room's own lilies,
blossoms, reeds and bank plants re-instanced; twice as many plus generated clumps; none), `--flora-moonflow=off` (the
copies off) and its `moonflow <look>:` log line are in `Runtime/Look/Foliage/README.md`.
Lane B550: in a room with hero pieces (`Resources/Heroes/placements.txt`), `--foliage-cost` adds a last `+heroes` phase:
the pieces are off in every phase before it, so `+heroes` minus the phase before is their own cost.
`--heroes=off|a,b` and `--hero-dir=DIR` are in `Runtime/Look/Foliage/README.md`.
The cover is the game's room fade (screen filter slot 4); a room the game entered under it keeps the black until FFXU
shows the room and its foliage is ready. `--foliage-distance-ab=S` compares the 1x and 2x fade distances in each room:
`dist-1x`/`dist-2x` pictures (also per `--foliage-cam` view) and S s of each, two rounds, with main-thread work,
render thread and GPU (mean, p95, p99). `--foliage-distance-scale=F` runs at another scale.
Lane grass-cull: `--foliage-view-cost=S` measures the plants by where the camera looks: from the game's camera, along the
thickest grass and away from it, with ambient occlusion on and off, S s of each in two rounds, once with only the plants
in view drawn (`seen`) and once with every plant (`all`): main-thread work (timed over the player loop, as `--bench`
does), render thread and GPU. Before it, held pictures of both kinds at one wind clock, compared pixel by pixel.
Lane B295: each room line also gives `moss Nm (K sand refused)`, `desert yes/no (sand F)` (the share of level floor
that is sand) and `sea allowed/refused` (the seabed flora gate). `--flora-legacy-b295` (dev builds) turns the sand,
desert, sea-flora and camera-view-fade rules off, so one player gives the before and after pictures.
`--foliage-any-state` lets the self-test settle without player control, for rooms the game enters in a cutscene
(Via Purifico); the pictures then come from the game's own camera or `--foliage-cam` views.
A `--foliage-cam` view whose tag starts with `@` (lane B401, `@near:0,6,-30,0,0,0,40`) takes its eye and target as
offsets from the party leader, so a picture can frame the leader's shadow on the plants.
Lane B548: `--foliage-cam-clip=S` also records S seconds of each `--foliage-cam` view at 60 fps with the game running
(the wind on Macalania's lake), into `<prefix>-<tag>-clip/0000.jpg`... (`ffmpeg -framerate 60`).
Macalania's frozen lake (B548): `--flora-lake=subtle|new|strong|ice|wind|snow|a,b,c` sets the deep ice, wind and snow
strengths (each 0..2; default the subtle look .6, .55, .65 since B559, `new` = B548's 1, 1, 1);
`--flora-lake=off` (or `classic`) leaves the game's own lake surfaces; `--flora-lake=masks` draws the masks instead (red ice, green snow, blue deep cracks);
`--crystal-look=current` brings back round 2's crystal pieces on the lake. `--flora-set-log` adds one
`ffx flora lake:` line per room (lake or not, materials, triangles and kinds).
Lane B558: each `--foliage-cost` phase line ends with `draws N, setpass N`, the phase's mean Draw Calls and SetPass
Calls counts (the SRP Batcher check). `--lake-cuts=off` turns off the lake's far-distance cost cuts, and
`--lake-warm-gate=off` gives warm ground the lake copy again (before runs).
Lane B427: `--foliage-after-battle=win|flee|auto|retry|f7|load|leak20|all` (with optional `--foliage-jump=MAP[,ENT]`,
`--battle=F,G,N`, `--foliage-speed=S`, `--foliage-battle-cost=S`, `--foliage-expect-cold`) tests every battle-return
path frame-by-frame (Remastered and Classic), writing per-frame CSVs and frame-strip PNGs and verifying that kept field
foliage, grass, flora, and moss resume on frame 0 without pop-in or rebuild, evict cleanly on F7/load/quit, leak zero
RTs/meshes/materials over 20 battles, and rebuild cleanly under cover on cold returns; `--foliage-legacy-battle-rebuild`
(dev builds) restores pre-B427 teardown on battle entry for before/after and battle-cost comparisons.
The census measures each texture's `sand_share` and `mean_lum` and each material's level `floor_area` for the same rules.

## Build speed and the build locks

- **The quick compile check.** `tools/unity.sh check` uses `dotnet` over the generated project files when their stamp is current (source file set, asmdef/asmref/rsp, package and project settings), with only the checkout's light `.scratch/quickbuild.lock` and no machine-wide build or Unity slot. A stale stamp falls back to the editor and says why; `FFXU_UNITY_CHECK_MODE=quick|editor` forces a path. A broken C# file is reported by both paths as `error CS...`. `tools/unity.sh quickbuild` uses the same light lock but does not fall back. Run `tools/unity.sh csproj` once (and after asmdef/package/file-set changes) to write the stamp. `check` prints `FFXU compile ok (dotnet: N projects, Ts)` on the quick path.
- **Slot history and holders.** Every build-slot and Unity-slot wait/hold is appended to the main tree's `.scratch/build-lock.log` (TSV: time, event, lock, PID, worktree, slot, wait, held, command). A waiting message prints the current holders' worktree, command and age. `FFXU_BUILD_LOCK_LOG` moves the log for tests. Owner files beside the lock files carry the worktree/command; `lslocks` covers older jobs. A holder from before logging shows its process command. The lock is taken in the order build then Unity, and the release is logged when the script exits.
- **Filtered tests go first.** `tools/unity.sh test EditMode <filter>` (and PlayMode) leaves a small-job ticket in `.scratch/build-small-next/`; ordinary build waiters hold back while a live ticket exists. The slot count and the 18 GB cap do not change, so this is priority, not a third editor. A progress build's `--priority` remains above it.
- **Player reuse.** `tools/unity.sh build linux64` records the full build's non-C# inputs and managed C# hash. When nothing changed since that build it says "up to date" and runs no build (no build/Unity slot). Any change, C# included, makes a full build: a `dotnet` compile is not Unity's player compile (no IL post-processing such as Burst job registration, and `RuntimeInitializeOnLoads.json`/`ScriptingAssemblies.json` stay old, so a new `[RuntimeInitializeOnLoadMethod]` would never run). Patching the changed managed DLLs into the previous Mono player is there only behind `FFXU_UNITY_PATCH_DLLS=1`, for C#-only experiments that add no startup method or job. `FFXU_UNITY_SOURCE=head` and `FFXU_RELEASE=1` always build in full. `--scripts-only` requires reuse; `--full` forces the editor. `tools/xleft.sh sync` uses `--checksum`, so only content changes transfer and an unchanged native plug-in is not sent again; an interrupted sync keeps the old files (`--partial-dir`, `--delay-updates`).
- **Warm new worktrees.** `tools/wt.sh new` copy-on-write seeds the lane's ignored `Library/` from the main tree's mirror (when it is not in use) and copies generated project files plus their stamp only when the lane's own sources validate against them. A stale generated set is removed, leaving the warm Library for the editor fallback. `FFXU_WT_SEED_LIBRARY=0` turns both seeds off.
- **Native build metadata paths.** `native/ffx-unity-core/build.rs` resolves `upstream/ffx-rust`'s real HEAD, refs and packed-refs paths with `git rev-parse --git-path`. A worktree's `.git` is a file, so a literal `.git/index` (or another missing metadata path) makes Cargo rerun the script on every build. The script reads no state from this checkout's own index, so it does not watch that index at all; Cargo already tracks the crate's source files. Upstream metadata is still watched, so the embedded ffx-rust commit and symbol table update when the submodule's commit changes.
- **Native tests (`tools/native.sh test`) and clippy (`tools/native.sh clippy`).** `test` runs `ffx-unity-core`, `ffx-import`, and `ffx-state-cs` tests with `FFX_GAME_DIR` (auto-discovered via `tools/find-game.sh` when unset; fails immediately if configured to a missing/invalid folder; `FFX_GAME_DIR=""` skips game-gated tests and prints `native test: N game-gated tests skipped: no game folder` at the end); pass `linux --test <name>` or `-p <crate>` to narrow the run. The test executables are compiled under the shared Cargo target lock and copied to a private temporary directory; the lock is released while the copies run, with each test's package directory as its working directory and the same arguments, environment and output as Cargo would use. Library doctests are compiled and run under the target lock before it is released; their output is replayed after the unit tests. `clippy` lints the same three crates in one Cargo call (`--all-targets -- -D warnings`).
- **x-boss player hold queue (`tools/xleft.sh`, `tools/xboss-hold.sh`, lanes B308/B342).** While the newest `HOLDS`/`RELEASED` line in ffx-multiplayer's queue file (`/data/ff33-wt/notes/mp-common/queue-when-24-25-free.md`) is `HOLDS`, at most one FFXU player runs on x-boss at a time. Outside a hold, no ticket is taken and each run holds `~/.ffxu-mp-hold.lock` (fd 7) shared (`flock -s`). Under a hold, a waiter takes a monotonic ticket in `~/.ffxu-mp-hold.q/` (`0-<seq>` when `FFXU_XBOSS_PRIORITY=release`, `1-<seq>` otherwise, recording its PID, `/proc` start time, `FFXU_XBOSS_NOTE` / lane name and optional `data_dir`/`player_pid` metadata under a short `.counter.lock` flock). The lowest live ticket takes `~/.ffxu-mp-hold.lock` exclusively (still waiting for any player that started before the hold), records itself as `.holder` and drops its ticket; dead/zombie entries or entries whose `tmc` instance or player PID exited past `FFXU_XBOSS_HOLD_GRACE` (default 15 s) are skipped and removed in the scan, and `EXIT`/`HUP`/`INT`/`TERM` traps remove the waiter's ticket and holder record and close fd 7. On x-boss, `tools/xleft.sh` closes fd 7 in the `tmc` child (`7>&-`), redirects `tmc` output to `$run/runner.{out,err}` while fd 7 is open, caps the held phase at `--timeout` + `FFXU_XBOSS_HOLD_MARGIN` (default 60 s, plus a watchdog), and calls `xboss_hold_release` right after `tmc` returns before replaying `runner.{out,err}` to the ssh pipe with a short flush cap (`FFXU_XBOSS_HOLD_FLUSH_TIMEOUT`, default 5 s). Waiting prints `ffx-multiplayer holds x-boss: one FFXU player at a time; you are <N>th in line (next: <note>)`. A `RELEASED` line ends the wait for every queued waiter (they drop their tickets and fall back to the shared lock). `tools/release.sh` sets `FFXU_XBOSS_PRIORITY=release` so release checks run ahead of lane waiters, FIFO among equal priority. Unit tests on scratch files: `bash tools/tests/test_xboss_hold_queue.sh`.

### Building on x-left (lane B556)

`FFXU_UNITY_HOST=x-left tools/unity.sh build linux64` (and `check`, `test EditMode <filter>`, `settings`, `csproj`)
runs the Unity editor on x-left instead of here, so the editor's memory and CPU come from the host. Unset,
everything is exactly as before (local editor, mirror, quick check). The run takes this machine's build and
Unity slots only once the host's editor lock is free, and gives them back if it loses the race for that lock or
finds it taken again after its project sync (lane B566): a run that only waits for another lane's editor on x-left
holds no slot here, so local builds and editors are not queued behind it. The slots queue is not bypassed. A slot
a caller handed down (`tools/release.sh` runs the script inside its build slot) stays the caller's: the run never
gives it back or takes a slot a second time. The machine-wide slot history (`build-lock.log`) has one `acquired
unity-host.lock` line per take and a `released` one per give-back and at the end.

- **What is sent.** The project (`unity/FFXUnity`, the same file set the mirror sync copies: `Assets/`, `Packages/`,
  `ProjectSettings/`, including the native plug-in under `Assets/FFXU/Plugins/` — the `.so` built here; Rust is
  never built on the host in this lane) is rsynced to the checkout's folder on the host:
  `/data/shared/ffxu-runs/<checkout>/project/` (or `$FFXU_XLEFT_DIR` when set, the same folder `tools/xleft.sh`
  uses). Its `Library/` stays there and warm between runs; a lane that deletes its folder pays a cold import.
  `FFXU_UNITY_SOURCE=head` sends the committed project at HEAD, with the working tree's plug-ins, as the mirror
  does. The folder name must be an absolute path of plain names (letters, digits, `. _ + -`), three folders or
  more, in `FFXU_XLEFT_DIR` as in `FFXU_XLEFT_BASE`: the sync mirrors the project with `--delete` into it, so an
  odd name is refused (exit 2) before any lock, sync or ssh.
- **The trees tests read above the project** (lane B566). `native/`, `docs/` and `tools/` (those the checkout
  has) are sent beside the project, as `native/` is beside `unity/` in a checkout, from the working tree or from
  HEAD with the project. EditMode tests compare code with native sources and with the docs; without them one
  failed on the host (2026-12-20, `cheats.rs not found above .../project/Assets`). The game's data is never
  among them.
- **One editor on the host.** One flock for the whole host, `/data/shared/ffxu-runs/.unity-host.lock` (under
  `$FFXU_XLEFT_BASE` when set), whatever checkout asks. It is taken inside the editor's own ssh session, so a
  caller killed here cannot leave it held for ever: an editor already running finishes by itself (nobody on the
  host is told), and a caller killed while it waits for the lock leaves nothing there and starts no editor. A
  second run waits and prints who holds the lock; `.unity-host.lock.holder` on the host names the checkout, the
  method and the editor's own PID and start time. A hung editor is ended by the time limit below; to end one
  sooner, read that file and kill exactly that PID on the host. Never touch another user's processes on the
  host (Trackmania runs there). A run that keeps losing the race for the lock with nobody ahead (the host's
  script answers "taken" five times in a row without another job's holder ever being seen) stops with
  `Kept losing the race for the editor lock` (exit 1); a race lost to a job that was seen holding the lock does
  not count, so a queue of lanes each gets its turn.
- **A display for the editor** (lane B566). The editor on the host has no display server (an ssh session), and
  `UnityEngine.Screen`'s monitor calls crash it there (SIGSEGV in `GetDisplayLayout`, caught when the Settings
  pages were built). Two guards: the run starts a private Xvfb on a free display number (`-displayfd`; started
  and stopped by the run, checked to be installed first, `FFXU_UNITY_REMOTE_DISPLAY=0` turns it off), and the
  menus ask Unity about the display only through `FFXU.Runtime.UI.DisplayServer`, which answers without
  asking on Linux with neither `DISPLAY` nor `WAYLAND_DISPLAY` (`DisplayServerTests` fails on a direct `Screen`
  monitor call under `Runtime/UI`). Without a display the Monitor row says Current and the sizes fall back to
  the window's own.
- **Quoting.** ssh joins its arguments with spaces and the host's login shell (zsh on x-left) parses the line
  again, so every remote argument is single-quoted by `remote_quote` in `tools/unity.sh`. `printf %q` is not
  safe there (`=ls` becomes a path). New remote calls go through `remote_ssh` and `remote_rsync` only (BatchMode,
  no prompt to wait on); `tools/tests/test_unity_remote.sh` fails on anything else.
- **What comes home.** The player (`$FFXU_PLAYER_DIR/linux64`: fetched into `linux64.fetch.*` beside it and
  swapped in only when the executable and `FFXUnity_Data/Managed` are both there, so a cut-short fetch never
  replaces the old player and is never stamped as built), the editor log (`.scratch/unity-*.log`, fetched when the
  run fails too, judged exactly as locally) and the test results XML (into a temp folder first, copied home only
  when whole). Exit codes pass through. A remote test run also tees the editor's whole session into a
  `.scratch/unity-EditMode.XXXXXXXX.log` here (its path is printed as `Unity Editor output (remote x-left): …`).
- **Time limit** (lane B566). `FFXU_UNITY_REMOTE_TIMEOUT` (seconds, default 3600, `0` = none) bounds one
  remote run from its start; a cold x-left compile takes 20-30 minutes (27:46 in lane B566). At the limit the
  host script ends only that run's editor, by the exact PID it recorded (`TERM`, `KILL` after
  `FFXU_UNITY_REMOTE_KILL_GRACE`, default 20 s), stops the Xvfb it started, frees the host lock and exits 124,
  which `unity.sh` reports as `FAIL: the editor on x-left did not end within Ns (FFXU_UNITY_REMOTE_TIMEOUT)`.
  Other processes on the host are never touched. Whatever else ends the host's script after it took the lock (a
  signal, an error of its own) ends that run's processes and stops its display the same way. A results XML the
  editor finished writing before it hung still decides the verdict. The same class here: a local test run's
  editor that wrote its results and has not exited `FFXU_UNITY_EXIT_GRACE` seconds (default 120) after the file
  stopped growing is ended too, and found by its command line, whatever its process name (2026-12-20: looked for
  by the name `Unity`, which the editor started through the CLI does not have, a hung one held its checkout's
  editor lock for 12 minutes).
- **Clear FAIL lines** (lane B566). A missing or 0-byte results XML and an unfinished one (`no </test-run>`)
  each end a test run with one `FAIL:` line that says which, locally and remotely, whatever the editor's exit
  status (one that failed without crashing, as after a compile error, came home as its status alone before the
  review of B566). An editor crash (`Caught fatal signal`) remotely ends it with `FAIL: the Unity editor crashed`,
  quoting the crash line and the first stack frames, ours named (locally the editor's own crash output stands
  above the line about its results). A real failing test keeps exit 3 and its own lines. A value that is not a
  whole number in `FFXU_UNITY_REMOTE_TIMEOUT` or `FFXU_UNITY_REMOTE_KILL_GRACE`, or not `0` or `1` in
  `FFXU_UNITY_REMOTE_DISPLAY`, is refused with exit 2 before any lock, sync or ssh.
- **Refused on a remote host** (exit 2, before any lock, sync or ssh): `FFXU_BACKEND=il2cpp` (Mono there; IL2CPP
  here), `build win64`, `open` and `configure-splash` (no remote form). Differences that are not refusals: there
  is no quick `dotnet` check on the host (no SDK there), so `check` means the editor on the host; player builds
  are always full (scripts-only patching compiles against the local generated projects). Warnings the editor
  writes into the host's copy (`Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset`) never come home; the
  local tree is untouched by a remote run except `.scratch/` logs, the fetched player and the build stamps.
- **Release builds.** `FFXU_UNITY_HOST=x-left tools/release.sh NNN SLUG` runs the EditMode tests and the Linux
  player on x-left (native stays here); the fetched player lands in `.build/release-NNN/linux64` as usual, so the
  smoke syncs are unchanged. `--dry-run` prints the remote plan line, and only with the variable set.
- **Fall back here** when the host has no editor/sign-in yet, the host lock queue is long, or a step needs the
  local-only paths above: just unset `FFXU_UNITY_HOST`. The host's sign-in is the owner's step (the `unity auth`
  and `unity license` commands on the host); never run those for someone else, and never read the host's sign-in
  or licence files.
- Unit tests, no box touched, the real `tools/unity.sh` on a simulated host (`tools/tests/lib_unity_fake_host.sh`:
  ssh stub that parses the line with a fresh shell, zsh where installed; rsync stub; a fake `unity` that can
  crash, hang or write no XML; a fake Xvfb; real flock):
  - `bash tools/tests/test_unity_remote.sh` covers quoting, the file set, the host lock, verdicts, the test
    filter, the local path without the variable, refusals, the player fetch and the HEAD export.
  - `bash tools/tests/test_unity_remote_guards.sh` (lane B566) covers the settings refusal, no local slot while
    the run waits for the host (before its sync and after it), a lost race for the host lock, a queue of lanes,
    a slot handed down by a caller, the time limit (the editor ended by its PID, an editor that ignores `TERM`,
    a dead caller, a finished XML at the limit), the private display (default, a chosen one, Xvfb failing or
    missing), the crash and results-XML verdicts, and a host script that fails after it started its display or
    has nobody to write its notes to.
  - `bash tools/tests/test_unity_exit_status.sh` (lane B566) runs every success path, local and remote, as a
    script's last command and as `main ... || rc=$?`, and scans `tools/unity.sh` and `tools/release.sh` with
    `tools/tests/and_tail_scan.py`: a `condition && command` list must never be the last command of a function,
    directly or through the blocks it ends (an if branch, a loop body, a case arm, a group), since under `set -e`
    its false side then fails the whole run. The scan is itself tested on known good and bad shapes and on lists
    planted into copies of the two scripts.

## Progress builds (`tools/release.sh`)

`tools/release.sh NNN SLUG` builds and checks a progress build from the checkout's HEAD; `tools/release.sh --publish
NNN SLUG` then writes `/data/progress/ffxu/NNN-SLUG/` (`FFXU_PROGRESS_ROOT` moves it), reflinking unchanged `linux64/`
files from the newest previous progress build (and changed files from `.build/release-NNN/linux64`) via `FICLONE` when
the filesystem supports reflinks (falling back to regular copies otherwise). `--dry-run` prints the plan,
with what will be skipped and why, without building; `--full` (or `--no-cache`) runs every step. The lead writes the README text
(`.scratch/release-NNN-README.md`, with `COMMIT`, `CHECKED_BLOCK` and `CHECKS_OPEN` to fill), the checked block
(`.scratch/release-NNN-checked.md`) and the new entry of `.scratch/progress-CHANGES.md` (with `commit \`COMMIT\``).

- **Steps.** The build lock; the plug-in and the Linux player from HEAD (`FFXU_UNITY_SOURCE=head`, into
  `.build/release-NNN/linux64`, retried once); the early copy; the tests that are not proven yet; the smoke checks. Each
  step is logged in `.scratch/release-NNN.log` (`== HH:MM:SS step`), and a table of step times ends it.
- **The early copy.** Before any test starts, the log and the terminal say `PLAYABLE NOW: cd PROGRESS/preview-NNN-SLUG &&
  ./ffx.sh`. Its README says that it is not verified, and later how the tests ended. It is not build NNN: numbering, the
  launcher and reflink source of `--publish`, and `tools/clean.sh` only look at `NNN-*` folders. `--publish` removes it and
  those of earlier numbers, except one that a running player uses (the next publish takes that one).
- **Reused when proven**: see "Test buckets" below. The plug-in is not built again when the installed one is a recorded
  build of the same sources. The player build and the smoke checks always run.
- **Flaky tests.** Up to five failed tests are run again once, alone; if they pass, the release goes on and logs them in
  `.scratch/release-NNN/flakes.txt`. That bucket gets no stamp, so the next release runs it again.
- **The build lock.** The release takes it once for all its build steps (the tools it runs inherit it) and gives it
  back before the smoke checks. Waiting, it goes first: its PID and start time are in `.scratch/build.lock.next`, and
  other takers (`tools/shared.sh`) hold back while that process lives (a dead release's entry, or its PID reused, blocks
  nobody). A running job is never interrupted.
- **Smoke checks, all at once**, each its own hidden run (`tools/xleft.sh run --headless --fresh --timeout 300`, `120`
  for `menu-open`), waited on by exact PID: on x-left (three hidden slots) the quick camera check
  (`--selftest-ops-cameras=quick`), Besaid's developer save 7 and Swordplay in battle 6; on x-boss the walk after a load
  (`--selftest-resume-control`) and the Esc menu's open (`--selftest-pc-menu-bench`, lane B123: about 20 s beside the
  walk, so it adds nothing to the release's time; its gate is `--pc-menu-gate-ms=6`, wider than the 1 ms x-left bench
  gate because x-boss's hidden runs vary by a few ms, and far under the 14-33 ms of the regression it is there for; it
  retries once on failure, prints the open/thread lines and what to inspect, and warns instead of blocking the release
  when both tries fail only the open timing gate while x-boss is busy or held by ffx-multiplayer. When x-boss was quiet
  and unheld, the release confirms such a failure itself (lane B493; build 227 failed twice at 6.37 ms while lanes'
  live runs loaded the box, then passed alone at 3.71 ms): the same bench once more on x-left, alone on its GPU
  (`tools/xleft.sh --host x-left run --exclusive --timeout 150 -- --selftest-pc-menu-bench --devsave=7 --language=en
  --assume-focus --pc-menu-gate-ms=6 --pc-menu-alloc-trace`, on the player this release synced there), its output and
  log kept as `menu-open.confirm.out` and `menu-open.confirm.log`. A run that passes as any check's run must (exit 0, a
  `PASS` line, no repeated exception in its log) is a flake, and the release goes on: one
  `-- menu-open: WARN (x-boss open gate failed twice; confirmed on x-left --exclusive: PASS, cold X ms, warm Y ms)`
  line in the summary and one line in `.scratch/release-NNN/flakes.txt`, where a passing rerun of a failed native or
  EditMode test is logged too. A `FAIL`, a crash, a timeout or a run without a `PASS` line there fails the release, and
  the summary says which; with `FFXU_RELEASE_BOX=x-boss` there is no player on x-left to confirm with, so such a
  failure fails the release as before); release runs set `FFXU_XBOSS_PRIORITY=release` so they queue ahead of lane
  players on x-boss while a hold is active. Back on x-left, the late save on developer save 108
  (`--selftest-save-editor-attributes --devsave=108 --mods --language=en`, lane B490/B500: the bundled save-editor
  mod's whole slice-2 section — all eighteen characters' stats, the boot rebuild) is the sixth check to launch (4 s
  apart). It waits for a slot: the smoke check's frees first (16-19 s after its own start, in release-228 and 229),
  while on x-boss the first free slot is the walk's, about 10-13 s later. The check took 22 s on x-boss headless
  (`--fresh`; it has not been timed on x-left), so it ends within seconds of the set's end on either box, and a slot
  wait is tmc's own, not counted against `--timeout`. It needs `--mods`: an automated run loads mods only when asked
  (`UserSettings.ModsForRun`). The release fails if any other check fails (or if `menu-open` crashes,
  times out, fails an idle heap/GC/UI gate, or fails twice on a quiet x-boss and again in its x-left confirm), or if a
  check's player log repeats an exception (see "Log scan" below); each one's result line ends the log, and its output
  and player log are kept in `.scratch/release-NNN/`. A check's final state is decided once, in
  `.scratch/release-NNN/NAME.state`: a check a verdict turned into a WARN (a confirmed timing flake, or a report-only
  busy/held x-boss) shows `WARN (same short reason)` in the end-of-release table — never the player log's FAIL line —
  and a real failure stays a FAIL. The boxes' run folder is `/data/shared/ffxu-runs/release-NNN`
  (`FFXU_RELEASE_BOX_DIR`), removed after a pass. The verdict's unit tests use a stand-in `tools/xleft.sh`, so no box
  is touched: `bash tools/tests/test_release_menu_open.sh` and `bash tools/tests/test_release_checks_table.sh`.
- **Publish** needs `.scratch/release-NNN.ok` for the built commit (a passing build), refuses an existing folder,
  copies `linux64/` without `*_BurstDebugInformation_DoNotShip` or `.scratch`, the newest earlier build's `ffx.sh`
  (or `FFXU_RELEASE_FFX_SH`), fills the README and CHANGES.md (in place too), and checks the result.

### Test buckets (`tools/test-buckets.py`)

The tests are split into buckets, and a bucket that passed is not run again while the files it depends on have the same
contents. The stamps are in the main tree's `.scratch/proven/`, named by a hash of those contents and never by a commit, so
a run in a lane's worktree, a post-land check and a release all count for each other.

| Bucket | Tests | Runs again when one of these changes |
|---|---|---|
| EditMode `multiplayer` | `Multiplayer*`, `StartCodec*` | the bundled mods, `Runtime/Modding/`, MoonSharp, the battle sync and duel interop, `RemoteFigure*`, `MapMark*`, `BattleSides*`, `BattleHudView*`, the plug-in's sources, its tests and their helpers, each file that declares a type those name, and each file that declares a type *these* name (two steps) |
| EditMode `cloth` | `Cloth*` | `Runtime/Animation/Cloth*`, `Runtime/Effects/Cloth*`, `FloorTris*`, `WalkFloor*`, `WalkModel*`, its tests and their helpers, and each file that declares a type those name (one step) |
| EditMode `core` | every other class | anything in the Unity project, the plug-in's sources, and the files above the project that its tests name |
| native `unit`, `doc`, `clippy` | library, program and doc tests; the lint | any native source, the pinned toolchain (`native/rust-toolchain.toml`), the carried patches, the ffx-rust pin, the native tools |
| native, one for each `ffx-unity-core/tests/NAME.rs` | that program | the same, without the other test programs and the library's own test modules |

- **What a stamp needs.** A run that covers the whole bucket (a larger filter counts), no failed or inconclusive test, every
  test of the bucket in the results, and the same contents after the run as before it. Files are hashed as they are on disk:
  a run on uncommitted edits is proven for those edits only. Native stamps also need the game folder.
- **A failed suite is a failed run.** NUnit counts failed tests only: a fixture whose `OneTimeTearDown` fails
  (`RealDataIsolation`: the run changed the machine's real data folder) leaves `failed="0"` and marks its suite and the run
  `Failed`. `tools/unity.sh test` then says which suite, exits non-zero and leaves no stamp, and a release does not take it
  for a flake. Green runs with ignored tests say `Skipped:Ignored` and count. That fixture also fails when a player that
  uses the real data folder is running meanwhile, so **playing the early copy during the EditMode tests can fail the
  release**: close it and start the release again (the buckets that passed are not run again).
- **Skipped tests.** A test that lacks its environment variable skips itself, so an EditMode key also holds which of the
  variables named in the bucket's tests are set (`FFX_GAME_DIR` always; `FFXU_TEST_WEB_MP_DIR`, `FFXU_HD_CENSUS_DIR`,
  `DISPLAY` and the like), by name and never by value. A run without `FFX_GAME_DIR` proves nothing for a release that has
  it, nor the other way round. An editor on another host (`FFXU_UNITY_HOST`) is given none of them, so its runs
  have keys of their own: they count for each other, not for runs here.
- **The limit of the two named buckets.** Their inputs are followed a fixed number of steps, not through the whole runtime:
  a change that reaches a test only through more files does not run that bucket again. The difference is on purpose (`STEPS`).
  `multiplayer` goes two steps, so that what `Runtime/Modding/` calls directly (`GameHost`, `Paths`, `NativeMethods`) counts;
  its folders change in nearly every release, so the wider key loses no reuse. `cloth` stays at one: a second step takes about
  420 files in place of 130, and its stamp would have served 7 of the 40 releases since 298 in place of 21. Use `--full` now and
  then, and after wide refactors.
- **Commands.** `python3 -I tools/test-buckets.py filter multiplayer` prints the filter for `tools/unity.sh test EditMode`;
  `inputs editmode cloth` lists what a bucket depends on; `coverage` checks that each test class is in exactly one bucket.
- **Tests:** `bash tools/tests/release_pipeline_tests.sh` (stand-in editor and Cargo; no build slot, box or progress folder).

### Memory limits (`tools/mem-guard.sh`)

Each editor and Cargo run of `tools/unity.sh` and `tools/native.sh` (so a release's too) has a systemd scope of its own with
a hard limit, inside the shared `ffxu.slice` (18 GB for all of them together).

| Variable | Default | |
|---|---|---|
| `FFXU_UNITY_TEST_MEM_MAX` | `10G` | an EditMode or PlayMode run |
| `FFXU_UNITY_BUILD_MEM_MAX` | `12G` | a player build, `check`, `csproj`, `settings` |
| `FFXU_NATIVE_TEST_MEM_MAX` | `8G` | a native test run |
| `FFXU_NATIVE_BUILD_MEM_MAX` | `10G` | a native build, clippy, compiling the tests |
| `FFXU_MEM_HIGH` | the limit | `MemoryHigh`. Lower than the limit, a job between the two crawls for minutes instead of ending |
| `FFXU_MEM_SWAP_MAX` | `1G` | the scope's swap. The slice allows none (`MemorySwapMax=0`), so this has no effect until that changes |
| `FFXU_MIN_AVAIL_MB` | `8192` | no heavy job starts with less `MemAvailable`; it waits and says so. `0`: no check |
| `FFXU_MEM_STAGGER` | `30` | seconds between two scripts' starts, so that both don't count the same free memory |

Limits are sizes such as `8G` or `900M`, or `infinity`. At the limit the kernel ends the run's largest process, the run fails
with `FAIL: unity-test reached its memory limit`, and the small processes beside it (`Unity.Licensing.Client`, which other
editors share) live on. Each run ends with a line that says what it used; the number includes file cache, which the kernel
takes back before it ends anything. A run that the kernel cut into exits 137 whatever the editor said, and an EditMode run
that ends so is no pass and leaves no stamp, even with complete results. Where `systemd-run --user` does not work, the command runs without the caps and says so.
A remote editor (`FFXU_UNITY_HOST`) is not limited by this: its memory is the other host's.

Measured up to 2027-01-01, file cache included unless it says otherwise: EditMode `core` holds 7.6 GB that can't be given
back, whole EditMode runs peaked at 8.6-9.7 GB, `cloth` at 4.2 GB; a player build holds 6.1 GB and peaked at 9.8-11.6 GB.
The limits are above those peaks. Two such jobs at once can reach the slice's 18 GB, three don't fit in it.

## Application icon (lane B450 exe-icon)

Every platform's icon comes from one texture: `Assets/FFXU/Branding/FFXUIcon.png` (1024 px, square, transparent
background), set as the project's **default** icon in `ProjectSettings/ProjectSettings.asset`
(`m_BuildTargetIcons`, the Player Settings › Icon › Default tab; `PlayerSettings.SetIcons(NamedBuildTarget.Unknown, ...)`
in API terms). `tools/unity.sh configure-splash` is what wires it — it calls
`PlayerSettings.SetIcons(NamedBuildTarget.Unknown, …, IconKind.Application)` and lets Unity write the settings file
itself, so the entry always matches Unity's own format (a hand-edited one does not resolve). Unity derives each
platform's icon from it at build time: the Windows exe's icon resources, the
macOS `.app` icns, and the Linux player's window/taskbar icon (`FFXUnity_Data/Resources/UnityPlayer.png`).
`Assets/FFXU/Tests/EditMode/AppIconTests.cs` fails when the default icon is unset, the texture is under 256 px, or
the importer stops keeping it sharp (compression on, mipmaps off, alpha not transparency).

- **Editing the art:** the source is original and lives outside the project, in `unity/FFXUnity/Branding/` (Unity
  ignores it there; it must never end up inside `Assets/`): Python scripts that draw everything (no fonts, no game
  art; the night-sea `sky.npz` is generated from a fixed seed) plus `README.md`. Run `unity/FFXUnity/Branding/render.sh`
  (needs numpy, Pillow, `rsvg-convert`, ImageMagick; writes to `Branding/out/`, git-ignored). It renders the
  "Prism tails, plain letters" icon: copy `opt-prism-1024.png` over `Assets/FFXU/Branding/FFXUIcon.png` and
  `opt-prism-small-1024.png` over `Assets/FFXU/Branding/FFXUIconSmall.png` (Unity keeps both GUIDs). The small master
  (softer sea, lighter glow) feeds the Standalone 16/24/32/48 px icon slots, which `configure-splash` sets; larger
  sizes are scaled by Unity from the default icon.
- **Linux launcher entry:** `BuildChecks.BuildLinux64` writes `ffxu.desktop` and `ffxu.png` (256 px) beside the
  player. A desktop entry's paths must be absolute, and the build never knows an install location, so the file
  carries the `INSTALLDIR` placeholder; fill it where you install the player:
  `sed "s|INSTALLDIR|$PWD|g" ffxu.desktop > "${XDG_DATA_HOME:-$HOME/.local/share}/applications/ffxu.desktop"`.
- **Checks.** After a build, compare `FFXUnity_Data/Resources/UnityPlayer.png` with the art (resize both to 32 px
  with ImageMagick, `magick compare -metric AE`), and for Windows extract the exe's icon resources (a small stdlib
  PE reader over `RT_GROUP_ICON`/`RT_ICON`; 7z works too) and compare the 256 px entry. macOS has no build support
  here: the platform-neutral default icon setting is what a macOS build reads, and `AppIconTests` proves it is set.

## Log scan (lane B130)

`tools/log-scan.py LOG...` counts every exception and error in a player log by kind: the exception's type, its message
(numbers blanked) and its first frame in FFXU's code (with the engine frame that threw, e.g. `@
FFXU.Runtime.UI.Battle.BattlePortraits.DrawCell (in UnityEngine.Rendering.CommandBuffer.DrawRenderer)`), and `Error:`
lines. A log **fails when one kind repeats more than 10 times** (`--max N`); it prints a table, worst first
(`--quiet`: only the repeats). It reads a 1 MB log in about 0.05 s.

- **Where it runs.** Every release check: a check whose self-test passed still fails on a repeat, and the scan's lines
  go into its summary (`.scratch/release-NNN/NAME.scan`). Every `tools/xleft.sh run`: it prints the verdict after the
  log line and warns by default; `FFXU_LOG_SCAN=fail` turns a repeat into a failed run (exit 1), `=off` skips it.
- **Why 10, and why fail.** Ordinary runs print a native line at most 3 times and no C# exception at all (a census of
  47 kept run logs from 2026-12-06/07); the fault it was made for printed 120-308 a battle, once a frame. Ten catches
  any once-a-frame fault within a fraction of a second and leaves room for a rare one-off. A release fails rather than
  warns because a warning in a long log is what let that fault ship in 078 and 079 with every check green.
- **Allowed lines** (counted and listed, never a failure), in `ALLOWED` at the top of the script with a reason each:
  the game core's own messages printed through the native library (`VIRTUOS ERROR: Unable to get open reader
  stream ...` for the battle font pages the PC data lacks, twice per battle map; `[Fmod Error] ...` for a missing
  language bank or a slow command sync), `SteamAPI_Init() failed` (runs set `FFX_NO_STEAM=1`), GTK's criticals on a
  headless display, and Unity probing `UnityPlayer.so` as a plug-in. No C# exception is allowed: fix its cause.

## Test filter check (lane B492)

`tools/check-test-filter.py "FILTER"` lists every C# test class that gained lines on this branch since `--base`
(default `ffxu-dev`): a new file (staged or not yet added), or an existing test file that grew. Given a filter, it
says of each whether `tools/unity.sh test EditMode "FILTER"` runs it, and **fails when the filter leaves any of them
out**. Lane B461's filter named its other new classes and left out one of its own test files, so four of its five new
tests never ran while the run was green.

- **Run it before the lane's EditMode check**, with the same filter:
  `python3 -I tools/check-test-filter.py "A|B|C" || { echo STEP FAIL; exit 1; }`. Exit 0: every changed test class
  is selected. Exit 1: some are left out, each on a `MISSED` line with the tests it leaves out. Exit 2: a filter Unity
  could not read (a broken regular expression), an unknown `--base`, or git failing. Without a filter it only lists.
- **How it reads a filter**, as Unity's Test Framework does (checked in the editor): the whole string is one value
  (Unity splits values on `;`, never on `|`). A value `^name$` of plain characters is one exact full name; anything
  else (a dot counts) is a regular expression that has to be contained in a name, so `MessagePages` runs
  `FFXU.Tests.MessagePagesTests`. Every test is asked on its own: an inclusion reaches it by its own full name or by
  the full name of a class it is nested in, and `!` in front drops it by its own full name only
  (`^Ns.Class$;!OneTest` runs the class without that test; `Class|!^Ns.Class$` still runs every test of it).
- **What counts as a test class**: a `class` with `[Test]`, `[UnityTest]`, `[TestCase]` or `[TestCaseSource]` methods
  of its own whose lines (its attributes included) gained one. Strings and comments that look like test code do not
  count. Only files under an Editor-only assembly definition count (`Tests/EditMode`): `unity.sh test EditMode` never
  runs `Tests/PlayMode`. The user's git diff settings (prefixes, colour, quoted paths, renames) are overridden for its
  own git calls, and a renamed or moved test file counts as new. Known limits: a class that only takes its tests
  from a base class is listed only when the base changed, and a `partial` class (`ModdingTests` has 24 parts) only by
  the parts that hold its test attributes.
- **Its own test**: `python3 -I tools/tests/test_check_test_filter.py` (18 tests on a scratch git repo with
  synthetic C#, about a second; it never reads the game's own files).
- **Cached Unity objects** (the fault it found, `Runtime/CachedDraws.cs`): a draw list kept across frames is checked
  where it draws, not only where it was built. A list holding a destroyed material or renderer (an `ActorFader` clone
  destroyed when a fade ends, a look switch, a model swap) is built again at once and counted
  (`ffx cached-draws: OWNER: ... built again`). The battle avatars and the loading screen's showcase use it.

## An IL2CPP player (lane B78, a trial)

`FFXU_BACKEND=il2cpp tools/unity.sh build linux64` builds that one Linux player with IL2CPP (Release C++, Minimal
managed stripping). The project stays Mono: `BuildChecks` sets the backend for the build and puts it back after, so
other builds and `tools/release.sh` are unchanged. Set `FFXU_PLAYER_DIR` to keep it apart from the Mono player.

- **Needs** the Linux IL2CPP module (`unity --non-interactive install-modules --editor-version 6000.3.29f1 -m
  linux-il2cpp`) and Unity's pinned LLVM 15 and glibc 2.35 sysroot in its sysroot cache
  (`~/.local/share/unity3d/cache/sysroots/llvm-linux-x64/15.0.6_…` and `linux-x86_64/2.35-134_…`). Those come only
  from Unity's packages `com.unity.toolchain.linux-x86_64-linux` and `com.unity.sdk.linux-x86_64` 1.1.1, which need a
  Hub sign-in and which a signed-in editor unpacks there; the project doesn't list them (they rewrote every lane's
  manifest). `Il2CppHostToolchain.cs` points the build at the cached payloads, with the packages' linker flags, and
  `unity.sh` stops with a message when they're missing. On this machine they are there (since 2026-12-06); a new build
  machine needs the packages once (add both to a scratch project's manifest while signed in, open it, remove them).
  `unity.sh` adds a `libxml2.so.2` link for that LLVM's `ld.lld` when the distribution has only a newer libxml2.
- **Settings.** The editor saves `ProjectSettings.asset` with IL2CPP while it builds; `unity.sh` puts the file back
  when the build ends, also after a crash, so the project stays Mono.
- **Time.** The first build compiles the C++ for about 13 minutes; a rebuild with few changes takes under a minute.
- **Out:** `GameAssembly.so` beside the player (needs glibc 2.34 or newer), and the symbols folder Unity writes
  (`*_BackUpThisFolder_ButDontShipItWithYourGame`, 1.8 GB) moved to `$FFXU_PLAYER_DIR/linux64-il2cpp-symbols` so a sync
  doesn't copy it.
- **Run it** like any player: `FFXU_PLAYER_DIR=... tools/xleft.sh sync`, with `FFXU_XLEFT_DIR` naming another box
  folder when a Mono player of the same checkout is synced too.
- **Quits** (lane B238): the quit checks of lanes B229 and B236 ran on that player. A window manager's close over a
  movie ended it with exit code 0 in 0.95-1.29 s (3 hidden runs on x-boss) and 0.93-1.09 s (3 windowed runs on
  x-left); the Mono player of the same tree took 0.96-0.98 s and 0.89-0.94 s. `SelfTestExit.Quit(1)` over a movie
  ended with 1, a passing self-test with 0 and a failing one with 1. The `ffx: movies: quit asked from outside (...)`
  line reads `asked through SayQuit < Internal_ApplicationWantsToQuit` there, as on Mono: `MovieView.AskedThrough`'s
  stack walk names the same frames under IL2CPP. It only labels the line. The hook lets the player's own quit through
  by the flag `MovieView.QuitNow` sets, on both backends. A close while minimized ends it as on Mono (1.23-1.55 s on
  x-left, 3 runs; see "A close while the window is minimized" above).
- **Code that must stay IL2CPP-safe:** a delegate passed to native code is a static method marked
  `[AOT.MonoPInvokeCallback]` (see `FfxGame.WithProgress`); `Assets/link.xml` keeps the assemblies that use reflection
  (MoonSharp, Newtonsoft.Json, the FFXU assemblies) whole.

## GPU upscalers

Settings › Graphics › Upscalers chooses a live GPU upscaler for full-screen movies and, when "Apply to" is set to "Movies and the game", for the game picture whenever Render scale is under 100% (UI always stays at full resolution). Kept upscalers: Off (bilinear), Lanczos, AMD FSR 1 (EASU + RCAS, default for movies at 80% sharpness), NVIDIA NIS, and Anime4K (Fast S / Quality M). Command-line overrides for one run: `--upscaler=off|bilinear|lanczos|fsr1|nis|anime4k|anime4k-s|anime4k-m`, `--upscaler-sharpness=0..1`, `--upscaler-variant=fast|quality`, and `--upscale-game` (or `--upscale-game=on|off`).

- `--selftest-upscalers --devsave=22 --language=en --assume-focus` plays the Luca CG movie (`LCI_us.webm`) through every upscaler, checks that each output texture is present, matches the expected display dimensions, is non-black/non-flat, preserves brightness within ±0.08 of bilinear, and runs only once per new decoded movie frame; fails within 5 s if stuck.
- `--upscaler-shots=DIR [--upscaler-frames=F1,F2] [--upscaler-target=WxH]` saves identical paused movie frames through every upscaler; `--upscaler-clip=DIR [--upscaler-clip-frames=N]` captures consecutive decoded frames for each upscaler; `--upscaler-import-movie=NAME` imports a stock movie by basename for capture.
- `--upscaler-game-shots=DIR --devsave=7` captures Besaid beach at Render scale 100%, 75% and 50% through every upscaler (verifying `GameUpscalePass` ran and none are black).
- `--upscaler-cost=S` benchmarks uncapped wall/GPU cost of every upscaler at 1920×1080 and 2560×1440 (run on x-left with `--exclusive`, `--timeout <= 300`). Its `gpu_mean` is `FrameTimingManager`'s `gpuFrameTime`, the one measure still read from it, as it has no GPU counter of its own: with Frame Timing Stats off, Vulkan gives the GPU counter's number through it and Linux OpenGL none (`gpuFrameTime` is 0 on every frame there, lane B239).

## Mouse aim and the target window's keys

The game's target window takes its keys from `g_BtlPadOrientation` (`0x0112c9cd`, `MsBattleCursorType`), which a
battle's script sets with native `0x7099` as it moves the camera: 0 and 1 walk the side with Up/Down and swap it with
Left/Right, 2 and 3 the other way (lane B49). FFXU's battle view carries it (header byte 49), and the mouse aim
(`AimWalk`) walks with the battle's keys: a hover walks the side aimed at and never swaps it; a click on the other side
swaps and confirms the one clicked. Battles seen, `--devsave=7 --battle=F,0,0`: 3 (`cdsp00_00`) layout 3, 4 and 6
(`cdsp07_00`, `bsil07_00`) layout 2, 7 (`bsil04_00`, Kimahri) layout 0, 8 (`bsil05_00`, Garuda's map) layout 1,
9 (`slik02_00`, Sin's fin) layout 2.

`--selftest-battle-ui --battle-ui-aim-axes` checks it live: it logs the layout, hovers every body of the side aimed at
(the game's cursor must land on each and the side must hold), points at the other side (no swap), then clicks a fiend
and, on the next turn, a party member; the game's target bits at the walk's Confirm must hold the one clicked.
`--battle-ui-stop-after-aim` ends the check there. `--aim-trace` logs the layout as it changes and every aim, tap and
arrival of the walk.

```
tools/xleft.sh --host x-boss run --headless --timeout 240 -- --devsave=7 --language=en --assume-focus \
  --selftest-battle-ui --battle=8,0,0 --battle-ui-aim-axes --battle-ui-stop-after-aim --aim-trace
```

## Aeon preview in the Summon list (lane B189)

While a Summon (or Grand Summon) list is open, a card beside the command window shows the aeon under the game's
cursor, or under the mouse as soon as a hover starts walking the cursor there: its name, a portrait (the live battle
portrait while the aeon is on the field, else its model turning, else its initial), HP and MP against their maxima, the
Overdrive gauge, the eight stats under the game's own labels, and the two command lists the game's aeon status window
shows, under that window's captions. The game names no Overdrive mode for an aeon, so neither does the card. It is placed
as the gear pane is (`GearPlacement.Fit`: clear of the window, the help box, the party panel and the turn order, shrunk
to 90/80/70% or hidden rather than covering one); Classic uses the game's navy window style. Its texts are set again only
when the aeon or one of its numbers changes.

The data is its own export, `ffxu_battle_aeons` ("FXAE", `native/include/ffx_unity_battle.h`), read only while the open
list's cells are battler indices 8..17: each aeon's battle actor (filled at the battle's start from its `ply_save`
record, so an aeon not yet summoned has its values), the command lists as `MenuSummon_BuildCommandList` builds them from
`STATUS_ROM`, and the captions from menu text 11, all read through the battle view's copy-on-write overlay.

The Magus Sisters' card (lane B435, the owner's report of 2026-12-16) shows three round pictures, one per sister (Cindy,
Sandy, Mindy: `ap-sisters`, 48 px each, each asking for her own model), where one aeon has its one.

`--selftest-aeon-preview` checks it live: in a developer-save battle the first fighter with Summon opens it (others pass
their turn with Attack), the game's cursor walks every aeon (keys), then the mouse walks the first three back (hovers).
At each the card must show that aeon with the game's own numbers (max HP/MP, gauge, the eight stats against the save's
party member; current HP/MP/gauge too while the aeon is not on the field) and cover none of the window, the help box,
the party panel or the turn order. It fails with fewer than three aeons. Pictures `LABEL-NN-key|hover-NAME.png` and the
card's text `LABEL-card.txt` go to `--aeon-shots=DIR` (default `aeon-preview` under the data folder; `--aeon-label`);
`--aeon-classic` runs it in the Classic look; `--aeon-cost` then logs `COST` lines with the card shown and off (main
thread less its waits, render thread, GPU; mean and p95) and the card's own code per frame.

```
tools/xleft.sh --host x-boss run --headless --timeout 280 -- --devsave=95 --language=en --assume-focus \
    --selftest-aeon-preview --battle=34,0,0 --party=01000405ff020306 --aeon-cost
```

## Gear comparison in battle (lane B80)

While the battle's Weapon or Armor list is open (the command window's right page), a small pane beside the window
compares the piece under the cursor with the one the choosing character wears of that kind: both names (the game's own
gear names), their auto-abilities row by row (the game's `a_ability` names; `+` the selected piece adds it, `−` it drops
it, plain both have it; empty slots read "empty slot"), and for weapons the power and crit bonus when they differ and a
damage formula other than the usual one in plain words (FFXU's English labels, from ffx-rust's `formula_damage`). On the
worn piece itself it says "Equipped". Its place (`GearPlacement.Fit`) is the first clear of the window, the help box,
the party panel and the CTB bar: right of the window, bottoms level ("beside"); the same x just above the party panel
("raised"); above the help box ("above"); then each again at 90%, 80% and 70% size ("beside 80%"); with none clear it
hides rather than cover one. The pane keeps one size while the cursor moves and is redrawn only when the comparison
changes.

The data is the battle view's version 4 block (`native/include/ffx_unity_battle.h`): both pieces' `g_Equipment` records,
read through ffx-rust's `MsGetSaveWeapon`, the worn one from `ply_save` `+0x2d`/`+0x2e`; `ffxu_kernel_name` names
`0x8000 +` an `a_ability` id. `--selftest-overdrive=weapon|armor [--gear-actor=N]` (N a party member, Tidus by default)
checks it live after the list check: it walks the game's cursor to the worn piece and to every other piece and compares
the pane's columns with the game's text and with + and − marks worked out from the two raw records, the stats line with
their power and crit, its size, its placement, and its overlap with the help line, the window, the CTB bar and the party
panel; pictures `gear-<kind>-<worn|cellN>-<look>-<W>x<H>[-uiP].png` go to the data folder. It fails when no other piece
has an auto-ability, so the selected column's rows were never checked (`--gear-allow-plain` accepts that).
`--gear-ui-scale=P` (a percent, a factor or `min`/`max`, the Settings value) sets the Interface scale for the run, to check the placement at a large one.
`--gear-cost` then holds the list open 4 s with the pane and 4 s with it switched off and logs `COST` lines: main-thread
work less its waits, the render thread and the GPU (mean and p95) both ways, and the pane's own code per frame. It needs
a character with two pieces of the kind: developer save 7 gives Tidus one weapon (the check says so), and 7's `8,0,4` is
Yuna's summon tutorial, where no command turn comes; developer save 12 with `34,0,0` gives Tidus four weapons.

```
tools/xleft.sh run --timeout 240 -- --devsave=12 --language=en --assume-focus \
    --selftest-overdrive=weapon --battle=34,0,0 --gear-cost
```

## Lua mods (lane B62)

Mods are documented in `docs/modding.md`. The run flags:

- `--no-mods` turns the mod loader off for the run; `--mods` turns it on whatever Settings › Mods says.
- Automated runs (any self-test, benchmark, shot or `--devsave` run, so the sweep too) have mods off unless they pass
  `--mods` or `--selftest-mods`: a mod in a data folder never changes a test.
- `--mods-dir=PATH` loads the mods of PATH instead of `<data>/mods`.
- `--mods-alloc-log` (review B248) logs, every 600 frames with a mod window shown, the bytes the mods' own frame work
  allocated (`ffx mods: alloc 600 frames with N window(s) shown: T B total, M B max a frame`).

`--selftest-mods=SAMPLES --devsave=7 [--battle=3,0,0] [--mods-battle-stay=S] [--mods-cost=S]` checks the samples and
FFXU's own Lua mod on the game. SAMPLES is a folder holding `hello-ffxu`, `battle-log` and `widgets` (the repo's
`samples/mods`, copied to the box). The check copies them into the run's own `<data>/selftest-mods`, copies the
player's bundled `encounters` (StreamingAssets/mods) into `<data>/selftest-bundled-mods` with `enabled = true`, keeps
stores in a fresh `<data>/selftest-mod-stores`, and loads those folders. Pictures go to `<data>/mods-shots`. It then
checks, in order:

1. the four mods load and run (`encounters` as a bundled mod);
2. `hello-ffxu`'s panel shows the place, the party's HP, the speed and the update, and changes across two updates;
3. an edit of its `main.lua` on disk shows in the panel within 1 s, and `battle-log` is not reloaded;
4. API 2 in the field (lane B91): `widgets`' and the counter's windows are drawn (`field.png`); a virtual mouse
   clicks `widgets`' button and its list's second row, and both reach Lua (`field-clicked.png`); `H`, the counter's
   bound key, hides it; an edit of the counter's `main.lua` reloads it still hidden (its `ffxu.store` kept), and `H`
   shows it with the edited title (`field-edited.png`). The log line gives the clock times of the write, the
   reload and the shown edit;
5. the battle (default 3,0,0) gives `battle-log`'s start toast; a `widgets` window follows a party member
   (`battle.png`, `battle-later.png` 12 s in); its end (the game's own boosters fight it, Enter through the results)
   gives the end toast with the battle's length, `widgets`' turn events, and back in the field the counter's one
   battle (`field-after-battle.png`). 8,0,4 (Valefor and Garuda, Yuna's summon tutorial) never ends under the
   boosters: pass `--mods-battle-stay=S` with it to stop the check S seconds into the battle instead (no cost step).

`--mods-cost=S` then measures S seconds each of mods off, on, off, on in the field with VSync off: the mods' own
main-thread time and allocations per frame (B133: the shared `AllocCounter`, the same counter as the frame's), the
frame's main-thread work minus present waits, the render thread and the GPU (mean, p95, p99), with the frame gap
beside them. The lines go to the log and `<data>/mods-cost.txt`. Every step fails after 5 s with the game's updates
standing still, the battle after 180 s.

```
box=$(tools/xleft.sh dir)   # host:path of the lane's folder on the box
rsync -a samples/mods/ "$box/samples-mods/"
tools/xleft.sh run --timeout 400 -- --devsave=7 --language=en --assume-focus --mute \
  --selftest-mods="${box#*:}/samples-mods" --mods-cost=10
tools/xleft.sh run --timeout 300 -- --devsave=7 --language=en --assume-focus --mute \
  --selftest-mods="${box#*:}/samples-mods" --battle=8,0,4 --mods-battle-stay=25
```

`--selftest-ronso-hint=teach|no-teach|unjoined|cost|shot --devsave=N --battle=F,G,N [--party=HEX] --mods --assume-focus [--ronso-shots=DIR] [--ronso-cost=S] [--ronso-ui-scale=F] [--ronso-shot-tag=NAME]`
(lane B270) isolates FFXU's bundled `ronso-hint` mod (API 10) and checks:
- `teach`: a teaching enemy shows an icon (`before-lancet.png`), Kimahri uses Lancet on it, `rage_learnt` fires and the icon disappears (`after-lancet.png`);
- `no-teach`: Kimahri joined in a battle with no teaching enemies shows 0 icons (`no-teach.png`);
- `unjoined`: a save before Kimahri joins shows 0 icons even with a teaching enemy (`unjoined.png`);
- `cost`: A/B/A/B main-thread work minus waits, render thread, GPU and GC alloc per frame in battle with `ronso-hint` off vs on while an icon is drawn
  (only this mod is turned off and on, the loader stays on; the UI panel phase is logged too; with `--pc-menu-alloc-trace` each player-loop
  system's time a frame is logged per window, which names the system a difference lives in);
- `shot`: takes one still with the icon shown (for aspect / UI scale checks).

`--selftest-capture-helper=capture|no-capture --devsave=N --battle=F,G,N --mods --assume-focus [--give-capture=CHR[,CHR...]]
[--capture-shots=DIR] [--capture-shot-tag=NAME] [--capture-cost=S] [--capture-kill] [--capture-kill-all] [--capture-effect=ring|net]
[--capture-clip=S] [--capture-with-boss-bars]` (lanes B291 and B412) isolates FFXU's bundled `capture-helper`
mod (API 13's badges, API 32's CAPTURED word; copied with `enabled = true`). In the field it checks that the arena list was read; a plug-in without
`ffxu_capture_record` or `ffxu_selfcheck_give_capture` fails it with "native plug-in lacks ...: rebuild with
tools/native.sh install-unity" (the player also logs that warning once per run). Then:
- `capture`: puts Capture on the equipped weapons of `--give-capture` (save indices; default `0`, or `0,1,2,3,4,5,6` with
  `--capture-kill`, so whichever member strikes first captures) before the battle (no
  developer save has a Capture weapon; the native side allows the grant only while this check runs, as B178's
  Firestrike), and passes when the first three read ready and exactly the living enemies that are arena fiends under 10
  captures show a label (picture `TAG.png`, default `capture.png`);
- `no-capture`: no grant; the first three must read not ready and no window is shown (`no-capture.png`);
- `--capture-cost=S` (either mode): S seconds each of the mod off, on, off, on in the battle (only this mod is switched):
  the mods' own time and allocations, main-thread work minus waits, render thread and GPU (mean, p95, p99).
- `--capture-kill` (lane B412, either mode): after the badge checks it switches Supercharge on (F2, so the hit is 9,999) and
  presses Confirm at each command window (Attack, then its target) until a fiend dies; an attack that misses is tried
  again. In `capture` exactly one `CAPTURED` float word (`ffxu.float_word`, mod API 32) must start over the fiend that
  died (none dropped), it must read `CAPTURED n/10` with n the row's new count (lane B452), and its arena row's count
  must go up by one; in `no-capture` no word may start and no count may move. The log says where the word started
  against the fiend's head and the middle of its body (canvas pixels), or, for a fiend already gone from the screen,
  where it was last drawn and how long before (lane B452: such a word still starts); then which arena rows moved,
  and, with `--capture-with-boss-bars`, when the OVERKILL float was seen. Stills: `TAG-captured-1.png`
  (the ring or the net closing in, 0.15 s into the word), `-2` (the seal landed, 0.36 s), `-3` (the word held, 0.80 s),
  `-4` (the word rising away, 1.70 s); with boss-bars `TAG-overkill-1.png` (its peak) and `TAG-overkill-2.png` (burning
  away).
- `--capture-kill-all` (lane B478): as `--capture-kill`, and it fights on until every fiend that was alive at the start
  is dead and the battle has ended (a one-fiend battle does: `--battle=3,0,1` on developer save 7). One `CAPTURED`
  word per captured fiend must start, none dropped, and the word over the battle's last fiend must play to the
  end of its time: the battle's end must not take it off (lane B478: at ×4 it cleared the word 1.5-1.8 s in,
  before the word rose away). The log says, per death, which fiend died, how many of the battle's fiends are
  dead and which arena row moved, and, at the battle's end, how long after the last death it came and how long
  the last word lived. Stills of the last word: `TAG-last-1.png` to `-4` (0.15, 0.36, 0.80 and 1.70 s into
  it), `TAG-last-end.png` (the battle has ended and the word is still playing) and `TAG-last-end2.png`
  (0.6 s after the battle ended).
- `--float-word-trace` (any run with mods): one `ffx words:` log line per frame while a float word is queued or
  live, and for a short tail after: the frame's time, update, speed and battle flag, the events fired, each
  live word (`'CAPTURED 2/10'@21 age=1.470 alpha=0.94 drawn`) and what the view did with a word that frame
  (`did: cleared 1 live word(s)`).
- `--capture-effect=ring|net`: the mod's *Captured effect* setting is written before the battle, as Settings › Mods writes
  it (`ring` is the default).
- `capture-helper`'s `Region window` (lane B473, mod API 41) moved to FFXU's bundled `arena-helper` as its *Arena window* (lane B506, mod API 45):
  the host turns the Arena window on once for a player who had the Region window on, and takes the dead key out of capture-helper's saved settings.
- `--capture-clip=S`: S seconds of consecutive 60 fps frames from just before the first confirm, as
  `TAG-kill-clip/0000.jpg...` for `ffmpeg -framerate 60`, with `frames.csv` (`frame,time,word_age,overkill_age`: when
  each frame was taken and how old the word and the OVERKILL float were in it). While a clip runs the stills are taken
  from its frames (at most 1280 px wide) and the log names the frame of each; without one they are full-size screenshots.

`--selftest-arena-helper=window|counter --devsave=82 --mods --assume-focus [--arena-shots=DIR]
[--arena-shot-tag=NAME] [--arena-classic] [--arena-cost=S]` (lane B506, API 45) isolates the bundled `arena-helper` mod
(copied with `enabled = true`) on developer save 82 (the save B289's arena checks use; warps confirm through open arrival
dialogs). `window`: turns *Arena window* on, warps to the Monster Arena (map 307), and checks the resizable window drawn,
the host resize path at 460x420 and 220x160 (over its 200x140 minimum), the fold at a size the player left (lane B538:
at 380x520 the title's click leaves the title bar alone, under a quarter of the open height with no card row; it stays
so for half a second of frames; its setting off and on brings the bar back; the next click expands it to the size and
place the player left; pictures `window-open/-collapsed/-reopened/-expanded`), the Species and Creations tabs switching,
and the first Regions card opening a fiend list (pictures `window-small/-large/-small2/-species/-creations/-region`). `counter`:
turns *Region counter* on and checks the chip against the state's own region truth at each room — at the start room, at
Mi'ihen Highroad (map 120, drawn with the region's keeper name and its captured/total), and hidden again at the Monster
Arena (map 307, outside the regions) (pictures `counter-start/-region/-arena`). `--arena-cost=S` (either mode, after the
first room's checks): S seconds each of the mode's setting off, on, off, on with the usual work/render/GPU stats. Both
modes end with a PASS line naming the sizes and the counter's titles.

`--selftest-overhead-badges --devsave=82 --battle=57,0,1 --party=00060301020405ff --mods --assume-focus
[--overhead-shots=DIR] [--overhead-cost=S]` (lane B375) runs `boss-bars`, `capture-helper` and `ronso-hint` together in a
3-enemy Calm Lands battle with Capture granted to Tidus and 5× Candle of Life granted to the inventory, drives Rikku to
inflict Doom on the Ronso-teachable fiend, verifies the shared badge row (`DOOM n`, Ronso icon, `C 0/10`) has zero
overlaps against fiend bars/badges in Remastered, Classic (bare pulsing Doom digits only), after Doom ticks down, and at
1.5× UI scale, measures fiend-bar jitter before (raw head) vs after (smoothed head), and logs A/B/A/B 3-enemy battle cost.

`--selftest-blitz-scorers-editor --devsave=82 --mods --assume-focus [--scorers-editor-shots=DIR]` (review of
blitz-scorers-cheat, Mod API 25) switches on a copy of the bundled `blitz-scorers-editor`, reads
`ffxu_blitz_competition_scorers` for auto, Spira League and Yevon Cup on the field, sets the top league scorer's saved
goals +7 through `ffxu_set_blitz_goals` and reads them back, presses the mod's +1 on Esc › Mods with "Allow cheat mods"
off (refused toast, unchanged) and on (one more), writes the first value back, and saves `01-mods-table.png`,
`02-refused.png` and `03-plus-one.png`.

`--selftest-boss-bars=boss|fiends|classic|cost|shot --devsave=N --battle=F,G,N --mods --assume-focus [--boss-bars-shots=DIR]
[--boss-bars-shot-tag=NAME] [--boss-bars-attack] [--boss-bars-sensor] [--boss-bars-peers] [--boss-bars-clip=S]
[--boss-bars-cost=S] [--boss-bars-phases]` (lane B320) runs the bundled `boss-bars` mod (API 14) alongside `encounters` in an isolated folder
and checks:
- `boss` / `classic`: the Herald boss bar group and blade appear with live HP, `boss-bars` claims the boss battler and
  suppresses `encounters`'s floating HP bar, and no per-frame Lua handler is registered (`classic` switches to Classic look);
- `fiends`: ordinary enemy head-anchored plates appear over living fiends;
- `--boss-bars-sensor`: toggles Settings › Mods › HP visibility to `Only with Sensor/Scan` live, verifies fill/numbers
  hide while the frame/name/phase marks stay visible, and captures `TAG-sensor.png`;
- `--boss-bars-attack` / `--boss-bars-clip=S`: executes an attack in battle to verify HP drain and chip trail, and
  optionally captures S seconds of consecutive 60 fps frames (`TAG-clip/0000.jpg...`);
- `--boss-bars-cost=S`: A/B/A/B measurement (S seconds each of `boss-bars` off, on, off, on) of mod CPU/alloc, frame GC
  alloc, main-thread work minus waits, render thread, and GPU frame time.
- `--boss-bars-phases` (lane B491; its line reads each frame's own numbers since B494): plays the fight at ×8 speed with
  Supercharge until the boss's bar reaches its last stage, captures `TAG-p2.png` and `TAG-p3.png`, and logs one
  `ffx selftest boss-bars: hitch phase N/M: ...` line per form change: the two slowest frames since the change (main
  work = `CPU Main Thread Frame Time` minus `CPU Main Thread Present Wait Time`, then render thread and GPU, with the
  gap between frames beside them); how many frames late the frame-time recorders report (the capture's first frame
  holds the main thread for 60 ms once to measure it; the rows are read moved by it); `FINAL FORM watermark placed
  +N`, the frame the HUD placed the word on; ten frames from that one, each `+k work <ms> gap <ms> alloc <B>` (a
  frame's gap and bytes are sampled in the row after its work); `watermark glyphs added by draws since the capture
  began N`, 0 when the HUD warmed the watermark's font first; then mean, p95, p99 and median of the settled 1x hold.
  With `--watermark-probe` on the command line (lane B521: off by default, then no recorder is started and none of
  these lines is written), whenever a mod declares a watermark the HUD also logs `ffx mod-hud: frame N: watermark
  font warmed: ...` (the characters and slices the warm-up took, their time, the font asset's time and bytes) and two
  probe lines: `watermark label prepared: ...` for the frame that drew the label unseen and `watermark label first
  drawn after its preparation: ...` for its first real draw, each with the HUD's own code time and bytes, the
  main-thread recorder's next 14 rows, the lengths of that frame and the eight after it, and the managed bytes
  allocated over those nine frames. A preparation waits for three quiet frames (each at most 20 ms), because its
  frame is the label's first blurred draw and a battle's first frames are long for the game's own reasons; it waits
  90 rendered frames at most, counted from the frame the word first asked whether or not it asks on each of them, and
  its line ends `after waiting N frames for a quiet one` when it waited. `--no-watermark-prepare` skips the
  preparations (the font is still warmed), so that the two frames can be compared without them; the first line then
  reads `watermark label not prepared (--no-watermark-prepare)`.
- `--selftest-text-input --devsave=7 --mods --assume-focus [--text-input-shots=DIR]` (lane B597,
  `Runtime/Modding/TextInputSelfTest.cs`): a mod of its own draws a window with three `text_input` fields (mod API 58)
  while the game loads. PASS when `focus = true` has the keys in the field, no key typed there reaches the mod's bind,
  the look or the player, and typing, Enter, Tab, Esc, clicks and the pad's South and East do what docs/modding.md says.
  Its picture `empty-filled-focused` has a focused filled field, an empty one and one filled by `value =`.
  The characters are key events sent to the panel: the window system's own way there is not part of it.
- `--selftest-fiend-plate-entry --devsave=N --battle=F,G,N --mods --assume-focus [--plate-entry-shots=DIR]
  [--plate-entry-seconds=S]` (lane B533, `Runtime/Modding/FiendPlateEntrySelfTest.cs`): copies the bundled
  `boss-bars` mod into its own folder, enters the battle, and from the battle's first frames logs for every enemy
  battler: whether the mods' head point exists, its screen point, the battle view's head info, whether the actor's
  model is posed/drawn, and the fiend plate's drawn rect when shown. PASS when every fiend's first drawn plate
  bottom is within 6 px (panel) of `headY - gap` (gap = 8 x scale) and no plate starts at the top inset away from
  its head. The report is written to `fiend-plate-entry.txt` in the data folder; stills of the first shown frames
  go to the shots folder for the lead. Owner battle (Macalania, build 236): `--devsave=58 --battle=40,0,1`.
- `--selftest-number-ghost[=F,G,N[;F,G,N]] --devsave=N --battle=F,G,N --party=HEX16 --mods --assume-focus
  [--number-ghost-min=V] [--number-ghost-reload] [--number-ghost-shots=DIR]` (lane B472, `Runtime/Modding/NumberGhostSelfTest.cs`):
  two battles in one run (e.g. `--devsave=12 --battle=34,0,0 --party=01000405ff020306`, second `34,0,1`). In the first the
  party strikes under Supercharge (F2) and AutoBattle (F4) until a number of `V` or more shows on an enemy (100) and the
  battle is ended at once by a forced win while it is on screen, as a battle ended by its script or a flee is; the second
  starts from the field (with `--number-ghost-reload` the developer save loads again first) at x1 with no party action in
  it, and the check watches its first seconds and saves `a-hit.png`, `b-start.png`, `b-mid.png`, `b-menu.png` (and
  `b-float.png` when a number or a float shows). FAIL when the game's own number or the bundled `boss-bars` shows a float
  there before anyone has struck a blow: a number of the last battle. Pass `--trace-numbers` for the numbers' trace.
- `--trace-numbers` (lane B472, `Runtime/Modding/DamageTrace.cs`): writes the damage path to the player log, each line
  starting `ffx trace:`: `numbers` (the game's damage numbers of an update: battler `b`, value `v`, word `w`, colour
  `c`, `age`, `life`), `damage` (the event raised for the mods), `rows` (the battler rows the mods see) and `float`
  (each float a mod asks for: mod, group, channel, value, kind). `bu` is the update's distance from the battle's first
  one. Numbers and rows are written for a battle's first 60 updates, then every 4th while a number is on screen, and
  the last in-battle numbers are repeated at `battle_end`. Off, no string is built.

`--selftest-walk-model=walk|cutscene|wall|hair|event|census|sphere|rooms|people --devsave=N --mods --assume-focus [--walk-shots=DIR] [--walk-cost=S]
[--walk-jump=MAP,ENTRANCE]` (lane B483) copies the bundled `walk-model` mod with `enabled = true` into the
run's own `<data>/selftest-walk-*` folders and picks its *Walking as* row the way Settings › Mods does. Pictures go to
`<data>/walk-shots` unless `--walk-shots` says otherwise. Each choice logs what drives each of the walker's cloth surfaces
(`cloth: [sub N …]`), and a picture that reads back black (mean luma < 5) is retaken every 15 frames for up to 5 s
before the check fails. The walk choices are Yuna, Auron, Rikku (FFX-2 thief with the archive) and Yuna in the wedding dress (an outfit).
- `walk` (a save with control, e.g. developer save 7): for each look (Classic, Remastered, Remastered with high-detail
  field models) and each of Yuna, Auron and Rikku in her FFX-2 thief outfit (plain Rikku without the FFX-2 archive), the
  leader must be drawn as the choice within 10 s (WalkModel reports `shown`, the leader's slot holds that model's pool
  key), then walk forward and back with the stick (moved ≥ 2 units, still drawn as the choice): `<member>-<look>.png`.
  `--walk-cost=S` then measures S seconds each of no choice, Auron, no choice, Auron: main-thread work minus waits,
  render thread, GPU (mean, p95, p99) and the time between frames beside them. Then a room change (`--walk-jump`,
  default Besaid village 17,0) must keep Auron (`auron-room-17.png`); Story, and then turning the mod off, must give the
  story's Tidus back (`mod-off.png`).
- `cutscene` (developer save 71, Bevelle, story 2135): with Auron chosen, no scene frame before the player has control
  may draw the leader as Auron (≥ 30 scene frames counted, those with a player-flagged leader counted apart; messages
  are tapped on every scene frame), pictures `cutscene-1..3.png` (a scene's dark fade is kept, never a failure); once
  control comes the leader must turn into Auron within 15 s (`cutscene-control.png`). Saves 6 and 15 give control at
  once (save 6 after the arrival movie), so they judge nothing. Save 72 plays the wedding scene with no actor flagged
  as the player (nothing to swap) and outlasts the 240 s wait.
- `wall` (lane B514; developer save 67 with `--walk-jump=375,1`, the airship cabin): Yuna in her wedding dress
  (Remastered) runs 2.5 s each way along both axes, into the room's walls. Each frame logs how far the leader really
  moved and how far the dress's draped chains swing from hanging (the largest link, and the mean over all draped links,
  with its p95: the largest is often one link the legs or the floor push past its cone for a frame, the mean is how far
  the dress as a whole streams), and how many frames a link rests on the walk floor; a frame is "blocked" while the stick
  is held and the leader moves under 15% of its free speed. `--walk-wall-max=DEG` fails the run when a blocked frame swings further than
  DEG; `--walk-clip=DIR` records a 60 fps clip. `--walk-choice=NAME` walks another choice (`yuna`, `auron`, ...),
  `--walk-stick=F` holds the stick at F (0.55 walks at about half speed, 1 runs; under about 0.38 the game's own
  stick dead zone keeps the leader standing) and `--walk-rest=S` stands S seconds after each direction,
  so one run gives idle, walk or run clips from the front and back. The room jump is asked again for up to 10 s while
  the game turns it down (a room still settling), and again (up to 4 times) when a queued jump has not left the room
  8 s later (the airship cabin's script sometimes drops it). It turns random battles off first (B616).
  `--walk-cam=train` (B616) follows her from the side, low, with the floor behind her in the picture, and takes
  `wall-up|right|down|left.png` at the end of each stand (`side`, `behind`, `front` as in `hair`):
  `--devsave=107 --mods --walk-jump=258,2 --walk-cam=train --walk-rest=2.5` is the sloped floor of `omeg00`.
- `hair` (lane B534; e.g. developer save 54 with `--walk-jump=242,0`, Macalania woods, and `--camera=third`): for
  each choice in `--walk-choices=A,B` (default `yuna,story`) and game speed in `--walk-speeds=` (default `0.5,1,2`),
  walks 3 s and stands 1.5 s at 60 fps, then logs over the hanging hair strands per drawn frame the game time step, tip
  travel (world), tip swing (from the strand's root: what the eye reads as the hair moving), head step, offset-chain
  change, head tilt and offset from rest (mean, p95, max), with a picture mid-walk. `--walk-hair-max=U` fails a frame
  whose swing is over U units (0 only measures). `--walk-probe=MODEL` measures, for `story`, a non-player actor drawn as
  MODEL (developer save 73: real story Yuna, `c102`). `--walk-cam=behind|side|front` puts a close camera on the walker (lane B570: a second picture near the stand's end,
  `hair-CHOICE-xSPEED-stand.png`; `--walk-leader-motion` keeps the leader's retargeted motion for field moves too) and
  `--walk-clip=DIR` records a 60 fps clip with `trace.csv` (one row per frame) and `hair-CHOICE-xSPEED.rec` (the
  probed strands' solver inputs and outputs per step, for offline replays). `--walk-stick=F` as for `wall`.
  Review (B534): each C# cloth surface of the walker's hang from vertical is logged per window (`walk start`: the
  first half second of game time, with the step off and the turn to the stick's way; `walk steady`; `stand`), with its
  deepest slot's share of its body's radius. `--walk-trace=DIR` writes `hangs.csv` (one row per frame and surface)
  without a clip's frames; `--walk-seconds=S` shortens the walk (3). `--no-cloth-body-last` ends the C# cloth's
  starts with the tether pass instead of the body (a check).
- `event` (lane B525; developer save 6, Besaid beach, chests unopened): with Auron chosen, logs one line per change of
  control, camera cut, message window, leader motion or drawn model (`ffx walk-event […]`, with the map, the level,
  the motion and its field move, and what is drawn as the leader) through a talk (Keepa, worker 7), a chest
  (worker 16), a battle (`--battle=F,G,N`, or one met by chance; either is won through the battle-win gate),
  a look switch and a room change
  (`--walk-jump`, default Besaid village 17,0): pictures `event-talk-end`, `event-chest-end`, `event-battle-return`,
  `event-look` and `event-room-<map>.png`. Legs that cannot run (a chest already opened, a jump refused) are logged
  and skipped, never a failure; the run fails only when a battle never starts. A battle asked for or met by chance
  is won through the battle-win gate (lane B525 (c): the kami03 walk's random encounters; `--battle-win`, or the
  developer builds' default).
- `census` and `sphere` (lane B541) settled the gate a second time. A live census found every event that takes
  control alike: talks, chests, signposts, a save sphere and a story scene all clear the player flag while the
  leader stays on its slot, open a window and play a motion outside the field table, so B525's rule (a scripted
  motion with a window on a present leader) read every talk as a scene and put Tidus back for all of it. What only
  a story scene does is direct the shot, with a camera cut or a screen fade while the player has no control; none
  of the 35 interactions censused (31 in bsil00, bsvr00 and sins04 before the fix, 4 chests in omeg00 after) did
  either. The walker now goes only for that, half a second after it (15 game updates), and a fade must still be
  running when those updates expire — a fade that merely ends (a talk begun on a room's fade-in tail) is no scene;
  a fade that changes the room is a walked exit, not a scene, and the walker goes with the player.
- `census` (a save with control, any room through `--walk-jump`): Yuna in her wedding dress (`--walk-choice`) opens
  the game's menu once (the airship menu on the airship), then touches each talkable worker of the room in turn and
  follows its event with Confirm (Cancel in game menus) until control is back. One line per event,
  `ffx walk-census: worker N type T: ...`: `frames`, those with the leader present and `walkerThrough`, those
  drawn as the story's model (`handBack`, `bare`), `window`, `choice`, `menu`, `save`, `cut`, `fade`, `battle`,
  `moved`, `shapes`, `motions` and `endedFree`. `--walk-talks=a,b-c` (or `all`) names the workers,
  `--walk-extra=a,b-c` adds ids the game does not list (a save sphere's: find it by trying ids), `--walk-skip`
  drops some and `--walk-census-max=S` caps each event (default 40 s). Observations only: the run passes when it
  started and stops at a room change or an event that outlasts its cap. `--walk-census-shots` (lane B573) takes each
  event's pictures: `census-wN-1-touch` (its first window), `census-wN-swap-MODEL` (2 s after the game first draws
  a leader it swapped, as the chocobo `f051` on devsave 82's worker 20) and `census-wN-3-end`.
- `sphere` (`--walk-sphere=WORKER`, a save sphere's id as `census` lists it): touches it, confirms its window,
  cancels out of the save screen and waits for control: every frame the game draws the leader must show the
  walker. Pictures `sphere-1-touch`, `sphere-2-menu` and `sphere-3-end.png`.
- `rooms` (lane B573; `--walk-rooms=MAP,ENT;MAP,ENT;...`, `--walk-exit=MAP`, `--walk-choice=NAME`, default
  `rikku`, `--walk-seconds=S`, default 12): walks the save's own room; with `--walk-exit` it then walks out by that
  room's exit to MAP (click to move onto the exit's middle, as the player leaves a room); then it jumps to each listed
  room. In each room it walks with the stick, turning every 1.5 s. Counted from what the renderer draws each frame
  (its walk slot, whenever the game shows Tidus on stage), one line per room: the entry before control (visible
  frames the walker was drawn; those with no leader found, while the walker's model was still loading or handed
  back by the gate; and the frames under a fade, logged only), the frames drawn as the walker while walking (and
  those that waited for its model), the frames the game's own Tidus was drawn under control, the flips between the
  two (counted only under control and outside battle; a battle's report is left out), the frames of a leader the
  game swapped (the chocobo `f051`) and every mini-game state seen. It fails on a Tidus frame under control, a
  flip, a walked exit's visible entry frame that was not the walker, or a room it could not reach or count.
  `--walk-choice=story` is the comparison run: it counts nothing. Pictures `room-MAP-CHOICE.png`.
  Example (the owner's Sin walk): `--devsave=110 --selftest-walk-model=rooms --walk-exit=204 --walk-rooms="324,0"`.
  That walk cannot be driven today (2026-12-20: 15 click walks and 15 stick pushes, no room change in 60 s, the
  same without the walker; the exit's event-line trigger is one-way, B579), so the example ends `walk-exit 204:
  room 327 did not change in 60 s` and fails; the warp `--walk-rooms="204,0"` is the evidence until it can.
- `people` (lane mp-full-avatar-roster; a save with control in an open room, e.g. 7): each of `--walk-choices=A,B` (default
  `yunalesca,cid,kinoc,botta,jecht,braska`) as the leader and, 9 units beside them, as another player's figure that gets
  the leader's own way as poses, standing, walking and running in Classic and in Remastered. Three pictures a move from the
  front quarter, `LOOK-CHOICE-MOVE-N.png`, and a log line for each body: its lowest and highest point over its ground and
  how deep a point is under the floor below it, measured on the drawn mesh as posed. Fails on a body that is not drawn, is
  more than 1.8 units under the floor (2.6 for Braska), floats over 3.5, or is under 13 or over 32 high, and on a walk that
  runs or a run that walks. Measured on save 7's beach: 1.62 at most (Yunalesca's figure, walking), and Braska 2.13. His wide
  hem goes 2.1 into the slope where he stands, though it is over the ground at his feet; and as the Classic leader, walking
  and running in Tidus's motion, it hangs 1.9 to 2.1 under the ground at his feet, which is the pose and not the slope. A
  twisted body can pass all that: look at the pictures.

Lane B514 also changed what the walker does, with switches for before pictures:
- **Own moves.** A walker of another character plays that character's own field set (idle, walk, run and the turns,
  `WalkModel.MoveSets`, read from each model's move table), mapped from the leader's move with the leader's timing:
  Yuna takes her Via Purifico set. A character without a set keeps the leader's retargeted motion.
  `--no-walk-own-moves` keeps the leader's motion for every walker. Classic always keeps it; there the bones only the
  walker has (Yunalesca's hair) take their own battle idle or stand for the people of the story whose motions are a shared
  skeleton's (`WalkModel.OwnRestInClassic`).
- **Cloth braked against the body.** A draped cloth link's damper brakes it against the motion of the point it hangs
  from, with a small air drag (`ClothChains.AirDrag`), not against its whole world speed; a running or wall-blocked body
  no longer flings the train out flat. `--no-body-damping` brakes against the air as before (the wall before picture).
- **Floor in 2D rooms.** A rebuilt 2D room publishes its walk mesh (`Rooms3D.WalkFloor`). Hanging cloth chains rest on
  it (a tip never goes under the floor plane below the actor), and `RoomUnderFloor` draws the floor's eye depth into a
  private texture before the opaques, so character and cloth fragments more than 0.4 units under it are not drawn
  (feet on it are kept; shadows and target picking are not affected; the scene's depth is untouched).
  `--no-under-floor` turns both off.
  Lane B577: the cloth floor and the hiding cut are the same region, the walk mesh and its inner collar
  (`RebuiltRoom.FloorCut`); the fading outer ring hides nothing (maca01's train flickered as it swung over it). Every
  other room gives cloth its walk mesh as a base floor (`Rooms3D.WalkMeshFloor`, read on a worker once per room; a
  rebuilt room's own floor wins), so ledges, stairs and 3D rooms hold the train up too.
  Each link rests on the floor under that link, not on the plane under the feet: the walk triangles within the
  cloth's reach of the root are gathered when the root has moved (`WalkFloor.GatherNear`) and the one under a link's tip,
  below the joint it hangs from, is its floor (`WalkFloor.TryPlaneUnderIn`, the link's last triangle first); over a gap
  the link keeps the plane under the root. maca01's train edge, several units behind
  Yuna, sank under a higher stretch of walk mesh and the under-floor pass cut it away one frame and not the next.
- **Cloth on a ragdoll.** A ragdolled character's chains drape along the body's own down axis, rest on a floor plane at
  the actor's root, damp harder, cap link speed and sleep once body and links are still (lane B577, Rikku's scarf
  spun on a fallen body). `--no-ragdoll-cloth` turns it off.
- **Cloth against walls.** Hanging cloth chains damp against the body's real motion, not the world (a run into a wall
  stops the body, so the dress stops swinging forward), with a little air drag.
- **Hair that hangs on any model.** A model whose hair sheets give no hanging strand takes its strands from its own
  hair mesh, pinned where B185 holds the hair still (`HairStrands.SolveOwnHair`): the FFX-2 wedding Yuna (c121) has
  her nape and side locks in the hair mesh with no cloth sheet. The `ffx hair strands:` log line now appears for c121;
  models whose sheets hang (c002, c043, c102, ...) keep their sheets' strands.

Lane B568 (walk-model-auron) made the walker's parts and own bones follow the clip it plays:
- **Stand on game time.** An own stand plays at its own rate on game time (`WalkModel.OwnClipTime`), one 1/30 s per
  game update at any speed. Steps and turns keep the leader's timing. Stretched over Tidus's 40-frame stand, Auron's
  long stand ran several times too fast.
- **Parts by pose set.** `WalkModel.WalkerHiddenParts`: under its own field move the walker shows its field parts
  (Auron's arm tucked in his coat); under the leader's retargeted motion it shows its battle parts (the free arm). The
  leader's own hidden models never apply to another character. The pose pass re-applies the set from the source it
  actually posed (review: while the own clip is still loading, the leader's motion shows with the free arm).
- **Own bones under the leader's motion.** The canonical rig maps about 33 bones; the rest a member shows (fingers,
  Auron's tucked arm, Kimahri's tail) used to sit at bind rest. They now take the member's battle idle
  (`WalkModel.TryOwnRest`, `RetargetClipPose.PoseOwnBones`), through the HD model's rest offsets for `c10N`. The bones
  above the hips are left out: the leader's motion has already placed the body (lane B618).
- **Tails rest on their pose.** A tail chain (`ClothChainSpec.RestFromPose`) springs toward the pose its clip gives it
  each tick, not toward the straight bind.
- **Self-check line.** `--selftest-walk-model=hair` logs `hair CHOICE xN own: tracks T own-bone frames B own-move
  frames M` beside each picture: the bones posed from the member's own clips, and the frames on its battle idle under
  the leader's motion and on its own field move.

### Followers on the drawn model (lane B146)

`--selftest-follow-smooth --devsave=51 --battle=34,0,4` measures, in a battle with the game's auto-battle keeping
the monsters moving, how far what follows a battler on the screen is from where its head is drawn. Each frame, for
every battler with a head point and a posed head bone, it compares the followers' point (`ffxu.state.battlers[i].x/y`
with mods on, the same shared point otherwise) against an independent reference taken directly from the drawn
`SkinnedMeshRenderer`'s head bone transform (calibrated once on a matched frame, without sharing `BattlerPoints` or
`StateView3D.DrawnBone`) and renderer bounds, both through this frame's camera, with the game's own unblended point
beside it (the old, stepped followers). It reports mean, p99 and max pixel error, held frames while the drawn model or
bounds moved, battle-view vs snapshot update alignment (`bv behind/match/ahead`), and per-frame motion deltas split
into update-boundary vs mid-update frames (catching any 1-update lag or stepping), per
`--follow-plan=FPS@SPEED,...` step (default `90@1,90@2,144@1,144@2`, `--follow-seconds=S` each, default 8) in the log
and `<data>/follow-smooth.txt`. `--follow-legacy` makes every follower use the game's point again (the before run).
`--follow-clip=DIR` records 6 s at 60 fps before the first step (JPEG frames and a frames.csv under `<data>/DIR`);
`--follow-cost=S` then measures S seconds uncapped: main-thread work minus present waits, render thread, GPU and the
mods' own time (mean, p95, p99). It passes with every step's p99 error (including the independent `SkinnedMeshRenderer`
reference) within `--follow-max-px` (default 2; the max is reported beside it) and at most `--follow-max-held`
(default 0) held frames.

```
tools/xleft.sh --host x-boss run --headless --fresh --timeout 200 -- --devsave=51 --mute \
  --selftest-follow-smooth --battle=34,0,4
```


## Lua eval (lane B530): one throwaway script in a running player

`tools/lua.sh` runs a temporary Lua chunk in a hidden dev player and prints one JSON object
(`{"ok":true,"value":...,"log":[...],"frames":N,"ms":T,"over_ms":O}`, or
`{"ok":false,"error":"...","traceback":"...","log":[...],"frames":N,"ms":T,"over_ms":O}`,
exit 0/non-zero). It is not a mod: no folder, no Mods page row, no store, no toasts, and nothing is
kept after the reply except one explicitly named session table (memory only). The chunk runs on
the main thread in a fresh throwaway environment with the full current
`ffxu.*` API (no new API number), plus eval-only `ffxu.dev.*` helpers; `print`/`ffxu.log` come back
in `log` (500 lines at most, 4096 characters each: the rest is counted in the last line). A script
may span frames with `ffxu.dev.wait(n)` / `ffxu.dev.wait_until(fn)` up to
`--timeout` (default 10000 ms, cap 120000); each slice has a `ModBudget` budget (default 200 ms,
`--budget MS` up to the 2000 ms cap) and an over-budget script is killed with an error, never by
stopping anything else. The budget check stops a slice within 5 ms of its limit whatever the
script does (plain Lua, allocation, a host call each turn:
`LuaEvalTests.TheBudgetStopsWithinFiveMsOfItsLimit`). `ms` is the whole call's wall time, which
also holds the sandbox built around the script and dropped again (a few milliseconds outside any
budget; more on a first call or when the garbage collector runs); `over_ms` is how far past its
budget a slice ran before the budget stopped it (0 when none was). In eval a host call is the
script's own work: it gets no host credit (a mod's call does, lane B396), so a loop on one meets
its budget too. Eval's instruction limit is 8 times a mod's, and a script stopped by it says so
("ran past its N-instruction limit") instead of claiming its time ran out. `frames` counts the
slices a call used, one a frame: a script without a wait is 1 and `ffxu.dev.wait(30)` is 31. A
waiting script never holds a frame (input, room loads and drawing go on under it, so a tap it
queued is delivered before its next slice) and a wait never advances a paused game
(`ffxu.dev.step(n)` does, on request).

```
tools/lua.sh start [--host x-boss|x-left] [--idle SEC] [--devsave N] [-- player-args...]
tools/lua.sh [--host H] [--run DIR] [--budget MS] [--timeout MS] [--session NAME] 'code'
tools/lua.sh -f probe.lua        # or: cat probe.lua | tools/lua.sh
tools/lua.sh once [--host H] 'code'   # boot, eval, quit (one-off probes)
tools/lua.sh stop                # quit request, then a wait on the recorded launcher PID
```

`start` syncs the player and launches it hidden through `tools/xleft.sh run --headless` with
`--lua-eval [--lua-eval-idle=SEC]`, waiting for the run folder's `lua-eval/ready.json`; the session is
recorded in `.scratch/lua-eval/client-session.json` (exact launcher PID, host, run dir). The player
side is dev builds only: `LuaEvalServer` is not even installed without `--lua-eval` (0 ms a frame,
no file channel), a release build compiles the install out under `FFXU_RELEASE` exactly as
`--battle-win` (lane B310) does — a release player given `--lua-eval` logs that it is refused and
does nothing — and the native memory path is fail-closed unless the one-shot `ffxu_enable_dev_eval`
was armed at start in a dev build with the flag. The channel is a file pair in the run folder
(`lua-eval/req.json` → `lua-eval/resp-<id>.json`, tmp+rename, mode 0600), reached locally on x-boss
or over ssh on x-left; it carries no secrets and no paths outside the run folder. The folder is
0700 and its files are 0600 from their first byte; a symlinked `req.json` is deleted unread, a
reply's name is letters, digits, `-` and `_`, and replies nobody took are removed after 10 minutes.
A request is taken the moment it is read, so it runs once whatever follows; one that cannot be
removed after that stops the channel (a warning line in the player's log, nothing more is read),
one without a valid id is dropped with a line in the same log (the other fields are read
leniently: no code answers `null`), and a channel folder that is
itself a symlink keeps the channel off. The client never writes over a request the player has not
taken: an eval waits 30 s for it, then refuses and leaves it there; only `stop`'s quit request
replaces one (after 5 s). It takes its reply and removes it on both hosts (on x-left a poll is one
ssh call every 250 ms). On x-left the same write rules run in one `sh -c` script (`umask 077`,
noclobber, a rename).

A session is an automated run on a developer save (`--devsave N`, default 7; `0` is refused): mods,
the bundled ones included, are off unless `start` gets
`-- --mods`. `ffxu.dev.pause(true)` holds the pause across calls until `pause(false)` or exit; a
`ffxu.request.pause(true)` lasts its call (a call ends as a stopped mod ends: what its script asked
the host for is released). Eval scripts have no events: `ffxu.on`, `ffxu.off` and `ffxu.task`
raise, and so does a `wait_until` that times out with an erroring condition (the message names the
error). A chunk that returns nothing answers `value: null`. A chunk that raises answers `error` with
its Lua position (`eval:(line,col): message`) and `traceback` with the call stack under it, one line
a frame, innermost first, the chunk last. The innermost frame sits at the error; the interpreter
keeps a position for a lower frame only sometimes (not after a call that is a whole statement),
so such a frame is named without one (`in function 'f (local)'`, `in main chunk`); a host
function's frame is under its Lua name (`in function 'error'`). Both strings are cut (4096 and
16384 characters, 64 frames). A named session table is small data: its copy may weigh 65536 bytes
as `EvalJson` counts them for the cap (a string 2 a character, a number 8, a true or false 1, a
table 24, and 24 for every entry's slot), so arrays and maps are copied whole well past 64 entries
(over 2000 numbers in one array). Where the cap cuts, the list or map being copied ends in a
`"<cut: over the session's 65536-byte cap>"` value and the reply's `log` says so in one line;
strings are cut at 4096 characters like a reply's, the depth is 6, and at most 32 named sessions
are held at once (a new name past that is refused; a name in use still works).

`ffxu.dev.*` (eval only, never offered to mods): typed memory reads/writes through FFXU's existing
native arena path (`ffxu_eval_read`/`ffxu_eval_write`), whole or refused: a range that is not
mapped, or lies outside the game image, raises an error and nothing is read as zeros or written
(a read that comes back short is an error the same way).
`u8/u16/u32/i32/f32` and `bytes(addr, n)` read (≤4096 bytes), `dump` is a hex dump. A write
(`write_u8/u16/u32/i32/f32`, `write_bytes`) is queued for the game thread's frame boundary and
the call waits for its outcome (usually one frame); while the game is paused it is applied on the
frame where the game parks, and no update runs for it (lane B545: it used to wait about 60 host
frames for one update). A write asked while the game thread is inside a long update (a room load)
waits for that update to end: a write from outside would race the game's own code. The reply's
`log` then holds
`eval write: N bytes @0x... old=... new=...` (hex, the first 64 bytes of a side), or the script
ends with the refusal. Shortcuts reuse the operations-menu/F12 code: `warp(map, entrance)`,
`win_battle()`, `speed(x)`, `pause(on)`, `step(n)`, `tap("enter")`, `shot("name.png")` into the run
folder. `win_battle()` asks through FFXU.Runtime's own gate, so the game's dev-only battle-win rule
applies to it too.

The game's request answers (`FfxGame.RequestResults()`: the queue empties when read, lane B456)
have one drain since lane B545: `FFXU.Runtime.RequestAnswers` reads the queue once a frame for
every listener and hands the batch to each, so no caller takes another's answer. The
`--battle-win` shortcut, the F12 panel, the room graph and the host's developer-save read listen
(`RequestAnswers.Pump` once a frame while each waits) and keep the answers of its own request. A
self-test's coroutine asks on its own schedule: it calls `RequestAnswers.Take`, which reads at
once and still hands the batch to every listener. Nothing else reads the queue itself (an EditMode
test, `BattleWinSharedAnswersTests`, reads every source file for one that does). The answers
carry no request id and are known by their kind: a "battle win: ..." line is the shortcut's unless
the panel's own "Win this battle" asked for it; an "err ..." refusal may answer any request, so
every waiting caller takes it, a warp's banner in the room graph included.

Worked examples (no game-derived output shown):

- Read the party's HP: `tools/lua.sh 'return ffxu.state.party'` (or `{hp = ffxu.state.party[1].hp, max_hp = ffxu.state.party[1].max_hp}`).
- Read a memory range: `tools/lua.sh 'return ffxu.dev.dump(0x400000, 64)'` — or one typed word with
  `ffxu.dev.u32(addr)`. A write like `ffxu.dev.write_u32(addr, 1)` puts `old=... new=...` in `log`.
- Press, wait, read (one call): `tools/lua.sh 'ffxu.dev.tap("enter"); ffxu.dev.wait_until(function() return ffxu.state.update > 0 end); ffxu.dev.wait(30); return ffxu.state.room'`.

Round-trip cost is one main-thread frame plus the script's own work; the loop the docs' lanes use is
in `docs/lanes/RULES.md` ("Probe with lua.sh").

**Its tests:** `FFXU.Tests.LuaEvalTests` in EditMode (the gate, the budget and its stop within
5 ms, the instruction limit, the wait shapes, the channel files, the caps, the session copy's
byte cap), `FFXU.Tests.BattleWinSharedAnswersTests` (the shared answer drain: two callers each
get their own, a take on a self-test's own schedule, and a census that no source file reads the
queue itself), and the client's own `python3 -I tools/tests/test_lua_eval_client.py` (26 tests:
the request and reply files, the x-left script under the local `sh`, start/stop/once with
stand-in launchers; no player and no ssh).

## Multiplayer, live (lane B607): `tools/mp-pair.sh`

Runs the bundled multiplayer mod in real players against a relay on this machine, and ends with PASS or FAIL.

```
export FFXU_MP_BIN=DIR              # the folder with ffx-multiplayer-server and ffxmp-bot
export FFXU_XLEFT_DIR=DIR           # your lane's run folder on the player's box, as for tools/xleft.sh
tools/mp-pair.sh --bot              # one player, and the relay's test bot walking a circle beside it
tools/mp-pair.sh --two              # two players: PairA makes a Wander room, PairB joins it by its code
tools/mp-pair.sh --coop             # two players in a Co-op room, and one shared battle to its end
tools/mp-pair.sh --fiends           # the same in a Fiend Master room: PairB has the fiends
tools/mp-pair.sh --two --duel --devsave 109 --shot   # two players, and two duels of theirs
tools/mp-pair.sh --bot --room coop  # one player, and a bot that plays its part of a shared battle (or --room fiends)
tools/tests/mp_pair_tests.sh        # its own tests: no player, box or relay needed
```

| Flag | |
| --- | --- |
| `--host auto\|x-left\|x-boss` | Where the players run. `auto` (the default): x-left while it has the free hidden slots, else x-boss. |
| `--player DIR`, `--no-sync` | The player to sync (this checkout's `.build/player/linux64`), or the one already on the box. |
| `--mod DIR` | The mod to copy (this checkout's bundled `mods/multiplayer`). |
| `--devsave N` | The developer save the players start on (7). |
| `--relay URL` | A relay that already runs, `ws://127.0.0.1:PORT/ffxmp` or `tcp://127.0.0.1:PORT`. |
| `--timeout S` | The whole wait, boots included (900; with `--duel` 2400). |
| `--duel` | With `--two`, or with `--bot` for the web client: two duels, each side challenging once. Not with `--room coop` or `fiends`. |
| `--shot` | A picture of each player at the end, into the run folder; with `--duel` also one in every part of a duel. |

**It never contacts the public relay.** It starts its own on a free port of 127.0.0.1 and refuses any other `--relay`
(exit 2). A player on another box reaches it through an ssh tunnel that listens on that box's own 127.0.0.1.

**What runs.** Players start hidden through `tools/xleft.sh`, each with its own data folder, `--allow-network-mods` and
`--net-relay`. The mod is off by default, so each player gets a copy, switched on, with a driver at its end that calls
what the window's buttons call (nobody clicks). `lib/pair.lua` in the copy counts the poses each figure takes, and the
driver those that the mod reads of each member it has where the player is.

**PASS (exit 0)** means that all of these were seen; **FAIL (exit 1)** names the first that was not, and why the run
ended (a process that went, the mod's own error, the time):

- each player is in the field, connected, and in the room;
- `--bot`: the bot joined; at least three of the player's Poses reached it, all of them whole, naming the player's room,
  with `caps` 0x46 (duels, and both parity rules) and `caps2` 0x40 (the hash without cues), with 0x20 (visible fiends) or not;
  the player has the bot in its room, sees it where it stands and reads its Poses. A figure is asked for only of a bot whose
  Poses name a model. `ffxmp-bot`'s name none, which is "Ring only" to every client, so nobody is drawn for it and none is
  asked for;
- `--bot --room coop` or `--room fiends`: besides that `caps2` has 0x10 (fiend seats), the battles are shared by the rules
  0x83, and the bot read the battle's Start, was ready, heard Go, every turn's hash and an End with the save hash of the
  player's game; the player's game played the bot's commands; the web client's own rules took every command of the player's;
  nobody was played for or dropped out; and both were in the room for over 10 seconds and still are. `ffxmp-bot` cannot play such a part: this
  is for the web client (`mp_cross_smoke.sh --with-ffxu --room coop`, below). The bot has no game, so there are no hashes of
  its own to compare: games are compared by `--coop`, `--fiends` and the tests. (It needs a save with one of the bot's
  characters in front, Yuna, Kimahri or Lulu: `--devsave`);
- `--two`: both are in the same room, each has the other in it, and each shows the other's figure;
- `--coop` and `--fiends`: both may share battles, both played PairA's battle to its end, and every hash that they compared
  was equal.

- `--duel`, besides: each of the two duels began with one Go, was decided and played to its end, each player's characters, gear,
  items and gil were afterwards what they were before, and PairA gave the second one up. With `--two` both games compared their
  hashes at every turn, all were equal, and both said the same of how each duel ended.

"Shows its figure" means that the host took three poses or more for a visible figure in the player's room. It does not
look at the picture: use `--shot` for that. While the mod has no figures, that step is left out and the line says
`PASS (without figures: ...)`.

With `--two` both players start on the same save, so they stand on the same spot and nobody walks: a figure of the same
character is hidden in the player's own body, and only its name tag tells in the picture. A figure that walks is seen with
the web client as the bot (`mp_cross_smoke.sh --with-ffxu`, below).

**The shared battle** is begun by PairA's mod (`ffxu.battle_sync.begin`): a random battle of the nearest room that has any.
Confirm is pressed in both games every 2 s, which picks the first command there is and ends the screens after the battle.
Who has not chosen after 5 s acts on instinct, and so do PairB's fiends. The other bundled mods are as a player has them, so
Smarter Autobattle is on, and its own log line has to say that it stepped aside. On a busy box FFXU may stop it while it loads
(its 100 ms load budget): then nothing of that was tried, and the line says `PASS (Smarter Autobattle did not run for PairA: ...)`.
Only that stop is excused: a script error while it loads, no line of it at all, or an error or a stop later on is a FAIL.

**A duel** (`--duel`) needs a save with the whole party, such as 109. PairA challenges, then the other does; the driver calls what
the buttons of the mod's windows call, a few seconds apart. In the fight Confirm is pressed as above, so the room's 45 s a turn
are not needed.

**Logs:** `.scratch/mp-pair/runs/<stamp>/`: `steps.log` (each step with its second), `verdict.txt`, `relay.log`,
`bot.jsonl`, `A.mod.log` and `B.mod.log` (the mod's lines), `A.run.log` and `B.run.log` (`tools/xleft.sh`'s output),
`A.player.log` and `B.player.log` (whole), `pids`.

**Stopping.** However the run ends (Ctrl-C and TERM too, even before the player has started), each player is asked to
quit, then gets a TERM, then a KILL, here and on its box, and the box is asked whether anything of the run is left. If so,
or if it does not answer, the output says `STILL RUNNING on <box>` with the PIDs, or `NOT CHECKED on <box>`, and the run
is a FAIL. This can take a minute. The mod's copies are removed, on the box and in the run folder.

**A busy box.** While a player waits for a slot, memory or the x-boss hold, the output says `PairA waits on <box>: ...`;
if the time runs out like that, the FAIL says so too.

## Multiplayer against the other clients: `tools/tests/mp_vectors.sh`, `mp_cross_smoke.sh`

Two commands that hold FFXU's multiplayer to the desktop mod, the relay and the web client. The other projects stay
where they are: variables or options name their folders, and nothing of them is copied here. The web client is AGPL,
so it only runs as a program of its own (`tools/tests/mp_cross_peer.mjs`, Node 22 or later). Every relay is on
127.0.0.1.

```
export FFXU_TEST_RELAY_BIN=FILE     # ffx-multiplayer-server
export FFXU_TEST_WEB_MP_DIR=DIR     # the web client's ffx-mp folder, the one with session.mjs
tools/tests/mp_vectors.sh --desktop-docs DIR --relay-docs DIR --mapmark FILE --require-all
tools/tests/mp_cross_smoke.sh                # two web peers: room, Poses, marks, chat, a duel up to both Readies
tools/tests/mp_cross_smoke.sh --with-ffxu    # one live FFXU, and the web client in its room (options as for mp-pair.sh)
tools/tests/mp_cross_smoke.sh --with-ffxu --room coop # the same, and one shared battle (or --room fiends)
tools/tests/mp_cross_smoke.sh --web-host     # the web client makes a room (`code=ABCD`) and waits for an FFXU player
tools/tests/mp_cross_smoke.sh --relay-only   # only the relay, for `tools/mp-pair.sh --relay URL`
tools/tests/test_mp_cross.sh                 # their own tests: no Unity, relay or web client needed
```

**The vector gate** runs the EditMode tests that read published vectors, and the Rust ones for the state hash. Each
skips itself without its file; the gate prints for every variable how many of its tests passed, failed and were skipped,
and each skip with its reason. `mp_vectors.sh --help` lists the variables, and `--judge RESULTS.xml` reads an earlier run.

With `--require-all` a skip is a FAIL, and so is a test that is gone, renamed or new. The table `reads` in the script says
which tests each variable is for, as patterns, and how many each pattern has to find; every pattern is judged on its own,
so other tests of the same variable do not hide a missing one. (`rust_tests` is the number of the Rust ones.) Whoever
adds, renames or removes such a test changes the table too: `test_mp_cross.sh` compares it with the test sources, and
fails for a test class that reads one of the variables and is not in it. One skip is excused, because a recording holds a
player's save: that of the recording's own test (`MultiplayerFiendsTests`), and only when its reason is that
`FFXU_TEST_FIENDS_RECORDING` is unset. With `--filter` the table stays the same, so `--require-all` then needs a filter
that selects all of it.

**Stopping them.** Ctrl-C, TERM and HUP end what either script started before it goes, and it exits 130, 143 or 129.
`mp_vectors.sh` ends its relay, the editor and cargo, each by its PID: TERM, then KILL after 10 s. Only Unity's licence
client stays, since the other editors on the machine share it. `mp_cross_smoke.sh --with-ffxu` passes a TERM on to
`tools/mp-pair.sh` and waits while that ends the player on its box (up to a minute). A KILL of the script itself cannot
be caught, and leaves them running.

**The codec cross-check** (`MultiplayerCrossCodecTests`, part of the gate) sends what the mod's Lua writes in FFXU's
own MoonSharp to the web client's codecs and back, and the other way round: Pose, marks, fiends, scenes, shared
battles, Overdrives, duels, and the battle Start. It also asks both sides who may command whom, and which reels they
read. The rules that are known to differ are in its list `Known`, by name: a new difference fails, and so does one that
is gone, until its line is taken out of the list. Nothing else has to change with it.

**`--with-ffxu --duel`** has the web client agree on two duels with the live player: PairA's challenge, and one of its own. Its own
check (`PvpStart.startProblem`) has to find nothing wrong with PairA's Start, and FFXU has to play the one that the web client's
modules make. The web peer has no game: its characters act on instinct at every turn, it compares no hashes, and it gives the
first duel up after six turns. Its team in the first duel is the player's own records under its characters' names, since FFXU
has to load them; in the second it is made from the save in PairA's Start.

**`--with-ffxu`** is `tools/mp-pair.sh --bot` with the web client in the bot's place, so its PASS means the same, and more:
the web peer walks as Yuna (`--model 2` of `mp_cross_peer.mjs`), so the player has to show its figure too.
After it every relay of the player's is judged: one that the web client's own reader drops is a FAIL. With `--room coop` or
`--room fiends` the web peer claims what a web page does in such a room and plays its part of the battle with the web client's own
messages: it reads the Start, says Ready, and after each of the host's hashes gives the commands of its own characters (an attack
on the first fiend's slot; of its fiends the instinct). `--web-host
--duel accept` (the default) answers a challenge, picks, sends records and says Ready; `--duel challenge` challenges
whoever joins.

## Atel scripts viewer & live debugger

The Atel script viewer and live debugger (`~` › **Atel scripts**, dev builds only; lanes B68 & B73, `unity/FFXUnity/Assets/FFXU/Runtime/Debug/AtelView/README.md`) shows the running room's (or battle's) Atel script, live VM workers, story-progress / storage-0 write watches, and opcode-`0x40` instruction breakpoints:

- **Native exports (`native/include/ffx_unity_atel.h`, backed by carried patch `docs/upstream/ffx-script-debug-hooks.patch`):**
  - `ffxu_atel_disasm(g, which, buf, cap)` disassembles the current running script (`which` empty/NULL) or a named map `.ebp`, monster (`m001`), or live controller (`ctrl:N`) into structured JSON with worker kinds, entry points, jump labels, decoded instructions, and native function names resolved via `FFX.exe` (`ffx_script::Natives`) and `symbols/ffx.sym`. Cached natively per script and dropped on room change.
  - `ffxu_atel_workers(g, out)` shares the frame-boundary worker sampler with `atel_stall.rs` (`worker_offset` layout) and returns a compact binary `"ATLW"` snapshot of every worker across active controllers (entry, level, PC, code offset, opcode/operand, request/native wait state, and per-update PC movement).
  - `ffxu_atel_watch_set(g, storage0_offset, width, target_value)` / `ffxu_atel_watch_clear(g)` arms or disarms a write watch on story progress (`0x0a00`, `g_SaveData + 0x0bec`, `u16`) or any storage-0 variable (`0x0000..0x0fff`, width 1/2/4, optional `becomes N`). Catches store opcodes (`0x20`/`0x21`/`0x23`/`0x24`), script native calls (`0x35`/`0x58`, resolving native symbol names), and non-Atel engine writes via a boundary diff.
  - `ffxu_atel_bp_set(g, controller, code_offset)` / `ffxu_atel_bp_clear` / `ffxu_atel_bp_clear_all` manages opcode-`0x40` instruction breakpoints (up to 4 per controller via `ctrl + 0x64`), restoring every written byte byte-exact on clear, room change (`atel_remove_ctrl_work` + boundary check), and view close.
  - `ffxu_atel_breaks_seq(g)` (zero-allocation poll token), `ffxu_atel_breaks_state(g, buf, cap)` (watch/breakpoint/hit JSON), `ffxu_atel_break_ack(g, hit_seq)`, and `ffxu_atel_block_checksum(g, controller, out_hash, out_len)`.
  - **Off by default:** when the view is closed and no watch is armed, zero native calls or allocations run per frame and the VM/boundary hooks exit after relaxed atomic loads.
- **Controls:** left pane lists workers (moved lit, waiting dimmed) and active **BREAKPOINTS (N/4)** (click to jump, `×` to clear); top bar has **Pause / Resume** (`Space`, held via `GameHost.HoldPause`), **Step 1** (`.`), **Follow** (`F`), **Search** (`/` or `Ctrl+F`), and the **Break on story change** / **becomes** / **S0+** watch bar; right pane shows the hit banner on a break (old → new value, controller, worker, entry, PC offset or native name, update number) and virtualized disassembly with clickable breakpoint gutter (`B`/`F9`, pad `Select`/`R3`). Works with mouse, keyboard, and gamepad (`Esc` or pad `B` closes) in both looks.
- **Self-tests:**
  - `--selftest-atel-view --devsave=7 --assume-focus [--battle=F,G,N] [--atel-shots=DIR] [--atel-cost=S]` checks the viewer, pause/step/resume, and closed/open cost.
  - `--selftest-atel-breaks --devsave=7 --assume-focus --mute [--watch-devsave=6] [--breaks-shots=DIR] [--breaks-cost=S]` verifies zero unarmed closed polls, sets an opcode-`0x40` breakpoint on save 7, confirms the hit, steps 1 update, clears it and proves byte-exact script block restoration via checksum, then arms a story-progress watch, loads save 6 (Besaid arrival cutscene), confirms the watch hit with worker & PC (`111 -> 112`), captures hit pictures (`01-bp-hit.png`, `02-watch-hit.png`), resumes, disarms/closes, and optionally measures unarmed vs armed frame work.

```
tools/xleft.sh --host x-boss run --headless --timeout 150 -- --selftest-atel-view --devsave=7 --assume-focus --mute --atel-shots=atel-s7
tools/xleft.sh --host x-boss run --headless --timeout 150 -- --selftest-atel-breaks --devsave=7 --assume-focus --mute --breaks-shots=breaks-s7
```

## One-way line triggers on the room map (lane B579)

The room map's one-way arrows come from the game's own event scripts, read by `native/ffx-unity-core/src/forced_paths.rs`
(modelled on the Atel readers above; lane B579). An event line trigger is a type-2 worker with a `TriggerSetLine` and
no map change in its worker; crossing it runs its crossing entry (trigger kinds 4-6: the line crossed; a touch
beginning or a crossing without one; after such a crossing, or a touch ending). Along at most 3 requests the reader
follows what those entries ask of the player's worker (the one that called `SetPlayer`): a `MoveSetTarget` that a
`MoveStart` follows, or a position set. When that place is within 100 field units (x and z) of the line and its floor
is clear of both ends of the line, the line is one way towards that floor: crossing it from either side leaves the
player there. The trigger must also be on whenever the room runs: a line whose script switches its own trigger off
once it has fired (a scene's line), or on only in one story state, or that another worker leaves off, is no way.
Anything else draws nothing: a story scene, a request behind a condition or off the entry's straight path (after a
jump, a `ret` or an `end`), a scene that takes the player elsewhere, the same floor level, a room exit, or an unread
request.

- **Export (`native/include/ffx_unity_map.h`):** `ffxu_forced_lines(g, map, out, cap)` fills rows of
  `worker, direction, to_x, to_z` (`1` towards the floor above the line, `2` towards the floor below; field y is down;
  `to_x, to_z` where the script's first carry lands, in field units from the line's middle, 0 when the script computes
  them) with the decided lines of a room and returns their count. The map points an arrow towards `to_x, to_z` when
  the floor lies level across the line itself. It returns `-1` before the game runs or without the classic
  archive, and `-2` while the room's script is still being read.
- **Tests:** `tools/native.sh test linux -p ffx-unity-core forced_paths -- --nocapture`. `sins02` (map 203) lines
  17-20 give the drops seen live; a story trigger, a follower's walk and a far scene give no direction; so does a
  line that fires once, one that a story state switches on, a request after a jump, a `ret` or an `end`, and a
  request of a worker the script does not have (19 tests; the lane's 8 and the review's 11).
- **Census** (`FFXU_FORCED_CENSUS=<file>` writes one row a line: map, event, the player's workers, worker, the line's
  ends, verdict, why, whether the gamedata reader has it, the carry's height, its distance from the line, and what
  the crossings ask): 329 rooms, 140 lines in 57 events. 5 are decided, all drops, in 2 rooms: Sin `sins0200` lines
  17-20 and Omega Ruins `omeg0000` line 42.
  135 draw nothing: 19 ask for nothing, 20 are switched (a scene's line, or on in one story state only), 36 are story
  scenes, 43 ask behind a condition, 11 carry to the same floor, 3 are room exits, 3 are scenes that take the player
  elsewhere. Read before the review (which added the switch rule and the straight path) 12 were decided.
- **Drawing:** `unity/FFXUnity/Assets/FFXU/Runtime/Map/README.md`: arrows on the minimap and the full map, revealed
  with the fog.

## Shops (lane B102)

Item shops (MainMask `0x2000`, slot `0xd`) and weapon/armour shops (MainMask `0x1000`, slot `0xc`) read live shop state via `ffxu_shop_state` (`"FXSH"` v1, `native/include/ffx_unity_shop.h`), separate state/model/driver (`Runtime/UI/Shop/ShopState.cs`, `ShopModel.cs`, `ShopDriver.cs`) from UI Toolkit drawing (`ShopView.cs`, `Resources/ffxu-shop.uss`), and drive the game's own shop through scan-code inputs only (never mutating gil or inventory directly).

- `--selftest-shop=item --loadpack=PATH --assume-focus [--shop-shots=DIR] [--shop-choice=N[,M]] [--shop-actor=ID|--shop-npc=X,Y,Z] [--shop-via=X,Y,Z]`: opens the merchant's item shop, verifies Remastered & Classic looks, B30 backdrop on/off, 130% UI scale layout bounds, B85 first-click-select / second-click-confirm, buys 1 item by mouse (checking exact gil & held delta), switches to Sell, sells 1 item (checking exact gil & held delta), and closes cleanly via Cancel.
- `--selftest-shop=weapon [--loadpack=PATH|--devsave=N] [--shop-choice=N[,M]] [--shop-warp=MAP] [--shop-actor=ID|--shop-npc=X,Y,Z] [--shop-via=X,Y,Z] [--shop-shots=DIR] [--shop-no-sell]`: opens a weapon/armour shop, verifies compare pane & both looks, buys 1 affordable weapon (handling `BuyConfirm` + `EquipConfirm` without bleed), checks exact gil & equipment-count delta, checks Sell tab & sells bought gear back, and exits cleanly.
- `--selftest-shop=clip-mouse` / `--selftest-shop=clip-pad` with `--shop-clip=DIR --frame-limit=60`: records every frame (`FrameClip`) of a full purchase by mouse or by virtual gamepad for 60 fps MP4 encoding.
- `--selftest-shop=probe`: logs actors, talk choices, and shop stock for merchant discovery. Every wait enforces a 5 s stall fail guard.
- `--selftest-shop=cursor-sound --devsave=55 --shop-warp=221 --shop-actor=8410 --shop-choice=0 --assume-focus` (lane B476; O'aka XXIII on the Mushroom Rock road, his weapon shop; any other weapon shop with `--shop-warp`/`--shop-actor`/`--shop-choice` works the same): marks every third sellable piece of the weapon Sell list a Favourite (so one D-pad step is several of the game's rows), presses Down and Up on a virtual gamepad, and logs per press the rows, the taps FFXU fed and the game's cursor sounds queued and dropped (`ffx selftest shop cursor-sound: press ...`). PASS when every press that moved the list queued exactly one cursor sound, and the player's own presses still sound once with the marks cleared. Add `--cursor-sound-trace` (or `FFXU_CURSOR_SOUND_TRACE=1`) to log every cursor sound the game queues, with the game's update and whether it was kept or dropped, and every quiet window.
- `--selftest-shop=lists --devsave=55 --shop-warp=221 --shop-actor=8410 --shop-choice=0 --assume-focus` (lane B509; any weapon shop, as above): in the Sell list, taps the game's page keys (R2, L2) to both ends and checks each end is the full last or first page with the cursor on it; then marks up to 37 rows for sale (every third sellable row from the twelfth; every second or each row in a smaller inventory), sells the batch and logs `ffx selftest shop lists: PASS page down: ...`, `... PASS page up: ...` and `... PASS batch fewest taps: 37 of 37 rows in T s (x s a row), first sale after F s from cursor C; rows whose walk scrolled the window n1 x m1 s, the others n2 x m2 s; page keys on k rows`. `--selftest-shop=lists-steps` walks the same batch the old way (one Up / Down tap a row): its batch line is the before number. One line a sold row gives its time, the taps of its walk and the window and cursor before and after it (`ffx selftest shop lists: row N: T s, S steps, P page keys, first a->b, cursor c->d`). The tap counts come from the input layer's press counter and can lag a row; cursor, window and time are the game's state. Developer saves only: the batch is sold. PASS when both ends are reached, every marked row sold for gil and at least one walk scrolled the window.
- `--selftest-results-gear --devsave=79 --battle=17,0,1 [--look=classic] [--results-gear-hold=S] [--results-gear-shot]` (lane B360): fights a battle that drops equipment, waits for the results screen and logs each "Equipment won" row as text (name, slot dots, sell value, owner, one or two lines, the boxes of its parts); PASS when every row shows the dots and known sell value from `arms_rate.bin` (loaded read-only at boot without visiting a shop) and nothing leaves its row (no `--battle-win`: its forced end rolls no drops). `--results-gear-hold` keeps the screen up first; `--results-gear-shot` saves `results-gear.png` in the run's data folder.
- `--selftest-gear-exchange --devsave=79 --battle=17,0,1 [--look=classic] [--gear-exchange-shots[=DIR]]` (lane B386; `DIR` is absolute or a name under the run's data folder): packs the developer save via `RequestSavePack`, fills all 200 equipment slots at `g_Equipment` (`0x44dc`) by cloning that developer save's own real equipment entries (with `worn_by = 0xff` and recomputed `SaveLibrary.Crc`), reloads via `RequestSaveLoad`, fights an equipment-dropping battle into the live `TkBtlEndCtrl` Gear exchange screen, verifies 200 native `ffxu_battle_end_held_gear` records, whole-row fit, no `↑/↓ more` overlap, held row slot dots / gil sell price / character, simultaneous held & won detail panels, 1-step-per-notch wheel scroll with zero bounce, and keyboard cursor tracking, then stages `Soft Armguard` (`w088`) and skinned gear (`w080`) in `SpoilsModelStage` and saves shots `01-exchange-hover-*`, `02-exchange-scrolled-*`, and `03-exchange-w088-*`. Lane B461 adds: the held list is scrolled to its bottom and the run fails if the panel or the list changed height on the way (log `held height top= middle= bottom=`, shot `04-exchange-bottom-*`); staged like the game's own screens, a chest's gear exchange while the native side still holds a steal (it must be titled "Gear exchange" and list no stolen row; `04-exchange-chest-*`) and the results of a battle with one thief (`05-results-one-thief-*`) and of one with three thieves (`06-results-three-thieves-*`). The live rules are read once the view's own animations have ended, and a row is judged by what is shown of it (the list box clips the rest). The panel's motion (lane B461) is read from the view's frame log, which is written only while a check has `BattleEndView.LogFrames` on: this self-test turns it on while it runs, and a game's own results never write it (lane B492; EditMode: `TheFrameRingIsWrittenOnlyWhileACheckReadsIt`).

## Monster Arena (lane B289)

The Monster Arena screens (pre-unlock capture list, unlocked area selector, per-area fiend lists with capture counts and battle fees, Area Conquest / Species Conquest / Original creation lists, and fight confirmation / notice modals) run inside `TkMenuCtrlHelp` (`MainMask` bit 11 / `0x800`, slot `0xb`, `sa_menu` `sbin == 8`, `mon_boku`). Live screen state is read via `ffxu_arena_state` (`"FXAR"` v1, `native/include/ffx_unity_arena.h`), and the 139-entry capture table + unlock flags are read via the shared `ffxu_arena_captures` reader (`"FXAC"` v1, also used by lane B291 `capture-helper`). State/model/driver (`Runtime/UI/Arena/ArenaCapturesState.cs`, `ArenaState.cs`, `ArenaModel.cs`, `ArenaDriver.cs`) are separated from UI Toolkit drawing (`ArenaPage.cs`, `Resources/ffxu-arena.uss`), and navigation drives the game exclusively through scan-code taps.

- `--selftest-arena=probe --devsave=82 --assume-focus [--arena-unlocked=0|1] [--arena-shots=DIR]`: seeds unlocked or pre-unlock Monster Arena flags on a developer save, warps to `nagi07` (map 307), walks to the Arena Keeper (`n049`, actor 8241), and logs the dialogue choices.
- `--selftest-arena=preunlock --devsave=82 --assume-focus [--arena-capture-choice=N] [--arena-shots=DIR]`: verifies the pre-unlock capture list (`mon_boku` pages 18-19), paging Prev/Next by mouse driver, both looks (Remastered & Classic), and closing via Back.
- `--selftest-arena=unlocked --devsave=82 --assume-focus [--arena-fight-choice=N] [--arena-shots=DIR]`: verifies `ffxu_arena_captures`, Area Select, Besaid Fiend List, "not caught" notice modal, Fight Confirm Yes/No modal (Fee & Remaining Gil), Cancel back, Area Conquest creations, and launching a live training battle in both looks.
- `--selftest-arena=shops --devsave=82 --assume-focus [--arena-weapon-choice=N] [--arena-item-choice=N] [--arena-shots=DIR]`: verifies the Monster Arena's Weapon Shop and Item Shop in both looks.
- `--selftest-arena=help --devsave=82 --assume-focus [--arena-shots=DIR]`: opens Triangle › Help (non-arena `sa_menu`, `SA_MENU_SBIN == 5`, shared `MainMask` bit 11), verifies the generic fallback in both looks, and closes cleanly. Every wait enforces a 5 s stall fail guard.

## Tutorial Helper Machines / Sphere Monitors & Help (lane B304)

All 12 world tutorial helper consoles ("Sphere Monitors", object model `0x5010` / `20496` across Besaid, Kilika, Luca, Mi'ihen, Djose, Guadosalam, Thunder Plains, Macalania, Bikanel, Calm Lands, and the Airship) open `TkMenuCtrlHelp` (`MainMask` bit 11, `SA_MENU_SBIN == 11`, `s_monitor`, 34 pages), sharing the same `sa_menu` engine and localized `helpgra` illustrations (`help5.dds.phyre`–`help16.dds.phyre`) as Triangle › Help (`SA_MENU_SBIN == 5`, `now_help`, 155 pages). `arena.rs` emits visible `kind == 6` picture records, off-screen `Dummy` target Back/Exit/Prev/Next flags, `AtelGetSphereMonitor` (`0x00772730`), full-screen background occlusion filtering, and jump-page skipping (`0/15/16`). `ArenaModel` + `ArenaPage` + `HelpDiagramCache` render single-column menus, 2-column topic grids (`Basic Terms`, `Overdrive Modes`), diagram-only pages (`Basic Controls`), side-by-side & stacked illustrated articles, 2×2 callout cards (`Battle Mode`), and rich-text prose in both Remastered and Classic looks.

- `--selftest-tutorial-machines=calm --devsave=82 --assume-focus [--tutorial-machines-shots=DIR]`: walks to the Calm Lands Sphere Monitor (`nagi00`, map 223, `f016` / `w62`), exercises Main Menu (Page 13: Tutorials, Fiend Info, Basic Terms on PC HD Remaster), Tutorials submenu (Page 12), Fiend Info (Page 9), Basic Terms 2-column grid (Page 18), Battle Mode (`help6` + 4 callouts), CTB Window (`help7` side-by-side), Overdrives (`help9` stacked diagram + prose), and Elements prose in both looks, and exits cleanly.
- `--selftest-tutorial-machines=kilika --devsave=14 --assume-focus [--tutorial-machines-shots=DIR]`: verifies the Kilika Inn Sphere Monitor (`ptkl14`, map 152, Page 14 without Fiend Info) and its Tutorials submenu.
- `--selftest-tutorial-machines=help --devsave=82 --assume-focus [--tutorial-machines-shots=DIR]`: opens Triangle › Help (`now_help`, `sbin == 5`), verifies Basic Terms 2-column grid and Overdrives (`help9` stacked diagram + prose) in both looks, and closes cleanly. Every wait enforces a 5 s stall fail guard.

## Formation (lane B117)

Triangle-menu Formation (option menu id 6; `MainMask & 2` with `TkMenuCtrlMain` states `0x0a..=0x18`) reads live menu state via `ffxu_formation_state` (`"FXFM"` v1, `native/include/ffx_unity_formation.h`), separates state/model/driver (`Runtime/UI/Formation/FormationState.cs`, `FormationModel.cs`, `FormationDriver.cs`) from UI Toolkit drawing (`FormationView.cs`, `Resources/ffxu-formation.uss`), and reorders the party strictly through the game's scan-code inputs.

- `--selftest-formation --devsave=N [--party=HEX] [--formation-shots=DIR] [--formation-cost=S]`: opens Triangle › Formation, checks panel bounds and both looks (Remastered & Classic), swaps front↔reserve (when reserve exists) with keyboard and mouse click-pairs, swaps two front members by mouse, cancels a pending pick with Back then closes the page, verifies `Snapshot.Save.Frontline` matches the drawn active order after closing, checks Items opens unaffected, and optionally measures shut vs open main-thread work. Every wait enforces a 5 s stall fail guard.
- `--selftest-party-bars --devsave=N [--party-bars-shots=DIR] [--party-bars-label=TAG] [--party-bars-cost=S] [--party-bars-hurt] [--party-bars-ui-scale=PCT] [--party-bars-formation]` (lane B277): opens the Triangle menu's party table, checks panel bounds, bar widths (HP, MP, S.Lv AP progress from `ffxu_party_ap_progress`), B94 HP warning classes, and both looks (Remastered & Classic). With `--party-bars-hurt`, runs a quick battle to hurt an ally below 50% HP, captures the hurt party, then uses a Potion in Items and verifies the party table's HP bar updates live on return. `--party-bars-formation` captures Formation with the same bars; `--party-bars-cost=S` measures open main-thread work and per-frame allocations. Every step enforces a 5 s stall guard.
- `--selftest-abilities-page --devsave=N [--abilities-shots=DIR] [--abilities-cost=S] [--abilities-hurt-battle]`: opens Triangle › Abilities (lane B152), checks the panel fits and both looks, that the cursor row has the game's description, that tab clicks and the wheel walk the game's cursor, and visits every member with the L1/R1 taps a member click sends. A field spell is refused on a full-HP target and cast on a hurt one (with `--abilities-hurt-battle`: one ally Attack in a quick battle, then the game's own win); a field spell nobody needs is refused at the list. Back closes the page. `--abilities-cost=S` measures main-thread work, render thread and GPU shut and open. Every wait has a stall guard.
- `--selftest-party-picker --devsave=N [--party=HEX] [--picker-shots=DIR] [--picker-cost=S] [--picker-cycles=N]` (lane B150): from field control opens the Triangle menu and, for each option that asks for a member (Abilities, Equipment, Status, Overdrive, Sphere Grid), checks the picker's cards (one per row the game draws, the game's cursor outlined, refused rows greyed and refusing clicks, a posed 3D model each, the panel on screen), moves the game's cursor with the keyboard, clicks a member and checks the page shows that member. On Status it checks the member strip and a strip click (the game's L1/R1). Also the picker's Back, Items › Use's "use on whom" window, N opens and closes (default 20) that grow nothing (kept models, live instances, render textures, GameObjects), the first open's main-thread work, and nothing posed or drawn while shut. `--picker-shots` saves both looks, two frames apart; `--picker-cost` measures the frame shut and open. `--no-picker-3d` turns the staged models off. Every step fails after 5 s without progress.
- `--picker-garments[=MODELS]` (lane B247), with `--selftest-party-picker`: measures the cloth surfaces of the staged
  models with each check as `--pose-garments` does (`ffx selftest picker: garments <page> <model>` lines). Nothing
  moves a cloth surface in the picker: each is drawn by its skin.
- `--picker-closeup=MODEL` (lane B247), with `--selftest-party-picker --picker-shots=DIR`: in the pictures that member's
  cell is drawn close on the hips (a garment and the legs it hangs over) instead of the whole body; the rest of the
  picker as the player sees it.
  That close-up is 2.4x the whole body and crops the head and shoulders, so it shows a garment, not how the member
  is sized beside the others.
- `--picker-yaw=DEG` (review B511), with `--selftest-party-picker --picker-shots=DIR`: every member's cell camera is turned DEG
  degrees more about its figure in the pictures (180: from behind, where a dress's train hangs). The player's picker has no
  such turn: the stage draws every figure from the front.
- The chooser's figures are on one frame (review B511, the owner's report of 12-18 02:35): one camera distance for every
  member and one floor line for their feet, so a short character is drawn shorter than a tall one, not as tall.
  `--picker-models` checks it with a `frame` line (`ffx picker models: <step>: frame N figures, ...`): every figure on
  that distance, none over 1.3x the median height, none with its feet or head outside its cell; the run fails otherwise.
- `--picker-hurt` (optional `--picker-battle=F,G,N`, lane B285), with `--selftest-party-picker`: runs a quick battle at 4×
  to hurt one ally below 50% HP (`picker-hp-low`) and one at or below 25% HP (`picker-hp-critical`), returns via the game's
  win, opens the Status picker, captures both looks, and verifies the live HP classes on the cards.

## Equipment page (lane B153)

Triangle-menu Equipment (`MainMask` bit 4 / `0x10`, slot 4, `TkMenuCtrlEquip`) reads live state via `ffxu_equipment_state` (`"FXEQ"` v1, `native/include/ffx_unity_equipment.h`), separates state/model/driver (`Runtime/UI/FieldMenu/EquipmentState.cs`, `EquipmentModel.cs`, `EquipmentDriver.cs`) from UI Toolkit drawing (`EquipmentPage.cs`, `Resources/ffxu-equipment.uss`), reuses lane B80's `GearCompareModel`, and equips strictly through the game's scan-code inputs.

- `--selftest-equipment-page --devsave=N [--party=HEX] [--equipment-shots=DIR] [--equipment-cost=S]`: opens Triangle › Equipment, checks panel bounds and both looks (Remastered & Classic), cycles every member via R1 and member-strip click, verifies hover-only compare preview, equips weapons and armour via mouse click and keyboard confirm (handling HP/MP drop confirmation dialogs), checks Armour's unequip row, closes via Back, verifies `Snapshot.Save.Members[chr]` matches what was drawn, and optionally measures shut vs open work. Every wait enforces a 5 s stall fail guard.

- `--selftest-status-page --devsave=N [--status-shots=DIR] [--status-cost=S]` (lane B162, `StatusPageSelfTest`):
  opens Triangle › Status and Overdrive, checks the panel's bounds (no clipping) and both looks, switches
  members with L1/R1, opens Status sub-pages with Confirm and leaves them with Back, sets an Overdrive
  mode by click-driven game input and checks the save's mode, checks the other Triangle pages are
  unaffected, and measures main-thread work shut and open. Lane B373 adds a Next Page walk: Confirm on a
  sub-page three times, with the panel's laid-out height read on every frame (`ffx selftest
  status-page: next page N ...`, per frame `ctrl/sub:height`; the first frames after each press pictured
  `04-next-N-fM.png`). A frame between two settled pages may show either page's height, never a third
  one, and the run fails on one. Every step fails after 5 s without progress or 45 s in a stage.

- `--selftest-menu-lines --devsave=N [--menu-lines-shots=DIR] [--menu-lines-label=TAG] [--menu-lines-overdrive]` (lane B293): opens Triangle › Sphere Grid, verifies single-line non-overflowing layout of the header, party switcher pills, basic sphere counts, and stats row in both Remastered and Classic looks (capturing `<TAG>-sphere-grid-remastered.png` / `-classic.png`), and with `--menu-lines-overdrive` opens Triangle › Overdrive › Set Mode, captures both looks, verifies single-line headers, and runs a live virtual-keyboard arrow-key walk logging each move against FFXU's 17-mode grid. Every wait enforces a 5 s stall guard.

## In-game bug report (lane B111)

**Insert** in the game (Settings › Controls › FFXU › Bug report; rebindable) opens a small box over whatever is up: the field, a battle, a game menu, a cutscene or the Esc menu (not while the game changes rooms or shows its title screens: a notice says so). The game is held while the box is open. Type what is wrong; **Ctrl+Enter** or the box's **Save** button files the report, **Esc** or **Cancel** leaves nothing behind (lane B387: the two buttons beside the help line are for the mouse and run exactly what the keys run; neither takes the focus, so the field keeps the keyboard). It is in dev and release builds alike: it only writes files under the data folder and sends nothing.

**Drag the box** (lane B409): press on its title row (the move cursor over the whole row and the two-bar grip beside the
title say so), on its note or on its empty area, and drag: the box follows the pointer 1:1 in panel units (the UI scale and
the safe area respected) and never leaves the window (clamped on every move, and when the window is resized). The field,
Save and Cancel are not handles. The box takes the pointer; letting go anywhere, the panel taking the pointer from it
or a cancelled pointer (the system took a touch) ends the drag. A click without movement does nothing: the field keeps the focus and its caret. While the box is dragged
the dim fades to clear in 150 ms, so the game shows as the screenshot in the report keeps it; once the box has been moved
it stays at a light dim (0.2) until the box closes. The field keeps its text and the focus through a drag, and typing works
right after it. Where the box was left is where the next Insert of the same run finds it (clamped to the window); a new run
starts with it centred. A move allocates nothing, except the first of a drag, which allocates 112 B once in the player (probably
the dim's fade starting; EditMode, where nothing fades, sees 0 B over 40 moves). A closed box costs nothing.

Each report is one folder under the data folder (`--data-dir`, else `FFXU_DATA_DIR`, else Unity's `persistentDataPath`: `~/.config/unity3d/ffx-unity/FFX Unity/` on Linux), named by its time and its room, `reports/2026-12-06_1912_klyt01/` (a second report of the same minute gets `_2`):

- `report.md`: the text; the time; the build (number and commit, from the `ffxu-build.txt` the player build writes beside its executable; "unknown" without one); the look; the place (area, room, map number, room code, level); the mode (the field, a battle, a game menu, a cutscene, a movie); the leader's position and facing; the camera (mode asked and drawn, the camera drawn, the game's camera channel); the battle (every battler, whose command window is open); the game speed; a short `## Frame times` block over the last ~10 s (main-thread work minus waits/sleeps, render thread, GPU (labelled `unavailable (Unity provides no GPU timer on Linux OpenGLCore)` there, the one case Unity's manual lists without GPU time; `unavailable (no GPU timing samples on <API>)` anywhere else it has no sample), and time between frames as mean, p95, p99 and worst with age); the settings that matter.
- `screenshot.png`: the game as it was in the frame the box opened in (the box is not in it), with the UI.
- `map.png`: the room map as the Esc menu shows it (none in a 2D room or a battle).
- `snapshot.txt`: the game-state snapshot, every section as the F12 Snapshot page dumps it, with every record and up to 500 lines a section, followed by `== FrameTimes ==` (the graphics API, look, camera mode, game speed, summary stats and every frame sample from the last ~10 s).
- `player-log-tail.txt`: the end of the player log: its last 1,500 lines within 1 MiB, with a line the game logged over and over said once, where it first came, with how many more times it came (one engine warning is logged about 65 times a second at the moment, and was 397 of a report's 400 lines).
- `quick-save/`: a quick save made with the report where the game allows one; elsewhere `report.md` says why not (a battle, a cutscene, a menu; Anywhere saves off).
- `last-save/`: a copy of the save file written last (an autosave, a numbered slot or a quick save of either book), found before the report's own quick save.

The main thread reads the state in the frame of the key and writes no file: the picture is taken into a render texture at the end of that frame and read back in the next (Unity's own `CaptureScreenshot` has the main thread wait for it: 30 ms at 1920×1080 on x-left); the box waits for that read-back, two or three frames after the key, so it is not in the picture, and one that comes back all dark (a hidden display's read-backs do at times) is taken again with the box still down, three times at most (then `report.md` says the picture is dark); the PNGs are encoded and everything else is done on workers (the folder's name is chosen there; the files are written under the saves lock while a save is copied), the room's map is drawn with the box up, in a frame of its own after the box's first, and read back asynchronously on the following frame (lane B129), and the toast "Report saved: reports/…" comes when the last file is there. The game's place name is read on a worker when the room changes (`Ui.PlaceNow`, the Esc menu's rail uses it too).

The lead's listing: `tools/bug-reports.py --data DIR` prints the reports not listed before, each with its `report.md` header (the place, the mode, the build, the look and the text), and remembers them in `reports/.seen`. `--all` lists them again, `--dry` lists without remembering, `--new` prints the new folder names only, `--full` adds each whole report, `--saves` the copied saves' sizes, and folder names list those whatever their age. `--data` defaults to `$FFXU_DATA_DIR`.

- `--selftest-esc-shell --devsave=7 --assume-focus --mods`: pictures of every Esc menu page in the window shell
  (lane B453): Home, Saves, Special features, Rename characters, Quit, Mods, Settings › Display and Settings › Mods at
  the first size and UI 100%, then Home, Settings › Mods and Mods at every other size, at UI 150% and in the Classic
  look. `--esc-shell-sizes=WxH,...` (default `1920x1080,2520x1080,1440x1080`), `--esc-shell-shots=DIR` (default
  `esc-shell-shots` under the data folder) and `--esc-shell-tag=TAG` (default `shell`) name the sizes, the folder and
  the file prefix (`TAG-PAGE-WxH-SCALE.png`). Each page logs `ffx esc-shell: PAGE WxH scale S -> FILE | REPORT` with
  the shell's layout checks (crumbs, Back/Close, badges, the foot's corners against the panel's: `ShellChecks`); a
  `FAULT` in any fails the run. A page the save can't open is logged as skipped.
- `--selftest-world-marks --devsave=7 --mods --assume-focus`: mod API 62's marks (lane B602). A throwaway mod, written
  into the run's own mods folder, stands a label at the leader's place and sets a ping with `ttl = 2`. The labels' alpha
  is read every frame: 1 in the field, 0 with the Esc menu open, 0 through a room load and 1 again after it, 0 in a
  battle; the ping is read at 1.5 s (half faded) and 2.5 s (gone). `--world-marks-room=MAP` (default 17) and
  `--battle=F,G,N` (default 8,0,4) name the room and the battle. Each state logs an `ffx world-marks:` line.
- `--selftest-encounters --devsave=64 --mods --allow-network-mods --assume-focus`: mod API 63 (lane B614). Two throwaway mods
  walk the leader in a circle with the F3 booster at "ten times": no battle while one has them off, one again after that mod
  is stopped; a held battle that starts by itself after 8 s; warps refused (while it waits, in the battle, rooms 23, 399,
  393, 398, 0, 1, 2, 292, 365, 230, 240, 321 and 352, an entrance the room lacks) and one that arrives
  (`--encounters-warp=ROOM,ENTRANCE`, default 136,1). First it reads the weights of the room's formations and of room 97's,
  which it never enters: neither may be all 0. Each step logs an `ffx encounters:` line. `--selftest-timeout=S` (default 300).
- `--selftest-mod-window-input --devsave=7 --mods --assume-focus`: who hears the wheel over a mod's window, and its resize
  grip (lane B610). A throwaway mod opens a window that scrolls and a resizable one anchored bottom right; a virtual mouse
  turns the wheel over the first and beside it with the game's camera, drags the grip out and back, then turns the wheel
  in the Free camera, with its cursor locked and with it free at the save sphere's choice. Each step logs an
  `ffx window-input:` line; two pictures go to `--shots=DIR` (default `mod-window-input` under the data folder).
- `--selftest-pc-menu-bench --devsave=7 --language=en --assume-focus`: the Esc menu's own cost (lane B7, gated again by
  B123, extended by B129). Opens it cold (the first Escape after boot), warm, and after a live UI-scale change
  (`open_scaled`), then files an in-game bug report (`bug_report`). Gates each open on the menu's own share of its two
  frames (`menu_ms`: the worse frame less the 60-frame median baseline before the press and the 5-sample median pause
  edge, the rail's map still left out) at 1 ms (or `--pc-menu-gate-ms=N`), on `still_ms` (≤ max(3, gate) ms), and on
  `bug_report` longest frame (≤ max(15, 3 × gate) ms); the idle windows gate heap growth and UI time.
  Each open logs `ffx pc-menu open_cold|open_warm|open_scaled: ...` and
  `..._threads: work0_ms work1_ms render0_ms render1_ms gpu0_ms gpu1_ms still=WxH`, and `bug_report` logs main-thread,
  render-thread and GPU mean/p95/p99 and longest frame. The run ends with
  `ffx selftest: PASS|FAIL (pc-menu-bench: ...)` naming any failing gates. `--pc-menu-alloc-trace` names the
  player-loop systems over 0.5 ms in each open frame (`ffx pc-menu slow:`). `--pc-menu-ui-scale=S` or
  `--pc-menu-window=WxH` changes the UI scale or the window before the cold open, which is then the first open after
  that change. Judge it on x-left `--exclusive`.
  Lane B280, lane B395: last, it reopens the menu on Settings › Interface and drags the Interface scale slider one
  stop per frame from the floor to the top and back with the press held (`drag_each_frame`). The knob and the value
  follow; the size itself waits for the release, so a rest on a stop (`drag_rest`, 90 frames on four stops) does not
  relayout. It then holds the pointer within one stop (`drag_hold`). It leaves the saved setting alone. Each logs
  `ffx pc-menu drag_...: work_ms render_ms gpu_ms` (mean/p95/p99/max), heap growth and collections; reported, not gated.
  Lane B140: these times are the main thread's work, not the box's. A hidden run sits in a control group with a CPU
  quota of 4 cores (`tmc launch` on x-boss, `systemd-run` for x-left's headless runs) while the player asks for 5-7,
  so the kernel keeps every thread of it off the processors until a 100 ms period ends: 60-86 of the 120-130 periods
  before a key were throttled, and a frame came out at 14-24 ms whose main thread ran 1-4 ms. The kernel's own account
  (the "full" line of the group's `cpu.pressure`, time when nothing of the run could run, beside the main thread's
  processor time) is the *box's hold*, taken out of every frame the gates measure (`PcMenuMeasurements.LastHoldMs`); a
  frame is never cut below what its main thread ran. Not the "some" line: it also counts job workers waiting for a
  processor while doing real work, and took real frames of job work down to a tenth (review of B140). Only a run whose
  group (or a parent) has a CPU quota is read; elsewhere (x-left's windowed runs, a player's own machine, Windows,
  macOS) nothing is read and the hold is 0. Frames outside the bench and `--pc-menu-metrics` keep their whole work. The lines
  keep the profiler's figures too: `box_hold_ms` (the largest hold), `still_raw_ms` (the rail's still as the clock saw
  it: `still_ms` is without the hold during its draw) and `raw_longest_ms` (the longest frame with it in). With `--pc-menu-alloc-trace` a bug report logs each frame from its key to its toast, `ffx report frame +N:
  work … span … main-thread CPU … the box's hold …`, with the player loop's systems over 0.5 ms for a heavy frame.
  Lane B567: the bug report's gate (`longest_ms`) reads the main thread's own CPU time in each frame, from the thread's
  clock read around every frame on Linux (with or without a quota), because the profiler's figure also holds the time the
  main thread waited for the job system's workers or was kept off its processor by a busy box: that failed releases 261
  and 262 (frames of 26.4 and 18.3 ms; a frame of 18.3 measured in the lane had a main thread that ran 5.6 of it) and
  half of x-left's quiet runs. Without the clock (Windows, macOS) the profiler's figure less the box's hold stands. A line
  `ffx pc-menu bug_report frames: …` (always) names the gated frame and the key's frame: the profiler's work, the CPU
  time, the player loop's five phases, collections, allocated bytes and FFXU's parts of the main thread's time; when
  another frame had more time to it by the clock, that frame is named too (`the longest by the clock +N`, the frame behind
  `raw_longest_ms`), so a wait the CPU figure leaves out (a read-back, a file) is seen without the trace. A report made
  without the bench's loop (normal play, the report's own self-check) has the clock read from one sample to the next for
  the frames after the key's; the key's frame's CPU time is not read there (its line says so) and its whole work stands
  (review of B567). A bug report's own quick save raises no "Quick saved" toast and shows no picture beside it (nothing in
  play says the save was made: the report's toast names the report's folder; the save's own picture in the save list is
  made as for any quick save):
  that toast's frame was the longest of every report (10-14 ms on x-boss, 16-21 on x-left). With the trace, the quick
  save's marks are `ui: save tick`, `save: write finished`, `save: notice raised`, `save: marks copied` and
  `save: notice picture`.
- `--selftest-bug-report [--bug-report-when=field|battle|menu|cutscene] [--battle=F,G,N] [--bug-report-text=…] [--bug-report-drag=DX,DY]`: with a save (`--devsave=N` or `--loadpack=SAVE`; without one the run stands at the title and fails after 120 s with `the field never came`), opens the box where asked, four seconds after the player first has control (a room's first seconds are the look's set-up; `battle` asks for the battle itself: `--battle=F,G,N`, default 3,0,0, Besaid's ordinary one, because 8,0,4 is Yuna's scripted battle, whose command window waits on its intro; `menu` opens the game's field menu and presses half a second later, when it is drawn; `cutscene` wants a save that plays one, `--devsave=22` (Luca's movie and the scene after it): two seconds after its room's map is in, since a cutscene room's first second can be black), types the text, drags the box (lane B409, below), files the report as the player would, and ends the run with PASS or FAIL (FAIL too when the screenshot is dark outside a cutscene, or the report names another room than the key's frame) and a line (`ffx: selftest: bug report: …`) naming the folder's files, the place, the quick save and the cost: the key's frame, the box's first frame and the submit frame, and over the frames from the key to the toast the longest, mean and p95 of the main thread's work, the render thread and the GPU. It keeps pictures of the box in the data folder: `bug-report-box-<when>.png` as it comes up, and (lane B409)
- `--selftest-pause-map --devsave=22` (a save that starts in a cutscene; `--devsave=7` for the field; run with `--assume-focus --mute`; lane B471): the Esc menu's room map after its sub-pages, in a real player. Settings, two bug reports one after the other from there (the owner's way, the white map box of 2026-12-16 16:28), Back to Home; the room map's still asked for at another size while Settings is up, Back to Home; every other sub-page and back; a report from Home; the menu closed and opened again. At each return to Home the rail's picture must be live (its RenderTexture has its graphics resource) and the frame is taken to `selftest-shots/pause-map-N-<step>.png`, the map box's mean colour logged from both ends of the frame. A white box (mean at least 180/255) or a picture whose texture is gone under a shown box fails. Ends `ffx selftest: PASS|FAIL (pause map: …)`.
  `bug-report-dragging-<when>.png` while it is dragged and `bug-report-dragged-<when>.png` once it has been moved. The drag:
  the self-check puts its own text in the field and types into it once before anything is touched (its own keys: they say
  whether its typing can reach the field at all), puts the text back, clicks the title row (nothing may move, and the field
  keeps its focus and text), presses on it, moves the held pointer by DX,DY panel units (default 120,60; stopped at the
  window's edge) in twenty moves, lets go, and checks that the box moved exactly as far as the window allows, is wholly on
  screen, that the drag ended, that the field kept its focus and text, that typing right after it reaches the field (the
  typed text is in the field and nothing else changed, wherever the field's caret was: the check does not place it), and
  that the moves allocated nothing. `ffx: selftest: bug report: drag: …` logs the window, the panel and the UI scale, the
  box's rectangles before and after (panel units and pixels), the dim's alpha while dragging and after, whether the typing
  reached the field before and after the drag and what the field read when it did not, the moves' bytes (how many moves
  allocated, the first and the most), and what whole frames allocated with the box up, idle and dragging (whole frames,
  with the check's own text and stills in them: not the box's cost). With `--pc-menu-metrics --pc-menu-alloc-trace` it also logs `ffx pc-menu slow: report key|box|map ...`: the player loop's systems over 0.5 ms in the key's frame, the box's first and the map's, for finding where a heavy frame's work went.
- The player build writes `ffxu-build.txt` (number, commit, whether the tree was clean) and the game logs it once at start: `ffx: build 069 (`a1b2c3d4`, release)` (a dev build's: `dev (`c6fb1356`, dev, with uncommitted changes)`).

## Game speed folds ticks in every room (lane B351)

Above x1 the game runs the frames that are due as one tick of several frames (`Sg_FrameSync`), but only when
`Sg_CanSpeedUp` (`0x0081fd30`) says yes. The PC port's booster makes it say yes at once; FFXU's speed is the host
clock, not the booster, so the game's own refusals stayed and those rooms ran one frame per update whatever the speed
(the owner, 2026-12-14, inside Sin's `sins02`: "game speed doesn't affect this room"). `native/ffx-unity-core/src/
speed_up.rs` chains `Sg_CanSpeedUp` and answers yes while the clock runs above x1, as the booster does; at x1 and below
the game answers. The booster's own exclusions are already mini-game holds (reasons 3 and 4 below), which bring the
clock to x1 first.

The refusals the chain overrides (`speed_up::refusal`, checked against the game's port on 50,000 random inputs): a video
without the movie's camera; battle magic `0x132`, `0xa9`, `0x1b5`, `0x1b6`, `0xcd` (and `0x14a`, `0x14c`, `0x17d` on
map 0xd0, stbv01); nine story points (maca00, mihn06, bsvr00 Valefor, ssbt03, lmyt01, stbv01, sins07 (hash 6991,
the dream's end, while a window is busy), slik02 (hash 1761, the Liki's deck in battle), and maps 95/120/127, the
Mi'ihen Highroad's mihn00/07/08); the movie fade; eight levels while the player has control (`getUCStatus`): klyt00,
sins02, mtgz00, guad00, kino02, bika04, bsil01, guad06; and the three shatter-effect buffers.

Each change of the game's refusal is logged once: `ffxu speed-up: the game refuses catch-up (REASON, level hash H
ROOM); xS folds the ticks as the booster does` (ROOM `-` for a level the tables don't list), or `... kept at x1.00`,
and `ffxu speed-up: the game allows catch-up again`.
`--speed-up-refusals` (sets `FFXU_SPEED_UP_REFUSALS=1`, which a player run through `tools/xleft.sh` can't be given)
keeps the game's answer at every speed (the before of an A/B). Measure a room with
`--selftest-host-cost=SAVE@1,SAVE@2,SAVE@4` (`speed_up_yes` / `speed_up_no` count the answers the game's sync got).

**The fold's size above x1** (lane B443, the owner's dome06 report: Yunalesca at ×2 "much framier instead of smooth
and sped up"). `Sg_FrameSync` folds every tick due since the last update, up to its own 0.3 s (9 ticks). In a heavy
battle one update's host time grows with its ticks (x-left, Yunalesca: about 12 ms a tick), so a slow update leaves
more due for the next and every update folds 7-9: 7-9 updates a second, a quarter second apart, which FFXU's blend
draws as straight lines between poses (arcs flattened, turns cut). The same chain (`speed_up.rs`, `frame_sync`) caps
the frame's `dt` above x1, outside voice-synced cut scenes and only on the frame's first `Sg_FrameSync`, so one
update's predicted host work stays within 60 ms (`FOLD_BUDGET`): the cost per tick is `updateFFX`'s own time (a chain
on `0x00822840`, never the drawing and pacing between updates) over the ticks the game really folded (`g_VoiceHold`
after the call), 2 to 9 ticks. A light room never reaches the cap. x-left, Yunalesca at x4 (devsave 100, battle
72,0,0): off 8.0 updates/s of 8.7 ticks, 69.4 ticks/s, 57 effect draws stepping; auto 13.0 updates/s of 5.1 ticks,
65.8 ticks/s, 12 stepping. Neither reaches x4's 120 ticks/s there; the cap costs about 5% of the ticks for 60% more
updates. (A first cut learned from the gap between updates, drawing included: the cost grew as the fold shrank, and
the cap fell to 2, 44 ticks/s.)
`--speed-fold=off|auto|N` (sets `FFXU_SPEED_FOLD`): `off` the game's 9 (the before), `N` a fixed cap in ticks (2-9),
`auto` the default. With the flag given, `ffxu speed-fold: tally xS MODE: U updates/s, T ticks/s, ...` is logged
every 5 s above x1, and a change of the cap as `ffxu speed-fold: xS folds at most N ticks an update`.

## Mini-games at x1 (lanes B163, B170, B177; blitzball out since B190)

Blitzball runs at the player's speed (lane B190, the owner, 2026-12-10: "the player probably wants it fast"): while
the game's blitzball flag (`g_AtelEventBltzFlag`) is set, the booster's maps 62 and 355 are not a hold, and reason 6
stays defined but off (`minigame::BLITZ_HOLDS`). FFXU's speed is the host clock, not the PC booster, so the booster's
own table never slowed a match by itself. The rest of this section is the rule for every other mini-game.

While a timed mini-game runs, the game's speed drops to x1 with a toast ("Game speed ×1 for the mini-game") and comes
back 2 s after it ends, unless the player changed it meanwhile; the setting is never written (`PauseView.TickMinigame`,
`MinigameSpeed`). The native observer (`native/ffx-unity-core/src/minigame.rs`, `ffxu_minigame_state`) reads the
reason from the game's own markers, read-only, in this order: 1 a field worker in a raw-pad loop (the Jecht Shot
`swin0000`/`swin0200`), 2 an Overdrive window, 3 a map the game's speed booster leaves alone (blitzball pool 62 and 355, the
chase of Sin 385, Home's escape), 4 battle magic the booster leaves alone, 5 a game clock (a worker in a loop that sets
a window's digits with `MsgSetValue` and then waits: the Calm Lands trainer and race, Remiem, the butterfly and cactuar
hunts; ten workers in all, `minigame::tests::only_the_timed_field_games_run_a_clock_loop`), 6 a blitzball match or
tutorial drill event (`bltz0000`, `bltz0002`, `bltz0005`, `bltz0006`; real matches play in map 62 under reason 3, while
the tutorial drills jump from map 355 to map 356 `bltz0006`, outside the booster's table), 7 a challenge loop (lane
B177: a loop that waits, reads the player live with `PadIsHeld`/`PadHeld`/the stick/a distance, can start a battle with
`BtlLabelExe` and never parks: Gagazet's First Trial ring throw `mtgz0700` w22 and the 16 icicles inside Sin `sins0500`
w7-w22), 8 a patrol (a character worker whose touch entry e5 starts a battle, while it runs an entry that calls
`MoveStart`: the six Macalania Temple escape guards `mcyt0000` w11-w16). Census (329 events, 361 monster scripts):
`minigame::tests::only_the_ring_throw_the_icicles_and_the_temple_guards_are_challenges_or_patrols` and
`minigame::tests::no_monster_script_matches_a_field_marker`. 9 the conveyor (the owner, 2026-12-09: the Bevelle
Cloister's moving floor `bvyt1100`): a director entry (w15 e7) arms junction triggers, workers whose touch entry e5 reads
the held pad (`PadIsHeld`/`PadHeld`) and stops another worker's moves (`WorkerStopMoveAll`), and moves the player and
the platform in frame-counted segments, so a turn is a press window that halves at x2. The reason holds from the
director's first `WorkerTriggerSetActive(junction, 1)` to its entry's end, except in loops that only wait (the station
waits with the player in control and the park after the last stop). Stepping on (hold a direction 20 frames) and the
cloister pedestals stay at the chosen speed; census `minigame::tests::only_the_bevelle_conveyor_is_a_conveyor_ride`
(bvyt1100 w15 only). `FFXU_MINIGAME_PROFILE=b177` drops only the conveyor's marker (the "before" of its cost).
10 the lightning dodge (lane B248, the owner, 2026-12-11: the Thunder Plains' dodge dropped the speed to x1): the same
raw-pad loop while the running event is `ka/kami0000` (the south plains) or `ka/kami0300` (the north; `g_EventName`,
like the blitzball events). It is the one mini-game with a setting of its own: Settings › Game, "Lightning dodge:
Player's speed / Speed x1" (`--lightning-dodge-1x=on|off`), off by default, so the dodge keeps the player's speed;
on, it holds at x1 and comes back like the others (`MinigameSpeed.Effective`; census
`minigame::tests::the_lightning_dodge_is_its_own_reason_only_in_the_plains`). The timed scenes that share the x1 rule
and keep it: the Jecht Shot, every Overdrive window, the booster's maps (the chase of Sin, Home's escape), timed battle
magic, the game clocks (chocobo trainer and race, Remiem, the butterfly and cactuar hunts), the challenge loops
(Gagazet's ring throw, the icicles inside Sin), the Macalania escape guards and the Bevelle conveyor. Blitzball stays at
the player's speed (B190).

- `--selftest-minigame --devsave=N --assume-focus --speed=2 --minigame-expect=REASON|none
  [--minigame-talk=MAP:WORKER|MAP@X;Y;Z] [--minigame-rows=R,...] [--minigame-warp=MAP,ENT] [--minigame-leave=MAP,ENT]
  [--minigame-battle=F,G,N] [--minigame-walk] [--minigame-confirm-any] [--minigame-seconds=S]`: logs the map, speed and state once a second
  (`ffx selftest minigame: tick ...`). With a talk it walks to the worker (or to a game-space point, retrying while a
  scene holds control), talks, and answers each choice window with the next row of `--minigame-rows` (0 first) and
  other waiting windows with Confirm. `REASON` passes once that reason dropped the speed to x1 and the speed came back
  after the game; `--minigame-leave` warps out 5 s after the drop. `none` passes after S seconds (default 30) with no
  hold. `--minigame-battle` turns the game's auto-battle on; `--minigame-walk` walks back and forth. Blitzball (B190: no
  drop): `--devsave=28 --minigame-warp=62,0 --minigame-expect=none` (real match) or `--minigame-warp=356,0
  --minigame-expect=none` (tutorial drill).
  `--minigame-confirm-any` confirms every waiting window, not only key-wait ones. The Bevelle conveyor's sign waits
  for the confirm press in a plain window: `--devsave=71 --cloister-skip=off --minigame-warp=306,0
  --minigame-talk='306@-20;-460;-44.3' --minigame-confirm-any --minigame-expect=9`. The warp retries while a room
  load holds the game.
  Inside Sin's icicles: `--devsave=108 --minigame-warp=324,0 --minigame-expect=7 --minigame-leave=322,0`.
  No developer save starts a clock game in one talk; reason 5 is covered by the native tests.
- `--minigame-profile[=b163|b170|b177]`: the observer logs its time per update every 600 updates (`ffxu minigame profile
  (bNNN)`: mean, p50, p99, max in ns); `=b163` reads only B163's markers, `=b170` B163's and B170's, and `=b177` all
  but the conveyor, the "before" of a cost comparison.

## Blitzball (lane B154)

During a blitzball match (Atel event `bltz0000` in room 62; `bltz0002` in room 352 is an unused stub whose shipped
message table contains `Msg Missing` placeholders), the native reader
`ffxu_blitz_state` (`native/include/ffx_unity_blitz.h`, "FXBZ" v3, 848 bytes) gives the score, clock, holder, decision
bytes, the 16 swimmers' and the ball's positions and four stat rows. Since v2 (B180) it also gives each swimmer's
facing (the actor yaw), the pass menu's target, the holder's equipped techniques with their HP cost and whether the
game's play menu offers them, the message each window shows, and in the team menus (`bltz0200`, room 347) the six
players, their marks and eight stat rows. Since v3 (B362) it also gives every swimmer's
status and sleep ticks (`v95`: 800 when a sleep tech lands, 0 awake; the radar darkens that swimmer's marker).
`ffxu_blitz_name(dict, entry)` gives a player (26) or technique (27) name.
It reads them through the event's own variable table,
so all three script layouts (`bltz0000`, `bltz0002`, `bltz0005`) work. Outside a `bltz` event it returns 0 and costs one
flag test. `BlitzRadar` draws the whole-pool radar beside the game's HUD, rotated from the keepers' positions (slots 5
and 13, or target keeper slot 5 in `bltz0005`) so the opponents' goal is always on the left edge (orange bar) and ours
on the right edge (blue bar), sized up to 27% / 400 px and clamped clear of the top-right stat rows and bottom-right
clock at 16:9, 21:9 and 4:3 in both looks (B175). The arrows follow the game's facing each frame, eased (B180; the
position-delta heading is the fallback before a facing is known). In the pass menu the target the game's cursor is on
gets a double ring. A technique card beside the play menu lists every equipped technique with its cost, greyed where
the game leaves it off (the game lists only the ones the holder can afford). The match's choice windows (Breakthrough,
Action Commands, Pass) keep the script's anchor corner, never act on hover (the menu runs on a timer), and take one
pick per opening. In the team menus hover moves the game's cursor; Set Mark shows the focused player's card and
"Mark:" his EN/AT against each opponent's. Rows come from their `{10:xx}` marks in text order, so Set Techs' grid
(marked column by column) keeps every row and its cursor, and lines without a mark among the rows (Assign Positions'
placed players) are shown in place, never picked. Cutscene lines in the game's subtitle style (MsgSetStyle 1) draw without a plate, in battle too (lane B184: the
battle tutorial's lines and the bosses' talk keep B47's place and lose the plate). They are clear text with nothing
behind them. Settings › Interface › "Subtitle background" (off by default; `--subtitle-background=on|off` for one
run) brings back B154's feathered dark band. Lane B200 (the owner, genk13: "semibold or heavier ... stroke is okay
but should only be outside. no shadow"): they are Lato Bold with the dark stroke outside the glyph only and no shadow
(`MessageView.HeavyStyle`). UI Toolkit centres `-unity-text-outline` on the glyph's edge, so the body label draws the
stroke (a dark face and a 3.5 px dark outline) and a sibling label (`.message-fill`, inside `.message-body`) draws
the whole white glyph over it. Lane B216 (the owner, 2026-12-10: "the subtitles for classic view should be the same
as those for remastered view"): the same in both looks. The style, the band setting and B167's name-tag gap
(`BareNameGap`, 6 points) take no look; before, Classic drew B184's semibold, outlined and shadowed text, without the
band and without the gap. Nothing in the message view listens to F7 any more.
Lane B274 / B337 (the owner: story and plain-text speakers were not split off like the party's, and Window 1/2
cutscenes such as `mtgz02` stayed unsplit): who speaks a subtitle comes from the game's own window type. In FFX,
`TOSetMessageType` writes `g_MsgWindows[window] + 8 = type & 0xf`: kinds `2` and `3` run `TODrawMessageWaitNamesp`
(and `TODrawMovieMessageWaitNamesp` in movies, whenever `g_MessageWindowMode == 1`), where line 0 before the first
`0x03` line break is the speaker name (untranslated even in Al Bhed `0x4000` windows, and empty `\n...` when no one
speaks); kinds `0` and `1` run `TODrawMessageText`, where every line is body text. The core (`message_text.rs`
`speaker_line_for_window`) reads the active TO record's `+8` before Al Bhed or macro expansion (falling back to B274's
`{13}`/`{19}`/`{1a}` macro and `g_MacroDic` section 6/7 + party lookup only when the TO record is absent): `2 | 3` (or
`g_MessageWindowMode == 1`) marks any non-empty first line (excluding pen moves `0x07`, choice markers `0x10`,
non-drawing icon packets `0x14`/`0x15`/`0x18`, and spaces-only lines) that has spoken text after the break, while
`0 | 1` marks nothing, and puts `{08:53}` (`SPEAKER_MARK`, a code that draws nothing and that no shipped table uses) at
the end of the first line. `MessageView.HasSpeakerMark` splits a marked line in every `--subtitle-name-style` but
Legacy, whoever it names, with or without a save, on any plateless style-1 window (`IsSpeakerEligible`, including
Windows 1–2 cutscenes and centred blitzball announcer/farewell subtitles via `IsBlitzCentredSubtitle` skipping game
pitch, excluding choices, pitched logs and corner-anchored blitzball stat tags); `IsBorderlessLabel` keys on
`Anchor != 4` so centred Windows 1–2 subtitles keep subtitle placement and scaling. Battle help and the status line
(slots 16–17) are never marked. Live native windows follow the core's mark exclusively so `0 | 1` windows never split
via B250's party-name lookup (the unmarked party-name fallback applies only to synthetic `--blitz-test-line` /
non-native lines).
Lane B282 (the owner, 2026-12-13: "scaling for just subtitles (on top of UI scaling)"): Settings › Interface ›
"Subtitle size" (beside "Subtitle background" and "Subtitle speaker") scales subtitle text from 50% to 200%
(default 140% since lane B322, saved in `UserSettings.SubtitleScale`; `--subtitle-scale=N` overrides for one run and
greys the row; Confirm or Reset returns to the default). One helper (`SubtitleScale`) multiplies `InterfaceScale` by the
subtitle setting,
clamps to what fits (`MaxCombinedScale = 2.0`, `MinCharsAcross = 24`, 8 px physical floor), and snaps scaled font sizes
and coordinates to whole physical pixels. Only plateless subtitle windows (`MessageView.IsSubtitleWindow`: bare lines
excluding blitzball 2D-aligned stat names/pitched logs and non-movie 2D route-map labels) scale; menus, plated dialogue
boxes, choices, tutorials, shops and HUD keep their size. `--selftest-subtitle-scale=field|battle|movie|settings|cost`
(`Runtime/SelfTests/SubtitleScaleSelfTest.cs`) captures the scale/look matrix (`--subtitle-shots=DIR`,
`--subtitle-scales=50,100,200`, `--subtitle-ui-scales=100,162`, `--subtitle-looks=remastered,classic`,
`--subtitle-battle=F,G,N`, `--subtitle-skip-movie`, `--subtitle-with-band`, `--subtitle-reveal-skip`) and measures
steady-state frame work and GC allocation.
Lane B322 (the owner, 2026-12-14: "set default subtitle size to 140%"): the default of Subtitle size is 140%
(`SubtitleScale.Default`; it was 100%). 100% is a size of its own (`SubtitleScale.Unscaled`): it draws exactly as
before and `--subtitle-scale=100` still pins it. A `settings.json` saved before the change that still holds the old
default 100% moves to 140% once (`UserSettings.SubtitleScaleVersion`, as `MovieFrameGenVersion` does); any other saved
value stays, and 100% picked after the move stays too. `--subtitle-window=WxH` takes the field and battle pictures in a window of that shape (4:3: `960x720`).
`--selftest-subtitle-scale=cost` also measures the default
(140%) beside 100%, 200% and 50%.

Lane B322, part 2 (the owner, 2026-12-14: the cutscene skip keeps its speed and its taps while another window has the
focus; the player's own keys still wait for it). `--selftest-cutscene-skip --skip-unfocused` loses the window's focus
right after the skip starts and keeps it unfocused for the whole skip (`--skip-plant-hold` plants the old behaviour,
a refused hold, which the check must fail; `--skip-plant-cap` keeps the unfocused frame limit during the
skip, to measure what it costs); the tap proof is
`--devsave=7 --selftest-cutscene-skip=choice --choice-worker=7 --skip-unfocused`, where only the skip's tap brings the
choice up (the plain scenes of devsaves 6 and 22 have no line that waits for Confirm); with `--background=save` the run also has the background frame limit,
which the skip lifts for an unfocused window and gives back after it. The rules and their reasons are in
`Runtime/UI/README.md` (the cutscene skip section).

Lane B344 (owner reports 1010 + 1542: a faster cutscene skip and a "Skip cutscene" button). The skip runs at ×16 and
its Confirm comes from the native pacer (`native/ffx-unity-core/src/cutscene_skip.rs`, exports
`ffxu_cutscene_skip_presses` / `ffxu_cutscene_skip_choice_seen` in `ffx_unity_msg_skip.h`): one press per game update
it can read (down one update, up the next), never on an update a choice or number entry is open
(`g_AtelMsgWindows +0x1d & 0x62` and the other choice signs), never in the title/boot room or a Blitzball match, and
never while C# holds it (`ffxu_set_cutscene_skip_ui_hold`: a movie or FFXU's own UI); the per-page message lock is
waived while it runs.
`--selftest-cutscene-skip=button --devsave=N [--skip-shot=PATH]` checks the button: hidden for the scene's first 4 s
with the mouse moving, shown in the lower left after, clicked once, the skip at ×16 to control and back to 1.5×.
`--skip-cutscene-button=on|off` overrides Settings › Graphics › Movies › "Skip cutscene button". The rules are in
`Runtime/UI/README.md` (the cutscene skip section).

Lane B283 (the owner: auto Tech Copy). Settings › Game › Blitzball › "Auto Tech Copy: Off / On" (off by default,
`UserSettings.BlitzAutoTechCopy`; `--blitz-auto-techcopy=on|off`, or the bare flag for On, overrides it for one run
and greys the row). The game's own rule (`bltz0000`; the module doc of `native/ffx-unity-core/src/blitz_techcopy.rs`
has it with addresses): when an opponent uses a technique a candidate on our side can still learn, w24 e7 opens the
window (v144 = 1, phase v219 = 1, the "Techcopy!" banner). w36 e6 moves it to phase 2 after 16 frames and closes it
16 frames later. w33 e1 reads Confirm every tick (`PadIsHeld(5)`). A press in phase 2 rolls the copy against the
levels (w24 e8); a press in phase 1 is a silent miss. With the setting on, the core holds the C key (Confirm) in the
keyboard state the game polls, from the first phase-2 update until the window closes (at most 24 updates). It never
writes the game's memory. It counts chances, presses, copies (a candidate's learned bit set) and misses into the match
record (bytes 788..800), and the UI shows "Tech Copy: <technique>" or "Tech Copy missed" after FFXU's presses (the
game's own message names the learner, not the technique). Off costs one atomic load per update and the game sees no
key. `--blitz-techcopy-watch` (developer builds) logs the windows with the setting off too. The log lines are
`ffxu blitz techcopy: uN chance (tech T)`, `press (second half)`, `press taken (ffxu|player)`,
`press taken in the first half (too early)`, `copied: tech T by slot S (player P)` and `missed: tech T`.
A window only opens for the swimmers who mark the technique's user: bltz0000 w2 e18 (asm line 24117 on) lists
slot s in `v140` only when `v14[s]`, his mark, is the user. A match warped in with no marks never has one.
- `--blitz-skip-button` (with `--selftest-blitz`, lane B385): holds the half-time score card (room 212) and the team
  menus (room 347) for 8 s each instead of confirming at once, so an unattended run gives the Skip cutscene button
  its 4 s; the run fails as soon as the button shows once the match has begun (`Skip cutscene button shown in
  room ...`). With `--skip-button-log` (any developer run) the button logs its state once a second
  (`ffx skip-button: visible .. scene .. map .. event .. ctl .. mask .. msgs .. choice .. menu .. mg ..`, the
  mini-game marker's reason last) and keeps a mouse of its own moving, so it shows wherever the scene rule lets it:
  the census of the rooms where it must not (lane B385: none of the rooms in
  `CutsceneSkip.NoCutsceneRooms`). On the airship: `--devsave=108 --assume-focus --mute --mods
  --selftest-airship-helper=full --skip-button-log`. Recipe: `--devsave=24 --assume-focus --mute --selftest-blitz --blitz-skip-button
  --skip-button-log --blitz-speed=8 --blitz-match-speed=4 --blitz-drill=0 --blitz-warp=62,0
  --blitz-warp-story=440 --blitz-seconds=270` (player `--timeout 290`).
`--blitz-mark-all` (with `--selftest-blitz`) marks opponent row p for each of our players p at the first half-time
through the game's Set Mark menu, and the second half can then show Tech Copy windows.

- `--selftest-blitz [--blitz-warp=62,0 --blitz-warp-story=440] [--blitz-speed=N] [--blitz-seconds=S]
  [--blitz-shot-every=S] [--blitz-shots=DIR] [--blitz-probe] [--blitz-talk=MAP:WORKER,...]`: plays the match, answering each choice window with
  Confirm after holding it for 15 updates (with a picture at update 7). It taps through the result screens (room 212)
  and passes when the story returns to room 124. `--blitz-probe` passes as soon as room 62 is seen. It logs the match
  record once a second (`ffx selftest blitz: match ...`).
- `--blitz-sleep` (with `--selftest-blitz`, lane B362): the sleep marker's direct-state drill, so a run needn't land
  a sleep tech. Once the radar shows the match (room 62), three of its swimmers are drawn asleep for a few frames, a
  picture in each look with `--blitz-shots`, then the game's own state again; every swimmer's sleep state and marker
  colour is logged (`sleep drill before|during|after`). The run passes when the drill's markers are their team's
  colour darkened and every marker is back to normal after, and ends there. From developer save 24:
  `--devsave=24 --assume-focus --mute --selftest-blitz --blitz-sleep --blitz-drill=0 --blitz-warp=62,0
  --blitz-warp-story=440 --blitz-seconds=240 --blitz-shots=sleep`. Any match logs `sleep change:` lines when the game
  puts a swimmer to sleep or wakes him (and captures `real-sleep` once with `--blitz-shots`); `--blitz-exhibition=TEAM`
  picks Exhibition -> opponent row `TEAM` in `bltz0200` (e.g. `2` = Al Bhed Psyches, whose starting lineup carries Nap
  Shot, Nap Pass and Nap Tackle).
- `--blitz-diagonals` (with `--selftest-blitz`, lane B366, tightened in lane B368): switches the match through Manual A
  (`v215 = 1`, pool/minimap-relative) and Manual B (`v215 = 2`, camera-relative; restrict with
  `--blitz-diagonals-mode=1|2`) via the game's Triangle menu, holds each of the 8 directions for 1 s on keyboard arrows
  and gamepad left stick, asserts `|err(arrow-exp)| <= 2°` on every Manual A direction, and logs input sent
  (`GameInput`), camera yaw, holder `Yaw`, actual pool displacement on the radar, the drawn radar arrow angle, and the
  radar's mode label and Manual B rim cue angle (`diag: ...`). With `--blitz-shots=DIR`, also captures the radar in
  Auto, Manual A, and Manual B in both Remastered and Classic looks. From developer save 24:
  `--devsave=24 --assume-focus --mute --selftest-blitz --blitz-diagonals --blitz-drill=0 --blitz-warp=62,0
  --blitz-warp-story=440 --blitz-speed=8 --blitz-match-speed=1 --blitz-seconds=240`.
- `--blitz-talk=MAP:WORKER|MAP@X;Y;Z,...` takes each story step once, when the player has control in that map.
  `MAP:WORKER` walks (click-to-move) to that worker's talk point and presses Confirm. `MAP@X;Y;Z` walks to a point
  given in game space and presses Confirm on arrival, for the game's point triggers (type-3 workers), which run their
  talk entry (2) when the player confirms in range, not on entry (B167).
- Story recipe from developer save 28 (Luca café, story 518): `--devsave=28 --assume-focus --mute --selftest-blitz
  '--blitz-talk=72@-102.39;-3.96;-6.46' --blitz-speed=8 --blitz-match-speed=4 --blitz-seconds=2300` (player
  `--timeout 2400`; quote the `;`s). The point is lchb13 worker 33's trigger. The run plays the locker-room scenes,
  the match, halftime, the results and the return to room 124. The walk there crosses the dock, whose switch
  triangles (kinds 48-52) lchb13's script opens and closes; click-to-move reads the game's kind map for them (B167).
- Recipe from developer save 24 (Luca, story 430): `--devsave=24 --assume-focus --mute --selftest-blitz --blitz-speed=8
  --blitz-match-speed=4 --blitz-drill=0 --blitz-warp=62,0 --blitz-warp-story=440 --blitz-seconds=1700` (player
  `--timeout 1800`). It runs at ×8 until the match and at ×4 during it. A whole match at ×1 does not fit in the
  seconds, and the warp skips the tutorial the passing drill (`--blitz-drill`, 3 by default) waits for. Add
  `--blitz-sizes=1920x1080,1440x1080,2560x1080,2560x1440 --blitz-shots=DIR` for the halftime (room 347) and results
  (room 212) pictures at 16:9, 4:3, 21:9 and 1440p.
- `--blitz-menus` (B180): at the first halftime the run walks the team menus with the game's cursor: each new choice
  window's picture (`menu-msgN`), the Set Techs grid after one Down (sizes `-techs`, then Cancel), the second player on
  Set Mark (`menu-setmark-hover-c1`) and his "Mark:" list after one Down (sizes `-mark`, then "No Mark"). In the match
  it pictures the technique card (`techcard`) and the pass ring (`passring`) once each, logs the kickoff facings, and
  once a second `facing: ... arrow lag max X° ...` (the arrows against the game's facing).
- `--blitz-tech-menu` (B389): navigates `bltz0200` straight into the first player's Set Techs grid (`msg 33`), checks
  keyboard (1×, 4×, fast double-press), virtual gamepad D-pad, mouse hover and ring-wrap click (`Next Page` / `Previous
  Page` / `Drop Tech` / exact tech pick), Confirm on an unlearned cell, hidden-window cleanup on leaving, and Classic
  footer alignment against Window 4; captures pictures in both Remastered and Classic looks at 16:9 and 21:9 (or
  `--blitz-sizes`) for Page 1 (1-slot and 5-slot drill) and Page 2; logs card/footer bounds and HP/Key/Set Techs text;
  and with `--blitz-cost=S` measures steady-state 1× frame cost in both looks. Recipe from developer save 24 (half-time
  of the Luca match, where Tidus unlocks Slot 1): `--devsave=24 --assume-focus --mute --selftest-blitz --blitz-tech-menu
  --blitz-speed=8 --blitz-match-speed=8 --blitz-shot-every=999 --blitz-drill=0 --blitz-warp=62,0 --blitz-warp-story=440
  --blitz-cost=6 --blitz-shots=techmenu`.
  B376: walking the "Mark:" list down, each hovered opponent's card is logged once (`mark colours: row R card N`,
  then every line as `[game row or -|colour tag or -|text]`; N is one of the game's messages 102-133, the learnable
  techniques `#9cf6fb`), and the first opponent with a technique to learn and one not to is pictured
  (`menu-mark-colours-cR`). Every `menu u..` and `tour u..` line ends with each open window's coloured lines
  (`colours none`, or `[row|colour|text]` per coloured line).
- `--blitz-sizes=WxH,... [--blitz-sizes-bare] [--blitz-test-line=TEXT]`: pictures at each size in both looks, in the
  match room (62) or, with `--blitz-sizes-bare`, at the first fully drawn bare line. `--blitz-test-line` draws one
  bare line (band included) at the game's subtitle point once the room is in control, for the contrast check in
  rooms where the developer save speaks no line (the snow and ice saves 54-61, 80-81, 90-96, 103 all open at a sphere).
  Each bare picture logs `picture PATH bare ID:x,y,w,h;...` (the text boxes in pixels) for a contrast measure.
  Lane B200: `--blitz-ui-scale=P` (a percent, a factor or `min`/`max`) sets the Interface scale for the run's pictures (not saved).
  Lane B184: `--blitz-battle=F,G,FM` asks for that battle once the field is in control, so the bare pictures catch
  the battle's own subtitles (`--devsave=7 --blitz-battle=8,0,4`: the Garuda tutorial). `--old-battle-subtitle`
  draws battle subtitles in the plate as before B184, for before and after pictures from one build. With
  `--blitz-cost=S`, the test line's frame cost is measured too (`cost subtitle-band` or `cost subtitle-clear`).
  Lane B216: each bare picture logs the line's style state (`ffx selftest blitz: bare-style look classic|remastered
  name-gap N | ID heavy yes|no font bold|semibold|inherited stroke Npx fill yes|no fill-stroke Npx band yes|no box
  x,y wxh`), the same line in both looks must differ in `look` only. With a switchable look (no `--look=`) the held
  line is pictured and logged again in the other look (`NNN-bare-LOOK.png`, with its glyph-free `-under` twin).
  `cost` lines end with the managed bytes a frame allocated (`gc N B/frame`), or why that is not measurable.

## Character rig maps (lane B156)

Every character, monster, aeon, skeleton family, weapon and object with a PS2 `.chr` skeleton gets a canonical rig map `<cache>/chr/<model>.rig.json` beside its classic `.glb` (`native/ffx-import/src/rig.rs`, animation layer spec §4.1 and §4.5). Maps are generated at import time on the player's machine from the game's `.chr` skeletons and attachment points (never committed to git, except the 3-entry fallback override table `rig::OVERRIDES` for `c051`, `c999`, `n240`).

- **Automatic import:** `ffx_import::setup::import_all` (first-run full import) writes all `<model>.rig.json` files after importing classic models, and `Importer::import_character` writes `<model>.rig.json` beside `<model>.glb` on demand (when `<model>.glb` is already cached at `FORMAT`, only the missing/stale `.rig.json` is written).
- **Standalone step (existing data folders, no `.glb` re-import):**
  - CLI: `ffx-import --game-dir DIR --out CACHE rig-maps` writes/updates `<CACHE>/chr/<model>.rig.json` for every model with a skeleton and prints the JSON report (counts per `person`/`creature`/`prop`, `people_before_overrides`, `people_after_overrides`, `no_skeleton`, `failures`).
  - Library: `ffx_import::setup::import_rig_maps(game, cache)` or `Importer::import_rig_maps(cache)`.
  - Read-only inspection: `ffx-import --game-dir DIR rig [report | <model>...]` prints the archive-wide rig report or a single model's rig JSON without writing files.
- **File shape (`format: 2`):** `model`, `kind`, `source`, `bone_count`, `bones` (one object per HumanBodyBone:
  `name`, `element`, `rest_position`, `rest_rotation`), `chains` (`name`, `elements`, and `joints`: one object per
  joint with `element`, `rest_position`, `rest_rotation`), `sockets` and `alignment`. Every array holds numbers,
  strings or objects, never arrays, so Unity's `JsonUtility` reads it into plain `[Serializable]` classes. A cached
  map of another format is rewritten on the next import or `rig-maps` step.
- **Space:** positions and rotations are the game's global bind pose with scale stripped: right-handed, y down,
  -z forward, +x the character's left; rotations are `[x, y, z, w]`. To reach Unity a position is `K · S · p` and a
  rotation `K · S · R · S`, with `S = diag(-1, 1, 1)` (`StateView3D.RowMajor`) and `K` the `alignment.rotation`
  (`StateView3D.GameBone`); `alignment.mirror_x` and `alignment.space` say so in each file.
- **Stale maps** (lane B166): `ffxu doctor --cache CACHE` prints how many maps are current, stale (another format)
  or missing, with examples, and the first-run check (`ffxu_game_check`'s `rigMaps`) logs a warning
  `FFXU setup: ...` when any is not current. Both give the rebuild command above; FFX Unity also rewrites a map
  when its model next loads. Models without a map that the catalog can never map (no `.chr` skeleton in the
  archive, such as `c801`-`c817`, `k201`, `k303`, `k403`) count as unmappable, not missing, and give no warning.

## The rig seam (lane B166)

Every reader of a drawn character's bones goes through one seam, `Runtime/Animation/IRigView.cs` (animation layer
spec §4.5, §4.7), so a replacement model can be shown later without the readers knowing its skeleton.
`StateView3D.RigView(slot)` gives it.

- **Classic, and Remastered without a replacement:** the view is the actor node itself (`ClassicRigView`), a pure read
  over `BoneDriver` with today's numbers: the game's element pose (`GameElementPose` = `StateView3D.GameBonePose`),
  the elements the skin follows (`SkinnedElements`, lane B41's rule) and the driven bones (`Skeleton`). The named
  lookups (`Bone`, `SocketFrame`, `ChainNodes`) find nothing, so each reader keeps its classic path. Nothing is built
  or read for it; `RigMapTests.ClassicSeamReturnsTodaysNumbersBitEqual` pins it.
- **A replacement** (`RigMappedView`): bones, chains and sockets by canonical name from the rig maps of the game model
  (what the snapshot's elements mean) and of the shown model. A prop held on a game element hangs from the shown
  model's socket of the same name (gd-ffx's AttachMap); an element nothing names rides the nearest named one at the
  game's relation to it. The held prop keeps the game's grip relative to that frame (`StateView3D.PlaceOnSockets`,
  logged once per prop model as `ffx rig: ... placed on socket ...`). Ragdolls stay in the game skeleton's space.
- **`--rig-seam=identity`** (Remastered only; Classic ignores it): until content packs replace models, every character
  is shown through its own rig map as a replacement would be, so the named paths run live: the first-person eye on
  the `Head` socket, ground shadows from `Foot.L`/`Foot.R`/`Hips`/`Chest`/`Head`, held props on sockets.
- **Readers moved:** ragdoll grips, bodies, plans, run cycles and weapon hand-back (`RagdollModels`, `RagdollPlan`,
  `RagdollDirector`), cloth modes and unmapped helper chains (`ClothChains`, `ClothView`), CTB and fiend portraits
  (`BattlePortraits`, `PortraitFraming`, `PortraitBody.Sample`), `BodySampler` (`PyreSmoke`), `GameFramesMovers`, the
  camera's eye and body size (`CameraModes`), ground-shadow sampling (`GroundShadowView`), and the blink
  (`ProceduralBlink`). Classic-only `LoopSubdivider` is skipped on replacement models.
- **`--anim-cloth=game|physics|off`** overrides the cloth mode of replacement models' unmapped hair/cloth chains
  (`ClothChainDriver`: `Physics` game-clock Verlet springs, `Game` following `ClothView`'s PS2 cloth simulation, or
  `Off`).
- **`--selftest-anim-readers`** (battle default with `--devsave=12 --battle=34,0,0 --anim-standin=all`, or field with
  `--anim-readers-field --devsave=7 --anim-standin=all`; `--anim-readers-shots=DIR` for stills) exercises every §2.3
  reader on replacements and prints the `RigReadAudit` summary.
- **Census:** `FFXU_RIG_CENSUS_DIR=<cache>/chr tools/unity.sh test EditMode RigMap` loads every map and counts it
  against spec §2.4 (856 maps, 259 party and NPC people); without the variable the test is ignored.
- A model without a usable map keeps its classic path and logs once:
  `ffx rig: <model> keeps its classic path: <why>. Rebuild the rig maps with ...`.

## The retarget (lanes B168, B169)

The animation layer's retarget (spec 2026-12-07 §4.2, §4.4): any skeleton posed from the game's element globals.
`Runtime/Animation/RetargetJob.cs` runs inside the pose batch (`PoseJobs.cs`): on update frames the main thread copies
only the raw 16-float matrices for mapped elements and `DecodeRetargetElementsJob` (Burst) decodes them into persistent
double-buffered native arrays (zero copies and zero decodes on between-update frames, flipping Past/Present on
consecutive updates); `RetargetJob` (Burst) then blends them at the drawn moment (`Alpha`, rotation nlerp, place lerp)
and poses the shown bones parents first. A cut (`GameStateView.Cut`, battle transition, warp beyond `Span`), a hidden
element, or an unblended motion/clip-span change (`MotionHokan <= 1`) snaps, while a blended motion change
(`MotionHokan > 1`) blends smoothly at every speed. A mapped bone turns as the game's element turns, swung so its mapped
child points where the game has that child; the Hips stand on the game's joint scaled by the legs; an unmapped bone
keeps its rest under its parent. The party stands on its model root; most story people (Jecht, Braska) hang from it at
the hips, and only their own clips lift it. Shown on a leader who stands on his root, such a model's soles go to the
root (`RetargetRig.Build`, lane B618).
Held props on a retargeted character read the shown bone directly from the Burst job
output and cache unmapped attach-point relations per update, locked to the retarget's own blend state. It writes the
same buffer `ApplyBonesJob` writes, so the change-only transform writes are shared. Classic builds and allocates nothing
for it.

- **`--rig-seam=identity`** also retargets each character onto its own skeleton (Remastered only), the spec's
  identity check: the drawn pose must match the classic one within 0.05°.
- **`--anim-standin=<model>[,<model>...]|all`** (either look; `all` = the party and NPC people, `c*`/`n*`) shows a
  stand-in humanoid built in code (`StandInHumanoid.cs`: canonical bone names, 1.8 m, two plain materials, no game
  data) in place of those models, posed by the retarget from their rig maps. A dev switch only, no menu row.
- **`--anim-standin-hips=height`** scales the stand-in's hips by its height over the game model's instead of by its
  leg length (the default), to compare the foot slide.
- **`--anim-report`** logs every second per retargeted character: `ffx retarget report: <model> identity ...` (largest
  angle and distance between a drawn bone and the game's element, in the character's space) or `... standin ...`
  (the drawn feet's slide along the ground while the game's feet are planted, per planted second and as a share of
  the height). Off, nothing is measured.
- **`--selftest-game-frames`** (when retargeted characters are active) appends a `retarget:` smoothness summary per
  case: repeated poses while the game moved, backward steps, jumps exceeding the game's motion, cuts, blended motion
  changes (`hokanBlends`), unblended motion snaps (`unblendedSnaps`), and the worst frame's bone step vs the game's
  motion.
- Tests: `tools/unity.sh test EditMode Retarget`.

### Clip overrides (lane B172)

A pack's clip in place of a game motion (docs/modding.md, API 6) plays in `ClipLayerJob`, after the retarget in the
pose batch. With nothing registered the batch does no clip work at all. The clip's turn is made in the canonical frame
and taken into each model's own bone frame (`RetargetRig.ClipAlign`: identity for the stand-in, a half turn about x for
the game's y-down models).

- **`--selftest-game-frames`** with a clip on screen appends a `clip:` summary per case and writes
  `DIR/LABEL-clip.csv`: per drawn frame and clip-layered character, the update, alpha, motion, the game frame drawn,
  the clip frame and clip time (s), the fade weight, the step gap and the pose error. PASS needs:
  - `worstGap` ≤ 0.01 clip frames: each drawn frame's clip step equals the game's step scaled to the clip
    (frames ÷ the motion's length), through both loops' wraps;
  - `backward` 0;
  - `worstPose` ≤ 0.05°: each tracked bone's drawn local against the clip's own pose at that clip frame (the managed
    sampler), on frames without a fade.

  `still` counts frames the clip stood while the game moved.
- A run with the sample pack on the stand-in, devsave 7 at ×1/×2/×4 and 60/144 fps:

```sh
tools/xleft.sh run --headless --fresh --timeout 300 -- --devsave=7 --anim-standin=c001 --mods \
  --mods-dir=<box copy of samples/mods> --selftest-game-frames=clips --frames-seconds=6 \
  --frames-plan=7@1@60,7@2@60,7@4@60,7@1@144,7@2@144,7@4@144
```

- `tools/make-wave-clip.py [out]` writes the sample's clip (an original wave from sines).
- Tests: `tools/unity.sh test EditMode "ClipOverride|Modding"`.

## Cutscene smoothness check (`--selftest-cutscene-smooth`, lane B195)

`--selftest-cutscene-smooth=DIR` (`Runtime/SelfTests/CutsceneSmoothSelfTest.cs`) measures per-frame smoothness,
host cadence/cost (`--host-cost`), `Alpha` stability, and stepping (`GameFramesMovers`, camera pos/rot/fov, screen
filters) across cutscene plans:

- `--cutscene-probe=41,42,43`: loads each developer save, waits for the map to settle, and logs map, story, control,
  actor/object/effect counts and nearby actors.
- `--cutscene-plan=ENTRY,...`: each entry is `save[@speed[@fps[@secs]]]` with optional `:walk=SPEC` (`wMS`, `u/d/l/rMS`,
  `c` confirm), `:reload`, `:wait=MS`, `:forward=MS`, `:confirm`, `:noconfirm`, `:battle=F-G-N`, `:win`, `:label=NAME`. Writes `DIR/LABEL.csv` plus
  mover tracks and logs work (main minus `Gfx.WaitForPresentOnGfxThread`/`WaitForTargetFPS`), render, GPU (mean/p95/p99),
  host update/render/frame times, and still shares.
- `--cutscene-clip=N` (with `--cutscene-clip-scale=2`): captures the first `N` rendered frames of each entry to
  `DIR/LABEL/NNNN.jpg` for 60 fps `ffmpeg -framerate 60` encoding.
- Native A/B toggles: `FFXU_FAST_SKELETON_BOUNDS=0` disables the `0x004f96a0` fast path (`skeleton_bounds.rs`), and
  `FFXU_FAST_CALC_ELEMENT=0` disables the `0x00832760` fast path (`calc_element.rs`).
  Player flags: `--no-fast-paths` (both), `--no-fast-skeleton-bounds`, `--no-fast-calc-element`.
- `--fast-paths-verify` (`FFXU_FAST_VERIFY=1`, `fast_verify.rs`): runs each fast call and then the game's function on
  the same input, compares every byte either may write, keeps the game's result, and logs `ffxu fast-verify:` lines
  (mismatches in full, a summary every 4096 calls). Native: `tests/fast_paths_verify.rs` (needs `FFX_GAME_DIR`).
- Lane B205: a game call the `calc_element` fast path makes part way (`Ch_ElemCalcQuaternion`, model 0x66's restore)
  that fails puts back every byte the fast path wrote and falls back to the game's function (it used to report the
  call handled). `FFXU_FAST_VERIFY=plant` (tests only) also forces the branches no developer save reaches onto live
  characters (a given world matrix `+0x10c`, a given element matrix `+0xc8` with and without uploads, a quaternion
  matrix `+0xcc` at weights 1/0.375/0, model 0x66's restore, model 0x206a's kept bones, and a failing call), compares
  each with the game's function and puts the input back; its line is `calc_element_planted` in
  `ffxu_fast_paths_verify`. Native: `tests/fast_paths_planted.rs`.
- `tools/fast-paths-census.sh [--saves 7b6:bsil,41:kino] [--updates N] [--out DIR]`: the verify census, one developer
  save per area (25 by default, save 7 with battle 6), headless with no player; writes
  `.scratch/fast-paths-census/census.{tsv,md,log}` (calls, mismatches, fallbacks, branch counts per area) and exits
  1 on any mismatch. Runs `tests/fast_paths_census.rs` through `tools/native.sh test linux --test ...` (extra
  arguments after the platform go to `cargo test`).
- Tests: `tools/unity.sh test EditMode "Cutscene|Smooth|Frame|Camera|Anim"`.

## Petrify look and shatter check (lane B193)

- **`--selftest-petrify=party|monster|probe`** (`Runtime/SelfTests/PetrifySelfTest.cs`): enters a battle (`--battle=30,0,4` on `--devsave=45` for Djose Highroad's two Basilisks, or `--battle=6,0,0` on `--devsave=105` with Rikku/Lulu for monster petrify/shatter), verifies `ActorStoneLook` reads the game's HSV pass and Petrify status, captures wide and close-up Remastered and Classic pictures (`--petrify-shots=DIR`), checks Soft/Esuna cure clearing (`--petrify-cure`), checks `--petrify-speed=N` (e.g. `2` or `4`), and verifies Remastered `StoneCrumble` chunks + zero ragdolls on shatter (`--petrify-shatter`). `--no-petrify-look` disables B193 for before pictures. `BenchTest` also accepts `--bench-wait-petrify` with `--bench=battle --devsave=45 --battle=30,0,4` to start its 10 s VSync-off window once a party member is petrified.
- Tests: `tools/unity.sh test EditMode "Battle|Status|Petrif|Material"`.

## Actor status colour pulses check (lane B326)

- **`--selftest-status-tint=all|natural|spell`** (`Runtime/SelfTests/StatusTintSelfTest.cs`): enters a battle (`--battle=6,0,0 --devsave=7` for `all`/`spell`, or `--battle=70,0,1 --devsave=105` for `natural`), verifies `ActorStoneLook` decodes and smoothly interpolates `"AHS2"` actor shade-colour pulses across ×1/×2/×4/×8 (Zombie green, Berserk red, Curse dark, alternating Berserk+Zombie wave, Petrify-over-Zombie priority, and neutral cure) or live spell shade tints in both Remastered and Classic looks, and captures trough/peak/wide stills (`--status-tint-shots=DIR`) plus 60 fps clip frames (`--status-tint-clip`). `--no-status-tint` disables B326 shade tint for before pictures.
- Tests: `tools/unity.sh test EditMode "StatusTint|PetrifyLook"` and `tools/native.sh test linux -p ffx-unity-core --test actor_status_tint`.

## Repeat runs and the focus flap (`tools/repeat-run.sh`, `--focus-drop`; lane B212)

`--media-menu-pause` failed now and then with "the Esc menu did not open (route OpenMenu)". Every failing run had
`ffx: focus lost at frame N (Application.isFocused False)` one to three seconds before the Esc: the hidden window lost
the desktop's focus at the movie's end. Two faults chained, both fixed. FFXU read its own keys before the focus a key
press proves was settled, so the first Esc after the flap opened nothing (`GameHost.Focused` now settles it on the
frame's first read, whoever reads first). And a self-test's virtual device added while Unity reported no focus arrived
disabled (`SelfTestInput.DevicesIgnoreFocus` sets `IgnoreFocus` once for a run with a `--selftest` flag).

- `tools/repeat-run.sh [--windowed] [--name NAME] [--player SHA] [--timeout S] N -- <player args>` runs one self-check
  N times on a test box and counts the verdicts from the logs (`.scratch/repeat/<name>.txt`; each run's line names the
  player the box ran and says how often the focus was lost and regained). With `--player SHA` (the commit the player
  was built from) a run on another player is failed and ends the batch: a run plays whatever player the lane's folder
  on the box has, and this lane's first batches ran an old one after a sync that had failed unnoticed. A headless run
  is muted, so a check that measures sound takes `--windowed` and `--audio`.
- `--focus-drop` (a self-check that presses its keys through `SelfTestInput`): every press from all keys up first
  takes the focus away, so each key is the first after a focus flap. That is the reproduction of this failure, on
  demand where the real flap is not: `--selftest-movie --movie-natural --media-menu-pause --devsave=22 --audio
  --focus-drop` failed 2 of 2 runs on a player without the fix ("the Esc menu did not open (route OpenMenu)") and
  passed 3 of 3 with it; `--movie-speed-pause` and `--movie-owner-steps` failed the same way without it and pass
  with it.

## Autosave chocobo indicator check (lane B217)

- **Settings › Interface › Autosave indicator**: `Chocobo` (default, original procedural 10-frame chibi running chocobo sprite sheet), `Text` (`"Autosaving…"`), or `Off`. Command-line override for one run: `--autosave-indicator=chocobo|text|off` (pins the row; an unknown value is ignored). The sheet's pixels are drawn on a worker thread from start-up (~80 ms off the main thread) and the texture (mipmapped, trilinear) is made the first time the chocobo shows.
- **`--selftest-autosave-chocobo[=verify|clip|cost]`** (`Runtime/SelfTests/AutosaveChocoboSelfTest.cs`):
  - `verify` (default): checks size (48–64 px at 1080p at panel scale 1, the size before B273; divided by the Interface scale's panel scale), animation progress, Chocobo / Text / Off stills (`--autosave-shots=DIR`, `--autosave-tag=TAG`), optional map jump (`--autosave-warp=MAP,ENT`), optional Esc menu draw-order + Settings › Interface capture (`--autosave-check-menu`), and optional real room-change autosave verification (`--autosave-check-real`).
  - `clip`: records a 60 fps clip (`FrameClip`, `frames.csv` + JPEGs; encode with `ffmpeg -framerate 60`) of a full 3.0 s autosave lifecycle (fade-in, running cycle, fade-out).
  - `cost`: measures uncapped A-B-A `hidden_before` / `shown_chocobo` / `hidden_after` main-thread work (minus present/FPS waits), render-thread time, and GPU frame time (mean + p95) for `--autosave-cost-s=S` seconds per phase.
- Tests: `tools/unity.sh test EditMode "Autosave|OpeningView|UiSelfTest|GameSettings"`.

## Hook-fire census (`--hook-census`, lane B255)

- Pass `--hook-census` (or `--selftest-hooks`, or `FFXU_HOOK_CENSUS=1`) alongside any player or `--selftest-*` run (for example `--selftest-pose --devsave=7 --hook-census`, `--selftest-pose --devsave=53 --hook-census`, or `--selftest-pose --devsave=12 --battle=34,0,0 --hook-census`). Off and zero-cost when not passed.
- At boot, `hook_census::Tracker` records every game address added, wrapped, or chained onto `ffx-host`'s function table by FFXU (`Table::chain`, `Table::wrap`, `Table::register`, `ffx_host::mods::setup`) and chains an outer relaxed atomic counter on each address.
- At shutdown (or mid-run via `ffxu_hook_census_dump`), it logs `ffxu hook-census:` lines with the exact fire count per hooked address plus a `ZERO (N): ...` summary line so any hook skipped by a direct Rust call or `ffx-script` native shortcut shows as `0`.

## Message skip self-test (`--selftest-msg-skip`, lane B98)

- `--selftest-msg-skip --language=en --assume-focus [--msg-skip-warp=MAP,ENT] --msg-skip-worker=W [--msg-skip-talks=N] [--msg-skip-first-ms=MS] [--msg-skip-press-ms=MS] [--msg-skip-hold-ms=MS] [--msg-skip-double-ms=MS] [--msg-skip-double-talk=K] [--msg-skip-clip=DIR] [--message-skip=fast|classic] [--msg-trace]` (`Runtime/SelfTests/MsgSkipTest.cs`): verifies unvoiced field dialogue dismiss timing and the double-press hold across two consecutive lines (each double press is held for 2 game updates via `TapUpdates` and released for 2, lane B311, so slow frames cannot merge or drop the two Confirm edges; `--msg-skip-double-ms` is now only the least wait before the second press is queued, and the two edges reach the game at least 4 updates apart, ~133 ms at ×1).
- Working two-line double-press run (B255 review): `--selftest-msg-skip --devsave=27 --msg-skip-warp=77,0 --msg-skip-worker=12 --msg-skip-double-ms=50 --language=en --assume-focus`. Without `--msg-skip-warp=77,0` (Luca `lchb18`), devsave 27 lands on map 123 where worker 12 has only one line and fails with "Line 2 never appeared"; worker 12 on map 77 opens a two-line talk whose Line 1 dismisses fast and whose Line 2 is held ~606 ms after the second Confirm press.

## Message page timing self-test (`--selftest-msg-pages`, lane B294)

- `--selftest-msg-pages --devsave=N --language=en --assume-focus [--pages-talk=W1,W2,...|all [--pages-talk-max=64]] [--pages-read-ms=1500] [--pages-min-ms=1000] [--pages-seconds=180] [--msg-trace] [--pages-mark-dir=DIR] [--pages-ui-scale=P]` (`Runtime/SelfTests/MsgPagesTest.cs`): plays from the save (with `--pages-talk` it talks to each listed worker in turn, `all` for 0..63) and logs every `{01}` page the message view draws: `ffx msg-pages: OPEN`, each Confirm it sends once a page has been up `--pages-read-ms` (`PRESS`), and `PAGE w= n= shown=..s upd= presses= byPress= more= [voiceX1=..s] end=...` with the real seconds and game updates the page stayed up. An unvoiced page opened by our Confirm that went away in under `--pages-min-ms` without a press of ours is `FAST`; a voiced line closed by its voice ending is compared against its ×1 voice time (`voice_end_ticks / 30`, capped at 4 s, via `ffxu_message_voice_x1_ms`, lane B307) divided by the game speed, minus 0.08 s frame-timing jitter, instead of `--pages-min-ms` (lane B582: the voice plays sped up and the line ends with it, so a short voiced line PASSES at ×1 time ÷ speed and still FAILS if it closes well before its voice could have ended); a page with another after it (`{01}`) that went away because the window closed is `SKIPPED`; the run fails on either. Use with `--speed=1|2|4`. On devsave 82 (Calm Lands) workers 11, 13 and 14 open multi-page unvoiced boxes; 3, 4 and 5 voiced party chat; 20 starts the chocobo race (its timer window counts as FAST pages, leave it out).
- With `--msg-trace` the native side adds `PAGE` (a new page's own lock), `PAGE_TURN` (Confirm on a finished page with another after it: the game turns one page) and `HOLD_LOCK` lines.
- Voiced lines: the game closes one when its voice ends (`SndGetStreamState` 0), after the same game updates at any speed, and the voice plays at the game's speed (B24). `msg_skip` never holds that end (lane B582; B294-B380 held it above ×1 for the line's ×1 time, up to 4 s, and scenes sat through the silence after each voiced line unless Confirm was pressed): a voiced line at ×2 is up half its ×1 time, at ×1 nothing changes. `msg_skip` still records the ×1 voice time for `ffxu_message_voice_x1_ms`.
  The scene check is `--selftest-cutscene-skip=natural --devsave=6 --mute-pull --skip-natural-speed=S`
  (Besaid's arrival, five voiced lines): it logs `voice-line` lines (how long each voiced line stayed up after its
  voice ended) and, above ×1, fails if one stays up over `--skip-voice-linger-max=S` (0.5 s) without waiting for
  Confirm; `--skip-natural-max=S` fails it if the scene takes longer than S seconds. `--mute-pull` keeps the sound
  clock running in a muted run, so voices end at their real time. `--skip-clip=DIR` records the scene at 60 fps
  (`FrameClip`: NNNN.jpg + frames.csv) and `--skip-wav=PATH` writes the mixed sound the game pulled (16-bit WAV,
  `GameAudio.BeginCapture`, up to 120 s, taken before the mute clears it) for a before/after clip and a speech
  check; both only under the flags.
- Continuous script polar camera orbits (lane B380, `native/ffx-unity-core/src/orbit_camera.rs`): bytecode-detected `{0x6011, 0x6005, 0x601a}` loops (Airship NavMap `hiku2100`, `hiku0800`, `lchb0806`, and Blitzball stadium pans `bltz0000`–`0006`) keep ×1 angular velocity above ×1 by scaling `MsCameraProcess` step counts; zero writes at ×1.
- `--selftest-airship-lang --devsave=108 --assume-focus [--airship-shots=DIR] [--airship-prefix=P] [--airship-navmap-probe] [--airship-clip] [--airship-travel-speed=1|3] [--airship-skip-orbit] [--airship-rows=N,...]`: boards the Airship from Save 108, captures `P-main.png` and `P-list.png`, and with `--airship-navmap-probe` measures the terrain orbit turn rate at ×1 and ×3 (deg/real-s) and the time from confirming a destination (`L29` hidden) through Cid's voice line (`L0`/`L1` hidden) to the new map loading. With `--airship-clip` (lane B451; needs `--airship-shots=DIR`) each radar window is also recorded as a 60 fps clip, `clip-radar-x1` and `clip-radar-x3` in that folder. With `--airship-rows=N,...` (lane B459) it moves the destination cursor to each listed row and takes `P-rowN.png` there, logging `ffx selftest airship-lang: row N shown=[...]` (the route arrow over sea and land).
- Airship screen (lane B463b round 2; the Look/ section of `Runtime/AirshipMap/README.md`): Settings › Interface › Airship map picks The game's / Glass (default) / Minimal. In the screen V, the pad's top button (Y/△) or the chip top right switches look (kept in the setting); keys 1-5 or numpad 1-5 pick a recent place. Recent places live in FFXU's `airship-ui.json` (data folder, `{"version":1,"recent":[...]}`, at most 5), never in the game's save.
  - `--airship-map-board --airship-ui=glass|readout` pins the look for the run (never saved); `--airship-ui-camera=off` keeps the game's own view (no hop).
  - `--selftest-airship-ui --devsave=108 --assume-focus [--airship-ui-shots=DIR] [--airship-ui-takes=glass,readout] [--airship-ui-clip=S] [--airship-ui-cost=S]`: stepped stills per look (game, bare map, idle, hover, selected), names fit, a 60 fps clip of S s (default 6); `--airship-ui-cost=S` measures instead. Runs under `SelfTestSteps` (`--selftest-timeout`, default 200 s).
  - `--selftest-airship-ui-board --airship-map-board --airship-ui=<look> --devsave=108 --assume-focus [--airship-ui-shots=DIR]`: the live board in one look: key and pointer picks to the game's question (each answered No), Back, recents, the airship tag, the switch both ways, a hidden screen placing nothing; a 60 fps clip with shots. It also measures the drawn globe's speed as a share of the game's own (lane B615, `orbit ...` lines): 0.5 idle, 0.05 with the pointer on a place and until the 10 s hold is over, then 0.5 again. Each pick must reach the question with 0 Up/Down keys and at most the question's own cursor sound (lane menu-instant-select; the counts are in its "asked after" line). Default `--selftest-timeout` 240 s.
- Clips record the drawn frame (lane B455, `Runtime/UI/Battle/Overdrive/FrameClip.cs`, the shared recorder behind the `--…-clip=DIR` flags): a picture is taken only from a coroutine after `yield return new WaitForEndOfFrame()`. A frame asked for at any other moment (Update, LateUpdate, after `yield return null`) is not taken: `Refused` counts it, `frames.csv` gets a `refused,update,time` row and ends with `# frames=N skipped=S refused=R`, and one warning per clip names the folder (the airship and follow-smooth log lines print the count too). `FrameClipTests` scans every source for a `FrameClip.Frame` call off that path. A clip holds one picture per drawn frame, uncapped where a check does not cap its frame rate (120-133 a second on x-left), so a 60 fps encode can play slower than real time; `real_time_s` gives each frame's time. Encode with `ffmpeg -framerate 60`, `-vf vflip` when the CSV's first line says the rows are bottom first.
- Radar smooth loop (lane B451, `Assets/FFXU/Runtime/TextureAnimations.cs`): cyclic texture animations — a row seen wrapping (frame 0 after the last) while it has been stepping within the last 8 updates, whichever driver sets it (the game's timer, or the field code that sets every 2D layer's frame each update, which is why the live Airship NavMap radar `0_7_98_144` on hiku21/hiku22 layer 7 reports playing 0) — get a real-time fractional playhead at the measured ×1 rate (`FramesPerUpdate` frames per update × 30 updates/s, measured at ×1 and below only — above ×1 the field code steps the row every update, the game's sped cap, so that cadence never feeds the EMA) with cyclic frame blending, so it draws at display rate with no 30 Hz steps and runs at the same speed at ×1/×3/×4 (like B380's orbits). A stale one-off wrap never loops and a script step after a long quiet retires the loop. Held (Esc menu), a stopped game, or `--no-ui-loop-smooth` fall back to the game's exact frames. The probe also samples the radar during its ×1/×3 orbit windows (`radar x1/x3: rate=… frames/s` log lines, `radar-x1.csv`/`radar-x3.csv` per drawn frame in `--airship-shots=DIR`) and fails when the ×3 rate differs from ×1 by more than 15%.

## Character rename and glyph warm-up checks (lane B263)

- `--selftest-char-rename --devsave=N [--rename-shots=DIR] [--rename-name=NAME]` (`Runtime/SelfTests/CharacterRenameSelfTest.cs`): opens Esc › Rename characters from field control, checks the "Show all" toggle (all 18 party/aeon slots), renames row 0 through the manual modal so the `Default: …` subtitle renders beside the name, logs `.char-rename-row-left` / name / subtitle bounds and fails when the subtitle's bottom is more than 1 px off the name's (B259's `align-items: flex-end`), captures Remastered and Classic looks when `--rename-shots` is set, and closes cleanly back to field control. Exits 1 on any failure or stall.
- `--selftest-glyph-warmup --devsave=N [--language=CODE] [--no-picker-3d] [--no-warm-game-glyphs] [--glyph-audit]` (`Runtime/SelfTests/GlyphWarmupSelfTest.cs`): logs boot `TryAddCharacters` time (`WarmGlyphsMs`, worst single-update `WarmGlyphsMaxStepMs`, slice count `WarmGlyphsSteps`, `WarmLanguageGlyphsMs`) and measures first-open main-thread work, GC allocation, and dynamic Lato atlas growth across Triangle, Items, Abilities, Equipment, and Esc › Rename characters. With `--glyph-audit`, scans decoded game text across Western languages (`us`, `fr`, `de`, `it`, `sp`) and benchmarks incremental `TryAddCharacters` on a fresh `Lato-Regular` `FontAsset`. `--no-warm-game-glyphs` disables per-language Western warm-up for A/B comparison. With the warm-up on, the run fails (exit 1) when any measured first open adds a glyph to the Lato atlas (`chars=+N` on its `open` line); with it off, growth is only reported. `--glyph-early-open` holds the sliced warm-up so Triangle opens with glyphs still queued (`open early-triangle`): the run fails unless the open warmed the queue in one batch (`early open fallback flushes=1 added=N ms=…`) and its layout added nothing. The end also logs `fresh asset after JIT`: a fresh font asset's first 2-glyph add once the code is compiled, beside the boot's step 1, which also pays Mono's first-call JIT.

## Next-page mark clip (`--pages-mark-dir`, lane B461)

- `--selftest-msg-pages --devsave=N --language=en --assume-focus --pages-mark-dir=DIR [--pages-ui-scale=P]`: the first
  page that says another follows (`{01}`) is kept for a clip of the message window's next-page mark, which fades in and
  out (a raised cosine, 1.4 s a cycle, never fainter than 20%): one JPEG a frame (`0000.jpg` on) from 0.4 s to 2.0 s
  after the page opened (96 frames, a cycle and a quarter at 60 fps), turned upright off the main thread, and `mark.png`
  by Unity's own screenshot as the reference still. Give `--pages-read-ms=2600` so the page stays up for the whole clip.
  `ffmpeg -framerate 60 -i DIR/%04d.jpg` encodes it. `--pages-ui-scale` (a percent or a factor) is the run's Interface
  scale, as `--ui-scale` is for other checks. The mark itself: `MessageView` bakes it from the message text's own style
  (its colour and half its outline; a shadow only where the text has one, and no sheet gives the message text one) at
  the text's pixel size, so it follows the UI scale (EditMode: `MessagePagesTests`). The fade's phase is each
  window's own count from the frame its mark showed: it comes in from the 20% floor, and a mark that appears
  mid-cycle never starts half faded (lane B492; `AMarkFadesInFromItsOwnPhaseWheneverItShows`). The baked texture is
  released when the view is torn down (`MessageView.Dispose`, lane B492; `TheMarksTextureIsReleasedWhenTheViewIsTornDown`).
- Working clip run (2026-12-17): `--selftest-msg-pages --devsave=82 --language=en --assume-focus --pages-talk=11,13,14
  --pages-seconds=200 --pages-read-ms=2600 --pages-mark-dir=mark100 [--pages-ui-scale=150] [--look=classic]` (workers 11
  and 13 open `{01}` lines, "I have a message from Cid. He says: …"; that day devsave 7's workers opened single-page
  lines only). The frames are turned by `SystemInfo.graphicsUVStartsAtTop`, as `FoliageSelfTest` and `BugReports` turn
  theirs; lane B461's first clips were saved upside down and were taken again.

## Showcase capture (`--selftest-showcase=DIR`, lane B588)

Records one clip of the running game for trailers and announcement videos, then quits. Dev builds only; a normal
launch never runs it. Every frame is written at the window's full size (JPEG quality 97 by default, or PNG with
`--showcase-png`) under `DIR/frames/` with `frames.csv` (frame, update, real time). The game's sound goes to
`DIR/audio.wav`, cut or padded to exactly `frames / 60` seconds. `DIR/clip.txt` gives the frames, skipped frames,
the longest real gap between frames and the audio peak. The FPS counter, the state overlay, the notice layer (save
notice, F7 look toast, free-camera and mod toasts) and camera notices are hidden; `--showcase-clean` hides every UI
document and canvas too, for vistas.

Run it headless at the size you want, with `--mute-pull` so the sound survives xleft.sh's `--mute`:

    FFXU_XLEFT_DIR=/data/shared/ffxu-runs/<lane> tools/xleft.sh --host x-left run --headless --fresh --timeout 300 -- \
      --devsave=13 --size 2560x1440 --mute-pull --selftest-showcase=clip1 --showcase-seconds=12 \
      --showcase-cam=free --showcase-orbit=8,2.5,-30,40,1.2

Options: `--showcase-seconds=S` (10), `--showcase-quality=Q` (97), `--showcase-pending=N` (64 frames in flight),
`--showcase-wait=S` (3 s of settling first), `--showcase-jump=MAP,ENTRANCE`, `--showcase-battle=F,G,N` (with
`--party=HEX`) and `--showcase-auto` (auto-battle), `--showcase-speed=X`, `--showcase-look=classic|remastered`,
`--showcase-cam=game|free|third|first`, `--showcase-fov=F`, `--showcase-hold` (keep the free camera's hold).

The clip runs on its own clock (lockstep). The game is held at its frame boundary and stepped `30 x speed / 60`
updates per video frame. Every view draws the moment the clip's clock is at: the snapshot blend comes from
`GameStateView.ClipAlpha` and Unity's time from `Time.captureDeltaTime`. So the clip plays at the game's real pace,
evenly, however slowly the frames are written (2560x1440 JPEGs write at about 20 fps on x-left). A held game makes no
sound in step with the pictures, so `audio.wav` is a real-time take of the same scene straight after the frames. Lay
music over it, or record speech scenes with `--showcase-realtime`, which records the running game as it goes (the old
way: steady only when the box keeps 60 fps). `clip.txt` gives `clock=`, `stepped=`, `late=` (steps the game did not
finish in 5 s: the run fails) and the mean `dt` Unity saw. The run also fails unless the updates between the first
and last frame are the clip's own length of game time within one (`ShowcaseMath.PaceHolds`). The sound is the game's
own mix as `ffxu_audio_pull` hands it to Unity (all AudioQueue buses: music, ambience, voices, effects). Movie and
replacement clips play on their own Unity sources and are not in it.

Camera scripts (each turns the free camera on):
- `--showcase-path=T,EX,EY,EZ,TX,TY,TZ[,FOV];...`: a Catmull-Rom path through eye and look-at keys; `--showcase-rel`
  makes it relative to the leader's feet, `--showcase-ease` eases the whole move so it starts and ends still.
- `--showcase-orbit=RADIUS,HEIGHT,YAW0,YAW1[,LOOKUP]`: an eased orbit around the leader (or `--showcase-centre=X,Y,Z`).
- `--showcase-push=FORWARD,UP,RIGHT,TURN[,TILT]`: an eased glide from where the game camera is at the start.

Timed actions, `--showcase-at=T:NAME=VALUE;...` (T seconds into the clip): `look=classic|remastered`, `speed=X`,
`key=F7` (a key on a virtual keyboard), `tap=0x1c` (a game key, once idle), `cam=third`, `mouse=FX,FY` and
`click=FX,FY` (screen fractions from the top left), `stick=X,Y`.

Encode: `ffmpeg -framerate 60 -i DIR/frames/%04d.jpg -i DIR/audio.wav -c:v libx264 -crf 12 -preset slow
-pix_fmt yuv420p -c:a aac -b:a 256k -shortest out.mp4` (flip with `-vf vflip` when `frames.csv` says the rows are
not from the top).
