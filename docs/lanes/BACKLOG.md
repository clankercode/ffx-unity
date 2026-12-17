# Backlog: owner requests not yet assigned to a lane

The lead keeps this list. Each entry gives the owner's request, its date, and where it goes. When a lane takes an
entry, move it into that lane's brief and delete it here.

## Save editor (owner, 2026-12-15 23:0x; lower priority, after B416 slice 1)

The owner wants a comprehensive save editor, built chunk by chunk as sections of the `save-editor` cheat mod (B416
sets up the native edit queue, `ffxu.save` reads and `ffxu.cheats.save_*` writes). Each slice is its own lane:

- **Slice 2: party and aeon attributes.** HP/MP and their maximums, Strength to Luck, AP, S.Lv, Overdrive modes and
  learned abilities, kills; aeon stats and abilities. Refuse values the game can't hold.
- **Slice 3: gear and gear attributes.** The equipment table: add, remove and edit pieces (abilities, slot count,
  owner, equipped flags), with the same rules as the shop and Customize.
- **Slice 4: party items.** Items and counts, key items, Al Bhed primers (with the B396 Primer Helper reading the
  same bits).
- **Slice 5: blitzball.** Players, contracts, techs, levels, league and tournament state (B384/B389 readers).

## Mods

- **Choose the field walking model** (owner, 2026-12-16 19:5x): "a plugin to choose the character model used in the
  overworld (for walking around). In via purifico we get yuna as the walkable model, so it should be possible and
  hopefully easy. This task also includes any lua API extensions required." A bundled Lua mod (Lua first) with a
  Settings › Mods row or an Esc › Mods action to pick who the player walks as in the field: any party member (Tidus,
  Yuna, Auron, Wakka, Lulu, Kimahri, Rikku), and their outfits where FFXU has them (FFX-2 swaps, B439 wedding dress).
  Where to start: the game's own leader swap in Via Purifico (bvyt rooms put Yuna in control: find which script or
  field variable picks the controlled character, and whether its walk/run motions and collision come with it);
  B438/B439 `RetargetRig` canonical swaps for outfits; B414/B252 menu models. Grow the API as needed (e.g.
  `ffxu.field.leader_model()` / `set_leader_model(id)`, a `leader_changed` event), with sandbox limits, a revert on
  cutscenes and story scenes that need Tidus (or say why not), saves unchanged, and HD/Classic both. Also gives B439
  follow-up (b), a self-test that walks a chosen member for field clips. Runner: Opus high (native/script research).

## Dev tools

- **x-boss hold lock outlives its run** (lead, 2026-12-14 20:5x; found by the B336 review). The remote `bash -s`
  runner of `tools/xleft.sh --host x-boss` keeps fd 7 on `~/.ffxu-mp-hold.lock` after tmc exits. When the ssh client
  goes away first, the runner stays, blocked writing to a dead pipe, and holds the lock: three finished runs
  (spectral-keeper-review, double-input-speed-review, speaker-names-2) held it for ~50 min, every later x-boss run
  waited, and the lead killed them by PID. Fix: close fd 7 (`exec 7>&-`) as soon as tmc exits, cap the runner with
  a timeout, and have the queue drop a holder whose tmc instance has exited; a test with a dropped ssh client.

- **`fast_paths_battle_ab` fails on a loaded machine** (lead, 2026-12-10 17:1x, B219 post-land) → **lane B222
  `battle-ab-load`** (Sonnet medium, started 17:1x). At load 85-87 on 32 cores it failed twice in a row. In run 1 the
  control (fast paths on, twice) differed from event 0, so the battle did not repeat itself at all; in run 2 the control
  matched but the off run differed at event 20. The lane and its reviewer passed it on a quieter machine. `release.sh`
  runs `native.sh test`, so this can fail a build. Fix: make the A/B immune to host load (step the game on a fixed
  clock, or skip, not fail, when the control run differs), or prove the off-run difference is a real fast-path bug.
  Small; Sonnet or glm54.
  **Landed e9d6344c** (B222, Sonnet-medium review: land with follow-ups, no fixes): the test's children run on the
  virtual clock (`FFXU_VIRTUAL_CLOCK=1`, read only by `game.rs` and this test), so host load can't change the
  battle; the event-20 difference matched load drift. Follow-up: planted fast-path faults (calc_element +50,
  skeleton bounds zeroed, calc_element skipped) still pass, because the recorded events never read those bytes.
  Record a CRC of bone matrices/bounds per update, or say in the header that the B205 census owns byte-equality.
  Release 123 found a second cause (lead, 2026-12-10 17:4x): tries 1 and 2 failed because lanes rebuilt the shared
  Cargo target under the release's test run (the A/B's re-executed test binary, then a doctest's rlib, vanished).
  **Done e644a868:** `tools/native.sh` holds `.ffxu-target.lock` on the shared target for a whole
  build/clippy/test run; others print "waiting for the shared Cargo target" and wait. Try 3 passed (522/0/4).
- **EditMode tests that read the live look or the saved settings must pin them** (lead, 2026-12-07, after B114
  landed): `ShadowRuleTests.ParseEffectiveLabelAndUserSettingsOverride` failed on the main tree because
  `ShadowSettings.ChangesPipeline` reads `LiveLook.Classic`, which loads the editor's saved `ClassicLook` (true on
  this machine); the reviewer's tree had Remastered saved, so it passed there. Fixed in 17eeeca8 with
  `LiveLook.ResetForTest`. The class: (1) find every test that reaches `LiveLook.Classic`, `UserSettings.Current` or
  another static loaded from the real settings without pinning it, and pin it (a `[SetUp]`/`[TearDown]` like
  `LiveLookTests`); (2) find which test writes the editor's real `settings.json` during a run (it changed at 02:57
  during a filtered run) and point it at a temp folder.
  **Done by B125 `test-isolation`, landed 0b1f84ff**: every EditMode test runs on a temporary data folder with the
  live look, settings, keys and overrides reset; a run fails if the real data folder changed. B121's review found
  the test that wrote `settings.json` (`Spoils3DTests`, fixed 4adcf562).
- **Far less CPU and GPU while minimized or in the background** (owner, 2026-12-06 02:20: "i have a minimized
  version of FFXU atm and it is using 75% of a core and i think still rendering at 90fps. When minimized, the game
  client should use significantly fewer resources. It can lower fps, render at lower resolution, etc."). Cause:
  `runInBackground` is on and nothing lowers `Application.targetFrameRate` when the window is hidden. Lane B61
  `background-power` (Opus high, brief `docs/lanes/briefs/B61-background-power.md`, started 02:22): a window-state
  signal (minimized/hidden vs unfocused vs focused), a throttle that keeps the game's clock and sound running,
  Settings › Display › "In the background" (Save power by default), and before/after CPU and GPU numbers.
  **Landed 68af256** (owner check 63; Opus-high review fixed 2: benches and picture checks never throttle, the
  restore check allows a frame's own work). Minimized: whole process 232-245% → 139-153% of a core, Unity's threads
  ~75% → ~14%, player GPU ~25% → 0.5%; game clock and mix keep pace. Left:
  - **The owner's goal (well under 10% of a core) needs native work.** Lane B69 `hidden-power` (brief
    `docs/lanes/briefs/B69-hidden-power.md`). **Landed b521402** (agy review: land with follow-ups, 3 fixes: effect
    capture paused while hidden and the first restored picture waits for fresh effects, the hidden flag cleared on
    stop and quit, a minimized save's thumbnail can't come from another room or before a load). A native "hidden"
    flag skips particle fills, `renderMeshInstance` and `RenderShadow` while minimized. Minimized (x-left, real
    iconify, 60 s): 141.8% → 87.9% of a core (`ffx-game` 46.1%, the game's update; `game thread 0x1*` 32.8%;
    Unity 6.6%). The 9.9% deflate was the first texture import, not steady state (0 samples minimized). Left:
    - The restore wait sleeps up to 50 ms on Unity's main thread once (39.2 ms measured): hold the last picture or
      skip effect draws until the fresh capture instead.
    - The ~33% floor is ffx-host's one shared `Condvar` (`notify_all` wakes four idle job workers on every signal,
      `crates/ffx-host/src/sync.rs`): per-object waits upstream, or a carried patch. Not FFXU's code.
    - `PMeshInstance_updateBoundsFromSkeleton` (`0x004f96a0`, ~21% of the minimized update): audit as a hidden skip.
    - Slowing the game's update while minimized would change the game clock's behaviour: the owner's call. **The
      owner chose a pause, only while minimized** (lane B81 `min-pause`, landed 69530e3f, owner check 78): Settings
      › Display › Pause while minimized (Off by default) and Frame limit when unfocused (30). Minimized with Pause
      on: 88.6% → 5.0% of a core, 0 game updates, 0 underruns, restore +11 ms (agy review: land with follow-ups, 0
      code fixes). Left: **`Save.PlayTime` still counts while parked** (`Atel_PlayTimeUpdate_0086ca20` on the
      native vsync thread, `native/ffx-unity-core/src/game.rs:107-131`, as the PC Esc menu does): exclude parked
      time while minimized-paused; and `MovieView` should also check `host.PauseHolds.Held` so the video stops on
      the minimize frame (3-4 frames decode first, then a ~100 ms hold on restore).
  - `BackgroundTest`'s render-thread and GPU recorders read 0 (use FrameTimingManager or drop them).
  - Wayland can't see a minimize (x-left's Vulkan runs stay at 30 fps); a reader only if `-force-wayland` ships.
  - Save thumbnails while minimized: 1 frame in 10 is drawn, so `Freeze()` often returns null.
  - `AudioPolicy.cs`'s header comment (lines 8-13) is wrong for `--mute`.
- **A debug launcher on `~`, and a test helper window with a Cloisters tab** (owner, 2026-12-05 evening: "debug
  launcher menu (`~`). kind of like a start menu for debug features"; "test reply/helper window ... tabs for a bunch of
  different tests. the first one should be 'Cloisters' ... warp to it; warp + skip (no destruction sphere); warp + skip
  (with destruction sphere)"). Lane B44 (`docs/lanes/briefs/B44-debug-launcher.md`). **Landed b25e548** (owner
  check 59). Left from its review: the skip assumes the game ran at ×1 before it (`CloisterWarp.cs:487`; started at
  ×2 it fails); Bevelle and Zanarkand not yet run live; Besaid has no developer-save walk (it needs Keep from the
  owner's own save); Unity's bright default scrollbar clashes with the teal window.
- **Debug launcher › Room graph** (owner, 2026-12-05 evening: "shows all the rooms on a graph, roughly corresponding
  to a world map; each region should be grouped together. The rooms are visually linked by edges indicating
  doors/loading zones between the rooms (like what the minimap shows)"). Every room a node, grouped by region (Besaid,
  Kilika, Luca, ...), laid out roughly as the world map; edges are the rooms' exits, the same exits the room map
  reads (`MapExit`, the walk mesh's exit lines in `Runtime/RoomMap/`). Pan and zoom; hover names the room and its map
  number; the current room is marked. Needs a list of every room's exits (read once from the game's files at import,
  or on first use, cached in the data folder; nothing of the game shipped). Lane B64 `room-graph` (agy, brief
  `docs/lanes/briefs/B64-room-graph.md`, 2026-12-06 04:25). **Landed a0d029e** (owner check 61; Opus-high review
  fixed 3: opaque hover/details cards, a reopen during the first load started a second archive pass, the self-test
  retakes an all-black read-back). Left: `ReadText` starts at 1 KB, so the batch export runs twice on a cold load
  (cache the string in `Classic` or pass a size hint); place names sit in the data-folder cache (keep or drop?); the
  region test lists codes by hand (read the live catalogue); a Warp button on the details card; dynamic map jumps
  (airship destinations) aren't edges.
- **Room graph › Warp, locked and unlocked** (REQUIREMENTS: "warping to any of the rooms, seeing what is locked and
  unlocked"). Lane B66 `room-warp` (agy, brief `docs/lanes/briefs/B66-room-warp.md`). **Landed be47e9f** (owner
  check 66; Opus-high review fixed 4: the card no longer says story flags are untouched (a room's own event runs and
  can move story progress; loading an earlier save is the only undo), the gate read runs only for about 90 updates
  after a request (was 1.7 µs every update), a redirect (258 → 271) is reported as one, and a live refusal
  self-test; the `0x80` bit is the game's own and the game clears it). Left: a live refusal with a talk box waiting
  for a press; the self-test's blank room-graph picture flake; the live 70→17 native test runs only with
  `FFX_GAME_DIR` set.
  - **Keyboard and pad:** lane B72 `graph-keys` (agy), **landed bdbfee3** (owner check 68; Opus-high review fixed 3:
    pad R3 also opened the room map → RB/R1, `-` zoom also flipped the FPS display → PageUp/PageDown + numpad, the
    hover card rebuilt every frame while panning, 5.87 → 1.73 KB/frame). Arrows reach all 329 rooms both ways. Left:
    pad-only search can't type a query; a typed search is checked by hand only; the hint line unseen at 16:9 wide and
    in Remastered.
  - **Hotkeys quiet under capture and text focus:** lane B74 `hotkey-capture` (agy), **landed 523c84bf** (owner check
    70; Opus-high review fixed 1: a captor letting go, the loading screen included, blocked the game's own held keys,
    so a direction held through a room change stopped walking; probe `--hotkey-walk-through` 0.0 → 45.8 units). One
    gate in `FfxuKeys.cs`, 16 readers guarded; 0.046 µs a call, 0 B. Left:
    - Real typing is unproved headless: UI Toolkit in the player reads the OS's keyboard events, so InputSystem text
      leaves the search empty. Owner check 70 covers the room graph search, the Atel search and name entry (`0x4000`).
    - After B73 `atel-breaks` lands: run the Atel self-test and press F9 and R3 on a line (frame times and the room
      map must stay shut).
    - New `UIDocument`s with text fields must call `FfxuKeys.WatchTextFocus`; new hotkey readers use `PressedFree`.
  - **The room graph in 3D, with locked/unlocked exits:** lane B137 `room-graph-3d` (Opus), **landed 429a4ffd**
    (e8c96c8e; owner check 129; Opus-high review: land with follow-ups, 3 fixes: an exit guarded by something the scan
    can't read (a trigger the room switches, request-only or function workers, `story_progress` read back after the
    room wrote it) is Unknown, not Open (cache schema v4; 677 exits 339 always / 32 story / 12 partial / 294 unknown);
    both layouts computed off the main thread (landing frame 8-15 ms); labels reuse their strings while orbiting).
    3D Spira → region → room, Tab for 2D, 66 refused rooms crimson; region view main 6.87/9.28 ms vs 3.74 closed, cold
    open 1112 ms, warm 3.11 ms; sweep 3/3. Review `.scratch/landed/room-graph-3d/REVIEW.md`. Left:
    1. Model which scripts switch which triggers and which entries get requested, to turn Unknown exits into honest
       Open or Locked.
    2. The "visited" evidence (save `+0x4c`, `affection_room_flags`) is unverified: confirm it on a known save or drop
       it.
    3. Label layout costs about 3.1 ms in the region view.
    4. The save read takes no lock: fine for a debug view; a player-facing reuse must lock.
- **Atel scripts view: the running script and its workers, live** (REQUIREMENTS dev tools). Lane B68 `atel-view`
  (agy, brief `docs/lanes/briefs/B68-atel-view.md`). **Landed d3470ad** (owner check 67; Opus-high review fixed 3:
  rows from before a reopen were served (old room's PCs, false MOVED), the `0x…` search built a string per line (25.8
  → 7.45 ms over 48,593 lines), the header named the dead hook; self-test can step until a PC moves). The N2 stall
  check now runs (it was dead: ffx-rust bypasses `Atel_ExecCtrlWorks`). Left:
  - Blank pictures on x-left Vulkan (field); the read-back is black too, so it needs a camera RenderTexture capture.
    x-boss gives a blank first picture now and then (same as the room graph's flake).
  - The controller chip counts live workers (80) where the script has 72; say which.
  - Light-grey default scrollbars; the visible rows' strings rebuilt every game update while open (small).
  - Step-until-moved as the self-test's default in battle.
  - **Breakpoints and a story-progress watch:** lane B73 `atel-breaks` (agy), **landed 127f74e1** (owner check 71;
    Opus-high review fixed 2, each with a native test on the real interpreter: a breakpoint set while running could
    be dropped by a stale room id before its `0x40` was written; a clear wrote -1/0/0/0 into ctrl `+0x64` instead of
    the game's 16 bytes, now saved and restored, and a slot the game set itself is refused). Carried patch
    `ffx-script-debug-hooks` (third in `docs/upstream/carried-patches.txt`): unarmed, each hook is one relaxed load;
    unarmed work 4.06 vs 3.99 ms (058), armed and open 4.56 ms. Pause releases only the Atel view's own hold. Left:
    - A save (or snapshot, autosave) taken while a breakpoint is set: not tested.
    - Two watch writes in one game update show only the first.
    - The self-test calls the breakpoint code directly; press B, F9 and pad Select/R3 through real input instead.
    - The upstream write-up should say what ffx-rust would need to take the hooks.
    - F9/R3 under the open Atel view stay away from frame times and the room map by B74's gate (read in code, not
      run live): press them on a line in the next build.

- **Editors: enemies and formations, on file mods** (REQUIREMENTS: "Full Atel/Script/Story/Plot/Enemies/etc
  editor"; the owner's order: Atel, then enemies and formations, then kernel tables and text, then story and plot).
  Lane B134 `enemy-editor` (agy, brief `docs/lanes/briefs/B134-enemy-editor.md`). **Landed 225efd5b** (owner check
  128; Opus-high review: land with follow-ups, 4 fixes: `ffxu.data.monster` kept the Lua step budget on, editor
  saves replace files atomically, file mods with symbolic links refused, Settings › Mods says when file changes
  need a restart). FFXU mounts file mods at boot and serves live overrides; `~` › Enemies editor (361 monsters, 96
  battle fields, Fight it); Lua API v3. Left:
  - A file that changes size between the game's size call and its open gives a mismatched size: a per-path
    generation, or the size from the opened handle.
  - `tools/native.sh test` doesn't set `FFX_GAME_DIR`, so game-gated native tests pass without running in lanes and
    releases (and the EditMode native round-trip is skipped): set it from `find-game.sh` and print a SKIP count.
  - Upstream ffx-host's `FileIndex` walk follows symbolic links: write it up in `docs/upstream/`.
  - Dev builds keep the live overlay hook with mods off (for the editor): the owner's call if "mods off = no hook"
    should hold in dev builds too.
  - Next editors: kernel tables and text, then story and plot.
  - **Kernel tables and text: landed c33f779c** (lane B138 `kernel-text-editor`, owner check 132; agy Neon review:
    land with follow-ups, 8 fixes: editor paths and symbolic links contained, unclosed/NUL text tags refused, size/open
    pins bounded with the revert race closed, opens on a worker (Enemies cold 254 → 11 ms main thread), hidden editor
    windows take no focus, Lua API 4 key checks, a native test race, the editors follow the game's language). One
    native backend (`editor_mod`, `ffxu_editor_call`) for every editor; Lua API 4 reads (`ffxu.data.kernel`,
    `ffxu.data.message`). The first two items above are done. Left:
    - `--battle-ui-click-target` stops at step 1 on devsave 7, even with mods off (BattleUiSelfTest.cs:545-572).
    - Upstream: `ffx-text` `Charset::encode` accepts unclosed `{01`, a lone `}` and `{raw:00}` (lib.rs:315); write
      it up in `docs/upstream/` (FFXU guards it in `editor_mod::encode_text`).
    - `tools/native.sh test` with `FFX_GAME_DIR=""` exported (empty, not unset) and no game found.
    - Text editor: brighter other-language text on edited rows; Kernel editor: long table subtitles ellipsized.
    - Next editor: story and plot (`story.*` ops over the story value and flags, per-map event scripts through
      atel_view's decoder, jump to the room through room-warp; it writes developer saves, so no restart).
- **Lua mods with live reload** (REQUIREMENTS: "pluggable architecture"; the owner: "support lua mods or something
  like that which allows live reloading"; design section 11.0). Lane B62 `lua-mods` (Opus high, brief
  `docs/lanes/briefs/B62-lua-mods.md`, 2026-12-06 02:33): MoonSharp, `<data>/mods/<id>/mod.toml`, a sandboxed API v1
  (state, events, overlay panel, toasts, speed/pause/quick save), reload on save, a Mods page, two sample mods.
  **Landed 2e5c761** (owner check 64; agy review fixed 8 in two rounds: read-only tables, native-call budgets and
  1 MiB caps, reload stamp, pause rollback, re-entry depth, symlink containment, errors pcall can't catch; 30 + 12
  live attack mods refused). Left:
  - Each panel redraw allocates about 32 KB (KopiLua `str_format` scratch buffers, a fresh table per tick in
    `hello-ffxu`): pool the buffers or cut the sample's per-update formatting.
  - `ffxu.state.party` reads the save's front line: during a summon or a swap, read the active battlers instead (as
    `BattleHudView` does).
  - A `ModdingTests` case with a 100 ms wall-clock budget (`Stopwatch`, ModdingTests.cs:311/355;
    `NativeCapsStopHugeAllocationsAndPatternDos`) failed under machine load during B74's EditMode run (2026-12-06),
    then passed; by 12:00 it had failed four times that day, always passing on a rerun. **Done 2026-12-09** (it
    failed release 105's first try): the failing case was `gsub`, timed out before its 1 MiB cap under load. The test
    is now two: `NativeCapsStopHugeAllocations` (size caps, a 10 s load budget so only the cap can stop them) and
    `NativeCapsStopPatternDos` (time/step budgets as before); ModdingTests 84/84.
  - **Shop state for Lua mods** (lane B102 `shop`, 2026-12-06): `ShopState`, `ShopModel` and `ShopDriver` are split
    out from `ShopView` (`Runtime/UI/Shop/`); expose read-only shop state (`ffxu.state.shop`) and UI replacement
    hooks once the Lua UI API (B91) lands.

- **IL2CPP for production builds only (the owner, 2026-12-06)** (lane B78 `il2cpp`, landed 45fafb49). The owner:
  "Any builds we have to do often should use the fastest build method. We can use the IL2CPP backend for
  production/release builds." So the hourly progress builds and lanes' players stay Mono (52 s warm; B105's
  scripts-only path 24 s), and IL2CPP (`FFXU_BACKEND=il2cpp tools/unity.sh build linux64`; 13-minute first compile per
  build tree, about 33 s warm) is for a production build. Gain at HEAD, Classic Besaid on x-left: 357 vs 332 fps
  (+8%), work 2.55 vs 2.75 ms, p99 3.87 vs 4.42 ms (`.scratch/landed/il2cpp/REVIEW.md`). Before the first production
  build, from that REVIEW: a `tools/release.sh` backend switch that excludes
  `*_BackUpThisFolder_ButDontShipItWithYourGame` from the publish rsync and widens the post-publish check to `*DontShip*`, the Lua mods self-test in its checks
  (MoonSharp is most at risk under AOT), a kept `Library/Bee`, and `tools/xleft.sh` dating an IL2CPP player by
  `GameAssembly.so` (it has no `FFXU.Runtime.dll`). A Mono-only build won't catch an AOT break (RULES, "IL2CPP-safe
  code"), so an occasional IL2CPP smoke build is worth keeping. Windows IL2CPP needs a Windows build machine.

## Battle UI

- **B108 weapon-group follow-ups** (landed 7ba63910; review `.scratch/landed/weapon-group/REVIEW.md`, owner check
  113):
  - A held weapon the game hides (`+0x1d == 0`, e.g. Wakka's thrown Blitzball) can't be told from a camera-hidden
    one (`0x12`) while its holder is also camera-hidden: expose `+0x1d` in the native snapshot.
  - `HiddenLayer` skins with several submeshes recalculate skinning per `DrawRenderer` call
    (`forceMatrixRecalculationPerRender`); ~0 ms today, recheck if a late fight hides many heavy battlers at once.
  - `WeaponGroupSelfTest`'s hover step aims at a weapon's box without `--assume-focus`; under B85's pixel-ID picking
    it should sample a drawn weapon pixel from `BattleTargetOutline`'s ID buffer.
- **Sensor in battle** (owner, 2026-12-05 20:53: "implement sensor for battle"; "valefor has sensor so can test that
  at the same time", save 51). A character with Sensor (weapon auto-ability, flag `0x8000` in ffx-rust
  `crates/ffx-battle/src/gear.rs`; Valefor has it) sees a targeted fiend's HP and its help text when aiming, as in the
  game. FFXU's own battle HUD shows no fiend HP today (B10 keeps hidden values hidden "unless the game shows them
  (Scan or Sensor)"). Show what the game shows, where the game decides it, in FFXU's style; Scan the same way. Lane
  B48 `sensor` (brief). **Landed ad86671** (owner check 48). Left from its review: cache the native Sensor state and
  its encoding on an unchanged update (as `ffxu_battle_view` could too); `BattleMenuView.Place` sets the help's
  styles every frame while the panel is open; not run: 4:3 pictures, a fiend dying while aimed at, a live fiend
  hidden from Sensor (`STAT_SP_SEE_THROUGH`; native tests cover the rule).

Owner batch 2026-12-05 (afternoon, after build 034). The first four go to lane `battle-polish` (B28) after its
Kimahri/Yuna/Rikku checks; the rest need a lane.

- **Spiral Cut didn't work in 033/034:** expected, since the Overdrive screens (Swordplay, Bushido, Fury) landed after
  034 (13a6d0e). Recheck Spiral Cut in the first build after 034; if the timing bar doesn't show or a press does
  nothing, that's a B28 bug.
- **Monster portraits: a darker background that contrasts with the fiend** (owner: "Klikk is quite hard to see in
  the preview images, probably because of its tail, but also the bg colour kinda blends in"). Pick each enemy
  portrait's background darker, and away from the fiend's own colours (for example, from the portrait's average hue,
  turned opposite and darkened). Klikk's tail also fills the frame: check its head framing with the owner's save 32
  (`.scratch/owner-2026-12-05/klikk/ffx_032-before-klikk`, read-only). The owner also asks for an outline drawn
  around the enemy inside its CTB icon (the turn-order portrait), so a fiend like Klikk reads against any background.
- **Greyed-out commands: the hover shows no change** (owner: the highlight, the yellow left border, the colour change
  and the arrow look the same on a greyed-out row as on a live one, so it's hard to tell you're on one). Grey and
  wash out those indicators too on a locked row.
- **Mouse: click to confirm a whole-team target** (owner: "when using grenade, it targets all enemies", and there's
  nothing to click to confirm). A click on any enemy, or on the target area, while a whole-team target is shown,
  confirms it; the same for "all allies".
- **Targets outlined, and the bodies themselves hoverable and clickable** (owner). While choosing a target, draw an
  outline around each targeted enemy or party member, coloured by intent: attack (warm, red or orange) and healing or
  support (cool, green or teal). Hovering over a fiend's or ally's body (not only the diamond marker) moves the
  selection to it, and a click confirms it. Both looks. Needs the models' screen bounds or a picking pass; check the
  cost against 0.3 ms.
  **Done** (B28 battle-polish item 4, landed 5c23cd7 after an Opus review; owner check 31): a soft ring on the battlers
  the game aims at (warm on fiends, cool on the party), only during a pick (+0.37 ms GPU then); hovering a body walks
  the game's own cursor to it (`AimWalk`: each tap settles, a key press cancels, a still mouse never aims) and a
  click confirms. Left: the 60 fps clip predates the review's fixes; the Mega-Potion whole-side click wasn't re-run
  (unchanged path).
- **The mouse's back button (button 4) goes back a menu** (owner). In FFXU's menus and in the game's menus, as Esc or X
  do. Lead fix (small), 2026-12-05.
- **Equipment names show as `0x5000` when changing weapons or armour in battle** (owner, 2026-12-05 late: "i see
  like 0x5000 as the name, tho description says Longsword. similarly armor names don't show up"). Sent to
  battle-polish (B28): gear cells go through `UiText.Kernel()` and fall back to hex; name them from the equipment
  record (`UiText.Gear`/`weapon_name`), and add Weapon and Armor lists to its list self-check.
- **Command-window tabs: which list you're in** (owner, 2026-12-05 late: "it often doesn't show whether you're in
  the main list, or the 'sub' list (weapon/armor/escape), or in the overdrive/trigger list. Maybe we can have like 3
  short tabs across the top of that UI component"). Sent to battle-polish (B28): three short tabs over the command
  window, the one the game is on lit, read from the game's page.
- **Battle camera picker** (owner idea, 2026-12-05 late). With a setting on (for example Settings › Battle › "Battle
  camera controls"), list the game's ambient battle cameras, the ones it cycles through when no one is acting.
  Let the player pick one or step through them. Keep the UI out of the way: a small indicator near the top middle
  of the window, and hovering or clicking it drops down a slim toolbar (previous, next, the camera's name or number,
  "auto" to hand back to the game). While a fiend or character acts, the game's own action cameras still play; the
  pick returns after. Needs: where the game keeps its idle battle-camera list and the current one (ffx-rust battle
  camera code and `docs/formats/battle.md`), and a safe way to choose one (a write the game reads, or a native seam).
  Both looks. Lane B52 `battle-cameras` (`docs/lanes/briefs/B52-battle-cameras.md`), 2026-12-05 23:47.
  **Landed bd923a3** (owner check 65; Opus-high review fixed 2: a pick writes only over the game's own bytes or
  FFXU's own pick, a battle known by its block address and scene name, so a new battle in the same block is never
  written with the old offset; the setting off gives the camera back at once). Toolbar 1.14 µs and 0 B an update.
  Left: a self-check step that switches the setting off mid-battle; each formation's shots reviewed one by one.

- **Locked commands greyed out; Overdrive and Trigger signs** (owner, 2026-12-04): moved from ffx-unity-agy1's
  `battle-ui-3` (not started) to lane B21 `battle-menus` (`docs/lanes/briefs/B21-battle-menus.md`) with the battle-menu
  bugs and status lines below, which touch the same files.
- **Overdrive interfaces** (owner, 2026-12-04: "implement overdrive interfaces"). agy1's `battle-ui-3` adds the
  gauge and the Overdrive command; this is the next step, each character's own Overdrive screen drawn by FFXU in
  both looks: Tidus's Swordplay timing bar, Wakka's Slots reels, Lulu's Fury (stick turns), Auron's Bushido
  (button entry), Kimahri's Ronso Rage list, Yuna's Grand Summon, Rikku's Mix grid. Find each one's state in the
  snapshot (`docs/formats/battle.md` and ffx-rust's menu docs; add fields where missing) and its input timing.
  **Group with:** `battle-ui-3`'s follow-up (one battle-UI lane, after agy1's lands).

- **Monsters' CTB pictures are too zoomed out** (owner, 2026-12-04, picture in the main tree's
  `.scratch/owner-2026-12-04/ctb-monster-zoomed-out.png`: Geosgaeno small in its circle, hard to see). A person is
  framed from their head bones; a monster is framed from its whole renderers' bounds (`BattlePortraits.cs` around
  line 540), so a big or long monster shrinks to fit, and any wide part (tails, effect meshes) makes it smaller.
  Frame a monster on its head or upper body (a head bone if the skeleton names one, else the upper part of the
  posed bones' box), fill the circle, and keep the face in it; check a few shapes (Geosgaeno, Sinspawn, a flan, a
  bird, Valefor). **Group with:** Battle UI 4 (the Overdrive screens) or agy1's `battle-ui-3` follow-up.

- **The battle menus walk the cursor wrongly, and hovering makes it swing** (owner, 2026-12-04, build 020, four
  bugs with one root; **given to lane B21 `battle-menus`**, with the status lines below):
  1. **Items (and other two-column lists) move two rows at a time.** The game lays its battle Item, Magic,
     Skill and Special lists out in two columns; FFXU draws one column (`BattleMenuView.Render`, rows from
     `BattleIds`) and walks the game's cursor there with Up/Down taps (`MenuList.Pump` → `CursorIntent.Next`),
     as if one tap were one row. In the game Down moves two entries and Right one, so a pick by keyboard or
     mouse lands on the wrong item. Read the list's column count from the snapshot (add it: the battle window's
     layout), and either draw the grid as the game has it or map a row to its (column, row) and send Left/Right
     and Up/Down to reach it.
  2. **Hovering a row makes the game's cursor swing between items** (all vertical menus). One cause is (1): a
     tap moves two, so the walk overshoots and turns back until `_attempts` runs out. A second: (3)'s reflow
     moves rows under a still pointer, so a new row is picked. Fix (1) and (3), then let a hover pick only when
     the pointer moves (not when the rows move under it), and stop the walk once a tap moved the cursor the
     wrong way (re-plan from the game's cursor, don't keep tapping).
  3. **The help line resizes the command panel.** `_help` is the panel's last child and the panel is pinned at its
     bottom, so a help text of another line count moves every row. Draw the help for the item under the cursor
     elsewhere: its own box with a fixed height (two lines) above the panel or along the bottom of the screen.
  5. **Items show no count** (owner, 2026-12-04: "item menu needs item count along with the item"). The game's
     Item list draws each item's count at the right of its cell; FFXU's rows are names only. Read the count with
     each id (the save's item stock, or the battle list's own record) and draw it right-aligned in the row, in
     both looks; the same for the field menu's Items when FFXU draws it.
  4. **Empty slots show as `0x00ff`.** The game's grids hold `0x00ff` for an empty cell; `UiText.Kernel` falls
     back to the id in hex for any id with no name. Treat the game's empty ids as blank rows (not selectable),
     and keep the hex fallback for development builds only.
  **Group with:** the CTB framing and Overdrive items above (one battle-UI lane after agy1's `battle-ui-3`).
- **Battle subtitle overlaps the party panel** (review of B47, 2026-12-06). At 1280×720 the bottom-centre
  battle subtitle's right edge overlaps FFXU's party panel by about 25 px. It is drawn on top and stays readable.
  Not a placement bug. A battle-HUD follow-up: shorten or inset the subtitle so it clears the panel at 16:9.
  **Done** (lane ui-small, landed 72d16f9): a battle window that would reach the party panel shifts left and wraps
  to end 12 px before it; at 21:9 and above it stays at the game's place.
- **Battle status lines are not shown** (owner, 2026-12-04: "Stole Grenade" never appears). The game shows a
  one-line status window at the top during a battle (steals, item use, "Ability learned", escapes, analyses).
  Find the window in the snapshot (a battle message slot or `Menus`), draw it at the top centre for the game's
  own duration, in both looks. **Group with:** the battle-menu item above.
  **Done** (B21 battle-menus, landed 58c309e: `UI/Battle/BattleStatusLine.cs` draws `g_BtlSimpleHelpMes` line 0, else
  the sign window's line 1, at the top centre while the game shows it; e667a70 logs every line in the self-check).

## UI polish

- **Blitzball you can play** (owner, 2026-12-08 20:1x: "please prioritize the blizball interface if you haven't
  already started it. It's blocking my main playthrough."). The match (room 62, `bltz0000`) runs on the game's script
  VM; its HUD, minimap and play menus are the game's 2D layer and windows, which FFXU doesn't fully draw. **Lane
  B154 `blitz-ui`** (Opus high, brief `docs/lanes/briefs/B154-blitz-ui.md`, started 20:2x, top priority): diagnose
  what's missing, read the match state, draw the HUD and play menu, play a whole match.
  **Slice 1 landed 044a415d** (owner check 147; agy Gemini 4 Neon review: land with follow-ups, 5 fixes: holder
  names as free text, blitzball-only anchors with the a4 centre, one pick reset on close and no stale row after an
  in-place menu swap, the self-test's stall check fires, the match pass needs room 62; touched EditMode 53/53, full
  2173/0/10, x-boss blitz PASS at 16:9 both looks, 4:3 and 21:9, sweep 3/3). Follow-ups for slice 2: names line up
  with the 2D stat rows at 4:3 and 21:9 (SafeArea vs the 16:9 frame); halftime (map 212, `bltz0201`), second half,
  results and the return to room 124; a 1440p still.
  **Slice 2 landed bbf5745c** (owner check 153; Opus-high review: land with follow-ups, 2 fixes: the radar was the
  pool seen from below (mirrored), and it stayed over the Esc menu while the game was held; native offsets match
  upstream, FXBZ 384 B both sides, no halftime end swap; EditMode filter 76/76, sweep 3/3, devsave 24 match both
  looks PASS with halftime + results, radar 541/541; match room 62 main 2.57/4.25 ms, GPU 1.96/3.13, radar 0.002
  ms). Follow-ups: the dev-tools.md blitz recipe needs `--blitz-match-speed=4` (B163 runs the match at ×1); a native
  `size_of` assert in `abi/blitz.rs`; room 347 Lv-column row pitch; results digits over the team names; the
  devsave 28 walk stops ~20 units short of the lchb13 trigger; a small gap after bare JP names in Remastered.
  **B167 `blitz-fixes` landed 37b6970b**. Owner check 155. Opus lane, then an Opus-high review: land with
  follow-ups, with 1 fix: column windows may be as wide as the game's frame, so the scout list no longer wraps.
  - **Text layout:** pen columns are now PS2 units for all game text, which fixed both the room 347 rows and the
    room 212 digits.
    - Outside blitzball, the columns moved ×2.5 onto the game's place (save prompt Yes/No 36 → 90 pt, place and
      synthesis lists, legends).
    - The game's line pitch applies only to blitz windows. The JP name gap is 6 pt, Remastered only.
    - The choice window and the shop are unchanged.
  - **Click-to-move:** walk-mesh switch kinds 0x30-0x3f are read from `g_ChrIdMapTable` (native
    `ffxu_walk_kind_map`, 0x013019d8) in every room. The table is re-read on each click or path and dropped on room
    change.
  - **lchb13:** the type-3 trigger is its talk entry 2.
  - **Recipes and the ABI:** the recipe now has `--blitz-match-speed=4`. FXBZ is asserted at 384 B in native and C#.
  - **Checks:** native 386/0/2 + clippy; EditMode filter 225/0/1; sweep 3/3; devsave 24 both looks PASS; devsave 28
    PASS.
  - **Follow-ups:**
    - The click-move self-test fails its idle 0 B check (1920 B on ffxu-dev, so it is older than this lane).
    - A kind-map change mid-walk is seen only on the next click.
    - The shop and a multi-line tutorial were not pictured live.
- **F11 toggles fullscreen; a soft movie side fill** (owner, 2026-12-08 20:1x: "f11 should toggle full screen";
  "when fmvs play on widescreen, the sidebars have like a pixellated blurry version, it should appear less pixelated
  / be a higher quality blur. with FSR 3 we shouldn't have any FPS issues when high fps fmvs are enabled."). **Lane
  B155 `f11-movie-fill`** (agy Gemini 4 Neon, brief `docs/lanes/briefs/B155-f11-movie-fill.md`).
  **Landed ddb87a51** (owner check 145; Opus-high review: land with follow-ups, 2 fixes: a fast third F11 during the
  pending switch saved the fullscreen size as the window size; the window keeper allocated a string every windowed
  frame; full EditMode 2109/2099/0/10, F11 live PASS on Vulkan and OpenGL with 0 black frames, sweep 3/3).
  Follow-ups: re-run the fill cost bench on a free x-left GPU; update the fill on real frames only, not FSR 3
  midpoints; free the fill textures while minimised; Windows Exclusive → borderless on F11; ResetDisplayForTest
  Sizes.
- **Triangle menu pages** (owner, 2026-12-08 18:4x): "we need to build menu pages (for triangle menu)". Today
  `Runtime/UI/FieldMenuView.cs` draws Items, Abilities, Equipment, Status and Overdrive as plain text rows, and the
  game's character select before Abilities/Equipment/Status is never drawn (the player moves the game's cursor
  blind). Order (owner): "do the character selector for the party members first, then each of the other menu pages
  that are rather basic can get an agent to go over them and fix them up to be fully featured."
  - **B150 `party-picker`** (brief `docs/lanes/briefs/B150-party-picker.md`): split `FieldMenuView` into one class
    per page first; then the game's character select drawn as posed 3D party models, picked like battle targets
    (B85/B87 portraits, B145's battle idles), plus a member strip pages can embed.
    **Landed 167a0d2c** (owner check 140; agy Gemini 4 Neon review: land with follow-ups, 7 fix commits: MenuUp
    covers the picker and pages, the page under "on whom" hidden and inert, strip outline follows, double-confirm
    and held-scroll guards, C header include + ABI smoke tests + decode guards, open GC 404 → 193 B/frame with the
    outline pre-warmed, Classic strip border; `.scratch/landed/party-picker/REVIEW.md`). Follow-ups: (1) Seymour
    (`c008`) only checked in EditMode (no developer save has him); (2) first open's worst frame is 26 ms once per
    session (RT allocation, pipeline warm-up, first UI Toolkit display); (3) the Status page stays teal in Classic
    and its bottom row clips below 720p under the strip: for the Status page lane.
  - **Then one lane per page, in parallel, stacked on B150's page split (fb43b6ba):** B151 `items-page`, B152
    `abilities-page`, B153 `equipment-page` (briefs `docs/lanes/briefs/B15[123]-*.md`); Status/Overdrive after
    B150's member strip.
    - **Equipment** (owner: "we need a better, proper UI"): weapon and armour lists with abilities and slots, the
      B80 `gear-compare` pane, equip/remove through the game's inputs.
      **Landed 29fd2fe9** (owner check 144; Opus-high review: land with follow-ups, 1 fix: CELESTIAL is the game's
      own `+3 & 4` test (`TkFindLegendWeapon`), Brotherhood no longer tagged; lead merge with B150+B151 kept both,
      Equipment on the generic page interface; native 363/0/3, FieldMenu|PartyPicker|Items|Equipment|Formation|
      Portrait 137/137, sweep 3/3). Follow-ups: self-test `celestials=` counts sightings; pass `--language=en` in
      self-tests; dim the current HP while the game's max-HP prompt is up; worn-by-another badges live-checked once.
    - **Items** (owner bug: "you have to press back/esc twice to close (is there part of it that isn't implemented
      yet?)"): likely cause, not checked yet: FFXU draws only the item list, and the game's own top bar
      (Use / Sort / Key Items) is hidden, so the first Back moves the game's focus to that bar and the second closes.
      Draw the whole page (the bar, sort, key items, use on whom with the B150 picker) and confirm the cause.
      **Landed 76ca8d1e** (owner check 143; Opus-high review: land with follow-ups, 2 fixes: a made-up fallback
      state never drives the game (B29), parse tests; lead merge with B150 kept both, Items on the generic page
      interface; FieldMenu|PartyPicker|Items|Formation|Portrait 119/119, sweep 3/3, open 0.0032 ms). Follow-ups: FFXU
      strings on the page stay English in other languages (tk table or Lua); layout/hint texts to Lua; one Debug.Log
      per cursor move (log focus changes only); literal USS colours (tokenise all sheets together).
    - **Abilities** (owner: "Is there any description to go along with them or just a list?"): the game has a help
      line for every command and ability (kernel `command` and `a_ability` tables: name plus description;
      `ffx_import::kernel_name` reads only the name today). Show descriptions, MP cost, the categories (Skill,
      Special, White/Black Magic), greyed rows, and using an ability outside battle (Cure on whom).
      **Landed c05227bf** (owner check 148; agy Neon review: land with follow-ups, 5 fixes: command category is
      `+0x18` not `+0x17`, held-key and post-commit gates, native pointer wrapping + list readiness, Classic outer
      panel, ChangeKey language/glyphs; native 373/0, touched EditMode 117/0/1, sweep 3/3, live JP + 4:3 + both
      looks PASS). Follow-ups: B150 strip costs 2.43 ms mean / 3.45 ms p99 on member pages; a Western devsave with
      `--language=jp` decodes names through the JP charset (shared `UiText.Member`, all menus); the aeon target
      list has no windowing past 5.
      **Lane B171 `menu-leftovers` landed 686ee5ee** (owner check 162; Opus-high review: land with follow-ups, 2
      fixes: the picker poses at 30 Hz with smooth draws, a doc fix). Strip: only the active member re-poses and
      redraws; main 10.78 → 8.91 ms, GPU 3.55 → 2.81 ms, picker 3.69 → 0.06 ms; render thread +0.8 ms. First open
      26 → 14.5 ms. One shared `ListWindow` + `MenuScrollBar` on 8 lists. JP names: **closed, matches the game**
      (real saves are renamed on load by `isNeedRenamePlayer`; developer saves are copied raw, garbled in the game
      too). Follow-ups: re-bench on a quiet box; gate `WarmUpTick` after the field check (`Ui.cs:445`, boot p95
      22.6 → 26.7 ms); the render-thread +0.8 ms; a windowed 1024×768 run stalled before the menu opened.
    - **Status** and **Overdrive**: the game's full pages (stats, elements and statuses, overdrive modes and their
      counts), with the B150 strip.
      Lane B162 `status-page` (agy Gemini 4 Neon, brief `docs/lanes/briefs/B162-status-page.md`, 2026-12-08 21:5x).
      **Landed aef9e4dc** (independent Opus-high review: land with follow-ups, 1 fix: a double click on Back or
      Abilities sent two taps, closing the page; Status and Overdrive drivers now hold 1 s, as AbilitiesDriver does).
      Read-only native readers (FXST, FXOL); numbers match ffx-rust (stats, gear %, elements, resistances, S.Lv, the
      17 modes); mode changes are the game's own taps, gated off in battle, room change, menus and overlays. Native
      396/0/3, EditMode 65/65, sweep 3/3, live devsave 95 both looks PASS (mode 0→2 and back). Follow-ups: a Classic
      pixel check, a live double-click step, per-language thresholds, one shared tap gate for every page driver.
- **The PC (Esc) menu's open is a visible stutter again** (found by B111 `pause-info`, 2026-12-07, on ffxu-dev
  build 071, x-left): `--selftest-pc-menu-bench --devsave=7` fails its own gates (`PcMenuBench.OpenGateMs` = 1 ms):
  cold open 18.8 ms, warm opens 5.2-8.0 ms. B7's review had both under the gate (2934d08f), so something since
  added first-call or per-open work (Saves page, pause info, results/backdrop captures, Lua windows are suspects).
  Bisect with the bench on x-left (`--exclusive`, short), fix the cause for every FFXU panel that opens the same
  way (RULES: the class, not the instance), and add the bench to the release checks so it can't drift again.
  Lane B123 `menu-open` (brief `docs/lanes/briefs/B123-menu-open.md`), now that B111 has landed.
  **Done by B123 `menu-open`, landed 3c165417** (owner check 121; agy Gemini 4 Neon review: land with follow-ups, 4
  fixes: name entry and battle pops no longer jump over the bug report and toasts, the bench's pause edge is a
  5-sample median, the precompile is skipped under IL2CPP, the release check retries once and warns on a busy x-boss).
  Cause: `KeepMenuAbove` (build 025) rebuilt every page; `UiOrder` keeps one list of front layers and a rule test.
  Cold open 3.0 ms, warm 2.3 ms on x-left (the 1 ms gate was dropped as a cost guide). Left, from
  `.scratch/landed/menu-open/REVIEW.md`: (1) the map still's first draw on a cold open (5.6 ms on x-left); (2) the
  first open after a UI-scale or window-size change reallocates the still and backdrop (about 17 ms).
- **B111 `pause-info` follow-ups** (landed 6c3f6456, owner check 115; review `.scratch/landed/pause-info/REVIEW.md`):
  (1) filing a report's longest frame is 16.3 ms on Vulkan (31.7 ms on OpenGL) because the map's GPU read-back is
  asked for in the frame that draws it: ask on the next frame, as `ReadShots` does; (2) not run on IL2CPP yet
  (P/Invokes in `SaveLocks`); (3) the cold Esc open (18.7-19.3 ms, plus 7.6 ms for the map still the first time) is
  lane B123 `menu-open`.
  **(1) and the restore wait done by B129 `ui-hitches`, landed 015138f9** (Opus-high review: land with follow-ups,
  4 fixes: a restore into a new room kept the room change, the cached Esc still notices moved or hidden parts, the
  report names its longest frame, the kept still has the right size at UI scale 1.25). Bug report on Vulkan: main
  work mean 3.4 / p99 9.2 ms; restore waits 0 ms (was 32.9). Left, from `.scratch/landed/ui-hitches/REVIEW.md`:
  (a) the quick save's notice picture decodes on the main thread (`Ui.ShowNoticePicture` → `SaveThumbnail.Decode`,
  the remaining 12-14 ms report frame): decode on a worker; (b) `PcMenuBench`'s 1.0 ms x-left gate fails at 1×
  too: take a median of several opens or gate on work minus baseline; (c) `PcMenuBackdrop.WarmResting` encodes on
  the read-back callback (warm-up, once); (d) the Vulkan restore not re-run in review.
- **"Light.shadowResolution is compatible only with the Built-In Render Pipeline"** logged about 1,300 times per
  20 s run (`ShadowView.Light()`, every call): B114 `char-shadows` removed the line (landed 29aead62); check the
  next build's log is quiet.
- **Shop follow-ups** (review of B102 `shop`, landed ca760ab0, 2026-12-06): (1) the shop self-test's talk harness
  (`ShopSelfTest.OpenShop`) can pick the wrong choice row under load (a queued greeting Confirm reaches the choice
  menu); wait for the choice menu to settle before tapping; (2) Wantz (devsave 91) and Rin (devsave 56) not rerun in
  review; (3) 21:9 only from the lane's pictures, no very-large-gil picture; (4) the item sell list's `usable` byte
  (+3) is untested for key items; (5) clean whole-frame cost needs an `--exclusive` run (the shop view itself is
  0.03 ms open, 0 shut).
- **Room-load hold follow-ups** (review of B95 `load-hold`, landed 95a39a1f, 2026-12-06): (1) on a prefetched room
  the hold can let go ~160 ms before the room shows (save 71: 6 updates with sound behind the old room's picture);
  holding longer risks freezing the game mid character placement, so decide with a test; (2) the game clock jumps by
  the held time across any pause (the Esc menu too), giving one update a 9-tick span in effect blending; (3) the
  loading screen's texture names assume in-order loads (at worst mislabelled); (4) cap the parallel PNG decode near
  the core count for small machines; (5) re-measure cold room-change worst frames with x-left alone.
- **The Formation page of the Triangle (field) menu**: done by B117 `formation`, landed ed6bf998 (owner check 107).
  Was (owner, 2026-12-06: "implement the formation menu (in triangle
  menu)"). FFXU draws the field menu (`Runtime/UI/FieldMenuView.cs`); its Formation section (bit 5) only lists the
  party members today, with no way to change the order. Build it as the game's own: the active three and the
  reserve, pick one then another to swap them, the game's inputs doing the change while its menu is up (B29's rule:
  FFXU never writes the party itself), mouse (click one, click the other; hover never swaps), pad and keyboard, Back
  as the game does. Check every party size and a member who can't be moved (story locks), both looks. Waiting to be
  grouped with other field-menu work (owner, 2026-12-06: group related issues; only game-breaking ones go out at
  once). Next free lane: B112.
- **Room map: animated textures stop after F7 or a Foliage change in the same room** (B96 review follow-up,
  2026-12-06). `MapRenderer._textured` keeps the material instances `FloraMoss`/`FoliageRuntime` swapped in when the
  room loaded, so after F7 to Classic (or a Foliage Quality change) without a room change, animated textures on those
  surfaces stop refreshing on the map until the next room load. No crash or blank map. Fix: re-read the room's
  materials on a look or foliage change (`LiveLook` already signals it). `.scratch/landed/minimap-kilika/REVIEW.md`.
  **Done by B129 `ui-hitches`, landed 015138f9** (`MapRenderer.RebindMaterials` on a look or foliage change).
- **An item's name came out in Japanese on an English run** (review-cloister, 2026-12-05). The cloister skip's
  "Prize taken" line showed "ワイズロッド" (Rod of Wisdom) on an x-left run whose system language was en_US. The name
  comes from `Ui.PickupName` (`_text.Raw(c.Name)`), the same lookup the pickup toasts use, so the toasts may do it
  too. Find which text table `_text` reads on that run (the game's language setting, `--language`, or the system
  language) and why it isn't English. Check a pickup toast and the cloister line on an English run.
- **The cloister skip in the other five cloisters** (B33, landed e130387). Checked live only at Besaid (the owner's
  saves 7 and 8). Kilika, Djose, Macalania, Bevelle and Zanarkand use the same rules and steps from ffx-wasm, unseen
  live: a save inside each unfinished cloister would check them. Their chests (Kilika, Djose, Macalania) aren't
  found yet, so choice 1 is greyed there; finding them is B33's stretch step 4.
- **Kilika cloister: the skip against playing it by hand** (owner, 2026-12-07: "my saves 97 and 98 provide a
  comparison of doing kilika cloister normally vs using the skip ... handle that later"). Slot 97 did the Kilika
  Cloister of Trials by hand and slot 98 used FFXU's skip. Read-only copies (git-ignored, never commit them):
  `.scratch/owner-2026-12-07/save97-kilika-cloister.bin` and `save98-kilika-cloister.bin`. Diff the two saves'
  fields: story progress, cloister and pedestal state, treasure and chest flags, items (the prize and the
  Destruction Sphere), key items, gil, sphere grid, play time. Anything that differs and isn't explained by the route
  is a skip bug (B33/B38): fix it in the shared skip steps so every cloister gets it, and add a check that compares a
  skipped save with a played one. Not started (paused); delete the copies once it's done.
- **Third/First person and Free camera: things pop in and out by the game's camera, not ours** (owner, 2026-12-05
  late: "some items and npcs are culled based on where the game *thinks* the camera should be, rather than based on
  what the camera is actually seeing directly"). Cause: FFXU shows a character only when the game drew it
  (`GameStateView.Drawn` reads `Actor.drawn`, what `Ch_DrawMain` handed to `graphicCharacterInstanceSetVisible`
  after the distance cull `Ch_CullByDistance`, flags bit `0x800`), and a scene mesh only when `SceneMesh.drawn`
  (`StateView3D.cs` `r.enabled = m.Drawn`). The game makes both choices for its own camera. Fix: in FFXU's own camera
  modes (Third, First, Free), decide visibility from the game's non-camera reasons only (hide byte, `flags2` 0x20,
  alpha, the script's own hides and per-id cases) and let Unity's own frustum culling handle the view: show what the
  game would draw if its camera were ours. Needs: split `Actor.drawn` into its camera part and the rest (native, from
  `Ch_DrawMain`'s decision; ffx-rust documents the inputs), and the same for scene meshes. With the game's camera
  nothing changes (the sweep stays exact). Check: Besaid village in Third person, walking past NPCs and props from
  behind; none should vanish while in view. A Kiro job (dev-camera tooling, owner priority).
  **Done** (B35, landed 40a0d01; owner check 30): own modes show characters the game hid only for its camera (hide
  bits 0x08/0x20), no native change; scene meshes needed none. Left:
  - **Cloth on those characters isn't simulated.** `Ch_DrawMain`'s cloth walk skips any character whose hide byte
    isn't 0, and `Ch_UpdateClothHideFlag` copies the 0x08 bit into the cloth record, so an NPC the game's camera
    culls shows its hair and cloth skinned, not swaying, until the game's camera sees it. A fix needs a native or
    upstream change: run the cloth job for culled characters (docs/upstream/ write-up first; the owner decides).
    **B194 hd-sleeves:** no native change needed: such a character's cloth now runs on the C# cloth
    (`Effects/ClothFallback.cs`: pins from COLOR_0, edge + tether constraints, body capsules, the drawn game clock)
    and blends back into the game's when its camera sees it again.
  - **A script's short clip distance** (`ChrSetClipZ`, native 0x503a, sets +0x174) hides a character on purpose via
    0x20; own modes now show it. Rare; watch for a script-hidden NPC appearing in Third person.
  - Characters past the game's clip distance always draw in own modes (no pop-in, by design).
- **Key labels ignore the game's confirm-button swap** (message-text's review, 2026-12-05). `ButtonGlyphs` names the
  key bound in `GameInput`, but if the player swapped Confirm and Cancel in the game's own config, a prompt for
  Circle/Cross may name the other key. Read the game's swap setting and label to match. Small; with the next
  input or settings change.
- **The sphere grid screen, and skippable tutorials** (owner, 2026-12-05 late: "skippable tutorials, like the sphere
  grid. you talk to rikku on al bhed ship and she takes you through the sphere grid tutorial. The tutorial / sphere grid
  itself needs to implemented too (currently it just shows the dialog msgs and which node is selected, but it doesn't
  animate, zoom in, show any menus, etc). We should only worry about the simplest impl yet"). Brief B32
  (`docs/lanes/briefs/B32-sphere-grid.md`), a Kiro job. The owner's saves on the Al Bhed ship:
  `.scratch/owner-2026-12-05/sphere-grid/` (read-only). A polish lane comes later.
  **Landed 6fec6c8** (Kiro lane B32; Opus-high review fixed per-update decodes and the cost seam; owner check 56).
  Left: re-measure the cost with `--exclusive` now that it counts the drawing (0.040/0.088 ms was the update only);
  panels 9 and 10 were never reached in a test; panel 1 can show a raw `#id`; `CutsceneSkip.cs:355` presses
  Confirm every 24 updates when the tutorial shows no message (safe only because a choice stops the skip).
- **The operations menu needs an X at its top right to close it** (owner, 2026-12-05 late). A click closes the menu
  as a second `\` tap or Esc does; hover shows it's a button. Both looks. Small: lead fix or a Kiro job
  (`Runtime/Operations/`).
- **First person: the mouse turns Tidus too** (owner, 2026-12-05: "moving the camera with the mouse doesn't rotate the
  character; we should lock the character's rotation to the mouse/camera view"). In First person, the leader faces
  where the view looks, while standing and walking. The game owns his heading, so either steer the game (turn input,
  as the walk turn does) or draw him turned and hand the game a matching heading. Hidden in First person anyway, so
  what matters is where he walks and what he faces when the view goes back to Game. Ops-cameras code
  (`Runtime/Cameras/`).
- **The field menu's backdrop may flash for one frame when it closes** (review of B50 results-glass, 2026-12-05).
  Checked by B56 `menu-flash` (2026-12-06): it does not. The layer goes off screen in the same update the menu
  closes, before the fade ends, so the class dim never shows. Glass, Blur and Dim, 60 fps, no flash. No code change.
- **Third and First person: a nearer camera, see-through scenery, keys for choices** (owner, 2026-12-05 evening).
  Lane B41 `third-person-view` (`docs/lanes/briefs/B41-third-person-view.md`).
  - Third person's distance: back to a third of now (`ThirdBoomHeights` 9.6 → 3.2: "it's very far away a lot of the
    time"), and the "Third-person distance" option goes up to about 10×.
  - Scenery between the camera and the leader goes mostly see-through instead of pulling the camera in ("quite
    distracting"), as the minimap does with what's above the floor.
  - Tab locks you into your camera (owner, later the same evening, replacing "Tab frees the mouse"): lock off (the
    default) lets cutscenes take the camera and frees the cursor at a choice or input dialog; lock on keeps Third or
    First through scenes with the cursor locked.
  - E confirms (as C), Q cancels (as X) and R is triangle (as V), in Third and First person only. Free keeps Q/E for
    down and up.
  - In Free, the wheel changes the field of view (owner, 2026-12-05 evening: "otherwise it's just stuck on whatever it
    already was"). Added to B41 as step 5.
- **No control after loading save 41 until the camera mode changes** (owner, 2026-12-05 evening: "when i resume
  save 41 (mine), i can't control the character. if i change to 3rd person i can"). Cycling the modes in the
  operations menu back to the game's camera fixes it. The owner's save, read-only:
  `.scratch/owner-2026-12-05/control-41/ffx_041-no-control`. Compare owner bug 74 (cb3f812, the focus flag on
  save 33). Lane B42 `resume-control`.
- **A black screen after the Wakka and Lulu movie (`ILL_us`) at ×4** (owner, 2026-12-05 evening). The movie view's
  black backdrop stayed up and the camera kept saying "movie" after a long unfocused pause during the movie. The owner's
  save 44 and log: `.scratch/owner-2026-12-05/movie-black-44/` (read-only). Given to lane B42 `resume-control` as its
  second bug.
- **First person's eye about 12 inches too high** (owner, 2026-12-05 evening: "the 1st person camera is like 12 inches
  above where it should be based on tidus's character model"). `CameraModes.First` puts the eye at the highest bone
  (likely a hair spike), less 6% of his height. Fix: the head bone's eye level. Given to B39's reviewer
  (review-first-person-turn) as part of that review.
- **A stale subtitle when Rikku arrives in the Klikk fight** (owner, 2026-12-05: a line like "Hang on, I'll get more
  wood" shows, likely a cached earlier line not cleared). Find which line it is and why it outlives its window (the
  message view's cache, or the subtitle path). The owner's save 32 is just before Klikk:
  `.scratch/owner-2026-12-05/klikk/ffx_032-before-klikk` (read-only). Give to: message-text (B29) as a follow-up. Done on
  lane `message-text` (B29): the game reopens window 0 for its own battle line while the script record's text
  still points at the field's; FFXU now reads the line the game lays out (its TO message record `+0x5c`),
  `docs/upstream/ffx-state-message-shown-line.md`.
- **The pause menu's blur behind the game's field menu too** (owner, 2026-12-05). Opening the Triangle menu (the
  game's own field menu: items, abilities, equipment, the sphere grid) should blur the field behind it, as the Esc
  menu's backdrop (`PcMenuBackdrop`, R3's caustic glass) does. The game draws that menu itself, so the blur goes
  between the 3D world and the game's menu windows, not over them. Reuse the Esc backdrop's capture and blur, with a
  setting if the cost shows. Check: the field blurred behind every page of the menu, the menu's text sharp, no blur
  in battle menus unless asked, and the cost against the Esc backdrop's 0.43 ms.
  **Done** (B30, landed 95d94bd; cost 0.48 ms; owner check 26). Left: the field backdrop's render texture and glass
  are made on the first V press, not in the boot warm-up (a possible one-off stutter); the game's own save and load
  menus (slots 0xf/0x10) are excluded from the ffx-rust slot table but weren't seen live.
- **A game window above the Esc menu box stays bright** (display-saves, 2026-12-04, picture
  `.scratch/landed/display-saves/menu-over-choice.png` once landed). The pause backdrop (`PcMenuBackdrop`) dims only
  the 3D world, behind every UI element. `Ui.KeepMenuAbove` puts the menu after the game's windows, so the menu box
  covers any overlap, but a window in the gap above the box (the new-game choice's title, "Character Advancement
  System Selection") shows at full brightness while the rest of the game is dimmed. Dim the game's own windows too
  while the menu is open (one shared overlay between the game's windows and the pause layer, or the windows' own
  tint), without hiding or moving them. Done on lane `message-text` (B29): the menu's still is behind the
  game's windows and the dim is over them (`PcMenuBackdrop`), the world as bright as before.
- **The autosave indicator becomes a running chocobo** (owner, 2026-12-03, "eventually"). Replace the autosave
  notice and label with a small, cute, chibi-style chocobo running happily. It must be FFXU's own original art: an
  animated sprite sheet or a small stylised 3D model, made by us, with nothing from the game. It should be short
  and unobtrusive, and play while the save is written. Goes to a UI-polish lane after B7, B8 and B10, or to the
  remaster art pass.
  **Lane B217 `autosave-chocobo`** (agy, brief `docs/lanes/briefs/B217-autosave-chocobo.md`). **Landed a9ef42da**
  (owner check 205; Opus-high review: land with follow-ups, 2 fixes: one-frame full-opacity flash on re-show, and
  the ~81 ms start-up sheet build moved to a worker thread (main 0.34-0.58 ms, texture on first show 0.5-0.9 ms)
  with 3 mip levels; dead `--autosave-label` removed; 53/53, sweep 3/3). Follow-ups: cache the drawn pixels so
  later boots skip the 90-100 ms worker build; move the art into its own file.
- **The full import shows its files too** (B8 part 2's review, 2026-12-04). The welcome's "Preparing your game."
  screen, during the optional full import (`ffxu_setup_import_all`: hundreds of maps and characters over minutes),
  still shows only a progress bar. Have `ffx_import::setup::import_all` report each job's name into the classic
  library's recent-files ring, and show the same file list there as the loading screen does (no showcase model:
  nothing is loaded yet). About 1-2 h with the native change, tests and pictures. B8 part 3, after part 2 lands.
- **One list of self-ending flags** (B6's review, 2026-12-04). The flags that make a run end itself are listed three
  times: `Boot.SelfEndingFlags`, `FpsHud.AutomationPrefixes` and `GameHost.IsToolRun`. Have `FpsHud` and `GameHost`
  call `Boot.IsSelfEnding`. Small; it goes to the next lane that touches `Boot` or `FpsHud`.
  **Done by B128 `selftest-stall`, landed 2ea01c3b** (`Boot.IsSelfEndingArg`, used by all three).

- **The other self-checks that press still wait for their timeout** (B16 slice 2's review, 2026-12-04).
  `--selftest-ux` now fails 5 s after its step stops advancing and lists what it waited for. `--selftest-menu`,
  `--selftest-battle`, `--selftest-title` and `--selftest-speed` (`UiSelfTest`) still run to `--selftest-timeout`
  (100 s), against RULES.md's 5 s rule. Give them the same rule (`UxStalled` generalised by check). Small; the next
  lane that touches `UiSelfTest`.
  **Done by B128 `selftest-stall`, landed 2ea01c3b** (test tooling, no owner check; review
  `.scratch/landed/selftest-stall/REVIEW.md`): one stall rule for 48 self-tests (`SelfTestProgress`: a step and a
  motion value, 5 s with neither changing fails, `--selftest-stall=S`), room loads restart the window (at most
  60 s), boot and field waits share `BootStallSeconds` = 120 s, `--selftest-plant-stall` proves it fails in 5 s.
  Left: (a) `--selftest-menu` fails 3/3 on x-left at phase 2 (the Down tap is never acted on: cursor at 0 for 90 s
  with the menu shown and focus true; passes on x-boss); it predates B128 (the old code timed out at the same
  place) and is the same family as `--selftest-ux` phase 2 (B98); (b) PcMenuBench and Display still use
  `frameCount` as motion inside steps that have their own caps.
- **One allocation counter for every check** (B100's review follow-up 7: the bench's GC counter is invalid in
  non-development players). Lane B133 `alloc-counter` (Kiro, brief `docs/lanes/briefs/B133-alloc-counter.md`).
  **Landed 02ff1346** (test tooling, no owner check; Opus-high review: land with follow-ups, 3 fixes: the ragdoll
  "nothing allocated" gate failed open on unmeasured frames, `--shot --loadpack` ends under B128's stall rule
  instead of the self-test timeout, three reports no longer print -1 as a byte count; review
  `.scratch/landed/alloc-counter/REVIEW.md`). `Runtime/Debug/AllocCounter.cs`: a cumulative total or -1 ("not
  measurable", never a fake 0), Boehm in the editor and Mono, linked Boehm in IL2CPP (planted 8 MiB read as
  8,388,656 B in both); about 4 ns a call, no allocation; 24 users moved onto it. Left:
  1. `--selftest-ragdolls` now fails on a real 1,968 B allocation in the first falling frame (the old gate couldn't
     see it): remove the allocation, or allow one warm-up frame.
  2. IL2CPP on Windows and macOS: the static link to `GC_get_total_bytes` is unverified; check it in the first
     Windows IL2CPP build.
  3. `AllocCounter`'s `GameAssembly.so` fallback is dead code: remove it and its comment.
  4. `FxSelfTest`'s allocation gate passes when nothing can be measured (Linux always has a source).
  5. `ModRuntime` and `EffectsRuntime` read the counter every frame in release players (about 8 ns); gate them.
  6. Plain `--shot` on the title gives an all-black picture (predates the lane, same in 083).
  7. `--selftest-shop=weapon --devsave=55` fails before the shop opens: O'aka's talk never starts (predates the
     lane).
- **Self-tests that fail for the wrong reason** (lane B135 `selftest-fails`). **Landed 2f324405** (8aee6fdd; Opus-high
  review: land with follow-ups, 3 fixes; review `.scratch/landed/selftest-fails/REVIEW.md`). Taps survive hitches
  (`SelfTestInput`), Echuilles bench, pose/multipart fail fast only on dialogue that waits for a press (a cutscene
  that keeps playing fails after 3600 game updates), 5 census fixes. The review found a product bug from B111: the
  bug-report box, built off screen at boot, kept a focusable text field, so an arrow key could move focus into it and
  every FFXU hotkey and click-to-move were refused as typing until a click (fixed 92e48b2c: focusable only while the
  box warms up or is open; likely the owner's B139 cloister bug, handed to that lane). Left:
  1. The tap fix is not yet the class fix: only `UiSelfTest` uses `ScanTapRetry`/`SendPointer`; NameEntrySelfTest,
     MessageFadeTest and MenuOverTest keep their own pointer copies, and 42 self-test files call `TapUpdates` with
     no retry.
  2. The census row for revive-targets needs `--devsave=12 --battle=34,0,0 --party=01000405ff020306`.
  3. menu-open's 6 ms `open_warm` gate failed once on a busy x-boss (14.88 ms); release.sh's retry covers it.
  4. Any UI built off screen ahead of time with a focusable text field needs the same focus rule (B139 is asked to
     make it a shared rule). **Done by B139 `cloister-stuck`, landed b8b67674** (owner bug, owner check 131; Opus-high
     review: land with follow-ups, 1 fix 24352c5c: `DisableFocusRecursive` kept a ListView's focus delegate off, so
     Enter/pad South chose nothing on the save screens, and scrolled lists past 10000 px counted as off screen;
     `.scratch/landed/cloister-stuck/REVIEW.md`). One panel-wide rule (`FfxuKeys.WatchTextFocus`, `BlurHiddenFocus`)
     refuses focus to anything not visible on screen; `GameInput.BlockHeld` skips FFXU's own keys; bug-report bench
     longest 23-24 → 12.2 ms. Left: (a) add `--selftest-saves --selftest-save-input` to the release checks or the
     input lanes' set (the lane's own self-tests never opened a save screen); (b) live typing checks for name entry
     and the enemy editor's search fields (EditMode only); (c) `DisableFocusRecursive` is broad: any composite
     control with a focus delegate (`TextField`) needs the same care: a per-type list, or rely on the panel rule.
  8. The pack and load-hold wait before a shot applies to every `--shot` run; harmless, worth a comment.
- **The new-game choices step instead of fading** (owner, 2026-12-04, build 020: "when choosing sphere grid and
  music type: it feels like it lags when fading them in and out. fps graph says smooth 60 tho"). Likely cause, not
  yet confirmed: `MessageView.Render` draws a window at 65% opacity while the game opens or closes it (`State` 1
  or 3) and at 100% when open, so the game's own open and close animation shows as two jumps. Capture the title's
  choice windows at 60 fps on x-left, then fade by the game's own open/close progress (or a short eased fade in
  FFXU, 0.15-0.2 s), the same for every message window. Small; next free slot, or the next lane that touches
  `MessageView`. Done on lane `message-text` (B29): windows fade by the game's drawn rectangle over its full
  one, eased between updates (`WindowFade`); `--selftest-message-fade`, largest step 0.17 (was 0.35).
- **Consistent mouse cursor** (owner, 2026-12-04): shown on every clickable menu, hidden in play after 2-3 s idle.
  The lead's first fix is lane `cursor-menus` (the load screen showed no cursor); a Sonnet survey lists every
  clickable surface and the open questions (pad use, movies, battle, focus) for the follow-up.

- **Settings → Controls lists only the game's buttons** (owner, 2026-12-04: "should list our custom controls too.
  Perhaps we can have 2 columns: Gameplay and Extra"). FFXU's own keys (Esc menu, quick save/load, speed steps,
  `-` for the FPS graph, the map, F12, Ctrl+Shift+Right skip, Home/End and the rest) are listed nowhere. Show
  them on the Controls page in a second column ("FFXU" or "Extra") beside the game's ("Gameplay"), rebindable
  where the code reads a binding (move hard-coded keys into `GameInput`'s bindings with defaults), with the
  same capture row and conflict check. **Group with:** the message-text lane's key icons (both need a key's
  display name per device). Lane B54 `controls-extra` (2026-12-05 23:53).
- **The Settings rail kept the old category marked** (owner, 2026-12-04): up and down changed the page but not
  the mark. Fixed in the lead's lane `cursor-menus` (`PauseView.HandleOpenInput` redraws when the category
  changes, with a test).
- **Key and button prompts show no key** (owner, 2026-12-04, picture in the main tree's
  `.scratch/owner-2026-12-04/key-prompt-missing.png`: a tutorial window reads ": Go down." with nothing before the
  colon). The game's text has a button icon there (`{BTN:n}`, code `0x0b`, `docs/formats/text.md`), and FFXU's
  message text drops it. Draw the icon for the player's current device: the key bound to that game button for
  keyboard (from `GameInput`'s bindings), and the pad's glyph for a pad (Xbox or PlayStation by the pad), at the
  text's size. The same in battle help, the field menu and every other text view. "For later" (owner).
  **Group with:** the next `MessageView` lane (the new-game choice fade above, and any message-text work). Done on
  lane `message-text` (B29): `ButtonGlyphs` (one lookup for every view) and `ButtonCodes`; the battle views can call
  it too.
- **Text input** (owner, 2026-12-04): given to ffx-unity-agy1 as lane `name-entry` (FFXU's own text box for the
  game's name entry). Its follow-up covers any other place the game asks for text.

- **Al Bhed shows as English** (owner, 2026-12-04). The game stores Al Bhed lines in English and converts each
  letter at draw time: `TOConvAlbhedWord` (ffx-rust `docs/formats/system.md`) keeps a letter the player has learned
  (the 26 bits at `0x011307a0`, set by the primers; `0x018763e0` forces none or all) and translates the others.
  FFXU draws the stored text unconverted. Do the same per-letter conversion where the game does (which windows
  and speakers are Al Bhed: find the flag the game checks), from the snapshot's known-letter bits (add them), in
  messages, subtitles and battle lines; Japanese kana by the documented shift. A test with no letters known, some
  known, and all known. **Group with:** the message-text lane (key prompts, choice fade). Done on lane
  `message-text` (B29): the game's own `TOConvAlbhedWord` per window (flag `0x4000`), native tests; the live check
  after Klikk is an owner check.
- **The Al Bhed compilation sphere's "select save data" menu never closes, and the mouse walks the character**
  (owner, 2026-12-04). Two bugs:
  1. After the sphere's save menu (the game's own save/load flow: `SaveLoadView` or FFXU's `AnywhereLoadView`,
     depending on `OwnSaveScreen`), FFXU keeps the menu up; the player can move with it still open.
  2. With control back and the menu still drawn, hovering its rows moves the character forward and back in small
     stutters: `MenuList`'s hover sends Up/Down taps to the game (`MenuList.Select` → `host.TapUpdates`) even
     though the game's menu is gone, so the taps walk Tidus. A list must stop sending taps the moment the game's
     own menu is closed (check the game's menu state, not just the view being shown).
  Reproduce with a save at an Al Bhed compilation sphere (the owner may hand one over). **Group with:** the
  message-text lane, or a saves follow-up. Done on lane `message-text` (B29): the save screen closes in
  the game's state 0x14, and a list sends no tap once the game's menu has closed (`MenuList.GameMenuOpen`).
- **Quicksave thumbnails had see-through holes** (owner, 2026-12-04; the six newest copied read-only to the main
  tree's `.scratch/owner-2026-12-04/quicksave-thumbs/`, up to 84% transparent). The thumbnail kept the camera
  picture's alpha. Fixed in the lead's lane `cursor-menus` (`SaveThumbnail.Opaque`, with a test).
- **The F12 panel's "Pause updates" and the room map can let a held game run** (ops-cameras' review, 2026-12-05).
  `StateOverlay.cs` (its pause toggle) and `MapView.cs` (its pause claim's resume and its close) call
  `SetPaused(false)` directly, instead of `GameHost.HoldPause(owner, false)`, so they release every hold: the free
  camera's and the operations menu's Pause row's too. The game then runs under the free camera, which takes no input
  to it and won't notice. Move both onto `HoldPause` with their own owners.

## Owner bug reports 2026-12-13 16:3x (build 150)

Read-only copies in `.scratch/owner-2026-12-13c/`.
- **Crash during Anima's overdrive** (mcyt06, Seymour; urgent): unported `MSVCR110.dll!_CIcos` stub 0x030003fc from
  `op_rot_point` <- `opus_camera_limit` <- `magic_0154.dll`. → **lane B265 `anima-crash`** (Opus high; brief
  `docs/lanes/briefs/B265-anima-crash.md`).
  **Landed 62d05ebad** (lane f641146cf; Opus-high review: land with follow-ups, fixes 3d7b32c3c crt_math fallback
  logged once + all 11 `_libm_sse2` tested, ef03a4bc8 `--frames-supercharge`). Cause: `rcAngle2D` is a 4-word call,
  call_float capped at 3 words → NaN → `_CIcos(NaN)`; carried patch `docs/upstream/ffx-rust-float-calls.patch`.
  Native 643/0, sweep 3/3. Overdrive (magic 154) not reached live: party KO'd first. Follow-ups:
  (a) **hard crash in `Physics.Simulate` from `RagdollDirector.After`** when a 3rd party member falls to Anima's Pain
  (Remastered ×4) → **lane B278 `ragdoll-crash`** (urgent; brief `docs/lanes/briefs/B278-ragdoll-crash.md`);
  (b) a dev hook to make the overdrive live-checkable; (c) the segment test should assert its outputs;
  (d) compare the `_CI*` fallbacks with the real DLL once a Unicorn build exists.
- **Stop screen unreadable at 16:9** (headline is the whole chain, buttons under the hints and off the panel).
  → **lane B266 `stop-screen`** (Opus medium; brief `docs/lanes/briefs/B266-stop-screen.md`).
  **B266 landed 856c6e67e** (head 48705f8f4; Opus-medium review: land with follow-ups, 2 fixes: the load-failure
  screen focuses "Choose game folder" after showing its footer; the boot-error self-test checks the laid-out
  screen). Stop screen 24/24 at 4 sizes × UI 1/1.3/1.5 × both looks. Follow-ups:
  - (a) truncate or wrap translated button labels;
  - (b) the self-tests leave the window at the last size they tried;
  - (c) no EditMode test runs the real layout;
  - (d) `ShortReason`'s Substring can split a surrogate pair;
  - (e) show the footer inside `Button(footer:true)`, so no setup screen can focus a hidden footer button.
- **Macalania cloister skip** (owner, 16:5x): offered on the way in, when the cloister is in its solved state
  before Seymour; a choice then leaves the skip not working on the way out. Owner save 290 (after Seymour) for the
  way out: `.scratch/owner-2026-12-13d/`. → **lane B268 `macalania-cloister`** (Opus high; brief
  `docs/lanes/briefs/B268-macalania-cloister.md`). **LANDED 855628a6b** (31b26f8e3; Opus medium review REVIEW2:
  land with follow-ups, fix cb41b5dfd `--cloister-linger=S`; the offer only in each trial's unsolved window
  (Macalania 1542-1549, others 0), the way out goes forward to the Great Hall (106, entrance 1, story 1550 as the
  game writes); native 22/22, mutation caught, Cloister 10/10, live x-boss PASS, sweep 3/3). Owner check 249.
  Follow-ups:
  - (a) `AChoiceOnTheWayInDoesNotHideTheOfferOnTheWayOut` also passes on the old code;
  - (b) Macalania below 1542 says "not yet open" where the others say "not done";
  - (c) no native test runs the exit step (live runs only).
- **Owner idea 2026-12-13 17:2x:** in battle, an icon over each enemy that can still teach Kimahri a Ronso Rage
  (Lancet), as a Lua mod. Needs Lua API 10 (each enemy's Rage, Kimahri's learnt Rages, a learnt event) and a
  bundled `ronso-hint` mod with original icon art → **lane B270 `ronso-hint`** (agy Neon; brief
  `docs/lanes/briefs/B270-ronso-hint.md`).
  **LANDED 0affc37b1** (e16a111c9; Opus high review: land with follow-ups, 4 fixes: no game names in git, bare
  windows refuse buttons/lists/keys, cost A/B turns off only this mod, followed windows move by translate +
  DynamicTransform: repaint +0.38 → +0.04 ms; native 645/0/4, ModdingTests 115/115, sweep 3/3, live x-boss
  teach 2→0 / no-teach 0 / unjoined 0). Owner check 250. Follow-ups:
  - (a) B272 battle-info moves to Lua API 11 on B270's API 10 pieces, keeping the translate move;
  - (b) about +1.1 KB/frame GC outside the mods while followed windows show: trace with the alloc counter;
  - (c) owner's call: marks show while Kimahri is KO'd or in reserve (rule keys on "joined"); only in battle?

## Owner bug reports 2026-12-13 13:55-17:16 (builds 150-151, triaged 2026-12-13 17:3x)

Fifteen in-game reports; read-only copies in `.scratch/owner-2026-12-13e/reports/`. (16:10 Anima crash → B265.)
- **Summon looks** (mcyt06 1604 Shiva's ice shards glitch, 1605 her face upside down in the shards' reflection,
  1606_2 cold air flickers at her feet, 1606 Anima's summon floor textures) → **lane B271 `summon-looks`** (Opus
  high; brief `docs/lanes/briefs/B271-summon-looks.md`). **Landed 2349abd0c** (e19d2e3c9; Opus high review:
  land with follow-ups, no fixes; cold-air cross-fades held 54% → 9%, regrowth holds 259 → 0; sweep 3/3; owner
  check 264). Follow-up: compare 1606 Anima's floor at the owner's overhead arrival camera (eye -68,-60,16), not
  only the later low summon camera (census or bisect there).
- **Battle info** (mcyt06 1602 Protect/Shell/Nul* visible while aiming, 1607 Anima's overdrive gauge shown when the
  game shows one, kami00_a 1401 weapons on the party-switch portraits, maca02 1703 Encounters mod HP bars drawn for
  enemies out of view) → **lane B272 `battle-info`** (agy Neon; brief `docs/lanes/briefs/B272-battle-info.md`).
  **Landed 4f5896f9c** (Opus high review: land with follow-ups, 4 fixes: limit fields pushed on change only (0 B/frame),
  self-test aim race, an honest reserve check, fields moved to Lua API 11). Statuses while aiming, enemy Overdrive
  gauges and the encounters mod's on-screen HP bars work; native 669/0/4, 294/294, sweep 3/3. Owner checks 256-258.
  Not fixed: weapons on the switch portraits for members who start in reserve (the game never loads their weapon
  actors) → **lane B284 `reserve-weapons`** (brief `docs/lanes/briefs/B284-reserve-weapons.md`; Opus medium, started 23:0x).
  Post-land: native clippy/build/tests clean; EditMode 184/185 on the first run, then 185/185. The one failure was
  `ModdingTests.NativeCapsStopPatternDos` tripping the shared "a test changed the machine's real settings files"
  guard (settings.json hash changed mid-run), not its own assertion. Follow-up: find what writes the real
  settings.json during EditMode runs (another Unity job or player on this machine?) and make the guard name it.
  → **lane B286 `settings-guard`** (agy Neon). **Landed 9c90a547a** (bb94e5e97; Opus medium review: land with
  follow-ups, 1 fix dcc18c402: no /proc scan without the user's own UID, the scan can't throw; dead helpers cut).
  Cause: the owner's own FFXU player on the real data folder saves `settings.json` and `mod-stores/` without a
  `Player.log` line. The guard now names each changed file (size, time), finds a live player of this user on the
  real folder through `/proc`, and turns that into Inconclusive with its PID; a test write still fails hard.
  Owner tip: play with `--data-dir=...` while EditMode runs are going.
- Queued, to brief when a slot frees:
  - **UI scale** (kami00_a 1355): 100% is too big; default to 0.8× of today's size, and a semi-logarithmic slider from
    30% to 400% with 100% near the middle (today `UiScale` is clamped 0.8-1.3). → **lane B273 `ui-scale`** (Opus
    medium, 2026-12-13 17:4x; brief `docs/lanes/briefs/B273-ui-scale.md`).
    **Landed dd79bbcb6** (Opus medium review: land with follow-ups; fix 179e6d25e makes the cap a window fit,
    `InterfaceScale.FitPanel`: 162% on landscape windows, 121% portrait; owner check 247). Follow-ups: (a) owner
    decided 2026-12-13: no bigger than the fit; a much better scaler that goes way smaller; (b) live size while
    dragging; (c) Esc-box threshold in portrait. All three → **lane B280 `ui-scale-2`** (Opus high; brief
    `docs/lanes/briefs/B280-ui-scale-2.md`). **Landed 67ee16c87** (fad1a8e3d; Opus high review: land with
    follow-ups, 1 fix 70f1a1584 ScaledBox reads the drawn scale; 145/145, sweep 3/3; owner check 265 with the
    Enter-resets question). Follow-ups: portrait loading-screen reference size, a live pointer-drag self-test, 2
    lines over 120 chars.
  - **Speaker names** (mcfr01 1504 Barthello, stbv01 1520 Jecht and others): subtitles don't mark these speakers'
    names as they do for other named characters. Fix the class: the name detection, all speakers. → **lane B274
    `speaker-names`** (Opus medium, 2026-12-13 18:0x; brief `docs/lanes/briefs/B274-speaker-names.md`).
    **Landed e68017f18** (a178c8f6c; Opus review: land with follow-ups, 4 fixes: the plain-name lookup read the
    dictionary section table at the wrong offset (the lane's fixture shared the mistake), now codes 0x19/0x1a from
    base −0x4c with untracked reads and a regression test; shadow checkpoint no longer flags marked lines; a long
    line wrapped; a game name removed). Native 661/0, GameUi|MessageView|MessagePages|Shadow 133/133, sweep 3/3,
    live devsave 28: a non-party speaker splits in EN Tinted
    (DE Tinted: only party lines seen), Legacy inline. Owner check 252. Follow-ups: (a) a word before or after the
    name macro is not split (DE 7 lines, CH 6, KR 12); (b) the plain-text path is proven by tests only (mcfr01,
    stbv01 not reached live).
  - **Sphere playback** (maca00 1520: the later part of a recorded-sphere scene flickers with a watery effect over the
    camera; kami03 1552: Jyscal's sphere has the same issues "as the Jecht sphere before"). Find the earlier Jecht
    sphere fix and make it hold for every recorded sphere. → **lane B275 `sphere-playback`** (Opus high,
    2026-12-13 18:2x; brief `docs/lanes/briefs/B275-sphere-playback.md`; no earlier Jecht fix found in git).
    **Landed 0ea467332** (own Opus medium review: land with follow-ups, no must-fix). The flicker's cause was
    already fixed by B261 effect-hold (in 153); this lane pins it with a test of sphere sheets' unused UVs, adds
    `--pose-warp-scene` and fixes the probe and warp self-tests. Owner check 248.
  - **Auron's sword flame** (kami00_a 1358, build 150 has B253): looks much better, but doesn't stick to the sword and
    overreacts to small movements; needs a 60 fps clip. → B276 `flame-stick` (B253's follow-ups).
  - **Party table bars** (idea, maca04 1716): Triangle party table, bars behind or in the HP and MP values (full or
    not at a glance) and one for S.Lv progress to the next level. → B277 `party-bars`.
    **Landed 8757ac933** (Opus review: land with follow-ups). Thin HP/MP/S.Lv bars under the numbers in every row,
    B94 colours on HP, S.Lv progress from native AP and AP-to-next; Formation rows get them too. Owner check 253.
    Follow-up: `PartyPickerView` HP bar flags only <=25% and KO, not B94's <50% orange; S.Lv bar there if room.
  - **Flame stick** B276 **landed 35e3d714e** (Opus high review: land with follow-ups, fix b0f2204c4: the flame
    re-reads the weapon's drawn line every frame, which also fixed Lulu's doll). Owner check 255. Follow-ups:
    (a) an enemy burning weapon not seen live; (b) `WeaponLine` takes the largest part's longest bounds axis: census
    all weapon models; (c) one image-based check (fire pixels against blade pixels).
  - **Always-on Sensor** (owner request 2026-12-13, beside AP share) → **lane B281 `always-sensor`** (agy Neon; brief
    `docs/lanes/briefs/B281-always-sensor.md`). **Landed 6c7029141** (agy Neon review: land with follow-ups).
    Settings › Game "Sensor: Off / Always on" and `--always-sensor`; native reads it without writing game memory;
    hidden-from-Sensor fiends stay hidden. Owner check 254. Follow-ups: (a) AP share row should grey under its
    command line like Sensor's; (b) a Rust test of the `read()` forwarder; (c) `Interop/README.md` says 230 symbols
    (252 now).
  - **Subtitle size** (owner request 2026-12-13 22:xx: "scaling for just subtitles (on top of UI scaling)") → **lane
    B282 `subtitle-scale`** (agy Neon; brief `docs/lanes/briefs/B282-subtitle-scale.md`).
    **Landed 759ffd121** (b8ba093d9; Opus medium review: land with follow-ups, no fixes). Settings › Interface
    "Subtitle size" 50%-200% on top of Interface scale, `--subtitle-scale=N`; one helper
    (`SubtitleScale.MultiplierForPanel`) sizes bare lines (cutscene, field, battle, movie subtitles, speaker
    names, band); framed boxes, choices, blitzball labels and menus keep their size; 100% draws as before.
    Grows upward, clears the battle party panel and Skip FMV; 20/20 tests. Owner check 259. Follow-ups: (a) merging
    B280 `ui-scale-2` gives 2 small text conflicts (OptionsPanel Scale-row callback + Confirm dispatch,
    `UserSettings.Clamp`): keep both, and B280's Confirm(row) must still reset Subtitle size; (b) plateless field
    prompts (examine lines) also scale, by the same bare-line rule.
  - **Small follow-ups** (B277 review, B281 review follow-ups a and c) → **lane B285 `small-followups`** (agy
    Neon). **Landed 785835d10** (7596283d7; Opus medium review: land with follow-ups, 1 fix c34cde063: a pinned row
    lost its grey after Refresh, e.g. after F7). The party picker's HP bar uses B94's rule (orange under 50%,
    red-orange at 25% or less, KO wins); every command-line Settings row greys in `OptionsPanel.Choice`;
    `Interop/README.md` says how to count `ffxu_*` symbols (253). Owner check 260. Nits: Classic bar-track style
    nobody asked for, duplicate Classic USS rules, KO derived twice.
  - **Blitzball auto Tech Copy** (owner request 2026-12-13 22:3x: press Tech Copy for the player so fast play
    doesn't miss chances; the copy can still fail; a small Blitzball section beside AP share) → **lane B283
    `blitz-techcopy`** (Opus high; brief `docs/lanes/briefs/B283-blitz-techcopy.md`). **Landed b25a6206e**
    (02ee7be9b; Opus high review: land with follow-ups, 1 header-comment fix 262430db6; native 580/0/2, EditMode
    3382/0/37, sweep 3/3; owner check 266). No opponent used a technique in any live run: a real copy is unproven.
  - **Audio pauses during loads** (owner message 19:4x): the base game never stops sound for a load. → B279
    `load-audio` (agy Neon). **Landed 798bd7982** (8fb096038; agy Neon review: land, no fixes). The room-load and
    foliage-reveal holds paused the whole mix after 0.25 s; they now hold only the game's updates. Only the Esc menu
    and "Pause while minimized" pause sound (an IL-scanning test enforces it). Load-anywhere out of a battle, scene
    or movie ducks only until the loaded room's map change starts. Pauses from loads 0 in every live run (battle
    ×1/×2 both looks, room change, title reloads, 7 load-anywhere places), 151/151, 2 mutations caught, sweep 3/3.
    Owner check 251. Follow-ups: (a) `LoadingScreen` could clear on `host.GameStopped`; (b) `ResultsLoadFlashTest`
    should wait for foliage reveals over 1 s.

## Owner bug reports 2026-12-13 01:39-02:01 (build 143, triaged 2026-12-13 06:0x)

Seven reports from Thunder Plains; read-only copies in `.scratch/owner-2026-12-13b/reports/`.
- **Hair gaps** (kami01 0139 Kimahri's beard, 0140 his ponytail, 0140_2 Rikku's braid tassels) → **lane B251
  `hair-gaps`** (Opus; brief `docs/lanes/briefs/B251-hair-gaps.md`). Shares hair files with B246.
  **B251 landed 3ebea6f05** (owner check 234; Opus-medium review: land, no fixes). Rikku's 4 braid feathers had no
  pins of their own and were left out of the high-detail hair surface, so each braid ended in a stub; a pin-free card
  touching a taken hair sheet is now taken with it (`HairSurface.AddHungSheets`; census: only c107, 4 cards). Kimahri's
  beard and ponytail gaps were already fixed by B247 (build 144). Follow-up: B246 must apply B251's edit to both of
  its selection loops (`HairSource.cs` and `ApplyHairSurfaces`); the steps are in `.scratch/landed/hair-gaps/REVIEW.md`.
  **Done in B246** (2de672617): both loops carry the edit; census c107 acquired=6 hung=4, worker = sync path.
- **Menu models** (kami04 0142 Rikku's arms and Tidus's sword in the party picker, kami00_a 0147 aeon previews small
  and unposed, plus a "Camera…" debug label over the battle) → **lane B252 `menu-models`** (Opus).
  **Landed e1b214e41** (owner check 238; Opus lane, Opus high review: land with follow-ups, 3 drape fixes). Picker
  gear sits as the game places it: root on the holder's element frame with no turn, rigid parts at their model's base
  element (`ffxu_classic_model_bases`), a skinned weapon that repeats the holder's chain follows it (Rikku's claw),
  cloth-only chains hang and drape over capsules fitted to the body (ribbons behind her, not through her chest).
  Aeon previews play their battle idle, framed on the whole loop. Follow windows keep clear of the camera bar.
  Picker own work 0.74 → 0.86 ms, 0 new GC; 178/178, native 615/0, sweep 3/3. Follow-ups: (a) Tidus's blade leaves
  the screen at 16:9 as the first card (frame cells with gear bounds); (b) `BattleCameraBar.DrawnBound` not reset on
  HUD dispose; (c) `ClassicModelBases` reads the archive on the main thread once per gear stage.
  (b), (c) done in B257 (11f34dc6e). (a) → **lane B260 `picker-framing`** (agy Neon, 2026-12-13 13:43).
  B260 ready bbc292c6a (report 5de288f7f): only cards whose gear crosses the safe edge turn inward (≤72°), middle
  members unchanged; 39/39, sweep 3/3 → Opus-high review `review-picker-framing`.
  **B260 landed 95ee80cb9** (owner check 242; agy Neon lane, Opus-high review: land with follow-ups, 1 fix 416defb0f:
  no outward turn, leftovers go to the card shift; B258 merged, both sides). Off-axis shift, stage aspect 1.24, gear
  hull and idle sampling all needed; inward turn 72°/66°/60° at 4:3/16:9/21:9; first open 2.62 → 2.65 ms, open
  0.881 → 0.888 ms, GPU +0.15 ms (wider cells). Follow-ups: (a) rule for gear that can't fit at 72° (clip or
  shrink); (b) time the framing work done while the picker is shut; (c) tests for the turn search and the screen
  budgets; (d) GPU +0.15 ms (widen edge cells only); (e) live resize with the picker open not run.
- **Weapon flames** (kami00_a 0144 Remastered fire on Auron's sword "kinda look garbage"; B178's follow-up) →
  **lane B253 `weapon-flames`** (Opus).
  **Landed ca3ce3353** (Opus lane, Opus high review in two rounds: land with follow-ups). The four plumes on a long
  blade are now one flame sheet from grip to tip: ragged tongues, yellow base, orange body, red tips, soft ends with no
  quad edge or white puff (near-white hilt pixels 346 → 9). The sheet is clipped to the weapon as drawn this frame (it
  stuck out up to 1.06 of the limit; now 0.19), and a sheet that missed a frame restarts its trail. Compact gear keeps
  its plume; Classic is unchanged. Cost flat (GPU on−off +0.01 ms), sweep 3/3 exact. Follow-ups: F7 mid-battle and
  leaving/re-entering a battle checked in code only; red tips look pink over open sky (additive, as the campfires);
  no enemy with a burning weapon checked.
- **Sphere save loads at the area's start** (kami03 0201, save 242/246) → **lane B254 `sphere-load`** (Opus).
  **Landed c0c4400dd** (Opus lane, Opus medium review: land with follow-ups, 3 fixes). The save now keeps the
  sphere's return point (record +0xb8/+0xba) only when a script wrote it since the last map entry, caught at
  `TkBackupEventJump` (the script VM runs 0x016f in Rust and never used the table hook); otherwise it uses the
  entrance the party came in by. Live on devsave 53: sphere save, Esc load and title load all at entrance 3.
  Follow-ups: (a) a quick save made after the sphere's script ran, before the next map entry, still loads at the
  sphere, as the game's own record does; (b) non-sphere 0x016f calls with entrance 0 (luca0100, lchb0201/0601/1300,
  bvyt1200, bsil0000 w0) make a later quick save load at entrance 0, not checked live; (c) upstream: other table hooks
  on script natives that ffx-script runs in Rust are skipped the same way; census the `table.chain` sites.
  (c) → **lane B255 `hook-census`** (agy Gemini 4 Neon, 2026-12-13 10:1x; brief `docs/lanes/briefs/B255-hook-census.md`).
  **B255 landed 3ef4ac5b5** (owner check 239; agy Neon lane, Opus high review: land with follow-ups, 3 fixes). Census
  of 129 hooked addresses: 121 reached through the table, 7 partly, 1 dead. Fixed: pickups now hook
  `TOOpenWindowAndMessage` (the VM runs Native_MsgOpen in Rust; test dispatches through the VM), msg_skip also chains
  `TOIsMessageStatus3Pressed`, atel_shadow chains three direct callers, load_stalls counts direct Ch_ReadSync, the dead
  CDfileSize_CD chain is gone. `--hook-census` counts every hook's fires (0 cost off); live: save, chest, battle end
  and FMV hooks all fire. Native 636/0/4, sweep 3/3. Follow-ups: (a) atel_shadow misses decodes in AtelInitBasicWork
  (0x0086cb00) and AtelExecReturn/2 (0x00869350), shadow coverage only; (b) record the msg-skip self-test's working
  args (devsave 27, `--msg-skip-warp=77,0`, worker 12); (c) `env::args()` boot panic on non-UTF-8 args in
  msg_skip.rs:139 and message_text.rs:194 (use `args_os`); (d) upstream decision in
  `docs/upstream/ffx-rust-hook-table-bypass.md` (owner).
  (b), (c) with B246 (d, f) and B252 (b, c) → **lane B257 `small-followups`** (agy Neon, 2026-12-13 11:54; brief
  `docs/lanes/briefs/B257-small-followups.md`).
  (a) with B254 (b) → **lane B264 `shadow-entrance`** (agy Neon, 2026-12-13 16:1x; brief
  `docs/lanes/briefs/B264-shadow-entrance.md`).
  **LANDED 938479bb9** (lane ec99b8ec1; Opus high review: land with follow-ups, 1 fix 443af63a9: a byte-for-byte
  test of the copied `atel_init_basic_work`/`atel_exec_return` against the ports they replace; native 642/0/4,
  lockstep 1,335,911 checks / 0 mismatches, sweep 3/3). Follow-ups: (a) the copies can drift from upstream; the new
  test guards the paths it covers; (b) a live luca0100 entrance-0 run, after `--map-jump` from devsave 7 is fixed
  (refused "game is paused"; with `--no-load-hold` the room never moved); (c) the 11 worker diffs on
  `ctrl[2].worker[72]` from the lane's rlf run are still open (not this lane's); (d) nit: census table rows over 120
  chars. No owner check (shadow harness only).
  **B257 landed 11f34dc6e** (agy Neon lane, Opus medium review: land with follow-ups, 2 fixes f364bb53d). No
  `env::args()` left in native (pure `OsStr` parsers, tests); the camera bar's bound resets on HUD dispose and is
  republished on uncover; the picker reads model bases on a worker with a per-model cache (14 reads / 2.0 ms on the
  main thread → 0; failed reads not cached); a failed hair job retries once, then plain; dead hair code removed;
  msg-skip self-test args in dev-tools.md. Native 639/0/4, 87/87, sweep 3/3. Small notes only: the bases cache
  clears whole at 256; ffx-import rejects a non-UTF-8 subcommand with an error.
- `ffxu-sphere-grid.uss:132` `align-items: baseline` (B250) is not a USS value: Unity warns on import and ignores it.
  Use `flex-end` or `center` (seen in release 149's log).
  With B256 follow-ups (a)-(c) → **lane B259 `grid-tidy`** (agy Neon, 2026-12-13 13:09).
  **B259 landed baa2722a2** (agy Neon lane, Opus medium review: land with follow-ups, 1 fix 3c287b2cd canary).
  7 unsupported USS values in 5 files fixed (screens compared before/after: same); `UssStyleSheetTests` fails on any
  import warning; grid docks floor at 160 px; `SyncDockLayout` simplified; the explore self-test no longer walks to a
  parked party slot (devsave 109 PASS). Follow-up: the rename rows (`.char-rename-row-left`) were not seen live.
  Rename rows + B250 (e) glyph scan → **lane B263 `ui-leftovers`** (agy Neon, 2026-12-13 16:1x).
  **B263 landed 994a0fc20** (agy Neon lane, Opus medium review: land with follow-ups, 1 fix e423dcdf7: start
  language picked once, not every frame). Rename rows seen live: subtitle on the name's baseline at 16:9 and 4:3,
  `flex-end` kept. Glyph scan covers shipped Lua UI and C# strings (mutations caught); first opens no longer grow
  the atlas (Items GC 3.11 → 0.30 MB, Abilities 2.95 → 0.14 MB). Self-tests `--selftest-char-rename` and
  `--selftest-glyph-warmup` now fail on what they check. Follow-up (a): the per-language boot glyphs cost
  0.67-1.0 ms (de/sp at the 1 ms limit; whole boot warm-up ~4.9 ms): spread them over `_warmStep`.
  (a) + B262 (a), (b), (d) → **lane B269 `small-followups`** (agy Neon, 2026-12-13 17:0x).
  B269 `small-followups` **landed** da84725b2 (lane 555153074; agy Neon lane, Opus-medium review: land with
  follow-ups, fix e35512a1c: a menu opened before the slices finish flushes the rest at once, self-test
  `--glyph-early-open`; docs 2165fb7dd). Boot glyphs in 17 slices of 0.27-0.70 ms; an early open flushes 34 glyphs
  in 4.94 ms, then +0 chars. ActorFadeDepth test drives the shipped path (mutation caught). Far flies 57.2° vs the
  cards' 55.5° (B262's measure). EditMode 130/0/2, sweep 3/3. Follow-ups: (a) Spanish not rerun live after the
  fix; (b) Mono step 1 still ~3 ms of JIT (IL2CPP not measured).
- B258 `detail-load` ready 7d4d093e5 (garment worker + no-change cache, hair arrays dropped after upload, shared
  `StageDetailSync`; heap −11 to −17 MB) → Opus-high review.
  **B258 landed a46b35712** (owner check 241; agy Neon lane, Opus-high review: land with follow-ups, 2 fixes
  ead516a13/8f5c0b273). An F7 that keeps the variant no longer leaves every stage syncing each frame (stamp on the
  early return); the garment no-change cache key includes the drape. Load GC flat vs 151; picker first open
  29.9-38.6 vs 32.5-39.4 ms; 331/331, look-switch 36/0 bad, sweep 3/3. Follow-ups: (a) whole-load upload sum
  ~3 ms higher (noise?); (b) synthetic red test for the drape key; (c) `PlayerLayoutCensus…` sometimes
  Inconclusive.

## Owner bug reports 2026-12-10/11 (build 126, triaged 2026-12-13)

Sixteen reports from 2026-12-10 13:51 to 2026-12-11 00:19 were missed by triage until 2026-12-13. Read-only copies in
`.scratch/owner-2026-12-13/reports/`.
- `mihn00_a_2` (20:02 on 12-09): the owner's own follow-up to the 20:02 battle-fire report; done by B178 (2a69d7f8).
- **Thunder Plains** (kami00 0004/0006 colour-bar flashes, kami00_a 0003 lightning minigame keeps the player's speed,
  kami00 2356 dodge counter under the minimap, kami00_a 2354 Auron's Guard targets, kami00_a 2357 HP label off-screen,
  kami01 0019 multi-part messages run together) → **lane B248 `thunder-plains`** (glm-5.4; brief
  `docs/lanes/briefs/B248-thunder-plains.md`).
  **B248 landed 76d10cf34** (owner checks 230-232; Opus-high review: land with follow-ups, 8 review commits).
  - Colour bars: the kami00 mist sheets grew mid-update and the capture held slots with stale UVs and colours.
    Three fixes: |UV| ≥ 64 not drawn; `GrowthHold` (grown draws wait an update); `EffectBlend.Withhold`.
    Census bar frames went from 3-15 to 0 in 2 runs.
  - Dodge counter: read through the event's variable table (save script area +0x210..0x214); the mod gets a
    `lightning` event (mod API 9), so 0 B a frame.
  - Guard self-only is the game's own kernel rule (target flag 0x8d).
  Follow-ups:
  - (a) always-1x draws bypass the hold;
  - (b) a D0FD58 UV of 128.58 is dropped by the 64 limit;
  - (c) kami0100's counter is not run live;
  - (d) the Agency counter's own paging is not seen live;
  - (e) the lightning dodge is not run live;
  - (f) the place-name pill showed Japanese (雷平原・南部) in the review's English run: check the language source.
  (a), (b) → **lane B261 `effect-hold`** (agy Neon, 2026-12-13 15:0x; brief `docs/lanes/briefs/B261-effect-hold.md`).
  **B261 landed 9848f6c60** (agy Neon lane, Opus-high review: land with follow-ups, no code fixes). `GrowthHold`
  is stamped once per capture and every drawing path (Build, AtOne, falls, fire screen, pyrefly cards, 2D overlay)
  reads `VisibleVertices`; held slots never blend. The UV limit now applies only to textured draws: 20.2 M textured
  vertices all under 4, so 64 stays; untextured UVs are never read. Tests: 237/233/0/4, 2/2 mutations caught;
  kami00 `--fx-verify` 0/360, Garuda ×1/×2 PASS, sweep 3/3. Follow-ups:
  - (a) measurement readers (FireDetector, WeaponFireTracker, ScreenFadeView, FallingWaterPlace, FieldPyreflies,
    FireRuntime) still read whole `Vertices`; move them to `VisibleVertices`;
  - (b) REPORT says 21 scenes, `uv_census.json` holds 15 rooms / 3,850 captures (saved in `.scratch/landed/`);
  - (c) re-bench fx.build-all on kami00 with `--exclusive`, per-probe rows saved (0.557 → 0.541 ms unsaved);
  - (d) a stuck x-boss wrapper held `~/.ffxu-mp-hold.lock` (lead stopped it); xleft.sh could take it with a timeout;
  - (e) RoomAnimTest should say "taken by falling-water" when Remastered falls own the always-1x draws.
  (a), (c), (e) → **lane B267 `effect-readers`** (agy Neon, 2026-12-13 16:5x; brief
  `docs/lanes/briefs/B267-effect-readers.md`).
  **LANDED a46a51c70** (lane f00474d9b; agy Neon lane, Opus medium review: land with follow-ups). Follow-ups:
  (a) the report doesn't cite the bench delta for the shared readers; (b) `IsUnderwaterOverlay` has an unreachable
  `visible == 0` check; (c) optional held-tail tests for `WeaponFireTracker` and the probes. No owner check (no
  visible change).
- **Farplane** (ikai06 2328 pyrefly inside Chappu + ghosts show inner geometry, ikai06 2330 far pyreflies too bright,
  ikai01 2338 Jyscal missing + no boundary effect) → **lane B249 `farplane-look`** (glm-5.4; brief
  `docs/lanes/briefs/B249-farplane-look.md`).
  **B249 landed dd52ad0e9** (owner check 233). glm-5.4 stopped blocked; Opus-high took the lane over and finished
  it (land with follow-ups).
  - Glint groups are no longer averaged into a jittering fly: `PyreflyCardTracker` refuses heads spread more than
    0.05 of the widest head.
  - Ghosts get a half-res fade-depth pre-pass (Remastered only, +0.04 ms GPU).
  - Far placed flies follow their card size.
  - Jyscal and the boundary were hidden by blended map layers writing clear texels into depth (`_TexCut` from
    `_LayerCut`).
  Follow-ups:
  - (a) dark specks on faded silhouettes (half-res depth);
  - (b) census the 0.05 head-spread rule in other pyrefly rooms;
  - (c) far-fly hue slightly cool;
  - (d) the ffx-rust scene-maps doc says blended layers write no depth: fix it upstream.
  (a)-(c) → **lane B262 `farplane-polish`** (agy Neon, 2026-12-13 16:0x; brief
  `docs/lanes/briefs/B262-farplane-polish.md`).
  B262 **landed c98c9eabb** (head 7677cd1af; Opus-medium review: land with follow-ups, 1 fix: the census calls
  the tracker's own quad reader). Full-res fade depth for every faded actor (+0.01 ms GPU); far-fly warmth in
  `C.y` (Remastered 40° vs the game's 38°). Follow-ups:
  - (a) test `ActorFadeDepth.Prepare`'s real sizing, not only the helpers;
  - (b) warmth starts at 20 px, the fade at 13 px: align them or say why;
  - (c) the hue match rests on 4 flies at one place: measure a second room or camera;
  - (d) dev-tools.md: `--farplane-cam` takes a from-point and a look-at point, not euler angles.
- **Menus and text** (guad01 1351 sphere-grid stats, guad01 1353 stale "empty node" hover, guad00 2347 party list
  table, kami00 2351 world-map text/map offset, ikai06 2335 subtitle speaker names with styles) → **lane B250
  `menu-polish`** (gpt-sol; brief `docs/lanes/briefs/B250-menu-polish.md`).
  **B250 landed 05eea5e71** (owner checks 228-229; Opus-high review: land with follow-ups, 7 fix commits).
  Grid stats row + exact hover key; Triangle party table (first-open spike from an unwarmed "—" fixed, 23 vs 26 ms
  base; `UiWarmGlyphsTests` scans UI sources, 9 more glyphs warmed, 12 fallback-font symbols drawn once at boot);
  subtitle speaker styles (run flag `--subtitle-name-style`). World map: place names are type-1 TO windows; FFXU
  stretched x over the 16:9 painting and clamped x ≥ 8. Now the game's `TOWideWindowX` box (hs = H/416, 32/12
  padding) inside the painting rect, for every borderless label; test fails on the old transform. Sweep 3/3.
  Follow-ups: (a) 4:3 "[V] status" hint overlaps the grid stats row; (b) grid stats are base, not equipment;
  (c) Luca/Besaid still 33/46 px left of their stops, text ~16 px low: compare with a real kami0000 capture;
  (d) a few MessageView.cs lines over 120 chars; (e) glyph scan misses Lua mod UI and run-time decoded text.
  (a), (b), (d) and B248's (f) place-name pill language → **lane B256 `ui-followups`** (agy Neon, 2026-12-13 11:1x).
  **B256 landed a79e4ee53** (owner check 240; agy Neon lane, Opus medium review: land with follow-ups, no fixes).
  A missing `Language=` in GameSetting.ini now gets FFXU's language (setup choice, else en), so the game and FFXU
  agree; the grid docks sit in a flex column below the stats row at every aspect from frame 0; grid stats were
  already equipment-adjusted (tests added); MessageView.cs wrapped to 120. 178/178, sweep 3/3. Follow-ups: (a) the
  docks lost their 160 px minimum height (very short windows); (b) dead fallback branch in `SyncDockLayout`;
  (c) the default "explore" grid self-test stalled walking to an NPC on devsave 109 (likely older).
- B247 follow-up (a) garment load cost and B246 (b) kept arrays, (c) stages without `SyncDetailMeshes` → **lane B258
  `detail-load`** (agy Neon, 2026-12-13 12:18; brief `docs/lanes/briefs/B258-detail-load.md`).
- Cold hair prep and Yuna's dress / Kimahri's loincloth (B245 follow-ups a, d) → **lanes B246 `hair-cold-prep`** and
  **B247 `garment-pins`** (glm-5.4).
  **B246 landed 2de672617** (owner check 237; Opus-high review: land with follow-ups, 7 fix commits). Hair is
  prepared on a worker (one job a variant, cache of eight, plain-then-swap); worst main-thread hair frame on devsave
  52 (x-left) from 35-545 ms (`--hair-sync`) to 1.0-4.7 ms, rare 6.7-9.4 ms with a collection inside; review fixed
  pre-empted/pruned jobs, per-frame re-applies (483 → 23) and cloth on plain meshes (BAD CLOTH); 246/246, sweep 3/3,
  prepared 0 B GC. Follow-ups: (a) rare 5-9 ms first frames (mesh reads through MeshData, casting rule from the
  job's marks, first sheet build); (b) prepared variants keep full arrays; (c) party picker / loading / spoils
  stages never sync detail meshes; (d) a worker exception caches plain for the session; (e) `Build` cancels once;
  (f) dead code + hot-path instrumentation; (g) player-run scripts should sync or check the player sha.
  **B247 landed 3e80a48d0** (owner check 227; Opus-high review: land with follow-ups, no fixes). Free garment
  vertices hang from their pins (`GarmentSkin.Hang`, 914 → 0 deeper than their pin); pinned HD skirt vertices hold
  their skin. Walking clips: Kimahri's loincloth hangs from the sash, Yuna/Lulu/Auron swing as before; Classic
  within run noise; sweep 3/3; per frame flat, 0 B GC. Follow-ups: (a) load cost 45.6 ms for the party (up to
  14.5 ms cold) on the main thread → move to `PrepareInstanceMeshesAsync` or cache "nothing to change"; (b) HD
  skirt seam opens to 0.62, loincloth split edge stretches 2.76; (c) `--pose-closeup` under Classic films the room;
  (d) no field close-up of c103.

## Owner bug reports 2026-12-10 afternoon (builds 119/121)

Read-only copies in `.scratch/owner-2026-12-10/reports/` (guad06, 14:02-14:11) and `farplane/Player.log`.
- **The Farplane entrance stops the game** (ikai01, story 1132): unported `0x00638f50`, a `mov ecx,[g_PhyreScene];
  jmp` thunk to the ported `PhyreScene_resetMapObjects_0065f0e0`, called from `YnMapChain_clearBit0_0091a200`
  (native 0x802d). Its twin `0x00638f80` (link) is missing too. After the stop, Insert/F10/Room graph/save/pause are
  dead or stuck. → **lane B220 `farplane-stop`** (agy Neon; brief `docs/lanes/briefs/B220-farplane-stop.md`):
  the thunks, a census of every unregistered call target, and a "the game stopped" screen that always recovers.
  **Landed 71da58cb** (owner check 208; glm-5.4 high review: land with follow-ups, 4 fixes: a relaunch no longer
  inherits `--stop-game-at`, Return to title names the game folder, census asserts 0 stubs and lists the 60
  missing, docs; farplane self-test on save 210 PASS, sweep 3/3 exact, EditMode 104/104). Follow-ups: a host reset
  seam in ffx-rust instead of a relaunch, a latch against two relaunches in one frame, the census helper list, F7
  in the stop self-test.
- **Cutscene parts in guad06 run at ~3 fps in First-person camera mode** (1405, 1405_2, 1406): opening the bug
  report (which pauses) fixes it; leaving First person fixes it. → **lane B221 `fp-cutscene-lag`** (glm-5.4;
  brief `docs/lanes/briefs/B221-fp-cutscene-lag.md`).
  **Landed aaa55d2c** (B221, owner check 211; Sonnet-medium review: land with follow-ups, 1 fix 24e85fd1: the own
  camera's frustum cull waits for a frame it drew, none on a cut). Not reproduced: at both 14:05 reports the game's
  camera drew (First person gave way: "no leader"); the hall's one door is closed by the story from Q-68; the hall
  event at x2 held 60 updates/s on x-boss in every camera (x-left 40-46 in all cameras: the game loop). Changed:
  own cameras pose only game-culled characters inside their frustum (+ the leader): First +1.0-1.1 → +0.03-0.31
  ms over Game on the first talk scene. New `--selftest-camera-cutscene`, `--camera=`, `--camera-lock`,
  `--own-camera-shows-all` (A/B). Camera EditMode 132/132, sweep 3/3, ops-cameras quick PASS. Follow-ups: (a) one
  x1 run of the hall event through the proposal scene and the FMV at 3440x1440 in the three cameras; (b) frame
  times in the bug report's snapshot; (c) size-aware padding for big bodies (35 units may pop at the very edge);
  (d) a live fast-turn First person pop-in look (picture for the lead).
  (b), (c) → **lane B231 `report-frames`** (agy Gemini 4 Neon; brief `docs/lanes/briefs/B231-report-frames.md`).
  **Landed 39a8a43fe** (B231, lane dd5a71706; agy Neon lane + agy Neon review: land, 3 fixes: padded box never
  under the old 35-unit box, bounds registry cleared on unload/room/look, minimized frames kept out of the ring).
  Bug report `## Frame times` (last ~10 s: main work minus waits, render, GPU, gap; mean/p95/p99/worst) + full
  `== FrameTimes ==` in snapshot.txt; zero per-frame allocation; key frame 3.30 → 2.66-3.21 ms. Own cameras pad by
  each model's bind-pose bounds (54 monsters, 5 aeons exceeded 35 u). 226/226, sweep 3/3. Owner check 219.
  Follow-up: GPU time may read `unavailable` on OpenGL (frame timing stats off).
  This + B221 (a) → **lane B237 `gl-frame-times`** (agy Gemini 4 Neon; brief
  `docs/lanes/briefs/B237-gl-frame-times.md`).
  **Landed 7480ffa3e** (B237, lane 15cfcc091; agy Neon lane + glm-5.4 medium review: land with follow-ups, 8 fixes:
  GPU label names Linux OpenGL only, camera rule judges p95 too, talk-all skips objects, dead `Sample()` fallback
  gone, no-save bug report fails after 120 s). No Unity GPU timer on Linux OpenGLCore (frame timing stats on gives 0
  samples; +0.017 ms main on Vulkan), so it stays off and reports read `unavailable (...)`. Hall ×1 at 1861×1024
  (x-left's largest window), through the proposal scene and FMV: Third +0.86, First +0.10 ms p95 vs Game; Free
  −3.80 (holds the game, not like for like). FMV at 29.97. 185/185. Owner check 222.
  Follow-ups: B231's same dead fallback (`BugReports.cs:1198-1204`); B221's per-frame `CaptureFrameTimings()`
  (`CameraCutsceneSelfTest.cs:1013`); hall not rerun with the fixed talk-all (Third p95 +0.86, near the 1 ms
  limit); Free has no like-for-like check; 3440×1440 needs a bigger desktop than x-left's.
  Dead fallbacks + hall rerun → **lane B239 `timing-leftovers`** (glm-5.4; brief
  `docs/lanes/briefs/B239-timing-leftovers.md`).
  **Landed ef204b69f** (B239, lane c89c5aba5; glm-5.4 lane + glm-5.4 medium review: land with follow-ups, 1 report
  fix). 30 dead `FrameTimingManager` captures out of 28 self-test and bench files; the two live uses kept with their
  reason (Vulkan: same counter as the recorders, GPU mean 1.125 ms both; OpenGLCore: no GPU time either way).
  talk-all: no Confirm while the player has the control, a cut-short walk is no talk (2 EditMode tests, 187/187).
  Hall rerun **not done**: 6 runs never reached the proposal scene or the FMV; B237's numbers stay the latest.
  → **lane B240 `hall-talk-all`** (brief `docs/lanes/briefs/B240-hall-talk-all.md`): talk-all never walks to c005
  (its "started scene" is another character's); log each walk, Confirm only on arrival, reach c005 from beside
  c006, then the Third/First table. Evidence: `.scratch/landed/timing-leftovers/REPORT.md` §4.
  **Landed af8cada5a** (B240, lane 3af34a7f8; glm-5.4 lane + glm-5.4 medium review: land with follow-ups, 2 fix
  commits: a stuck room given up, a stick walk's arrival without a walk mesh, a spent stone after a cut walk; a room
  given up starts over in another event part). talk-all logs each walk and talks on arrival; all hall runs reach
  the proposal scene and `PRO_us`. Hall ×1, 1861×1024, x-left: **First passes** (+0.93 mean, +0.73 p95 over Game);
  **Third fails on the mean only** (+1.48 mean, +0.64 p95). Cause measured: the C# cloth (B194) ticks the people the
  own camera shows and the game camera hides, 55 surfaces / 2,521 vertices under Third vs 34 / 1,570 under First,
  about 0.1 ms + 18-20 µs a surface (job 11, pose 4, writes 5 µs). `ClothView` gains split stamps (off = a few
  clock reads). Evidence: `.scratch/landed/hall-talk-all/REPORT.md` (BACKLOG-ready) and `REVIEW.md`.
  Follow-ups: (a) **cloth cost under own cameras**, in `ClothView.StepFallbacks` (`ClothFallbackJob.Run`,
  `ClothFallback.PoseNow`, `ClothFallback.Write`): fewer iterations or a half-rate step far from the camera, bone
  matrices once a character, texels written in the job; (b) **the walker**: a path corner within `AvoidRadius` (9.5)
  of a standing non-target character is never reached and `Stuck` never fires; (c) talk-all: a control gap ends a
  round and round 2 re-walks talked-to people, FindPath per pick is O(people²), a stick walk under 1 s retried each
  window; (d) release players read zero render counters; (e) Free camera and 3440×1440 still unmeasured.
  (a) → **lane B241 `cloth-own-cameras`** (glm-5.4; brief `docs/lanes/briefs/B241-cloth-own-cameras.md`).
  Post-land: compile ok, EditMode `Camera|BoxHold|Cloth|ClickToMove` POSTLAND OK.
  **Landed 15fe9582f** (B241, lane 6efb60fa1; glm-5.4 lane + glm-5.4 high review: land with follow-ups, 7 review
  commits). Bone matrices read once per skeleton, the Burst job writes the texels, the step is scheduled before
  the effects' work and completed after it, and a far rule (under 80 px: every other step, held frames kept to the
  step's constraints). Hall Third +1.10 ms mean over Game (aim 1 ms, missed by 0.10; p95 +0.71; before +1.70/+1.18);
  cloth tick 1.49 → 0.95 ms; kino07 x1 accuracy 0.70 (before 0.67). Review fixes: held frames drew stretched cloth
  (Third orbit 4.08 → 1.53), every full step was counted as a start (slip and pin checks were blind), a teleport on
  a held frame drawn a frame late, a bone frame shared over different skeletons, a freed in-flight step. Owner
  check 223. Evidence: `.scratch/landed/cloth-own-cameras/` (REPORT.md, REVIEW.md).
  Follow-ups: (f) **the far rule saves nothing measured** (0.00 ± 0.01 ms; never fires in the hall): keep it on, or
  off (`--no-cloth-far`) until a scene shows a gain; (g) **the cloth list is rebuilt every game update** (`Tick`
  outside `StepFallbacks`, native `ClothInto` + the actor-by-binding loop, about 0.4 ms in the hall, unstamped):
  stamp it, then rebuild on change; (h) a surface's state lives in job memory (pack + copy back, about 0.2 ms in the
  hall); (i) the self-test's x2/x4 accuracy windows vary run to run (x4 0.58-0.76); (j) rerun the hall's Third and
  First table on the landed build, with a First "before".
  Post-land: compile ok, EditMode `Cloth|Camera|BoxHold|HdSleeves` 208/206/0/2, POSTLAND OK.
  (g) + (j) → **lane B242 `cloth-list`** (glm-5.4; brief `docs/lanes/briefs/B242-cloth-list.md`).
  **Landed 92fbf5c32** (B242, lane 976d66cea; glm-5.4 lane + glm-5.4 high review: land with follow-ups, 3 fix
  commits). The cloth list is kept over plain game updates and built again only on a change (actor key, camera, F7,
  cut, room, late frame, segment layout, a surface taken over); the texels refill on a kept update. Hall list cost
  Game 0.34 → 0.18 ms, Third 0.38 → 0.21 (built again in 1-2 % of frames); kino07 449/449 rebuilds → 0 (review fix:
  HD hair groups were keyed without their group). Review fixes also: unmatched count and a forced surface's
  measure on kept updates, the stamps, a rebuild-reason counter. Third minus Game unchanged (+1.20 on the review's
  run; p95 +0.62): the list costs the same under both cameras. 232 tests (230 passed, 2 skipped), look within
  spread, sweep 3/3 exact. No owner check. Evidence: `.scratch/landed/cloth-list/` (REPORT.md, REVIEW.md).
  Follow-ups: (k) **Third within 1 ms needs the C# cloth step cheaper**: 0.58 ms a frame under Third (pack
  0.13-0.17 and copy back 0.05-0.07 → state in job memory; pose 0.18 → into the job); (l) kino07: HD hair group
  texels 0.40-0.43 ms a list frame (five characters) written again every update; (m) First not rerun after the
  review (lane: +0.77 → +0.59, within).
  Post-land: compile ok, EditMode `Cloth|Camera|BoxHold|HdSleeves` 232/230/0/2, POSTLAND OK.
  (k) → **lane B243 `cloth-job-state`** (glm-5.4; brief `docs/lanes/briefs/B243-cloth-job-state.md`).
  **Landed a8d536de9** (B243, lane 3655e4844; glm-5.4 high review: land with follow-ups, 3 fixes 39f6af031 a block
  given back once on a room change mid-step / a rebuilt surface frees its old block / no zero-length ranges,
  01c597d05 the pose test blends two bones, 3655e4844 docs: `Dispose`, not a disable, frees the memory). C# cloth
  state in persistent native arenas the job reads and writes in place; the pose skinned in the Burst job. Hall
  Third minus Game +1.30 → **+0.80 / +0.91 ms: within 1 ms** (p95 +0.55 / +0.34); First +0.30 → +0.43. Cloth step
  0.85 → 0.60 ms (pack 0.14 → 0.01, copy back 0.06 → 0); kino07 tick 0.368 → 0.325, 0 B GC. Look within B241/B242
  spread; 244 tests (242/0/2), no leak lines; sweep 3/3 exact. Owner check 224. Evidence:
  `.scratch/landed/cloth-job-state/`. Follow-ups: (n) a surface whose skin stays bad takes and gives back a block
  every frame; (o) `Prepare` keeps a state's bones while the mesh is the same (a swapped `bones` array with the same
  mesh is untested); (p) the hall margin is 0.09 ms in run 2: a lane adding Third-camera main-thread work measures
  the hall.
  Post-land: compile ok, EditMode `Cloth|Camera|BoxHold|HdSleeves` 244/242/0/2, POSTLAND OK.
  (b)-(d) → **lane B244 `selftest-walker`** (glm-5.4; brief `docs/lanes/briefs/B244-selftest-walker.md`).
  **Landed 548b2421a** (B244, lane ff5950284; glm-5.4 lane + glm-5.4 high review: land with follow-ups, 1 fix
  6da22cc78). The walker: a corner a standing character keeps the leader from is passed once the leader has settled
  (1.1 s without moving or closing on it; the lane's "at once" rule cut corners: 75 of 723 modelled walks lost),
  and `Stuck` also fires after 3.3 s without closing on the waypoint. Model sweep: 0 walks lost, 416 rescued (each
  about 1.1 s slower). talk-all keeps who was talked to across rounds, asks each path once a place (dropped on a
  room stamp change or a 0.5-unit move), and counts a short stick walk that did not arrive as failed. Release
  players read 3 of 4 render counters (Total Batches Count shows n/a). Hall run reached the FMV, longest walk
  2.1 s (was 15 s), no re-walks; neither new walker rule fired live (kept corners 0): model + EditMode only.
  173/173, sweep 3/3 exact. Owner check 225. Evidence: `.scratch/landed/selftest-walker/`.
  Follow-ups: (q) **`ClickToMoveSelfTest` fails its idle-allocation gate** (stage 0) on the base player as well
  (base 32944/48 bytes, lane 18576/640/17536, fixed 1760): the gate measures idle-second noise and stops the
  self-test before any walk stage; with it bypassed all 5 walk stages pass in bsil00; (r) report imprecisions
  (61 not 122 counter lines; c003 re-walked as a stone).
- **Black screen after the Seymour FMV showing Zanarkand** (guad06, 1408); the Skip FMV button is still shown. The
  window lost focus twice during the movie. → **lane B223 `movie-black`** (glm-5.4; brief
  `docs/lanes/briefs/B223-movie-black.md`).
  **Landed cd9425ff** (B223, owner check 214; glm-5.4 high review: land with follow-ups, 5 fixes: decoder restart
  re-prepares the right file, give-up no longer latches "failed", a lost picture is watched again, view fields set
  on the main thread, close line right after a skip; 4 new tests, EditMode 208/208, sweep 3/3). Found: the game
  played PRO_us to its end while FFXU's picture never came; FFXU now watches for a missing picture, asks again,
  restarts the decoder and ends the movie after 10 running seconds without one. Follow-ups:
  (a) an unskippable movie with no picture stays black with sound until then;
  (b) a stock import slower than 10 running seconds ends the movie;
  (c) a decoder that stalls after its first frame is not watched;
  (d) the owner's cause (thread-pool starvation) was not reproduced: the owner's next PRO_us report is the proof;
  (e) the re-ask doubles a slow read; (f) StockParts is unused.
  → **lane B226 `movie-watch`** (glm-5.4; brief `docs/lanes/briefs/B226-movie-watch.md`): (a)-(f).
  **Landed 19407679e** (B226, owner check 216; glm-5.4 high review: land with follow-ups, 4 fixes: a cancel set
  before a watched read began is kept, the stopped view's restart quits through `MovieView.Quit`, the quit logs its
  way and the check quits through the pause menu, a seek that never lands quits 0.25 s after the stop). (a) a dark
  card with the movie's name, or its latest frame; (b)/(e) slow told from lost by read progress, never two reads;
  (c) stall watch, N = 2 s; (d) not reproduced, import has its own thread; (f) removed. Found: Unity 6000.3.29f1
  spins forever in its exit path when the player quits with a VideoPlayer seek in flight (probe: main thread in a
  lock-free pop loop, 282 M turns in 44 s); `MovieView.Quit` waits for the seek (≤1 s). 27/27 quits ended, 241/241,
  8 fault runs, sweep 3/3. Follow-ups: (g) window close, signals and ~140 self-test exits still quit raw (no
  `Application.wantsToQuit` hook; a live window-close check over a movie first); (h) a seek over 1 s on a slow box;
  (i) run ffx-import's game-gated tests with the game in lane checks (`tools/native.sh test` skips that crate);
  (j) a native read stuck inside one 64 KiB block holds the watch; (k) the unwatched `ffxu_import_movie` is not
  registered with the watched reads; (l) black window or only black capture while the thread pool is filled.
  (g), (h), (k) → **lane B229 `movie-quit`** (glm-5.4; brief `docs/lanes/briefs/B229-movie-quit.md`).
  **Landed 894672da9** (B229, owner check 220; glm-5.4 high review: land with follow-ups, 4 fixes: a panicking
  read frees its file, a stop waits for any unlanded seek, own-quit pass-through cleared, every FAIL verdict
  spelling keeps a self-test's exit code). Quitting over a movie: the first ask is refused, the movie stops and
  the player quits within 3.35 s; close over a movie 3/3 gone in 0.87-0.99 s; native 542/0/4, EditMode 256/256,
  sweep 3/3. Follow-ups: the unwatched native read wait has no timeout or cancel; IL2CPP player and a minimized
  window close not run; a raw `Quit(1)` with no verdict line and the stall watchdog's exit still lose the code.
  IL2CPP player + minimized-window close → **lane B238 `il2cpp-quit`** (glm-5.4; brief
  `docs/lanes/briefs/B238-il2cpp-quit.md`).
  **Landed b1bf79f28** (B238, lane 86c8293f9; glm-5.4 lane + Sonnet-medium review: land, no fixes; docs only).
  IL2CPP: an outside close over a movie ends in 0.95-1.29 s (Mono 0.96-0.98), `SelfTestExit.Quit(1)` keeps 1,
  pass/fail self-tests 0/1; `AskedThrough()` reads the same frames and only labels the line. Minimized close: no
  hang, 1.06-2.06 s on x-left (Unity's shutdown waits on X for a minimized window; FFXU's part ends by 0.31 s).
  Not run: a minimized Vulkan (Wayland) window, which no X11 tool can minimize. No owner check.
  Unwatched wait + B226 (j) → **lane B234 `movie-read-wait`** (agy Gemini 4 Neon; brief
  `docs/lanes/briefs/B234-movie-read-wait.md`).
  **Landed 329276df4 (B234; agy Neon lane + agy Neon review: land, no fixes).** An unwatched movie read asking for a file
  another read holds now gives up after 30 s (`UNWATCHED_MOVIE_WAIT`; the slowest whole read, 618 MiB cold, is
  ~20 s) with "timed out waiting for another read"; the C# caller logs and marks the movie failed. No native quit
  signal exists to cut it short (B229's quit is all C#). (j) closed by evidence: no lock inside a block, only a
  kernel D-state read can stall there, and the movie watch already sees progress stop. 3 thread tests, 20/20 runs.
  (l) → **lane B235 `pool-black`** (agy Gemini 4 Neon; brief `docs/lanes/briefs/B235-pool-black.md`).
  **Landed 54aee4e6a (B235; agy Neon lane + agy Neon high review: land, 2 fixes: FrameWorkers no longer
  completes a running job on cancel and shuts down on domain unload; xleft.sh trap waits for the player, x11-grab
  guards).** The window itself was black, not only the capture: room loads queued behind the filled .NET pool
  (15 s hold timeout) and the boot curtain covered the movie. Frame and reveal work now runs on `FrameWorkers`
  (2-4 own threads, 12 call sites), the curtain and loading screen yield to a showing movie; pool runs show the
  movie at +1 s, room read 0.24 s filled / 0.28 s plain; full EditMode 2978/0/19, sweep 3/3. New: `xleft.sh shot`
  grabs a run's own window from outside (X11). Owner check 221.
  Quit codes: ~110 raw `Application.Quit` lose their code over a movie (B229 review) → **lane B236 `quit-codes`**
  (agy Gemini 4 Neon; brief `docs/lanes/briefs/B236-quit-codes.md`).
  **Landed c06c7c5e7 (B236; agy Neon lane + agy Neon high review: land, 2 fixes: the guard test skips
  preprocessor lines and catches aliases, a non-zero code is kept when the movie view is inactive).** 107 raw
  quits in 105 files now go through `SelfTestExit.Quit(code)`; `QuitCodesTests` (7 tests, 0.57 s) fails on any new
  raw `Application.Quit(`/`Environment.Exit(` outside a 4-entry allow-list. Like-for-like over a movie: exit 0
  before, 1 after; PASS run 0, failing run outside a movie 1; full EditMode 2985/0/19, sweep 3/3. The B229
  `--movie-quit-raw` hook harness still ends 0 (Unity's `wantsToQuit` drops the code; kept on purpose).
  (i) → **lane B232 `import-tests`** (agy Gemini 4 Neon; brief `docs/lanes/briefs/B232-import-tests.md`).
  **Landed 62765a78f** (B232; agy Neon lane + agy Neon review: land, 2 fixes: `--test NAME` routing checked
  (unknown or duplicate names refused, exit 2), the skip file removed on exit). `tools/native.sh test` now runs
  ffx-unity-core, ffx-import and ffx-state-cs: 534 → 607 tests in the same 6m23s with the game; without it, 43 s
  and `native test: 48 game-gated tests skipped: no game folder`; a configured but missing `FFX_GAME_DIR` fails.
  Follow-ups: `native.sh clippy` lints ffx-unity-core only (ffx-import has ~10 warnings); `native/README.md` still
  says `env -u FFX_GAME_DIR`. → **lane B233 `import-clippy`** (agy Gemini 4 Neon; brief
  `docs/lanes/briefs/B233-import-clippy.md`).
  **Landed 0cf1fbfbb** (B233; agy Neon lane + agy Neon review: land, no fixes). `tools/native.sh clippy` lints
  ffx-unity-core, ffx-import and ffx-state-cs in one call; the 13 ffx-import warnings fixed with no `allow`;
  `native/README.md` shows `FFX_GAME_DIR=""`. Native 612/0/4 with the game, 48 skipped without.
- **Candles in map 217 show three flames on one candle** instead of one small flame each (1411). The catalogue lists
  guad06 as 18 Torch fires. → **lane B224 `guad-candles`** (Sonnet medium; brief
  `docs/lanes/briefs/B224-guad-candles.md`).
  **Landed dc8b3aeb** (B224, owner check 212; Sonnet-medium review: land, no fixes). Cause: guad06 catalogued as
  Torch, and the stacked-half merge (same program within 3 u) chained each candelabra's three wicks (2.4 u apart)
  into one fire: 6 torch fires for 18 cards. Now Candle (18), `FireRule.OneFirePerEntry` + `FireCatalogue.StacksWith`
  shared by the runtime and the census; census over 38 rooms: only guad06 changes; owner save 217: 18 drawn, 0
  doubled (lead checked the pictures). 76/76, sweep 3/3. Follow-up: a test that drives FireRuntime's merge loop.
  → **lane B228 `test-gaps`** (Sonnet medium; brief `docs/lanes/briefs/B228-test-gaps.md`), with the B222 CRC.
  **Landed f8fd4930** (B228, lead review: land): 7 `FireRuntimeMergeTests` drive the runtime's own decision via
  `FireRuntime.ClassifyCatalogued` (83/83). No CRC in the battle A/B: its header now says the B205 census owns
  byte-equality; the three planted faults gave 5658 / 3863 / 5539 census mismatches (unplanted 0).
- **The back of Yuna's hair looks wrong** (guad06, 1402; after B198 hair-roots). The lead's look: hard-edged strand
  cards with dark wedge gaps, the lower layer much darker; likely the `ALPHA_ENABLED` hair cards drawn opaque with
  the alpha cut (see "Character `ALPHA_ENABLED` materials blend as the game does"). → **lane B225 `hair-blend`**
  (glm-5.4; brief `docs/lanes/briefs/B225-hair-blend.md`). B225 (2026-12-11) put the rule in (`ClassicMaterials.IsCharacterCard`, dev-tools "Character cards"; 12 tests, sweep 3/3 exact) with before/after close-ups in its `.scratch/hair-blend/sheets/` for the lead to read. The rule reaches the field and battle (pose and portrait dumps list every card blended), cost is flat and the sweep holds.
Open after it: with hair sway on, the lead still reads a horizontal seam at the back of the high-detail hair (entry "HD hair sway seam", below).
  **Landed e4bc37f1** (2026-12-11; glm-5.4 high review: land with follow-ups, 4 fixes: the close-up camera faced
  the face from "behind" (models face -z of their root), lenses back at queue 3100, cards cast shadows again,
  a cloth-copy test; EditMode 127/0/4, sweep 3/3). Lead read the true behind-and-above sheet
  (`rv-owner-back-above.png`): the HD back hair's dark gaps and specks are gone, strand ends soft, not darker.
  Follow-ups: hair cards shadow the hair (below); sway-on frames 0-14 after a camera cut 15 % darker in the
  after player (cause not found); the in-player mesh facing read is weak; cards get no SSAO or depth (real
  alpha-to-coverage under MSAA would give both); the HD sway seam (below).

## Owner bug reports 2026-12-10 (builds 105/109)

Read-only copies in `.scratch/owner-2026-12-10/reports/`. Lanes B191-B201.
- **KO bodies sink into the ground** (kino02 0207, Sinspawn Gui). **Lane B192 `ko-ragdoll`** (agy; brief
  `docs/lanes/briefs/B192-ko-ragdoll.md`). **Landed 40c05759** (owner check 186; Opus-high review: land with
  follow-ups, 1 diagnostics commit). The floor box sits under the arena (sampled from opaque, upward-facing map
  triangles near the party's feet, outliers over 40 u ignored), and raised arenas get a terrain MeshCollider seen only
  by the ragdoll bodies. Lowest bone 0.00/−0.01 above the floor, 0 rescues on b34, Ochu, Luca ×4; Classic unchanged;
  248/248, sweep 3/3, ragdolls 0.369 ms falling / 0.241 lying, 0 B per frame. Follow-ups:
  1. the first KO of a battle stalls 16-19 ms on x-left (5-9 on x-boss), almost all reading the map's triangles on
     that frame: sample the arena at battle load or the first command window, or read with
     `Mesh.AcquireReadOnlyMeshData` in a job;
  2. the `below` branch (`RagdollDirector.cs:597-615`) drops the box without resampling or keeping the terrain;
  3. after a full rebuild mid-battle, lying bodies keep a stale `Floor`;
  4. a missing material counts as opaque ground (`RagdollFloor.cs:435`);
  5. the marker Y can step at ledges;
  6. no live 20-battle leak run of the terrain mesh;
  7. no lying-underwater picture (Echuilles found no ground and fell back to the party's feet);
  8. the aeon Arrive step fails on Luca (pre-existing on ffxu-dev).
- **Grass on the Moonflow North Bank Road** (genk16 0350, "probably shouldn't have grass"). **Lane B199
  `flora-rooms`** (Opus; brief `docs/lanes/briefs/B199-flora-rooms.md`). **Landed 99e6176f** (owner check 187;
  Opus-high review: land with follow-ups, 1 fix 023b4321: the grass mask's lower hue edge 46-56°, not the lane's
  52-62°, which cut sunlit yellow-green grass by 13-28% in Besaid). Ground materials must read as vegetation
  (green share, cyan stone, cracked or smooth stone rejected) and sky-less, windless rooms get no ground grass; no
  room lists. Census of 224 rooms: outdoor grassy rooms 29→22, indoor 3→0; genk16, kino04, guad00/06, dome03/07,
  bjyt10, lchb13/14 bare; liked rooms keep 94-100% of their blades. 70/70, sweep 3/3, cost flat in bsvr00.
  Follow-ups:
  1. a census check listing kept ground grass within 10% of a threshold (Mi'ihen FineGrain, bsil03, mihn04);
  2. mixed grass/dirt verge textures get no blades: grow sparse grass from the per-texel mask instead;
  3. the indoor gate could test the ceiling's material (leaves vs rock) if a green sky-less canopy room is wanted;
  4. `FoliageRules.MeasureTexture` allocates ~80 KB per material at room load: pool the buffers;
  5. `tools/foliage-census.py` has no indoor gate (lchb13 3 mats offline, 0 at runtime);
  6. mask changes should report the visible blade share, not only CPU blade counts.
- **Subtitle letters too thin to read** (genk13 0339, 3440×1440, UI 0.80). **Lane B200 `subtitle-weight`** (agy;
  brief `docs/lanes/briefs/B200-subtitle-weight.md`). **Landed 502129c9** (owner check 188; agy Neon review: land,
  4 fixes: button pills on the stroke layer, Classic bare/plated font switch, fill layer in the same layout pass as
  the text and hidden with an empty line, CJK bold fallbacks). B184's centred 2 px outline covered half of each
  stem; Remastered bare lines now draw a dark stroke layer grown outward under a white Lato Bold fill, no shadow.
  Classic keeps B184. 237/237, 10 live x-boss runs (CJK, battle, Al Bhed, band). Follow-ups:
  1. during the ~150 ms window fade the fill briefly shows over the stroke at partial alpha;
  2. the lane's cost was measured hidden on x-boss, not x-left `--exclusive` (no per-frame work added).
- **Hair roots move off the scalp** (genk16_a 0346, Rikku's fringe). **Lane B198 `hair-roots`** (agy; brief
  `docs/lanes/briefs/B198-hair-roots.md`). **Landed 0d8d9e22** (owner check 189; Opus-high review: land with
  follow-ups, 3 fixes: root weights per vertex across hair materials, c001 1,124 and c105 840 torn pairs → 0 on all
  14 models; field self-test waits for bound hair; clip camera follows the head). Roots were pinned only near the
  model's single highest hair point; now each welded strand is pinned where it meets the opaque scalp (seams,
  hairline bins, crown fans, Wakka's bandana line) and weighted by geodesic length. 83/83, sweep 3/3, hair +0.07-0.19
  ms main, render/GPU flat. Follow-ups:
  1. HD Lulu c106 has one root vertex at weight 0.274 in the player (from the in-game mesh chain, not the raw model;
     pre-existing in the lane);
  2. scalp contact is measured to opaque vertices, not triangles: use point-to-triangle distance;
  3. new near-coincident pairs with weight gaps over 0.3 (c001 12, c102 28, c103 4, c107 1): look in a close-up;
  4. prep runs on the main thread at model load (up to 27 ms per HD model): move it to the worker step;
  5. name the inline thresholds with reasons;
  6. B194 hd-sleeves will edit `HighDetailClothRetarget.ApplyDisplacementUvs` too: merge both sides;
  7. Lulu c006's front strand tip has weight 0 (strands under 0.08 stay rigid by design): owner's call;
  8. other field self-tests that sample party models right after `Settled()` may need the same wait.
- **Petrified fighters just freeze** (kino04_a, Djose Highroad). **Lane B193 `petrify-look`** (agy; brief
  `docs/lanes/briefs/B193-petrify-look.md`). **Landed fa5fb932** (owner check 190; Opus-high review: land with
  follow-ups, no fixes). A read-only native observer on the game's `graphicEnableHSV`/`graphicSetHSVParam` (cdecl,
  fixed lock order, bounded reads, no panics) feeds an AHSV block; Classic now shows the game's own HSV grey, and
  Remastered adds a procedural limestone with timed in/out transitions, stone props and a pooled 144-chunk crumble
  on shatter (no ragdoll). Native 472/0/3, clippy clean, EditMode 269/0/2, sweep 3/3, stone on screen +0.02 ms main
  / +0.07 render / +0.08 GPU. Follow-ups:
  1. every effect that uses `opu_clut_load` HSV now shows its tint, not only Petrify: owner to confirm none looks
     wrong;
  2. `--no-petrify-look` turns off the look only; the native hooks stay on;
  3. `PetrifySelfTest` monster mode never threw a grenade (devsave 105) and the ×4 cure step never found Soft:
     harden the item driving or pin a party;
  4. not seen live: a cure mid-transition at ×4, Petrify → KO → Life, three bursts at once, twenty shatters.
- **Ipiria's vertices glitch; Sinspawn Gui's head has no CTB portrait** (mihn04_b, kino02). **Lane B191
  `battle-models`** (Opus; brief `docs/lanes/briefs/B191-battle-models.md`). **Landed de80ab4e** (owner check 191;
  agy Gemini review: land with follow-ups, 2 fixes). The game mirrors some bones between updates; poses of opposite
  hand now snap to the nearer one instead of lerping the signed scale through zero. The review found the lane's own
  clips still exploding on Ipiria's tongue (a collapsed parent bone and its sheared child): collapsed bones and their
  children now snap together (4640ad46), and the census can no longer excuse jumps or blow-ups as game-hidden
  (9892d3d2). Ipiria and the lizard family m022/m025/m027/m239: 0 drawn faults at ×1/×2 in both looks. Parts under
  5% of their body (Gui's head, the Mortiorchis) are pictured on the body at their anchor. Census of 224 battles: 216
  PASS, 6 SKIP. 279/279, sweep 3/3, cost flat. Follow-ups:
  1. battle 71-0-0 reaches the unported native 0x00638f50 (like `_CIatan` above);
  2. m140 in battle 76-0-0 (ssbt03): same-hand turn faults at an idle loop seam, every 80 updates, another class;
  3. `RetargetJob.Blend` still lerps signed scale: give retargeted models the same opposite-hand snap;
  4. Ultima and Yojimbo never opened a command window in the multi-part portrait check.
- **The Shoopuf ride drops frames** (genk10, ×1.5). **Lane B201 `shoopuf-fps`** (Opus; brief
  `docs/lanes/briefs/B201-shoopuf-fps.md`). **Landed 06b091a9** (owner check 192; Opus-high review: land with
  follow-ups, 1 fix 5454593b: the mirror cleared to the sRGB sky colour, now linear like URP, with a test). The water
  mirror is now a RenderGraph pass instead of a second camera; StateReader reads floats without copies; HD cloth
  reuses its per-update texels. genk10 ×1.5 on x-left exclusive: main work 4.93/6.90 → 4.00/5.50 ms (mean/p95),
  render 1.10 → 0.87, GPU 3.51 → 2.98, 191 → 233 fps. Classic pictures identical; 517/523 (6 skipped);
  `--selftest-water` PASS in 4 rooms; sweep 3/3 exact. Follow-ups:
  **Follow-ups 1, 2 and 6 → lane B204 `mirror-params`** (agy, started 2026-12-10 09:4x).
  1. the mirror pass runs before URP's camera setup, so `_ScaledScreenParams`, `_ProjectionParams` and `_Time` are
     the previous camera's: set them for the mirror or move the pass;
  2. the `OffscreenStage.cs:8-17` doc comment still describes the old mirror camera;
  3. `ClothView.cs` overlaps B194 hd-sleeves: whichever lands second merges the swapped-HD cache path;
  4. the cloth cache key has no reload generation (a same-room reload could reuse an update number);
  5. about 4 KB of GC per frame on genk10, from before this lane;
  6. water docs: devsave 71 loads bvyt04, not Kilika Port (use devsave 7 with `--water-warp=ptkl01`);
  7. no ×2 clip of a swapped-HD rider and no 21:9 or 4:3 shots;
  8. c106 HD root weight 0.274 is B198's follow-up 1.
- **Cutscene pyreflies are the game's flat cards in Remastered** (genk01). **Lane B197 `field-pyreflies`** (Opus;
  brief `docs/lanes/briefs/B197-field-pyreflies.md`). **Landed 4d771002** (owner check 193; agy Gemini review: land
  with follow-ups, 3 fixes: a reread capture remaps hidden draws and unkeyed draws are never hidden (4f8c2a9f), a
  paused Effects switch rebuilds and a test proves `Build` hides exactly the tracked draws (e7bc7f8e), rooms with no
  wisp skip the tracker and pass 2 scans compact lists (1fd1359c)). A per-draw seam, `EffectDrawFilter`, hides only
  the game's pyrefly cards and puts one PyreSmoke fly on each. Census of 10 more rooms: other art hidden 0,
  core-only programs hidden 0; clips ×1/×2/×4 fly-to-card 0.000. 190/194 (4 skipped), sweep 3/3 exact. Cost on
  x-left exclusive: maca04 (36 flies) +0.79 ms main work, +0.14 render, +0.51 GPU; zkrn03 (74 flies) +4.08 ms main
  work (3.64 ms is `PyreSmoke.Build`), still about 142 fps. Follow-ups:
  1. `PyreSmoke.Build` in rooms with 70+ visible flies: Burst, or fewer ribbon samples for far flies;
  2. zkrn03: 11 dying unowned card pairs are left to the game (no fxowner entry): check `fxowner.rs` retention at
     particle death if a Classic flicker shows there;
  3. `FieldPyreflySelfTest.cs:192`: wait for unpause and the screen fade before warping in chained runs;
  4. left as the game's by design: Macalania Woods motes, Farplane ribbons, auroras, Guadosalam orbs, core-only map
     sheets and battle overlays.
- **Mushroom Rock cutscenes step at ×2** (kino02). **Lane B195 `cutscene-smooth`** (agy; brief
  `docs/lanes/briefs/B195-cutscene-smooth.md`). **Landed 2c1dfd09** (owner check 194; Opus-high review: land with
  follow-ups, 1 fix 4bf08231: player flags `--no-fast-paths`, `--no-fast-skeleton-bounds`, `--no-fast-calc-element`
  and `--fast-paths-verify`). Two host hot spots in crowded scenes (`updateBoundsFromSkeleton` 0x004f96a0 and
  `Ch_CalcElement` 0x00832760) now run as byte-exact Rust with a fallback; the snapshot interval uses a trimmed
  median that resets on a room change; cutscene fades and lighting blend between updates. kino02 ×2 23.8 → 59.0
  updates/s; review's own djyt01 ×2 23.5 → 37.4, update 33.7 → 11.9 ms, frame work/render/GPU flat. Verify mode:
  121,154 live calls compared byte for byte, 0 mismatches; battle A/B on/on/off gives the same events and damage.
  Native 484/0/3, EditMode 298/0/2, sweep 3/3 exact. Follow-ups:
  **Follow-ups 1-3 → lane B205 `fast-paths-verify`** (Opus, started 2026-12-10 09:4x).
  1. five `calc_element` branches (`given_world`, `given`, `quat`, `restore_66`, `id_206a`) were never reached: run
     `--fast-paths-verify` on a save that reaches them;
  2. `calc_element.rs:873/:920` reports "handled" after a failed call (only at shutdown): decide handled vs fallback;
  3. the self-test's 60 s boot stage can run out on a cold data folder: give it 120 s like the others (B128);
  4. run the verify mode once in each new area as it is played, e.g. as an optional release census step.
- **Aeon tutorial blank, make it skippable** (genk00). **Lane B196 `aeon-tutorial`** (Opus; brief
  `docs/lanes/briefs/B196-aeon-tutorial.md`). **Landed 779cb42c** (owner check 195; agy Neon review: land with
  follow-ups, 4 fixes: native reader bounds, sentinel rows, window callbacks and the aeon list (`SUMMON_WINDOW`,
  `GrowMask`, lists over 64 rows); skip stops when the tutorial ends so post-tutorial voiced scenes play; idle skip
  button 0 B/frame and rebinding label; 1280×720 page overflow). A native reader of the Aeons and Customize state
  (`extra_menus.rs`) feeds new Triangle-menu pages (`ExtraMenuPages.cs`); Settings › Game › Story tutorials
  (Skip by default), `--tutorial-skip=on|off`. Skip, mid-skip and play give the same STATE hash; 9 review runs in
  both looks, EN/JP, 1280×720 and 3440×1440, 0 blank frames. Aeons page +0.15 ms main work, 0 when closed. Native
  483/0/3, EditMode 194/194, sweep 3/3 exact. Follow-ups:
  1. Aeon Attributes (nagi00, tutorial entry 5): show the highlighted stat's sphere and cost
     (`MenuSummon_GrowInfo`); no developer save reaches Belgemine in the Calm Lands yet;
  2. full styled Aeons and Customize pages (B150 style, aeon preview, gear slots) and Lua access to
     `ExtraMenusState`;
  3. a skip runs the game's scripted tutorial at 8× (15-19 s); an instant abort needs research into a safe
     controller exit.
  Follow-ups 1 and 2 → lane B211 `aeon-pages` (Opus, started 2026-12-10 13:1x).
  **Landed 5d475e78** (B211, owner check 210; glm-5.4 review: land with follow-ups, 5 fixes: a click on a greyed
  piece reaches the game's "Cannot customize." 2670bf1d; the piece's slots card fills the right column 38148803,
  900ccc24; the compare's After name wraps 521cf09b; dead code and the pages' own GC 4fb0fefc, 90aa6ffe). Styled
  Aeons and Customize pages (aeon model, stats, Attributes with sphere and count; gear list, abilities with item,
  Have N, Short, Now/After compare). EditMode 204/204, native 534/0/4, devsaves 109 (EN, 4:3 JP, 21:9) and 82
  PASS, sweep 3/3, pages 0 B/frame. Lead looked at the EN and JP pictures. Follow-ups: (a) the hovered row's card
  says "PREVIEW", not WEAPON/ARMOUR (one more byte in the row record); (b) Japanese: Tidus's name shows as
  mis-decoded kana on the gear row and "empty slot", WEAPON, CELESTIAL and the hints stay in English; (c) +3-5
  B/frame whole-frame GC while open, not the pages' C#; (d) an open/close and F7 loop in the self-test.
- **Retargeted models lerp mirrored bones** (B191 follow-up 3). **Lane B203 `retarget-snap`** (agy; brief
  `docs/lanes/briefs/B203-retarget-snap.md`). **Landed a2a4c731** (owner check 196; Opus-high review: land with
  follow-ups, 1 fix cc289cb4: the ancestor-snap mark was kept for only 256 bones, now per bone for any rig size,
  + census tooling 3ece46aa). One shared `PoseBlend` rule (`PoseJobs.cs`) for every bone blend: same-hand poses
  lerp, opposite-hand, axis-flipping and collapsed poses snap to the nearer update; `RetargetJob`, `NativePose`,
  `StateView3D`, attach points, `AnimClip` and `ReserveIdle` use it. Ipiria drawn faults ×1/×2/×4 41/107/181 → 0;
  review over-snap check 0 steps not caused by the game over 1.55 M moving bone-updates; ragdoll 17/17; cost
  flat; EditMode 188/183/0/5; sweep 3/3 exact. Follow-ups:
  1. the census calibrates a bone only once |det| ≥ 1e-6: make it relative to the root scale (tiny models);
  2. the retarget job snaps when a parent's drawn scale product is under 1e-6: a rig authored at about 0.01 scale
     would snap every bone (none does today);
  3. add a real >256-bone rig test once such a model ships.
- **PyreSmoke's build costs 3.6 ms with 70+ flies** (B192 follow-up 1). **Lane B202 `smoke-cost`** (Opus; brief
  `docs/lanes/briefs/B202-smoke-cost.md`). **Landed 83c22cae** (owner check 197; agy Neon review: land, 4 fixes:
  `atan2` ribbon turn cap in both paths (Burst-vs-managed 72× closer), BenchProbe alloc depth reset and
  self-count, opening A/B pause settle + `ViewHeight`, edge/lifecycle/determinism tests). Ribbon and core geometry
  in three Burst jobs (`PyreSmoke.Jobs.cs`), completed inside `Build`; `--pyre-smoke-managed` keeps the old path.
  x-left exclusive: zkrn03 `smoke.build` 3.85 → 0.27 ms, Rem−Cla main +4.27 → +0.42 ms; 64-fly death +2.96 →
  +0.18 ms; 0 B in spans; look 0.00003/255 at 3440×1440; EditMode 199/0/4; sweep 3/3 exact. Follow-ups:
  1. burst-only meshes still rebuild on paused frames (`PyreSmoke.TickInner`, about 0.18 ms now);
  2. the 64-fly death still fails B109's 0.5 ms/burst GPU draw gate (+1.25 ms GPU), as before B202.
  Follow-up 2 → lane B210 `pyre-gpu` (agy). **Landed 4c465406** (owner check 206; Opus-high review: land with
  follow-ups, 6 fixes: the lane's look was 0.34-0.41/255 off, now within 1-2/255 with 0 px over 4/255: 16-bit
  noise + half-float palette, per-pixel fade, ffxu-dev's draw gates, full-width ribbons, light-quad height, bake
  textures freed on reload). 64-fly death GPU 1.138 → 0.707 ms; zkrn03 Rem−Cla GPU +0.342 → −0.010 ms; EditMode
  145/0/4, sweep 3/3, OpenGL run PASS. Follow-ups: 1. the death is still 0.71 ms against the 0.5 ms gate; 2. judge
  savings by pixels over 4/255, not mean diff; 3. bake at boot or on a worker (3-8 ms in the first death's frame);
  4. fx self-test on an IL2CPP player.
- **Offscreen passes ran with the main camera's globals** (B201 follow-ups 1, 2 and 6). **Lane B204
  `mirror-params`** (agy; brief `docs/lanes/briefs/B204-mirror-params.md`). **Landed 279df5a1** (owner check 198;
  Opus-high review: land with follow-ups, 1 docs fix 72e7e884, URP 6.3 parity checked line by line).
  `OffscreenCameraGlobals` sets URP's per-camera globals (matrices with GL flip, screen/ZBuffer/ortho params, mip
  bias, time, `_ScaleBiasRt`) for the water mirror pass and 7 hand-drawn stages (spoils, enemy preview, portraits,
  party picker, loading view, fire probe, map); URP's own camera setup restores them; 0 B GC; dev-only
  `--mirror-legacy-globals` for A/B. GPU probe: legacy FAILs at 50% + FSR1 and 16:9, fixed PASS 4/4 rooms; genk10
  ×1.5 cost flat; EditMode 102/102 + 127/127; sweep 3/3 exact. Follow-ups:
  1. stage draws still run `SeeThroughClip`/`RoomSceneryClip` with atlas-size screen UV: zero `_FfxuSceneryBounds`
     in `BeginStudioGlobals` (check a 21:9 2D room with the results screen open);
  2. `OffscreenCameraGlobals.Perspective` reads time per call: hoist it for looped drawers if a cost lane wants it.
- **Yuna's sleeves stuck out in FFXU's cameras** (owner report kino07, 2026-12-10 02:22). **Lane B194
  `hd-sleeves`** (Opus; brief `docs/lanes/briefs/B194-hd-sleeves.md`). **Landed 2543274f** (owner check 199; agy Neon
  review: land with follow-ups, 3 fixes: native buffers freed on editor quit and room-cache prune, multi-frame cut
  double-snap, own-camera rebuild while paused + sticky re-entry + hand-off tail + bounds guards). Characters the game
  culls get no game cloth, and 8 c10x parts have no c00x counterpart: a C# position-based cloth
  (`ClothFallback.cs`, Burst step `ClothFallbackJob.cs`) runs only for those surfaces in FFXU's own cameras, blends
  back into the game's cloth over 6 updates, restarts on cuts and stalls over 0.35 s, snaps on pin speed over
  max(4, 600 × game dt), skips off-screen actors. kino07 x-left exclusive: main +0.38 ms, GPU +0.23, 0 B GC;
  EditMode 80/80; sweep 3/3 exact. Follow-ups:
  1. drape: the C# cloth hangs about 0.5 bind units looser than the game's where the game's barely moves (accuracy
     self-test fails in bvyt09/kino07); kino07 ×4 accuracy samples nothing (reorder);
  2. no developer save rides a chocobo, the Shoopuf or the airship: log the fastest pin there against 600;
  3. run `Start`'s 36-step settle in the Burst job (cut/re-entry main-thread spikes);
  4. the game's own load stalls → lane B206 `load-stalls`.
  Follow-ups 1 and 3 → lane B208 `cloth-drape` (agy, started 2026-12-10 11:4x).
- **B194 follow-ups 1 and 3: cloth drape** (lane B208 `cloth-drape`, agy; brief
  `docs/lanes/briefs/B208-cloth-drape.md`). **Landed 9b5860db** (owner check 203; Opus-high review: land with
  follow-ups, 2 fixes: cloth-params C header gained the game handle + smoke test c01b6a7e, census names each part
  still pinned 2bc2a627). A `.chr` cloth-strand reader (`chars.rs`, ver ≥ 0x1314) through the C ABI; per-part
  damping, gravity, anchors and compress stiffness from `(model, piece % 100)`; `StitchSeams` welds UV/normal seam
  splits (auto-pinned parts 40 → 9); the start settle runs in the Burst job (cut/re-entry spikes 250-330 → 4-12 ms).
  Review: reader 276k fuzz cases 0 panics, 147/147 surfaces mapped, Burst = managed 1e-6; kino07 ×1 0.66 vs bind
  3.55, bvyt09 PASS, kami01 (Wakka) 0.58 vs 0.62; x-left main +0.46 ms, render +0.01, GPU +0.31, 0 B GC; EditMode
  84/84; sweep 3/3 exact. Follow-ups:
  1. the Free-camera census at 3440×1440 fails at random (3/7 runs with B208, 0/3 on 119): `w012#17 m1p0 off
     screen`, the cull's saved `entry.Root` disagrees with the census's root; diagnostic patch in
     `.scratch/landed/cloth-drape/review/census-miss-diagnostic.patch`;
     → lane B218 `cloth-cull-root` (Opus, started 2026-12-10 14:5x). **Landed fc9ef384** (no owner check: a
     self-test fix; Sonnet review: land with follow-ups, 1 fix 673626ea: the census also tests each culled
     character against the camera's own frustum, so a wrong cull fails). Cause: in Free the game is held and the cull
     kept the first drawn frame's root; now one off-screen decision a frame, from the root drawn that frame. Free
     census 54/54 + 3/3 after review, ClothCull 87/87, sweep 3/3 exact, cost flat. Left: the Third census failed
     "no shown character's cloth in its bind pose" in 2 of ~55 runs (both slow runs, not since); a committed
     diagnostic names the surface next time;
  2. 9 parts stay pinned at their bone (c104, c107); c007 barely beats bind (3.30 vs 3.56);
  3. `native.sh install` is really `install-unity`, and `native.sh test` skips ffx-import;
  4. the ModelParams cache is never cleared; `StitchSeams` is O(n²).
- **Stage clip globals and paused pyrefly rebuilds** (B204 follow-up 1, B202 follow-up 1). **Lane B207
  `small-leftovers`** (Opus medium; brief `docs/lanes/briefs/B207-small-leftovers.md`). **Landed 935ef8be** (owner
  check 200; agy Neon review: land, 2 fixes: `_ffxu_see_from` restored from the live value at submit, paused-skip
  invalidation also on projection squeeze/shift, far plane and render scale; + `--fx-pause-check`). Every offscreen
  stage draw zeroes `_FfxuSceneryBounds`/`_ffxu_see_from` (`OffscreenRoomClip`) and restores them; burst-only
  pyrefly meshes keep their mesh on unchanged paused frames: paused 8 bursts +0.37 → +0.03 ms main, 0 B GC;
  EditMode 222/222; sweep 3/3 exact. No follow-ups.
- **The game's own load stalls** (B194 follow-up 4). **Lane B206 `load-stalls`** (agy; brief
  `docs/lanes/briefs/B206-load-stalls.md`). **Landed 90e4d43e** (owner check 201; Opus-high review: land with
  follow-ups, 1 fix 7602c4c7: player flags `--no-fast-load`/`--fast-load-verify`, + 5 tests). Seven native hooks on
  the game's load path (`load_stalls.rs`): no unseen Phyre loading-screen render + 60-100 ms sleep per poll, cluster
  textures skip pixel decompression/upload (Unity draws from FFXU's import), bulk default-buffer merge, no unseen
  Phyre 2D menu meshes, reused zlib buffers, primitive-skipping visitor, scoped fixup-member cache. 31 rooms 2-3×
  faster (x-left: bvyt09 2597 → 1576 ms, kino07 1275 → 638 ms, boot update 1 450 → <50 ms), steady state flat;
  verify 23,705/0; live A/B identical (look switch 108, battle, Esc menu); native 504/0/4; sweep 3/3 exact.
  Follow-ups:
  1. cube maps: give `fast_create_tex_nodata` the same 0x100 toggle as 2D/3D (load_stalls.rs:718);
  2. Fix 1 (loading-screen poll) has no bit-exact check: count skipped polls and compare sound/callback state;
  3. print `verify=N/M` at quit whenever verify is on, not only under trace;
  4. `UpdateMenu` calls the hooked `SetUpAll` every frame: latch once per load;
  5. the remaining 640-1580 ms loads are real `.chr`/`.mgrp` reads and `Ch_Allocate2`: prefetch or move off thread.
  All five → lane B209 `load-prefetch` (Opus, started 2026-12-10 12:2x).
- **B206 follow-ups 2-5: load prefetch** (lane B209 `load-prefetch`, Opus; brief
  `docs/lanes/briefs/B209-load-prefetch.md`). **Landed ea34f292** (owner check 202; agy Neon review: land with
  follow-ups, 3 fixes: cloth_bind guards + upstream constants + `frame_alloc` check 1209b8d2, quit report per
  session + Fix 1 poll guard ecce95b8, `verify_zlib` alloc guard + inflate edge tests 0db62c35). The game's
  `InsideTriangle` cloth bind runs natively from the ffx-rust crates (`cloth_bind.rs`; save 90 cloth setup 279 → 91
  ms), inflate through zlib-rs from the arena (−25-30%), `verify=N/M` once at quit, `UpdateMenu` latch, Fix 1
  verified. Review: 234,587 verified calls / 0 mismatches over 60 cloth models; x-left cold loads bvyt09 1091 ms,
  kino07 604 ms, mtgz00 625 ms (1910 ms with `--no-fast-load`); frame cost flat; native 519/0/4; EditMode 67/0/2;
  sweep 3/3 exact. Follow-ups:
  1. per-call allocations: `MEMSET_THUNK`'s Vec (use a static zero buffer) and zlib-rs `InflateState` per VBF block
     (reuse a `zlib_rs::Inflate` in `ZlibScratch`);
     → **lane B219 `load-allocs`** (glm-5.4, started 2026-12-10 15:3x; brief
     `docs/lanes/briefs/B219-load-allocs.md`). **Landed 040b1ea1** (no owner check: nothing new to see; Sonnet
     review: land, no fixes): memset 3 → 0 allocations a call, inflate 1 → 0 a 64 KB block, same bytes over 10,000+
     cases against the old path; native 522/0/4; loads not slower (3 runs a side: thin, but no speed claim);
  2. the remaining 604-1091 ms is cluster parsing (`PhyreMalloc`, `Cluster_ApplyPointerFixups`,
     `fixupDataPointers`, `PNamespaceMapping_build`) and loader-thread VBF reads.
- **B195's untested cutscene fast-path branches** (B195 follow-ups 1-3). **Lane B205 `fast-paths-verify`** (Opus;
  brief `docs/lanes/briefs/B205-fast-paths-verify.md`). **Landed 4d52acde** (no owner check: nothing new to see;
  lane's own Opus sub-review: 3 fixes b2337068; agy Neon review: land, 3 fixes: census exit kept across host stops
  c60904f3, plant checks the bone array is mapped 38d29f5d, planted test asserts the rare branches ran 9b669e01).
  The five rare `calc_element` branches proven by planted live inputs (3,670 calls, 0 mismatches) and a 25-area
  census (`tools/fast-paths-census.sh`: 74,943 + 55,707 calls, 0 mismatches; a planted wrong byte fails it); a call
  that fails part way restores every byte and falls back to the game's function (`Fast::{Done,Refused}` + `Spans`);
  self-test boot wait 120 s. kino02 ×2: 60.1 updates/s vs 48.9 with `--no-fast-paths`, frame work/render/GPU flat.
  Native 510/0/4, EditMode 68/68, sweep 3/3 exact. No follow-ups.

## Owner bug reports 2026-12-09/10 late (builds 104/105, 9 reports)

Read-only copies in `.scratch/owner-2026-12-10/reports/`.
- **Effects reflect the wrong part of the screen** (mihn00_a 2356, Ifrit battle). **Lane B186 `fx-reflections`**
  (agy; brief `docs/lanes/briefs/B186-fx-reflections.md`). **Landed 2d75111c** (owner check 185; Opus-high review:
  land with follow-ups, no fixes). The Y flip from 0f7cc0e is gone; distortion samples project with the game's 16:9
  view-projection, anchored at the fragment, so 21:9/4:3/portrait, FFXU cameras and ×2/×4 blending stay right; MSAA
  resolved before the copy (no extra copy when MSAA is off). EditMode 237/0/4 skipped, self-test PASS 21:9, 4:3 ×4
  MSAA 4×, portrait ×2; cost flat (azit03, summon). The lane's SSR double-flip and MSAA-depth worries are refuted.
  Follow-ups: depth readers (fire, underwater, footprints, falling water) should prefer `cameraDepthTexture`; the
  self-test needs `--language=en` and falls back to battle 3,0,0; `GameViewProjectionFor` uses the current camera for
  captures more than one update old; OpenGL, FSR1 and FXAA not run by the reviewer.
- **Anywhere saves not newest first; no game save after an Anywhere load** (mihn08 0019). **Lane B187
  `saves-anywhere-2`** (Opus medium). **Landed 59766c88** (owner check 177; agy Neon review: land, 4 fixes with
  tests). One order rule `SaveRules.NewestFirst` for every list (all kinds mixed, newest write first, stable ties);
  the sphere's book tabs work after an Anywhere load and the save goes to the book on screen; Left/Right on the tabs
  were swapped (pre-existing). Review fixes: an overwrite now always keeps its own book (27240d25), "Copy autosave
  to a new slot" was disabled when a numbered save was newer (28285722), null and zone-less save times (ee8877c9),
  live battle load-anywhere → sphere Classic save in `--selftest-save-books` (85674909). Save|Load|Quick 245/0/3,
  x-boss self-test PASS, sweep 3/3. No follow-ups.
- **Wild vertices when switching looks** (mihn08 2348, Classic). **Lane B188 `look-switch-mesh`** (agy). **Landed
  95b72133** (owner check 179; Opus-medium review: land with follow-ups, 1 fix e71d96cd: a refused mesh swap warns
  once per mesh, no `smr.bones` copy per swap, + test). Cause: pooled actors kept stale `ClothView` bindings and
  `_ClothBase` property blocks, and some look/detail swaps never rebuilt cloth; `ResetBindings` + `NeedsRebuild` on
  actor/look/detail revisions; guarded `SwapSkinnedMesh` for smooth hands and foliage. 188 live switches, 0 bad
  frames (4 before); EditMode 301/0/6; sweep 3/3. Follow-ups: (a) F7 press-1 cost against B75's 12-14 ms not
  measured; (b) `SyncActorDetailMeshes` bumps the revision every frame while a smoothing worker is pending; (c) for
  B185 hair's merge: both edit one line in `ClassicLibrary.ApplyInstanceMeshes` (keep B185's hair block, then
  `SwapSkinnedMesh`, set HairInfo only if the swap succeeds); keep both `ClothView` field blocks; clear B185's
  `_clusterFilters` per slot when `ActorClothRevision` changes.
- **Aeon status preview when summoning** (mihn02 0058). **Lane B189 `aeon-preview`** (Opus high). **Landed
  013abbe8** (owner check 182; agy Neon review: land with follow-ups, 3 fixes: Magus Sisters 0x30ff broke the whole
  preview, preview fallback trap 0.199 → 0.014 ms/frame + dispose/hidden-tick, STATUS_ROM cache + FXAE buffer
  reuse). Native 460/0/3, EditMode 256/256, live 9/9 cards both looks, GearComparePane PASS, sweep 3/3.
  Follow-ups: a live Magus Sisters card on a devsave that has them; compare against the native Aeons screen; Lua
  `battle.aeons()`.
- **Blitzball dropped to ×1; battle intro music stuttered above ×1** (owner 2026-12-10). **Lane B190
  `speed-fixes`** (Opus medium). **Landed b09cf352** (owner check 178, check 165 updated; agy Neon review: land, 2
  fixes with tests). Blitzball: FFXU's booster-map rule fired in the blitzball pool; it now skips while the game's
  blitzball flag is set (`minigame.rs` `BLITZ_HOLDS=false`). Music: the B95 load hold and the foliage reveal hold
  paused the whole mix on every short hold; `DeferredAudioHold` pauses only after 0.25 s (`--load-hold-audio-delay`).
  Review fixes: pause count only for real native pauses + non-finite delay guard (77526621), reveal audio released
  when a follow-up room's hold is refused (03446d3f). Native 443/0/2, EditMode 96/96, blitzball ×2 match + drill
  PASS, Sin icicles still ×1, music gaps 2 → 0 in 10 battles, sweep 3/3. No follow-ups.
- **Outlines underwater, pyrefly counts, the Scan window, aeon KO** (owner reports 2026-12-09) and **enemy aeon's
  pyreflies too early, body vanishes** (mihn00_a 2330). **Lane B181 `battle-visuals-2`** (agy). **Landed 74f94a20**
  (owner check 180; Opus-high review: land with follow-ups, 1 fix 7e11a7a1). Target and talk outlines follow the
  underwater warp; pyreflies count from the body's bulk; one paint order for overlays (mod windows under the game UI,
  Scan on its own layer); a read-only native export of the actors the game hands to its VFX pass keeps an aeon's body
  through its KO dissolve. Review fix: B160's fallback death fired during the killing spell and its forced fade hid
  Belgemine's aeon under the game's own departure dissolve (magic 161); fallback deaths now wait for the game's own
  end of the body (cap 150 updates), with 6 tests. Native 438/0/3, filters 146/146, Valefor KO self-test PASS both
  looks, sweep 3/3. Follow-ups: the enemy-aeon kill is not run live (needs an HP-write test hook or a devsave near
  that kill); `AeonKoSelfTest` needs `--language=en` (match by kernel id); dissolve smoothness at ×2/×4 and a
  20-battle leak run not measured; `PyreSmoke.SmokeWidthScale` hardcodes 12f; magic 279's opaque white quads.
- **Blitz set-up menu names not aligned when selected** (bltz02 0039): given to B180 `blitz-ui-3`. **Landed
  783cbd4e** (owner check 183; agy Neon review: land with follow-ups, 5 fixes: Set-Up HP read next EXP (v62 → v60)
  and Tidus/Wakka shown as #0/#1, spurious MessageView row lines on blank tails (482-table census, non-blitz menus
  pixel-identical), Mark card over the choice window + Classic look + only pass/shoot techs, Mod API 7 `holder_hp`/
  `techs` with 0 techs + `ball` guard, live equipped-tech capture). Native 455 + clippy clean, EditMode 202/202,
  `--blitz-menus` x-boss PASS both looks, sweep 3/3. Follow-ups: nudge the Mark card down when the game's `w0` tech
  line is open (Graav); Set Techs cell text sits high in its row.
- **Battle fire: Lulu's Fire, Auron's flame sword, Dual Horn** (owner 2026-12-09 2002/2010/2225/2233). **Lane B178
  `battle-fire`** (Opus). **Landed 2a69d7f8** (owner check 184; agy Neon review: land, 3 fixes: turning weapon fire
  or the fire look off now restores the game's sprites, weapon swaps/rebuilds leave no stale fire + zero-length
  blades keep blade style, elongation cached per model + bool-only `IsWeaponShown`). Lead merge kept both sides of
  `ModdingTests` (B180's `ReadBlitzState` + B178's `blade_fire`/`gear_fire`). EditMode 354/354, native 456/0/3,
  sweep 3/3, cost within noise. Follow-up: on long blades the 4 plumes read as separate cones; denser sheet or
  Classic blades if the owner prefers.
- **Party picker portraits pixelly; use high-poly models** (mihn03 0025): the party picker belongs to the owner's
  own Neon session; left for it.

## Owner bug reports 2026-12-09 (B169 review run, B170 run)

- **Back faces on stand-in heads and see-through fiends** (Water Flan). **Lane B174 `backfaces`** (Opus; brief
  `docs/lanes/briefs/B174-backfaces.md`). **Landed a65c684c** (owner check 163; agy Neon review: land with
  follow-ups, no fixes). Two causes: the stand-in ellipsoids were wound inside out (fixed, tube ends capped, winding
  test), and character materials ignored the game's pass cull (always Back). Characters now take the mapped pass
  cull: 73 of 3144 materials in 35 of 829 models are the game's `DOUBLE_SIDED` cull NONE (flans' innards, Seymour,
  Kimahri's hair, Anima, Yojimbo, Sin); every character material writes depth, so no two-pass draw is needed. Review
  audited all 3144 materials against the game's passes (0 wrong), flan battle + close-ups both looks PASS, 141/141;
  sweep 3/3, flan battle +0.03 ms GPU. Follow-ups: winding tests for the other culled procedural boxes
  (`Footprints.Box`, `GroundShadowView.CreateBoxMesh`, `FireReplacement.MakeUnitCube`, `FarScenerySkirt`; all correct
  by hand), a misplaced `<summary>` at `ClassicMaterials.cs:65-81`.
- **Blitzball radar turned and bigger.** **Lane B175 `blitz-radar-2`** (agy; brief
  `docs/lanes/briefs/B175-blitz-radar-2.md`). **Landed ed1525dc** (owner check 164; Opus-medium review: land with
  follow-ups, 1 fix 8550240b: the turn snaps to the pool's goal axis, so a keeper leaving his goal no longer tilts the
  plot). The opponents' goal is always on the left: keepers stay at z −580 (ours) and +580 (theirs) in both halves,
  so the teams don't swap ends; checked against a live goal. Goal bars in team colours; plot 1.42× (300 pt, 27% width,
  max 400), clear of the stat boxes and clock at 16:9, 4:3, 21:9, Classic square. Text findings, not FFXU bugs:
  `bltz0002` (map 352, an unused copy) is 68/68 "Msg Missing" placeholders in the game's own files; kana names are
  devsave + `--language=jp` (B171). Blitz|UiText|Message 77/77. Follow-ups: the blitz self-test times out in half 2;
  a picture with five stat rows top right; no picture of the fixed build (8550240b) yet: the review's live run took
  none, so owner check 164 is its first look.
- **Subtitles without the black band** (luca01, build 103). **Lane B184 `subtitle-look`** (Opus; brief
  `docs/lanes/briefs/B184-subtitle-look.md`). **Landed 64ffe2c6** (owner check 171; Opus-medium review: land with
  follow-ups, 1 fix e73234d7: the subtitle font and its CJK bold faces are destroyed with the UI, band tests restore
  the setting). Bare lines draw in Lato Semibold (OFL) with a 2 px outline and soft shadow, CJK on the bold
  fallbacks; the battle teal plate is gone too. Settings › Interface › "Subtitle background" (off) brings the band
  back in Remastered. Filtered 273/0/1, sweep 3/3; cost flat (band +0.05 ms GPU). Follow-ups: one possible hitch on
  the first subtitle after a load; kind-2 battle windows also lose their plate; `--subtitle-background` is missing
  from the combined settings view; no matching battle "before" picture; owner to say if Classic keeps the regular
  weight.
- **Flora that fits the field, and flora back after a battle** (mihn00 1952/1959/2009). **Lane B179
  `field-flora`** (agy; brief `docs/lanes/briefs/B179-field-flora.md`). **Landed b43e6822** (owner check 175;
  Opus-high review: land with follow-ups, no fixes). A room biome (`FloraBiome`, Field vs Forest from wind shelter,
  canopy and ground area; census of 156 outdoor rooms) gives Field rooms meadow tufts, grass clumps and wildflowers
  instead of ferns; a visibility gate (`FoliageRuntime.cs:319-441`) defers the build while the room's parts are
  hidden (Battle Results), polls every 2 frames, rebuilds once per part, 1.5 s real-time cap. EditMode 69/69,
  x-boss foliage-return PASS (mihn00 0 ferns, 664 tufts, detail 2032), sweep 3/3. Follow-ups: a live rebuild (one
  pop) not seen live; `--foliage-cutscene-check` ended before capture (cutscene flora by pictures only); klyt00
  setup 33.7 → 51.3 ms (single samples, re-measure); indoor rooms with Ground materials count as Field
  (`FloraBiome.cs:67`; bjyt10/dome03/dome07), owner's call in check 175.
- **Destination arrow, bug reports over the map, legend** (lchb18, mihn00). **Lane B183 `minimap-2`** (agy; brief
  `docs/lanes/briefs/B183-minimap-2.md`). **Landed d1eb6f89** (owner check 172; Opus-high review: land with
  follow-ups, 1 fix 243f142a: name entry yields to the bug report, so one Ctrl+Enter no longer files the report and
  submits the name; a test scans every capturing view, 8/8 check `BugReports.Active`). New read-only export
  `ffxu_map_destinations` mirrors the game's guide-map marker read (bounds-checked, capped at 256); the minimap rim,
  the big map and the bug-report stills draw a pulsing red arrow. Census: 94 rooms / 103 events of 279 rooms set the
  destination flag. Insert and Ctrl+Enter work over the map, room graph and Esc menu; the legend lists creature dots,
  the arrow and chests. Native 412/0/2, filtered EditMode 212/0/3, bug-report overlay self-test PASS, sweep 3/3.
  Follow-ups: `ModWindows.cs:455` passes Insert/Ctrl+Enter to a hovered mod window under the report box;
  `SphereGridView.cs:604` numpad +/- and Square ignore `BugReports.Active`; the arrow's turn smoothing is
  approximate; the legend may crowd in narrow windows.
- **Animation layer part 7: clip overrides for mods.** **Lane B172 `anim-clip-overrides`** (Opus; brief
  `docs/lanes/briefs/B172-anim-clip-overrides.md`). **Landed 6d8b0336** (owner check 173; glm-5.4 high review, the
  first glm reviewer: land with follow-ups, 6 fixes with tests). A mod maps a game motion id to a clip
  (`*.clip.json`, rotations on the person rig) via Lua API 6 `ffxu.anim`; `ClipLayerJob` (Burst) runs after the
  retarget, with hokan cross-fades and drawn-moment sampling; sample pack `samples/mods/anim-wave`. Review fixes:
  clips upside down on the c10x high-detail models (their bones hang y-down; `RetargetRig.ClipAlign`, e9729b91;
  socket probe c101 right hand − head −5.9…−4.1 → +0.4…+2.6), short loops stepping back at ×2/×4 and speed 0, stale
  sockets under a ragdoll blend, re-registering one key spent a registration, deep-nested clip JSON overflowed the
  stack (depth > 8 refused), a FIFO asset blocked the main thread. In-step ×1/×2/×4 at 60 and 144 fps: gap 0,
  backward 0, pose 0.0000°; sweep 3/3; pack cost not measurable (main 3.778 vs 3.766 ms). Not verified live: fades,
  a picture of a clip on a game model, the watcher-only reload, IL2CPP. Follow-ups: `ModRuntime.cs:912` re-reads the
  clip by path after the check; B62 readers share the blocking-read shape (`ModHost.cs:283/329/360`,
  `ModHost.Api2.cs:292/588/594`); other `JsonUtility` uses need a depth guard; the in-step pose check needs an
  assertion that doesn't share the job's formula; lane 9 (root/Hips translation) and lane 10 (authoring, IK).
- **Mini-games at ×1, part 3** (B170 follow-up; owner "yes to bevelle conveyor"). **Lane B177 `minigames-1x-3`**
  (Opus, two agents; brief `docs/lanes/briefs/B177-minigames-1x-3.md`). **Landed 8e5f43a6** (owner check 174; agy
  Neon review: land, 2 commits: header/ABI/GameHost docs for reason 9, conveyor lifecycle + short-script tests).
  Reason 7 per-frame challenge loops (Gagazet ring throw `mtgz0700` w22, Sin icicles `sins0500` w7-w22), 8 patrols
  (Macalania escape guards `mcyt0000` w11-w16), 9 the Bevelle conveyor (`bvyt1100` w15 e7 arms junctions w41-w51;
  ×1 from the first arm to the entry's end, `WaitFrames`-only station loops cut out). State stays a u32, no ABI
  change. Census over 391 event and 361 monster scripts: no false positives. Native 426/0/2, filtered EditMode
  40/40, sweep 3/3; live x-boss conveyor drops to ×1 on the sign and holds, cloister room 182 stays ×2; scan
  13-43 µs. Not seen live: the conveyor's return to ×2 (the self-test can't steer), the ring throw and an active
  patrol (bytecode census and unit tests only).

- **Menus part 2: abilities size, slider wheel, settings page memory, results counts, won-gear card, equipment
  preview** (owner reports 2026-12-09). **Lane B182 `menus-2`** (Opus; brief `docs/lanes/briefs/B182-menus-2.md`).
  **Landed 1dd82c2f** (owner check 176; agy Neon review: land, 5 fixes with tests). New read-only native export
  `ffxu_battle_end_gear` (`spoil_gear.rs`, 20-byte records). Review fixes: per-update `Vec` and partial-record copy
  in `spoil_gear` (28a547fd), hover card stale after a Gear Exchange swap or a language change (1b733922),
  `CountFollow` starving at ×4 and stalling in float at high fps (97f92630), equipment preview drawn behind Esc and
  other menus and not disposed (f2fa1909), `ObjectDisposedException` at player shutdown (3ad4f95a). Native 440/0/3,
  clippy clean, filtered EditMode 272/272, x-boss drops-3d + equipment-page self-tests PASS (0 exceptions), sweep
  3/3. Follow-ups: about 25 KB/frame of garbage during the results screen comes from LateUpdate scripts / SRP, not
  `BattleEndView` (find and cut it); `EquipmentPreview` uses one slot of the 6-slot results atlas (~1.6 MB while the
  page is open; a single-slot stage would cut it 6×).
- **Classic Tidus faceted, Wakka's hair jelly, livelier party hair** (lchb08 1857, luca06 1929/1930, build 104).
  **Lane B185 `hair`** (Opus; brief `docs/lanes/briefs/B185-hair.md`). **Landed 1cfbf5bb** (owner check 181;
  Opus-high review: land with follow-ups, fixes 5f3a43a0 cluster filter bridges gaps of up to 8 updates at ×2/×4
  and on hitches, d456e391 filter state keyed to the model instance, d41e5251 B188 merge). Ground shadows skip
  character pixels (stencil bit 128), so no stipple on Classic bodies; Wakka's pompadour filtered per cluster;
  Remastered party hair sways from blended game time (off in Classic). EditMode 205/202/0/3, sweep 3/3; cost at
  1080p: ground shadows +0.083 ms GPU, hair in a 3-member battle +0.04 main / +0.07 GPU. Follow-ups: B158's ×4 jaw
  self-test fails the same way on 108 (angle wrap or room change mid-window, luca06 devsave 30); census tests need
  `FFX_HD_CENSUS_DIR`; a close-up Yuna turn clip; hair motion not yet seen by the owner.

## Owner bug reports 2026-12-08 (builds 090/091, 48 reports)

Read-only copies with saves and pictures: `.scratch/owner-2026-12-08/reports/` (folder per report, named by time
and room). Grouped by cause; started lanes first.
- **High-detail field models move like the game's** (klyt11, klyt03, swin02, lchb03, lchb13: no lip sync for Lulu,
  Yuna, Tidus, Seymour; Lulu's hair sticks out, Wakka's doesn't move; Kimahri's eyes and fingers; Yuna's hand pose;
  a pattern on Seymour's face). **Lane B158 `hd-faces`** (agy). Gates animation lane 6 (owner). **Landed 6edef14e** (owner check 161; Opus-high review: land with follow-ups). Census of all 8
  `c00x → c10x` pairs: head and jaw found by a midline faceRoot guard, jaw offsets in head-local space (8/8 jaws),
  thumbs and fingers guarded by orientation, Kimahri's eye rest repaired, PS2 cloth carried onto c10x by barycentric
  transfer (braids, sleeves, obi, coats) or single-bone displacement (Wakka's hair). Filtered EditMode 106/106, shader
  tests 4/4, sweep 3/3, cost On−Off +0.22 ms work, +0.16 ms GPU. For lane 6: keep `HighDetailClothRetarget` +
  `ClothView.TickSwappedActor`; release the legacy dummy jaws on c103/c104/c106/c108; apply the c104 eye override;
  run the census test after retarget changes; measure live jaws from developer saves (`--hd-faces-warp`,
  `--hd-faces-tap`; the lane used owner-save copies). Other follow-ups: the key-shadow receiver offset reaches about
  0.98 units (chin self-shadow softened); `ActorRawBoneTransform` allocates (self-test only); static retarget caches.
- **Missing or too-eagerly culled geometry** (ptkl02 building and ship invisible in Remastered, see-through
  background; cdsp02 crane invisible in both looks; lchb01 flag pops at 21:9; ptkl16 NPC pops in at the pier).
  **Lane B159 `missing-geometry`** (agy). **Landed 0a111edb** (owner check 160; Opus-medium review, trial 1: land
  with follow-ups, no fixes). Three shared causes: the water-reflection scan hid whole map renderers (now only meshes
  that stay at the waterline), skinned models dropped their rigid parts (cdsp02 crane, stbv01, sins03), and actors
  the game culls only for its own 16:9 frustum now show on wider windows (0x08 alone means frustum, per
  `Ch_CullByDistance`). Census about 100 rooms at 16:9 and 21:9: water false hides 9 → 0, mixed-rigid 2 → 0,
  widescreen drops 32 rooms → 0; sweep 3/3 exact; cost within noise. Follow-ups: hide reflections by submesh (the
  znkd03/04 bridge mesh may double the planar mirror); the ptkl02 warp (8:16) times out in the census; sins03 `m131`
  battle refused by an unported `_CIatan`; a live ×4 crane smoothness check.
- **Battle** (**lane B160 `battle-fixes`**, Opus; brief `docs/lanes/briefs/B160-battle-fixes.md`): pyreflies on
  machina (lchb02) and on the Oblitzerator, which also faded after its death though a cutscene shows it next (cdsp02:
  the game's death kind/flag); Lulu's CTB portrait (lchb02); Dinonix vertices spike for a frame (klyt00); a moomba with
  back faces on first load, also once in the encounter editor (klyt00); the results screen's equipment flips faces
  between looks (cdsp02); "ice moomba won" but it looks like a fire moomba (lchb04: check the game's own text first).
  **Landed cf38c94e** (owner check 150; Opus-high review: land with follow-ups, 4 fixes: the game's own victory write
  no longer keeps a boss killed last, a held boss death fades from a whole body, party picker obeys the mirror rule,
  spike census reuses buffers). Follow-ups: Oblitzerator keep not seen live (native tests only); a pyreflies
  self-test mode for "game effect, 0 taken" (machina, Classic); the Garuda (8,0,4) self-test stall.
- **Shadows and outlines**: Tidus's shadow wrong and a shadow at an NPC's feet (ptkl18); doors and similar
  objects shouldn't cast (lchb13: "a way to identify classes of objects that shouldn't cast"); line-art halos around
  characters and the Guado (swin02, lchb07: likely SSAO or the outline pass). B149 room-shadows landed first.
- **Polygonal NPCs** (kami04, ptkl18, lchb08 in both looks): normal smoothing on NPCs and crowd models. B143
  (faceted-models, in 091) fixed SSAO's normals, but two lchb08 reports are 091 Classic.
  Both bullets: **lane B165 `shadows-outlines`** (Opus, brief `docs/lanes/briefs/B165-shadows-outlines.md`).
  **Landed 643cc811** (owner check 151; Opus-high review: land with follow-ups, 2 fixes: grass normals the halo fix
  had flipped, an unreadable mesh is never a card). Follow-ups: lchb08 Classic pool cutscene not reproduced (needs a
  "picture at update N" for held cutscenes, or an owner save); bvyt09 and sins06 pictures (warps stall at a scene);
  the x-left rooms-3d "game is paused" refusal (B105); a render test in place of the SSAO regex test.
- **Fire**: Kilika cloister flames almost missing in Remastered (klyt10, Classic picture); the remastered
  flames a little brighter (klyt01); fire on weapons and gear remastered (klyt00, Lulu's moogle). **Lane B161
  `fire-fixes`** (agy; brief `docs/lanes/briefs/B161-fire-fixes.md`). **Landed 2ad6728e** (owner check 149;
  Opus-high review: land with follow-ups, 1 fix b3f0a55d: only catalogued FireWall rules build multi-plume walls, so
  9 wreckage fires and 2 klyt03 braziers are no longer 10-30× too bright; peak median 1.03, worst mean 4.86 → 1.58,
  no night overshoot; weapon fire `+0xe90` matches upstream, Lulu Fire Moogle 360/360 frames tracked at 84 and
  136 fps; native 362/0/2, Fire|IntroFire|TorchBob|Modding 136/136, sweep 3/3, census 28 rooms 0 missing 0 doubled).
  Follow-ups: narrow fires in mid/bright rooms still mean 1.27× Classic (silhouette area, not gain); the 20-battle
  leak check not run live; no developer save has Firestrike gear; klyt10 wall needs multi-frame census sampling.
- **Small items**: reset game speed to 1× during the Jecht Shot and other timed minigames (swin02); the
  shop's yes/no confirm stacked on the right, up/down as the game's (lchb01); the luca08 movie shows white
  (luca08); a teal underwater-like tint in a dry room at lchb13 (owner save 133). **Lane B163 `small-fixes`** (Opus,
  brief `docs/lanes/briefs/B163-small-fixes.md`).
  **Landed 03c14ed3** (owner check 152; Opus-high review: land with follow-ups, no fixes; game camera near plane = the
  game's 1, which was 0.5 in every room). Follow-ups: Thunder Plains holds ×1 for the whole area (owner's call);
  chocobo races, butterfly hunt, Remiem, cactuar/aeon rides not detected; the 20-room texture-video leak loop not run
  (no devsave in control in such a room); the video decodes while minimized (~0.02 ms).
  **Mini-games ×1, part 2: lane B170 `minigames-1x`** (Opus; brief `docs/lanes/briefs/B170-minigames-1x.md`).
  **Landed d27668ca** (owner check 165; agy Neon review: land with follow-ups, 2 native fixes: the blitzball
  tutorial drills `bltz0006` (map 356) count, and stopped, paused or battle-suspended workers no longer hold ×1).
  Reason 5, a game clock: a running worker that sets window digits with `MsgSetValue` then waits; the census finds
  10 (Calm Lands courses, Remiem, both butterfly zones, all cactuars), 0 false positives over 329 events and 361
  monster scripts. Reason 6, a blitzball match (map 62 live). Native 397/0/2, 40/40, sweep 3/3. Follow-ups: four
  reaction games with no clock (mtgz0700 ring throw, bvyt1100 conveyor, sins0500 icicles, maca0100/0200 escape);
  a devsave that reaches a clock game for `--selftest-minigame`; Thunder Plains area-wide ×1 still the owner's call.
  The swin02 travel scene shows a boat and place names where a world map is expected (check the game); 3D water past
  the painting at ptkl18; Remastered water as a "sphere" around the boat at swin02 with Classic water beyond it.
  **Lane B164 `water-edges`** (agy, brief `docs/lanes/briefs/B164-water-edges.md`).
  **Landed b769825a** (owner check 158; Opus-high review: land with follow-ups, 1 fix 297a0281: clippy doc lint in
  `layer_state.rs`). Remastered reflections continue onto the outer sea to the horizon; 3D scenery and effects in 2D
  rooms are clipped to the painting (characters never); the game's UI pre-render overlays (the Spira travel map) draw
  from a read-only native reader with borderless labels. Native 388/0/2, filtered EditMode 162/162, Classic sweep 6/6
  exact (7 15 27 18 45 52); bsil00 Planar High +0.79 ms main / +0.53 ms GPU over Classic, as before the lane.
  Follow-ups: (a) `MapLayers.cs:303` reads layer states every tick in every 2D room, not only with an overlay up;
  (b) `MapLayers.cs:304`: an old plug-in draws the overlay rooms' layers always; (c) the overlay pass sets ZWrite 0 on
  shared materials and never restores it (safe today); (d) bsil00 sets `+0x93d` so counts as an overlay room (owner
  check 158); (e) low-alpha seas lose reflection as Rbase·a² (`Water.hlsl:296`); the travel map was checked in the
  lane's pictures, not a fresh review run. (a)-(c) + task #67 **→ lane B214 `maplayers-cost`** (glm-5.4).
  **Landed 9a31107b** (B214, owner check 209; glm-5.4 review stalled on rate limits, finished by Sonnet medium:
  land with follow-ups, 3 fixes: layer-state golden bytes Rust 2399976d + C# 965af828; e92ad399 a layer turning
  back on gets its state looked for, not the block from before it was hidden). Layer states read only when the
  native counter moves; overlay rooms need states and the game's prerender flag; ZWrite restored; #67 done (Tick
  takes the snapshot's window). Native 514/0/2, filtered EditMode 316/0/4, sweep 6/6 exact (worst 9.262/255).
  Follow-ups: swin02/slik00 travel map and the ZWrite restore after F7 not seen live (owner check 209); no GC
  bench re-run.
- Already with lanes: blitzball (lchb08 ×2) → B154; Buer's HP label at 30 Hz (kami00) → B146 follow-smooth.

## World and movies

- **Kilika's dark-blue band: done by B120 `clear-gaps`** (landed a8d5e2bf, owner check 118; review
  `.scratch/landed/clear-gaps/REVIEW.md`). Far scenery gets a bottom-rim skirt and a below-horizon fill, for every
  room (87 skirted rooms, 154 skirts; 32 sealed rooms skip the fill). Follow-ups: (1) rooms with no sky above the
  horizon whose clear colour differs from the fog (`mcyt00`) show a horizontal line at the horizon when looking
  off-stage: blend across it; (2) `genk00`: the sky cylinder sits inside the distant terrain; spot-check Mushroom
  Rock Aftermath in Free or Third camera; (3) battle stages get the rule only in Free camera: spot-check once.
- **Click to move and click to talk** (lane B70 `click-to-move`, agy; brief `docs/lanes/briefs/B70-click-to-move.md`).
  **Landed 17e8a56f** (owner check 72; Opus-high review fixed 1: a click-talk now presses Confirm only when the
  game's own talk check picks the clicked worker, else it stops with TalkRefused; after merging B74, every click,
  tap, hover and pending click goes through `FfxuKeys.HotkeysFree`, so nothing walks or talks under a view, a text
  field or an unfocused window). Walk-mesh A* and funnel to a synthetic stick; native pad hotplug for every player;
  controller 0.0012/0.094/0.143 ms idle/hover/walk, 0 B. Left:
  - **Water:** a click on the lagoon floor walks Tidus into the water and the game takes control (the walk stops
    safely). Refuse targets under the room's water level (`Sg_SetSuimen`, script state) or keep steering while
    swimming.
  - The slot-0 synthetic pad stays connected for the session: release it after idle, or document it.
  - A refused talk could step closer or turn harder before giving up.
  - Clicking an exit walks out of the room: document it, or refuse those clicks.
  - A live touch-tap self-test; multi-finger and pad-cursor walking.

- **B119 `movie-fsr3` follow-ups** (landed cc86c4de, owner check 116; review
  `.scratch/landed/movie-fsr3/REVIEW.md`): (1) **done**: the owner picked live FSR 3 for all four clips in the
  gallery and "fsr3 should be on by default for movies (60fps + upscaling)" (2026-12-07 11:44). The lead made
  `UserSettings.MovieFrameGen` default On, with a one-time `MovieFrameGenVersion` migration so settings saved
  while Off was the default also get On. The row is now "60 fps movies" (Remastered only; FSR 1 already upscales
  by default); (2) once the owner's silent AV1 movies go through the replacement
  path, try one 640×480 and one 1280×720 movie with `--movie-fg=fsr3`.

- **B116 `hands-smooth` follow-ups** (landed 8796b7e1, owner check 117; review
  `.scratch/landed/hands-smooth/REVIEW.md`): (1) Kimahri `c004->c104` fingers: `ModelRetarget.TryMapFingers` finds
  0 fingers on `c104`; broaden the wrist-descendant search so his fingers animate; (2) spring cloth for the swapped
  `c10x` models' wide sleeves and skirts (they stay in bind pose; `HighDetailClothDrape` covers strips and straps
  only); (3) `--md-room-leak`: take the baseline after one warm F7 cycle, so High-detail On does not count the
  one-time `c001..c007` asset loads (+21 meshes) as drift; (4) **owner bug (2026-12-07): high-detail models
  sometimes look faceted**, as if their normals weren't smoothed. Check, for each model the High-detail setting
  swaps in (`c10x`) and each mesh `LoopSubdivider` smooths: which faces keep hard normals (`NormalSmoother`'s
  `SplitNormalPositions`, its backface cutoff on cards, UV-seam splits), whether the swapped models bring their own
  flat-shaded normals, and whether skinning or the cloth drape replaces the smoothed normals. Fix the shared cause
  for every model (RULES), with before/after close-ups of each party member in both looks.
  **Done: B143 `faceted-models` landed 17c284ec** (lane 64864651; agy Neon review: land, no fixes). The meshes were
  smooth; Remastered SSAO (`Source: Depth`, default since B124) rebuilt one flat normal per triangle. SSAO now reads
  mesh normals (`Source: DepthNormals`) and GPU flora/grass draw into the depth-normals prepass. Faceted corners
  27-62% → 1-12% on 21 models; SSAO GPU +0.12 → +0.22-0.26 ms, render +0.07-0.16 ms, main flat; 130/130, sweep 3/3.
  Follow-ups: cache `FindPass("DepthNormals")` per material in `FloraBatch`/`FoliageGrass`; skip tiny `FloraDetail`
  in the prepass if it ever costs on slow GPUs; `ClassicProjectedLayer` DepthNormals ignores `_ZWrite < 0.5`.

- **Zanarkand sky, FFXU's own name entry, Ctrl+Shift+Right skip** (owner, 2026-12-04): given to ffx-unity-agy1 as
  lanes `znkd-sky`, `name-entry` and `cutscene-skip` (`docs/lanes/briefs/BATCH-agy1-2026-12-04.md`).
- **A movie Unity can't play, and the game won't let FFXU skip, stays black with its sound** (movie-speed,
  2026-12-04). When Unity can't play a movie (no file for it, a decode error, or 10 s without preparing),
  `MovieView` marks it failed and skips it as soon as the game allows (`MovieView.cs` ~211-215, 242-244,
  580-586). A movie the game won't let anyone skip plays to its end on a black screen. This was true before
  slice 3 too. Find which movies are unskippable. For those, draw a fallback: the game's own decoded picture for
  that one movie (slice 3's `--game-movie-decode` path, switched on per movie), or at least a still with the
  subtitles.
- **Movies upscaled live on the GPU** (owner, 2026-12-04: "I was using FSR for upscaling on the GPU live. Can we
  do that too?"). No full offline upscale is wanted: the native-size AV1 set plays, and FFXU upscales each movie
  frame on the GPU as it's shown (AMD FSR 1's EASU and RCAS passes, MIT-licensed, as a compute or fragment pass
  on the VideoPlayer's texture before it's drawn), with a setting (Off / FSR / Bilinear) and sharpness. The same
  pass can serve the game's render scale below 100% (the "Upscaling and anti-aliasing" item). Measure the cost
  per frame at 1080p and 4K on x-left; check licences before copying any shader code (MIT is fine, no GPL).
  **Group with:** the AV1 movie swap below, then the upscaling item.
  **Next lane when a slot frees** (owner asked again, 2026-12-05 evening: "FSR upscaling for FMVs"). First check
  which movie files the player plays now and at what size, so the pass works on them as they are, whatever the AV1
  swap decides.
  **An Upscalers section in Settings › Graphics** (owner, 2026-12-05 evening: "We could add other upscalers too.
  Under settings > graphics, let's add an upscalers section with upscaler choice, options, and a toggle to apply just
  to FMVs or to everything if render scale < 100%"). So the lane builds:
  - **Upscaler:** a choice of several, not only FSR. Candidates (licences checked first, no GPL/LGPL): Bilinear,
    Lanczos, AMD FSR 1 (EASU + RCAS, MIT), NVIDIA Image Scaling (NIS, MIT), Anime4K (MIT; suits the CG movies' clean
    edges), and for the game itself Unity 6 URP's own filters (FSR 1, STP the temporal upscaler) where they beat a
    pass of our own. Pick a sensible default after comparing them.
  - **Options** for the chosen upscaler, shown only when they apply: sharpness for FSR's RCAS and NIS, strength or
    variant for Anime4K, and so on.
  - **Apply to:** "Movies only" or "Movies and the game" (the game only when Render scale is under 100%; today a
    lower render scale is just stretched).
  - Configurable (`GLOSSARY.md`): every choice is kept between runs.
  - Checks: a still and a 60 fps clip of the same movie frames with each upscaler (a choice gallery for the owner,
    like the foliage one), the cost per frame at 1080p and 4K on x-left, and render scale 50/75% in Besaid with each
    one that applies to the game.
- **Name entry: type past the limit, shown in red, Confirm disabled** (owner, 2026-12-05 evening: "text input should
  let you type more than 8 chars but after 8 they go red and confirm button disabled"). FFXU's name entry
  (`Runtime/UI/NameEntryView.cs` `TypeGlyph`, `NameEntryRules.cs` around line 130) stops at the game's
  `max_chars` with "Maximum 8 characters." Instead: keep typing, draw the characters past the limit in red (the
  counter too), and disable Confirm (and Enter) until it fits. Lane B53 `name-limit` (agy, 2026-12-05 23:49); the
  Skip FMV button is lane B60 (a new file; it does not edit `CutsceneSkip.cs`).
- **A "Skip FMV" button in the lower left while a movie plays** (owner, 2026-12-05 evening). Configurable (see
  `GLOSSARY.md`): Settings can turn it off. A click skips the movie the way Ctrl+Shift+Right does (lane
  `cutscene-skip`), only where the game lets it be skipped. Hidden until the mouse moves, both looks. Small.
  **Landed 06c3704** (lane B60, `Runtime/UI/SkipFmvButton.cs`, `--skip-fmv=on|off`, owner check 53). Left: the
  Settings › Graphics row: **done** (lane ui-small, landed 72d16f9: Graphics › Movies › "Skip FMV button",
  "(command line)" when `--skip-fmv` overrides it).
- **Always 1×: flickering lights and other animations that look wrong sped up** (owner, 2026-12-05 evening: "light
  flickering (eg in besaid temple) is distracting at higher speeds and doesn't look great, so we should just keep it
  at 1x. We'll group some animations into this 'always 1x' bucket, too, as we find them"). One list in the code of
  what runs on the wall clock whatever the game speed (see `GLOSSARY.md`), first entry the Besaid temple's flicker.
  Lane B43 `always-1x`.
- **Movies in a codec every player decodes** (owner, 2026-12-04: AV1 copies exist). ffx-wasm-lead's notes: their
  AV1 copies (x-alpha, 1280×720, 29.97 fps, picture only, made with `ffmpeg libsvtav1 -preset 6 -crf 30 -g 300`)
  have no sound; their online copy is encrypted packs only their runtime can read, so it's not usable here. The
  robust path is a first-run local transcode from the player's own movies (plain WebM under
  `FFX_Data/GameData/PS3Data/Video/`) into a codec Unity's VideoPlayer decodes everywhere (H.264 or VP9), keeping
  the sound, with progress shown in B8's first-run screen. Nothing is shipped; the cache lives in the player's
  data folder. Check first whether Unity's own VP8 path already shows every movie on Linux and Windows (the
  owner's "skipped" opening was the intro option, not a decode failure). Goes to B6's follow-up or B8 part 2.
  - **The owner's AV1 set** (owner, 2026-12-04: "might be a good idea to fix this when we replace the videos with
    the upscaled av1 versions"). exe-wasm-conversion-ffx-test's answer (2026-12-04):
    - **There is no full upscaled set.** The complete AV1 set is at the native size; upscales exist only as three
      comparison clips (`upscale-private/`: syuin_us, ill_us, bts_us). A full upscale would be a new job for the owner.
    - **Where:** the `fullenc` folder of the owner's extract (exe-wasm-conversion-ffx-test has the path; it is from
      the owner's own install: never in the repo, never shipped).
      `native-crf30/picture/<name>.webm` (64 pictures, silent AV1 Main, yuv420p, CRF 30, 1280x720 at 30000/1001; six
      at 640x480), each with a `<name>.json` ledger (frames, fps, size, `source_picture_start_ms`, `duration_ms`).
      `movie-audio/<name>.opus` (89, Ogg Opus 48 kHz stereo, plus 6 silent ledger-only entries).
      `native-crf30-handoff.json` (schema `ff33-fullenc-handoff-v1`) maps each game movie name to its picture and
      sound; names are lowercase (`OPN_us` is `opn_us.webm` + `opn_us.opus`). 95 game names share 31 pictures (US and
      JP share a picture when only speech differs); the English list plays `*_jp` for 22 movies with no `_us`.
    - **Timing:** the same frame counts as the originals, drift at most 2 ms; apply both ledgers' start offsets
      (picture `source_picture_start_ms`, sound `source_audio_start`) or sync drifts by a few ms.
    - **Playback lessons:** the game has no real seek (`PVideoPlaybackWin32_seek` returns 1; used only to skip to the
      end); above x1, gate the picture on the sound's consumed position. Unity's VideoPlayer AV1 support depends on
      the platform: check Linux and Windows before relying on it. More in ff33's research note
      `research/ffx/2026-12-04-audio-speedup.md` ("Stock FMV").
  - **The Otherworld opening was always skipped** (owner, 2026-12-04): "Skip intro" also skipped the opening story
    movie (`OPN_us`). Fixed in lane `cursor-menus`: Skip intro skips only the start-up; automated runs still skip it.
- **Music and ambience at 1×, the rest at game speed** (owner, 2026-12-05: "the bg music is sped up which it
  should not be"; a setting for players; no FMOD-style pitch artifacts). Slice 2's stretch runs on the whole mix,
  so the music is sped with it. Brief: `briefs/B24-audio-buses.md` (buses out of ffx-rust's mixer, music and
  ambience on the wall clock, a per-bus stretch, Signalsmith Stretch against WSOLA).
- **Movies at the game's speed, with pitch-true sound** (owner, 2026-12-04: Yuna's movie after the cloister played
  at ×1, jumping half a second every half second, at game speed ×2). `MovieView` plays at ×1 and only seeks to
  follow. Brief: `briefs/B18-movie-speed.md` (high-quality time-stretch, no GPL/LGPL).
- **Room animations that never run, and candles that flicker at high fps** (owner, 2026-12-04: the cloister of
  trials' wall, `bsyt04`; room 146's candles, `bsyt03`). Both rooms are drawn from 2D layers only, and FFXU never
  plays a room's `textureAnimation.ags`. Brief: `briefs/B19-room-animations.md`.
- **Hair, tassels, sleeves and weapons at wrong angles; Valefor not shown** (owner, 2026-12-04, pictures kept in
  the main tree's `.scratch/owner-2026-12-04/9.png`, `10.png`). Brief: `briefs/B17-character-pose.md`.
- **Opened chests look opened on the map** (owner, 2026-12-04). The minimap and room map mark chests by their model
  (`f002`, `f170`: `MapMarkers.cs` around line 97) and draw every one the same. Once a chest is opened, draw it
  differently (an open or hollow icon, dimmer), from the game's own state: the chest's treasure flag in the save
  (find the flag the chest's script checks; B16's pickup work knows the grant path) or the chest model's opened
  motion, whichever the game itself uses, so an opened chest stays opened after a reload. A test with one opened
  and one closed chest. **Group with:** the next map round (below).
  **Landed 8752f06** (lane B58 `map-chests`, owner check 55): opened is read from the chest actor's motion
  (0x50021002/0x50021000/0x50021003 opened, 0x50021001 closed), which every one of the 264 chest workers sets on
  open and on room load; culled chests still update. Review: land, no fixes.
- **Dragging the room map in a large room is close to its GPU budget** (B12's bench, 2026-12-04). In Besaid
  Village (79 parts, 53 blended layers) the room map costs 0.96 ms of GPU time while the room is redrawn every
  frame, against a 1 ms budget; a larger room may go over. The minimap there also costs 0.33 ms on the main
  thread against the 0.3 ms aimed for. Numbers and method: the Cost section of `Runtime/Map/README.md`. Find the
  heaviest rooms first (bench a few large ones), then cut the redraw's cost (draw at a lower resolution while
  dragging, or cull parts outside the view). Goes to the next map round.

- **Baaj's fire (room 165) should be sepia, with a vignette** (owner, 2026-12-04: the burning-temple cutscene
  before the fight). The game tints the whole screen there (a screen filter or colour-matrix the event script
  sets, likely the same mechanism as other flashback tints). Find the call and its parameters (ffx-rust's event
  docs, the script of room 165), add it to the snapshot, then draw it: Classic look with the game's own colour
  matrix / filter texture, Remastered look with a shader (sepia grade and soft vignette). **Group with:** the
  battle-entry transition below (both are full-screen passes driven by the game's state).
- **The battle-entry screen effect is missing** (owner, 2026-12-04: its sound plays, nothing shows). The game
  breaks or swirls the field picture into the battle. Find the effect's state (the battle start transition: its
  start, progress and kind) and draw it as a full-screen pass over the last field frame, Classic and Remastered.
  **Group with:** the sepia item above.
- **Klikk is not drawn in its battle** — fixed on lane `baaj-models` (B22). Not a scale field: Klikk's root
  matrix gives 1.00 everywhere. The game poses its element 1 in the cutscene and leaves it unposed (the identity) in
  battle, and FFXU kept that bone's stale pose while placing its children as if it were at rest, so the whole body
  was moved and scaled. A bone the game leaves unposed now goes back to its rest pose (`StateView3D.BoneDriver`), and
  `--pose-size` checks every fiend's and aeon's drawn size against the game's (10%). The same bug drew the Al Bhed's
  guns (weapon models whose bones the game never poses) only in part: short pieces at some hands, not the rifles.
- **Rikku keeps her goggles on, and the Al Bhed have no guns, in Baaj** — fixed on lane `baaj-models` (B22). The
  guns: the bone fix above (all four now hold full rifles). The goggles: the game hides a model part with its hide flag (`Ch_ModelSetHide`); the
  native core now reads it (`ffxu_hidden_parts`) and `HiddenParts` cuts away those submeshes, for every character.
  Proven on developer save 3 (Rikku without goggles on the salvage ship, both looks). Not yet seen in the owner's
  own cutscene: the watch can't get through Klikk's battle on its own (`--pose-fight` stalls at Rikku's command
  window); the owner should play on past Klikk to confirm.
- **Pausing a cutscene leaves its sound playing** (owner, 2026-12-04). The Esc menu sets
  `AudioListener.pause` (Unity's own sources) and parks the game, but the game's own sound comes through FFXU's
  native mix, which keeps playing what's queued (and movie-speed found the movie's reader kept running under the
  menu: fixed on lane `movie-speed`, b2eb8fa). Check whether that fix covers a cutscene's voices and music too,
  or the native mix must hold all its channels while the game is parked. **Give to:** `movie-speed` (it owns the
  pause/sound path) as a follow-up check.
- **3D objects animate in steps too, and Baaj's underwater cutscene has texture glitches** (owner, 2026-12-04:
  developer save 15, into the water, then the cutscene with the fish-men). The choppiness at speed is not only
  textures: moving 3D objects show it too. Likely the same cause as the item below (FFXU draws the newest game
  update, and interpolates characters but maybe not map objects or effects). Measure with save 15 at x1/x2/x4 on
  x-left. **Group with:** the effect texture frames item below.
- **Kilika woods (developer save 15, klyt00) never runs above ×1, and runs below ×1 at ×1** (game-frames, B27,
  2026-12-05). The speed request is not refused: the host reports "speed asked 2, running 2" and the game clock runs
  1.99 s a second. But the logic makes one tick per host update at about 21 updates a second, at ×1 and ×2 alike
  (exclusive run on x-left, stamp 20261205-093827: ×1 21.7 updates/s, 1.06 ticks each; ×2 21.4 updates/s, 1.00 each;
  update_ms 14.6–14.8 mean, 16.7–17.4 p95). So the scene plays at about 0.7× of real time at ×1 and gains nothing at
  ×2. `Sg_FrameSync` (ffx-sg state.rs, the doc above `fs_seconds`) folds the due ticks into one update only when two
  or more are due and `Sg_CanSpeedUp` (state.rs:1886) says yes. Here it holds 1 every update, so one of
  `Sg_CanSpeedUp`'s checks returns 0 on this map: a level hash, the scenario flag, `getUCStatus`, or one of
  `SPEED_UP_BLOCKS`. Which one is not yet known. Compare Besaid's battle (save 7) at ×4: 1.39 ticks an update, and
  Baaj (save 1): 2.07 at ×1. Two questions: which check holds Kilika, and why the host makes only 21 updates a
  second when an update costs 15 ms. Not this lane's code (native frame sync and host loop). **Give to:** N3
  host-cost.
- **Opening movie (OPN, room 371) at ×2: not run live; needs the prologue walked or a save before it**
  (movie-speed slice 3, 2026-12-05). The self-test's `--movie-from-title` gets from the title through the
  campfire to znkd06/znkd10/znkd05, then stalls: the Zanarkand prologue needs Tidus walked, Confirm taps can't
  do it, no developer save is before OPN, and map jump is disabled. OPN takes the same decode-skip and ×2 cap path
  as every other full-screen movie. The lead asks the owner to watch it at ×2 in the next build. To run it live:
  walk the prologue with `MapSelfTest`'s exit walker, or use a save from before the opening.
- **Movies above ×2 (B18 slice 4)** (movie-speed slice 3's report, 2026-12-05). Slice 3 caps full-screen movies
  at ×2 (`MOVIE_SPEED_CAP`, media.rs). Before lifting the cap, three problems need fixing:
  - at ×3 the movie's voice runs about 4% behind the mix; check whether the movie's end waits for the voice or
    cuts it off;
  - at ×4 the cadence check fails: the display steps 13–14 frames at a time;
  - the host's notes from around a movie's opening don't reach the log.
  Lip figures must come from the one offline scorer (`liptwo.py`).
- **Map layers near the far plane on GLCore** (znkd-sky review, 2026-12-05). `MapLayers.cs:99` places layers at
  far×0.99, and znkd-sky raised the far clip to 65,536–200,000. On GLCore's D24 depth buffer at a far of 131,072,
  that 1% gap (1,311 units) is smaller than one depth step there (about 2,048 units), so layers can merge into the
  far plane in wide scenes. Vulkan is unaffected. Check a wide scene on GLCore. If the layers merge, put them at a
  fixed depth or raise the near plane. (The review's other item, a property test of `EffectiveRenderOrder` against a
  port of ffx-prender's `sort.rs` `compare`, is done: `MapRenderOrderTests.cs`, landed f519b01 with bsil-holes.)
- **Battle effects' animated textures lose frames at higher game speed** (owner, 2026-12-04: "the faster the
  speed, the fewer frames of the texture are drawn, so it gets more framier"). At x2 and 60 fps every game frame
  should still be drawn, at x4 and 120 fps the same, and so on. Likely cause: FFXU draws the effects only from the
  newest game update it decoded (`EffectDrawView.Tick`, `fresh = decoded != _seen`), so at xN with N game updates
  between two drawn frames, N-1 texture frames are never shown; the game's own texture-animation step may also be
  tied to its update, not to time. Find out which: count the game updates between drawn frames at x1/x2/x4 on
  x-left with the fps limit at 60/120/240, and the texture frame drawn each time. The fix makes texture animation
  frames follow the game's time and drawn time together (drawn at the frame that matches each drawn moment), or
  shows each game update when the frame budget allows. **Group with:** B19 room-animations' follow-up (the same
  `textureAnimation` timing for rooms) or the movie-speed lane's time work.

## The game's memory

- **Carry the host heap fix** (the owner, 2026-12-04: "yes"): landed 37c7a0c (lane `heap-fix`, agy1), with the
  review's follow-ups in e1abb79.

- **Classic subtitles the same as Remastered** (owner, 2026-12-10 13:5x: "the subtitles for classic view should be the
  same as those for remastered view"). **Lane B216 `classic-subtitles`** (glm-5.4; brief
  `docs/lanes/briefs/B216-classic-subtitles.md`): B200's heavy style, B154's band and B167's name gap apply in both
  looks. **Landed 5582c41a** (e3458813; agy Neon review: land, no fixes; 13/13 style lines equal, 126/126 tests,
  cost flat, sweep 3/3); owner check 204. Nits: the `MessageView.cs:1645` comment still says "(Remastered bare
  lines)"; `BlitzSelfTest.cs:918-920` samples `gcLast` before its warm-up frame.

## Effects

- **The opening's fire (lane B59 `intro-fire`): landed 1f23496** (owner check 58; Opus-high review fixed 1: the
  fire detector turned the S.S. Liki's nine square lamp cards (`slik04`, developer save 12) into flames; it now
  keeps only cards at least 1.15 times taller than wide). GPU +0.557 ms at the campfire, main thread +0.148 ms. Left:
  - Detected braziers draw the new flame on top of the game's card, which still shows; only `znkd06-fp0` is a real
    replacement. Kilika's temple has 12 cards and hits the 10-fire cap. **Done** (B65 `look-fixes`, landed e9181c8,
    owner check 62): detected fires hide the game's card, cap 12; the light reaches 30 (GPU +0.594 → +0.483 ms).
    Left: a room with more than 12 fires keeps the game's card on the extras (none seen).
  - The opening map `znkd06` has no texture animations, so the campfire itself (an effect flipbook) still steps
    above ×1 in Classic or with `--fire=off`; the texture cross-fade is sound (no allocation at ×1, one pooled
    RenderTexture per animation, freed on room change).
  - Cost: most of the GPU is the firelight pass, a 112-unit cube that covers the screen at the campfire with a depth
    load per pixel. Cheaper if needed: a light radius around 20, or a half-resolution light.
  - Opening pyreflies density: done by lane B79 `intro-pyreflies` (landed 89d67ac0): one Remastered pyrefly for each
    of the game's own (4-6 near, 1-2 far, 3-4 after the cut), following the game's cards.
- **B79 intro-pyreflies follow-ups** (review 84934bee; survey in `Runtime/Effects/README.md`):
  - The same 1:1 tracking for the other cheap field pyrefly emitters (174 programs across 26 maps: the rest of
    `znkd06`, Zanarkand ruins and Dome, Farplane, Cavern of the Stolen Fayth, Macalania, Mushroom Rock, Bevelle,
    Home, Inside Sin). Never match by the bare `14592_` texture stem (it repeats on unrelated fire and smoke).
  - Mixed field programs (13) and battle overlays (62 `magic-*` and `et_battle.bin` part `0x58`) need per-draw
    texture-filtered skipping in `EffectDrawView`, not whole-effect skips.
  - Other looks, not wisps: Macalania's diamond motes, the Farplane's ribbons, the aurora curtains, Guadosalam's orbs.
  - A Settings › Graphics row for the fire (only `--fire=off` today).
- **B113 relief-strength follow-ups** (landed 60d67be7; review `.scratch/relief-strength/REVIEW.md`, owner check 112):
  - ~~`FloraJointPlants` still scatters grass and fern tufts indoors (56 in klyt10, 1209 in bsyt00).~~ Done by B126
    `indoor-tufts` (landed 13c06381, owner check 122): one rule, `PathPavingRules.ComputeJointPlantDensityScale`
    (natural room and `IndoorFactor` < 0.85); census 224 rooms, 113 → 13 with joint plants, 0 natural-outdoor
    regressions. Follow-ups: `FloraVines.Clear()` doesn't reset `BuildMs` (R12); an EditMode assertion that
    `FloraJointPlants.Clear()` resets `BuildMs`.
- **B109 pyrefly-count follow-ups** (landed 77d3168e; review on `lane/pyrefly-count`, owner check 111):
  - Optional CPU polish: Burst-compile `PyreSmoke.Build`/`EmitRibbon`. At the 192-fly cap the main thread is
    8.67 ms mean but 10.68 / 12.48 ms p95/p99 on Mono.
  - `FxSelfTest._gpuMeasured` collects samples from every memory-clock segment, not only the clock-filtered ones
    `Tally()` uses.

- **Strip the underwater screen texture; FFXU's own underwater effect instead** (owner, 2026-12-05). **Landed
  2e032c8** (review: land with follow-ups, 7afd9e1). Remastered hides the overlay in the Besaid fight and at Baaj and
  draws our water (fog starts at 6 m). Classic and Off keep the game's. Owner check 52. Left: cost self-test recorded
  the frame gap, not main-thread work; other scenes' overlay ids (S.S. Liki, Moonflow, Via Purifico, Gagazet); a
  lighter Besaid fight; gate `--underwater-debug` on a dev build. Test with the owner's save 30
  (`.scratch/owner-2026-12-05/baaj-underwater/`).
- **Every 3D animation smooth, never stepping at the game's 30 Hz** (owner, 2026-12-05: "ALL 3d animations like
  that should be converted / handled in a proper modern way"). Example: the rocks that fall in Baaj before the
  Sahagin (save 30) move in 30 fps steps. Characters are already interpolated between updates; map objects, falling
  props, effects and any other animated mesh must be too (at every speed, ×1 included), with real cuts and warps
  still cutting. Find every path that draws a game-animated mesh at its newest pose only, and blend it like the
  characters'. Group with "3D objects animate in steps too" (World and movies) and the game-frames work (53bca66).
  **Done** (B36 smooth-3d, landed f37d6e6 after an Opus review; owner check 32): effects blend between updates at ×1
  too (B27 did only above ×1); map objects, characters, cloth, ragdolls and pyreflies already did. A respawned
  particle is drawn where the game has it, per particle; UVs and flipbook frames step on purpose. Save 30's rocks: still
  on 66% of moving frames before, 16% after; the rest is the host's own slow updates (the Baaj cadence entry).
  `--no-smooth-3d` for comparison. Cost +0.72 ms a frame in an effect-heavy room (Kilika, ~9.5k effect vertices), small
  in Besaid; a cheaper upload is the follow-up line the review added. Map-object blending wasn't seen moving in a
  room yet (none moved in the rooms tried).
  - Lane B36 (smooth-3d) blends the effects at ×1 too. Its cost in heavy rooms: Kilika (developer save 15, about
    9.5k effect vertices) +0.72 ms a frame on minus off, exclusive, after the review's fix (+1.18 before it). What
    is left is two copies of every vertex per new capture (the blend's kept copy and the GPU starts) plus the second
    vertex channel set in the upload. A cheaper form: keep the GPU starts as the last capture's own mesh buffer
    (swap two meshes, or `SetVertexBufferData` on a start stream) instead of copying, and match draws once per
    capture rather than per vertex. Only worth it if Kilika-like rooms show in a frame-time budget.
- **Baaj's fish-men are the Sahagin** (owner, 2026-12-05): name them so in notes and checks.

- **Baaj's underwater scene at speed** (owner check 13's question, answered 2026-12-05). The owner's save 30 reaches
  the fish-men scene underwater in Baaj Temple after a short walk forward. A read-only copy is in
  `.scratch/owner-2026-12-05/baaj-underwater/ffx_030-baaj-underwater` (hand it to a run with `--loadpack`, never edit
  it, delete the x-left copy after use). Check its texture animations and effects at ×2 and ×4 with the smooth-picture
  work (53bca66) and lane N3's missing effect frames.
  **Cadence measured** (lane smooth-3d, 2026-12-05, save 30 at ×1 on x-left): over the rock fall (about 7.4 s) the host
  makes 12.8-13.1 updates a second, update_ms mean 44 and p95 181-200, 2.3 ticks an update. In its slowest 2 s it makes
  3.5 updates a second at about 177 ms each (8 ticks an update), against about 22 ms over the whole run. The same
  before and after smooth-3d's blend, so the host's own update is slow there, not the drawing. With the ×1 blend the
  rocks glide for about 8 frames, then wait for the next host update. **Give to:** the Baaj host-speed work (above,
  "Baaj ... at speed", N3 host-cost).
- **The Destruction Sphere's pedestal shows a ghost arm** (owner, build 016; fx-reflections didn't reach it). The
  framebuffer-copy flip (fx-reflections, landed 0f7cc0e) fixed the effects it reached (Valefor's encounter, Ammes,
  save 4), but the pedestal scene needs a save there: the owner's save 8 is the cloister entrance (`bsyt01`).
  Needs: an owner save at the Besaid pedestal, or a developer save or map jump that reaches it with the sphere
  placed.
- **Esc sometimes doesn't open the PC menu during a movie** (audio-buses round 4, 2026-12-05; intermittent). The
  movie self-test `--media-menu-pause` (save 22) failed with "the Esc menu did not open (route OpenMenu)". Esc was
  sent, the route said OpenMenu just before and 2 s after, and the game didn't pause. On the same player (lane
  audio-buses at d83ce6d) the run with the new buses passed and the run with `--media-whole-mix` failed, so it
  doesn't depend on the mix. **→ lane B212 `esc-movie`** (glm-5.4, started 2026-12-10 13:5x). **Landed f3ff5ea9**
  (owner check 207; Sonnet review: land with follow-ups, 1 fix 28097a42 `repeat-run.sh --player` case). Cause: FFXU
  read its keys before the focus regain, so the first Esc after a focus flap was lost; the self-test's keyboard was
  added while unfocused. Fix: `GameHost.Focused` settles on first read; `--focus-drop` 6/6 fail → 9/9 pass, 20
  natural pass; EditMode 178/178. Follow-ups: per-frame cost unmeasured on a player; `--selftest-cloister-manual
  --devsave=7` fails before any key on 119 ("hidden focusable controls present at field-ready (4)"). Leads were, in
  `PauseView`'s input code:
  - since cutscene-skip (0a38773), `if (escape && _skip.Active) { CancelSkip(...); return; }` eats an Esc while a
    skip is active;
  - `GameInput.OwnKey`/`WithholdUntilReleased` may hold Esc;
  - the self-test's synthetic keyboard may not be `Keyboard.current` on the frame PauseView polls.
  Reproduce by running the same test several times on ffxu-dev, then fix and add a repeat-run check. Players may see
  it as an Esc press that does nothing during a movie.
- **A faint green streak at the top of the battle intro** (screen-passes, 2026-12-05). In the devsave 7 battle
  (3,0,0), during the battle camera's opening sweep, a thin green streak shows along the top. It shows in
  Remastered around frames r116-132, and briefly in Classic around f108-112. It's part of the battle scene, not the
  shatter: it was already there in round 8, before the smear fix. Pictures: `.scratch/landed/screen-passes/b23/tail/
  sheet-green-streak-round8.png`. Check it against the game's own intro. If the game doesn't show it, it may be a
  sky or far layer drawn past its range (see the GLCore far-plane item above).
- **Cutscene skip follow-ups** (re-review of eb99f9f, landed 0a38773):
  - **Medium, self-test only.** `CutsceneSkipSelfTest.cs:118`: the progress key hashes `World.EventFrame`, which
    goes up every update while an event runs. A dialogue box that never advances still changes it, so the 5 s
    stall check misses it and only the 180 s timeout fires. Drop EventFrame, or hash the event's id instead.
  - **Checked by the lead:** a Confirm press held past its line can't pick a choice's default. The game's choice
    handler `TOFuncPadMessageSelect` (0x008b64e0, ported `ffx_system::tolib::func_pad_message_select`) confirms
    only on the trigger word `0x025d09d4`, a press edge, so a held key doesn't confirm again.
  - **Nits:**
    - choosing ×8 by hand during a skip still restores the earlier speed when the skip ends;
    - while the window is unfocused, ×8 keeps running with no taps until control returns.

## Follow-ups from reviews landed 2026-12-06 evening (B92, B98, B100)

- **B92 multipart-battle** (e66b331e): the dev battle-win in a forced-loss boss turns it into a win (dev only);
  `--selftest-multipart` should skip scripted tutorial battles (Garuda 8,0,4) with a clear message, not a timeout.
  B85 (FXBV layout, `CtbBar.Targetable`) and B91 (one `ffxu.state.battlers`) merge it in their lanes.
- **B98 msg-skip** (20f994da): `MessageSkip.DecidePress` / `EffectiveLock*` / `WindowKind` are used only by
  `MsgSkipTests`, so the tests check copies of the rule, not the live path: route the live code through them.
  `--selftest-ux --devsave=7` stalls at the save-sphere choice on hidden x-boss (Fast and Classic alike).
  **→ lane B213 `selftest-fixes`** (glm-5.4, with B92's multipart skip and the cutscene stall key). **Landed
  a2c10c3d** (d424dd1a; agy Neon review: land with follow-ups, no fixes; no owner check). The cutscene-skip
  self-test's progress key is state only (a planted stall fails in 18 s, was 189 s); `--selftest-multipart` on a
  scripted battle ends `SKIP`, exit 0; `--selftest-ux --devsave=7` already passed since B135; the unused C# copy of
  the message-skip rule removed (the native `msg_skip.rs` tests carry the same vectors). Full EditMode 2755/0/17,
  review 86/86, sweep 3/3. Follow-ups: live `CutsceneSkip.cs:338` mixes `EventFrame` into its stall key, so the
  10 s tutorial stall stop never fires (sent to B215); reset `GameInput.DroppedTapScan` in `RealDataIsolation`.
- **B100 kilika-flora** (37ac64f7), from its review (`.scratch/landed/kilika-flora/REVIEW.md`):
  1. genk00 #91 (axis share .637, band share .136) still counts as a made floor: one real ground part gets no grass.
  2. The town gate `IsNaturalRoom` now calls bika03, guad06, mcfr13, ptkl06, ptkl16, nagi00 (Calm Lands) and mcfr00
     towns; check them with owner saves or a walk before changing the rule (RULES: fix the rule for every room).
  3. Done by B113 `relief-strength` (landed 60d67be7): mihn00's stippled patch went from 26.8k to 2.1k pixels with
     the band-pass relief bake (owner check 112).
  4. klyt00 room setup with the rules on: 51.5-62.1 ms main-thread work vs 38.6-41.3 ms off, in the room's first
     0.6 s (once per room; cause not isolated). **→ lane B215 `skip-nits`** (glm-5.4).
     **Landed 6f22d7bf** (B215, owner check 213; glm54 high review: land with follow-ups, 2 fixes ae933627 one-
     component attributes / 23246338 colour without alpha, 7 tests). A speed picked by hand during a skip stays; the
     skip holds while unfocused; the flora mesh read runs on the set-up worker (read step 8.9/3.2/4.7/15.0/2.5 → about
     1.6 ms); GcPauseWatch (off by default). 168/168, sweep 3/3. Follow-ups: snapshots undisposed on quit with a
     worker running; cancelled set-up holds snapshots until the worker ends; a throwing worker costs the room its
     foliage (fall back to the main thread); GetVertexAttributes per mesh for one dev log line; cloister skip and
     mini-game hold could use NoteHandSpeed; signed-byte normals one float step off.
     **Flaky test (release 141, 2026-12-12 14:21):** `GcPauseWatchTests.TheWatchSeesACollectionItRunsThrough` saw
     0 pauses once in a full EditMode run (passed 08:21, 11:21 and on the rerun). Likely cause: the Lowest-priority
     spinner reads its first `GC.CollectionCount` after the test's collect on a busy box. Fix: Start waits until the
     spinner has taken its first count (or the test waits on a ready flag), plus a test that fails without it.
     **Flaked again (release 164, 2026-12-14 05:31, load 16):** 0 seen after the test's fixed 50 ms; 3/3 alone.
     **Fixed (lead, 296255821):** the test waits up to 2 s for the spinner's count after the collect.
     **Fixed (lead, 2026-12-12):** `Start` waits (at most 2 s) for the spinner's first count; test
     `StartWaitsForTheSpinnersFirstCount` delays that count 300 ms and fails without the wait (1 failed
     with it removed, 11/11 with it).
     **Done by B327 `gcpause-test` (landed cdae6483c;** glm54 lane, glm54 review: land with follow-ups, 2 test fixes
     0caa5b737 / 9ea777816): the Step logic is tested without threads (9 broken Steps each fail 3-8 tests), the
     smoke test skips only when the spinner took no long-stall turn after the collect, the floor pinned at 0.2 ms.
     Follow-up (player change): the spinner doesn't time the gap between two turns, so a stop landing there is
     missed (probe: 98/100; 100/100 with each turn timed from the previous turn's last reading).
  5. `--shot` with `--loadpack` writes black pictures (release 067 player). Done by B133 `alloc-counter` (landed
     02ff1346): the shot waits for the loaded room (bsil00 98.5% non-black).
  6. `--selftest-aspects --aspect-scene=battle --battle=8,0,4` fails ("the battle's command menu never came"), on 067
     too: not a regression.
  7. The bench's GC counter is invalid in this player flavour, so allocation per frame can't be measured with it.
     Done by B133 `alloc-counter` (landed 02ff1346): one counter, `AllocCounter`, for every check.
- **B107 drops-3d, owner 2026-12-06 22:05** ("3D spoils: also show them in Classic? Add the game's 2D item icons
  beside items (option B)?": "Yes"): B107 landed 193e5775 (owner check 105). The follow-up lane turns the turning 3D
  spoils on in Classic too and draws the game's own 2D item icons beside item rows (read at run time from the
  player's game, never shipped). Classic is not one flag: `SpoilsModelRules.Enabled` and `Label`
  (`SpoilsModel.cs:176-190`), the Settings row locked in Classic (`OptionsPanel.cs:341-343`), three tests, the README
  and the brief. The same lane takes the review's other follow-ups (`.scratch/landed/drops-3d/REVIEW.md`):
  1. The results screen allocates about 1.4 KB per rendered frame, spoils on or off (`BattleEndView` or the host's
     frame); `--drops-3d-cost` measures it.
  2. Captions cut short on tiles under 64 px (six members and six pieces at 16:9 give 52 px): shorter labels or none.
  3. The resting-camera fallback never ran live (`SpoilsModelStage.cs:246-260`): delete it or force it once in the
     self-test.
  4. The layout test is a hand model of the panel (`Spoils3DTests.cs:116-191`) and missed the tray-over-rows bug:
     test the real panel.
  **Done by B121 `spoils-classic`, landed e072f91c** (owner check 120; agy Gemini 4 Neon review: land with
  follow-ups, 7 fixes). Items 1-3 done (results screen ~1.37 KB → 161 B per frame; captions dropped under 64 px;
  the fallback ran live). Left, from `.scratch/landed/spoils-classic/REVIEW.md`:
  1. The results screen still allocates about 161 B per frame (about 96 B `SaveController.Tick`, about 64 B from
     `pause-info`, `char-shadows` and `weapon-group`), plus about 48 B in Classic with spoils on.
  2. `FfxGame._snapshotResult` and `ReadSnapshots` are dead since `SnapshotsHeld` moved to `ReadSnapshotTiming`.
- **B125 test-isolation, landed 0b1f84ff** (agy Gemini 4 Neon review: land, 5 fixes). EditMode runs use a temporary
  data folder per test, and a check fails the run if the real data folder changed. Until every open lane merges
  `ffxu-dev`, a pre-B125 EditMode run (or a live player on the default data folder) that writes `settings.json` can
  still trip the check on a shared machine.
- **B117 formation** (ed6bf998), from its agy review (`.scratch/landed/formation/REVIEW.md`, 4 fixes):
  1. A read-only `ffxu.state.formation` table for Lua mods (open, active and reserve rows, cursor, pending pick) in
     the next mod API version.
  2. The game's own keyboard quirk: the mouse refuses a locked (`PlyFix`) member, but the keyboard and pad go straight
     to the game, which swaps it anyway. Leave it unless a story save shows a visible mismatch.
- **B91 lua-api-2** (1bf846c4), from its agy review (`.scratch/landed/lua-api-2/REVIEW.md`, 6 fixes):
  1. `ModWindows._images` keeps a mod's textures until the file changes or the host closes: evict them when a mod is
     unloaded or stops using an image.
  2. `ModHost.ReadWindow` changes an existing window in place while it parses, so a `pcall`-caught bad item leaves
     earlier fields changed: parse into a copy, then swap.
  3. `FfxuKeys.ModConflict` checks saved keys, not `--bind=` command-line overrides.
- **Self-test taps and windowed `--size`: done by B118 `test-timing`, landed 43de827d** (agy Gemini 4 Neon
  review: land, 2 fixes: `--fps-cap` only in non-benchmark self-tests, LiveLook disposes its device on a timeout).
  `SelfTestInput` taps in real seconds (16 self-tests moved), `--fps-cap=N` for slow-box checks (cameras PASS at
  15 fps), and windowed x-left runs honour `--size` (KWin clamps a window larger than the work area to 1861×1024).
  Left: `OpsCamerasQuickTest` waits `Seconds(1)` after leaving Free instead of polling the update, as
  `OpsCamerasTest` does.

## Owner requests 2026-12-14

- **Monster Arena screens:** B289 `arena-ui` landed ca13c078a (agy Neon review: land with follow-ups, fix 0fd6b8d75:
  self-check seeder dev-build only, pager shown on non-arena `sa_menu` screens (Help, Sphere Monitor), driver blocked
  on focus loss and all owned taps cleared on player input, capture counts capped at 10). Owner check 268.
  Follow-ups: (a) switch B291's `capture.rs` onto `arena_captures::read_table_and_captures` and gate
  `ffxu_capture_record` on a valid save (it can report valid on the title screen); (b) live-check the Sphere Monitor
  (`sa_menu` 11) on a Luca save with bought spheres.
- **Capture helper mod:** B291 `capture-helper` landed e0fe98e15 (Opus-high review: land with follow-ups, fix
  d2ab9310c: 12 px gap before bar numbers in every padded mod window, NativeExportsTests checks every DllImport is
  exported). Owner check 267. Follow-ups: (a) merge B290 (API 12) with B291 (API 13) keeping CurrentApi, both doc
  sections and both FirstApi gates; (b) one arena reader: B289's, B291 switches to it; (c) damage numbers overlap
  the "Captured n/10" labels; (d) no airship species counter (that screen is the game's Flash); (e) self-check
  grants are gated by their command-line flag, not the build type (all of them: one change for all).
- **Mod-loader garbage:** total frame GC rises ~0.9 -> 2.0 KB/frame whenever any extra Lua mod runs, even when the
  mod itself allocates 0 B (B291 and B270 cost runs). Find and remove the per-mod per-frame allocation.
- **Grant AP debug mod in the pause/F10 menu, a mod menu that scales to many mods:** lane B290 `mod-actions` (Opus,
  Mod API 12; cheat actions only with `cheats = true` and Settings › Mods › "Allow cheat mods"). **Landed
  5db202f89** (cb3b44d67; Opus review: land with follow-ups, fixes 59e7db291 refuse on the save screen/save write,
  8781c8d97 pending tickets never forgotten, refuse at 32, 8aeb0a3a1 docs API 13); POSTLAND OK (native clippy,
  build, install, tests, compile, filtered EditMode). Owner check 274. Follow-ups: an explicit cutscene/event-worker
  refusal for grant_ap (map jump's gate) if wanted stricter; the grant-ap mod refreshes action names after a load;
  a one-time warning toast when cheat mods are allowed; an Api12 test for a menu action past the event budget.
- **FFX-2 models for Yuna and/or Rikku** (option to swap in their FFX-2 models from the owner's `FFX2_Data.vbf`):
  lane B302 `x2-models` (agy Neon), feasibility first (formats, skeletons, one dev-only test), then the option.
- **Tutorial helper machines' UI** (the machines/consoles around the world that give tutorials): lane B304
  `tutorial-machines` (agy Neon, started 2026-12-14 after B289 landed): survey first, then build the screens FFXU
  doesn't draw, the B289 way. **Landed f9bbec1d3** (e51469d3c; Opus-high review: land with follow-ups, 3 fixes:
  diagram textures freed on page close cead2dc74, monitor-pick skip grace resets on title/battle/room/load
  ae1877d53, B289 arena=help self-test waits for the screen 234738871; native 709/0/4, EditMode 72/72, sweep 3/3).
  Follow-ups: (a) a diagram's first show costs 1-5 ms on the main thread (crop, flip, mip upload): move to a worker
  or drop the mips; (b) remove the stale `#[allow(dead_code)]` on `SBIN_HELP` and the second `getters_table` read
  in `arena.rs`; (c) no live check that a monitor-picked tutorial plays with "Story tutorials: Skip" on (owner
  check 279); (d) self-tests that send Confirm on a timer should wait for the screen's own state (class fix).
- **B278 ragdoll-crash:** landed 0c6667299 (Opus-high review: land with follow-ups, fix 93e52dfd0; your save 284
  7/7 + 1 Classic with no crash, was 2/7). Follow-ups: a native PhysX capture if a collideStep crash ever recurs;
  drop the unused `RagdollGuard.Append`. Owner check 261.
- **B284 reserve-weapons:** landed be462c586 (Opus-high review: land with follow-ups, fix fa8740a91 win-battle leak
  check, 10 made = 10 destroyed; native 574/0/2, EditMode 112/112, sweep 3/3). Owner check 262. Follow-ups: the
  brief's "BattleMenu" filter matches no test class; `PointsCache` is static (main thread only); `PlaceReserveGear`
  runs every frame (0.033 ms); up to 24 unused models kept hidden per battle.
- **B287 load-followups:** landed a065dc3c8 (agy Neon lane, self-checked, no independent review): LoadingScreen
  clears on GameStopped (fde2dea29); ResultsLoadFlashTest waits for the foliage reveal's done signal, capped at
  6 s (13c1790b1); 112/112, x-boss 2/2. Owner check 263. Independent review (Opus medium, after the fact): land,
  1 fix 11fb2ddc6 (a reveal wait that hits its 6 s cap now fails the self-test instead of passing); GameStopped clear
  confirmed correct; 114/114, x-boss PASS. Landed 3f0aac1f8.

## Build tooling

- **B303 build-waits:** landed 0187eff68 (Kiro lane, agy Neon review: land, 8 fixes 506cbea5d/f6dc71beb/30151b11e/
  88fffb600). `tools/native.sh test` compiles with `--no-run` under the shared target lock, copies the test binaries
  to a private folder, releases the lock, then runs the copies (`native/test_runner.py`): another checkout's clippy
  or build no longer waits for a 5-6 min test run. Same 679 tests in the same order, same output lines and exit codes.
  Follow-ups: one combined failure summary when unit and doc tests both fail under `--no-fail-fast`; a future
  `CARGO_BIN_EXE_*` or dylib test dependency would need copying too (none today).
- **release.sh menu-open busy-box excuse (release 221, 2026-12-17):** the x-boss check failed both tries on the bug
  report's longest frame (21.4 ms, gate 18 ms). release.sh excuses only the `open_cold`/`open_warm` gates on a busy
  x-boss, so no `.ok` was written. The lead reran on x-left `--exclusive` (player 1afc1bf48): try 1 cold open 9.3 ms
  (gate 6), tries 2 and 3 PASS (cold 5.6/4.0, warm 1.7/2.2, bug report 15.5/13.9 ms); logged as a timing flake and
  the pass marker written by hand. Fix: let the busy-box rule cover the `bug_report` gate too, or rerun the check on
  x-left by itself, so a flake no longer needs a hand-written marker.

## Multiplayer rules to copy (from ffx-multiplayer)

- Batch 35 (mod main d466ceb, 2026-12-14): an unexpected exception on a network thread becomes a logged link
  failure and a normal redial, never a process exit. Copy when FFXU's battle-sync lane starts. No wire change.
- Batch 36 (mod main 2714c5a, 2026-12-14; no wire change; adopt only when FFXU runs Rally or the fiend host):
  (1) in a fiend-touch battle the touched player counts as near for Rally (arrival 0), the host decides, the plan
  rides in the Start; (2) a fiend host losing host on a legacy (non-handover) HostChanged sends one empty sticky
  FiendSet; (3) a network write-thread exception becomes a plain-text link fault, not a crash.

## Owner bug reports 2026-12-13 17:28 - 2026-12-14 00:45 (30, builds 151-159)

Read-only copies in `.scratch/owner-2026-12-14/reports/<name>/` (the `last-save/` folders are never loaded by lanes).

- **HP labels over non-targets** (bika00_a 1739 "??? 1/1", hiku15 1952 Magic Urn and Cid, stbv00 2100 Magic Urn,
  bvyt00_a 1958 Fire Rifles) → **lane B292 `battle-bars`** (Opus high).
  Reviewed (Opus high): land with follow-ups at 16bd2c343; landed 1c0d4ee28. Follow-ups: (a) make the `ModRuntime.Battlers`
  filter an internal static so a test covers the call site; (b) modding docs: a party member a script takes out of
  the fight also leaves `ffxu.state.battlers`. Owner check 270.
- **Triangle menu headers wrap on wide windows** (bika01 1750/1751, stbv01 2124) **and Overdrive page arrow keys**
  (bika01 1745) → **lane B293 `menu-lines`** (agy Neon).
  Reviewed (Opus high): land with follow-ups at d824631ee; landed 1f688ccca. Follow-ups: (a) the Overdrive cost sample's `gc_bytes`
  counts the whole frame (upper bound); (b) the header census covers 30-200%, only one test goes to 27%;
  (c) held-arrow repeat on the Overdrive grid not tried on a physical pad. Owner check 271.
- **Second message page closes after ~200 ms** (nagi00 2214, at 2×) → **lane B294 `dialogue-pages`** (Opus high).
  Landed 15bab781f. Reviewed (Opus high): land with follow-ups, 1 fix 39a95668a (the voice hold no longer slows the
  cutscene skip); per-page lock 9/9 pages at ×1/×2; native 696/0, EditMode 145/145, sweep 3/3. Follow-ups: (a) the
  voice hold isn't limited to eligible dialogue (menus/tutorials too, bounded); (b) MsgPagesTest flags the game's own
  short voiced lines as FAST; (c) ×2 voiced scenes run ~2 s longer (by design; owner call). Owner check 273.
- Queued (briefs to write when a slot frees, in this order):
  - **B295 `flora-wrong-places`**: greenery on Oasis sand (bika00 1741), flora in Via Purifico and blocking the
    Two Fates view (bvyt10 2017/2018); Remastered only. Fix the class (natural-room/sand/stone rules, census).
    Landed 4a9323e6d (Opus lane; Opus-high review: land with follow-ups, README fix 275050a00; 22 census rooms
    change, all right; 228/228, sweep 3/3, bika00 GPU −0.22/−0.49 ms). Follow-ups: (a) census sea column uses
    offline indoor factors; (b) R12 indoor factor wobbles on mcyt02; (c) sand test also passes pale planks/paving;
    (d) no shader-math test for the near-camera fade's .40/.70. Owner check 272.
  - **B296 `water-looks`**: Oasis water should reflect the trees (bika00 1737); flashing water clouds/foam where
    waterfalls meet water (bvyt00 1957, bvyt10 2018_2). **Landed 0e6aab77f** (49b6e17f5; Opus-high review: land
    with follow-ups, no fixes). Follow-ups: (a) the paired-quad growth rule also reaches Shiva/Anima summon
    cross-fades (mcyt06) and one azit03 fire, which now draw whole one update earlier (owner check 277 item 3);
    (b) WaterSelfTest.Warp waits for PlayerControl, so znkd07/bvyt10 (rooms that open in a cutscene) time out, also
    in 164: settle on "room shown" instead.
  - **B297 `minimap-fixes`**: Al Bhed primers on the minimap (bika02 1816); minimap gone after leaving Home's
    small primer room (azit03 1915). **Landed 12f893c9b** (3af2cc3c5; Opus review: land with follow-ups, fixes
    89c398da8: census pins the 25 placed primers (Primer VIII is given by Rin in mihn0300, never placed), kami0100
    named the Thunder Plains agency, marker counts sized from the enum); POSTLAND OK. Owner check 275. Nits left:
    `hides_when_taken` accepts any later `ChrHide 1` in e0; `--map-shots` taps F3 first (booster toast fade).
  - **B298 `model-looks`** (Opus high, started 2026-12-14): Rikku's braids/tassels without hair physics (maca04 1728, azit04 1925 picture; B251
    gave them pins, not physics); Jecht not fully drawn (znkd03 1735); Bahamut's wheel at his feet in his idle
    pose (nagi00 2309); azit04 walls drawn wrong (azit04 1924). **Landed 4f8cd05c6** (43b17de11; Opus medium
    review: land with follow-ups, fix 23f10b071 clip rigid parts resolve their base once); POSTLAND OK. Owner check
    276. Braids/tassels physics → B305. Follow-ups: Jecht in znkd03 has no live picture (no devsave reaches story
    1630); a faded actor now draws over another character's hair cards in front of it (watch story fades with two
    characters close together).
  - **B299 `blitz-setup-2`**: set-up screen players wrongly coloured as selected, alignment (bltz02 2221, 2219
    subtitles); the mark comparison table to the bottom-right quadrant, "Set Mark" text aligned (bltz02 2225).
    **Landed 35e97b718** (95b854a1c; Opus-medium review: land with follow-ups, no fixes; filtered EditMode 190/190,
    sweep 3/3). Follow-ups: (a) a small left pad for Positions/Set Mark names at 50-70% Interface scale (owner's
    call); (b) at 4:3 a card taller than ~270 px stays bottom-right over the right of the bottom panel; (c) a
    `--blitz-menus` step for the bracket page; (d) the >6-player colour case needs a bigger-team save; (e) no test
    pins the pitched→unpitched translate reset in MessageView; (f) no live run of a coloured choice outside Blitzball.
  - **B300 `battle-fx-2`**: YKT-63 Thrust Kick doesn't animate the removal (bvyt00_a 2000); Rikku's flame weapon
    fire too big and off the hand in Remastered (mtgz01_a 2358; B276 did Auron's).
  - **B301 `cloister-shiva`**: Macalania cloister skip not offered after the Seymour fight from a save before it
    (mcyt05 0045; B268 landed in 159, so this is on the fixed code). Landed 1a4a3cd98 (agy, review agy: land with
    follow-ups). Follow-ups: (a) quick win: `FfxuKeys.DisableFocusRecursive(colRightScroll)` at
    `UI/FieldMenu/StatusPage.cs:170` (focus leak from 64f83d56c, breaks `--selftest-cloister-manual --devsave=7`);
    (b) gate `CloisterSelfTest.Install()` and `CloisterManualSelfTest.Install()` on `BuildFlavor.IsDev`;
    (c) harden the self-test settle loop (`CloisterSelfTest.cs:807-813`).
  - **Rin's shop blank** (hiku05 1934): worked after a restart on build 155 (hiku05 1939). Not reproduced; recheck.

## Waiting for the owner to recheck

Every check that waits on the owner is also listed in `docs/lanes/OWNER-CHECKS.md`, the list they work through.

- **The cloister doors' "wall"** (owner, build 017-020: "a wall there, and Tidus runs through it"). Lane
  `cloister-doors` (2026-12-04) found that stock ffxu-dev (5d4721e) swings both door panels (objects 6 and 7)
  open about their hinges, on the game's own matrix, within one update. Tidus crosses the doorway 0.37 s after
  they're fully open, so it couldn't reproduce the wall. Build 020's player has no doorway capture, so whether
  020 showed it is unknown. Its notes, stills and diagnostics patch are in `.scratch/landed/cloister-doors`.
  **Next:** the owner rechecks in a current build. If the wall is still there, reopen this with the camera angle
  and the moment it shows.

## Assigned elsewhere (kept here until landed)

- **The opening Zanarkand movie's natural end** (N2's review, 2026-12-04): `OPL_us` (movie 88, event `znkd0801`)
  takes the same voice read as Luca's, so the N2 fix covers it, but no developer save reaches the prologue: save 22
  stands in. Check it on the first real run through the prologue (a New Game test, or a save made there).
- **The underwater battle overlay stutters at high fps** (owner, 2026-12-03): given to lane R1 (fx-remaster), as a
  cheap correct fix now. Recreating it waits for the underwater remaster. Superseded 2026-12-05: the owner wants
  the overlay stripped and replaced (Effects, "Strip the underwater screen texture").
- **Close the sweep to at least 100/110** (owner, 2026-12-03): lane B15 (classic-fidelity), 2026-12-04.

## Found while landing B7 (2026-12-04)

- **A 3-4 ms spike on the first frame after the game parks** (B7's review, x-left GPU). In `StateView3D` and
  `Effects`, with or without the menu; it shows as a slow menu open. Goes to the world and effects owners (R1's
  follow-up, or a world-fixes lane). R3's traces (2026-12-04) put it in the late-update scripts phase of the open
  frame, about 4.0 ms of 7.5 ms, with rendering at about 1 ms, whatever the menu's background.

- **An animation layer that survives model replacement** (owner, 2026-12-04: "with animations, would it be worth
  considering a new animation system to port stuff to? Something where if we replace the models with new models
  later, it will 'just work'"). Design first (a spec for the owner to approve), then lanes. Today FFXU copies the
  game's posed bones onto the classic model each update and blends the last two updates; that ties every pose to
  the classic skeleton's bone list. The proposal the lead gave the owner:
  1. **A canonical rig per skeleton family.** The game already shares skeletons (`chr/skl/kNNN` motion groups) and
     names each motion `character << 16 | number` with a frame and speed in the snapshot. Map each family's bones
     once onto a canonical rig (Unity Humanoid for people, a named generic rig for each monster family), with the
     rest-pose correction.
  2. **Pose retargeting by default.** Each frame, the game's pose goes onto the canonical rig, and from it onto
     whatever model is shown. A replacement model rigged to the canonical rig then moves with every motion the game
     plays, with no clips authored.
  3. **Clip overrides by the game's ids.** A content pack may register its own clip for a (character, motion); FFXU
     samples it at the game's motion frame and speed, so it stays in step with the game, which still owns position,
     timing and events.
  4. **Sampled at the drawn moment.** Poses and clips are sampled at the render time between game updates, so
     motion stays smooth at any game speed and frame rate (the "framiness at speed" items above).
  5. **Everything that reads bones goes through the rig:** weapons and attachments by named sockets, ragdolls,
     cloth, CTB portraits' head framing, effects that sample the body, the hand-back.
  Cost to check: retargeting every visible character every frame within the 100 fps budget (Burst jobs, no
  allocations). **Group with:** the speed/animation items (effect textures, 3D objects at speed).
  **Spec (B132, 2026-12-07):** `docs/superpowers/specs/2026-12-07-animation-layer-design.md`. It recommends
  canonical rigs with tool-made maps from the game's attachment points (250 of 259 people automatic) and a Burst
  retarget at the drawn moment (2-7 µs a character); Classic stays `BoneDriver`. It proposes 10 lanes and lists 8
  questions for the owner; the lanes wait for the owner's approval.
  **Landed 3aceef3b** (docs only; agy Neon review: land with follow-ups, 5 spec fixes: missed bone readers such as
  `ActorGroup`, `PortraitBody.Sample`, `LoopSubdivider` and the ragdoll get-up cycle; point counts; GPU lines and
  the unfinished pose runs qualified; the clip-lag contradiction; lane gating on Q7/Q8, with a default on every
  question; census, labelling and prototype re-run within 1-5%). Follow-ups: (a) the Echuilles battle bench
  (save 9, `--battle=9,1,0`) fails "scene did not become ready", and `--selftest-pose` on saves 7 and 22 runs to
  its 150 s limit on x-boss; (b) FFXU has no content-pack loader yet (design 11.2): decide before lane 7 whether it
  is its own lane; (c) lane 1 must take left/right from the spec's table (4.5), not the throwaway `label.py`.
  **Owner answers (2026-12-08 20:4x): all 8 as recommended** ("so basically all recommended"). Q7 yes: lane 2's
  carried ffx-state patch is approved. Q8 yes, but lane 6 (B90 `c10x` onto the layer) starts only once lip sync,
  animations and fingers on the high-detail models are fixed ("once we've figured out lip sync, animations, fingers,
  etc."). The 10 lanes are approved; lanes 1 (B156 anim-rig-maps) and 2 (B157 anim-snapshot) start now.
  **B157 `anim-snapshot` landed 92143224** (Opus lane; Opus-high review: land with follow-ups, 8 fix commits: the
  blend countdown's last 1 is still a step short, "done" is `flags & 0x10000`; the last loop parks at 1; offsets and
  widths all match the game; x-boss + x-left self-test PASS, sweep 3/3, full EditMode 2076/0/10). Follow-ups for
  lanes 3-7: weight `1 − left / max(1, hokan)` and 1 once the done bit is set (`MotionBlendSelfTest.BlendWeight`);
  lane 4 uses `MotionLength`; lanes 4-5 treat a parked last loop as finished and count steps from frames; lane 7's
  Lua `ffxu.anim` exposes the done bit; a native snapshot timing counter.
  **B156 `anim-rig-maps` landed e5275b28** (agy lane; Opus-high review: land with follow-ups, 4 fixes: inherited
  maps follow the child's own sides (5 mirrored models), toes keep a bone that moves (337/506 frozen → 0), eyes only
  under the head, chain JSON readable by JsonUtility + mirror-X stated, FORMAT 2; 16 models pass the bind-pose check,
  output byte-identical over 856 files; ffx-import tests 58+4/0, native 366/0/3). Follow-ups: doctor and first-run
  don't notice missing or stale rig maps; Lulu's skirt and hair aren't chains; 31 creature limb tips on the far side;
  lane 3 retargets with global rotations (static Chest/Neck helpers); `clippy -p ffx-import --all-targets` has 5 test
  lints (2 in rig.rs, 3 older in chars.rs/lib.rs) outside the `--lib --bins` gate.
  **B166 `anim-rig-seam` landed f3dbe987** (lane 3; Opus lane with its own Opus review, 5 fixes; independent
  Opus-high review: land with follow-ups, 3 fixes: shadow feet skip an unposed socket node, tests pin the pre-seam
  readers on a swapped BoneDriver and the grip on an offset socket, no missing-map warning for the 17 models the
  catalog can't map). `Runtime/Animation/` (CanonicalRig, RigMap FORMAT 2, IRigView, ClassicRigView, RigMappedView,
  RigRetarget); ragdoll grips, camera eye and size, ground shadows and blink read through it; Classic builds and
  allocates nothing new; `--rig-seam=identity` runs the mapped path live (props 0.000 from the game's place). Sweep
  3/3, native 389/0/3, EditMode 188/0/1, census 856 maps; Luca p99 rise not real over 5 interleaved pairs.
  Follow-ups: `--selftest-model-detail --md-verify-live` fails in Remastered after F7 (mesh stays smooth; also on
  build 098, not B166); `is_current_rig_file` parses each whole map; devsave 7 `--battle=8,0,4` stalls (use devsave
  12 `--battle=34,0,0`); a content-pack loader, lane 4 RigRetarget + Hips scaling, lane 8 readers.
  **B168 `anim-retarget` landed 47ac84ea** (lane 4; Opus lane; independent Opus-high review: land with follow-ups,
  2 fixes: props on the stand-in follow the B166 sockets, stand-ins share one mesh and material pair instead of
  leaking them on every trim, room change and F7). Burst RetargetJob in PoseBatch (§4.2 `K⁻¹ R(G_e) O` + child swing,
  §4.4 blend at Alpha), Hips scaled by leg length, code-built StandInHumanoid (`--anim-standin=<model>|all`). Identity
  0.0000° (EditMode), sweep 3/3 exact, filtered EditMode 230/0/1, 4 live stand-in runs PASS; Classic cost flat, all
  on the stand-in +0.04-0.13 ms mean (socket placement about +0.09 ms for 6 props), 0 B GC. Follow-ups for lanes 5-8:
  socket cost (read the job output, cache the attach relation), retarget.pack p99, NPC foot slide up to 9.5% of
  height/s (IK lane baseline), an identity test with an independent slerp reference and the single-frame 0.48°/0.52°
  NPC peaks, unmapped helpers (tail, hair).
  **B169 `anim-drawn-moment` landed 9eccc13e** (lane 5; agy lane; Opus-high review: land with follow-ups, 1 fix +
  1 test: the battle flag alone no longer cuts, which had snapped Classic cameras, cloth and effects mid-field).
  Burst element decode, retarget at the drawn moment with spherical aim and slerp past 26° at ×4, cuts and hokan as
  the game does, sockets from job globals. x-boss ×1/×4 at 60-144 fps: 0 repeats, backs or jumps; sweep 3/3 exact;
  filtered EditMode 265/0/1; stand-in work 1.98/3.13/3.51 ms vs Classic 2.40/3.72/4.27 (mean/p95/p99). Follow-ups:
  lane 7 hand IK for big NPCs' held props (n050/f099 14-15 units off), lane 8 sockets read pre-override globals and
  a non-uniform root scale (`RetargetRig.cs:510`), host cadence in battle at ×4 (late updates, `update_ms` p95
  32-50 ms), the `StateView3D.cs:2008` prop-previous guard nit, the devsave-7 room-warp "leader did not walk" flake.
  **B173 `anim-readers-2` landed aa77f3cf** (lane 8; agy lane; Opus-medium review: land with follow-ups, 1 fix +
  1 test 6c410166: classic ragdoll plans measure the stored meshes again, not the renderer's smoothed/draped mesh).
  Every §2.3 bone reader on `IRigView`: ragdolls, grip and run cycle, CTB portraits, `BodySampler`/pyreflies,
  `GameFramesMovers`, `GroundShadowView`, `LoopSubdivider`; `RetargetRigView` for stand-ins; `ClothChains` (unmapped
  helpers follow cloth or the nearest bone; never on Classic); `BodyOverride` blended before socket reads; the
  non-uniform root scale and the `ElementFrame` nit fixed. Filtered EditMode 277/0/2, sweep 3/3 exact, live x-boss
  stand-in battle PASS, stand-in work 2.361 ms vs Classic 2.912. Follow-ups (lanes 9-10): FindTip, aeon bounds and
  weapon part count still read `ActorModel`; Classic-equal fixtures should give the renderer a different mesh; x-boss
  hand-back 0.23 vs x-left 0.03; content packs need cloth-chain tables before Game cloth mode can follow PS2 points.
  **B176 `anim-b90-onto-layer` landed 5b72a35f** (lane 6; agy lane; Opus-high review: land with follow-ups, no
  fixes). `ModelRetarget.BuildRigMap` makes each c10x model a `RigMap`; `RetargetRig.BuildFromMatch` feeds
  `PoseBatch`/`RetargetJob` (drawn-moment blending, sockets); unmapped helpers follow their nearest mapped bone unless
  cloth drives them; the pairwise `RetargetOffset` path is gone from `ComputeLocalsJob`/`BoneDriver`. All B158 fixes
  kept (census 3/3, counts identical). Live jaws PASS for all 8 (Yuna found by the review on devsave 30, luca01,
  r 0.985); 0 repeats/backs/jumps at ×1/×4, 60/144 fps; sweep 3/3; +0.07 ms main vs the old path. Owner check 167
  asks whether to drop "(experimental)". Follow-ups: `HdFacesSelfTest` should sample a blended low jaw (×4 r drop is
  the test, not the models); a stand-in follower census; c10x cloth onto the layer's cloth hook; move
  `RestRotationOverrides` into the rig; a live F7 round-trip check in the release checks.

## Remaster look

- **Falling water remastered** (owner, 2026-12-05 20:54, after reporting the waterfall flashing in the Valefor and
  Garuda battle, save 51: "we should consider the waterfall an opportunity to remaster those parts of the game, too
  (falling water generally might be a good scope)"). Waterfalls, falls and spouts in fields and battle scenes, in the
  Remastered look: flowing water with foam, mist and spray where it lands, smooth at every game speed and
  frame rate. Classic stays the game's own. The flashing at ×1.5/×2 goes to lane always-1x first; its report lists
  what the falling water is made of (meshes, UV scroll, texture frames, effects), and the brief starts from that.
  Same family as the underwater look and the foliage lanes; a choice gallery (water styles) before building.
  Lane R10 `falling-water` (Opus high, brief `docs/lanes/briefs/R10-falling-water.md`, 2026-12-06 03:50): survey
  every fall, three styles in a gallery for the owner's pick, then build it with a Settings row. Step 1 (2dc30b2):
  of the falls the developer saves reach, only Besaid's are clear falling water, all effect strips (no map mesh);
  Macalania Lake Road has a thin one (mcfr04-fp15). Follow-up for `AlwaysAtOne.cs` (not R10's file): its field list
  misses Besaid's strips bsil05-fp2 and fp7, which can still step above ×1 in Classic.
  **Landed 49f36401** (owner check 80; agy review: land with follow-ups, 6 fixes: a Classic switch at >1× drew the
  falls a frame late, stale shapes after the title or F7 before leaving Besaid, mist puffs as hard discs clipped at
  the sea, tests for empty rooms and room changes, `--falling-water-cam` for fixed comparison shots, survey fixes;
  rock-backed Besaid pictures without sky, so no sky-off was needed). Cost in Besaid on x-left: GPU +0.20 ms mean
  (p99 +1.18), main thread +0.05 ms. Left (a later water lane): real flowing ribbons (flow-mapped, refracted, lit),
  ballistic spray and foam rings instead of the smoothed cards; clamped cliff strips that shimmer in place to flow;
  survey falls past Besaid (Kilika, Moonflow, Djose, Guadosalam, Macalania, Calm Lands, Gagazet, Zanarkand) with
  developer saves that reach them; `AlwaysAtOne.cs` still misses bsil05-fp0/fp2/fp7 in Classic above ×1.

- **More plant life (lane R9 `flora`): landed 559f8bf** (owner check 57; agy review fixed 5: a NullReferenceException
  without a GPU, foliage running before ShadowView (prop casters 21 → 6), moss on Luca's docks and stadium, a
  145 ms atlas hitch on the first room, a stray duplicate block). GPU +0.34 ms at the crossroads with all on. Left:
  - Done by B65 `look-fixes` (landed e9181c8, owner check 62): Shadows Off → High keeps the foliage and moss prop
    casters (6 → 21 in `bsvr00`); Kilika's mirrored river parts grow no sea grass (249 → 0), Besaid keeps all.
  - Big rooms set up slowly: `SetRoom`'s synchronous `ReadPixels` probes (93-234 reads, 53-158 ms) and `bsil00`'s
    `BuildGrass` (164 ms on x-left, mostly cliff blades it then discards).
  - `bsil07`'s sapling bushes on sloped ground.
  - The owner's gallery picks (keep / change / drop per layer) are still to come.
- **Recreated trees and bushes on Besaid (foliage approach C)** (owner's pick in the foliage gallery, 2026-12-05
  evening: approach A+B for now, and "Yes, as a later lane" for C). New tree and bush models placed where the game's
  plants stand, in Remastered only. Lane R6 `foliage` writes the scope and risks in its report; brief after R6 lands.

- **Shadows** (owner, 2026-12-05: "add support for shadows"). Real-time shadows in the Remastered look: the sun or the
  room's key light casting from characters, fiends and props onto the room and each other, soft and stable (no
  shimmer when the camera moves), with a Settings › Graphics quality row (Off / Low / High). The classic maps carry
  no light rig of their own, so the light's direction comes from the room (its lighting or a per-map choice). Classic
  keeps the game's blob shadows. Budget the cost against >100 fps on x-left.
  **Landed 1458816** (owner check 50). Left from its review: R6's foliage and grass shaders don't mirror
  `FFXU_SHADOWS` yet (lane R9 `flora` owns those files now); `luca06`'s shadow wasn't pictured (no player control
  there); the Kilika walk self-check failed at (0,0,0) while the room shot passed; OpenGL Core cost wasn't measured.
  **B114 `char-shadows` follow-ups** (landed 29aead62, owner check 114; review
  `.scratch/landed/char-shadows/REVIEW.md`):
  - Rooms whose walkable floor is only screen-space `ClassicLayer` cards (`swin04`, `slik04`, `hiku00`) have no 3D
    receiver under the leader and don't set `LayersOnly`: detect a missing 3D floor receiver and fall back to B57.
  - `ClassicProjectedLayer.shader` is unused by `ClassicMaterials.cs`, and `ClassicSurface.hlsl:156` applies
    `FfxuMapShadow` without a `_ShadowReceive` gate: add the gate if projected layers are wired up blended.
  - Third-person zoomed out past 560 u (High) / 400 u (Low) loses real-time shadows at the shadow distance; scale
    the distance with the zoom if anyone reports it.
  **Lane R7 `shadows` found** (2026-12-05): FFXU draws no blob shadows at all, in either look. The game's shadow
  quads go to `SceneInputs.chars.dyn_geo`, which nothing in FFXU reads. So Classic is missing the game's blobs today.
- **Painted 2D rooms rebuilt in 3D** (REQUIREMENTS: every non-3D room converted to 3D). Lane R13 `rooms-3d` (Opus
  high), **landed 2c635894** (owner check 133; agy Neon review: land with follow-ups, 6 fixes: teardown on quit no
  longer throws and frees every mesh and material, no per-frame layer search or material reads once built, animated
  layers in step, boot-time shader warm-up (first room 5.65 → 4.74 ms), two self-test races). In Remastered each
  painted layer becomes a plane projected from its scene's camera and the walk mesh a floor that takes shadows and
  SSAO; Classic and `--no-rooms-3d` stay flat. Census (`docs/rooms-3d-census.md`): 129 levels with a 2D model, 78
  rebuilt (806 layers), 27 overlay levels without a scene camera kept flat, 24 empty; the VBF's other 17 2D models
  are 4 battle stages and 13 field folders no event uses. From the game's camera the rebuilt room matches the flat
  one (median 0.0014/255; znkd12 1.83 where water and reflections now read real depth). kami01 cost +0.46 ms main /
  +0.40 ms GPU, about 81% / 61% of it the real-time shadows that now reach 2D rooms (static planes alone +0.09 /
  +0.16). Review `.scratch/landed/rooms-3d/REVIEW.md`. Left:
  - **Free camera in 2D rooms:** layers separate after about 0.2 world units of camera move; a lane for Third/First
    person sway within each room's measured radius, then inpainting or authored layers for wider travel.
  - **Lua dressing on API 5:** `ffxu.rooms.dress(room, scene, layer, "mesh.obj")`, cleared on reload.
  - The first 2D room of a Mono run still pays about 4.7 ms (x-boss) / 7.2 ms (x-left `genk04`) of first-call JIT
    and buffer set-up; check under IL2CPP, and add the two shaders to `LiveLookWarmup` if F7's first press needs it.
  - Click-to-move self-test stage 1 walks into an exit trigger in small indoor rooms (`ptkl14` devsave 14, `hiku00`
    devsave 68), the same with `--no-rooms-3d`: an older click-move bug, not this lane's.
  - B114's "screen-space floor cards get no shadow" item above is now covered in Remastered for the 78 rebuilt rooms;
    `slik04`, `swin04` and `hiku00` need a look in the next build.
  - Release 089's `menu-open` failed once on the bug report's longest frame (20.0 / 20.6 ms, gate 18 ms); 089 was
    published by the owner's decision. Not R13's: four reruns of the same player passed (9.6, 8.9, 14.1, 8.7 ms, two
    with the walk check alongside), and earlier builds swing the same way (085 23.2, 087 8.4, 088 11.1 ms). An
    intermittent frame between the submit and the toast: lane B140 `bugreport-frame`. **Landed 1dd9d4a4** (B140,
    dcd74d6d; Opus-high review: land with follow-ups, 2 fixes: the hold reads `cpu.pressure` "full" only, never "some"
    (which hid real job work), and only under a `cpu.max` quota, so a player's own machine reads nothing; dark or
    unwritten screenshots freed). Causes: x-boss's 400% CPU quota held whole frames; the quick save's toast frame
    re-decoded its thumbnail and refreshed a closed view; the report's PNGs and ~10 MB log tail on the managed heap
    caused a collection in every x-left run; first-call JIT. Report files unchanged (checked against 089's).
    Longest frame: x-left 10.6-25.2 → 8.0-14.3 ms raw; x-boss 5.1-11.3 ms without the hold (1 of 6 review runs
    failed at 24.3 ms; the release check's retry passes). Follow-ups: (a) that x-boss 24.3 ms frame had no "full"
    stall: real work or a missed hold? Trace more x-boss runs; (b) x-left's save-toast frame (+23/+24) is still
    7.4-14.3 ms; (c) hidden runs share one 400% quota between the check and the walk check (`xleft.sh`).
- **Classic: draw the game's blob shadows** (from R7's finding above). Read `SceneInputs.chars.dyn_geo` and draw
  its quads as the game does (texture, blend, depth bias), in Classic, and in Remastered while real-time shadows are
  Off. A fidelity task: check against the reference pictures (a character standing on Besaid beach, save 7).
  **Landed 9f9c9ce** (lane B57 `blob-shadows`, owner check 54): a soft directional shadow from each character's
  feet, pelvis, torso and head, projected on the floor's depth (not the game's quad, which FFXU's null GPU never
  fills on solution-4 maps). Classic and Remastered Shadows Off only; GPU +0.036 ms. Left from its review:
  2D prerendered rooms with no 3D floor depth get no shadow (add a flat ground-plane fallback); non-humanoid
  bosses and fiends use bone-spread capsules (refine if a big boss looks wrong); a dead check at
  `GroundShadowRule.cs:147-148` (test the raw height before the clamp).
- **Rikku's goggles still look wrong** (owner, 2026-12-05, build 034) — fixed on lane `rikku-goggles` (B40). Not
  hidden parts: B22's read is right (the renderer's segment hide bytes match the model flags in save 32 and
  developer saves 3, 4, 5 and 7; parts 2 and 3 are two hood pieces sharing one geometry). The goggle lens (c041
  material 1, `ALPHA_ENABLED` + `SPECULAR_SUGIMOTO`) is blended in the game (SRC_ALPHA / INV_SRC_ALPHA, depth write
  on, alpha test 0.521; texture alpha 0.51-1), and FFXU forced every character material to opaque plus alpha test
  (`ClassicMaterials.Apply`, from the gd-ffx port), so the lens was a solid block. B40 blends the 12 glass materials
  only; her eyes show through a tinted lens in both looks. Still to see: the goggles-off moment after Klikk (needs a
  save after the fight; `--pose-fight` stops at window 64).
- **Hair cards shadow the hair** (from the B225 review, 2026-12-11). Cards cast the real-time shadow again, as before B225
  (without the caster, 142 models made of cards only lost their shadow on the ground), so at the back of the high-detail hair the
  lower cards take the cap cards' shadow: 6 of 255 luma on build 119's numbers, where SSAO added 10 more (that is gone now). To
  lose the 6 and keep the ground shadows, hair cards alone would have to stop casting: the sway lanes' strand data (B185, B198)
  knows which cards are hair.
- **HD hair sway seam at the back of the head (from B225, 2026-12-11)**. With Remastered hair sway on, the high-detail Yuna (c102) shows a
  horizontal seam at the back of her hair; with sway off it is gone. Measured on the real models (`PartyHairMeshPrep.AnalyzeStrands`): c102 has
  53 cards; the two cap cards over the back of the skull (0.05-0.29 from the head) swing at their lower edge (mean weight of the lowest quarter
  0.37 and 0.86), while the long strands under them (cards 20-22) are rooted on the nape (weight 0 at the top), so the cap's edge leaves
  them. c002 has no two cards within 0.1 of each other. Tried and dropped: "a root end that lies under another card follows that card"; in
  c102's crown 776 pinned roots lie within 0.1 of swinging vertices and 249 off-head root ends lie under other cards, and the carried
  amplitude inflates to 1.0 through that cluster. To try with pictures: (a) a card may not swing more than what lies under it (damp the
  cap's edge to the strands there); (b) a card's swing follows its stand-off from the skull (this would also damp bangs hanging close to
  the face, which B198's fringe tests keep moving). Data: lane B225's scratch (`stack-census.txt`, `stack-back.txt`).
  → **lane B227 `hair-sway-seam`** (glm-5.4; brief `docs/lanes/briefs/B227-hair-sway-seam.md`), with the dark
  first frames and "Hair cards shadow the hair".
  **Landed 0e8d8954c** (lane cb84f94cd; glm-5.4 high review: land with follow-ups, 6 fixes). Each free vertex of a
  hanging card swings at most the least local average weight of the hanging cards within 2.5 sigma (radius 0.10 bind
  units; `PartyHairMeshPrep.ApplyField`); roots stay 0, nothing swings more, upright cards are untouched. Yuna HD
  fixed-camera close-up: 339 → 1 new dark px (clip mean 273 → 13.6); sway weight kept c102 48 %, c101/c107 61 %,
  c001 63 %, c106 67 %. Stack rule and mean-field experiments removed. Hair-only submeshes stop casting (copy
  material owned by the asset; non-hair submeshes on a hair material still cast); hair still receives. Lead read
  the pictures: no wedge; one run had a 1-2 frame hairline like sway-off's strand slits (accepted). Prepare +31 ms
  on c101 once per load. Follow-ups: (a) a census on the player's two-renderer layout; (b) a hair material drawn
  by the other renderer is not guarded; (c) `HairCopy` materials skip texture animation (no party texanims today);
  (d) `HairStrandComponent.Vertices/Normals` built on every Prepare for tests only; (e) a pose run whose cover
  outlasts the watch passes without a close-up. (a)-(e) → **lane B230 `hair-leftovers`** (agy Gemini 4 Neon; brief
  `docs/lanes/briefs/B230-hair-leftovers.md`).
  **Landed ddf607195** (B230, lane 2d3f931d7, agy Neon lane + agy Neon review: land, 3 fixes: displaced hair
  keeps its cloth shader, crown Y from the whole model, census pins casting/weights). Hair-only casting per asset
  across both renderers; `HairCopy` in `MaterialsOf`; strand geometry only for tests (c101 Prepare -3 ms); pose
  run fails if a cover outlasts the watch. Found: cloth-driven hair cards on swapped HD Wakka (3) and Rikku (1)
  still cast; now 0 on all 7 swapped pairs, 61/61 native cloth parts still cast. 101/101, sweep 3/3. Owner check 218.
  Owner, 2026-12-12 (build 141): "hair still needs work" (report 2026-12-12_1813_kami01: crown gap, slits, facets)
  → **lane B245 `hair-rebuild`** (gpt-astra; brief `docs/lanes/briefs/B245-hair-rebuild.md`; free to rebuild).
  **Landed f105f6f9e** (B245, lane f3138defe; gpt-astra lane + gpt-sol high review: land with follow-ups, 1 fix
  0fd31d80e: a pooled actor missed F7 and kept the wrong hair mesh). Cause: cards and native cloth pieces that
  share an edge in the source were split across drivers (Yuna 22 edges, Rikku 21; Kimahri's mane open even at
  idle). New `HairSurface` rebuilds the HD (c102/c107/c104) and battle (c002/c007/c004) hair at load: shared bind
  positions, tangent planes, subdivided curves and spring guides; scalp and mask contacts fixed across draws; bends
  eased near pins. Crown gap and slits gone (Yuna dark-wedge proxy 6917 → 3.8 px/frame), Kimahri's mane slots
  closed, Rikku's braids back. Roots and 812 pins 0 drift at x1/x2/x4. Driver 0.086 ms for six actors, 0 B GC.
  220/220, F7 120 switches clean, sweep 3/3. Owner check 226. Evidence: `.scratch/landed/hair-rebuild/`.
  Follow-ups: (a) **cold hair prep on the main thread**: HD Yuna 113 ms, Rikku 58, Kimahri 9; battle c002 19,
  c007 10, c004 6 (first load of each model; cached after): move off the main thread or prepare at load time;
  (b) a joined seam is matched at rest, not sealed in every pose; pointed tips and some card bands remain;
  (c) real walking (world-space cloth) and a pre-lane Classic pixel A/B not checked; (d) Yuna's dress tear and
  Kimahri's loincloth at the knees are cloth, not hair (pins match body joints): own lane; (e) HD Lulu's roots
  still drift .020 (old path, unchanged).
- **Character `ALPHA_ENABLED` materials blend as the game does** (from B40, 2026-12-05; done by B225 for the field and battle: dev-tools "Character cards". Left: a sweep picture check in a room with
  characters: saves 7, 15 and 27 pose none, so their pictures did not move). 98 of 276 character
  materials across the 60 cached models carry `ALPHA_ENABLED`: hair cards for the whole party (c001:11, c041:3-7),
  some fiends and weapons. The game draws them in its blended Transparent pass (SRC_ALPHA, INV_SRC_ALPHA, depth
  write, cut at `AlphaThreshold`); FFXU (and gd-ffx) draws them opaque with the alpha test, and B40 blends only the
  12 glass ones. Many are near-binary cut-outs where blending changes only the edges: Wakka's c101:9 (studded
  lattice and Blitzball emblem) has 1.9% of its texels partly transparent and looks the same before and after in
  developer save 6; w002 0.6%; n084 and n085 none. Fixing it changes every character's hair edges, so it needs: the
  draw order within each model (hair cards over hair cards), before/after close-ups of the party and a few fiends in
  both looks, and the sweep's picture check re-judged (its references are gd-ffx's, which draw them opaque too).
  B40's UV overlay and material list are the starting point (`.scratch/landed/rikku-goggles/` once it lands).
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
  **Landed f2ef9bb** (lane B67 `live-look`, Opus; owner check 69; agy review fixed 5: pending effect events leaked
  into Classic, skipped-effect centres piled up on a rebuild, braziers lagged a frame on Classic → Remastered,
  Pyreflies/Foliage rows changed settings while Classic, the field backdrop eased instead of snapping). Proof: the
  press picture matches `--look=classic` within 0.02-0.17/255 on saves 7/15/27; 20 presses at Kilika leak nothing.
  Resident in Classic: +0.06 ms player loop, +25 MB. Left:
  - **The first switch to Classic** did 23.6 ms of main-thread work on the press frame at Kilika. Lane B75
    `look-switch` (**landed 6c3a66e8**, 5d151183; Opus-high review: land with follow-ups, no fixes; owner check 73)
    warms both looks after each room load (`LiveLookWarmup`): Remastered → Classic press 1 is now 12.0-13.7 ms. Left:
    - Kilika Classic → Remastered press 1 is 14.3-17.3 ms (over 16 ms in 2 of 4 runs): ~5 ms in an uninstrumented
      LateUpdate script (StateView3D/ClassicLibrary material swaps or the effects views) and ~4-6 ms first-use render
      work (`FinishFrameRendering` 5.2 vs 1.0 ms). Instrument the LateUpdate behaviours and warm Remastered's first
      frame (the `FFXU_SHADOWS` pass, the shadow map) while still in Classic.
    - `LiveLookWarmup.QueueRoomMaterials` + `ShadowView.WarmRoom` took 9.6 ms on one frame in Luca (x-boss): bound
      them per frame or defer them a few frames after a room load.
    - EditMode test: F7 while Settings is closed, then `Show`: the Game/Graphics rows show the new look's labels.
    - Isolated 20-38 ms player-loop frames away from any press (about 1 in 2200 frames, both looks, pinned too):
      not from this lane; worth a profile.
    - F12 panel: the "Host memory" status line runs past the panel's right edge at 2580×1343 (seen in B101's after-f12
      picture, 2026-12-06): wrap it or split it over two lines (`Runtime/Debug/StateOverlay.cs`).
    - B87 portrait-outline review follow-ups (2026-12-06): skip a portrait cell's redraw when paused or nothing changed,
      and work out fiend pose/framing once per game update (`BattlePortraits.cs:565-637`); separate alpha blend for
      overlapping glass in `ClassicCharacter.shader:54`; `Ui.OnDestroy` should dispose the battle HUD's portraits too
      (`Ui.cs:222,852`).
    - Room foliage and moss shader variants aren't warmed (from B83's review, 2026-12-06): since B83 sets foliage up
      over several frames, `LiveLookWarmup.CheckRoom` (`LiveLookWarmup.cs:153-173`) runs before `FoliageRuntime.Ready`
      and skips `FFXU/Foliage/Map` and `FFXU/Flora/MossMap`. Wait for `FoliageRuntime.Ready` (or its reveal) first.
  - The wipe view: designed in `docs/dev-tools.md`, not built.
  - Settings › Game rows for remaster parts (KO'd fighters, Item pickups) say "(Classic look)" in Classic: done by
    B75.
  - F7 while Settings › Controls waits for a key bind: done by B74 hotkey-capture (523c84bf).
  - R10 falling water must follow F7 (`LiveLook.Classic` / `Changed`) when it lands.
- **Upscaling and anti-aliasing that work** (from B7's review, 2026-12-04). B7 hid its Upscaling and
  Anti-aliasing rows because neither worked: StateView3D turns camera post-processing off, which URP's FXAA, SMAA,
  TAA, FSR and STP all need. Make them real in the Remastered look (R2), with proof that the Classic picture at
  scale 1.0 with AA off is unchanged (one sweep save under 0.5/255), then show the rows again.
  Upscaling done by B45 (`GameUpscalePass`, landed 996217b). Anti-aliasing: lane B63 `anti-aliasing` (agy, brief
  `docs/lanes/briefs/B63-anti-aliasing.md`, 2026-12-06 02:44): MSAA, our own SMAA/FXAA pass, Remastered only.
  **Landed** (owner check 60; Opus-high review fixed 2: settings saved before B63 get SMAA once, FXAA's BSD-3 text
  in THIRD-PARTY-NOTICES). Left from its review: GlowPass's blur targets are single-sampled now (B65, e9181c8);
  R8's `--selftest-underwater --shot-dir` fails on 3 frame jumps from its own picture writes (with AA Off too);
  `--aa-single` could log its size.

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

- **Frame-audit follow-ups: the update-frame spike** (lane B71 `frame-audit`, 2026-12-06; numbers and method in
  `docs/performance.md`, "Unity's frame at HEAD (lane B71)"). Every scene is bound by the main thread. The frames
  that take a game update carry 7.5-9 ms of work after B71's two fixes; the frames between carry about 3 ms. Ranked by
  gain:
  1. Effects capture rebuild: **done by B76 `fx-capture-cost`** (fx tick 3.3-3.4 → 1.0 ms of each Besaid update
     frame; `docs/performance.md`, "The effects capture (lane B76)"). Left: the native plug-in re-encodes the capture
     on every read (`native/ffx-unity-core/src/abi/classic.rs`, `ffxu_effect_draws_with_topology_held` /
     `fxglow::encode_with_topology`, 0.27 ms; cache it per update), the decode on a worker (0.26), the upload (0.12).
  2. Character posing, 1-2 ms of each update frame (`StateView3D.cs`, BoneDriver): work out the next update's locals
     on the frames between, or a Burst job over all characters.
  3. Blob shadows, 0.45-0.5 ms of every Classic frame at kami01 (`Look/GroundShadows/GroundShadowView.cs`): keep each
     caster's bone transforms once per model, read only the bones the shape uses, rebuild only on an update or a move.
  4. Remastered room change: `FoliageRuntime` room set-up takes 61 ms in one frame (`Look/Foliage/FoliageRuntime.cs`,
     `SetRoom`), next to 60-103 ms of async continuations. Spread it over frames or do it behind the load.
  5. Map objects placed every frame (`StateView3D.cs`, `UpdateObjects`, 0.17 ms a frame at Besaid; 43 of 73 parts
     never move): skip a part whose matrix hasn't changed.
  6. `GameStateView.Actors()` rebuilt for each caller (`GameStateView.cs`, 0.06 ms a frame): cache it per frame.

  **Landed 8fa8f738** (lane B71, Opus; agy review: land with follow-ups, 2 review commits: an EditMode test that
  the bone-past reuse matches a recompute, and the bench now says "unavailable" for per-frame GC on Mono, where it
  read a false 0.0). Review re-measure, Classic kami01 on x-left: 221.6 → 237.1 fps, work p99 10.50 → 8.27 ms,
  update-frame mean 9.60 → 7.61 ms, render and GPU unchanged; ×2 battle pictures show no snap. Also left:
  - `ClothView.cs:221` still calls `view.Interpolates` when the motion isn't measured (two transforms per character).
  - Remastered kami01 draws 409 more than Classic (GPU 2.82 ms, still fine).
  - Single 24-40 ms present stalls stay in the bench's max: the present-wait recorder runs 1-2 frames late.
  Items 3, 4 and 6 (blob shadows, the 61 ms foliage room set-up, `Actors()`) went to lane B83 `frame-leftovers`
  (agy, 2026-12-06 12:20).

- **Water, after R11 `water` landed 205aac67** (owner check 104; agy Gemini review: land with follow-ups, 6 fixes:
  the scene depth was empty in every room (now copied for water before transparents), Clear's depth ray was 20× too
  long, mirror state leaked into other cameras, mixed water/land meshes and tiny slivers, setting clamps, a self-test
  leak; 70 of 203 cached maps get the mirror, 13 Clear only; sweep exact 3/3; Clear +0.03 ms GPU, reflections
  +0.5 ms GPU and +0.8 ms main at Kilika's dock). Left:
  - Re-capture the owner's water gallery (`~/served-html/ffxu/water/`): its Clear, Clearer and SSR stills predate the
    depth fixes, so they showed no depth and a dark Besaid shoreline.
  - Luca's docks (`lchb05`): the mirror still renders when an opaque deck hides the water below; skip it there with
    an occlusion query or a coarse depth test.
  - Low reflection quality saves almost nothing (the mirror's cost is drawing the scene, not pixels): make Low draw
    less (no shadows, nearer cull) or drop the row.
  - `Runtime/Look/Water/README.md:43` is wrong about `slik00` and `lchb18`; water settings could be readable from Lua
    once game settings reach mods.
  **Done by B127 `water-2`, landed a316aa75** (owner check 124; agy Neon review: land, 5 fixes: frame-2 fade drop,
  OpenGL depth remap, read-back errors and lost targets, mode/viewport resets, resolved depth under MSAA). Gallery
  re-taken (47 assets, ids kept); one visibility rule for every room (128x72 grid, hysteresis, fade-in): `lchb05`
  game camera main -0.50 ms, render -0.15, GPU -0.30, gate cost +0.02-0.06 ms where water shows; Reflection quality
  row dropped (an empty mirror costs 0.46-0.69 ms); README fixed. Left: water settings from Lua (with the Lua API
  lane).

- **Remastered water still looks bad: "the water clouds / effects"** (owner, 2026-12-08 16:1x). The owner's quick
  save Q-35 shows it: a read-only copy is `.scratch/owner-2026-12-08/q35-water/` (`ffx_001`, `save.json`,
  `preview.png`; map 22, a Besaid cliff path above the open sea; load with `--loadpack`). Compare Classic and
  Remastered there and on other sea views (Besaid beach `bsil00`, Kilika dock `ptkl01`, Luca `lchb05`): the sea's
  surface, the clouds and sky it reflects, and the game's water effects (foam, spray, surf strips) under the
  Remastered water. Lane B142 `water-3`.
  **Done: B142 water-3 landed 386c1b92** (agy lane 642821b2; Opus-high review: land with follow-ups, 1 fix c437c96d:
  Besaid's wrap-addressed fall strips shimmer again now their UVs hold still; Water|FallingWater 67/67, water and
  falling-water self-tests PASS at Q-35 and bsil05, sweep 3/3 exact; planar High +0.38 ms main, +0.23 ms render).
  Owner check 137; gallery `~/served-html/ffxu/water-3/` (balanced/deep/bright) waits for the owner's pick.
  Follow-ups: (1) measure the sea's GPU cost unpaced (every option read 4.00 ms, paced); (2) once the owner picks a
  look make it the default, and add `lchb01` (Luca bay reads paler than Classic under balanced) to the gallery;
  (3) falls found in more rooms later get listed by id with their part.
  **Owner pick 2026-12-08 19:58: Balanced** (gallery `water-3`), already the default; follow-up (2) is now only
  `lchb01` (Luca bay reads paler than Classic under balanced).

- **Remastered grass and plants pop in a frame or two after a room appears, and shrink away too close** (owner,
  2026-12-08 16:1x). (1) Leaving any of the three huts on the right of Besaid village, the room shows first and the
  grass and plants appear a frame or two later. `FoliageRuntime` sets a room up over several frames and reveals
  every layer at once when ready, so the room is drawn without foliage until then: hold the room's first picture
  until the reveal, or finish the set-up behind the load (every room, not only Besaid). (2) Plants shrink to nothing
  with distance from the camera too soon: about 2x the distance (today `FoliageGrass` 400, `FloraGroundCover` 300,
  `FloraJointPlants` 240, `FloraDetail` 175, `FloraBushes` 420, `FloraVines` 380, `FloraUnderwater` 460, each
  shrinking over its last 25-30%). Measure the cost. Lane B141 `foliage-distance`.
  **Done: B141 `foliage-distance` landed e9eb73ac** (Opus lane dd9a3e5c; agy Neon review: land with follow-ups, 5
  fixes: live Classic never holds or blacks out, the hold only over black fades (additive flashes don't count),
  the room decided on release and the hold cleared on disable or refusal, non-finite distance scales clamped,
  `LastHoldMs` reset on a room change). A room's first picture is held under its fade until foliage is revealed;
  every distance is 2x and still shrinks over its last stretch. Pop-in 0 frames in every measured room (75/22/40
  frames with the hold off); results-load-flash, shatter and load-hold self-tests PASS; sweep 3/3; GPU at 2x
  about ±0.02 ms; post-land 166/0/4. Follow-ups: a 3D indoor room with 0 plants still runs its probe pass (≤2 s cap,
  usually a few hundred ms) before it knows; debug warps (`--foliage-jump`, Room Graph) have no fade, so no hold.

- **The bug report box should word-wrap** (owner, 2026-12-08 17:2x: "change: bug report should word wrap"). The box
  is a multiline `TextField` (`Debug/BugReports.cs:853`, USS `.pc-report-input` in `UI/Resources/pc-menu.uss`) with
  no wrap, so a long line runs off to the right. Same class: every multiline text field FFXU makes (the text editor's
  `l-text`, `Debug/Editors/TextEditorView.cs:477`). Lane B144 `text-wrap`.
  **Done: B144 `text-wrap` landed 053950e5** (agy lane b58e59d3; Opus-medium review: land with follow-ups, fix
  379db79d). Cause: Unity's runtime theme sets `white-space: nowrap` on `.unity-base-text-field__input`. One helper,
  `UiTextFields.ConfigureMultiline`, wraps the input's own text element and gives a vertical-only scroller. It is
  used by the bug report, the text editor's `l-text` and `EditorUi` `textarea` rows (the kernel and enemy
  editors). Shared rules are in `ffxu.uss`, and a census test keeps new multiline fields on the helper. 58/58; the
  bug report PASS at 1280x720 and 1920x1080, main thread p99 8.4 ms. The review fixed a labelled field wrapping
  its label instead of its text. Follow-up: the census misses a positional `new TextField(label, max, true, ...)`;
  a runtime census over panels would catch that.

- **The real-data isolation test fails whenever someone plays a build during a full EditMode run** (lead,
  2026-12-08 19:3x). `RealDataIsolationTests.TheRealDataFolderIsUnchangedByTheRun` hashes the whole real data
  folder before and after; load-anywhere's full run failed because the owner's live 091 game wrote `ffx_000.bak`
  and two new files meanwhile. EditMode can't write there, so it's noise. Make the check see only what the test
  process could have written (e.g. watch with inotify for writes from this process, or compare only files the
  run's sandbox redirects), so live play is never a test failure. Small lane; `Tests/EditMode/RealDataIsolation.cs`.

- **Reserve party avatars on the battle swap screen stand in a T-pose** (owner, 2026-12-08 17:2x: "They should have a
  proper pose at least, if not their idle battle animations or something appropriate"). B85 `battle-menu-ux` stages
  reserve portraits on the hidden layer in bind pose (`StateView3D.cs` reserve branch: `Bones.Invalidate()` +
  `Bones.Rest()`; `BattlePortraits.AimReserve` frames the wide T-pose box). Give them the character's own battle
  idle (animated, blended between updates like every 3D animation), or at least a still idle frame, and refit the
  framing. Lane B145 `reserve-pose`.
  **Done: B145 `reserve-pose` landed b386cd53** (Opus lane 2fce2102; agy Neon review: land, 4 fixes: the idle clock
  follows `GameTime` and holds under Pause and the Esc menu, clips load off the main thread (the first open blocked
  about 21 ms) with the cache capped at 64, `c008` Seymour's idle and pruning fixed, native clip bounds guarded with
  C header and ABI tests). Each reserve portrait plays its character's own battle idle (`ReserveIdle`, read from
  the `.chr` motion table by a new native call), blended between updates and framed like the active portraits.
  Full EditMode 2034/0/10, native 346, x-boss 16:9 and 21:9 PASS. No follow-ups.

- **Monster HP labels follow their monster in steps, not smoothly** (owner bug report 2026-12-08 17:20, `kami00_a`,
  Buer and Kusariqqu, 90 fps, 2×: "Are their positions only updated at 30fps?"). The labels are the `encounters` Lua
  mod's follow windows (`ModWindows.Follow`); `ModRuntime.Screen2` places them every frame, but from the head point in
  the battle readback (`BattleModel` `HeadX/Y/Z`), which changes once per game update, while the models are drawn
  blended between updates. Anchor every screen element that follows a 3D point (Lua follow windows, damage numbers,
  the menu hands, sensor/scan labels, drops) to the drawn, blended position. Lane B146 `follow-smooth`.
  **Landed 5dcc0a8a** (owner check 141; agy Gemini 4 Neon review: land with follow-ups, 3 fix commits: the head
  offset kept in the head bone's frame and blended between updates (the native battle view can run an update ahead),
  damage-number rise/fade blended, hand/mod screen points guarded against NaN and off-screen, an independent
  smoothness check from the skinned mesh; ×2 p99 7-15 → 0.05-0.18 px, held frames 400-730 → 0, 0 B/frame, full
  EditMode 2083/2073/0/10, sweep 3/3; `.scratch/landed/follow-smooth/REVIEW.md`). Follow-ups: (1) the CTB portrait's
  `HeadFrame` fallback for monsters with unreadable skins still reads the per-update head point
  (`BattlePortraits.cs:1471`); (2) the `PickBodies` fallback hover box runs before the own cameras (order 100 vs 120):
  move it to `UiFollowers` (125). Field followers were audited: none unblended.

- **Room graph mouse: left-drag pans, scroll zooms, right-drag orbits; orbit directions feel backwards** (owner,
  2026-12-08 17:5x). Today in 3D left-drag orbits and right/middle-drag pans (`RoomGraphView.OnCanvasPointerDown`,
  `_dragPan3D`). Swap them, make the orbit "grab the world" (map-viewer convention), keep click-to-select and keep
  keyboard/pad orbit in the same sense. Lane B147 `graph-mouse`.
  **Done: B147 graph-mouse landed 11f43424** (agy lane fe721adc; Opus-high review: land, 2 fixes: the drawn camera
  pans with the pointer instead of easing behind it (e4ba41f8), a drag whose release was lost outside the window
  ends instead of panning on plain moves (977374ea); RoomGraph 24/24, room-graph self-tests default/keys/pad PASS).
  Owner check 136.

- **Load a save from a cutscene (or anywhere)** (owner, 2026-12-08 17:5x: "if need be, soft reset then load ...
  restarting the game is annoying just to load a new save cause you get stuck in a cutscene"). Loading needs free
  control or the title today (`abi/saves.rs` `load_eligibility`, `SaveRules.LoadReason`). Known routes back to the
  title: `AtelJumpGameOver` (used by the saves self-test) and the soft reset `g_AtelResetRequest = 1` (found by B66
  room-warp, room 399). Load through the cleanest route from each state behind the loading cover. Lane B148
  `load-anywhere`. Landed 41fe84b5 (owner check 142; agy Neon review: land, 4 fix rounds: refusals on save screens,
  name entry, blitzball and game over, a battle-leave deadlock, load validated before leaving a battle, the cover
  snaps on with no flash; full EditMode 2094/2084/0/10, 6 states ×2 + 10 repeats PASS, sweep 3/3). Follow-ups: a
  close path for menus that confirm on exit (Sphere Grid, now a clean 30 s time-out); hold the map-entry autosave
  while a post-battle load is queued, if ever seen.

- **Thunder Plains shadow bugs** (owner, 2026-12-08 17:2x, devsave 52 in `kami01`: "there are some shadow bugs, but
  otherwise looks the same on load"; owner check 133, R13 rooms-3d). Waiting for the owner's details (which shadows,
  where); R13 follow-up "shadow recheck" (slik04, swin04, hiku00) covers the same rooms. Lane B149 `room-shadows`
  (agy, 2026-12-08 18:2x, brief `docs/lanes/briefs/B149-room-shadows.md`) finds and fixes them without waiting.
  **Landed d1dcd06b** (owner check 146; Opus-high review: land with follow-ups, no fixes; 6 fault classes over 78
  rebuilt rooms: collision-inset walk meshes clipped shadows, the floor pulled ahead of boots, flat cards wrote
  SSAO grime, low fill lights threw long shadows (clamped 58°-72°, ≤0.42), blob spray, prop-only 3D rooms; census
  78/78, full EditMode 2169/0/10, rooms-3d self-test 10/10, sweep 3/3; GPU kami01 2.62 → 1.80 ms). Follow-ups:
  owner's call on AO for characters in rebuilt rooms (SSAO off there now); the light snaps when the rebuild stops
  mid-room; the R13 self-test's plain pass keeps blob shadows (kami01 diff 0.0001 → 0.24); census skirt bounds.

- **SSAO likely draws nothing: no FFXU shader has a DepthNormals pass** (found by R11 `water`'s review, 2026-12-06
  23:30). `Settings/PC_Renderer.asset` runs URP's `ScreenSpaceAmbientOcclusion` with `AfterOpaque: 0` and
  `Source: 1` (DepthNormals), so URP draws a DepthNormals prepass into `_CameraDepthTexture` and skips its
  CopyDepth. FFXU's 17 forward shaders (Classic map, character, cloth, water; flora and foliage) have `DepthOnly` and
  `ShadowCaster` passes but no `DepthNormals` pass, so the prepass draws nothing: depth reads as sky everywhere
  (R11 saw 0 of 477,689 water pixels with depth) and SSAO has no normals to work with. The likely result: the prepass
  and SSAO's blur cost GPU time in both looks and darken nothing. Water got its own copy (`WaterRuntime.DepthCopyPass`
  → `_FfxuWaterDepth`); blob shadows, footprints and Remastered fire copy their own depth too. Left:
  - confirm on x-left: SSAO on vs off pictures in a few rooms, and the GPU time of the prepass plus SSAO;
  - then either make it work in Remastered (a `DepthNormals` pass in the Classic and flora shaders, normals from the
    game's own vertex normals; or SSAO `Source: Depth` with depth after opaques), keeping Classic untouched, with a
    Settings row and the cost; or turn the feature off and save its cost;
  - general, not one room: one fix for every shader, checked in every room the sweep reaches.
  **Done by B124 `ssao-normals`, landed 5dccfb80** (owner check 123; Opus-high review: land with follow-ups, 2
  fixes: the 2D layer's depth-normal faced away from the camera, and the battle target pick now asks for depth under
  MSAA). `DepthNormals` in all 16 shaders; SSAO `Source: Depth`, after opaques, intensity 0.55, radius 3.5; Settings
  › Graphics › Ambient occlusion (On in Remastered, off in Classic); water reads URP's shared depth only while
  Remastered water is on (`WaterDepthCopy` deleted). +0.108 ms GPU, main flat; the sweep 3/3; EditMode 1897/0/7.
  Left, from `.scratch/landed/ssao-normals/REVIEW.md`: (1) `BattlePortraits.DrawCell` logs a null-material
  exception in battles (older than B124); (2) `SsaoSelfTest` uses reflection, check it under IL2CPP; (3)
  `--ao=low|high` both mean On; (4) `ClassicMap` gains 64 shader variants (build time only).
  **(1)-(3) done by B130 `log-exceptions`, landed 268083f3** (owner check 126; review
  `.scratch/landed/log-exceptions/REVIEW.md`): `CachedDraws` checks kept draw lists where they are drawn
  (BattlePortraits, LoadingView, SpoilsModelStage), battles 277-304 exception lines → 0; `tools/log-scan.py` in
  release.sh (fails on a repeat) and xleft.sh (warns); `--ao` low/high refused once; link.xml keeps URP's SSAO types.
  Left: (a) `docs/dev-tools.md` should name SpoilsModelStage beside the other `CachedDraws` users; (b) a B105-style
  test for release.sh's `run_check` summary path (the `set -e` exit it had); (c) the Garuda portraits self-test
  still times out in phase 1 (scripted battle).
- **B122 `fire-sizes` landed c39a08e9** (owner check 119; review `.scratch/landed/fire-sizes/REVIEW.md`): every
  catalogued fire is sized from its own Classic draws (no hand `scaleMul`/`offsetYMul`), `Fp_End` read, a native test
  over every `mapout.vpa` table. Follow-ups: (1) the Al Bhed Home and Bikanel wreckage fires are much brighter than
  Classic's faint smoky wisps: a softer `WreckageFire` look; (2) `bsyt05` program 1 (`fp2`) is a flat ring: decide
  hide-only or drop it from the catalogue; (3) warm-textured programs not in the catalogue to triage: `sins06` p0/8,
  `bika04` p13, `klyt09` p2, `klyt10` p13/14/28.
  **(1)-(3) done by B131 `fire-looks`, landed e1ac6220** (owner check 127; Opus review: land with follow-ups, 1 fix:
  the hero campfire's look settles once; `.scratch/landed/fire-looks/REVIEW.md`): one strength rule from each
  fire's measured Classic draws (luminance error 0.320 → 0.070 over 61 rules, 248 fires); `bsyt05` p1-p3 dropped
  (the wall sconces show again); all 7 warm programs excluded after a look in Classic. Left: (a) the rule reads
  mean vertex colour, before the texture and stacked additive quads, so the Kilika temple (`klyt05`), Besaid
  (`bsyt04`/`bsyt05`) and Remiem (`nagi06`, intensity 0.35) fires are now dimmer than the game, and the census
  can't see it (it compares vertex colour with the shader profile): measure the screen instead; (b) the faint-wisp
  smoke term adds smoke where Classic has none (`bjyt08`, `nagi06`): revisit after (a), still one rule; (c) owner:
  should Remiem's fire stay blue-violet as in Classic (drawn orange now)?; (d) nit: `DetectExtraFires` guesses peak
  (mean × 1.6) and flicker (0.08).
  **(a), (b), (d) done by B136 `fire-screen`, landed c1c6ac5f** (owner check 130; agy Gemini 4 Neon review: land with
  follow-ups, 4 fix commits: polled read-back with a 120-frame timeout, Classic releases the probe, culled/empty fires
  back off, merged probe submeshes; `.scratch/landed/fire-screen/REVIEW.md`): a one-off screen probe after entering a
  room renders each fire's own Classic draws into small tiles, and one rule (`ScreenGainK`/`ScreenPeakGainK`, no
  per-room numbers) sets strength from it; smoke only where the game's fire is smoky; `--fire-hue=game` (off) for
  (c). Peak median |ln| 0.316 → 0.150; azit03 main p95 3.18 → 5.02 ms (the window; steady state 0.0002 ms/frame);
  Fire 49/49, sweep 3/3. Left: (e) azit03 corridor (paired 1.31×), `bika04` `fp34`, `azit00/07`, `bsvr00` read
  brighter than Classic: the probe renders unoccluded into an sRGB target while ClassicPost is depth-tested into
  UNorm, and `WreckageFire` boxes overlap; fix the measure, not the constants; (f) `FfxuRemasterFire.shader`'s flame
  ramp (`c3 = (1.0, 0.90, 0.62)`) reads pale at high `tempScale` and in daylight (`klyt01`); (g) census `table.py`
  should pair fires (unpaired medians overstated klyt01 1.49× vs paired 1.00×); (h) the first probe frame costs
  4.3 ms once (material creation + first `Queue`): pre-warm at room load or move analysis to a job; (c) still open.
- **Fires, after B110 `kilika-road` landed 665d66dc** (owner check 106; agy review: land with follow-ups, 5 fixes;
  `.scratch/landed/kilika-road/REVIEW.md`). Fires now follow the game's own fire table (`g_FpData`) one for one, but
  the catalogue is a hand-typed list: 78 rules in 41 rooms, 68 with their own `scaleMul` and 50 with their own
  `offsetYMul`. That is per-room tuning, which RULES says to replace with a rule. Next fire lane:
  1. Size each fire from its own Classic draws, keyed by its owner entry (`FireDetector.MeasureEffect` already does
     this for the campfire), set once per visit; drop the per-rule multipliers.
  2. A native test that walks every `mapout.vpa` field-program table, checks each rule's `ExpectedCount`, and lists
     fire-like programs not in the catalogue (needs a fire-program signature, such as its effect textures).
  3. Not reached live: 17 catalogued rooms, including the battle stage azit03_a; check `g_FpData` holds the battle
     stage's table during a battle.
  4. `rd + 0xb6` (set when an effect is Z-clipped in the Game camera) is never cleared after a camera switch: check
     other effect types after switching to Third or First person.
  5. The white-cone rule also turns off shadow casting for the shadow-only floor blockers in guad07, klyt05 and
     klyt11: check Remastered still has its shade there.
  6. `Fp_End` (`run + 0x1d`) is not read, so a fire a script ends burns on until its part stops; entering Free from
     the Game camera steps the game one update; six water rooms now have 0 sea plants (bsvr00, dome07, klyt00,
     lchb04, mcyt02, sins02): look at one to confirm; azit03's 24 fires (each with a light) have no cost measured.

## C-track (the C# game)

- **C1 shadow harness** (`docs/lanes/briefs/C1-shadow-harness.md`). **Landed b4279e36** (085dfab4; agy review: land
  with follow-ups, 1 fix 04a9261a: the room-script checkpoint is now paired to the snapshot's room, so a room change
  during a boot transition can't double-count or compare two rooms). `--shadow` runs C0's readers beside the native
  game on every drawn update: 912/832/748/939 checks on saves 7/15/27 and save 7's battle, 0 mismatch; a planted
  mismatch is reported with the update, checkpoint, resource, field path and both values, and `--shadow-strict`
  exits 1. Off means off: no object or per-frame work without `--shadow` (bench +0.03 ms, noise); sweep exact; the
  player grows 197 KB. Post-land: .NET tests 15/0/1, EditMode 1318/1311/0/7. Left for C2 (the Atel VM):
  - `ShadowCheckpoint.cs:13` mentions `--shadow-lockstep`, which C2 adds.
  - `IShadowNative` doesn't expose `ffxu_atel_workers` ("ATLW") yet; C2 adds it with lockstep.
  - roomScript costs 128-349 ms per room with `--shadow` (B68's native disassembly); fine for a debug flag.

## Design

- **A full UI design pass** (owner, 2026-12-03): today's menus, subtitles, HUD and screens are functional first
  versions; "we'll definitely need to redo them at some point later". One visual language across the welcome,
  the Esc menu, the field menu, messages and subtitles, the battle UI, saves, the map and the overlays: type,
  colour, motion, sound and controller focus. Starts after the functional lanes (B7, B8, B10, B12, B13, B14) land,
  as its own lane with a written design and mock-ups for the owner first. Lane B11's safe area is its frame.
- **B11 viewport follow-ups** (review 07dfd659, landed 7819de01; evidence `.scratch/landed/viewport/REVIEW.md`):
  - A field-of-view preference (Classic / Wide) was in the B11 brief but not built; only Cutscene width exists.
  - Portrait 9:16: the Esc card leaves a large empty space below its rows (B7's landscape margins); compact
    Shift+F12 has no max width, so its `Host memory:` line overlaps F9 when both are open on a portrait window.
  - 2D rooms in Remastered: on `kami01` R8's `UnderwaterLook` overwrites far-plane pixels where B51's `RoomSideFill`
    draws (ZWrite Off).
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

## Multiplayer (notes from ffx-multiplayer, not started here)

- **Visible fiends off by default** (ffx-multiplayer, 2026-12-14, mod main a047f03): the multiplayer mod's visible
  fiends start off; Hunt still forces them on. No FFXU change.
- **Batch 33: late per-turn hash compare follows the host's battle** (ffx-multiplayer, 2026-12-13, mod main e2f0857;
  no wire change). A guest's late compare waits ≤180 s with no host End, closes 60 s after End, caps at 240 s, and
  stops on host change; the overworld fiend flee/overkill toast waits for results to close. Only once FFXU hashes.
- **Batch 34: start-rules HashNoCues** (ffx-multiplayer, 2026-12-13, mod main 8f8a5fe; hash change, vectors
  `docs/hash-no-cues-vectors.json` sha256 23c7ddb1…). Start-rules bit 0x80: the save hash leaves out the cue byte.
  Pose caps2 bit 0x40 says a client's hash honours 0x80; a Unity client sets 0x40 only once its hash does. FFXU has no
  hash or wire code yet, so nothing to port; read caps2 with mask 0x7F when it does.
- **Batch 29: fiend rules gated on Pose caps2** (ffx-multiplayer, 2026-12-13, mod main bb382a5; WIRE change, relay
  `docs/protocol.md` §3 at 74f87a1; notice `/data/ff33-wt/notes/mp-followups/notice-b29.md`). caps2 (Pose byte 39)
  gains 0x10 FIEND_MASTER and 0x20 OVERWORLD_FIENDS; read it with mask 0x3F. Desktops always send caps2 (≥ 0x38), so
  their Poses are 40 bytes (Possess slot 0xFF = not possessing). A Unity client advertises these bits only once it
  runs the features; until then, in a room already running one: ignore channel 4 and keep native encounters, send no
  Ready for fiend battles, decline host handovers. Self-view of the Walk-as pick (d2afe01) is local only.
- **Batch 28: the after-results hash compare is bounded** (ffx-multiplayer, 2026-12-12, mod main f780655; no wire,
  hash or vector change; optional, only if Unity implements After). The post-results (After) save-hash compare ends
  60 s after the first hash; each dropped compare logs one line, "battle sync: after-results compare for <battle>
  dropped (<why>)"; the host logs "queued" only when its local relay queue takes the hash. Spec: mp-main
  `docs/design.md`, After section.
- **Batch 27: room warns when battle parity falls back** (ffx-multiplayer, 2026-12-12, mod main b560fd9; no wire
  change, vectors unchanged). The F9 room section shows "Shared battles may drift out of step: …" whenever a
  member's game lacks the newer parity capability (Pose PARITY_RULES2), so the room uses the older battle sync.
  Copy it into the Unity lobby; strings are the mod's `room.parity_*` lang keys.
- **Batch 25: a shared battle ends at Game Over** (ffx-multiplayer, 2026-12-09, desktop mod main e38d36c; no wire
  change; notice `/data/ff33-wt/notes/mp-followups/notice-b25-merge.md`). The host sends End(Defeat, hash 0); a guest
  ends on its own Game Over trigger and sends Dropped 4. Also a per-turn hash-count log line and an after-battle
  verdict that names the battle. Desktop done, browser port in progress. Mirror it when FFXU builds a battle client.
- **Batch 24: bounded host wait and Cmd validity before first-wins** (ffx-multiplayer, 2026-12-09, desktop mod main
  42a2b89, browser merge-perf1 08466f64; no wire change; spec and exact player lines in
  `/data/ff33-wt/notes/mp-followups/notice-b24-merge.md`, rules 1-10 plus fix round 1). For 3+ players: the host may
  send a Cmd for any seat in a shared battle; every game checks a Cmd (Overdrive gauge) before first-wins counts it;
  the host plays the plain command after max(2 × turn timeout, 20 s) or 90 s; guests get their own bound on host-only
  keys, stop sharing 5 s after the host's End, and warn 30 s after their own end with no End/After. Mirror it when
  FFXU builds a battle client; live checks of rule 8 and G-noend are still owed on their side.
- **BattleSmall kind 15 "After"** (ffx-multiplayer, 2026-12-08, batch 23; spec
  `/data/ff33-wt/notes/mp-common/notices/2026-12-08-spec-after-hash-v1.md`, digest and skip list still in review, a
  delta notice follows at merge). Channel 3, 13 bytes little-endian: `u8 15, u32 battle id, u32 A, u32 B`, host to
  others. A future FFXU client need not implement it; its channel-3 reader must ignore an unknown Small kind with no
  error and keep the link up (told them FFXU has no reader yet).
- **Rejoin after a failed resume** (ffx-multiplayer, 2026-12-07, mod main d349770; spec `docs/design.md` §3.11; no
  wire change, vectors byte-equal, relay unchanged). After a cut longer than the relay's resume grace, the desktop
  client redials for up to 120 s with backoff and jitter, on network failures only, and rejoins its room on the
  Welcome; a relay error or a 4xx ends the rejoin at once. Mirror it only when FFXU builds a client with a reconnect
  path.

- **G5b Wakka Slots hold** (ffx-multiplayer, 2026-12-07, mod main 725c593; spec `docs/design.md` G5b; no wire or
  vector change). Behind `FFXMP_G5B_HOLD` (unset = no change). On: a shared battle holds Wakka's reel result for one
  ordered proposal (the owner proposes, the others park); deadline the turn timeout + 5 s, or 15 s with no turn
  limit, after which a game finishes its reels natively. Nothing to do until FFXU does overdrive minigames.
  **Wire bit added** (batch 15, mod main e416c63): Pose caps2 (byte 39) bit 0x04 `SLOTS_HOLD` means this game holds
  Wakka's Slots (hold on, hooks queued, no fault, not safe mode). Known caps2 bits are 0x07; others are sent 0 and
  masked on receive. Peers park reels or arm the host no-input fallback only for a holder that sets 0x04, so a FFXU
  client that never sets it gets the old behaviour. Vectors unchanged (e08d4cd9 / 9dedac64 / b44e2de1 / 534a6d76).
  Not wire: early-end toasts; Blitz ch 10 invites refused outside Wander, from/to a watcher, a non-member or id 0;
  Blitz answers Busy during a PvP duel. Their lanes pause after the current UX fix; no wire changes queued.
- **Chat text: ZWJ policy** (exe-wasm-conversion, 2026-12-07; ffx-multiplayer `protocol.md` §6.2 step 4 and §6.3,
  live in the browser build). U+200D is kept only between emoji (78 Extended_Pictographic ranges, Unicode 15.1);
  player handles always drop it. A FFXU client that normalizes chat text must apply the same rule and pass
  chat-vectors 534a6d76.

- **Blitzball PvP, one team per player** (ffx-multiplayer, 2026-12-06, a design proposal only:
  `/data/ff33-wt/notes/mp-blitz/design-proposal.md`). A new channel 10 (Decide, Aim and a 30-tick hash) keeps both
  games in step tick by tick on the `bltz` event script. Not built yet: they first check live that two games stay
  deterministic. Relevant to REQUIREMENTS' "blitzball vs friends" and to the C-track (a C# Atel VM must keep the
  same lockstep). Nothing to do until they send a merge notice.
- **PvP opponent record v2** (ffx-multiplayer, 2026-12-06, branch `pvp-duel` 9f87979): challenge flag bit 0 marks v2;
  decline reason 8 = UpdateNeeded; each record carries the owner's synced grid sums and owned gear (at most 16 weapons
  and 16 armour); a Flee in a duel forfeits for the fleeing team; a Ready step after a preview card (both confirm
  before a duel). Vectors: `docs/pvp-vectors.json` on `pvp-duel` (sha256 5ed4ee64c4fa3224). Nothing to do until FFXU
  builds a multiplayer client; read their step-3 notes then.
  Step 3 (not merged): channel 9 message Ready, kind 7: `0x07` + duel id u32 LE, 5 bytes (vector `0701000700` = id
  458753; vectors sha 9dedac64369d0113). A duel starts only after both players press Fight on the preview card,
  then a 3 s countdown; either can Back out at any point (Decline 5).
  **Merged** on the desktop mod's main 1f5360d (2026-12-06; their notice `notes/mp-pvpbuild/notice-ports-draft.md`,
  spec `design.md` §3.18, vectors sha 9dedac64…4986). A client without duels needs only: never advertise Pose
  capability 0x40; a Start with rules bit 5 (0x20) is answered with battle Dropped A=10 and that battle is sat out;
  a channel 9 Challenge is declined with reason 4. Ready (kind 7), Decline 5/8, RECORDS_V2, the opponent block,
  Pose 0x80 and Dropped 10/11 matter only for a client that plays duels.
- **Shared display rules, UX fix batch B** (ffx-multiplayer, 2026-12-06, mod main d49184e; no wire change; their
  `docs/design.md` §5). Player colours: in join order, a later member whose pick is already shown takes the next free
  colour after it (Sky, Amber, Orchid, Leaf, Rose, Lemon, Teal, Coral; all taken keeps the pick); earlier members
  never change; resolved once, drawn everywhere. Who-commands-whom lists name only characters in the party now
  (`ply_save` +0x2c bit 0, `MsGetSavePlyJoin` 0x00785380; bit 4 means "has ever joined" and is never cleared; mod main
  11af273); a Co-op Party guest sees the 7 main characters, Seymour only if he joined that guest's save; a player
  holding only unjoined characters reads "not in the party yet", never "Spectating". A remapped player gets one
  toast naming their new colour (the browser client: merge-perf1 919ea45).
- **Pose capability bit 7** (ffx-multiplayer, 2026-12-06, PvP step 3, not merged yet): 0x80 = "not taking duels right
  now", meaningful only with 0x40 (PvP). It fills the capability byte, so a later capability needs a new Pose byte:
  keep FFXU's Pose length check lenient when we build one.
- **Pose caps2, byte 39** (ffx-multiplayer, 2026-12-06, blitz-pvp 18e2957): 0x01 = Blitzball duels (channel 10),
  0x02 = not taking challenges (only with 0x01). The caps byte and the Possess tail are always written when caps2 is;
  Pose lengths seen are 29, 35, 36, 39 and 40. FFXU's rule when it builds a client: no upper length bound, ignore
  unknown bytes, and drop channel 10 in v1. FFXU has no Pose reader yet.
- **Battle sync: the turn timeout** (ffx-multiplayer, 2026-12-06, mod main b7cb616, turn-timeout race fix; no wire
  change; their `docs/design.md` §3.8, "The turn timeout, for every implementation"). Any battle client:
  - stops the owner's turn clock at the confirm, not at the next counted turn;
  - fires a timeout only while the menu is open and no own command was sent for (turn, actor), so at most one command
    goes out per (battle, turn, actor);
  - counts a seat move after the owner's confirm but before the turn is counted as a lost menu.
  Otherwise a late confirm sends a second command and the battle desyncs.
- **Walk as another player: pose the stand-in before interpolation** (ffx-multiplayer, 2026-12-06, mod main 0dc9474;
  no wire change; their `docs/design.md`, "Walk as on your own game"). The desktop mod poses the local double inside
  the game's per-tick character calculation, so frame-interpolation mods record the swapped pose. On frames with no
  game tick it re-applies the last tick's swap. For FFXU: when it draws a stand-in for the local player, set the
  pose before FFXU's own between-update blending (B36 smooth-3d) samples it, and keep it on frames with no update.
- **Shared display rules, UX fix batch A** (ffx-multiplayer, 2026-12-06, mod main ffaa4e0; no wire change; their
  `src/Xertrov.Multiplayer/Render/KeepOut.Pure.cs`). Chat bubbles and name plates keep their top edge through a sway
  of up to 1 px, then snap to the nearest whole pixel (state per speaker and message id, name plates on a reserved id,
  cleared on a room change). The turn-order strip indents rows by delay against one right edge, text on whole pixels.
  A full party: a load-time extra whose place is taken stays in reserve and is no longer pending. Friends' exit
  lantern labels settle the same way, on their own key (player, lantern position, stack place), apart from the name
  plate (mod main a76563a, `KeepOut.Settler.Lantern`).
- **Batch 26: BattleRules bit 6 NoGameOver** (ffx-multiplayer, 2026-12-09, mod main 0e810a4, relay protocol 21de2d3;
  wire change, flag only, no version bump). The host sets `0x40` in the Start when its own `g_AtelBattleEndStatus`
  (0x01326b48) has bit 9 (`0x200`) when it builds the Start; every game makes its own bit 9 match the Start for the
  shared battle before battle state 0x18 reads it, so a wipe ends normally everywhere (no Game Over split). A Start
  with rules bits above `0x7F` is dropped as bad. Host-only checks: Curse refuses an Overdrive; kernel ids are
  bounds-checked. New `docs/start-vectors.json` (sha256 51b70cd8…). Full spec:
  `/data/ff33-wt/notes/mp-followups/notice-b26-merge.md`. For FFXU's battle-sync lane, when it starts.

- **Batch 37: overkill pacing only after a Victory** (ffx-multiplayer, 2026-12-14, mod main 5b1f440; host-side
  only, no wire change). A battle's end is read from `g_BtlEndForced` (0x0112c9f1), else `g_BtlEndKind` (0x0112a8e3):
  1 Defeat, 2/4 Victory, 3/5 Escape. Nothing for FFXU unless it runs the fiend sim.

- **Batch 38: no fiend spawns next to a player** (ffx-multiplayer, 2026-12-14, mod main d41d004; host-side only, no
  wire change). A fiend never spawns within 90 u (horizontal) of any player in the room who isn't a spectator and
  isn't in Battle, Loading or NoPlayer (Menu and Dialog count). If every candidate point is too close, nothing spawns
  that step; solo is unchanged. Their docs/design.md spawn paragraph. Nothing for FFXU unless it runs the fiend sim.

## Build tools (2026-12-14)

- **Cargo lock held through tests:** `tools/native.sh` holds the shared Cargo target lock through the whole test run
  (~7 min, ~1 min of it compiling); other lanes' clippy/build wait behind it (B288 waited 266 s). Fix: release the
  lock after the build, run the test binaries unlocked. With the build.rs .git/index worktree rerun (B288 confirming).
  Both are B303 `build-waits` (Kiro), running.
- **B288 `sensor-forward-test`** (glm54; brief `docs/lanes/briefs/B288-sensor-forward-test.md`). **Landed 57e87efbb**
  (c415ab12a; Opus medium review: land, no fixes). Test-only: `read_forwards_the_always_sensor_setting`, a drop guard
  that puts the setting back, and a test lock the C smoke test takes too; both `read()` mutants fail it. Without the
  lock the test pair failed 271 of 2000 runs, with it 0. Nit: smoke.c can leave the setting on only if it already
  fails mid-toggle.
- **x-boss hold starves the release** (release 164, 2026-12-14 05:43-06:1x). While ffx-multiplayer HOLDS,
  `tools/xleft.sh`'s one-player rule polls `flock -n -x` every 10 s, so whichever waiter polls first wins, not the
  oldest. Release 164's walk check waited about 30 min behind lane players. Fix: a FIFO ticket queue (a numbered
  ticket dir; the lowest live ticket goes next) with release.sh players first. Small tools lane; tests on scratch
  lock files.

- **B308 xboss-fifo landed ea028a9ae** (d65e9913b; agy lane, Opus-medium review: land with follow-ups, 2 fixes:
  helper copy inside the best-effort rsync 919d95040, queue test drops inherited hold overrides 27d60b43e). Under an
  ffx-multiplayer HOLDS, x-boss waiters queue first come first served (`~/.ffxu-mp-hold.q/`), release players first.
  Follow-ups: the HOLDS path has run only in the unit test, so watch the first live HOLDS; shellcheck not installed;
  `.counter` never resets (harmless).

- **B306 cloister-followups landed c56322770** (4598689ea; glm-5.4 lane, Opus-medium review: land with follow-ups,
  1 fix 193d86cdf manual cloister check 300 s + timed lines). Hidden Status/Arena scrollers take no focus; a
  reflection test checks every field-menu page; cloister self-tests are dev-only. Post-land the page test caught
  B304's Arena article scroller (the lanes never met); lead fix acd5c21dd. Owner check 280. Follow-ups: (a) run the
  settle loop's battle/results branch live once; (b) the Kilika warp takes ~150 s of the manual check (B309 may
  help); (c) Status self-test's 10 s menu-open limit fails under load (B310); (d) 8 self-tests force battle wins
  without an IsDev gate (B310); (e) the page test sees only constructor-built controls.
- **B302 x2-models landed db3211e56** (792fc6055; Opus lane, Opus-high review: land with follow-ups, 5 fixes:
  outfit lookup 0 B/frame f1bcd1ce4, failed import falls back to FFX 8f83e52e4, missing archive probed at most 1/s
  b6ca26dd8, `pose/cloth` probe bd3673bc7, drape reads bones once per tick 8cd7e3578). Owner check 281. Follow-ups:
  (a) `fx.blend-begin`/`fx.tick` allocate every battle frame (not lane code); (b) a quiet swap on/off cost run on a
  box with the archive; (c) hiku08 close-up framing; (d) the battle model-detail self-test needs `--devsave=105`
  with `--battle=34,0,0` (dev-tools.md).
- **B300 battle-fx-2 landed c29839b37** (2e4d33a82; Opus lane, Opus-medium review: land with follow-ups, no code
  fixes). Compact gear flames sized from the gear's shown box and centred on the game's own fire centroid (Rikku's
  claw, Wakka's ball, Lulu's doll). Thrust Kick: the game hides the kicked member (0x12) and never animates them.
  Owner check 282. Follow-ups: (1) owner decision on an FFXU fly-off for ejected members (Thrust Kick, Banish-type,
  Bribe, Yojimbo leaving); (2) check the other ejections live; (3) enemy burning gear live; (4) weapon-fire pass p95
  +0.3-0.6 ms with three plumes (FireReplacement mesh build and lights), if wanted; (5) `--pose-fight` stalls in
  Classic at YKT-63.
- **B307 voice-hold-scope landed 5dc23610f** (8e0ca6634; Opus lane, Opus-high review: land with follow-ups, no
  fixes). The ×2 voice hold applies only to dialogue windows (`is_dialogue_window`); menu and tutorial-panel windows
  no longer wait for a voice. Owner check 283. Follow-ups: (a) a native test that pins the per-tick drop in
  `on_control_message_window` (and whether the sticky drop should be re-checked per press); (b) `voice_x1_ms` returns
  a stale `last_closed` for an inactive slot: return -1 or clear it on room change/load; (c) a `--msg-trace` census of
  voiced opens over story devsaves; (d) the B98 msg-skip self-test's 50 ms double press can merge on a busy box: hold
  each press for two updates.
- **B309 warp-settle landed a25c2f871** (36d57c5a5; agy lane, Opus-medium review: land with follow-ups, 2 fixes:
  look-only warp tests wait for control or 5 s shown again 614a606b5, a zero-allocation test that can fail
  060e90a6d). One shared "warped room is shown" check (`SelfTests/WarpWait.cs`) for 29 self-tests; dev tooling, no
  owner check. Follow-ups: (a) a "level changed since the warp" guard for the thin edge before the cover shows;
  (b) tune the 5 s grace if a look-only test in a room that gives control is ever seen passing on it.
- **B310 battle-win-gate landed 3e3e3012e** (0527f21d9; agy lane, Opus-high review: land with follow-ups, 4 fixes:
  one-shot native permission 1093723e7, one dev rule (BuildFlavor reads FfxGame.IsDevBuild) b4feb724c, release
  `--battle-win` logs a refusal 40a2b0e0a, Status self-test re-taps only after the last tap played e59dadfe3). A
  release player can't force a win: the import is compiled out of release Interop and native refuses without the
  start-time permission. Dev tooling and safety, no owner check. Follow-ups: (a) census other self-tests' timed
  re-taps that skip `IsScanTapBusy`; (b) click the F12 "Win this battle" button live once; (c) one B92 multipart
  run (Echuilles `9,1,0`) with the gate.
- **B311 msg-followups landed 8ac6fb7ef** (49832e09a; agy lane, Opus-high review: land with follow-ups, 2 fixes: room
  change and load also drop still-open lines, so a voiced line open across them can't become the new room's
  `last_closed` 7ee0cbbc0 (+test); docs say what `--msg-skip-double-ms` means now c6c896121). Native tests pin the
  per-tick voice-hold drop (kept sticky: a drop only returns the window to the game's own timing);
  `voice_x1_ms(closed=false)` on an inactive slot returns -1; the B98 msg-skip self-test's double press is paced in
  updates (3/3 live). Tests only, no owner check. Follow-ups: (a) no live test of a double press under 4 updates:
  a `--msg-skip-double-updates=N` mode or a native two-edge unit test; (b) a live room-change run with a voiced line
  open across a warp (a `MsgPagesTest` step).
- **B312 fx-battle-allocs landed 976ef27a0** (0e4634d47; agy lane, Opus-medium review: land with follow-ups, 2 fixes:
  one tested `FloatSort` in place of two heapsort copies 159649d7c; decode scratch sized only for decoding frames,
  not up to 160 always-1x copies of ~130 KiB each f7f2664ff). Battle 34,0,0 `fx.blend-begin` 655 → 0 B/frame,
  `fx.tick` 978 → 0; `EffectAllocTests` pin it (mutations M1-M5 each fail a test); sweep 3/3 exact, fx-verify 0
  mismatches; post-land EditMode 295/0/4. No owner check (no visible change). Follow-ups: (a) bench GC still
  ≈ 0.86-0.9 KB/frame outside the fx spans: a probe sweep of the other spans; (b) the devsave 7 effects battle has
  too few captures for an fx-verify total line: print the verify count at the end or use a busier battle; (c)
  `FireDetector.MedianInPlace` and `ClothFallback` still use Mono's allocating float sorts (build time, not per
  frame): move to `FloatSort` if they show up in a probe.
- **B317 grid-lines landed 450aef31d** (00961e855; agy lane, agy Neon review: land, 5 fixes: miter cap 5f4558ca4,
  cached tessellation + bulk mesh upload 7b2b1b8c6, Fit cursor card/idle churn/language 460364719, zoom while
  dragging + footer clamp f549b328a, reopen edge test 00961e855). Fit canvas draw 4.98 → 2.92 ms (below pre-B317
  4.58); unlocked-by from the game's ActMask; 65/65, post-land compile + SphereGrid|UssStyleSheet 65/65. Owner
  check 284. Follow-up: re-measure open_idle/panning main work on a quiet x-left (the review's after-run shared it
  with a headless browser).
- **B305 hanging-braids landed 2c6a90b05** (610938284; Opus lane, Opus review 6212f7e61: land with follow-ups, fix
  bf1c06f5a; two later lane commits read by the lead: stance band 40-80° e47958152, paused carry per node
  735d41c27, each with a test failing on the old code). Rikku's HD braids hang by head tilt; main +0.22/+0.28 ms
  (battle/field, aim +0.2), GPU +0.05/+0.12, 0 B/frame; post-land compile + Hair|Cloth|ModelDetail|PartyHair|
  HairStrand 212/0/24. Owner check 285. Follow-ups: (a) WriteRows roll near 180°; (b) culling bounds while lying;
  (c) `--pose-lie` + `--pose-head` together; (d) no runtime glue test; (e) B302's rest target needs bone chains, so
  it can't drive bone-less HairSurface sheets; c007's ribbon braid is game cloth.
- **B314 results-smooth landed dd7ec0e6b** (5224225b8; agy lane, agy Neon review: land with follow-ups, 6 fixes:
  gear-full banner + resize 5ab02e3d0, row text clip + exchange cross-fade 9464c1f70, animating cost d6dc9564f,
  retarget/close fade/slot order + stronger self-test 246828fd0, AP midpoint hold 5c574a346, quantized layout
  writes 153f10041). 204/204, self-test both looks 0 pops, snap mutation fails it, sweep 3/3; settled 0 B/frame.
  Owner check 286. Follow-ups: (a) under `--speed=4` the self-test's battle tap spills a Confirm into the results
  screen (harness only; the view runs on real time); (b) re-measure `--results-smooth-cost --exclusive` on a quiet
  x-left; (c) reuse `SpoilsModelStage` slots if gear-count churn ever needs 0 B/frame.
- **B315 float-sort-rest landed e5b969ce1** (c2b555eaa; glm54 lane, glm54 review: land with follow-ups, 4 fixes: NaN
  order as Mono's 8b9b0e5cb, guard sees `this.`/`base.` sorts f4fe99f05, cloth cost tests as a ratio to a same-run
  machine loop 6ddbd3741 + 9434e6e4d). Ten float sorts in `Runtime/` on `FloatSort` (0 B per frame), `--fx-verify`
  total logged once on quit. Post-land compile + filtered EditMode 302: 301/0/1. No owner check (nothing visible).
  Follow-ups: (a) the guard is lexical (a float list reached through a name its file doesn't declare is unseen);
  (b) a job-shaped cost reference would also cancel job starvation; (c) the domain-reload half of the exit-hook
  check was reasoned, not run.
- **B313 selftest-retaps landed a95d810de** (bb93cec45; glm54 lane, glm54 review: land with follow-ups, 4 fixes:
  AeonPages Triangle re-tap cf04ca9d6, source-scan rule path + allow list 28d7f82aa, `TapUpdatesIfIdle` result
  fe05a5078, B317 grid-lines Enter re-tap cf7a0f415). Self-tests re-tap only when the last press was taken
  (`IsScanTapBusy`); no player-facing path changed. Post-land compile + filtered EditMode 173/173. No owner check.
  Follow-ups: (a) timed re-taps in self-tests outside `Runtime/SelfTests` (60 sites in 19 files) and in 5
  non-self-test files (9 sites); (b) the rule can't see a `TapUpdates` wrapped in a helper, lambda or local
  function; (c) `--selftest-popin --devsave=8` fails at x1 and x2 on ffxu-dev itself (builds 169 and 170 too).
- **B318 speed-16x landed 28c8ff3da** (6bc3d5fac; agy Neon lane, agy Neon review: land, 3 fixes: wheel through
  `PickChoice` 09bda6145, pc-menu spacing + `UiSelfTest` scale settle + `CutsceneSkipSelfTest` ×8 clamp a61f49c9f,
  native ×12/×16 stretch tests b49dc6859). Speeds ¼× to 16× incl. ×3/×12/×16, ten buttons in Settings › Game; the
  native clock and audio stretch go to ×16; the cutscene skip stays at ×8. Owner check 287. Follow-ups: (a) heavy
  field rooms (bsil00, ~7-8 ms/tick, 9-tick cap) top out near ×3.1-4.4 at ×12/×16; (b) `TextureVideo` at ×16 and
  real pad navigation of `PcMenuChoiceRow` are left to the owner check.
- **B323 intro-skip-hint landed 16dae2651** (f3b438a1c; agy Neon lane, agy Neon review: land, 5 fixes in fbb9ae3f9
  and 48790d47c: boot curtain/hint z-order ping-pong (`UiOrder.ForwardUnder`/`PlaceAfter`), 1-frame auto-skip race
  on Skip intro On, start-up pack and pad guards, timing 0.25/5.0/0.5 s, refresh on 0x15c→0x15d, self-test scale and
  FMV modes). A hint names the real skip input on non-skip presses during the intro phases; withheld presses never
  reach the Title. 0 B/frame steady state. Post-land compile + EditMode 335/335. Owner check 288. Follow-up: if PC
  `PostReset` ever re-enters 0x17→0x15c→0x15d in-process (not WM_CLOSE), the map-based detection already covers it.
- **B319 sensor-overkill landed 4e72b12e0** (3c1aec0a4; glm54 lane, agy Neon review: land with follow-ups, 3 fixes
  1f8c97975/5ba26e161/a8ebb2418: empty row hidden when there is no overkill, Scan stat row fits 255/255/99999,
  `Parse` length guard, `--sensor-cycle` self-test, party-aim tests). Native reads actor +0x5a4 and `NO_OVERKILL`
  (Sensor header 52→61 bytes); the line shows the threshold itself (the game's check is `counter <= 0`). Post-land
  native clippy/build/install, native 633/0/2, compile, EditMode 23/0/1. Owner check 289. Follow-ups: (a) Lua
  overkill threshold → B328 lua-overkill (owner: always readable, plus whether Sensor is on, gated helpers ok); (b) `SensorSelfTest.FieldReady` can start a battle before the
  field settles on a saturated x-left.
- **B325 yunalesca-eyes landed 2d54b9469** (e07acfa29; agy Neon lane, agy Neon review: land, 3 fixes: parser
  overflow + primary flag ae185deea, dual-skeleton map collisions e87abc0b9, last hardcoded `SkeletonNode_` lookups
  d44afeae9; test 4081e11d5). Yunalesca (`m130`) keeps her eyes and tongue on a second skeleton `SkeletonNode2_*`;
  FFXU parsed only `SkeletonNode_`, so those 25 joints stayed under the floor. `TryParseSkeletonElement` now reads
  `SkeletonNode<digits>_<n>` everywhere bones are mapped, primary first. Census: 872 `chr/` models, only `m130` has
  a numbered copy. Owner check 290. No follow-ups.
- **B321 zanarkand-cloister landed 0c1f5f322** (51dd71af6; glm54 review: land with follow-ups). The Zanarkand
  cloister skip lands in `dome02` (story 2775) at Spectral Keeper, not the Chamber of the Fayth. The post-boss wait
  at story 2780 is the game's battle results (`MenuOpen 0x40010100`): Confirm goes on to 2785/2790. New self-test
  flag `--cloister-menu-confirm` (8ceccbc2c); Bevelle devsave 71 documented (9d39da22a). Owner check 291.
  Not checked: a real-solve control (no Zanarkand site for `--selftest-cloister-manual`, no devsave at 2775).
- **B316 x2-low-hp landed 19640b006** (5aff1c2cc; agy Neon lane, agy Neon review: land with follow-ups, 3 fixes:
  B172 mod clips on split-pelvis rigs f7edf473f, `BindDetachedBodyBranches` tolerance in shown-skeleton space +
  decoy guard 75a9bbf2d, a non-unit leg-ratio test). Split-pelvis rigs get a `Pelvis` bone (rig map format 3):
  302 of 312 person rigs; FFX-2 Yuna/Rikku keep hips and legs together at low HP. Cost flat, sweep 3/3. Owner
  check 292. Follow-up: Yuna's braid (`Cloth.0`) drapes forward over her chest in the deep low-HP kneel
  (`ClothChainDriver` side preservation, not retargeting).
- **B329 airship-list-language landed a7d696834** (670149289; owner bug, urgent; agy Neon lane, agy Neon review: land,
  4 fixes: no per-frame allocations in the language lookup 53999319d, `RebuiltRoom` keeps the logical level
  48aac7102, fallback dedupe + retry d88934ff2, AllocCounter tests 2efbfe593). The game swaps `hiku21` for
  `hiku21`..`hiku30` by language in `graphicFieldMapLoad`; FFXU always drew `hiku21` (Japanese). New
  `LocalizedAssets` picks the asset folder by `World.Language` and keeps the logical map level; the same class fixed
  for `menu*` icon sheets, `help*` diagrams and Chinese Overdrive slot textures. Census 71,979 VBF files. Owner
  check 293. Note: concurrent windowed players on x-left can steal focus during Save Sphere input in self-tests.
- **B320 boss-bars landed f2f3749f0** (aa7ccee6a; owner request; agy Neon lane, agy Neon review + owner feedback
  round 1: land, 8 fix commits: API 14 caps b5b1c57b6, native/C# wire tests 75f301550, float + live Overdrive
  6790a156e, GC −45% bc87b9a7b, high-res SDF atlases + "A" crossbar + Herald styles 4c87fee7b, blade-clipped chip +
  Cinzel fiend plates + frosted glass 0e519c05d, phase capture + Linear glass 31ed9abb7/2b6c83e7d, AddThreeStopPoly
  aliasing 1ac429a44). Bundled Lua mod `boss-bars` on Mod API 14 (`ffxu.ui.claim`, `ffxu.ui.settings`, battler
  `raw_hp`/`raw_max_hp`/`overkill`, native `extra_flags` in FXBV padding byte 11). Cost on vs off: main +0.28 ms,
  GPU +0.17 ms, mods alloc +12.2 KB/frame. Native 733, sweep 3/3. Owner check 294; gallery round 2 at
  `~/served-html/ffxu/boss-bars/`. Follow-ups: mods alloc 12 KB/frame (Lua proxies) toward 0; BFA's twin helper
  names cut short in 220 px plates; epithet "MOTHER OF THE ETERNAL CALM"; owner's call on tier colours and the
  mod's size/place; Yojimbo still uncaptured (no developer save). B328 lua-overkill builds on API 14.
- **B322 subtitle-skip-focus landed 2a411c6f2** (045f75f91; owner bugs; glm54 lane, glm54 review: land with
  follow-ups, 4 fixes: a failed/stopped host drops the auto-input hold 9368e713f, key gate in
  `GameInput.KeyThisFrame` + Poll wiring test 3594ba732, "limit lifted" logged only when a lift is in force
  9a3042006, README 96dbf63a4). Subtitles default to 140% (an old 100% moves once); a cutscene skip keeps going
  while unfocused (`HoldAutoInput`), player input still gated. Whole EditMode 3667/0/38, 21/21 planted faults
  caught, sweep 3/3, cost flat. Owner checks 213 and 259 updated. Follow-ups: devsave 7 `=choice` ends at Control
  not Choice (self-test exits 1); `CloisterView` and Blitz Tech Copy's held key still wait for focus (same class as
  bug 1321, the Sphere Grid sweep: use the hold); a failed host leaves the skip's speed raised (older).
- **B326 zombie-pulse landed e9e5d87e2** (owner bug; agy Neon lane, agy Neon review: land, 4 fix commits: AHS2 ring 8 →
  32 updates for ×8/×16 + guarded dev writes and exact FFI types 898df0c27, `ActorStoneLook` no-previous-update
  blend, room change, F7 mesh swaps and reserve portraits 9661895d1, self-test ×8 and spells e5a3475d8, Berserk +
  Zombie alternate as the game does d938ba6e4). The game's `Ch_DrawMain` shade colour (`Ch +0x330..+0x348` × `+0x360`)
  now tints `ClassicSurface` characters in both looks: Zombie, Berserk, Curse and script/spell shades. Native ring
  `actor_hsv.rs` (ABI `AHS2`). Cost flat (main −0.02 ms, GPU 0, 0 B/frame). Native 638, sweep 3/3. Owner check 295.
  Follow-up: `ColorMask RGB` on subtractive `ClassicEffect.shader` passes (dark-smoke readback alpha).
- **B328 lua-overkill landed 1c47e877d** (5184bbbd7; owner request; agy Neon lane, agy Neon review: land, 2 fixes:
  `ModRuntime.TurnOff` clears the Sensor/No Overkill/scanned state + gating tests 3f70523ae, stale stride comment
  1179c9b70). Mod API 15: `ffxu.state.sensor` and `no_overkill`, per-battler `scanned`, `overkill_threshold` /
  `overkill_left` (FXBV battler record 80 → 88 bytes, `+0x5a4` and `+0xf60`), and `raw_*` twins of every gated value
  (HP, MP, overkill, Overdrive gauge). `revealed` now honours `SensorHidden` until scanned; boss-bars' default view is
  unchanged, older mods see nothing new. Native 740, EditMode 196/0/1, live 4/4 (no Sensor, Valefor Sensor, Scan,
  boss-bars on Geneaux), sweep 3/3. Owner check 296. Follow-ups: `scanned` flickers true → false → true for 1-2
  updates as Scan closes (latch it); live per-battler elemental affinities (`+0x5da..+0x5dd`) with raw twins.
- **B324 cid-tears landed 216ca7e58** (7bf8312d0; owner bug; agy Neon lane, agy Neon review: land with follow-ups,
  2 fix commits: live `ShaderParamBuffer` read for all 6 character texture-animation layers incl. the
  `SetMaterialUV` scroll mode that never fills `target`, fragment-only `FFX_CHAR_CTA` variant, CTA-only property
  blocks so other submeshes keep SRP batching bddcf6268; bench + close-up shot modes a042287e0). Native
  `char_texanim.rs` reads each material's live parameters with bounds checks. Cid (`n257`) cries in `hiku08` (save
  470) in both looks; Rikku and Tidus blink cleanly. Cost within noise (≤ +0.02 ms main/GPU), 0 B/frame, sweep 3/3.
  Owner check 297. Follow-ups: HD field models (`c10x`) and FFX-2 outfits (`x2_*`) get no CTA (UVs differ; B116
  procedural blink stays); OpenGL cost not timed separately.
- **B331 light-flicker-1x landed 37fa82394** (c190c17d9; owner bug 1051; agy Neon lane, agy Neon review: land with
  follow-ups, 5 fix commits: false positives cut (dock ripples, `FrameBuffer`/video programs, far/degenerate draws, flat
  water; `ptkl10` 44 → 11, `znkd10` 19 → 10, `guad06` 16 → 9), `EffectDrawFilter` before AtOne (no pyrefly double
  draw), GPU-blended AtOne mesh (×4 cost +1.83 → +0.03 ms, 0 B/frame), settled effects stop scanning, mixed 3D+flat
  lights kept and stable visit to visit (7/8 rooms identical). Live `mtgz07` both looks PASS, sweep 3/3. Owner check
  298. Follow-ups: `RoomAnimTest --room-anim-warp` should wait for unpaused (`bsil00` rig import); 2D layer lamp
  animations (`kami01/02`, `hiku05`) stay at game speed; `hiku08-fp24` sits on the 3 s dwell boundary.
- **B335 cloister-doc landed 84ed39018** (fff123cd4; owner request 2026-12-14; glm54 writer, agy Neon review: land, 8
  fix commits: Besaid map 103 `bsyt0500` + `Native_MoveWait` stall, Kilika map 44 + room 108 entrance, Djose `0xbad6`
  guard + `+0x47a` settled, Macalania `w35 e4` does write story 1550, Bevelle `bvyt1200 w22 e1` jumps to map 227, B139
  manual path + port checklist in the overview, upstream note synced). Docs only: `docs/cloisters/README.md` plus one
  page per cloister; 162/162 citations, 55/55 links. Sent to ff33-chief and exe-wasm-conversion-ffx-test to check
  their skips against it. Follow-up: `docs/upstream/ffx-wasm-cloister-skip.md` table rows (lines 24-28) are over 120
  characters (older than this lane).
- **B334 spectral-keeper landed d740bb7db** (agy Neon lane + agy Neon review: land, no follow-ups): not-a-target parts
  (glyph circles) hidden from boss bars and HP labels live on 3 bosses; KO hits push ragdolls away from the attacker.
  POSTLAND OK (native clippy/build/install/test, Unity check, EditMode
  `BattleInfo|BossBar|Modding|Sensor|Encounter|Ragdoll|BattleHud`). Owner check 299. The trial floor block over the
  battlefield is B341.
- **B332 auto-input-unfocused landed 722087ebd** (glm54 review: land with follow-ups, 4 fixes). Lead resolved a
  `docs/dev-tools.md` conflict with B335 (both sides). Follow-ups: (1) cloister-skip Confirm taps, auto Tech Copy, logo
  skip and a load's way out of menus not proven live; (2) switch-off/come-back proven by EditMode only; (3) a per-frame
  hold lease would close the tick-condition class; (4) click-walk's queued arrows pile up unfocused; (5) a sweep paused
  while unfocused ends as "Action stalled" after 10 s. Owner check 300.
- **B330 damage-number-linger landed ae80eab3e** (glm54 review: land with follow-ups). Follow-ups: same-text numbers
  within one host frame at ×8 share a label; a hitch frame costs up to one `Step` (0.1 s) above ×1; an expired copy
  stays listed at opacity 0 until the next game update; a label's first hide allocates 240 B once. Owner check 301.
- **B333 double-input-speed landed 20786ae5e** (agy Neon review: land): native input clock + `TOGetPadStatus` hooks,
  GameInput edge events. Follow-ups: the native PC save overlay's `SaveData_PollRepeatInput` still repeats by frame
  count (unused by FFXU's own save flow); under extreme CPU starvation a 2-update tap can pass the 233 ms repeat delay
  on `rep`. Owner check 302.
- **Batch land 2** (B332 + B330 + B333, one combined check, Max 2026-12-14): POSTLAND OK (native
  clippy/build/install/test, Unity check, one EditMode run with the union filter).
- **B336 x2-hair-see-through landed 498a8ff0a** (d555bdce5; agy Neon review: land with follow-ups): FFX-2 Yuna and
  Rikku hair no longer punches background holes. Follow-ups: one Party Picker shot with `--x2-yuna --x2-rikku` on
  x-boss; the x-boss hold lock that outlives its run is B342. Owner check 303.
- **B337 speaker-names-2 landed 08772f6c8** (da5f5e3fb; agy Neon review: land, 3 fixes: movie mode, unmarked windows,
  centred blitzball subtitles keep the game's pitch): fayth and `mtgz02` Window 1 speakers get their own styled line.
  Owner check 304.
- **Batch land 3** (B336 + B337, one combined check): POSTLAND OK (Unity check, one EditMode run with the union
  filter).
- **B338 bossbar-kill-overkill landed 42331d239** (d59bdc075; agy Neon review: land, 2 fix rounds): the killing damage
  plays out over the dead bar and plate; four Overkill looks in Settings › Mods › Boss bars. POSTLAND OK (Unity check,
  EditMode `BossBar|Modding|HudAnim|BattleInfo|Lua`). Follow-up: pre-warm 8 `_underLabels` in `ModHudView.Attach()`
  to drop the one-time 3-5 ms spike on the first look-D overkill of a session. Owner check 305. B340 builds on it.
- **B342 xboss-hold-release landed 742177472** (a79ac4cbb; agy Neon review: land, 3 fix commits): the x-boss hold
  lock (fd 7) is let go as soon as the player exits, the remote runner is capped, and the queue skips holders whose
  player has gone. POSTLAND OK (batch 5). Tooling only, no owner check.
- **B346 tint-glass-default landed 5e803befd** (03706c806; lead quick review): boss bars' "Tint glass to boss" is on
  by default (row, `cfg` fallback, `mod.toml`); saved choices are kept. POSTLAND OK (batch 5, Unity check + EditMode
  `BossBar|Modding|HudAnim`). Owner check 306.
- **B343 ops-tap-regression landed 8afa6266b** (422abf31c; agy Neon review: land, 2 commits: glossary text, pad
  sub-frame withhold + legacy `\` bind tests). Release 180's cameras failure was box load (5-8 fps put the old double
  tap outside its 0.35 s window), not B332/B333. Owner's call: `\` is now one tap and a fixed FFXU key, kept from the
  game. Also fixes three real GameInput bugs (same-frame release + re-press on keys and pad, a new keyboard's first
  event). Live x-left: ops-cameras quick PASS at 60 and 8 fps, input-speed 58/58, resume-control PASS. POSTLAND OK
  (Unity check + EditMode `GameInput|FfxuKeys|OpsCameras|SelfTestInput|Operations|AutoInput`). Owner check 307. The
  release's cameras check is back in for 182.
- **B347 movie-ask-stuck** (started 21:5x, Opus medium): owner's "missing" BMB_us/SIN_us after the Overdrive Sin
  fight (build 179). A movie closed mid-read (a quick load at 0.5 s) parks its read in `MovieView._left`, and
  `AskStock()` drops it without `_asks.Ended()`: the one-ask gate stays live, so no later movie is ever asked for
  (name card, ended at 10 s). From B226 movie-watch (2871994f9, 12-11), in every build since.
- **grant-ap-spheres review landed 7c242c30e** (d5e7662ac was the owner's request; agy Neon quick review: land, 3
  fixes: AP/item grants refused during an active save load, fresh state pushed before menu action and cheat
  callbacks, the filter box loses focus on rich clicks). Batch 6 POSTLAND OK (native + compile + union EditMode).
  Owner check 310.
- **B339 sin-airship landed 3b577de47** (96fe6a296; agy Neon review: land with follow-ups, 5 fix commits; 235/235,
  sweep 3/3): mirrored actor roots (det < 0) no longer turn a left/right mirror into an up/down flip (Sin's Right
  Fin, Gemini B: owner 2154); per-actor winding on mirrored skinned bones (`SkinMirrorCull`, O(1) when nothing is
  mirrored); Cid's CTB slot shows the airship (icon type 0x17). Follow-ups: Overdrive Sin attack live check plus the
  boss-bars gallery; a single submesh mixing both bone parities would need splitting. Owner check 308.
- **B340 final-form-blur landed 4dce11290** (5ff69bcad; agy Neon quick review: land, 2 fixes: mod/watermark SDF
  atlases freed on HUD teardown and quit, pooled labels refresh metrics when switching watermark/normal). Owner
  check 309.
- **Owner reports 2026-12-14 21:21-22:33 (build 179, 20):** movies → B347 (ready, in review); Gemini B upside down →
  B339 (landed); Sphere Grid labels (2214/2218/2227) → **B348 sphere-grid-labels** (agy); fiend bar vs command
  menu jitter, capture counter overlaps (2147/2157 + the build-171 counter/minimap note) → **B349 hud-overlaps**
  (agy); Triangle-menu mouse Back, scroll bars, overdrive hover text (2121/2133/2205) → **B350 menu-chrome** (agy).
  Queued: Sin water harsh edges and too reflective in Remastered (sins00 2143 x2); game speed has no effect in the
  sins02 field (2211, cause unproven); Leaping Swing ground-effect texture error and similar moves (2233); Anima's
  CTB avatar too wide from her chains (2148); map fog of war + forced-direction waterfalls (2150, feature); recheck
  Sinspawn Genais kill/overkill on bars after B338 (1919, build 177).
- **B341 keeper-battlefield landed 8e5e6d4c9** (62097a78c; agy Neon review: land, 3 fixes: truncated 2D layer link
  reads never set the flag, `LayerStates.Reset` clears Flags/Update, an active rebuilt room hides on camera-less
  frames). The game unlinks dome02's 2D layers for the fight (`rcbgScene +0` bit 0 via Native 0x802c/0x802d);
  `FLAG_LAYERS_UNLINKED` now hides them, their fills and SSAO. Native 747/0/4, 36/36, sweep 3/3; POSTLAND OK. Owner
  check 311 (also the owner's "mines don't show" in this fight). Follow-up: `ClassicProjectedLayer.shader` doesn't
  read per-layer `_LayerAlpha` for rooms that fade single 2D layers with `MapPartSetAlpha`.
- **B347 movie-ask-stuck landed 112fd255e** (effe4f902; agy Neon review: land, 3 fixes: a read failing to start
  twice fails the movie, the self-test blames the gate on zero asks, a delivered stock file satisfies any queued
  ask so no redundant second read). The one-ask gate keeps the parked read and frees on every close; a 3 s watchdog
  logs the gate state once and asks. 201/201, live reload-over-movie PASS (picture at 6.09 s), sweep 3/3; POSTLAND
  OK. Owner check 312 (the owner's "missing" BMB_us/SIN_us, build 179).
- **B348 sphere-grid-labels landed 479e18ed3** (54402050b; agy Neon review: land, 3 fixes: inspector buttons at
  panel 0.80, inspector vs the wide panel, sweep banner and toast clamped to the dock). 79/79, live 2 sizes, sweep
  3/3. Owner check 313. B358 sphere-stock builds on it.
- **B349 hud-overlaps landed 3f51b9320** (8e42d45f9; agy Neon review: land, opt-in anchored `avoid_hud` and
  translate-only placement). Shared `HudAvoidance` keep-out; capture panel top left; encounter counter off the
  minimap. Lead resolved a `ModHudView.cs` conflict with B338 (both sides; `TryGetGroupShown` stays public). Owner
  check 314. Follow-up: player-dragged mod windows (if added) keep `AvoidHud = false`.
- **B350 menu-chrome landed ada948170** (99c5b7bc6; agy Neon review: land with follow-ups, 2 fix rounds: Back guards
  and no double cancel, hover cleared on click/scroll, Shop hover). 207/207, live 2 sizes, sweep 3/3. Owner check
  315. Follow-up: hover footer descriptions for Customize/Aeons ability rows, Equipment auto-abilities, the Sphere
  Grid Use-Sphere rows and Arena/Help rows.
- **B353 ctb-chains landed 900270f4f** (2f3fbe881; agy Neon review: land, 2 fixes: outlier pruning only above 4x the
  median radius, so 9 of 10 aeons keep every point; Core run once per update with 0 B alloc, 55/97 us). Anima's CTB
  portrait 22% -> 83%. 82/82, sweep 3/3. Owner check 316.
- **B351 sins-speed landed 0fb5a83f5** (Opus-high review: land with follow-ups, 2 fixes). Inside Sin and the other
  rooms the game holds at x1 now speed up, except the booster's own story points, timed mini-games and battle magic.
  Owner check 317. Follow-ups: add the mihn00/07/08 level hashes to `room()` (log prints room `-`); sins02's x4 is
  capped by the room's own ~96 ms update cost (a cost lane if the owner wants a true x4 there).
- **B345 ragdoll-float landed f5d614684** (agy Neon review: land with follow-ups, 3 fixes: bone scale in
  `RestPlaces`, swing/twist `Widen` split (Rikku 8.5° -> 6.6°), RestHeight clamp + unsettle + game-time census).
  KO'd bodies drift underwater; Rikku no longer stays curled. 334/334, sweep 3/3. Owner check 318. Follow-ups:
  re-capture a low-HP Rikku KO without Sleep; `--ragdoll-cost` lying phase should wait `Medium.Settle` (9 s) in water.
- **B356 esc-music landed 2892b3817** (agy Neon review: land, per-bus native pause/fade + `--esc-music`). Music and
  ambience keep playing in the Esc menu. Owner check 319. Follow-up: the per-bus Music slider doesn't reach native
  music while Esc is open (`AudioReplacementView.Update` returns early on an unchanged snapshot).
- **B359 hold-repeat landed c0d30ba15** (agy Neon review: land, 3 fixes: stale first-press double trigger +
  `InputManager_ClearHoldTimers` hook, hold timer across `ctrl == 0` gaps + dummy controller, self-test coverage).
  Held directions repeat and speed up the same at every game speed. Owner check 320.
- **B358 sphere-stock landed 76df6a870** (agy Neon review: land, 2 fixes: short tags in all 8 languages, hovered-chip
  tooltip + pool hygiene). 87/87, sweep 3/3. Owner check 321. Polish: at 162% a row-1 chip's tooltip can cover a
  row-2 chip while hovered (anchor below `#sphere-topbar`).
- **B344 cutscene-skip-fast landed f8e39e7f8** (two agy Neon reviews; second: land, R1 native refusals on save
  screens and movies, R2 multi-page unvoiced lines; 785/0/4 native, 413/0/1, sweep 3/3). Lead resolved a
  `RealDataIsolation.cs` conflict with B356 (both reset lines). Owner check 322. Note: `bvyt10` (devsave 72) passes
  at speed only with B351, now landed.
- **B352 sin-water landed f7ecfbbf6** (agy Neon review: land with follow-ups, 1 fix 4871ef427: per-caster stencil
  dedup for floor shadows + hybrid box pass). Rebuilt 2D floors no longer write depth: sins00 cut-outs gone, 12/78
  rooms fixed, 0 regressions. Owner check 323. Follow-ups: room lists in `Rooms3D/README.md`, `FfxuRoomFloor.shader`
  and `WaterRulesTests.cs` name the wrong 4 rooms; Footprints need a floor pass if a 2D-only room ever gets sand
  prints; track mcyt04's crystal-pedestal layer diff and foreground `FireReplacement.LightPass` diffs under Rooms3D.
- **B355 airship-unlocks landed 458da50cf** (agy Neon review: land, 2 fixes: password overlay z-order and clicks,
  idle `update` 0 B via API 17 `airship_changed`). 228/228, live x-left, sweep 3/3. Owner check 324. Polish: password
  destinations #2/#3 are named from `macrodic` with " #1/#2" suffixes, not the NavMap list's wording.
- **B357 mods-ui landed df8b04e1e** (agy Neon review: land, rich-text and newline injection in mod labels fixed
  f51b681dd; reviewer merged ffxu-dev and moved the new B344/B355/B356/B359 rows and the Airship card to button
  groups). Owner check 325. No follow-ups.
- **B361 swim-hint landed 040e28b4f** (agy Neon review: land with follow-ups, 5 fixes incl. census false catches,
  white fill and margin, 30 Hz rebuild, menu hints redraw). 270/270, live PASS, sweep 3/3. Owner check 326.
  Follow-ups: `AnywhereLoadView` static key/pad hint arrays and ~12 views' `[Esc] Close` bracket help lines;
  Equipment member strip still labels its arrows `L1`/`R1` on keyboard.
- **Build 185 held (2026-12-15):** full EditMode runs since build 184 fail 3 of 4 times in different ways (a hang then
  an audio-thread segfault; `table[-1]` in `GameInput.ControlOf` from a negative binding action; SIGABRT). Guard
  1d3fa4b3c makes the binding lookups safe; the writer is B363 editmode-corruption's job (Opus high).
- **B364 guard-targets closed, no change (2026-12-15):** owner report 1015 (`mtgz02`, Guard lists only Auron). Guard
  targets its user alone by the game's own data: `flags_target` byte `+0x1a` = `0x8d`, bits 2-3 = 3 ("the user"),
  like Defend, Sentinel and Copycat (19 of 320 commands). Guard puts status 0x1000 on its user, and `MsGetGuardChr`
  then sends hits on allies to that member. FFXU shows the game's list unchanged. Optional UI lane (owner's call):
  self-only picks confirm at once without the one-entry list. Report kept in `.scratch/landed/guard-targets/`.
- **Sinspawn Genais (1919, build 177):** build 177 (`421348c1`) did not yet contain B338 bossbar-kill-overkill
  (42331d239); recheck on build 184 or later (owner check).
- **B362 blitz-sleep-marker landed e49392a46** (6be2806fe; agy Neon review: land, no blocking follow-ups). Each
  player's sleep ticks (`v95`) ride the blitz snapshot (FXBZ v3, size tests both sides); a sleeping player's radar
  marker and arrow draw at 65% in both looks. `--blitz-exhibition` picks the opponent for live runs. Owner check 327.
  Follow-up (optional): poison (`v70`/`v226`/`v281`) and wither (`v71`-`v76`/`v227`) are separate Atel arrays; the
  game's own minimap ignores them.
- **B354 ground-effects landed add6fbba9** (94595a5b1; agy Neon review: land, global `_ffx_effect_copy` cleared after
  effect passes). RWTT ground shatter and 7 special VSP forms (Leaping Swing, Double Reaper and kin), Z-clears, NClip
  culling, alpha clip; textured petrify shards. Native 574/0/4, sweep 3/3, Vulkan + OpenGL live. Owner check 329.
- **B360 results-gear landed 683e787ad** (7113a7d11; agy Neon review: land, fix 49d426014 + dab3ea134: sell prices
  read from the game's `arms_rate.bin` at boot, no shop visit needed). Battle results show slot dots and sell value
  per won item. Follow-up: a file mod that overrides `arms_rate.bin` reaches battle results only after a weapon shop
  opens once. Owner check 330.
- **B363 editmode-corruption landed e612bf0a9** (a4894c7d4; Opus-medium review: land, fix 6d9b84f8c). The build-185
  EditMode crashes were a test (`ResumeControlTests`, B42) re-running `GameInput`'s static constructor; compiled
  code kept the freed arrays. Tests only: the check reads the initialiser's IL, a census bans static-constructor
  re-runs in FFXU code, and `StaticTablesGuard` fails any test that swaps GameInput's tables. 3 full runs 4131/0,
  review run 4154/0. Open: the MessageViewBare 1440 B allocation flake has another cause.
- **B366 blitz-diagonals landed bc9705d92** (77786a515; agy Neon review: land with follow-ups, no fixes). The owner's
  odd diagonals are the game's Manual B mode (`PlayerSetDirFix(0, 0)`: camera-relative, yaw re-latched on a turn over
  0.349 rad); Manual A (`PlayerSetDirFix(1, 0)`) gives exact 45°. FFXU input and the radar frame are right (32/32 live,
  0.0° arrow error). Added: 5 EditMode tests, `--blitz-diagonals` probe, read-only `GameInput` test hooks. Owner
  check 331. Follow-up B368 blitz-mode-badge: mode label + Manual B camera-forward mark, Lua `movement`, probe gate.
- **B368 blitz-mode-badge landed 9ec42255e** (0b43d643e; agy Neon review: land, 2 fixes: label 16 px bold on a dark
  pill for 720p, stale `CameraYaw` cleared on decode). Radar mode label per mode, Manual B rim wedge from the live
  camera yaw (the game's latched yaw would need an FXBZ v4 bump and goes stale off-possession), Lua `movement` and
  `camera_yaw` on `ffxu.blitz.state()` (API 7, additive), 2° Manual A probe gate. 220/220, sweep 3/3. Owner check
  333. Follow-up: `--blitz-diagonals-mode=shots` should assert all 3 mode captures ran.
- **B365 primer-scan landed** (6fa47cb65 + lead merge b1bc4ad3d; Opus-high review: land with follow-ups, 1 fix 3b9f5ea42:
  the scan skips saves whose check word fails, so a damaged file can't feed "learn all"; class test 0b1b5b69c pins
  every cheat gate to all four no-game maps). Primers = u32 at save +0x3d50, bits 0-25, granted through the game's
  own `TkMsImportantSet(0xa004+n)`. Mod API 18 + Primer Helper mod (off by default, cheat-gated). Native 736 pass,
  EditMode 180/0/1, devsave 32 live PASS, sweep 3/3. Owner check 332. Follow-ups: (a) cheats-off refusal toast is
  cut before its reason and its count (25) differs from the button (18); (b) one helper for the no-game map list
  in `cheats.rs` (5 copies); (c) the devsave timing test needs a C# path to the archived saves.
- **B367 alloc-flake landed 78c2acc7a** (fafede14f; glm54 review: land with follow-ups, 3 fixes). Cause: the editor's
  `AllocCounter.TotalBytes()` is Boehm whole-process, so Mono's finalizer-thread burst (when a collection finishes)
  landed in zero-alloc windows. Tests use `Allocations.LeastBytes`: a window where this thread allocated is the
  answer, otherwise least of two in a row; all 37+8 windows converted (BossBars, HudAnimAvoidance too); rule test
  `AllocationWindowsRuleTests` allows raw `TotalBytes` reads only in 8 listed files. Planted allocations fail every
  window. POSTLAND OK. Follow-ups: (a) LookTests' three `Is.Not.AllocatingGCMemory()` tests are the same class
  (skipped in batch); (b) notes still call the editor counter "this thread only"; (c) LeastBytes leaves the GC.Alloc
  recorder disabled and filtered after it returns.
- **B369 gagazet-trial landed 00b1d5499** (86cd23953; agy Neon lane + agy Neon review: land, 2 fixes: underwater solid
  occluder setup 5.4x faster on dense rooms (`bjyt02` 2.6 s → 0.48 s worker), hidden dynamic objects no longer count
  as ceilings). Bug 1034: dry-floor occluder keeps sea flora off floors above the water; Gagazet caves indoors (only
  `mtgz06`/`mtgz07` change class in the corpus census). Bug 1035: drawn rings = game within 0.011°; bounces are the
  game's `mtgz0700.ebp` w22/w7 check. 142/142, sweep 3/3. POSTLAND OK. Owner checks 334-335. Follow-up: `cdsp07`
  sits at indoor 0.84, just under the 0.85 sea-flora cutoff; watch it if the cutoff moves.
- **B371 map-fog landed e2e8ac811** (e00c7ebe3; agy Neon lane + Opus-high review: land with follow-ups, 3 fixes:
  masks rebuild when fog comes back on, `MapView.IsFogRevealed` argument order, fog ABI layout test both sides).
  Native `ffxu_map_fog` reads the game's guide fog bitmap (read-only, copied only on change); only maps
  0x246/0x248/0x24e/0x24f set it, other rooms do no mask work. Minimap, room map and Esc map, both looks, Settings
  toggle, Lua API 19. Live sins02/omeg00, sweep 3/3. POSTLAND OK (native, compile, 413/416/0/3). Owner check 336.
  Follow-ups: (a) `MapView.LoadRoom` allocates its two `FrameWorkers.Run` closures on every call (64 B/frame in every
  room, older than B371); (b) owner choice on hiding markers in fog (the game draws them through); (c) optional
  settings round-trip test for `Minimap.FogOfWar`.
- **B372 mirrored-models landed 19bcd4f63** (894720b87; agy Neon lane + agy Neon review: land with follow-ups, 2 fix
  commits: no per-frame ancestor walk on unmirrored models and mesh swap during fade keeps its fade-depth material;
  dynamic negative-scale map objects). Skinned draws never get Unity's hardware mirror flip, so `SkinMirrorCull`
  flips `_Cull` per submesh when bone world det × bindpose sign < 0, in every culling pass; mirror cameras compose.
  Gemini B, Sin's Right Fin and Penance's Left Arm solid in both looks; B339's old test expectation was wrong. 515/517,
  sweep 3/3, Gemini cost flat. Owner check 337. Follow-ups: (a) `BattlePortraits.Render` allocates 48 + 96 B per
  non-party avatar per frame (older than B372); (b) `LoadingView`, `SpoilsModelStage`, `ReserveGearStage` aren't
  wired to `SkinMirrorCull` (no mirrored assets today); (c) a submesh mixing bone parities would need a split.
- **B381 baaj-underwater landed fc16a1541** (dbc6b35a6; Opus-high lane + agy Neon review: land with follow-ups, 3
  fixes: OpenGL depth remap + sky fallback + derivative-safe early-out, UnderwaterRuntime after FoliageRuntime and
  surface cleared on room/battle change + a fallback when foliage is off, census paths confined and 2-frame drops
  detected). bjyt02: the look is gated per pixel by the water surface (dry_mean 0.444 → 0); bjyt08's flashes are
  the game's (Remastered 9 vs Classic 21). Cost: gate on is ~0.19 ms faster at steady clocks; the 1× p95/p99 rise
  is the RX 5700 XT dropping its clock. Underwater filter 236/236, sweep 3/3. POSTLAND OK. Owner check 346.
  Follow-ups: (a) a one-frame step as the eye breaks the bjyt02 surface (shift the ease band above the surface);
  (b) bjyt08 fp0/fp1 un-hide while the look is held for 0.35 s on surfacing; (c) bsil00 water flicker while wading;
  (d) a Via Purifico devsave for the census; (e) unpause before census warps (bsil03, lchb13).
- **B378 tick-closures landed b43183bce** (06549cb5e; lane + glm54-medium review: land with follow-ups, 1 fix
  625df65de: a room with no walk mesh is asked again a second later, not every frame). Eight per-frame methods that
  allocated 48-176 B a frame now allocate 0 (IL census of 28453 methods; closes B377's `AutosaveKeeper` follow-up).
  POSTLAND OK (compile, filtered EditMode 300/303/0/3). Follow-ups: (a) `GameHost.Update` allocates 64 B a frame at
  `GameHost.cs:382` (the `GuardGilInput` method group, from B374); (b) `AutosaveKeeper.Tick` makes two `FileInfo` a
  second; (c) `CutsceneSkip.Tick` makes a delegate on its tutorial-stall path; (d) `MessageView.Separate` makes two
  arrays a frame (96 B) and its tie order changed (the old sort was unstable); (e) the census tool lives only in the
  lane's `.scratch`; (f) a CtbBar click-stop test needs a panel.
- **B377 maproom-alloc landed 31d6962d5** (4ed69449e; glm54 lane + glm54-medium review: land with follow-ups, no
  fixes). `MapView.LoadRoom`'s two frame-worker lambdas are now state objects made only when a load starts: 64 → 0 B
  a frame in every room (bench, 8 phases). B371 follow-ups (a) and (c) closed (`FogOfWar` save/load test). Batch 14
  POSTLAND OK. Follow-up: `Saves/AutosaveKeeper.cs:103` captures a parameter in a `Task.Run` lambda, so `Tick`
  allocates on every call while autosave copying is on (read in code, not measured).
- **B370 primer-nits landed d55f1b0cd** (cc8a781de; lane + glm54 review: land with follow-ups, 3 fixes: a short
  form for every host and game refusal reason, toasts cut to the feed's width with "…" (reason first), mod-actions
  and airship-helper self-tests + Esc › Mods note). Native 842/0/4, `Modding|Cheat|Primer` 185/186/0/1, both live
  self-tests PASS. Owner check 338. Follow-ups: (a) a mod's own `ffxu.ui.toast` text is not cut by the host
  (grant-ap ~575 px); (b) a refusal the game thread gives after the call reaches the Mods page only as the short
  toast; (c) the width table follows the feed's font by hand (a test fails on drift).
- **Flaky: `EffectAllocTests.EffectBlendMatchDoesNotResizeDictionariesForOpeningDrawCount`** saw 288 B in release
  189's first full EditMode run (all `LeastBytes` tries) and passed 3/3 alone on the same commit. An earlier test
  likely leaves state that makes `EffectBlend` grow its dictionaries; find it (B367 class).
- **airship-helper-default landed 3e0f11233** (b9e83e646; owner request 2026-12-15 via the @airship-helper-defaults
  session; glm-5.4 review: land with follow-ups, 1 fix c986f63ad: owner check 324 follows the new default).
  Airship Helper is on from the start, `show_passwords` stays off; a saved choice still wins. POSTLAND OK
  (compile, `Modding|BattleInfo|HudAnimAvoidance|UiWarmGlyphs` 218/218). Owner check 339. Follow-ups for the owner:
  (a) with passwords hidden, search coordinates and destination names still show (the request named only the
  password setting); (b) the Airship Helper card has no description line and is now the first card on
  Settings › Mods.
- **B376 blitz-tech-colours landed 713cfccf7** (d7724b263; glm54 lane + agy Neon review: land with follow-ups, 2
  fixes: MessageView lines over 120 chars, KeyHintRows kept the new cyan highlight). `MessageView` keeps both colour
  nibbles (face/echo, as `TOSetDrawInfo`) and its palette is the game's tint table (FFX.exe `0x00b5f890`, checked
  byte for byte); every screen that draws coloured game text listed in the review, all match the game; B47 white and
  Al Bhed pink unchanged. 11 of 15 tests fail on the old code. POSTLAND OK (compile,
  `Blitz|MessageText|MessageView|KeyHint|GameUi|Tutorial|AlBhed|Arena` 257/257). Owner check 340. Follow-ups: (a)
  German `{0a:71}` (2 lines) draws plain white; the game has a red echo there; (b) `#9cf6fb` is faint alone on the
  teal water (one constant); (c) `BlitzSelfTest.Menus.cs` logs `card -1no` (missing space); (d) flaky
  `--selftest-tutorial-machines=help` double-click race on fast hosts.
- **B373 menu-page-glitches landed e4ee87353** (28505c0e6; Opus-high lane + glm54 medium review: land with follow-ups,
  fixes 74045fe4e (the tab-storm self-test now fails on any state after a pick or the yes/no/notice window, every
  frame) and 992781846 (dev-tools docs)). Status keeps the outgoing sub-page through the game's in-between states
  7/9/11/13; Aeons taps go out only at the game's waits (`AeonWaits`), the commit hold ends only on a settled wait,
  styled pages hold their last frame at most 0.25 s. Red on old code: 6 of 12. Live x-left devsave 109 ×1 and ×3:
  20 clicks, 21 taps, 0 stray. POSTLAND OK (compile, filter 259/259). Owner check 341. Follow-ups: (a)
  `ExtraStyledPage.RenderCore` doesn't reset `_holdSince` when the frame key equals the last drawn key (one line;
  no game sequence found that reaches it); (b) nobody has looked at the Next Page / tab-storm pictures (the run
  folder held them and is gone; take them with the next `--selftest-status-page` run); (c) `AeonWaits` is not applied
  under the story tutorial (B196); (d) hold path "no allocation" read, not measured (`--aeon-cost`/`--status-cost`);
  (e) `TabStorm` waits up to 60 s where other steps fail after 5 s without progress.
- **B374 yojimbo-pay landed ee6e77185** (38b96866b; agy Neon review: land with follow-ups, 3 fixes: c38642a10
  Confirm locked while in flight + walk taps wait on `IsScanTapBusy` + Back tab/stick cancel; ba8a50152
  `GuardGilInput` reads native directly (no 1-frame stale state), clears its own `SuppressGameMouse`, withholds a held
  Confirm at 0 or while a tap is in flight without trapping arrows/Cancel; 9f5748b1d no 1-frame "How much?" overlap).
  Native `ffxu_battle_gil_input` offsets checked against ffx-rust. Live `--selftest-gil` devsave 109 both looks: Stray,
  Keys 1, Mouse 1234, Max 464275 PASS; sweep 3/3. POSTLAND OK (native 844/0/4, compile,
  `GilEntry|BattleMenu|MessageView|NumberEntry|Bribe|Battle` 327/327). Owner check 342. Follow-ups: (a) field number
  entry (O'aka, Yojimbo hire `nagi0600`) has no mouse digit controls; (b) live Bribe / Spare Change not run (no
  devsave with Bribe learned); Spare Change's button reads "Bribe" (parent command `w+0xc == 0x3024` tells them
  apart); (c) `GilSelfTest` can't start a second battle after Yojimbo wins the Mouse round (run Max separately).
- **B375 overhead-badges landed 92cc90f4d** (4328acfd7; agy Neon lane, agy Neon review: land, 6 fixes: merged B371
  and renumbered the badge API to Lua API 20; `doom_start` only while Doom is active; single-row shrink overflow;
  selftest 1.5x scale really applied; unlaid NaN canvas size poisoned the badge offset with mods off (badge at the
  screen corner); smoothed anchor tracks real moves and resets off screen; `ffxu.badges.set` id/colour/number checks,
  per-battler caps, cleared at battle end). FXBV battler stride 88 → 104 B; offsets checked against ffx-rust. Live
  x-left 16:9 + x-boss 4:3: idle jitter 0.34 → 0.008 px mean, Doom 7 → 6; mods +0.1 ms; sweep 3/3. POSTLAND OK
  (native 845/0/4, compile, 501/504/0/3). Owner check 343 (also bug 0030, task #338). Follow-up: boss-bars MoonSharp
  proxy allocation (~125 KB p95) already listed.
- **B379 mod-toast-fit landed 165955f91** (1fbc07cf6; glm54 lane, glm54-medium review: land with follow-ups, 3 fixes:
  9c08ccc13 per-glyph bold width table, bbca4bfd9 a toast starting with a line break shows its words, a868d90e7 the
  120-sign clip never leaves half a sign; c51508b63 tests; b79417bd8 mod-actions self-test logs row widths). One toast
  path (`ModHost.Toast`, 6 callers). `--selftest-mod-actions` + `--selftest-mods-ui` PASS on x-left (rows 327.5 /
  341.3 px of 380). POSTLAND OK (compile, `Modding|Toast|Pickup|Cheat|Primer|ModsUi|Anim` 288/289/0/1). Owner check
  344. Follow-ups: (a) non-ASCII signs (→) count about twice their drawn width, so that row cuts a word early; (b) a
  refused clip's row shows the mod name twice; (c) a refused cheat's Mods note shows the cut row, not the whole reason;
  (d) pictures and UI scale ≠ 1 not checked.
- **B380 airship-navmap landed f091b059b** (fe15dbad4; agy Neon lane, Opus-high review: land with follow-ups, 1 fix
  16f015e04: the camera-orbit hook never writes the game's memory at ×1, so camera waits no longer end one update
  early; the game ends each orbit itself). UI layers draw after 3D effects and before the screen fade (the game's
  order); only hiku21-30 dock left (36 rooms × 10 languages census). Orbit 14.97°/s at ×1, 14.98°/s at ×3; Cid's
  line at ×3 0.945 s to the new map. Native 751/0, clippy clean, EditMode filter 112/112, sweep 3/3 exact, x-boss
  NavMap 32:9 both looks + warps 107/110 PASS. Owner check 345. Follow-ups: (a) grey wedge at the NavMap's right edge
  at 32:9 (older than B380); (b) the 3 corner HUD labels (hiku2100 w1, znkd1000 w1/w3) lose the page lock for
  unvoiced text; (c) battle or save/load during an orbit checked in code only; (d) route-map travel overlay not
  captured live.
- B386 gear-exchange LANDED caa4be7a9 (lane 694f9f348; agy Neon review: land with follow-ups, 2 fix commits: input
  conflicts/stuck hover/won cursor, `.br-short` leak, inline-detail flap, scrollbar writes; 247/247, sweep 3/3).
  Owner check 347. Follow-ups: (a) `spoil_gear.rs` tests: drop unused `save_bag0`, add `read_held` edge asserts
  (BATTLE_END_BIT 0, END_GEAR_LIST 0, count outside 0..=200); (b) 9 translucent Yuna/Lulu rings/bangles (w073-w075,
  w090-w094, w103) fall below `CardCoreCut` 0.9 on `TwoPassCard` (shader/material lane).
- B388 sphere-grid-mouse LANDED 9f33a6579 (lane c2308e25d; agy Neon review: land, 4 fix commits: Key Sphere fallback
  IDs + empty-node glyph, CLI override + focus steal + halted route preview, panel wheel/Command/row clicks, inspector
  width under the toast; 0 B over 64 steady frames). Owner check 348. Follow-up: at the largest UI scale a toast can
  sit behind an open inspector card. underwater-default-off LANDED 31a375433: owner check 349.
- B390 load-popup LANDED f655f66a2 (lane 6bd22bd83; agy Neon review: land, 5 findings fixed, no follow-ups): popup
  confirm under the pointer for every saves-page confirm, title double-click loads at once, [×] close, bigger
  Anywhere pictures, party table. Owner check 350.
- B382 party-chooser-poses LANDED 000997405 (lane 5444b55b6; agy Neon review: land, 5 fixes: shared retarget math in
  RetargetClipPose, stale hover/holder cache, BoneDriver.ElementTransform 0 B (was 64 B/call), +580 GOs per live FFX-2
  toggle (hidden actors reuse the pool), 16:9 Tidus offset). Merge conflict with B386 in ReserveGearStage.Piece (both
  fields kept). Post-land: SelfTestRetapGuard caught two raw re-taps in PartyPickerSelfTest (now TapIfIdle). Owner
  check 351. Follow-up: x-left lacks FFX2_Data.vbf for FFX-2 GPU benchmarks there.
- B385 blitz-skip-button LANDED b0b6987e3 (lane 6990bf524; glm54 review: land with follow-ups): one named set
  `CutsceneSkip.NoCutsceneRooms` (bltz rooms 62-359 + airship NavMap 382, each with its reason) read by the button,
  the chord and the stop reason, plus the native mini-game marker (Bevelle conveyor). Owner check 352. Follow-ups:
  (a) native pacer `NEVER_PRESS_MAPS` (cutscene_skip.rs:82) has no mini-game guard: refuse on a `bltz` event and on
  the marker (defence in depth); (b) ride destination lists (374, 375) need a list-window signal, not a room rule;
  (c) `CutsceneSkipSelfTest` l.469/588 calls the rule without the marker; (d) reason 6 BLITZ is reserved, never set.
- B384 blitz-top-scorers LANDED fbb218ba1 (lane b04ae6054; agy Neon review: land with follow-ups, 3 fix commits: setup
  card clamped in the viewport, mod window look synced after a hidden F7, API 21 card sections capped + scorers_version
  cached): native FXBS reader of the save's league/tournament goal tallies, Mod API 21, bundled `blitz-scorers` Lua mod
  (half-time card section + bottom-right in-match window, League/Tournament only). Post-land: QuitCodes caught a raw
  `Application.Quit` in `BlitzScorersSelfTest` (fixed a494257b0; RULES now asks lanes to run the guards). Owner check
  353. Follow-ups: (a) `ModRuntime._blitzPlayerNames[0]` keeps Tidus's name per language across save loads (clear it on
  save load or a name epoch); (b) tournament, overtime goals and live goal counting checked by tests and script
  reading only, no live tournament save.
- B387 close-buttons-doom-chip LANDED 459071612 (lane b64d58428; glm54 review: land with follow-ups, fix fb8662b2f: the
  Scan X sends one Confirm per showing, only in the game's state 4, nothing carried over): Scan window X, Doom (N)
  chips, bug report Save/Cancel. Owner check 354. Follow-ups: (a) pressed (`:active`) colours of the new buttons not
  seen in a player, Classic X has no pressed rule; (b) `--selftest-sensor=scan` could assert the Doom count; (c) a USS
  comment cites report 1204 for the X (it is 1444).
- B383 summon-fx LANDED 5bd86a2be (lane 407e1b446; agy Neon review: land, 3 fixes: TopLeft screenUv conversion,
  _Form 11 single-pass alpha, --bench-full-summons needs --bench; 572/0/4, sweep 3/3). Owner check 355. Note:
  EffectBlend withholds ~4% of Shiva's compacted crystal-stream updates (stepped, not blended, on those ticks).
- B398 sphere-stop-default LANDED 4ed0877b3 (lane 50a20d90a; glm54 medium review: land with follow-ups, +2 tests).
  Owner check 356; check 348's label updated. Follow-ups: an Off picked in build 195 moves to On once; no player run.
- B397 fog-reveal LANDED 2239fdce0 (lane 1e27bbd46; agy Neon lane + agy Neon review: land, 3 fixes: per-cell reveal
  timing before the blur, room-load fog snap held until ready, blank row descriptions take no space; 411/0, sweep
  3/3, live omeg00 PASS). Batch 25 POSTLAND OK. Owner check 357. Added the settings-row description slot
  (`.pc-setting-desc`) that #362 fills. Follow-up: Map README still says "per-texel" start times (now per cell).
- B392 aeons-page-ux LANDED 23285a30e (lane d8f1e818c; agy Neon lane + agy Neon review: land with follow-ups, fixes:
  preload yields on character loads, framing sliced across frames 63 -> 32 ms tick, closing-frame presses kept, nav
  taps cleared on Back; 211/211, sweep 3/3, 10/10 aeons in 1.66 s, +16.6 MB resident). Batch 26 POSTLAND OK. Owner
  check 358. Follow-up: boot preload's FinishIdleFrames still runs FitView twice on one frame (32 ms tick, setup
  19 ms) -> slice under 16 ms.
- B391 equip-marks LANDED ac19f1522 (lane d7a64142f; agy Neon review: land with follow-ups; merged ffxu-dev, Lua API
  renumbered 21 -> 22; fixes: sell batch capped and row-checked, exact-slot mark removal, max-gil sale detection,
  interrupts/focus loss stop a batch, reordered walks anchored, nav conflicts, 200% UI slot cards). Batch 27 POSTLAND
  OK (464/0/3). Owner check 359. Follow-ups: reconcile marks before the battle gear menu after an Items › Sort;
  battle command panel keeps the Remastered look after F7 while the gear card switches (pre-existing).
- B393 desert-sand LANDED 5a27aea5c (lane 22294de0c; agy Neon lane + agy Neon review: land, 4 fixes in CarriedQuads:
  gradient-alpha corners, 1-to-1 matching, lines/meshes skipped, tolerances scaled for ×2/×4; 370/370, sweep 3/3).
  Causes: GrowthHold held a ring-buffer quad shifted into the tail (sand flash, class-wide), and own cameras left
  g_pppCameraMatrix on the game camera (camera-attached effects hung in mid-air, half culled). Batch 28. Owner check
  360. B405 (sins02 clouds) confirmed a separate class: constant-count flashes, not growths.
- B394 seagrass-pattern LANDED f80b0e014 (lane 2f53cd12c; agy Neon lane + agy Neon review: land, 2 fixes: coherent
  underwater current surge field, behavioural FloraPatternTests + empty-fern NaN; 204/204, sweep 3/3, cost flat,
  0 B/frame). Batch 29 POSTLAND OK. Owner check 361. Note: the reviewer left REVIEW.md uncommitted; the lead
  committed it (2f53cd12c) before landing.
- B389 blitz-tech-menu LANDED cbd57f068 (lane 4b8bdd4b2; agy Neon lane + agy Neon review: land, 4 fixes: ring-wrap
  mouse walks on the 32-cell grid, Classic footer realigns after F7 + learned count includes set techs, hidden-window
  mask scoped to window 4, 120-column guard; 392/392, native 867/0/4, sweep 3/3). The land conflicted with B391 in
  MenuList.cs; the lead kept B391's progress timeout in NextPumpScan and added the ring-wrap walk there. Batch 30
  post-land: native, compile, EditMode 439 passed / 0 failed / 2 inconclusive (QuitCodes, EquipmentMarks: the
  owner's player saved settings.json mid-run); rerun on its own 45/45. Owner check 362. Follow-up: in Classic the game's
  player list shows through its own translucent window 4 (the game does this too).
- minimap-mouse LANDED c2b7711e6 (lane 60adca836; glm54 review: land with follow-ups, 2 fixes: the click follows the
  map key's rule (588b8d156), hit area is the drawn circle (686ffb7f3)). Batch 31 POSTLAND OK. Owner check 363.
  Follow-ups: census other pickable field elements behind capturing screens that let clicks through; show the bound
  key instead of the hard-coded "M" labels; `ClickSlop = 6` is UI units, scale it or fix the comment.
- B395 small-ui-fixes LANDED cabf42845 (lane ea7f93d49; glm54 review: land with follow-ups, mod API 24 for the
  `collapsible`/`collapsed` window fields; batch 33 POSTLAND OK 383/383; owner check 365). Follow-ups: the logo white
  flash is not reproduced (probe every frame around the logo next); report 1750's map-382 cursor artifacts are not
  FSR at scale 1.00 (SMAA or x2 texture-animation blending); the NavMap's 48 overlay layers are upscaled below scale
  1 (own rule if the owner wants it sharp); `GameUpscalePass.NoteProbe` scans the command line each call (cache it);
  B123's pc-menu open gates flip between runs on an idle box (release 199: open_cold 9.46 then 5.30 ms on x-left).
- blitz-scorers-cheat LANDED 8e718cb0a (lane c8251693a, outside agent; Opus-high review: land with follow-ups, mod
  API 25, merged with B389/B395/B396; batch 34 POSTLAND OK, native + 403/403; owner check 366). Follow-ups: a first
  name miss reads `macro:macrodic` on the main thread once per session (rely on the boundary refresh); the umbrella
  `ffx_unity.h` lacks the blitz, classic, core and sphere_grid headers; no live read at the stadium menu or in a
  match; `SetBlitzGoals` (like every cheat) charges no mod Budget; Auto labelling at the stadium menu unchecked;
  smoke.c on ffxu-dev reuses return codes 7, 10, 33 and 36 (a failure there names two checks).
- B406 settings-descriptions LANDED edca685ad (glm54 review: land with follow-ups, 7 line fixes); B410
  customize-gear-info LANDED 2c15f9c33 (agy Neon review: land, 1 fix: owner index ≥18 shows no name); batch 35b
  POSTLAND OK (native 874/0/4, EditMode 368/0/1 skipped). Follow-ups: (a) Mods footer rows (Reload all mods, Mods
  folder) have no description and the allow-list test cannot see them; (b) Audio › Movies does not reach the game's
  own movies (owner may want it to, or a plainer name); (c) no scrolled stills of lower Graphics/Game rows at 150%;
  (d) Game › KO'd fighters line not traced in depth; (e) three stale FXXM "v2" doc comments (extra_menus.rs,
  ExtraMenusState.cs, ExtraStyledPage.cs); (f) `with_gear_prices` taken per row in read_customize, once per call
  would do.
- B401 calm-lands-grass-shadows LANDED c8ef1932a (lane 04bd15496; agy Neon review: land, 5 fixes: BlendOp.Add cut
  surfaces, back-facing caster normal, DrawPlantShadows guard, morph-only plants cast, far sky/emissive skipped).
  Batch 37 POSTLAND OK (compile + 431/431). Owner check 369. mihn04 cost +0.149 ms main / +0.156 ms GPU. No follow-ups.
- B402 battle-ui-polish LANDED a8d93bca7 (lane 02ddb4430; Opus review: land with follow-ups, 1 docs fix e925023cb).
  Batch 37 POSTLAND OK. Owner check 370. Follow-ups: (a) Magic Urn B-E get no colour read-back (predates B402);
  (b) boss-bar glass 20-battle leak check + p95 cost not run; (c) B411 reuses EmptyResultsSkip (brief updated
  0d39d5735); (d) a steal of an item held at 99 is not a gain; (e) Mimic portrait live (sent to B419);
  (f) `--portrait-until` timeout names its target; (g) ~625 command-line flags undocumented in dev-tools.md;
  (h) results shown only for a steal read "No items" (owner's call, check 370).
- B418 pause-menu-polish LANDED 47785e1b0 (lane c919571c2; Opus review: land with follow-ups, 4 fixes: no Quit to
  Start Screen under the game's own pause (native title_rule + greyed row), the sphere grid keeps Move & Sweep speed,
  Esc Home row reads "Quit…", a repeat quit reads "Already going to the start screen"). Owner check 376.
  Follow-ups: (a) a Lua hook for the card titles and Quit rows; (b) the reset follows the game's start-up route.
- B416 save-editor-1 LANDED f9daf1332 (lane 744f9dd48; agy Neon review: land with follow-ups, Mod API 26, 4 fix
  commits: party slot/no-op moves, stale last_error, cheats-off lock in the Mods filter, short refusal toasts).
  Owner check 375. Follow-ups: (a) the "Key bindings are corrupt" notice pokes out behind the Esc menu; (b) later
  slices 2-5 (aeon attributes/join flags, gear, items/primers, blitzball); (c) census the 3 read-only OMEGA_FLAGS bits.
- B408 fps-ticks LANDED 65356e976 (lane eb9613772; glm54 review: land with follow-ups, 5 fixes + 1 screenshot flag).
  Owner check 374. Follow-ups: (a) paused time view reads "99 MS/TK" over full bars; (b) a room load reads red;
  (c) presses on the card's number/unit reach the game; (d) whole-ms tick time; (e) GameInput claim lines per overlay.
- B420 save-party-all LANDED 1ec81b992 (lane cd5ac62be; agy Neon review: land with follow-ups, 5 fixes: ReadParty
  from the save body with join-flag + aeon guards (110/110 developer saves match), SavePartyTest no longer hijacks
  SaveTest's flag, SaveHeader.Party removed, compact-layout caps for narrow/21:9, test fixtures fixed + fit/alloc
  tests). Owner check 373. Follow-ups: (a) roomy mode with 1-4 members leaves spare space above the table (cosmetic);
  (b) stock MenuSave_PackSave still writes front-line-only headers (FFXU no longer reads them).
- B409 report-drag LANDED 0c785541f (lane 214b1581a; glm54 review: land with follow-ups, 2 fixes: 2f6b89327 five
  pointer-id/cancel/mid-drag tests, 645c76d2a a cancelled pointer ends the drag + DragNoPointer instead of the panel's
  invalid id -1). Batch 39 POSTLAND OK (91/91). Owner check 372. Follow-ups: (a) no check drives a real OS mouse,
  touch or window focus loss (all synthetic events); (b) a window smaller than the box lets it overflow (predates
  B409); (c) cursor during capture unverified; (d) share B421's WindowDrag later, once it has keep-focus,
  zero-margin clamp, kept place and dim hooks.
- B419 mimic-look LANDED ff0271832 (lane 713d7ca11; Opus-high review: land with follow-ups, fix ee8633d0b: Mimic
  CTB portraits from the mesh-matrix pieces, ×2/×4 blend from the game's previous update). Batch 38 POSTLAND OK
  (native + compile + 54/54). Owner check 371. The game draws Mimics with graphicAddMeshMatrix (0x00639170), 43-93
  pieces; off-world base parts (ClassCharacter +0x20 = 1) are hidden. Follow-ups: (a) tests/smoke.c does not call
  `ffxu_mesh_matrices`; (b) a live Mimic portrait self-test (Steal first, or a CTB shot from MimicLookSelfTest).
- B407 blitz-xp LANDED 8da65f968 (lane a4bfc6659; glm54 review: land with follow-ups, document only:
  `docs/blitzball-xp.md`). Batch 36 POSTLAND OK (compile + 158/158). 754 award stores censused, level curve
  recomputed at 15 levels. Nothing run in the game; the doc lists its unverified items (action durations, the
  +3 trigger, overtime/forfeit, tournament and League prizes, tutorial matches, Hi-Risk halving) each with a
  "what would settle it" line. Follow-ups: (a) play one League match on a developer save and compare the 16 bytes
  of match EXP at save 0x140a with the table; (b) trace `v258`, `v164`, `v273` for a complete per-play list.
- B396 primer-scan-budget LANDED ec66eda72 (lane b268b2aef; Opus-high review: land with follow-ups, merged with B391 and
  moved to mod API 23). Batch 32 POSTLAND OK (compile + 372/372). Owner check 364. Follow-ups: the one-time migration
  turns Primer Helper on for players who chose Off while Off was the default (no record of that choice); "Open log
  folder" passes an unescaped `file://` path (`#` or `%` in a folder name breaks it); `TaskFrameBudgetMs` is static,
  a Settings row could come later.
- Release 202 batch (B413, B414, B399, B421, B427, B417, B415) shipped in build 202 (6a3560fad). Owner checks 377-383.
  Review follow-ups: B413 (a) the card may sit over the game's "Proceed?" prompt on the same page (not photographed).
  B414 (a) 20-load leak census not run live; (b) like-for-like `--no-showcase` timing before calling it free;
  (c) first-draw spikes (s003 58 ms max, c001 48.5 ms). B399 (a) `macrodic.dcp` decoded per first name read: a shared
  native dictionary; (b) worst redraw 16,311 of 17,000 steps; (c) compilation-sphere screen only covered by tests.
  B421 (a) share WindowDrag with B409; (b) title-bar collapse vs `O` resync. B427 (a) free `FloraPathDetail._bakeTemp`
  after BakeRelief. B417 (a) root fix: a tap should last one game update (FFX repeats keys held 6+ updates; ×3/×4
  under long frames gives up cleanly); (b) only Tidus live-tested, 3-node routes at most; (c) the Stop path. B415
  (a) other cheat mods should use `cheats=true` sections the same way.
- Flaky EditMode test: `ModdingTests.TasksGoWithTheirModOverAHundredReloads` ("no reloaded mod kept alive, expected 0
  but was 1") failed release 202 try 4 (1 of 5011) and passed alone and in the next full run: a reload/GC timing
  flake. Make it deterministic (force a full collect + finalizers before the count, or count live mods by weak ref
  after N collects). Owner 12-16: flaky tests never block releases; tools/release.sh should rerun only the failed
  tests once and pass on a clean rerun.
  Seen again 2026-12-16 in batch 89's post-land (1 of 303, B477 jecht-sphere-count); passed alone (1/1).
- B424 battle-ui-small LANDED a4f0683e7 (agy Neon review: land, 8 fixes incl. the Status screen's swapped
  White/Black learned counts, double quote conversion, tooltip over chips at 4:3; batch 52 POSTLAND OK 320/321, 1 skip).
  Owner check 384. No follow-ups.
- B428 magus-sisters-deaths LANDED a1b990232 (Opus-high review: land with follow-ups, fix 7b50303cd: a held death the
  game revives is dropped; batch 53 POSTLAND OK 132/132; sweep 3/3). Owner check 385. Follow-ups: (a) body sampling
  for Tros/Echuilles and a root the game just made inactive (the "bodies" check sees 0 points, also before this lane);
  (b) lmyt01 boost not seen live (no developer save reaches it); (c) Dark Magus Sisters and Sin's Magus not run live;
  (d) magic 516 draws its own pyreflies beside ours at the last death.
- B433 frame-telemetry LANDED 0b895880a (agy Neon review: land with follow-ups, 4 fixes: seqlock writer fence and
  mid-frame toggle, panel hidden under Bug Report/Esc + install race, CSV paths sandboxed, inactive report says "not
  sampled"; off cost −0.1 ms vs ffxu-dev; Windows DLL builds; sweep 3/3). Owner check 386. Answer to "×1 feels slow":
  heavy-effects rooms (Baaj) keep the 30 Hz game thread 100% busy (44-51 ms/update, ~68% in the game's own effect
  draws on the null back end), so pictures update ~20/s; catch-up keeps ticks at 30/s. Rooms where the game refuses
  catch-up (Kilika woods) have ~5-10 ms headroom. Follow-ups: (a) `--skip-vfx-draw` on by default (Baaj 59→31 ms per
  update): fix or sign off the spell-battle lockstep noise on Kilika `10,0,1` first (kept runs already differ the
  same way); (b) trim the rest of `game_render`/`updateFFX` on the null back end.
- B425 ko-body LANDED d238e01f6 (Opus-high review: land with follow-ups, 3 fixes: framing eases back after a revive,
  whole-party framing buffer 64→96 points, Fit/HUD + plan census tests; filtered EditMode 115/115, sweep 3/3, FFX-2
  low-HP 13/13; batch 55 POSTLAND OK 114/115, 1 skipped). Owner check 387. Cloth bones carry no ragdoll weight, knees
  hinge, bodies held up in the air are woken, and FFXU's idle shot frames KO'd fighters. Follow-ups: (a) revive grip
  and shove self-test checks are timing-sensitive (fail on build 203 too); (b) census should skip off-field fighters
  (Echuilles c005 at 0,0,0); (c) framing runs at its limits at UI scale 2; (d) no real battle slope tested (Calm Lands
  floor is flat); (e) Auron has one stiff elbow; (f) first-fall allocation (B133).
- B432 smart-autobattle LANDED 525a650eb (glm54-high review: land with follow-ups, fixes e5e5dc84c native stalls +
  300-update watchdog + Pause hold, 48425e40b chest give-up/estimates/skip reasons/ffxu.files hardening, 80ef73065
  self-test modes; native 926/0/4, EditMode 374/0/1, 16 live runs, sweep 3/3 twice). API 31. Owner check 388.
  Follow-ups: (a) with mods on, a battle at F4 off allocates +19.4 KB/frame and +0.38 ms vs mods off (all eight
  default-on bundled mods; this mod's share unmeasured; attribute per mod); (b) the review stills show no
  "[skipped: ...]" suffix on the Next row although the code adds it: check the window signature includes it;
  (c) ModWindows fold mark is a plain "v" for every mod window; (d) a third-party owner that pauses must call
  `ffxu.autobattle.hold(true)` or the game takes the turn after 300 updates; (e) `ffxu.files` reads cap at 256 KiB
  while logs grow to 2 MiB; (f) B431 (API 30) must order its events before AutoBattleTurn/AutoBattleChanged and
  update ModdingTests' CurrentApi; (g) not run live: Step, Yojimbo gil prompt under takeover, chest with no thief.
- B435 small-ui-fixes-3 LANDED c7353f496 (glm54-medium review: land with follow-ups, 10 fixes: doubled legend
  arrow, pointer/Logs/empty-page reach to the bar, mouse 4 read twice, overlay label box, Sisters card alloc, NavMap
  HELP 1.44x, French gear names 11 px; batch 57 POSTLAND OK 496/496). Owner check 389. Follow-ups: (a) Theater
  "X / B cancels" is fixed text, not built from bindings (circle on PlayStation); (b) it hides when Skip FMV is off;
  (c) no live still of the Theater hint or the 11 px names; (d) overlay name y still `y * hs`; sidebar-overlay labels
  seen live at 16:9 only; (e) the Aeons page shows one model for the Magus Sisters; (f) an uncapped note could push
  the Mods bar off screen.
- B426 menu-models-sharp LANDED 7763d7782 (Opus-high review: land with follow-ups; party-picker models drawn at
  their on-screen size, Tidus faces the camera, weapons kept on screen, render targets 164 -> 22 MB; batch 58 POSTLAND
  OK). Owner check 390. Follow-ups: (a) the Status-page strip keeps the picker-sized atlas (up to 64 MB) for ~90 px
  thumbnails; (b) the seven per-cell resolve passes could be batched (~0.1 ms GPU); (c) Tidus first at 16:9 is drawn
  at ~80% and the lineup ~30% shorter: owner's choice (390); (d) `focus * 0.45` slows every member's focus turn.
- B431 ability-unlearn LANDED 2b547323e (Opus-high review: land with follow-ups, fixes 7c604fa1e cheats-off/mod-off
  still edited the game, 77a471530 grid_taught from panel.bin, 0e9d09aee 0 B/frame, self-test stills; API 30 beside
  API 31). Owner check 391. Follow-ups: (a) a cheat refusal in battle shows only on the Esc › Mods note: mod toasts
  need a battle-safe spot; (b) no live run moves the cursor between the two presses (EditMode covers it); (c) live
  cost lines are process-wide: a per-system GC counter would give a real number.
- B411 auto-battle-results LANDED 38534c4dc (glm54-medium review: land with follow-ups, fix d62dae5a2 no Confirm
  while a script page is up, also for B402's empty-results skip, + 7 tests; batch 60 POSTLAND OK 225/225). Owner check
  392. Follow-ups: (a) story battle, equipment-full stop and unfocused window are test-only; (b) help/tutorial windows
  are not seen by the page wait; (c) a message window that stays open holds both skips.
- B440 primer-navmap-complete (glm53-flash lane, glm53-flash review: land, no fixes; batch 61 POSTLAND OK 57/58, 1 skip) LANDED f9cac23fb. Owner check 393.
- B434 evrae-summon-stuck LANDED 84068bea8 (Opus-high review: land with follow-ups, 3 fixes f3878a480 summon wait ends
  when its asks stop, f84ddcb7b END_KIND 5 only after 120 still updates, 859b75584 Cancel never strands; native
  939/0/4; live 6/6; sweep 3/3; batch 62 POSTLAND OK 534/537, 3 skipped). Owner check 394. Follow-ups: (a) Cancel
  during "The battle is ending…" has no live run; (b) END_KIND 5 leaves +0xd0 = 5 for the field (harmless before a
  load); (c) trace Aeon Overdrives / Grand Summons at ×1 with --summon-trace to confirm the 120-update margin;
  (d) mirror the native forced-end line into the Unity log.
- B439 yuna-wedding-outfit LANDED 4c224f315 (Opus-high review: land with follow-ups, no fixes; ids checked from game
  data: c121/c043 are the dress, c122/c044 Seymour's; tests fail first shown; batch 63 POSTLAND OK 470/479, 9
  skipped). Owner check 397. Follow-ups: (a) authored cloth chain for the dress's back panel (with B438
  costume-cloth); (b) a self-test option to walk a chosen party member, so field clips can show Yuna; (c) sizeRatio
  for canonical-rig swaps (x2_*, c121, c043) should use shared bones only or skip; (d) `--md-low-hp` is fragile on
  devsave 105, a +10 mesh leak-test blip once.
- B430 results-stolen LANDED 43a3ac305 (glm54-high review: land with follow-ups; fixes 389e80b5c long band vs held
  list at 150%, bce0398fe counts above 255, self-test fixes 490921699/3d8c01524/b1208fb72/bdb87478f/e64d1e1d8/
  5e917b515/82a57015c/fe19890c8; native 966/0/4, batch 64 POSTLAND OK 345/345, sweep 3/3). Owner check 398.
  Follow-ups: (a) results with seven characters and eight items don't fit at UI 150% on 16:9 (item row 533 vs column
  509; needs a row fit or a "more" line) and the seven-character exchange tray sometimes overruns at 150%; (b) empty
  "AP earned" heading on a page with no AP rows; (c) not run live: Mug, 99 count, several thieves, multipart gap,
  game over / room change resets; (d) ComputeHeldChromeHeight leaves the title's 4 px margin out; (e) battle UI
  self-test misses results on a busy box; (f) tmc/xleft.sh should clean up dead launches' virtual displays when the
  home disk fills (x-left home at 100%, 2026-12-16).
- B412 capture-float LANDED 3ca33083b (merge 5f44044a8; glm54-high review: land with follow-ups; fixes 550d8b862
  float_word false outside battle, c48535fc0 HUD view kept after a group or badge used it, bb0bed423 eight pinning
  tests; EditMode 419/419, live ring capture + no-capture PASS on developer save 7; batch 65 POSTLAND OK 418/419,
  1 skip). Mod API 32 (ffxu.float_word). Owner check 399. Follow-ups: (a) the UI budget's limit message names every
  budgeted call `ffxu.ui.<name>` (class-wide, older than the lane); (b) the 8 live word slots are shared, so a
  flooding mod can end another mod's live word early (review suggests a per-mod cap); (c) OVERKILL compared by reading
  and a layout pin only, never side by side on a build; (d) run folders checked
  2026-12-16: none left on x-boss or x-left.
- Lead fix 31e6a2dbd (owner report on build 208, nagi00_a): the B430 merge 6e4cc34de left `ffxu_autobattle_state`
  without its `[DllImport]`, so with F4 auto battle on every call threw "Method has zero rva"; the battle HUD's tick
  failed every update (field menu, shops, arena and messages stopped drawing; FFXU's own input switched off), and
  `BattleData.AutoBattleWanted` stayed true after the battle. Guards: NativeExportsTests.EveryExternMethodHasAnImport
  (red 48/49 without the fix, green 50/50) and SmartAutobattleReviewTests.TheWantedFlagIsClearedOutsideABattle.
  Owner check 400. Follow-ups: (a) one failing view in Ui.LateUpdateCore stops every view after it: tick each view in
  its own try so a fault stays in its own view; (b) interop readers catch only EntryPointNotFoundException; a shared
  native-call wrapper could also catch BadImageFormatException and log once; (c) land-batch could fail on a CS0626
  warning in the compile log.
- B442 hair-motion LANDED 2da8c3753 (Opus-medium review: land with follow-ups, fix ff0307ae8: the rest velocity is
  low-passed (1/30 s) so the stop swing is the same at every draw rate when the game moves in 30 Hz steps; driver
  0.29 ms, 0 B). Owner check 401. Follow-ups: (a) c107's HD braids in the mtgz08/mtgz02 cutscenes (owner check; no
  devsave); (b) x2_c202 (FFX-2 Yuna) missing from the pivot census cache: check its chain count; (c) x2_c001's cloth
  chains name elements missing from the glb (B438); (d) x-left has no FFX2_Data.vbf, so FFX-2 model runs need x-boss.
- B447 seymour-pyreflies LANDED 056810630 (Opus-medium review: land with follow-ups, 3 fixes: a fade-in is not a
  death, a Load in the same room ends the fade, the held body is let go). Owner check 402. Follow-ups: (a)
  PoseSelfTest `--pose-walk` goes on walking after the watched room, so the scene takes control and the run times out
  in phase 0 after the clip: stop the walk at the watched room or end with PASS once the `--pose-clip-fade` clip is
  done; (b) table rows, each needing a developer save and a traced room/model: Seymour's first end (Macalania
  Temple), Seymour Natus (Bevelle), Yunalesca (Zanarkand Dome), Jyscal's sending (Guadosalam); (c) the watcher fires
  on any drop of more than 0.01 in a row model's drawn alpha outside battle: a scene that dims a boss part-way would
  fire it (none known for mtgz02).
- B443 speed-fixes LANDED 8fbdca981 (Opus-high review: land with follow-ups, 2 fixes: the cloister skip keeps a speed
  picked by hand; the fold cap no longer flips 8/9 on a tick boundary; plus a skip-block census under the open-line
  rule). Yunalesca ×4 13.0 vs 8.5 updates/s at −8% ticks/s, ×8 12.7 vs 9.2 at −11%; game clock unchanged. Owner check
  403. Follow-ups: (a) dome04's voiced line held open at a wait has no developer save (owner check); (b) the `7b@N`
  host-cost battle stalls at ×4 in both modes ("waiting for the battle to start"), a harness issue from before the
  lane; (c) one cutscene-skip self-test cancel/restart flake in 3 runs (`TriggerCutsceneSkipForTest` returned Ignored
  right after a cancel); (d) on the off run the tally's "game time" and the clip CSV disagree (the tally window holds
  the battle start).
- B454 scrollto-safe LANDED a8ffdd42d (65cf9e4c9; glm54-medium review: land with follow-ups, 2 fixes: ModActionsView.Tick
  follows the cursor's row after a rebuild instead of dropping the re-scroll; the bare-ScrollTo scan reads all of
  Assets/FFXU, skips comments, tests itself). From the owner's build 208 log (5 ArgumentExceptions). Batch 69 POSTLAND
  OK. No owner check (log-only bug). Follow-ups: (a) Rebuild(false) keeps the cursor's index but never scrolls it into
  view when a republish shifts rows above it; (b) the three shown-cursor list views could retry a skipped scroll on the
  next frame.
- B449 auto-sale-marks LANDED 8ca39ffe3 (6e3a4e0cb; glm54-high review: land with follow-ups, 6 fixes: arrival rule = free
  slot taken or results-exchange swap only, never during loads/room changes/title/saves; a piece must be one the
  table holds more of; one unmarked or favourite piece takes its kind off the remembered list (policy change, owner may
  veto); v1 marks file seeds the list, corrupt/newer file never throws; Lua API 33 handler marks never dropped).
  Native 956/0/2, EditMode 590/590, x-left devsave 79 PASS. Batch 70 POSTLAND OK. Follow-ups: (a) no live
  full-inventory swap (gear-exchange self-test never swaps); (b) no shop purchase run (no devsave reaches a shop);
  (c) a won piece identical to the held one swapped in with a full inventory is invisible to the watch; (d) a marks
  file from a newer FFXU is rewritten as v2.
- B451 navmap-radar-smooth LANDED d5eb34eff (609ae5b81; glm53-flash review: land with follow-ups, fix 30d21e7a1: a latched
  cyclic loop stops drawing once the game stops stepping it). Cyclic 2D texture loops seen wrapping are drawn off a
  real-time playhead at their ×1 rate with adjacent-frame blending (shared `TextureAnimations.cs`, map2d opt-in).
  Retake CSVs: fixed ×1 blends on 359/365 frames, max step 0.33 frame; baseline sits on the 12° grid with 24° steps.
  Probe ×1 0.51 / ×3 0.50 rev/s. Owner check 405. Follow-ups: (a) the `--airship-clip` capture records a dark frame
  (mean ~8/255, only the probe HUD) for fixed and baseline alike, so the clips are unusable: fix the clip camera;
  (b) Classic look not run live; (c) RULES: fetch runs into fresh dirs (`rsync -a` without `--delete` merged two runs
  and made the first x1 clips byte-identical).

- **B458 free-cam-pitch LANDED 185acee50** (glm53-flash lane, lead review: land, no fixes; 90/90). Free camera pitch
  -89..89 via `CameraModes.PitchLimits(mode)`; First/Third keep -35..75. Owner check 406. No follow-ups.

- **B446 mod-actions-scroll LANDED 09ed8f75b** (lead review: land with follow-ups, 1 fix 5c46b7a73: description 16 px
  in a 44 px box, status 15 px in 22 px; 90/90). Rich rows and inline buttons pick on mouse PointerMove only, so a
  scroll under a still pointer no longer moves the cursor back. Owner check 408. Follow-up: the lane's stills predate
  the size fix.

- **B452 capture-count LANDED 1eff56f82** (glm54 review: land with follow-ups, fix 8f9b23444: a kept place answers
  only for the fiend kind drawn there; 321/321). `CAPTURED n/10` over the fiend. Owner check 407. Follow-ups:
  (1) two fiends of one kind in one battler number inside the 1 s grace can't be told apart (needs a per-number
  generation or identity hash); a capture the badge missed (mod reload) words one count low; (2) the frame allocates
  ~0.7 KB/frame outside the mods' counter with capture-helper on (older than B452; candidates `ModHudView` badges);
  (3) float words are not kept inside the canvas near side edges; (4) the grace is 1 s real time, a longer hitch
  drops the word; (5) only 1/10 seen live; (6) `--capture-cost` prints mod windows as `labels`.

- **B403 game-text-key-icons LANDED f404da311** (lead review: land with follow-ups, fix f34b2c33e: key badges placed
  only when their inputs change, 4 → 0 allocations a game update; 268/269). A button code in a message window's text
  is a glyph run with a badge on the baseline (`KeyRunText`, `MessageView.Rich`); 2622 codes in 8 languages
  (`tools/button-codes.py`). Owner check 409. Follow-ups: (1) B465 plain labels still `[X]`; (2) no still from a real
  game screen (the lane injected the exact texts at the title); (3) `PlaceRuns` still runs `Find` and the ink loop
  before its skip (0 B, time only); (4) `<pos>`/`<line-height>` take screen pixels.

- **B455 clip-end-of-frame LANDED 753a29227** (lead review: land with follow-ups). `FrameClip.Frame` refuses a frame
  taken before the frame's cameras finish (counted `refused` in `frames.csv` and the trailer, warned once); the airship
  radar and follow-smooth clips now capture after `WaitForEndOfFrame`; `EndOfFrameScan` pins every call (25 calls,
  2 off before, 0 after). Batch 76 POSTLAND OK 113/113. Follow-ups: (1) 139 other immediate `ScreenCapture` calls in
  Runtime, 39 off the end-of-frame path: one shared recorder; (2) ~20 clip log lines omit `refused`; (3) the scan
  misses a clip reached by a cast.

- **B466 minimap-dev-menu LANDED 8ef7205bd** (gpt-6.3-astra lane, lead review: land with follow-ups). `~`/pad Y in the
  open room map slides in a Field Tools card (dev builds only): "Drag to teleport" switch, Place player, Copy position,
  Copy room ID. Native `ffxu_map_place` runs at the parked boundary behind B66's gate and checks the triangle, its kind
  and containment before writing the position, `PNUM` and the triangle word. Batch 77 POSTLAND OK 336/339 (3 skip).
  Follow-ups: (1) pad, clipboard and follower feel after a drop untested live (owner check 410); (2) room triggers can
  fire on resume after a drop.

- **B445 room-flags LANDED 70388e270** (Opus-high review: land with follow-ups, 4 fixes). Cause of the shut Via
  Purifico gate: the game's own one-way flag save+0x1f8 in bvyt0900. Mod API 34 (room flag reads + typed set) and the
  Room Flags cheat mod. Batch 78 POSTLAND OK (native, compile, 641/642, 1 skip). Owner check 411. Follow-ups: (1) room
  warp/room graph warn when a one-way flag keeps the arrival door shut; (2) rows capped at 30 a room; (3)
  `SHARED_STORY_BYTES` kept honest only where the game is installed.

- **B453 esc-menu-shell LANDED 83f3397d0** (Opus-high review: land with follow-ups, merge + restored guard + capture
  fix). `ShellChrome`: breadcrumb, Back/Close, clickable key badges, corner fix, on every FFXU window. Batch 78
  POSTLAND OK. Owner check 412. Follow-ups: (1) `ShellBack` during a pending Change-parameters request matches Esc;
  do both in `Back()` if either should wait; (2) pc-menu bench open_* gates flip run to run on x-left: median of
  several opens before gating.

- **B422 grant-party-window LANDED b0aa79d51** (glm-5.4 lane; lead review: land with follow-ups, fix 05f11da3b windows
  on the Esc menu's layer draw opaque, alpha 235 let ~25% of page text through). Mod API 35: `pc_menu` windows,
  `closable`/`on_close`, `remember`, the `table` item, `ffxu.party.progress()`, `party_changed`, `ffxu.menu.toggle`;
  mod page output box; Grant AP 4.0.0 Party Status window. Batch 79 POSTLAND OK (native, compile, 895/895). Owner
  check 413. Follow-ups: (1) `remember` is session-only (owner question in 413); (2) the lane's stills predate the
  opacity fix.

- **B444 sphere-playback-control LANDED e50bb3b54** (Opus-high review: land with follow-ups, fix a968229a0 the
  leader-drawn run counts game updates, not frames). `SceneHold` treats a field with control on but no leader drawn
  for 10 updates (save availability 2, no battle/menu/room change) as a scene: FFXU cameras, viewport, click-to-move,
  map, skip button, bug reports and Lua `control` see no control. 1/395 owner snapshots held (the sphere). Batch 79
  POSTLAND OK. Owner check 414. Follow-ups: (1) gemm0100 sphere (ChrHide then ControlEnable) live; (2) headless sweep
  of every developer save for "scene hold: on"; (3) mouse look isn't suppressed (no effect today);
  (4) `PoseSelfTest.WatchClip` writes JPEG rows bottom first (upside-down clips; clip tool, B455 area).

- **B456 skip-selftest-flakes LANDED cb840e876** (glm-5.4 lane; Opus-medium review: land with follow-ups, fixes
  eeb9403ab the trace line no longer empties the game's answer queue, 341c24f87 the restart wait is a tested rule and a
  planted refusal still fails). Cutscene-skip self-test restarts wait for a frame the skip's start rule takes; the
  host-cost harness waits for `FieldBack` and fails at once on the game's refusal. Batch 80 POSTLAND OK 138/138.
  Follow-ups: (1) **7b@4 third battle never taken**: `g_BtlExe` stays 1 for 600 updates with `BTL_STATUS` 0 on bsil00
  after a battle that ended at ×2; either `MsBattleExe` returns without starting (set_index size 0 / read manager busy)
  or `MsBattleProcess` never runs (exec frames 0). Next: a native probe on MsBattleExe entry/return + exec frames;
  (2) save 72 skip self-test times out on wall time when the player draws at ~1.3 fps: budget in game updates, or
  find the slow draw (one `--exclusive` run); (3) the `selftest-timeout` FAIL line should print updates/s and fps.

- **B457 save-editor-4 LANDED 3cbff2ae5** (Opus-high review: land with follow-ups, fix 1ef215bb6 Summoner's Soul,
  Aeon's Soul and 0xa022 need confirm: the game's Aeons menu checks them). Native `save_editor/items.rs`: read
  sections items/key_items/primers, typed edits through the game's own add/use/set/reset paths on slice 1's gate; Mod
  API 36 (`ffxu.save.items/key_items/primers`, `ffxu.cheats.save_set_*`, `ffxu.data.key_item_name`); the Save
  Editor's three-tab window built by `ffxu.task`. Batch 81 POSTLAND OK (native, compile, 381/381). Owner check 415.
  Follow-ups: (1) toasts cover a centred mod window; (2) "v" fold mark (B460); (3) Mods-page cap 32 (31 used): raise
  with a new API in slice 5; (4) the lists self-test could also release/re-hold Aeon's Soul live.
- **B436 jecht-sphere-map LANDED cae7305b3** (Opus lane; lead review: land with follow-ups). Mod API 37:
  `ffxu.map_markers` set/list/remove/clear (16 per mod, 64 in all; minimap and room map, under the Markers setting and
  fog; uncollected markers pinned to the minimap rim) and `ffxu.jecht_spheres.here()/progress()` over native
  `ffxu_jecht_spheres` (positions from each room's event script; 9 placed spheres, the S.S. Winno one has no flag).
  Bundled mod Jecht Spheres, on by default; Collected spheres: Dimmed or Hidden. Batch 82. Owner check 416.
  Follow-ups: (1) ModdingApi37Tests has 40 lines over 120 chars; (2) B400 can reuse `progress()`'s mask; (3) no
  developer save stands in a sphere room (uncollected case needs `--map-jump=235,0`).
- **B460 small-ui-fixes-4 LANDED d9cd4801d** (lane 508e14e09; Opus-medium review: land with follow-ups, fix f0289decc:
  a visit that began hidden re-shows when fewer than 9 are found). New `Runtime/UI/FoldMark.cs`: the fold chevron is
  painted by the label in a fixed-width box, so titles don't move when folded (mod window titles, section heads, ▸/▾
  rows, Esc › Mods fold rows). Airship Helper setting "Hide when all destinations are found" (on by default). Batch 83
  POSTLAND OK (344/344). Owner check 417. Follow-ups: (1) `SphereGridView` "Fill Empty Node" and `RoomGraphView`
  focused rows still write ▾/▸ as text: could use FoldMark; (2) third-party mods' own "> "/"v " prefixes stay text
  (documented); (3) no Classic picture of a folded title (no look-dependent path).
- **B475 mark-cycle-fav LANDED 9956aa140** (lane 9afe0b950; MiniMax Flash read-only review: land with follow-ups,
  lead doc fix 5aa9b90d7). `EquipmentMarksStore.SetMark`: any mark set to none leaves the store, a favourite too, so
  Z cycles none → For sale → Favourite → none. Batch 84 POSTLAND OK. Owner check 418. Follow-ups: (1) SetMark
  matches by slot only, so clearing a slot with a stale fingerprint removes it (as for-sale already did); (2) the
  test could also assert the store's count is 0.
- **B438 costume-cloth LANDED 9d93a245a** (lane 36572bb9e; Opus-high review: land with follow-ups, fix 33f7d84d9:
  cloth takes the full game step, cap 0.25 s, up to 16 substeps, test `AScarfKeepsGameTimeAtFourTimesSpeed`). Hair
  card cores get a depth-normals pass before SSAO (no flat grey mane, no halo); outfit cloth chain rules;
  `RetargetFingers` for every canonical swap. Sweep 3/3 exact; filtered EditMode 346: 321/0/24 + 1 inconclusive
  census; cost main +0.03/+0.11, render +0.04/+0.06, GPU +0.03/+0.03 ms, +8-9 draws. Batch 85 POSTLAND OK. Owner
  check 419. Follow-ups: (1) heeled feet: nagi00_a repro, then anchor soles from the mesh in RetargetRig.Build;
  (2) coupled-link scarf ends 0.26 off at ×4 (with B469); (3) stand-in mitten fingers don't curl; (4) bvyt11 shorts
  glow, FFX-2 Yuna walk clip leading, model-detail clip mp4s upside down; (5) `xleft.sh run --headless` ignores
  `--api glcore` silently: refuse or warn.

## B423 flicker-at-speed: LANDED a91061ef5 (lane c11e0be68)

Held lights at ×3 use a per-room box for each ppp program/effect pair, learnt from owned draws and cleared only on a room
change (B331's 512-key set filled at ×3 in about 1 s and was cleared on each speed switch). Opus-medium review: land
with follow-ups, no fixes; 48/48, post-land 55/55; `fx.flicker` +0.005 ms, GC 1.21 → 0.73 KB/frame. Owner check 420.
Follow-ups:
1. Single-frame bright pops at ×3 when each kept state arrives (there before the lane).
2. The period estimator reads the 3 s playhead rhythm in some 10 s windows.
3. `Replaced` follows the last owned draw of a pair; make it sticky if a partly replaced effect shows unowned draws at
   the wrong clock.

## B459 airship-map-arrow: LANDED ba6d6abde (lane f7955df59)

The route arrow card f176 has no texel at B336's 0.9 core cut, so its depth-less fringe pass was painted over by later
blended draws. A blended two-pass card now keeps the B336 split only when at least 1 % of its drawn texels reach the
core cut; otherwise it keeps the game's single depth-writing pass (census: 1,221 cards, 6 with no core plus token-core
w074/w092/m020). Opus-high review: land with follow-ups, fix 2f63d540a (token-core rule); 129/129, live devsave 108
both looks, sweep 3/3. Shadow casting unchanged. Owner check 421. Follow-ups:
1. s022 and w074/w075/w092 have no live picture yet: look at one in a scene where they appear, both looks.
2. m020 (Flame Flan) now one blended depth-writing pass: quick look in a battle, both looks.
3. The airship self-test's 5 s stall limit is tight on a busy x-left (fails at the bridge before the map opens).

## B467 selftest-rates: LANDED 019852b11 (lane 12c56af96)

A failing self-test prints its game update and frame rates (since start and recent) after its FAIL line, so a starved
box is told apart from a real failure. glm54-medium review: land with follow-ups, 3 fixes (all Quit-ending checks
measured, whole-flag match, edge tests); 48/48, post-land OK. No owner check. Follow-ups:
1. Runs ended by `tools/xleft.sh --timeout` (exit 124) print no FAIL or rates line: the tool could print the log's last
   frame count or ask the player to quit.
2. "Since start" begins ~0.3 s after the self-test's start; B456 follow-up 2 (timeouts in game updates) fixes the class.
3. A flag given with a space (`--selftest-timeout 5`) is silently not read: warn "no value read for this flag".
4. Not tried live or under IL2CPP: the first build should show the rates line after a FAIL line, IL2CPP too.
5. After adding a self-test, run the review's `quitters.py` beside the guard test; the three shared flag lists match by
   prefix inside `BackgroundPolicy.IsCheckRun`.

## B465 plain-label-key-icons: LANDED cb629badb (lane 9a45c4ccc)

Plain labels set through `Ui.Text` (help lines, results, Scan, tutorials) paint the game's key codes as badges, sharing
B403's `KeyRunText` wrap and placement; only `{0b:xx}` spans recorded by `MessageView.Clean` become badges, so FFXU's
own `[Esc]`/`[F7]` text and mod text stay text. Opus-high review: land with follow-ups, 3 fixes (two-generation
registry so held help texts keep their keys + 0-alloc repeats; content-wide labels keep their line; thin space before
`: . , ; ! ?` after a key, both paths); 149/149. Owner check 422. Follow-ups:
1. A label that sets `.text` directly (not `Ui.Text`) would still show `[X]`; the census found none.
2. A label set once and never again does not repaint its badges on F7 or a device switch until its view sets it
   again: a static look/device revision checked in the paint callback (MarkDirtyRepaint on change) would fix it.

## B477 jecht-sphere-count: LANDED 6f94da04c (lane 0e9a3bdb8)

The bundled Jecht Spheres mod shows the count in every room: a folded field window `Jecht Spheres: n/9` (bottom
left, on by default, Settings › Mods › Count window), an Esc › Mods action that reads it again, and a toast
`Jecht Sphere n/9` when a sphere is taken. Lua only; reads on room load, the 16-update watch and setting changes.
MiniMax-M4 lane; lead review: land with follow-ups (M4 quota ran out after the report). 296/296; batch 89 post-land
302/303, the one failure the known reload flake above, 1/1 alone. Owner check 423. Follow-ups:
1. A window closed by hand stays away until the count changes or the room reloads (`shown` keeps its title).
2. A save loaded in a sphere room holding exactly one more sphere than the last read is toasted.
3. Name the areas still to visit once the API gives a sphere's room name (B400 completionist can share it).

## B468 native-flake-besaid: LANDED b65ecb85e (lane fbc407b2b)

glm-5.4 lane; glm-5.4 review: land with follow-ups, 5 fix commits (tests and `native/README.md` only). Cause: arrival
waits met inside the answering update; `landed()` is now anchored on a counter read after the request. Full native
1013/0/4 twice in review; batch 90 post-land native 1013/0/4 (27 result lines) + EditMode 36/36. No owner check
(tests only). Follow-ups:
1. `map` and `story` in `ffxu_state` name the new place up to one update before the jump.
2. Audit the C# self-tests' arrival waits for the same unanchored read.
3. The rule assumes the jump runs in the answering update's step; measured for a developer save only.

## B470 audio-volumes: LANDED 8b03706a5 (lane 0d04acf04)

The player's Music/Voice/Effects level now lives in FFXU's mixer on the audio thread (5 ms ramp); in bus mode the
game's 0x43-0x45 level commands get 100 and its save/config bytes stay as written. Opus-high review: land with
follow-ups, 1 self-test fix 59539bd58 (the live check now starts its own battle); Garuda battle live PASS (Music 0
and mute 0.00000). Batch 91 post-land: native 1019/0/4 (rebuilt + installed), EditMode 291/292 (1 skip). Owner
check 424. Follow-ups:
1. A bus/whole-mix mode switch leaves levels wrong until the game's next level update (only `--media-whole-mix`
   switches today): apply the player level in the whole-mix path too, or force the FMOD levels on the switch.
2. The census copies upstream's private `project_bus`/`event_bus`; make them public in the carried patch and call
   them.
3. Under `FFXU_VIRTUAL_CLOCK=1`/world-audit the sliders have no effect (whole mix pushed while bus mode is on): gate
   bus mode on the real clock, or push buses there too.
4. No mix-time counter for the audio thread (`fill_at` mean and p99): add one before the next mixer change.
5. Map 334 (mihn02) not run itself (map 267 covers the path); rename `audio_bus_level_out` beside
   `audio_bus_level_heard`.

## B441 battle-small-4: LANDED b0ce424c9 (lane d00dbc436)

glm54 review: land with follow-ups, 3 fixes (layout loop on long names, 1920x1080 UI 100% long name at 18 px on one
line, new list rows first laid out at the two-line size) + a KO framing comparison test; lead checked the UI 100%
picture. Batch 92 post-land: compile ok, EditMode 136/138 (2 skipped). Owner check 425. Follow-ups:
1. Several fighters KO'd at once: the margin and widening limit come from the first lying body's size; take the
   largest body down.
2. Blue sticks on KO'd battlers (also in pictures before this lane and in build 213): for a ragdoll/cloth lane.
3. The name-width estimate is optimistic about letter-spacing, so long names often take one step down after layout;
   correct the term or accept.
4. A UI-scale change with long names settles over more than one layout pass (bounded, no error).
5. `MenuList._measure` is a child of `Root`: a list that indexes `Root`'s children by row must not turn on
   `FitLongLabels` (none does today).
6. Under a hidden strip root the chips keep `display: flex` (from B424).
7. The self-test flips each row's text at each present, resetting the kept step-down (one extra layout pass).
8. Not verified live: 1920x1080 itself (x-left is 1861x1024), frame cost, KO framing live.

## B479 kami04-texture-flashes: LANDED 58c8923f4 (lane 20ae89fcf)

Cause: kami04's mist sheets reuse unwritten vertex slots; the effect blend used them as blend starts, so one frame
showed full-screen bands. Fix for every effect: `GrowthHold.WithholdUndrawn` (Build's own drawing rule). Opus-high
review: land with follow-ups, 2 fixes (always-1x pop next to a withheld vertex deecc6671; census counts 2-frame
flashes a8cf2532d); live 8/8, sweep 3/3, +0.027 ms. Batch 93 post-land: compile ok, EditMode 175/179 (4 skipped).
Owner check 426. Follow-ups:
1. Classic (and ×2 Remastered) jump entries draw the room at full brightness for 2 frames before the fade-in
   (LoadingScreen / WarpWait timing).
2. Room-entry census: start the spike window after `cover` clears in Classic.
3. Lightning-aware census filter (skip frames where every cell is brighter).
4. Census fails fast with a reason when no field room is reached or the devsave is missing (not 900 s then "0 of 0").
5. A failed read-back drops the frame instead of storing a zero row.
6. The census walker got stuck once in kami03 (walk Remastered ×1).
7. docs/dev-tools.md: give the census's exit code 2 for a bad directory.


## B469 wedding-dress-cloth: LANDED 9594532c8 (lane 75885207e)

One leg rule for every cloth chain (thigh, shin and foot capsules, side kept), the wedding sprays as sibling-strand
twins, a wedding hair profile. Opus-high review: land with follow-ups, 3 commits: a `CanReach` broad phase before each
leg part (kino07 cloth 0.55 → 0.90 → 0.66 ms, main work minus waits +0.35 → +0.11 ms; no joint changes at ×1/×4,
51cea08a1), a mid-kick cut test (21aa8d6eb), `--md-clip-view=feet|body|face` (23af37940). Census 337/337, sweep 3/3.
Batch 94 post-land: compile ok, EditMode 327/352 (25 skipped, 0 failed). Owner check 427. Follow-ups:
1. The foot capsule (`FootRadiusOfShin` 0.7) is thinner than the HD foot mesh (p90 0.86-0.90): size it from the mesh
   with B481 heeled-feet.
2. The sibling-strand twin covers only the wedding sprays; check other forked chains (ornaments) for the same lag.
3. The main-tree importer and census caches still hold rig map format 2: census tests fail until they are rebuilt.
4. The FFX-2 Yuna field swap never happens live on devsave 73 (Rikku's does).
5. Frame 0 of a `--md-clip-view` clip is still the game camera.
6. About 1 KB/frame of GC on kino07 predates the lane: find its owner.
7. `--fps-cap=60` self-test clips record at 42.6-53.2 fps on x-left; `--md-victory --md-clip` writes no clip folder.

## B482 battle-outfit-models: LANDED dc5479319 (lane 6a700482e)
Opus-high review: land with follow-ups (off-hand grip blend 65b5073b8; KO ragdoll capsules on collapsed parts
b783fef1e). Owner check 428. Follow-ups:
1. Finger curl on the grip: the off hand lands on the line but keeps its shown finger pose.
2. Green show-through at Rikku's left forearm under the targe (w098): targe/sleeve geometry (sleeve-cut mask or
   push-out), same in Classic x2_c026 and FFX c107; not the collapse.
3. HD battle models for the other characters.
4. Classic stays on low models by design; FFX-2 swaps hold and grip the same way there.
5. Bench noise: a third round would tighten the main-work number.
6. `--md-low-hp` setup can KO the target (Rikku 0/360): give it an HP floor; KO run as its own step.
7. Overdrive with the off-hand grip not run live: check once a devsave with a full gauge exists.

## B486 battle-grid-rows: LANDED 889795d23 (lane eb6a3dfbb)
Sonnet-medium review: land with follow-ups, no fixes. Cause: B441's hidden `_measure` label in a wrapping
`MenuList.Root`; `HomeMeasure` keeps it in `Root.parent`. Owner check 429. Follow-ups:
1. B441's target-row height check at 631×1343 UI 75 % still fails (43.1 vs 45.6 px, `CheckStagedTargetNames`):
   B441's wrapping target row body, not this lane's cause; own lane.
2. The shop (`SetColumns`, no `FitLongLabels`) was never checked live.

## B450 exe-icon: LANDED 352b50083 (lane 6fdc990b2)
Sonnet-medium review: land with follow-ups (docs fix 510922cd2); `render.sh` reproduces both PNGs byte-for-byte;
inputs are scripts only. Owner check 395. Follow-ups:
1. Windows exe icon and Linux window/taskbar icon in a real build: owner check 395.
2. `ConfigureSplash` runs only via `tools/unity.sh configure-splash`; builds read the committed asset.

## B487 mod-authors: LANDED e05f51d68 (lane ff11d5b77)
Sonnet-medium review: land with follow-ups (fix b3035adfd: a name over the 60-char cap ends in "…"). API 40 (38 is
walk-model-mod, 39 is B484). Owner check 430. Follow-ups:
1. Card CSS ellipsis on a very narrow card with several short names not seen in a picture; retake at 900×700.
2. Not checked at UI 75 %.

## B476 menu-cursor-sound: LANDED c94bb6fc7 (lane b0ee484a2)
glm54-high review: land with follow-ups (4 fixes: quiet bits end with their hold, sphere-grid requests one walk,
hook reset at `Game::stop`, StaticTablesGuard). Owner check 431. Follow-ups:
1. Nothing was listened to (counters only); the reserve list has no live run; L1/R1 switch SE not checked.
2. Pre-existing: gil self-test's full run can't get its second battle in round Max on devsave 109 (Max alone passes).
3. Pre-existing: B386 results-exchange self-test FAILs on x-left headless 1280×720 (held row 5 overlaps "↓ more").
4. `tools/xleft.sh sync` prints the worktree's build stamp when another player was synced (label only).
5. A pad/key press within ~2 updates of a quiet tap's edge can be lost in `GameInput`'s hold/gap (older rule).
6. No test stops a whole game to pin the reset end to end.

## B480 picker-feet-to-head: LANDED 36bfda482 (lane 0588e2d6c)
Sonnet-medium review: land, no code fixes (171/171). Menu figures fit by the rig map's body bones (cloth chains from
the cloth code's own list); weapon extent unchanged. Owner check 432. Follow-ups:
1. `ResidentModelCache` (loading showcase) still frames by mesh points, so Lulu's skirt counts: own small lane.
2. The two new tests were not re-run on the old framing by the review (lane: half-height 2.84 vs 1.42).

## B478 captured-last-fiend: LANDED 0ca95e9dd (lane b8db32556)
glm54-high review: land with follow-ups (4 fixes: only words over the results, over-results flag reset on rebuild,
`UnloadAll` ends the 2.5 s grace, self-test stills on the word's own clock); 376/376, post-land 383/383. Owner check
433. Follow-ups (REVIEW.md a-j):
1. The word draws under the results' panels: faint behind the glass once the panel is up (lead saw ×4 two fiends).
2. At ×4 with one fiend the word is already fading (alpha 0.42-0.49) when the results come; shows from ×2 up only.
3. Self-test clip path still mixes real and word clocks (`CaptureHelperSelfTest.cs` ~648-670).
4. A load into the same map inside a word's 2.11 s does not clear it; per-mod `Reload(id)` keeps the grace.
5. Fix B (flag reset on rebuild/dispose) has no test; the words-only rule has no live run with a second HUD mod.
6. The owner's Garuda `25,0,6` in `kino01_a` not run live.

## B481 heeled-feet: LANDED e2c79d173 (lane ef66145fd)
Opus-medium review: land with follow-ups (tests run on a turned rig too, so all 3 catch the old aim; ModelDetail
battle rule allows B482's c102/c107); 105/108, post-land 122/125 (3 census skips). The foot aim keeps the shoe's own
pitch at the game's rest and passes on only the game's turn from rest. Owner check 434. Follow-ups:
1. `soleGap` sees only the lowest vertex (the heel): measure heel and toe tip, so a lifted toe fails.
2. No live walk/run clip of the heeled feet (idle stances only; the 30° turn is a unit test).
3. Omega Ruins / nagi00_a not reached with dev saves (battle pictures are kami00_a).
4. Optional mesh-measured sole anchor if an outfit's rest ever stands off its floor (none today, all within 0.04).

## B483 walk-model-mod: LANDED 830f4f634 (lane b943360c3)
Opus-high review: land with follow-ups, 3 fixes (leader kept drawn until the story's Tidus is posed, and Tidus made
ready when control is lost; outfits worn by Tidus count as another character so loose cloth hangs; mini-games draw
the story's leader). Lua API 38 (CurrentApi stays 40). 412/415, post-land 429/432 (3 skips). Owner check 435.
Follow-ups:
1. Mod A's pick is lost if mod B overrides it and then stops.
2. The cutscene rule (Tidus back at the first camera cut) is weakly tested: no developer save flags a leader in a scene.
3. Cost not re-measured; an outfit worn by Tidus now takes the costlier cross-character path.
4. A small existing allocation in the model staging code while a model loads.

## B474 bridge-shadow: LANDED 219bc8ff6 (lane df47c0885)
Opus-high review: land with follow-ups, fix 67f883a2b (ceilings count towards the roof, so beams under one big
ceiling no longer cast indoors: bvyt10, djyt01, dome01 and 39 census-roofed rooms; 2 new tests). Cut map surfaces
cast; overhead triangles ShadowsOnly. 127/127, sweep 3/3 exact, post-land 134/134; cost +0.04-0.12 ms main, plan once
per room load. Owner check 436. Follow-ups:
1. No pictures of Bevelle, Djose or Kilika trials: developer save 7 arrives under an event; needs a dev save there.
2. bsil00 now reads fully roofed from a few huge triangles (cast nothing before either); limit the whole-floor key
   to near-level triangles.
3. Cancelled plans' mesh copies are not released on quit.
4. A per-room plan cache would save 25-126 ms of worker time per room entry.
5. Shadows README line 57 is over 120 characters.

## B437 option B (waits on the owner): hide actors behind painted counters
B437 found genk06 matches the game (stall counter painted into the far backdrop at 10·z; NPC n057 in front in the
game too). Option B, Remastered only: in the 24 rebuilt rooms with more than one 2D scene, draw the other scenes'
foreground cut-outs as invisible depth-only cards (outlines within about 5 px). Start only if the owner says yes.

## B471 pause-map-white: LANDED 22432c85d (lane f0cc1f079)
glm54-high review: land with follow-ups, 5 fixes (per-Show closure alloc among them). Every RenderTexture-fed UI
picture (15 callers) goes through one door, `LivePicture`: a dead texture is hidden at once and asked again every
0.5 s (unscaled), at most 12 times. Live PASS on developer saves 22 and 7; the lead saw picture 05 show the map.
Post-land rule test failed (the test destroyed its font directly); lead fix f6b54f31a, then 483/486 (3 skipped).
Owner check 437. Follow-ups:
1. Log old size, new size and caller at `MapRenderer.Ensure` to name the freeing caller next time.
2. Minimise, a room change and a look switch with the menu open were not tested live.
3. `MapView.KeepStill` can still remake the still while the menu is open; the door heals it at one extra draw.
4. Two endings after the dozen asks (the rail hides its frame, the door only the picture); make them one.
5. The door hides by inline `visibility`; an owner writing it on the same element would lose its value.
6. The three self-tests' own displays are outside the door.
7. Stale comment in `PauseMapWhiteTests.Rail` (~line 179); two Options-page self-test pictures measure nothing.
8. `ModWindows.Picture` frees an edited picture file's old texture for every window showing it, while only the
   rebuilt window gets the new one; seen only by reading. Routing it through the door would cover it.

## B473 mods-requests-2: LANDED 464cce83e (lane 9ea46d6e9)
glm54-high review: land with follow-ups, 1 fix (API 41 window field `close_setting`: the region window's [x] turns
the mod's setting off, so the window stays away until the setting is on again) and 2 nits. Notes on saves (a noted
save is never rotated) and the Capture Helper region window, mod API 41. Review 702/705; post-land 709/712 (3 skip).
Owner check 438. Follow-ups:
1. A general `ffxu.set_setting` would need a deferred `on_change`; nothing needs it yet.
2. A noted quick save never pinned by hand shows "Pinned" and its Pin row stays disabled until the note is cleared.
3. A hand-written mod `settings.toml` outranks the card's saved value: `window = true` there brings it back after [x].
4. Characters outside the Basic Multilingual Plane (emoji) are dropped from a note without a word.
5. The Saves list has no filter to search notes; a stale-row edit case; enemy-editor encounter edits apply at the next
   room entry and name edits need a language change or restart; rooms spanning two areas take the lowest arena row.
6. `--selftest-capture-helper=region` and docs/dev-tools.md don't cover the [x].
7. Not run live after the review fixes; other languages, IL2CPP and windowed runs not run.

## B437 npc-over-2d: LANDED c73ffc2c0 (lane 1d00ba318)
Lead review: land with follow-ups; no behaviour change. Tests pin layer depth 10·z, far-first order and layer queues
after the opaque world, and the genk06 depths from the game's cameras (n057 at 284.85, scene 0 backdrop at 2800,
scene 1 counter cut-out at 247.7). Census of 78 rebuilt rooms in docs/rooms-3d-results.md. Post-land 182/184 (2 skip).
Owner check 439 (option B yes/no; see "B437 option B" above). Follow-ups:
1. Option B on a yes: depth-only cut-outs from other scenes, Remastered, 20 rooms.
2. The order test checks FFXU's queue order, not the game's before-world flag (snapshot Layers.BeforeWorld).
3. The census is static (from game files; per-room data in the lane's occlusion.json under .scratch/landed/); only
   genk06 (save 48) and hiku00 (save 68) were checked live.
4. Upstream `ViewProjection2` still untraced; 10·z comes from the shader.

## B472 gray-damage-ghost: LANDED 5ae9cb443 (lane 3e74bbaaa)
glm54-high review: land with follow-ups, fix 15964ec2c (battle-start grace counted in game updates, 30 at every
speed; it was reads, so 45 updates at ×3 and up to 120 at ×8, and a real blow inside it raised no `damage` event).
B478 merge in `HandleTransitions` is the union of both lanes, pinned by tests. Review 207/208; post-land 174/175.
Lead saw the start and hit pictures right. Owner check 440. Follow-ups:
1. The owner's trigger is not reproduced; both possible paths are closed. A bug report from a run started with
   `--trace-numbers` would name the path.
2. `battleStarted` is a one-frame flag; a host battle serial would make the start-of-battle clear sure.
3. A self-test that plants the case (number listed at a battle's first update; kill float with a reinforcement
   under it at ×3); the present one passes fixed and unfixed alike.
4. Ghost read waits while the Esc menu is open at the battle's first read; a HUD built mid-battle hides numbers
   then listed for up to a second.
5. Boss bars: a "kill" float for a fiend that leaves with damage on it in the same battle.
6. No live ×3 run; the event-started battle path was read in the game's source only.
7. Release 224 failed on the rule test `BattleWinGateHasNoDirectImportOutsideInteropAndNoCallerInModding`: the
   self-test in FFXU.Modding called `FfxGame.RequestBattleWin`. Lead fix 321b4d2c6 routes it through
   `SelfTestInput.RequestBattleWinForSelfTest` (Runtime). Batch 106's filter lacked `BattleUiTests`: a lane that
   adds a self-test calling the game should add it to its post-land filter.

## B485 jecht-sphere-ten: LANDED 51cfa2c39 (lane 67e5e3b35)
glm54-high review: land with follow-ups, fix 1fd7ba97e (the checklist row's 500 "ms" throttle compared with a clock
in seconds, so the list kept old lines for 500 s; the host now asks a list row again only after the mod's own code
ran, 0 GC.Alloc at rest; failing first 3/3 on the lane's code) and layout test 67e5e3b35. Tenth sphere at story
1450 read from the game's scripts; API 42; settings file keeps only rows the player set; `count_window` → `counter`
without carry-over (agreed). Review 495/495. Owner check 441. Follow-ups:
1. The Mods page's own sync allocates 4 GC.Alloc blocks a time from its "Lua mods" row (B62/B357; on events).
2. The Esc > Mods checklist table wraps its first column; no layout test covers it.
3. A mod setting's `description` is parsed and kept, but no view draws it, since B357.
4. The card header's "N settings" counts the list row, which sets nothing.
5. No self-test drives the menus: no live picture of the checklist; count window and [x] by EditMode only.
6. A list row is asked every sync while its mod has an `update` handler (by design, documented).

## B462 underwater-fixes: LANDED f80fede8f (lane 2817548a2)
Opus-high review: land with follow-ups at 0a16c93f2. Fixes: overlay asks the vfx bypass again after a snapped
framing (00a2c28d0), KO eyes only in the Remastered look (af5757041), land-unchanged test (5a830fe16),
ProceduralBlink header (da5ce9828), `--ragdoll-closeup` stills (331f806c8, 0a16c93f2; census step limit 12 → 40 s).
Review 428/432 (4 census skips), x-left census PASS default + wedding. Owner check 442. Follow-ups:
1. Underwater ragdoll cost over its 0.4 ms limit: release 224 0.636/0.506 ms falling/lying, lane 0.645/0.640
   (lying +0.134 ms Physics.Simulate, bodies kept awake to drift; drift itself 0.019 ms, 0 B). Options: sleep far or
   out-of-view bodies and wake on a wave, fewer solver iterations afloat, or the owner raises the water limit.
   Owner decision asked.
2. x2_c001 / x2_c026 have neither eye path; c043's closed frame is unverified.
3. Should KO eyes follow Ragdolls off? Today they shut whenever Remastered is on.
4. Census step limit is fixed seconds; tie it to `Medium.Settle` plus the pictures asked for.
5. c102/c121 shut lids are lid weight 1.00 = 34° (the blink angle); if not fully closed, a larger KO shut angle.
6. No close-up of a c00x model (Tidus c001, Wakka c005) showing the closed `_anim_n1_` frame: the close-up aim
   shows the back of the head on them (still 41); derive the face front from eye/nose bones and retake.
7. A pink disc in the Tidus close-ups: which mesh it is was never named.
8. The lane used `pgrep -f` once (rule slip; no harm found).

## B484 save-editor-2: LANDED 993a072ad (lane 53b0b6759)
glm54-high review: land with follow-ups at 8855904c1 (fixes 131c8f4dd keep-rule notes + native test, 91c1fc2b9 C#
tidy, 87766d645 self-test devsave guard + second reload, 8855904c1 docs). The report's "in-game load rewrites
values" was a misdiagnosis: the developers' boot loader skips the sphere grid totals. Native save_editor 51/51,
EditMode 440/440; live x-boss devsave 108 PASS (Strength 56 after a second save + reload). Merged to API 42
(53b0b6759; API 39 = save stats/abilities + seven cheats.save_set_*). Owner check 443. Follow-ups:
1. The developers' boot loader leaves the sphere grid totals out (pre-existing, dev saves only): values before gear
   read as the bonus alone until the first in-game load. Run `eiAbmParaGet` after the copy.
2. The Mods page is full: Save Editor at 32 of 32 actions. Slices 3 (gear) and 5 (blitzball) need the cap raised or
   a sub-page of the editor's own.
3. The self-check opens no Status page; Overdrive mode names are a fallback list.
4. Notes, no action: an edit to Yuna reaches her aeons' records at the next load or battle end (the game's way); a
   stat whose bonus is 0 reads 1 from the game's floor in the developers' state.

## B429 boss-bars-aeons: LANDED 5e4a41936 (lane 66238cf8b)
glm54-high review: land with follow-ups at eea46e051. Fixes: a gauge belongs to its monster, not its slot (1f5e85e7d,
a wave or replacement inherited the last one's gauge; a dead owner's gauge is not drawn during the kill hold),
HudNameFit NaN guard + name tests at 720/810/1080/1620 px (0a6c83c13), anchor test for speed changes (40ac7ee75).
GraphicsSettings.asset +2 always-included shaders (Hidden/UIR/GaussianBlur, ColorEffect) so the watermark blur runs
in players. Review 220/220; live x-boss devsave 110 summon bench PASS. Lead judged the lane's watermark before/after
and aeon-attack frame right; review still 110-t32 (Magus Sisters, Sandy's Overdrive plate) right. Owner check 444.
Follow-ups:
1. The review's devsave 100 run (battle 72) never reached the Yunalesca battle (its stills show the dome06 field room),
   so the boss band was not seen live in review; the lane's own pictures cover it.
2. The watermark box is sized to the word: its outer ring (7.5 px) and 0.22 em shadow may be trimmed at the box edge.
3. First use of the blur compiles the two shaders (possible first FINAL FORM hitch): warm them at boot.
4. The watermark's cost while shown is estimated, not measured alone.
5. Nothing pins the Cinzel advance table to the bundled TTF (a test reading `hmtx`).
6. A very long name gets narrow (0.41 wide, 0.68 high on an ink plate at 720p): owner's call.
7. `--bench=summon` on devsave 110 never reaches Yuna's own summon; charged gauge during a real summon and Delta
   Attack are EditMode only.
8. Native and encounters enemy Overdrive windows still follow the game's flag (hidden under summon magics).
9. No allocation test for the plate name path.
10. The lane's report counted 2479 tests for its filter; the prompt's filter selects 220. Use the prompt's filter.

## B461 ui-polish-5: LANDED 76f094720 (lane 0c98a004d)
glm54-high review: land with follow-ups at 02760db54. Fixes: chest-or-battle rule also counts gil and drops
(8f06b70d7; the snapshot has no chest flag and the battle flag is already off on the results), the lane's never-run
next-page mark tests fixed + a zero-alloc fade test (1bcdfd6c5), Stolen card and chip-row guards (07ee6e512), a
hovered held row never resizes the panel (5f43f0aa8, tallest detail's height from a hidden twin), the exchange
cross-fades only once its layout is final (b3ad05d6c), the results are whole on screen only once their height is
final (f2278e36e), the live self-test reads a per-frame ring and hovers every row (02760db54). Review 489/490
(1 skip); live devsave 79 both looks: 0.0 px change after the results and the held column are whole, 0.0 px under
the pointer, held list 680.0 px at top/row 14/bottom. Lead judged the lane's chips before/after (beside the name at
2725×1343), the mark frames (upright) and the three-thief Stolen card right. Owner check 445. Follow-ups:
1. The next-page mark sits about 60 px right of the line end (B248's anchor); re-check against the game.
2. A battle with no party rows, no gil and no drops (aeon-only, or a boss that gives nothing) still reads as a
   chest's exchange: expose the game's chest flag `g_AtelMenuOtakaraFlag` (0x0132_70f0) in the snapshot (native
   field + API bump) and use it.
3. The mark's fade phase comes from the clock, not its own phase; its per-window texture is not released on
   teardown.
4. The chip census does not reproduce the owner's wrap at 2725×1343 (its guard is a planted long chip at small
   sizes); make it reproduce the real case.
5. The self-test's picture flip on OpenGL was not run live.
6. The exchange panel is about 47 px taller (742.5 vs 695 px at 1600×900): the detail keeps the tallest detail's
   height. The results' fade-in holds while late party rows join (about 0.3 s) and the held column shows about
   0.15 s later. Not judged by eye.
7. The frame ring costs four stores a tick while results are open; not benchmarked.
8. `--gear-exchange-shots` wrote no readable picture in a headless run (unrooted folder lands in player data;
   rooted folder stayed empty).
9. The lane's filter left out `MessagePages`, so 4 of its 5 new mark tests never ran: lanes' filters must cover
   every test file they add.

## B405 sin-clouds-flash: LANDED 918871823 (lane 69586f881)
Cause = B479's (a cloud slot no index uses kept a leftover alpha 1 and a new puff faded in from it); already fixed in
221. The lane added a fail-first EditMode case (`CloudSlotNoIndexUsesIsNotBlendedFromWhenItIsDrawn`: 2/2 fail with
WithholdUndrawn off) and a dev-only `--selftest-cloud-flash` (HEAD ×4/×1 0 hot starts; B479 off ×4 8). Opus-medium
review: land with follow-ups, fix 16ce69ba7 (self-test fails closed on timeout/no quads/bad --cloud-cam, FlashQuads
counts every quad, not the first 256). Review 278/282 (4 skip). Owner check 446. Follow-ups:
1. Cloud colour: dark red/maroon here vs bright tan in the owner's video; a look-parity check (lighting/palette?).
2. The luma flicker detector counts moving particles (the ×4 white sparkle streak) as spikes; track blobs instead.
3. A cloud self-test census over more rooms with cloud/fog quads.
