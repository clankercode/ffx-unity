## Flaky tests from release 244: not yet a lane
Release 244 (2026-12-18) needed three tries. Each failure below passed when run alone; the build went out with
save-editor skipped (`FFXU_RELEASE_SKIP`). Logged in `.scratch/release-244/flakes.txt`.
- (a) `AllocationsTests.LeastBytesIsNotMovedByAnotherThreadsAllocations`: fixed by B562 (alloc-window-flakes).
  The byte counter is Boehm's process-wide total and the gate was the shared `Recorder.Get("GC.Alloc")`, whose
  thread filter reports another thread's allocation as this thread's under a full run. The judge then answered
  that process-wide delta (56-133 KB, and 56000 B in batch 228). `LeastBytes` now also reads a private per-thread
  `GC.Alloc` recorder: a window it did not see is another thread's. A planted byte still fails. Proof: REVIEW.md in
  `../ffxu-ticket-log`, under `alloc-window-flakes/.scratch/alloc-window-flakes/`.
- (b) live check save-editor: `SaveEditorAttributesSelfTest.Learned` threw NullReferenceException right after the
  "forget" edit (the `abilities:` read returned a tab without `abilities`, or null), then the self-test waited out
  the 300 s run limit. It must treat a half-built read as "not yet" and fail fast with a FAIL line, never hang.
  Happened again in release 245 (same place, exit 124 after 314 s; passed alone; skipped again). B543
  (flakes-244) has both logs.
  Fixed by B543 (the throw, the hang, the reader's one-byte race). Lane flakes-291-reliability closed what was left:
  a page or a row that is JSON null still threw, and the verdict after a wait was a single read, so one half-built
  answer failed the check. The verdict's row is now asked for again for up to 3 s (`SaveEditorRead.ReadingAbility`),
  then a FAIL line carries the row.
- (c) `BossBarsApi14Tests.PlateNamesFitAndDrawWithZeroBytesPerUpdateAfterTheFirst` and
  `ModdingTests.TasksGoWithTheirModOverAHundredReloads`: one failure each in a full run, passed alone (the
  ModdingTests one is the known timing flake).
- (d) `EffectAllocTests.EffectBlendBeginAndStartsDoNotAllocateForBattleScaleCaptures`: first seen in release 258
  (2026-12-19), failed in the full run beside (a), passed alone (`.scratch/release-258/flakes.txt`). Not the same
  window as (a): the test's own lambda built its `EffectBlend` before it read the counter, and under four allocating
  threads `LeastBytes` answered those bytes 40/40. The B562 review moved that work into
  `LeastBytes(setup, measure)`'s first argument (4 `EffectAllocTests`, 3 `ModHudFloatWordTests` windows). Two
  more of that class had an assert inside the window, after the counter read: a passing `Assert.That` allocates
  432 B, and under the same load `FrameDecodeDoesNotAllocateWireIndicesOrFlagsForBattleDraw` failed 18/20 and
  `FallingWaterShapesLoopTurnoverAndReentryDoNotAllocate` 20/20; both assert after the window now. The source scan
  fails both shapes. All six `EffectAllocTests` windows: 0/40 under load after.
- (e) `ModdingTests.AnEndlessLoopIsStoppedWithinItsBudget`: release 283 (2026-12-22) failed it in the full run
  and in its one-test rerun on x-boss at load ~11 (also failed once in 277). `pcall-loop`'s `BudgetSteps` reached
  the 50,000,000 hard cap before its 4 ms (warm-up: load-budget) clock stopped it, so line 439 (`< MostInstructions`)
  failed; the class alone passed 480/479/0/1. The stop itself worked (both loops stopped with "budget"). Fix: let the
  test accept either stop when the clock is starved, or have the budget read the clock more often inside a `pcall`
  re-entry; never raise the cap. Logged in `.scratch/release-283/flakes.txt`.
  B592 (2026-12-22, tests only): cause found, and it is neither. Since batch 252 every EditMode test starts with a
  500 ms load budget (`RealDataIsolation.TestLoadBudgetMs`), and a tight Lua loop runs 94-102 million instructions a
  second in the editor at about 4.9 GHz, so 500 ms is the 50,000,000 cap itself and a few percent decides which one
  stops a runaway's first call. At 96-99M a second the clock wins with 46.9-49.6M steps (`BudgetMs` 500,
  `HostCreditMs` 0, `TrippedByLimit` false, `OverrunMs` under 0.06); at 100M or more the cap wins with exactly
  50,000,000. CPU loops lower the clock to 4.2 GHz and the loop to 82-87M a second, so they hide it: before the fix
  2 of 4 quiet runs were red and 0 of 8 loaded. `NativeCapsStopPatternDos` had the same race on `coro`. Both now
  assert what the budget guarantees (a limit stop is exactly the cap, a time stop before it);
  `TheClockAloneStopsAnEndlessLoop` pins the clock's own stop with a spent budget (20,224 steps). After the fix:
  20 of 20 runs under 16 busy loops (load 13-20) and 20 of 20 quiet runs passed; one more loaded session died in
  Unity's build backend before running a test (no result; its rerun is one of the 20).
  LANDED e95483e49 (lane 92137feb5; lead review: land with follow-ups); batch 269 POSTLAND OK. Follow-ups: (1)
  `NativeCapsStopPatternDos` lost its step asserts on `pattern` and `recurse` (stop/error asserts kept); a
  `TrippedByLimit` false guard on `pattern` would restore some; (2) `RealDataIsolation.cs` comment still says "500 ms
  instead of 100"; a smaller test load budget is an option; (3) the "about 0.7 s" comment in `ModHost.Eval.cs` /
  `LuaEvalTests.cs` is wrong.
  All three done by lane flakes-291-reliability: `pattern` runs on a spent budget and must stop by the clock within
  256 steps of `FreeSteps`; both comments corrected (about half a second).
- (f) `BlitzScorersTests.Api21CardSectionCapAndUnresolvedNameRetryAndZeroAllocVersionPoll`: failed once in release
  283's second full run, passed alone (likely the zero-alloc window under load, the (d) class).
  Fixed by lane flakes-291-reliability. Not (d): nothing leaked into the window. The window itself allocates (60
  events, 230,400 B against a bound of 245,760), and a window this thread allocates in is answered with the whole
  process's bytes. 19 of 20 red beside four allocating threads. It now measures the `scorers_version` call alone, at
  0 B: 0 of 20 red, and a number made on every poll fails it (the old bound let that through).
  Open, the same class: `BossBarsApi14Tests.BattlerPushGatesUnchangedFieldsOnScreenCoordJitter` (an event in the
  window, bound 4,096 B) is 7 to 20 of 20 red beside four allocating threads (6 sessions). Any `LeastBytes` window
  with a bound above 0 whose body allocates has it.
- (g) `ModdingTests.SmartAutobattle2ReviewDefaultProfileNoResumePassesTheFreeStepFloor` and
  `AutoRunUntilTests.EndReasonReachesTheModWindowAndToast`: release 291 (2026-12-23) failed both once in the full run, with
  the machine at a load of 40 to 58 from other projects; both passed in the rerun of the two. The first stopped at
  `SabHostOn`: smart-autobattle was stopped for "loading: over its 500 ms budget". The second found no `autorun` window
  after the same mod's load; its message does not say why, so the same cause is likely but not shown. No change since
  build 290 touches the mod, the test or `ModBudget`. Fix at the cause (RULES, B543): a test that is not about the load
  budget should not be able to fail on it. Reproduce under load first; let `CreateHost` assert `Running` with the mod's error.
  Fixed by lane flakes-291-reliability: tests start with a load budget of a minute (a runaway stops at the instruction
  cap), tests of the budget set their own, and the auto-battle fixtures' `CreateHost` fails with the mod's error. With
  a spent load budget both tests fail as release 291's did, the second now naming the stopped mod.
- (h) `abi::core::tests::c_header_calls_the_library`: failed once under load in batch 278 (`smoke.c:86` returned 33,
  `ffxu_classic_has_x2_archive() != 0`), passed on retry. `abi::classic` tests open the process-wide `classic()` singleton
  with the real game folder (which has `FFX2_Data.vbf`), racing `c_header_calls_the_library` in the same `cargo test` binary.
  Fix: gate `classic()` singleton tests and `c_header_calls_the_library` with a lock/restore or test in a fresh process.

## mp-stage1-polish: LANDED f47c7f904 (lane 205874176)
Stage 1 follow-ups: isolates `c_header_calls_the_library` in its own process (closes flake `(h)`, 40/40 parallel pass),
`save_borrow` single-tick `observe()`, `ModNet` resume backoff reset after 5 s up + Settings › Mods relay row +
`ffxu.net.relay()` + open-field contrast fix, `leader.speed == 0` while paused, and B602 world-marks follow-ups (a)–(e).
One Opus 5.6 xhigh independent review round: pass (`land`, 0 blockers, 0 majors, 4 minors at `4bb0a185b`). Batch 282
POSTLAND OK: EditMode 856/843/0/13, native green.
Follow-ups (minor, r1): (1) cancel open relay field on mod card click (`OptionsPanel.cs:2705, 2721`); (2) cap world-mark
coordinates like `RemoteFigurePlayout.MaxPosition` (`1e5`); (3) refine `scene.bits` & no-grace reconnect wording in
`docs/modding.md`; (4) include `--farplane-probe`/`--falling-water-probe` in `NetRunAutomated`.

## menu-instant-select (mod API 67): LANDED 0ac05e973 (lane 0e8c4b5ff)
Owner request 2026-12-24: instant, zero-cursor-sound menu index selection and triggering, plus Lua API 67
(`ffxu.game_menu.state/select/trigger`). Wires both the Airship destination list and top menu (`hiku2100` worker 9,
table-driven in `native/ffx-unity-core/src/menu_select.rs`; `cursor_sound.rs` recognises airship SFX `0x47`), cutting
Airship row-18 selection from 1.71 s to 0.04–0.08 s with 0 direction keys and 0 cursor-move sounds. One Opus 5.6 xhigh
independent review round: pass (`land`, 0 blockers, 0 majors, 4 minors at `e16033b64`). Batch 281 POSTLAND OK: EditMode
994/993/0/1.
Follow-ups (in active lane `menu-instant-select-lists`): R1 minors 1–4 (`ModRuntime.SelectGameMenu` `AirshipList`-only
board routing and pause/capture refusal; `AirshipMapBoardHost` `first`/`visible` overlay; `docs/modding.md` `api = 66`
wording & quiet-walk comment) plus extending instant zero-sound selection to general engine `MenuList` / core game menus.

## B610 mod-ui-repairs: LANDED 138e3a63d (lane 8d55b9bdc)
Fixes all 14 plugin UI review faults (R1–R14: blank chart redraws, `ui.set` on tabs/cards/charts, disabled sections, mouse
wheel & pad input leaks to cameras/game, `on_key` double-fire, keypad digits in Auto-run search, drag under minimap, resize
grip corner, window cascade, pad scrolling, cap notices, press-vs-release), card width & body scrollbar, toast avoidance,
6 doc errors, Completionist all-groups open past 48 items, Save Editor stale rapid presses, and B597 text-field follow-ups
(a) & (b). Two Opus 5.6 xhigh review rounds: r1 2 majors + 11 minors (all fixed), r2 pass at `49b3b48d3` (0 blockers, 0
majors, 4 minors). Batch 280 POSTLAND OK: EditMode 1534/1533/0/1.
Follow-ups (minor, r2): (N1) Character Rename opened by mouse no longer selects the old name (now matches Enter/pad;
optional select-all in `OpenManual` if missed); (N2) `docs/modding.md` cascade wording; (N3) older `WindowDrag`/`WindowResize`
`OnPointerMove` multi-button release; (N4) past 16 windows on one spot.

## ui-api66-foundations (UI API 66 Step 1): LANDED fa319d532 (lane 7359491fb)
Disjoint foundations for UI API 66 (`API-REQUIREMENTS.md`), in new files only (not yet wired into `ModHost`/`ModWindows`):
`ModUiTheme.cs` (single Remastered + Classic colour/role/size table, 14-unit floor), `ModUiSchema.cs` (18-kind field table,
whole-spec check, unknown-field log-once, ask rule, cut counts), `ModUiConfirm.cs` + `ModPlayerHandler.cs` (question box,
keyboard/pad scroll, player-action guard), and `ModClipboardGate.cs` (player-only clipboard, 4 KiB UTF-8, budget-charged,
1/press, strips invisible Unicode tags/fillers). Two Opus 5.6 xhigh review rounds: r1 2 majors + 10 minors (all 12 fixed),
r2 pass at `26d53b48a` (0 blockers, 0 majors, 4 minors). Batch 279 POSTLAND OK: EditMode 342/342/0/0.
Follow-ups for connecting lane (UI API 66 Steps 2+3, r2 minors N1–N4): (N1) skip `ModWindows.GamepadScroll` while
`ModUiConfirm.HasKeys` (and audit all `ScreenKeyboard()`/`ScreenPad()` callers); (N2) pass `HasKeys` into `NameEntryView.Tick`
as `blockedByPause` (or refuse `confirm` during name entry) so password field regains focus after close; (N3) `ModUiSchema.cs`
`CheckPick` should recognise implicit numeric tab ids when a tab has no explicit `id`; (N4) `ModUiSchema.cs` `CheckNumber`
should allow `min == max` (refuse only `min > max`). Also: add Classic gallery check and theme rows for cards/chips/tabs/stripes.

## B601 mp-save-borrow: LANDED fb28a8bf9 (lane 17c680486)
Multiplayer stage 1, native + C# interop (`docs/multiplayer-save-borrow.md`): borrows the live save block for a guest
during a shared battle, refuses every save/autosave/gear-mark/editor/booster/curator writer while active, and restores the
guest's exact byte-for-byte save on every exit (flee, victory, defeat, Game Over, Title, load, close) with no leaked AP or
rewards. Four Opus 5.6 xhigh review rounds: r4 pass at `cbebc2ae6` (0 blockers, 0 majors, 2 minors). Batch 278 (together with
`mp-figures-polish`) POSTLAND OK: EditMode 425/423/0/2, native 1282/0/4.
Follow-ups (minor, r4): (a) `save_borrow.rs` `observe()` runs from `TrophyGetError` (called in both `animate` and `render`),
halving the 30/600/900-update settle waits to 15/300/450 (~15 s idle); no save harmed. (b) `game.rs` inbox `Job` runs before
boundary jobs, so callers (`B611 mp-battle-api`) must wait for `save_borrow_state == 1` before issuing `request_battle`.
(c) Dev saves loaded inside an active battle restore cleanly on exit; note that live borrow is not yet wired to a mod until
`B611 mp-battle-api` lands.

## mp-figures-polish (B600 follow-ups a–e): LANDED 4e04ffcb4 (lane 1b0655fb7)
Multiplayer stage 1 follow-ups for B600 `mp-figures`: (a) ease late-pose extrapolation corrections over 100 ms (no teleport
ease), (b) scale name-tag opacity by `1 - ScreenFadeCoverAlpha` across warps/menu blur, (c) draw figures and tags on the
room's first frame (order 152), (d) reset the figures' scene gate under `LoadCover`, (e) separate crossing name tags with
order hysteresis and keep settling tags off the leader's head (10,216 → 0 overlaps). Two Opus 5.6 xhigh review rounds: r1 1
major (stale extrapolated pose across a non-drawn pause), r2 pass at `186cae1c2` (0 blockers, 0 majors, 1 minor; 0.0% slides,
0 B/frame). Batch 278 POSTLAND OK: EditMode 425/423/0/2.




## B602 mp-world-marks (mod API 62): LANDED 06e10eadb (lane 3b9974b97)
Multiplayer stage 1, owner request 2026-12-23. `ffxu.map_markers.set` takes the icons `player`, `ping` and `waypoint`,
`heading`, `over_fog` and `ttl` (64 markers a mod, 128 in all); `ffxu.world.label{...}` stands a text or icon over a point
of the field (32 a mod). Drawing only. Two Opus 5.6 high review rounds with a visual reviewer: r1 2 majors + 5 minors (a
label beside the HUD flickered; a label made without a room), r2 pass in code and pictures. Landed stacked on B597 and B609.
Batch 277 (B597, B609, B602 and B603 together) POSTLAND OK: EditMode 1431/1417/0/14, native 1213/0/4.
Follow-ups (minor): (a) `ModWorldLabels.cs` NextAlpha: labels stand at full strength over the game's fade from black after
a load; scale by `FoliageRuntime.ScreenFadeCoverAlpha`, together with B600 (b). (b) `ModHost.Api37.cs` MarkerCoordinate:
1e39 passes the finite check on the double and is infinity as a float; refuse it, a coordinate can come from a peer. (c)
docs: the room map names at most 24 things (`MapView.MaxLabels`), later labels are not drawn. (d) 64 markers cost 0.16 to
0.20 ms, cause not found: report MapView's Parts, bench moving marks, set `UsageHints.DynamicTransform` on label roots. (e)
Room map: ping ttl rings are 3 to 4 times the dot (use the minimap's size); the Ping legend swatch lacks its dark outline.
(f) Eight peers round the leader read as one spiky shape. (g) Classic labels on bright sand have weak contrast. (h) No
picture yet of the cutscene fade, the ping's fade-out or over_fog in real fog. (i) Older: the dev "No encounters" panel
covers the room map's title and room name.

## B609 mp-place (mod API 65): LANDED b644e0227 (lane 73d9c9fe5)
Multiplayer stage 1. `ffxu.state.place` (the save screens' place index, 1 to 1023, nil for none) and the event
`place_changed(place, old_place)`; read only. One Opus 5.6 high review round: pass, 5 minors, all fixed by the lead
(738056d2d); the reviewer did not see those fixes. A merge had dropped a code fence in `docs/modding.md` and turned the API
60 example's test red; put back in 8117ab8e5. Batch 277 (B597, B609, B602 and B603 together) POSTLAND OK: EditMode 1431/1417/0/14, native 1213/0/4.
Not verified live: a place forced by a script, and a change inside one room. For B608 mp-plugin-chat: a room load can pass
through a second place (26, 25, 26 seen) and `place_changed` can come before `map_loaded`, so act on a change of region only
and let it settle for about 1 s.

## B597 mp-text-input (mod API 58): LANDED eecb232b1 (lane 22bc016a2)
Multiplayer stage 1. Window item `text_input` and `ffxu.ui.focus(window [, id])`: while a field has the keys, no key
reaches the game, FFXU's shortcuts, open screens or a mod's bind. Three Opus 5.6 high review rounds: r1 3 majors + 7 minors
(open FFXU screens still acted on typed keys; a mod could hold the player in a field; a `pc_menu` window took the Esc menu's
keys), r2 1 major + 3 minors (the airship password screen), r3 pass. Batch 277 (B597, B609, B602 and B603 together) POSTLAND OK: EditMode 1431/1417/0/14, native 1213/0/4.
Follow-ups (minor, r3): (a)–(b) DONE in B610 `mod-ui-repairs` (LANDED `138e3a63d`, batch 280). Remaining: (c) Owner check
once a bundled mod has a field: a real keyboard, dead keys, an input method. No bundled mod uses one yet.

## B603 mp-battle-tap: LANDED d401445e7 (lane ce30c85b1)
Multiplayer stage 1, native, read-only: arm/disarm, the battle's start (seed and block) before it draws, a turn count, the
state hash right after an accepted cue (the desktop's 20 vectors match), an event ring with one polling export and its C#
side, a JSONL recorder. `docs/multiplayer-battle-tap.md`. Two Opus 5.6 high review rounds: r1 2 majors + 4 minors (a disarm
during the start; a load told as an escape), r2 pass. Disarmed, the battle A/B events are byte-equal. Batch 277 (B597, B609, B602 and B603 together) POSTLAND OK: EditMode 1431/1417/0/14, native 1213/0/4.
Follow-ups (minor, r2): (a) `battle_sync.rs` on_battle_exe: a disarm between the ARMED read and the generation read still
leaves one battle marked as running (reproduced with gdb; a window of two short copies): read both under one lock, keep the
lock-free check in front. (b) Say in the header and the page that turns are always counted as under ParityV1. Not verified:
a real flee or defeat live, boss, aeon and story battles, a player run, FFXU against the desktop game.

## B600 mp-figures (mod API 60): LANDED 40888fd90 (lane c45b75985)
Multiplayer stage 1. `ffxu.field.figure{...}` with `f:pose`, `f:set` and `f:remove`: other players drawn in the field beside
the leader, in C# only: no engine actor, no collision, nothing in a save. 8 a mod, 16 in all. Three Opus 5.6 high review
rounds with a visual reviewer: r1 2 majors (a figure ran 660 units off when poses stopped; close tags unreadable), r2 1
visual major (tags over the held black at a room entry), r3 pass. Batch 276 POSTLAND OK 799/796/0/3.
Follow-ups: (a)–(e) DONE in `mp-figures-polish` (LANDED `4e04ffcb4`, batch 278). Remaining: (f) Owner check once the
multiplayer mod is in a build: the Esc menu over figures, and F7 live. (g) The cost after fix round 2 was not measured on
x-left (round 1: about +1.8 ms main-thread work for 7 figures on x-boss).

## Multiplayer: smaller notes from the reviews, not yet a lane
- mp-net: a read-only relay-address API (host[:port]), so the lobby's Server row can name the relay; and an Options row for
  the relay, which today is set by a flag or by hand.

## B598 mp-native-routes: LANDED 29ac3534b (lane 677dae1c3)
Multiplayer stage 1, native only. A carried ffx-rust patch (`docs/upstream/ffx-rust-battle-hook-routes.patch`, 8th in
the list) routes six battle hooks the script interpreter used to call directly, so FFXU's Table::chain hooks see them;
`native/ffx-unity-core/src/battle_routes.rs` with 7 chain tests (6 fail on the old copy). One Opus 5.6 high review
round: pass, 0 majors, 4 minors; native 1185/0/4, battle A/B events equal to the unpatched baseline (sha256 f955ee35).
Batch 273 POSTLAND OK (native clippy/build/install/test, EditMode 66/66). Follow-ups (minor): (a) a native replaced
by Table::register/wrap is still skipped by scripts, and --hook-census then turns the route on and reports a dead hook
as firing (latent, no hook does it today): mark replaced entries as hooked or flag them; (b) the bypass doc misses brnd
0x007988f0, MsSetBtlCommand 0x00792d60, MsSetRamChr 0x0079b4f0 (battle-tap/battle-drive need these); (c) 14 of 1514
natives have no table entry (Table::chain false): list them in the doc; (d) put the 0.5-5 ns per call cost in the .md.

## B599 mp-field-read (mod API 59): LANDED 59f10712a (lane 661ab55bf)
Multiplayer stage 1, owner request 2026-12-23. Read-only, no gate: `ffxu.state.leader` gains yaw, speed, gait,
motion, model and model_id; `ffxu.state.scene` gives battle/menu/cutscene/dialog/loading/no_player/free and `bits`
(the desktop Pose's state byte); event `scene_changed(bits, old_bits)`; `ffxu.field.actors()` (at most 64 rows, empty
outside a field room). Two Opus 5.6 high review rounds (stepped workflow `mp-field-read-review`): r1 2 majors + 7
minors (actors() gave battle-arena rows on the results page; loading also read SceneLoading, so the results page
toggled scene_changed), r2 pass with 4 minors. Merged lane/mp-net at ffa438175 (NetState 56 before SceneChanged 59;
the ulong trace mask kept). Batch 275 POSTLAND OK 952/939/0/13.
Follow-ups (minor, r2): (a) `docs/modding.md` near "room.id": room.id stays the OLD room for about 12 updates after
`loading` sets; fix the wording. (b) leader.speed keeps its last value while the game is held (Esc menu): document
it, or return 0 while paused (B605 presence already sends 0 while `ffxu.state.paused`). (c) one sentence naming the
three ways scene.bits differs from the desktop Pose's state byte (movie without player 36 vs 32; loading and menu
are wider). (d) THIRD-PARTY-NOTICES: name MetaTableModule.cs and TableIteratorsModule.cs for item 4, and add the B596
StringModule change as a fifth item.

## B595 mp-net (mod API 56): LANDED f186bec1c (lane c0af40b1b)
Multiplayer stage 1, owner request 2026-12-23. `ffxu.net`: one link to a multiplayer relay per mod (`net = true` in
mod.toml plus Settings > Mods > "Allow network mods", off by default; `--allow-network-mods` for one run), relay from
`--net-relay=URL` or the saved `UserSettings.NetworkRelay` (no default); the host owns the socket, TLS, framing, Hello,
token, Ping/Ack, resume, resend ring and Bye off the game's thread; event `net_state`. Our own RFC 6455 client
(Net/NetWebSocket.cs) over a socket the connection owns. Two Opus 5.6 high review rounds (stepped workflow
`mp-net-review`): r1 2 majors + 3 minors (a ws/wss peer that accepts TCP and then says nothing was never ended by the
dial limit or Drop; a bad `--net-relay` fell back silently to the saved relay), r2 pass. Batch 274 POSTLAND OK
917/904/0/13. Tests run against the real relay on loopback (`tools/tests/net_relay_tests.sh`).
Follow-ups (minor, r2): (a) `Net/NetSession.cs:248,363` with `ResumeBackoff[0] = 0` (:73): every finished resume
resets `_tries`, so a relay that accepts a resume and closes is dialled again at once (583 connections in 2 s on
loopback); reset only after the link has been up about 5 s. (b) `Net/NetSession.cs:178` vs `docs/modding.md:3247`:
an outage longer than the grace time ends in `closed`, not a new session; say so in the guide (the mod must connect
again) or go on with Fresh(). Routing notes: no NetworkRelay row in Options yet (the relay is set by flag or by hand).

## B596 mp-bytes (mod API 57): LANDED bd65c39e3 (lane d3a0f15a5)
Multiplayer stage 1, owner request 2026-12-23. `ffxu.bytes` (little-endian writer/reader, utf8/str16, deflate,
`inflate(s, max)`, fnv1a, hex), `ffxu.json` (strict, 64 KiB, 8 deep), `ffxu.clock.ms()`; `string.byte` gives 255
for byte 255 for every mod (vendored MoonSharp). Three Opus 5.6 high review rounds (stepped workflow
`mp-bytes-review`): r1 1 major + 7 minors (inflate rebuilt its tables for every empty block: about 4 s for one
message), r2 1 major + 2 minors (a hostile 36 KB stream took 5 ms; now refused after 0.9 ms), r3 pass. Batch 272
POSTLAND OK 602/601/0/1. Follow-ups (minor, r3): (a) `ModInflate.cs:51` can refuse a valid stream from an
unflushed zlib memLevel 1 encoder; the docs name only frequent flushing; (b) `ModJson.cs:128,283` about 1 in 10,000
random doubles reads one ulp off on another client (f32 and whole numbers up to 2^53 exact); (c)
`ModHost.Api57.cs:62` the u64 range error names 9007199254740990 as the limit, but 2^53 is accepted (text only).
`max` = 1 MiB does not fit a handler; the docs say to refuse long streams by length first.

## B594 wedding-train-fabric: LANDED 944732ee8 (lane 154c3b0bf)
Owner report hiku05 (build 285): the wedding train moved "like a jellyfish". Cause: its panels are separate drape
chains sharing skin with nothing holding them together (seams stretched +309-752 % walking), and an underdamped rest
spring overshot 1-6 times per stop. Fix (every drape chain; ragdolls get none of it): `ClothFabric.cs` seams join
panels sharing >= 3 skin vertices within 1.1x their bind gap (velocity kept only after physics, never on a cut,
clamped); drape damping >= 3x critical, rest pull x0.6 with gravity and outside push scaled alike; seamed panels lean
along their authored direction; side floor samples ignore ledges above the link's best floor. `--no-cloth-seams`
restores the old drapes. Seams <= +10.4 %, 0 overshoots, tip lag 0.23-0.29 units; census leg depth fell for every
seamed model (c121 0.536->0.205). Cost (x-boss, hidden) flat: cloth 0.120->0.121 ms. Lane Opus-high review "fix
first", all fixed; lead review: land with follow-ups (`.scratch/landed/wedding-train-fabric/REVIEW.md` once removed);
batch 271 POSTLAND OK 301/288/0/13. After the land (3ec0e0f45, REPORT only): sweep 7 15 27 PASS on x-left (3/3
exact, mean RGB 9.18/6.89/6.68 <= 12); x-left ABAB `--no-cloth-seams` -> default flat: pose/actors .516 -> .510 ms,
main 9.28/17.12 -> 9.00/14.80, GPU 4.29/4.90 -> 4.28/4.77, GC 4.5 -> 4.3 KB/f. Follow-ups: (b) tests that switch `SideLedgeLimit`, `DrapePullScalesGravity`,
`FabricAuthoredLean`; (c) slow-walk settle 0.6 -> 2.2 s, owner check 536; (d) B585 (a) deck bounce is another
cause, still [Ignore]d.

## B593 map-fog-strength: LANDED cb0417e0b (lane f9ecc2eea)
Owner report omeg00 (build 281): B539's fog left every unexplored corridor readable. Remastered unexplored ground now
gets a veil (`MapFogVeil` in MapCommon.hlsl, C# twin `MapFog.Veil`) whose tone sits 2-8 luma above the map backdrop
and depends only on world xz, so one rule hides the layout in every room at every angle; ink drops to 20% under it.
Census `MapSelfTest.FogLegibility` adds floor/off gap, edge ratio and silhouette (<= 10 luma over backdrop); today's
look failed all 4 rooms (silhouette 32-53), the veil passes (2.8-4.7). Half strength (.5) still failed, so no Options
row; `MapSettings.FogStrength` (default 1) and `--minimap-fog-strength=` stay for checks. Lead review: land with
follow-ups (`.scratch/landed/map-fog-strength/REVIEW.md`); batch 270 POSTLAND OK. Follow-ups: (a) main thread
+.26/+.25 ms mean in the two "redrawn every frame" stress phases (n=2, likely noise; rerun n>=5 if map cost comes
up); (b) owner check 535 asks whether unexplored ground is now too hard to tell from outside the room; (c) if no
Options row ever comes, the FogStrength field could become a constant.

## test-hold-resets: LANDED 6ff0b3a67 (lane c4c8f7e67)
B463 seam-2 follow-up, test-only. `RealDataIsolation.ResetRuntime()` now clears `MapLayers` UI overlay holds,
`MessageView` hidden message-window holds and (review) the `ClipOverrides` registry before and after every test, so a
test that fails between Hold and Release no longer hides later tests' overlays or windows. Full EditMode 6791/0/50
(lead and reviewer). glm54 medium review: land with follow-ups, 1 fix (ClipOverrides). Follow-ups: (a) after clearing
`HiddenWindowHolds`, re-sync live windows (`SyncOwnerHide`) so a live `Ui` never keeps a stale hidden plate
(unreachable in EditMode today); (b) reset `GameInput.HoldAll` and the four `GameInput` flags fixtures patch by hand
(`OwnModeKeys`, `OwnModeDrawn`, `HorizontalListNav`, `Turn`), and drop pending pause-key asks; (c) decide one by one
on `ClothModes`, `SoundtrackToggle`, `WalkModel`, `ModActions`, `AbilityPageActions`, `WalkFloor`, `RoomUnderFloor`,
and the three airship-map static hooks (review: `.scratch/landed/test-hold-resets/REVIEW.md`).

## B566 xleft-builds-2: LANDED 7e43578b5 (lane 9335e4881)
`FFXU_UNITY_HOST=x-left tools/unity.sh` fixed: a remote run waits for x-left's editor lock holding no local slot
(slots given back during any wait, a caller's handed-down slot never dropped); each remote run gets a private Xvfb
(`-displayfd`, stopped by PID) and `DisplayServer.cs` makes `OptionsPanel`'s construction-time `Screen` display
questions safe without a display; an editor crash or a missing/empty/unfinished results XML is one `FAIL:` line;
`FFXU_UNITY_REMOTE_TIMEOUT` (3600 s) ends only that run's editor by PID and frees the host lock (exit 124).
`tools/tests/and_tail_scan.py` guards the `[[ ]] && cmd` tail class in `unity.sh`/`release.sh`; a hung local editor
is found by its command line; trees above the project are synced. Lane by glm54; glm54 high review: land with
follow-ups, 6 fix commits (slot give-back + handed-down slot, queue keeps its turn, host-script traps from step one,
SIGPIPE on notes, FAIL for a no-crash failed editor, scan shapes, docs). 8 shell tests pass, local filter 115/115,
x-left filter 104/104 and `build linux64` exit 0. Batch 242.
Follow-ups (review: `.scratch/landed/xleft-builds-2/REVIEW.md`): (1) `tools/shared.sh:108` `_lock_drop_owner` and
(2) `tools/wt.sh:95` `other_run_folders` end in `[[ ]] && cmd` lists (run the scan over all of tools/ in a test);
(3) `drop_build_lock` writes a false `released` line for a slot inherited from the caller; (4) no remote form of
`FFXU_UNITY_EXIT_GRACE`: an editor hung after complete results holds the host lock to the time limit; (5) a filter
selecting no test (`total="0"`) exits 0; (6) no full remote EditMode run without a display yet; (7) x-left's zsh
login shell not simulated in the tests; (8) the sync sends untracked files under native/docs/tools; (9) an editor
exiting 75 reads as a lost race; (10) the host heredoc script is not `bash -n` checked in place; (11) long lines
in the two new shell tests.
Final-head x-left `build linux64` after the land: exit 0, 29:33 cold (REVIEW.md). Lead follow-up (12-20): run folders
on the boxes outlive their worktrees (`review-*`, `release-NNN`, extra names): 51 on x-left and 49 on x-boss (47 GB)
were removed by hand; `tools/clean.sh` should list `/data/shared/ffxu-runs/*` with no worktree and no process inside.

## B463b airship-map-design round 2: LANDED deae214b7 (lane 49fb432ba)
The airship's destination screen gets FFXU's own overlay over the game's 3D world map (room 382): **Glass** (the
default) and **Minimal** (owner pick 1, take A). Settings › Interface › "Airship map" picks The game's, Glass or
Minimal; V, the pad's top button or the chip switch looks with a cross-fade (`--airship-ui=<look>` pins and never
saves). The view hops and turns to the cursor's place, holds on a hover and flies in on a pick; the airship is
tagged; the last 5 places are recents (keys 1-5 or a click) kept in FFXU's `airship-ui.json`, never the game's save.
Code in `Runtime/AirshipMap/Look/` on the board seam; docs in `Runtime/AirshipMap/README.md` "Look/" and
`docs/dev-tools.md`. Lane by general-purpose (lane-airship-map-design-2); glm-5.4 high review (read-only): land with
follow-ups, 12 of 13 findings fixed in 7af639978, c948c43c0 and 1400334ac (UiOrderTests layer order, click mid-hop,
hover holds the view, hidden screen places no marks, CJK fallbacks, first-tick refusal, docs, leftovers removed,
SelfTestSteps, V keeps the pick, flight record only while the game asks). EditMode filter 334/334; ui8
`--selftest-airship-ui` PASS at 1080p and 1440p; board9 `--selftest-airship-ui-board` PASS both looks. Cost over
the bare map at 1440p: hidden +0.11-0.17 ms main, moving +0.74-0.84 ms main (measured before the hidden-screen fix).
Gallery http://x-boss:10435/ffxu/airship-map-3/index.html. Batch 241.
Follow-ups (review: `.scratch/landed/airship-map-design/REVIEW.md`): (1) the hop can turn far places or the airship
off screen (Besaid Falls under the bottom edge looking north; after a Mi'ihen pick the ship's tag hides at the top):
keep the marked places and the ship in view, or add edge arrows; (2) untested: the unpinned switch
(`AirshipMapChoice.Set`, `Changed`), "The game's" leaving the game's screen alone, `--airship-ui` never saving; no
allocation window (`Poses` is printed, not gated); (3) re-measure the cost after the hidden-screen fix.

## Late plants in rooms entered without cover (from B578)
The foliage reveal hold only works while the game covers the room (a fade or a load screen). A room the game shows at
once (genk09, Moonflow) draws its first frames before the foliage worker ends: 85 frames today, 91 with B578's
Native set; the same holds for any uncovered room with a long foliage build. Fix the class: hold the room's first
drawn frame (or fade plants in) until the foliage build ends, capped like the 2 s reveal timeout; census uncovered
room entries for frames drawn before plants.

## B589 hd-rikku-ragdoll: LANDED 76464bd9a (lane b9af21b13, review head 3d31a74bb, REVIEW bb62c6f81)
Owner (build 281, Calm Lands nagi00_a, HD Rikku KO'd at x2): blue ribbons stood stiff in a V; face pulled down from
the neck, hair where the skull was. Landed: skull rule in `RagdollPlan.Build` (the rig view's `Head` bone and every
bone under it are one ragdoll body; standard plans byte-for-byte unchanged, Classic views name no Head); ragdoll-only
`ClothChainDriver` per swapped HD node on its first ragdolled frame (B483 unmapped strips, outfit hair), standing
driver skipped while lying and resumed with `ContinueFromPose` on get-up. Review (Opus high): land with follow-ups,
3 fixes: KO close-ups from front/behind/above, never under the ground (78b05e731); close-up eye clamped near the head
bone (c107's skin box reaches 5 units over her head, 3d31a74bb); doc model names (27ea9b9ad). Census with
FFXU_HD_CENSUS_DIR 167/164/0/3; live x1 16/16 on 3d31a74bb, ragdolls 0.220 ms, cloth about +0.29 ms main; batch 267
236/230/0/6 (census skipped: no cache in the batch). Owner check 534.
Follow-ups: (a) HD Rikku "census c007: not curled" hit exactly 10.0 deg once in 7 runs (SkeletonNode_3, was <= 2.5
before): watch release self-tests; if it repeats retune that joint or the skull mass, never the threshold; (b)
`--rig-seam=identity` gives standard models a Head and so changes their plans (dev only; ignore the seam in
OptionsFor or accept); (c) unity.sh should forward FFXU_HD_CENSUS_DIR (and the cache be synced) so the census runs
on x-left and in land batches; (d) x4 not run live; (e) skull-carrying joint kinds differ (LimbMiddle on c102/c043/
c121, Trunk on x2_c001), limits not retuned for the heavier head; (f) `_replacementClothCount` counts undrawn actors
(log only).

## B590 spoils-model-blank: LANDED 2759c2be2 (lane 3ed62654c, review head 52213adb6) - owner fault still OPEN
Owner (build 281, Calm Lands nagi07, results after Abaddon): Rikku's Devastator tile was dark with a tiny speck.
Landed: tiles show a loading arc (`SpoilsModelStage.Loading`, class `br-spoil-loading`) until the model is drawn
once, `Failed` slots keep the old empty tile; staged skins get `forceMatrixRecalculationPerRender` +
`updateWhenOffscreen`, each skin's own flags given back on clear (review fix 0d1dd6457); framing bounds from
`BakeMesh` (once per staging, scratch mesh freed in Release); log lines `ffx spoils 3D: wNNN staged: ...` and a
`moved after staging` line on first draw (review fix f1358b369); framing census (`SpoilsFramingCensusTests`, 75
models, MinFill 0.35, lowest real 0.39; needs `FFXU_SPOILS_CENSUS_DIR`). Lane by Opus medium; review glm54 medium:
land with follow-ups. The lane's cause does not hold: the library already set `updateWhenOffscreen` on every skin,
and posed bounds equal rest bounds in all 20 skinned weapon models, so neither half changes a real model.
Devastator is w061 (w_name.bin record 0x03e), not w064 (Iron Grip). The owner's picture is the whole claw at about
0.22 scale, turned ~90 degrees, up-left: drawn where it was not framed. Not reproduced. Filter 99/98/0/1; batch 266
165/164/0/1. Owner check 533.
Follow-ups: (a) the owner's fault: the next report's `ffx spoils 3D:` lines decide it: `moved after staging` -> re-
frame at first draw; a sane `staged` line (w061: 1 part, 1 skinned, long side ~4.5) with a small claw -> the draw
side (tile UVs, viewport, driver skinning); (b) reproduce under the owner's conditions: real battle from the Calm
Lands field, x2, UI scale 85 %, HD models on, OpenGLCore, the owner's mods; (c) `tools/unity.sh` should forward
`FFXU_SPOILS_CENSUS_DIR` to x-left so the census runs; (d) give the first skin test an assertion it does not set
itself; (e) the arc can stay on a slot that is ready but never drawn (no time cap, by design).

## B585 wedding-train-floor: LANDED 790a0babe (lane 8842968f8, review head bb5199718)
Owner (hiku19, Yuna's wedding dress): the train flickered and clipped into the deck, its tail stood off the plating,
the back feathers twitched while she stood. One floor rule for every cloth chain over every floor: the walk mesh
plus the room's drawn upward triangles (`DrawnFloor`, `FloorTris`, built once per room off the main thread, grid
capped), highest triangle first, bind-pose skin radius per joint; parent guard; a draw-only skin lift taken off by
`ClothChainDriver.UnliftAll` at frame start. SmoothRestPush: a sprung chain's rest push grows at once and lets go
over 0.06 s (`--cloth-spray-push-old`); standing jolts over 0.2: x1 11 -> 0, x2 14 -> 1 and 8 -> 1. Rest carry:
joints after a lifted tip rise with it (`--cloth-rest-carry-old`). Cost (x-left ABAB) cloth +0.71 ms, main +0.19;
the round-1 +11 ms is gone. Lane by Opus high (3 rounds); review Opus high: land with follow-ups, fix bb5199718 (a
NaN rest push no longer sticks until the next cut; fail-first rule test, also pins rate independence). Filter
98/95/0/3; batch 265 164/161/0/3. Owner check 532.
Follow-ups: (a) the 0.05 deck bounce: `ATrainOnDeckPlatingOverADropDoesNotJump` stays [Ignore]d (LastBack
0.066/0.055/0.090 vs 0.05); find the joint that bounces, never loosen the limit; (b) u502: the train piece past the
console looks detached in both the lane and fixes-off clips (older than B585); retake with a camera that sees past
the console; (c) nested chains could over-lift by up to DrawLiftMax (low risk); (d) the spray twitch test
(`WeddingSpraysDoNotTwitchStandingStill`) passes with the old push forced on, so it guards nothing: add a test that
reproduces the one-tick capsule on/off from the hiku19 trace; (e) SmoothRestPush also eases B534 tails and sprung hair that collides with the body
(by design; note if a pull looks slow to let go).

## B588 showcase-clips tooling: LANDED 4b921db51 (review branch 018831382, lane head 145f0ff97)
Dev-only capture for the owner's announcement clips: `--selftest-showcase=` (q97/PNG frames, WAV, path camera, HUD
off), a lockstep clip clock (HoldPause + Step, updates 1,0,1,0 at 60 fps), route A audio (800 samples pulled per
frame), the pre-clip `--showcase-walk`. Class fix b9c995e61: since B524 (12-18) FieldLoopDriver.Idle zeroed every
stick each frame, so every stick-driven self-test travelled 0 units; the driver now clears only its own stick
(WalkModel wall devsave 67: 0.0 on all legs → 91/4.2/106.5/33.5). WarpWait.HoldsClear/GameRunning/UntilGameRunning
gate five walkers; a capped wait must fail its caller (source-scan test). Opus high review: land with follow-ups, fix
4a5400250 (GameRunning restarts its count when the update count drops after a load). EditMode 163/163; batch 263
198/198. Footage stays out of git (`/data/progress/ffxu/showcase/`, gallery `ffxu/showcase/`).
Delta LANDED 84f0c8c09 (lane 272c708e0; lead review: land with follow-ups, nit fixed c884dc79a): walks and held
sticks let go 25 units short of an exit they approach (MapExit.KeepClear, shared with FieldLoopPlanner.ExitMargin);
a failed clip names its cause (short / late steps / off pace / audio). Batch 264 229/231 (2 skip).
Follow-ups: (a) exit guard proven live (s07d devsave 47: "stick let go at frame 136, 24.7 units from an exit (started 89.9
away)");
(b) PullFrames sleeps 1 ms on the main thread per refused pull, fine offline only; (c) HideOverlays allocates a
closure every 16th frame in a showcase run; (d) note the scan test's `held`/`capped` next-line rule in WarpWait's
docs; (e) s11g's green diamond is not HUD: an underwater flora drifting mote (FloraUnderwater kind 3, MoteMesh)
a few units from the battle camera draws large, flat and untextured; FloraNearKeep only dithers at the near plane.
Look fix to schedule: fade motes within ~10 units of the camera (all underwater rooms and battles, not one shot).
Final LANDED def49552d (lane f4ee18336, ready 8812c315a; lead delta review of 2d576f3ac: land with follow-ups): auto
orbit, --showcase-zoom, pace holds owed per frame, boosters, turn ring and BoosterView hidden in clips, a drawn pointer.
26 of 35 shots published (01-20, 22 r2, 23, 26, 31, 32, 35; 2560x1440 or 3440x1440, 60 fps, with audio) in gallery
`ffxu/showcase/`; masters stay out of git. Dropped: 25 (lead), 27, 33. Not shot: 21, 24, 28-30, 34. Batch 268 122/122.
Follow-ups: (f) a `choose=<entry id>` clip action: in lockstep a key= action is held ~0.32 s real time, past the
launcher's 0.233 s menu repeat, and the clip's wheel does not scroll that list, so shot 27 never reached Room graph;
(g) a glide or drag with no earlier mouse= action starts the pointer at its target and does not move; (h)
HideTurnRing/ShowcaseHide are statics: a clip that dies without Finish/OnDestroy leaves them set (self-test only);
(i) mtgz01 (Gagazet): the field-particle snow (yiCallFieldParticle -> pppDrawShapeCameraDisPos) gave a ~500 ms worst
frame gap in updates 181-190 of a lockstep clip; check whether it costs frame time in normal play; a near rock spire
also blacks out the right third at orbit yaw 88-95; (j) the audio gate (240 ms between pulls) fails every take while
a Unity build runs on x-left; (k) realtime capture cannot hold 60 fps at any size on x-left (1080p 32.3 fps), so
FSR 3 movie shot 34 needs an external recorder; (l) incident: a chained wait on wrapper PIDs ran two takes at once
(killed by exact PID; wait on the player's own PID).

## B576 battle-leftovers: LANDED b6dd94c72 (lane 33d4197da)
Report audit items (mtgz08, lmyt01_a). (1) Sanctuary Keeper: aeon i stood at kind-4 place i-8, and Keeper (stage 68)
has 7 places, so the Sisters (battlers 15-17) stood at the origin, 1636 away, and Yuna's exit walk never arrived.
`aeon_place.rs` wraps the index for every stage (`--no-aeon-place` turns it off). (2) Shiva at Remiem: not
reproduced; the flicker census found camera cuts and the sash only, nothing drawn changed. Self-test `--pose-summon
[--pose-summon-aeon=N] [--pose-summon-exit=dismiss|fight|win]`: fails at once when an aeon body (the ten models
s001-s004, s006-s011) stands >400 away; the confirmed list row's id names the battlers; gone = no body drawn for 60
updates, then Yuna must be home. Lane by Opus high; Opus high review: do not land (3 self-test findings, fixed
102ba3630); glm54 high re-review: land with follow-ups, 3 rules made general with fail-first tests (7cb63eddb,
9fafb58e1, e04cdcc00). Live x-left: Sisters dismiss/fight/win and Ifrit PASS, `--no-aeon-place` FAILs as wanted.
EditMode 166/166. Batch 254. Owner check 523.
Follow-ups (REVIEW in the ticket log): (a) wrap kinds 4 and 7 at read time in `MsBtlGetPos`, so a later group change
(stat 0x1c) to one with fewer spots cannot read past the table; (b) run `--pose-summon --pose-summon-exit=dismiss`
for the other eight aeons (only the Sisters and Ifrit ran); (c) the row-id rule has not run live, nor on a save that
lacks an aeon.

## B579 sin-forced-paths: LANDED 7e1f629c9 (lane 4ed6fe6f2)
Report audit item (sins02 one-way drops). A native reader (`forced_paths.rs`, `ffxu_forced_lines`) reads each event
line's crossing entries; a line is one-way when every unconditional carry of the player's worker lands within 100
units on another floor, and its trigger stays on (`TriggerSetActive`, `EnableTrigger`/`DisableTrigger`, other
workers' `WorkerTriggerSetActive` are read). The minimap and room map draw a cornflower dart, a discovery marker under
the fog, legend "One way". Census: 329 rooms, 140 lines, 5 decided (all drops: Sin `sins0200` 17-20, Omega Ruins
`omeg0000` 42). Lane by glm54; glm54 high review: land with follow-ups, 3 fixes (one-shot and switched lines were
arrows 12 -> 5, f4ed93def; worker index panic 7e8cc5bbe; code after a jump read as the entry's path 736ae34a3).
Native 19/0, EditMode 233/232/0/1, fail-first for each rule. Batch 254. Owner check 524.
Follow-ups: (a) the reader leaves undecided a computed worker argument of `WorkerTriggerSetActive`, the undocumented
native 0x307 (omeg0000 worker 42), and any conditional request even when every visit meets it (43 lines); (b) verdicts
are static: a condition on a later crossing or a map change after the first carry is not followed; (c) the corner
minimap showed no dart in Sin or Omega Ruins in the shots (too small or out of view); (d) `--map-fog-check` fails on
devsave 109 on ffxu-dev too (the save starts 99.2% revealed): pick another room for that check.

## B573 walk-model-minigames: LANDED 32f4db0f8 (lane 7bff9a38a)
Report audit items (sins05 walker flips, room walk-ins). `WalkModel.Decide` reads the leader, not a mini-game: Tidus
is drawn as the choice only while the gate says the story has the leader (a cut or lasting fade without control),
in battle and blitzball events, and in the Jecht Shot's drop (raw-pad state held by `Gate.RawPad`, so a transient
state cannot flicker). `WalkModel.LeaderTrack` carries the leader by id through a room walk-in (<=90 ticks, within 4 s
of control, never after a battle). Lane by Opus high; glm54 high review round 1: fix first (7 findings, fixed by the
lane); lead review: land with follow-ups, 4 fixes. Live x-left: sins05 Rikku/HD Auron 0 flips, nagi00 dismounted
Rikku 0 Tidus frames, warp 327 -> 204 0 flips; sweep 3/3. Batch 254. Owner check 525.
Follow-ups: (a) riding as the choice: the mount makes the leader f051 with the rider built in; needs the seat bone,
the rider sub-mesh hidden and a sitting pose (one Opus lane, about a day); (b) the Jecht Shot, the Sin chase (385)
and Home's escape not run live (no developer save); (c) a real room-changing scene across the walk-in not run live;
(d) after a save load the story's Tidus is drawn until the player is flagged; (e) room 223 shows a second Rikku-like
figure, likely the game's own Rikku; (f) mutation H (`review-h.sh`, x-left after the land): 109 run, 106 passed, 1 failed (only
`TheJechtShotDropIsReadByTheUpdateTakingStep`, as predicted), 2 skipped: the update-taking Step is covered.

## B584 sins06-auron-pyreflies: LANDED b38fa9d8a + review doc 7c4dcc9e4 (lane 7fac5b951, review head 33f9282cd)
Owner report 2026-12-21 13:30 (sins06): no pyreflies around Auron in the Dream's End close-up. Cause: the 8
`sins06-fp23` flies circle Auron's root, which the close-up camera keeps 12-16 units behind his framed body, so every
fly was off the picture (x −650..−3100 px); the game's own placement, and Classic draws none either. B581's near cap
and fade were not the cause. Fix, generic: close-up keepers in FieldPyreflies (Remastered, cutscenes only): when no
field fly is on the picture and a drawn person fills half the picture's height with a swarm gathered round them, up
to 6 small dim keepers copy the tracked flies' motion, shrunk into the framed body's box, using spare capacity only.
Lane by Opus high; review Opus high: land with follow-ups, 2 fixes (keepers sat on Auron's face: anchor at the box's
middle and none nearer the camera; a room-wide ambient swarm claimed every cutscene close-up: `GatherReach` 1× the
person's height), both fail-first. Filter 165/165 on x-left; sweep 3/3; B581 kill-burst GPU +1.16 → +0.69 ms, GC 0.
Batch 262. Owner check 531.
Follow-ups: (a) live check on a build with the fixes (developer saves only): sins07 Auron's farewell first, then
sins05-07, lmyt01, kino07, znkd05/06/07/10, dome00/01/03-06, ikai01/06/08, bvyt00/05/13, azit04, maca04 — keepers
only where a swarm is gathered round one person; (b) a live still of sins06 at frame 2268 on the fixed head (warp
only after sins09's room load is released: the review's probe warped too early and stayed in sins09); (c) the lane
REPORT's "ambient rooms never fire the gate" was wrong before 0d27c4f93; true now by `GatherReach`.

## B587 airship-game-menu-mouse: LANDED 0e468d3c0 (lane 92244f732, code 3109b50d0)
The game's own airship top menu (map 382, hiku21: List / Input / Search) takes the mouse: hover walks the script's
cursor (v7) with the game's Up/Down taps (only the first step sounds, B476); left click is a pending pick confirmed
with the game's Confirm (0x1c) once the cursor reads that row (1.5 s limit, cleared on every leave path); right
click and mouse Back are the game's Cancel (0x2d), also on the game's sub-screens. One shared rule,
`PcMenuRouting.MouseBackPressed`, for every mouse-driven FFXU menu (battle menus, click-to-move, AirshipMapView,
MessageView); screens that use the right button themselves are exempt (`RightButtonClaimed`: MapView,
RoomGraphView, plugin window under the pointer, Sphere Grid). Left/right presses are withheld from the game while
the top menu is up. "Right Click: Back" hint (HintLine badge, Classic style of its own). Yields to higher panels via
B586's `PointerOverHigherPanel`. Native read `ffxu_completion_navmap_cursor`. Lane by Opus medium; review Opus
high: land with follow-ups, 3 fixes (MessageView doc line over 120 characters, a resting pointer walked the cursor
when the menu opened, live check now runs through `SelfTestSteps.Start`). Filter 338/337/0/1 on x-left; live
x-left both looks PASS. Batch 261. Owner check 530.
Follow-ups: (a) run the live check (`--selftest-airship-lang --devsave=108 --airship-top-mouse`) once under the
stepper; (b) the hint is English only, like every FFXU hint, until hints get a table; (c) native Besaid devsave
flake `headless_real_clock_and_besaid_devsave` still there (B468); (d) `xleft.sh clean --all` deletes the lane's
evidence/ folder too: B587 lost its evidence and restored it from its own copy; make clean keep evidence/ or warn.

## B586 airship-glass-mouse: LANDED ba5f24fae (lane e634b0bd0, code c2f4326aa)
Airship destination screen (Glass and Minimal): the wheel scrolls the list's top row, never the selection, and the
row under the pointer is highlighted; hover on rows or map marks highlights and raises the name tag; the game's SE 1
cursor sound, decoded once off the main thread, gated to one per row change (0.045 s minimum); AirshipUiLabelPlanner
shows every label that fits and rotates crowded ones every 4.5 s; one shared PanelSortOrder list for every runtime
PanelSettings site (AirshipScreen 4 < ModPanels 5 < GameUi 10 < HUD 40+), mouse input yields to any higher panel;
marks with halo, ring and diamond; idle orbit at 50% while Glass/Minimal is open. Lane by agy Gemini 4 Neon; review
agy Gemini 4 Neon: land, 3 fixes (orbit counter-yaw eased back to 0 on close, zero-alloc external covers + hidden
toast hosts/off-screen bug report, label fade reversal + mid-swap overlap + non-finite guards). Filter 250/250. Batch
260 post-land on x-left 266/266. Owner check 529.
Follow-ups: (a) MovieFrameGenSelfTest and F11MovieFillSelfTest still set sortingOrder = 10 by hand (self-tests only;
move to PanelSortOrder.GameUi).

## B578 moonflow-flora: LANDED df6d1761d (lane a9013a327, code d4464839e + merge bd0a80163)
Moonflow region set (every genk room, Remastered; Classic draws none): the room is classed Field, so the generic ferns
and generated bushes are gone; the room's own repeated small plants are re-instanced (water lilies, blossoms and reeds
onto still water, bank tufts draped on their banks, never across a step). A still-water sway profile for every room
with level water (stiffness >= 0.82, 0.35 of the amplitude). Moonflow skips the scene classifier and builds its copies
on a side worker (SideWork). Lane by Opus high; reviews: Opus high (3 fixes), Opus medium re-review (sunken-pad depth),
Opus medium r4 (2 fixes). Filter 322/322 after the B549 merge, sweep 3/3, x-left genk01 + mcfr00 pictures. Batch 258.
Owner check 528.
Follow-ups (REVIEW + REVIEW-r4 in the ticket log): (a) reed depth: standing water donors copied at their donor's
absolute foot depth (review 4); (b) OnWater ignores ground between the water level and level+1.5 (review 5);
(c) copies drawn through FloraDrawPass ignore the foliage distance and fade (review 6); (d) Moonflow ApplyData shares
asset step 8's timing tag (review 7); (e) r4-1: Moonflow rooms no longer rebuild flora when a hidden rock/soil part
appears later (no census room does; add a bank-ground test at RawRelevant if one does); (f) r4-3: editor WorkerBytes
misses the side worker's allocations; (g) late plants in heavy genk rooms under any look: genk09 is entered without
cover (no hold, ~85 frames), genk01/genk15 workers run past the 2.0 s cover on a busy box.

## B549 macalania-forest: LANDED 6a7e08b26 (lane 3add174c1, code 2177c7388)
Macalania Woods (mcfr rooms only, Remastered; Classic draws none): up to 30 copies per room of the room's own crystal
plant meshes at trunk bases, root joins and path edges (off the walk mesh, thinned within 5 m of the camera); an
additive light overlay on copies of the ground, root and bark meshes ("richer, not brighter"); bark grain near the
floor. `--crystal-look=` keeps the older looks. C# on a worker thread plus a URP pass. Lane by Opus high; Opus high
review: land with follow-ups, 3 fixes (overlay never NaN and leaves alpha, copy prepass thins as its colour does,
sources take the material's UV set). EditMode `FloraForest|ShadowRule` 63/63, sweep 3/3 exact, mcyt00/02-06 and maca03
build no forest; cost on a quiet x-left +0.05-0.17 ms main / +0.18-0.23 ms GPU (today's look +0.02-0.17 / +0.17-0.22).
Batch 256. Owner check 527.
Follow-ups (REVIEW in the ticket log): (a) the overlay is `Cull Off`, so it can tint the back of single-sided roots and
bark the game does not draw: cull by the source material; (b) mcyt07 not censused (no jump); (c) plant materials with
`FFX_UV_MORPH`/`FFX_COLOUR_MORPH` would draw unmorphed copies (none today); (d) `Plants` counts copies that may never
draw; (e) normals use `MultiplyVector`, not the inverse transpose, and mirrored parts are not flipped (exact for today's
uniform scale); (f) the asset-step-8 mesh build spike (up to ~25k overlay tris) was not measured; (g) nothing tests
ApplyData, Clear or Dispose, and the shader test is string matching only.

## B580 endgame-battle-ui: LANDED 62eda428d (lane 5802d9840, reviewed head 900a1bcfe)
Owner reports from build 270 (sins06/sins07). Boss-bar diamonds get anti-aliased coverage rings at every UI scale;
a part chip's kill number is the HP that part had (the blow's amount was the boss's number, which also caused the grey
ghost); the FINAL FORM watermark blur is 80% of before; a bundled mod "no-auto-life" (off by default, needs Allow cheat
mods) clears the script's eternal Auto-Life grant on allies while Yu Yevon lives, through `ffxu.cheats
.clear_eternal_autolife()` (API 54). Lane by glm54; glm54 high review: land with follow-ups, 6 fixes (the review's own
41a93a77c stopped every AA outline drawing; 900a1bcfe put the stroke rings back in order and added
`EveryTriangleFacesTheWayTheFillDoes`, red on 97ea8b63a). Filter 688/687/0/1, live x-left 1080p/4K with `--mods`.
Batch 255. Owner check 526.
Follow-ups (REVIEW in the ticket log): (a) Yu Yevon's join effect (magic 582 drawn as a dark screen with one glow when
both pagodas are dead) not reproduced in ten runs; (b) part-chip plates use hard primitives: switch `DrawInkPlate`/
`DrawLightPlate` to `AddAaConvexPoly`/`AddAaPolyOutline` with a look of their own; (c) no EditMode test draws the mod
HUD: a small software rasteriser over the canvas mesh would catch outline losses in general; (d) the gems' bottom tips
tint one pixel of the seat's rim; (e) the miter clamp thins rings at corners sharper than 39 degrees (a bevel keeps the
width); (f) a grant cleared mid-battle is not restored when the row is turned off; (g) docs/dev-tools.md: say that
`--battle=F,G,N` starts nothing in a plain run, that automated runs load no mods without `--mods`, and that shared
x-left runs wait silently behind exclusive ones; (h) x-left's editor host lock is not first-in-first-out (one job
waited 3 h 09 min behind twenty later ones); (i) drop `MitersStayWithinShapeBoxPlusHalfPixel` (passed on broken code).

## B581 endgame-pyreflies: LANDED 65f3e16bc (lane 11e0ae73e)
Owner reports 2026-12-20 (sins06). (1) Count: a held or cutscene death keeps its slot's last body sample
(`KeepBody`/`TakeKeptBody`), so Braska's Final Aeon's real kill goes 12 -> 139; the cap a death is 200 (was 64) by
radius (`CountForRadius`: 12 to r 10, +4 a unit, 200 at r >= 57), 400 on screen in all; census 33/33 boss battles,
the 24 bodies with r >= 23 rise to 71-200, none fall. (2) Near camera: each ribbon held to 80 px half-width (flash 160)
on a 540-line screen, light dimmed by the same ratio and faded to 0 at the near plane (`NearCap`/`NearFade` shared by
jobs and managed). Cost at 200 flies +1.16 ms GPU (x-left), main and render thread flat. Lane by Opus high; Opus high
review: land with follow-ups, 1 fix (census self-test steps under `SelfTestSteps.Start`, 9454d8a05); EditMode 117/117,
caps and near rule reverted 15/86 fail. Batch 253. Owner check 522.
Follow-ups (review: `.scratch/landed/endgame-pyreflies/REVIEW.md` or the ticket log): (a) a before/after clip of the
sins06 close-up itself: the lane's near stills did not reproduce the owner's wash, so the fix is shown by rule only;
(b) retake the BFA kill clip a few frames before the game's death fade (both sides black now); (c) `MakeRoom` can end
an overlapping burst before it was ever drawn (Sin's fins, Omnis): prefer ending drawn bursts; (d) the 400-fly GPU cost
(~2.3 ms) is estimated from 200, not measured.

## B575 audit-small-fixes: LANDED 63979d727 (lane 676936170)
Report audit (2026-12-20) items. (1) Hint rows: the shared `KeyRunLabel` rule now breaks a label as wide as its text
inside the room its parent leaves it, and keeps the broken lines while the room stays (Arena footer was squeezed to
two letters a line). (2) "|||" is the game's Roman III (US text bytes), no change. (3) Smarter Autobattle: new `flee`
action (the game's Flee, else a Smoke Bomb; no cheat) and default-profile rules `urn_flee` / `urn_hold` for Magic Urn
battles with `magic-urn-helper` off; `ffxu.mods.enabled(id)` is mod API 55 (B580 brings 54). (4) Airship music not
solved, no cause found. Lane by glm54; glm54 medium review: land with follow-ups, 6 fixes (weak parent watch
d18112d71, never-breaking labels kept c729a238b, padded column frame 953ec5d35, census rewritten to really measure
squeezing 62dbc1422, mod ids over 64 chars answered at parse d4cef8fca, API number in the report 55c220a60).
EditMode 623/621/1 fail/1 skip (the 100 ms mod-load budget under load; class rerun clean). Batch 252. Owner check 521.
Follow-ups (review: `.scratch/landed/audit-small-fixes/REVIEW.md` or the ticket log): (a) item 4 airship music: a
bus dump in a plain run on the bridge (map 194) and the deck; (b) when B580 lands, keep both API 54 and 55;
(c) an EditMode GC check on a VisualElement must dispose its panel; (d) no IL2CPP build was made of the new
`ParentWatch` (weak references only, by the rule IL2CPP-safe).

## B582 cutscene-speed-hang: LANDED cb4393416 (lane 37cf51fce)
Owner report: cutscenes at ×2/×3 hung on a silent wait after each voiced line. The voice-end hold (B294/B307) is
gone from `msg_skip.rs`: a voiced line at ×N is now up 1/N of its ×1 time and ends with its voice; the per-page
Confirm lock for long unvoiced boxes stays; B380's exclusions now only decide what `ffxu_message_voice_x1_ms`
reports (cap renamed `VOICE_X1_CAP_MS`). Lane by Opus; glm54 high review: land with follow-ups, 2 fixes (page tests
+ rename 41b920633, self-test clip wait 119b6aca9). native 1149/0/4, clippy clean, EditMode 382/382. Batch 251
POSTLAND OK. Owner check 520; checks 273 and 283 (1) corrected. Follow-ups: (a) room load about 4.5 s at every
speed; (b) `IWK_us.webm` refuses catch-up and draws at 5-25 fps on x-left; (c) the 40 s watchdog line from
upstream's `check_hang` while a report pauses the player; (d) whether any voiced box has `{01}` pages (the game's
script closes those); (e) `TrackVoiceLinger` would FAIL a scene whose script keeps a voiced box up on purpose (dev
self-test only); (f) `--skip-wav` allocates its capture buffer on the main thread (dev self-test only).

## B577 cloth-round: LANDED 431f7bce2 (lane 9e73d868b)
Report-audit cloth round: wedding train edge in maca01 (floor cut, hem rests on the floor under it), Bevelle feathers
clear of the arms, ragdoll scarf speed cap (40/s against its origin joint, only while ragdolled) and sleep, Rikku's
braids released below the skull (`SkullLowDepth` 0.25), c121 hem lever (0.971 → 0.536, ceiling 0.55). Lane by
Opus; Opus high review: land with follow-ups, fix 9144bd30a (speed-cap test now fails without the cap). Real
fail-first against ffxu-dev rules 346/336/10; HEAD 346/346. Batch 251 POSTLAND OK. Owner check 519. Follow-ups:
(a) Lulu (c006) legs walk 0.959 against its 0.96 ceiling (was 0.888): find which of bend cap, arm clear or skull
rule moved it and win the margin back; (b) c121 back panel between both shins; (c) maca01 frames 314-315: part of
the train draws darker (under-floor depth pass or shading?); (d) `tools/unity.sh` `remote_env` should forward
`FFXU_HD_CENSUS_DIR` (census tests skip silently on x-left); (e) cost: paired interleaved runs before quoting the
main-thread drop, quote `pose/actors_total` for cloth; (f) walk self-test leader never moves; hiku02 hem; (g)
process: run fail-first against the base branch's rules.

## B583 bsyt06-fayth-model: LANDED a68239613 (lane 07d591c99, report only)
Owner report (bsyt06, tan wedges beside the fayth relief). Not ours: the wedges are tips of the game's own relief
(room mesh 0) standing in front of the `bsyt06-fp3` rock layer (texture 14848_19, flags 0x9, LessEqual, no depth write),
the same in both looks; our fp3 draw state matches the game's flags, and B552's overlay pull already hides most of
it. No code change; REPORT only (987baf03b). Lane by Opus; lead review: land. Batch 250 POSTLAND OK. Follow-up: a
per-room hide only if the owner asks for it (pushing the overlay pull further would change every LessEqual overlay).

## B574 release-package: LANDED b0c5ef5cf (lane c19197c60)
Owner request: one file per platform for the first public pre-release. A Rust self-extracting launcher
(native/ffxu-launcher: checked trailer, SHA-256 before the done marker, `.tmp-*` then rename, one cache lock, prune
keeps 2), tools/package.sh (players from HEAD, refuses a dirty tree or stale plug-in, census for game files and local
paths, prints the `gh release create` line, never runs it), portable Linux plug-in (GLIBC check) and static-CRT
Windows DLL. Lane by Opus high; Opus high review: land with follow-ups, 6 fixes (build paths remapped out of every
binary: `--remap-path-prefix`, C# `-pathmap` for release builds; dirty-tree refusal; `--no-build` plug-in rev check;
README.txt uploaded; notes gain uninstall/licences/trademark; clippy). Batch 248 POSTLAND OK. Follow-ups: (1)
per-crate licence notice for the plug-in's Rust crates (cargo-about) by 0.2.0; (2) launcher: refuse Windows reserved
names, require an absolute `FFXU_LAUNCHER_CACHE`, Windows job object so the player dies with the launcher, prune never
removes a build another launcher runs; (3) census: hash files over 64 MB and look inside Unity bundles. Owner checks
516-517.

## B572 airship-map-fixes: LANDED 0c0f101f0 (lane be9fd1504)
Owner reports: Completionist "Nothing left in this region" for Sin and stale against the new airship selector, keys
leaking from the bug report box, the game's route marks under our looks, the course off screen. The list wraps with a
beat; the game's route marks are held hidden by model under Glass/Minimal (`GameModelHolds`); the course clips at the
screen edge with an arrow and name; one key gate in `FfxuKeys` that every screen reader and the shared `GameInput`
helpers ask while a text field has focus; navmap() reports our selector (`AirshipMapSelection`, cleared on close); the
Completionist maps the game's arena areas to regions and lists unread names. Lane by glm54; glm54 high review: land
with follow-ups, fixes 5a4117767 (the gate in GameInput's shared helpers, FfxuKeys one-argument Pressed/Held, airship
mouse, battle menu mouse-back) + 3a173ce05 (clip test at 4:3 and 21:9). Batch 247 POSTLAND OK 1738/1735/0/3. Follow-ups:
(1) battle menu body pick under the bug report box (InputSystem.onEvent, older); (2) AirshipMapView keeps its own
Esc/Enter/C list; (3) Completionist says "Nothing left in this region." while the arena list is unread (should say
captures not counted yet); (4) at 4:3 with both course ends off screen only the first stretch draws; (5)
PcMenuRouting.MouseBack reads the mouse raw. Owner check 518.

## B571 hd-menu-figure-poses: LANDED c61870c1c (lane 5d8114b5b)
B570 follow-ups (1) and (2). Menu figures never show the field-only HD Auron (c103): the party picker and formation
keep c003 (`ResolveMenuModel` battleHd:false), reserve portraits follow the battle rule (only c102/c107), and the
loading showcase stages c001-c007 from `PartyModelCache`; checked on x-boss (devsaves 82/52, Remastered, HD field
models on). So no runtime change and no shared helper; a tripwire test instead,
`ModelDetailTests.MenuFiguresNeverShowTheFieldOnlyHdModel` (every party model, classic/HD/X-2 Yuna). New HD census
cache `.scratch/landed/hd-census-cache/chr/` (rig map format 3, x2 models; old cache kept): census + lane classes
428/427/1/0. Lane by Opus; Opus medium review in the lane: land with follow-ups, fix e1eb3d53f (guard loops over every
party model, not only c003). Batch 246 POSTLAND OK 94/87/0/7. Follow-up: (1) cloth lane:
`ClothChainCensusTests.OutfitChainsKeepTheCrownTheLegsAndTheirSideCensus` fails with the new cache, c121 dress walks
0.959 of a leg radius into the leg on c001/c002 (limit 0.25); pre-existing (B534 follow-up 1). Use
`FFXU_HD_CENSUS_DIR=.scratch/landed/hd-census-cache/chr` for census runs from now on.

## B570 hd-auron-arm: LANDED 4508b62c8 (lane a94683045)
B568 follow-up (1): under the leader's motion HD Auron (c103) rested in the battle idle, so his hand hung open below
the coat. `ModelRetarget` now records which pose set the HD mesh skins (computed from the low model's per-set bones
and the high skin, no character IDs; c003→c103 battle=False field=True, fixed=Field; other HD members none), and
`WalkModel.TryOwnRest(set)` / `WalkerPoseSet` / `WalkerClips` rest a field-only HD model in its member's field stand
(0x1064). Standard c003 unchanged (≤0.18% px). The brief's premise was wrong: the tucked hand was already mapped;
the 35 unmatched skinned bones are face bones (pinned by a test). Lane by Opus; Opus high review: land with
follow-ups, fix d97c084fc (an unreadable mod skin no longer caches a null bone match; FixedSet only for the member's
own HD model, not outfits). Lane: filtered 237/0/27, full EditMode 6966: 6913/0/53. Review filtered 264/237/0/27.
Batch 245 POSTLAND OK 311/284/0/27. Follow-ups (review: `.scratch/landed/hd-auron-arm/REVIEW.md`): (1) re-export the
hd-sleeves census cache (x2 models, rig map format 3): 5 env-only census failures are stale-cache; (2) menu figures
(party picker, reserve portrait, loading showcase, B511/B542 `MenuFigure.PoseOf`, `PartyPickerStage.ResolveIdleModel`)
should use the same pose-set rule: HD c103 likely gets the c003 battle idle there; check with one party-picker
picture first; (3) nit: the census test hard-codes c001-c008, extend when outfits get pose sets.

## B568 walk-model-auron: LANDED bae6e3176 (lane a92ced121)
Owner reports (build 246, nagi05, Remastered ×4): Auron's arm raced through an animation on the walking model, it
ended up in two places, both hands looked wrong, and Kimahri's tail stuck out straight. Causes (all members): the
walker's own stand was stretched over the leader's shorter stand, so a long idle ran several times too fast (now
`WalkModel.OwnClipTime` plays it on game time at its own rate); the arm pair took the leader's hidden parts
(`WalkModel.WalkerHiddenParts` now hides by the pose set being played, through B542's `HiddenParts.ForPose`);
fingers, the tucked arm and tails have no bones in the canonical rig and stayed at bind rest (they now take the
member's own battle idle, `TryOwnRest` / `RetargetClipPose.PoseOwnBones`, through the c10N rest offsets on HD);
`ClothChainSpec.RestFromPose` lets a tail spring toward its posed rotation. Lane by Opus; Opus high review: land with
follow-ups, 2 fixes (ea33e6897 parts follow the source actually posed this frame, so the tucked hand no longer shows
at the hip on clip-loading frames; d597858cd the own-stand clock test really steps ×1/×2/×4 and pause). Lane:
filtered EditMode 351/0/28, full 6900/0/50, sweep 7 15 27 3/3 exact, x-boss before/after contact sheet (std Auron ×1/×4,
HD ×1, Kimahri std ×1/×4, HD ×4). Review filtered 425/397/0/28. Batch 244 POSTLAND OK 441/413/0/28. First in build 269.
Follow-ups (review: `.scratch/landed/walk-model-auron/REVIEW.md`): (1) HD Auron (c103) has only the in-coat arm mesh
and its tucked hand bones are unmapped, so the hand still hangs: B570 hd-auron-arm (running); (2)
`TheWalkersOwnBonesRestOnItsOwnBattleIdle` is a mapping check, wants a behaviour test (folded into B570); (3) B534
follow-up (d), Kimahri's sub 3 inside his body, was not reproduced (deep max 0.00 std, 0.03-0.13 HD).

## B569 screen-keys-vs-mods: LANDED b35db2437 (lane 7bc32005e)
Owner report (build 246, nagi05): "[T] key doesn't work for grid stats": Smarter Autobattle took T as its pause key
(P is the free camera's) and the Sphere Grid gave T up. Class fix: `FfxuKeys.ScreenKeys` lists FFXU's screen-local keys
(32 after review), held under any bindings, so `ModConflict` refuses a mod bind of any of them and names the screen.
The grid acts on T/G and shows "[T]"/"[G]" only while the key is its own. Smarter Autobattle's pause choices are now
P, Y, L, Numpad0 (it gets Y; Step gets L) and its panel names the key it got. Lane by glm54; glm54 medium review: land
with follow-ups, 7 fix commits (4378c8514 18→32 keys, afbf25ae3 log names every refused key + Step 4th choice,
542d673ad self-tests check the class, cc9dc601a T pressed in EditMode, docs). EditMode 709/708/0/1; fail-first with
the fixes reverted 9 failed; live x-left stats + pausekey PASS. Batch 243 POSTLAND OK 725/724/0/1.
Follow-ups (review: `.scratch/landed/screen-keys-vs-mods/REVIEW.md`): (1) Settings › Controls cannot rebind a mod's
key (read-only rows); a refused saved key is left unbound with a log line until the mod's settings.toml is edited:
design a rebind there; (2) bind_key detects its own key by refusal text (cosmetic); (3) the lane's CapturePng
extension; (4) `FfxuKeys.HeldOutsideScreens` reads saved bindings only while dispatch follows `--bind=`, so with
`--bind=free-camera:T` the grid and the free camera both read T (developer tool only).

## B564 autorun-item-stop: LANDED 90b2c2819 (lane 0d3a5751a)
Auto-run Until gets a third condition, **Item count**: an item row (name ×held), −/+ and a typed goal, a search line
and a picker of every named item (held first); the choice saves in the mod's settings. The run stops on `mix_changed`
when the count reaches the goal (never per frame); the toast names the item and count. Mod API 53 adds
`ffxu.mix.item_names()` (the sorted item table in one host call; 112 single-name calls broke the 4 ms budget live);
API pins moved to 53. Lane by glm54; glm54 medium review: land with follow-ups, 3 fixes (9af928b37 tests incl. the
host's per-tick 0 B path, 8c4e2d03f self-test under SelfTestSteps, b196cabd0 docs). EditMode filter 603/0/1;
live `--selftest-auto-run-until=item` on devsave 64 PASS ("Stopped: Ability Sphere ×35"). Batch 240.
Follow-ups (review: `.scratch/landed/autorun-item-stop/REVIEW.md`): (1) a key typed over a mod window mid-run ends
the run as "player took over" (withholding window `on_key` keys touches B332's input rules); (2) the picker's first
draw is 3.58 MB in one frame, ~112 cards, 11-15.6k of 20,000 free steps: with the window's other rows the call can
pass the free steps, and a ~95 ms stall then stops the mod (seen once in EditMode under load): page the cards or
build them in `ffxu.task` slices; (3) budget class: a steps census of the bundled mods' heaviest draws and host-side
paged cards; (4) loot stopping the run on a results page is EditMode-proven only; (5) an unnamed stored id runs with
no stop rule (nit); (6) `default_item` only on selecting the condition (nit); (7) mods tick ~1.45 KB/frame with a
window up (pre-existing); (8) a battle after a paused run logged 7.2-16.2 MB per 600 frames (another mod's window;
not examined); (9) x-left builds spend ~29 min in shader variants with no cache hits (B566/B105).

## B567 bugreport-gate-flake: LANDED c8a6947e8 (lane 3260021dd)
The release check `menu-open` failed `bug_report longest_ms > 18` on unchanged code. Cause, measured: every report's
longest frame was its quick save's "Quick saved" toast frame (9.6-14.6 ms x-boss, 16.1-20.8 ms x-left), plus box
noise (x-boss's 4-core quota, x-left's job-worker waits). Changes (5c8506def, 93be44b71): a report's quick save is
quiet (no toast, no picture beside it; the save-list thumbnail is kept); the gate reads the main thread's CPU time per
frame (`CLOCK_THREAD_CPUTIME_ID`, Linux), falling back to B140's figure when the clock is not read; the `frames:` line
names the longest frame by the clock when it is not the gated one. 18 ms limit unchanged; `release.sh` untouched.
Lane by glm54; glm54 medium review: land with follow-ups, 1 fix (ed2878e17: a report without the loop no longer counts
the key's frame from after the key's work). 10 lane runs + 5 review runs pass the gate (x-boss 5.7-10.6 ms, x-left
10.7-14.2 ms); filter 211/211. Batch 239.
Follow-ups (review: `.scratch/landed/bugreport-gate-flake/REVIEW.md`): (1) the report's own waits are no longer gated:
a span around `SaveCopyTo` adding its off-CPU time, and a warn when `raw_longest_ms` is far over the CPU figure;
(2) the marks-file copy runs on the main thread (1.9-7.9 ms); (3) the player's F6 quick-save toast frame is 16-21 ms
on x-left; (4) `open_cold`/`open_warm` failed 7 of 20 runs (retried by `menu_open_verdict`); (5) the report's stop
turns the telemetry probe off under a running collector (`BugReports.cs:1620`); (6) a report filed from the Esc
Saves page still raises that page's "Quick saved" toast (`Ui.cs:1084`); (7) the thread clock is read only when
`cpu.pressure` exists (read it before `BoxHold`'s `_tried` gate); (8) no test drives `MakeCosts`, `Sample` or
`SaveController.Tick`; (9) without the loop, per-frame figures run sample to sample (approximate); (10) wording:
"hold taken out" printed when nothing was, `key_ms` by clock beside `longest_ms` by CPU, unused `LongestCpu`/`KeyCpu`.

## B563 flora-target-outline: LANDED f2254a27a (lane 99833919f)
B558 follow-ups (c)/(d). The four ClassicMap replacements (`FloraLakeMap`, `FloraMossMap`, `FloraPathMap`, `FoliageMap`)
UsePass ClassicMap's `TARGETMASK`/`TARGETID` (ClassicMap untouched; `MapTargetPass.hlsl` gone); census test
`FloraLakeTests.MapReplacingShadersHaveClassicMapTargetPasses` fails on a missing or renamed pass. The nine other flora
shaders' loose Properties floats now sit in `ClassicSurface.hlsl`'s `UnityPerMaterial`. No draw changes today: the
outline draws only battlers against scene depth, and battle grounds are ClassicMap (field flora parked on `/btlmap/`,
B427), so (d) had no live case; the UsePass is the class fix for later. (c) is layout only: those floats are all set
through MaterialPropertyBlocks, so SetPass cannot drop (klyt00 557-565 either way). Lane by grok47; glm54 medium
review: land with follow-ups, buffer-test gap fixed (a loose float in `FloraHero.shader` passed). Live Kilika and
Macalania lake battles self-test PASS, Remastered shots look right; sweep 3/3; filter 233/233. Batch 238.
Follow-ups: (a) the `OptionsPanel` batch-mode guard still reads `Screen.mainWindowDisplayInfo` (B566 owns it);
(b) if a later look shows an outline through flora ground, draw map occluders through TargetMask.

## B565 selftest-gameover-all: LANDED 820044b7a (lane ad8f0ca43)
Every `--selftest*` run installs one shared game-over watch (`SelfTestGameOverWatch`): a battle self-test whose party
is wiped now FAILs at once, naming the battle and save, instead of timing out or passing. Planted proof:
`--selftest-gameover --selftest-wipe` (dev-only `ffxu_request_battle_lose`, gated by the dev win latch, the flag and a
release-build refusal). Census test: every battle self-test is covered, floor per Runtime folder, no opt-outs. Lane by
grok47-fast; glm54 high review: land with follow-ups, 3 fixes (planted loss waited while the battle is busy and lands
once, else the battle held at status 2 for good; Smart Autobattle's second watch removed, one FAIL line; gate tests +
dev-tools). Native 1051/0/2 + clippy; EditMode 196/196; x-left wipe exit 1 with one FAIL, no wipe PASS. Batch 237.
Follow-ups: (a) `win_battle` has the same busy hold (B92/B310 code; once-only callers EnemyEditorSelfTest,
MultipartBattleSelfTest could hang): add the busy refusal and make them ask again; (b) a planted wipe with an aeon out
lacks `leave_battle`'s resume (unreachable today); (c) six dev-tool `RequestBattle` users and `--bench=battle` have no
watch by design; (d) "no PASS after FAIL" holds by ordering only; (e) `--selftest-wipe=...` accepted by native, not C#.

## B560 cactuar-cute: LANDED 8c60ba46a (lane 256081620)
The desert autosave cactuar is cuter: four front-facing looks drawn in code (Sprint kept, Button, Plush, Haniwa),
joint normals blended across each joint; `Shipped = Look.Button` (lead's pick under the owner's no-questions night:
cutest at the real 64x51 px size). Same sheet, cycle, fade and worker build as B555; no per-frame work. Lane by a
general-purpose agent; glm54 medium review: land with follow-ups, 2 fixes, no pixel change (d9d44b300 a look outside
`Looks` fails a test; b6070661b stale comments, clip script root). EditMode 81/81 locally; numeric harness over all 4
looks: 0 NaN/Inf, 0 out-of-cell writes, colours 0..1. Batch 236. Owner check 509 (499 updated). Gallery
ffxu/cactuar-cute. Follow-ups: (a) floor on the body-height term `h` in `SdBody`/`HalfWidth`; (b) the same joint
blend at wrist and ankle; (c) B555's (a)-(c) still open.

## B556 xleft-builds: LANDED b5844e6be (lane 5276dfc5a)
Tools only. `FFXU_UNITY_HOST=x-left tools/unity.sh` runs check, build linux64, EditMode/PlayMode, csproj and settings
on x-left: the project is rsynced with the local mirror's file set, the Library stays warm there, and the player, log
and results come home with exit codes kept. The review (glm54: land with follow-ups) found the lane unsafe as
reported (`printf %q` misread by x-left's zsh, a per-folder lock that let two editors run, a PID kill from a file)
and rewrote it: every remote word single-quoted through one ssh door, one host lock (`.unity-host.lock`) held by the
editor's own ssh session, IL2CPP/win64/open/configure-splash and odd folders refused with exit 2 before any lock or
sync, the player swapped in whole, lock probes that end with a message. Remote test 15 parts (fails on the lane's
script); live x-left EditMode 20/20 in 2:23 cold; batch 235 POSTLAND OK. Follow-ups: (a) a remote run still takes
this machine's build and Unity slots first (kept for now, lead 12-20); (b) a hung remote editor has no time limit,
end it by the PID in `.unity-host.lock.holder`; (c) zsh checked live only (the test's fake host is bash); (d) B557's
wall-clock limits need re-reading before remote EditMode gates a release; (e) B557 follow-up (a) still open.

## B562 alloc-window-flakes: LANDED 2bd9746b8 (lane 5e28d0f15)
Tests only. `LeastBytes` now also reads a private per-thread `GC.Alloc` recorder: a window it did not see is another
thread's, so the shared recorder's cross-thread hits no longer fail a test, and a planted byte still does (blind
recorder: 5/13 fail). The review (glm54 medium: land with follow-ups) added `LeastBytes(setup, measure)`, moved two
in-window asserts out (a passing `Assert.That` allocates 432 B), and proved the private gate open (0/20,000 strays
against 57-69 for the shared one). The source rule fails work before the first read, an assert in a window and
`LeastBytesShared` outside `Allocations.cs`. Full EditMode 6797/0/50, batch 234 POSTLAND OK. Fixes flakes (a) and (d)
above. Follow-ups: (a) `Allocations.OnThisThread` and `Least` still gate on the shared recorder alone; (b) the bias
subtraction in `OpenRecorder` is dead; (c) `Gate(…, true)` without an open private recorder silently reads the
shared one (should refuse); (d) the shared gate's double-hit mechanism was not reproduced in isolation.

## B561 hero-meshes-match: LANDED 1a316143c (lane 8cbc37d2e)
The owner's picks for B550's pieces: maca03 is option A (three frozen ledges with candles, 5,286 verts), and both
pieces are drawn the way the room draws its material: the room's colour, painted texture and texel density (measured
from the room's UV sets, median over sampled triangles: maca03 4.4 m, maca05 3.1 m), rim and glow. No deeper core by
default (`core` 0; saturation at equal brightness within about .01-.05 of the room's ice). maca03 keeps the wall skin
(the ice skin GroundIce reads teal). Two glm54 medium reviews: round 1 fix first, round 2 land with follow-ups (4
should-fixes done in the lane). Compile + filter 82/82 on the merge, sweep 7 15 27 3/3, cost maca03/maca05 main +0.037/
+0.003 ms, GPU +0.005/+0.007 ms. Batch 233 POSTLAND OK. Owner check 508. Record page ffxu/hero-meshes-match/.
Follow-ups: (a) no unit test covers `FoliageRuntime.cs:1410` (the room's measure handed to the skin sources); (b) the
measured texel sizes were not checked against a surface of known size; (c) no placement uses `ice=0` with a rock skin
yet (the `[branch]` path is compiled, not seen live); (d) a piece on GroundIce (mat 89) would need its own tint.

## B559 lake-polish: LANDED 29fac3133 (lane 7ea954f74)
The owner's "New, subtle" lake ships as the default (.6, .55, .65; `--flora-lake=new` brings back B548's 1,1,1). Road
ridges had two causes in B548's snow: a sine sastrugi at ~0.7 m and a grain normal from finite differences of the
square-lattice LakeNoise. Both removed for every lake room; drifts are two rotated octaves (3-12 m), flatter on the walk
floor. Stripe strength across maca00's road: Classic 1.53, B548 subtle 2.12, polished 1.48. Snow: powder lift, cool
shade in hollows, finer rarer sparkle. GPU -0.05 ms (maca00/02), main flat; sweep 3/3 exact. Opus high lane; Opus
medium review: land with follow-ups, 2 fixes (the ridge test now refuses the whole class: any LakeNoise finite
difference, off-grid sample, sin/cos or screen derivative; `--flora-lake=classic` now acts like `off`, it fell through
to the default). POSTLAND OK 174/174. Owner check 507. Follow-ups: (a) apply the cool shade before the powder lift (or
let the lift follow sun) so snow keeps full shadow-map contrast; (b) a picture test of stripe energy on a fixed maca00
road crop for release checks; (c) pictures taken with `--flora-lake=classic` before 1f525d48d show the subtle lake;
(d) still open from B558: lake-ice-bake.

## B558 lake-gpu-cuts: LANDED f0596097c (lane 1c6b74c0a)
Follow-up to B548. Lake GPU cost **not** brought under the ~1 ms guide: +2.13 ms (maca00) / +2.44 ms (maca02) GPU
at 1861x1024 on x-left; nearly all of it is the deep-ice fracture trace. Cuts (b) skip `LakeCurtain` past depth 700
and (c) fewer far `LakeWarp` octaves save 0.02-0.05 ms (`--lake-cuts=off` turns them off); (a) a deep-ice local
keyword saved nothing and was reverted. Warm-ground gate: `FloraLake.MaskShare` runs the shader's cool mask over each
material's texture x colour x vertex lights and skips the lake copy below 0.2% (`--lake-warm-gate=off`); census 1
material dropped in maca00, 0 in maca02-04. Shared class: the Lake/Moss/Path/Foliage map shaders now keep ClassicMap's
stencil (clear bit 128) and `_FloraLakeMat`/`_PathReliefScale` live in UnityPerMaterial; lake SetPass 155 -> 107
(maca00), 208 -> 89 (maca02). Cost lines show `draws N, setpass N`. Variant counts unchanged (per-stage keywords gave
nothing and 5x Vulkan blobs; reverted). Pictures 97.3-98.3% of the frame within 1/255; Classic unchanged; full
EditMode 6790/0/50; sweep 3/3. Opus high lane; glm54 medium review: land with follow-ups, 3 test/doc fixes, no
behaviour bug. Owner check 506. Follow-ups: (a) **lake-ice-bake**: bake the warp/crack field per room (the only cut
that reaches ~1 ms), or accept the cost; (b) FFX keyword census for a safe shared variant trim; (c) done by B563
(layout only, no SetPass gain: MPB-set floats); (d) done by B563 (UsePass; no live case today); (e) nits: dead `seen` in `MaskShare`, `setPass.Count` unchecked, one 8-item
list per outdoor-room material.

## B550 macalania-hero-meshes: LANDED b26d0daf3 (lane d47fc08e9/84be5c107)
Two hero meshes of our own from Blender 5 generators (`tools/blender/macalania/`, seeded, no game data), shipped as
text meshes in `Resources/Heroes/`: maca05 lip icicles (13,840 tris / 7,399 verts, 53 icicles, 30 fed by glaze
flutes; ends break into ragged fingers) and the maca03 wall seep (6,326 / 3,356, plain sheet). Remastered only, visual
only. Ice colour from the skin's lit mean hue and the room's sky level. Cost within noise (maca03 -0.031/+0.012 ms,
maca05 -0.003/+0.015 ms main/GPU); sweep 3/3; filter 166/166; Classic unchanged. Opus xhigh lane; muse-ember review
(land with follow-ups, fixes c4f9e44d1), glm54 medium delta review of round 2: land with follow-ups, no fixes.
Batch 228 EditMode 6761/1/50: only `AllocationsTests.LeastBytesIsNotMovedByAnotherThreadsAllocations` (thread
timing, 56000 B), rerun alone 11/11. Owner check 505. Gallery: ffxu/macalania-hero-meshes/. Follow-ups: (a) the
shader takes the ice hue from `saturate(Curve(...))`, so bright skins clamp to grey: take it from the unclamped lit
colour (`FloraHero.shader:101,120-123`) and retake the near shots; (b) branch on `_Ice` so `roomSeen` is not computed
and dropped when ice=1; (c) the `Ice` doc at `FloraHeroes.cs:54` and `Foliage/README.md:165-166` describes the old
rule; (d) nit-7 tests: `ApplyData`/`QueueDraws` lifetime, frustum culling, Classic gating; (e) no third piece (maca05
falls spray held back). (a)-(c) done by B561 hero-meshes-match (the room's lit material at its texel density,
ice 1.5-2.1x the material's light, light through added before the curve, `[branch]` on `_Ice`, docs).

## B548 macalania-lake: LANDED 3f2a004ba (lane a2722ad60)
The owner's L3 pick from B532 built in the engine for Lake Macalania (maca00, maca02-05): deep ice with cracks seen
down into the lake, by material class, near floor height and on level ice only; low wind streams with a haze in gusts;
snow sparkle, cold lift and a detail normal. No crystal pieces in the lake rooms (the forest keeps B549's);
`--crystal-look=current` gives the old look. Census: crack cover maca00 37.3 -> 27.8%, maca02 53.7 -> 52.0%, shore ice
kept 59-98%. Cost: GPU +2.16 ms (maca00) / +2.49 ms (maca02) at 1861x1024 on x-left; main +0.43-0.48 ms is GPU-bound
frame gap, not CPU work. Opus xhigh lane, Opus high review: land with follow-ups, 1 fix (premultiplied wind sheets,
59fa6ff82, with a test). Filter 277/277, sweep 7 15 27 3/3, Classic 0.024/255. Landed by hand (the review lived under
`.scratch/macalania-lake/`, which land-batch.sh skipped; land-queue.sh now logs SKIP lines); batch 227 POSTLAND OK
(293/293). Owner check 504. Gallery: ffxu/macalania-lake/. Follow-ups (LEFTOVERS.md): (a) **GPU cuts lane**: a local
keyword so only deep-ice copies compile the crack block, skip `LakeCurtain` beyond depth 700, fewer `LakeWarp` octaves
far off, bake the warp/crack field per room; (b) the stencil-128/SRP batching gap shared with moss, path and foliage;
(c) `mcyt*` and Gagazet not covered (no region set / other set); (d) `FFXU/Flora/LakeMap` compiles 1024 variants, as
the other flora map shaders do: a shared trimmed keyword set would shorten builds; (e) wind clip only 960x540.

## B557 wallclock-tests: LANDED 083bea56f (lane 469b13e94)
The four wall-clock speed asserts that kept failing releases under load (B523 worst turn and review turn, flora wrong
places, HUD anim avoidance) now measure a ratio against a load-free reference taken in the same run (`LoadFreeTiming`),
so a busy box slows both sides. Limits were read from measured idle/loaded ratios; a planted 3x slowdown turns all four
red (34.9, 4.6, 2.948, 0.00264). Step-count asserts and B523PostlandWorstProfileResumesAreMeasured unchanged; what stays
on the wall clock are does-not-hang bounds only. RULES bullet points at LoadFreeTiming. glm54 lane, glm54 medium
review: land with follow-ups, 2 fixes (review-turn blocks taken in rounds after 1/10 loaded runs went red; HUD limit
0.0018 -> 0.0021). Filter 531/532 (1 needs the game). Batch 225 POSTLAND OK. No owner check. Follow-ups: (a) limits
were read on xsm's CPU: B556 x-left builds must re-read them there; (b) a turn's first-use JIT is no longer timed; (c)
flora and HUD windows are about 50 ms each.

## B552 remiem-door-emblems: LANDED 41b91353b (lane db901451c)
The lit emblems are six effect draws of field program lmyt00-fp3 (three cards laid on the door, depth-tested, no
depth write), cut off by a depth tie with the door in both looks. Every depth-tested, no-depth-write effect draw is now
drawn nearer the camera by max(16 steps of a 24-bit depth buffer, 0.05 world units) as a share of its own distance,
capped at 0.1% of the distance (review fix b2fbc73c9: uncapped it reached 12.5% at the far plane). Only the main
colour pass; depth-writing, not-depth-tested, depth-clear and screen effects are not moved. Reached from developer
save 104 with the new ViewShotSelfTest (--selftest-view-shot, dev builds only). OpenGL Core owner pose 34/95/38% lit
-> 100% each; Vulkan whole before and after. MiniMax-M4 lane, muse-ember high review: land with follow-ups, 1 fix
(the far cap). Batch 224 POSTLAND OK. Owner check 503. Follow-ups: (a) no live capture of a real occluder within the
0.05-unit floor of an overlay (analytic bound only); (b) `EffectOverlay.Mode` re-parses the command line on every
material creation (creation-time only); (c) `TheShaderPullsTheVertexByAShareOfItsDistance` is a shader-text test, the
size is guarded only by `ThePullBeatsTheNoiseOfACoplanarSurface`; (d) the owner's exact clipping pattern and OpenGL at
2574x1347 were not reproduced.

## B537 arena-region-counts: LANDED 3c75e9eb1 (lane ae62a9de0)
One region rule for Arena Helper (API 52 `ffxu.area_completion`): done only when every fiend is at the arena max
(10/10); unknown fiends counted apart and never make a region look done; Regions cards, Creations cards, the dimmed
state and the field counter all use it. Areas 11/13/14 named from the game's own text (keeper-grid cells bound to areas
by a room census) in all 8 languages, no hand-made names. A `cards` list now fills the room its window leaves
(`ModWindows.FitRoomItems`), `max_height` still a ceiling. glm54 lane (sent back twice for the clipped Regions list),
muse-ember high review: land with follow-ups, no fixes; planted fixed-cap regression failed the layout test. Native
1148/0/4, EditMode 689/691 (B523 wall-clock flake only). Batch 223 POSTLAND failed only on that flake (owned by B557).
Owner check 502. Follow-ups: (a) no over-max (11/10) fixture in the AreaCompletion test; (b) mix-tracker and
save-editor cards lists rest on their own tests, not a FitRoomItems layout assertion, and were not seen live; (c)
Completionist's Api49 keeps a parallel `count>=10` tally over raw save bytes; (d) FitRoomItems per-tick allocation
(a possible `Fitted` closure) not measured; (e) ArenaHelperSelfTest is not on SelfTestSteps.Start; (f) languages other
than English not checked live (the native test covers all 8).

## B544 autobattle-editor-followups: LANDED a71e93bcc (lane 053da79fe)
B464 follow-ups (d, f, i): Smarter Autobattle rules indexed by character and "any" (same decisions as the scan: 120
seeded profiles, 1,440 turns, 0 mismatches; Auron on 119 rules not his 125 resumes -> 7); a budget stop is one whole
notice in a top-centre box, never also a feed row; a self-test that loses its battle FAILs at once naming the battle.
glm54 lane, muse-ember high review: land with follow-ups, 2 fixes (a08837995 a stop before the UI's box exists is held
whole for it; 4dc8318e9 game over only after the battle's code 11 is seen, so flee/win/title start never trip it). Four
planted regressions each failed their tests; B523's resume pin untouched. EditMode 500/499/0/1; x-left live one box.
Batch 222 POSTLAND OK. Owner check 501. Follow-ups: (a) wire SelfTestGameOver.Watch into the other ~26 battle
self-tests; (b) a wide wrapped stop box can touch the top-right save notice on narrow screens; (c) Classic, 4:3 and
UI 150% stop box not seen live; (d) in-place edits of app.rules outside the app verbs are not reindexed (docs line or
debug assert); (e) rule-changing clicks under ModBudget.FreeSteps (the lane's "next lane" note).

## B553 auto-run-after-battle: LANDED ae900e303 (lane 3c251dcc2)
Auto-run Until pauses for a battle and its results page and resumes after, instead of ending. muse-ember lane, glm54
medium review: land with follow-ups, 10 fix/test commits (one rule SceneHold.BattleResultsOpen for every caller, so a
battle that gives nothing no longer reads as a menu; the driver stands still on any results page and off field rooms;
one menu rule for tick and read; pause/resume/end logged with reasons, 0 B; toast "<mod>: auto-run: <why>"; the
"Stopped: room change" still was the save's own room_enter at load). 603/600/0/3; x-left devsave 64 skip on PASS (3
battles, 3 resumed, 0 restarts); skip off holds paused on the page. Batch 221 POSTLAND OK. Owner check 500. Follow-ups:
(a) the one-update seam between the battle flag falling and the results opening (pause while the level is not a field
room?); (b) a message on that update would end as "cutscene"; (c) no live self-test leg for the waited-for page (tap
Confirm); (d) a chest's exchange within 900 updates of a battle reads as its tail (needs the game's chest flag, B461);
(e) 220 "input held/let go" log lines a run; (f) ModRuntime.Read has no snapshot test; (g) not live: walk-on leg, a lost
battle, an escape, a chest's exchange.

## B543 flakes-244: LANDED 5927c9ebe (lane 2308f4c98)
The release flakes of build 244: the LeastBytes judge holds off automatic collections while a window is open and asks
again (at most 3 times) for a window a collection ran in; Garbage.AliveAfter runs bounded rounds; save-editor and
curator self-tests run under SelfTestSteps (one FAIL line and exit 1 on a throw, timeout, end without verdict, throwing
fail callback or inactive host); a half-built read is "not yet" within 3-5 s, then a FAIL with its reason. glm54 lane,
muse-ember high review: land with follow-ups, 2 fixes (edaeb324c atomic floored hold, planted one-byte test, census
widened to Runtime/SelfTests; 2c588fa5a Hold back to a struct: a class put +1 block in every sampler window).
650/649/0/1, full EditMode 6739/6689/0/50, x-boss save-editor-attributes PASS. Batch 221 POSTLAND OK. No owner check.
Follow-ups: (a) a harsher neighbour loop still goes red ~1/20000; (b) explicit GC.Collect under the hold unverified;
(c) 131 other self-tests still run their own coroutine; (d) no warm-up exemption for first cold LeastBytes windows
elsewhere; (e) B523WorstProfileOnABigBattleStaysWithinBudgetAndIsFast is a wall-clock budget (41 ms alone, 128-134 ms
loaded vs 50): both reviews saw it fail under load.

## B555 cactuar-autosave: LANDED 891b202c9 (lane 215df8ae0)
Superseded look: B560 cactuar-cute (above) replaced Sprint with Button.
The autosave indicator shows an original chibi cactuar (drawn in code, Sprint look) in bika rooms and the chocobo
everywhere else: same window, fade and 15 fps clock, sheet built once on a worker, no per-frame work, scales with the
UI; the Look enum swaps the design in one line. Opus xhigh lane, Opus-medium review: land with follow-ups, 2 fixes
(69f9ce0a2/5886c4ff0: the first desert show waited ~400 ms on the main thread for the pixel worker started at room
entry; now it appears once ready, during the fade-in. ce4634228: a test measures the drawn limbs at 90 deg +-0.5 for all
three looks, not just the pose numbers). EditMode 77/77; x-left Remastered devsave 82 PASS, cactuar at frame ~20 as in
Classic. Batch 218. Owner check 499. Follow-ups: (a) share one CreateTexture with the chocobo painter (a copy today);
(b) pin the art with a hash of the shipped sheet so a silent revert goes red; (c) optional: start the worker a room
before the desert so it shows on the fade's first frames.

## B551 hd-tidus-shirt-back: LANDED f544b97cf (lane d089bff91)
Every non-limb bone with at least 24 body vertices now gets a box collider for the C# cloth fallback (principal-axis
fit, 2nd-98th percentile; per surface each face moves in so no bind-pose free slot starts inside; a box shrunk below a
fifth is dropped for that part). Census over 16 party models: 178 cloth-carrying bones, 146 capsule, 32 box, 0 without,
2 parts dropped (c005 m0p4 bone 35, c008 m0p9 bone 70, both modelled inside the bone's volume). The owner's clipping
did not reproduce on ffxu-dev in the rooms a developer save reaches (bsil00, kino07); landed for the guarantee.
MiniMax-M4 lane, muse-ember review: land with follow-ups, no fixes (Jacobi fit fuzzed 300 clouds, shrink fuzzed 10,000
cases order-independent). EditMode 447/417/0/30; the 5 census-gated failures are identical on ffxu-dev. Batch 217.
Owner check 498. Follow-ups: (a) x2 hood crease in the C# cloth (both modes): up to 8 substeps at x2 re-derive
V=(P-X)/h after the push; try a substep cap by game dt, keeping the pre-collide velocity, or hood compress stiffness,
with a red sheet-against-box test at dt=2/60; (b) PartyPickerStage keeps capsules only (deliberate; add boxes if menu
figures get surface fallback); (c) HdSleeves accuracy self-test fails by ~0.01 at x1/x2/x4 on ffxu-dev too; (d) bjyt12
never run live (no developer save reaches it); (e) the 5 census failures: missing x2_c001.glb, rig-map format 2 vs 3,
three garment-hang checks against a stale cache.

## B546 save-in-cutscene: LANDED 306820e7b (lane 07c10fa18)
An Anywhere save made during an in-engine cutscene (save code 7) loads back to the same room, story and party at the
room's entrance, where the scene replays once; F6, F12 Save now, Esc › Saves, the Quit page and mods' quick save all
say so. glm54 lane, muse-ember review: land with follow-ups, 5 fixes (1dbceeead confirm dialog sizes to its note up
to 380 px for every caller; 392926286 mods' quick save passes the movie test; 3b1fdbddd unknown codes answer "Not
right now"; ce8e303c3 SceneHold holds code 7; e50bbc161 native rule tests for menus, airship, battle). Native
1145/0/4, EditMode 168/168, x-left devsaves 6 and 22 PASS (3 ways each, scene replays, 0 s black). Batch 216.
Owner check 497. Follow-ups: (a) F12 Save now asks the native pack directly with no C# SaveReason check: route it
through the shared answer or reword docs/dev-tools.md's "same rule"; (b) the sphere return point, movies, blitzball
and name entry are rule-tested only, never live; (c) a third live room (devsave 71 has no cutscene).

## B541 walk-model-save-sphere: LANDED e61090e8a (lane b7021e24e, hand merge)
The walking model stays the walker through every event that takes control and is not a real scene (talks, chests, save
spheres, shops, signposts, battles won) and hands back in real story scenes: the leader is found by its last slot when
the player flag clears, and a scene is a camera cut or a fade without control held 15 game updates. glm54 lane,
muse-ember review: land with follow-ups, 4 fixes (71a26de0f, 9d485385e, 8f82e83ab, d0704192a: a fade must last to hand
the walker back; a talk begun on a room-entry fade tail no longer hands back 15 updates later). 513/516 (3 skip); x-left
sphere 2112/2112 walker frames, census 21/21, cutscene devsave 71 0 walker frames, sweep 3/3. Lead hand-merged
WalkModelSelfTest/dev-tools.md with B534 (both sides' modes). Follow-ups: (a) a story scene with neither cut nor fade
keeps the walker (the owner's earlier class): census such scenes before changing the rule; (b) one short cut inside a
talk hands back after 15 updates (0 of 35 in the census; watch reports); (c) an EditMode test for the leader-by-last-slot
lookup and an allocation guard on the gate; (d) the omeg00 sphere and the save screen with the walker were not shown
live; (e) EndsWalker dead helper.

## B545 lua-eval-followups: LANDED e9f96b486 (lane 3d7d2c40d)
Lua eval follow-ups: paused writes apply at the park, budget stops within 5 ms with over_ms and the limit named, session
copies to 65536 counted bytes with the cut marked, one answer drain for every caller. glm54 lane, muse-ember review:
land with follow-ups, 4 fixes (ec0d74657: the shared drain is kind-routed, so an "err" no longer reaches every caller;
e50ee99ec/4cfefdd04/d8326abfa: room-warp self-test waits outlast the foliage reveal hold). Native 1139/0/4, EditMode
587/0/1; x-left devsave 7 paused write 0 updates over 38 frames, room-warp self-test exit 0. Batch 213 POSTLAND OK. No
owner check. Follow-ups: (a) CopyTable's one-pass list detection assumes MoonSharp's enumeration order; (b)
WarpWait.CoverUp does not check RevealHolding either (class fix for other warp waiters); (c) over_ms includes overhead
outside the budget stop; (d) the full --selftest-room-warp matrix/refusal modes were not run; (e) release 274
(2026-12-21): on x-left the loops that grow a table stopped 20-61 ms over, at load 0.5 and 25 per 16 cores alike, with
the thread on its CPU and no collection: one growth step (a rehash of a long table) is a single Lua step the clock check
cannot split. TheBudgetStopsWithinFiveMsOfItsLimit now holds those loops to 200 ms ("does not hang") and the others to
5 ms on a box under 0.75 runnable per core. Fix: cap a session table's growth or check the clock around a rehash, then
put the growing loops back under 5 ms. Later 274 runs found two more causes, both fixed only in the test, not in
ModBudget:
- A full editor collection took 638 ms on x-left. The 5 ms bound now uses only runs with no collection (78d13bc3c).
- With a 20 ms budget, the host-call loops stopped 9-11 ms over even with no collection. A call is excused until
  ModBudget.FreeSteps (20,000 steps), and a host call charges only HostCallSteps (16), so the stop cannot come before
  about 1,250 host calls (about 30 ms on x-left). The test now spends FreeSteps first (7783c6a60); dump at 20 ms then
  stopped 0.1 ms over.

Follow-up (f): decide whether a budget under about 30 ms should still excuse FreeSteps for host-call-heavy code. Either
scale the excuse with the budget or charge host calls by time.

## B554 completionist-regions: LANDED c36e20f01 (lane 1c8dfe0ea)
Every region card on the airship's destination screen says what is left to do there; Sin, Bevelle/Highbridge and Calm
Lands sub-places split the same way in all three layers; Korean Celestial Weapon names come from the game's text.
muse-ember lane, MiniMax-M4 review: land with follow-ups. Held during the B523 red, then batch 213 POSTLAND OK. Owner
check 495. Follow-ups: (a) API 49's navmap().region changed destination 16 from bevelle to sin with no version bump or
changelog note; (b) Korean names lose the space an aliased control code stood for (ffx-text decode / host Clean); (c)
host list rows never wrap; (d) a wrapped card line has no hanging indent.

## B534 walk-model-physics-2: LANDED 29053ec6a (lane a165d790e)
Cloth on the walking model: the body wins last on a start (cut, warp, load, room change) and a character's own model and
outfits are never foreign, so hair stays calm, sleeves hang and skirts stay outside the legs across x0.5-x4. Opus lane,
glm54 review: land with follow-ups (792c67a91, 6e642f593 hang sampler per window, 2dd50db8f; two tries reverted). Batch
211 failed only on B523; rechecked in batch 213 POSTLAND OK. Owner check 494. Follow-ups: (a) cap the speed the closing
Collide's push gives and measure sleeves at x0.5/x1; (b) capsules between substeps so x2/x4 never put a sleeve inside
for a frame; (c) the first 0.5 s of a walk and the stop; (d) Kimahri's sub 3 sits 0.30-0.34 of a radius inside his
body; (e) finish the census folder so the c008/c005 garment tests stop skipping; (f) rig maps for the x2 models, c121's
dress; (g) hair and tail numbers in the final report.

## B523 smart-autobattle-2: LANDED ea4b40030 + post-land fix d5ba10696 (lane 81f67a43a)
Smarter Autobattle: compiled rule terms, a named-fiend status rule set (Provoke/Silence Buster/Hastega), Auto-revive,
panels that wrap and move clear of the party panel. muse-ember lane, glm54 review: land with follow-ups, 6 fixes. After
the first land, B523WorstProfile failed in batch 211: the lane's own Lua put one resume at 20,501 steps, just over the
host's 20,000-step free floor, so a loaded box stopped the mod for its 4 ms budget. muse-ember post-land fix (72ee58335):
the turn's gathering gets its own resume and is sliced at pause checkpoints, the chest-guard scan is cached, a command
map miss no longer rescans, one rule per walk slice; worst resume 20,501 -> 9,456 steps, budget stop gone at load 24,
new pin B523PostlandWorstProfileResumesAreMeasured. Batch 213 POSTLAND OK. Owner check 493 (with the Phoenix Down
question). Follow-ups: (a) named-fiend rules by monster_id, not a substring of the localized name; (b) a Holy Water
routine for a KO'd Zombie and a test with an aeon out; (c) a decision takes 3-6 frames (about 42 for 119 rules): time-
based slices or more than one per frame; (d) the turn's first resume still reads host state for about 13.5-14.5k steps;
(e) swap_has does not guess unseen abilities; (f) B464 follow-up 18 (devsave 7 game over waits out the timeout); (g) the
50 ms whole-turn assert is still a wall clock (36.5-40.5 ms recorded).

## B539 map-fog-angles: LANDED 8350a02fb (lane 21e6c9df1)
The room map's fog of war reads right from every angle, for every room. The B501 box (lid + cell walls) is off;
unexplored geometry is drawn as untextured teal relief under a 34-unit ground mist (3 taps along the view ray), with a
mint frontier band on the ground in both looks and a rounded reveal in Remastered. Census judges leaks, hidden and
shape kept per pixel at low/mid/top poses; matrix on x-left 0 leaks, 0 hidden, shapeShare .93-1.00; GPU mean
-0.025..+0.028 ms. Opus-high lane, Opus-high read-only review: land with follow-ups (5 findings, all fixed by the lane
in a859e2044). Batch 212 POSTLAND OK. Follow-ups: (a) delete the dead B501 fog-volume code in a later tidy; (b) MapSlab
has no census branch, so slab-only fog rooms get no census; (c) the Remastered reveal flash (~0.5 s mint band on a
cell mid-fade) is owner check 492.

## B538 mod-window-collapse: LANDED 766fce93f (lane d45531fef)
Collapsing any framed mod window folds it to its title bar (host fix in ModWindows.cs, so all 11 collapsible windows
in 7 mods); expanded size comes back, a `remember` window keeps its fold with place and size, and a resized,
never-dragged window no longer reopens at 0,0. glm54 lane, glm54 review: land with follow-ups, 1 fix (dd804a4af: a
resize drag on a folded bar unfolded to the minimum height; now unfolds to the height it had) + an every-update test
(0 layouts, 0 B/tick); revert check fails 13/19 fold cases. Batch 209 POSTLAND OK 478/479 (1 skip). Follow-ups: (a)
keep a `remember` window's place, size and fold across a game restart (owner's call); (b) a census test walking
StreamingAssets/mods that folds every collapsible window; (c) a self-test leg dragging a folded window's grip.

## B547 small-leftovers: LANDED 31961b15e (lane 8901f531c)
Five small follow-ups (B536 unnamed piece log, B506 row wording, B535 one encounter-map lookup, B526 under_minimap
memory per room, B528 one battle free-camera state). glm54 lane, MiniMax-M4 review: land with follow-ups, 2 fixes
(ecc21c720 a battle arena is not a room change; bd3003081 a failed field-list read waits 2 s, not every frame);
614/616/0/2, revert check fails exactly the 4 new tests. Batch 208 POSTLAND OK. Follow-ups: (a) item-5 still not
taken: needs a self-test step that asks Free in the field once the battle is on its way, then shoots the bar
(`BattleFreeCameraSelfTest` has the in-battle shots); (b) F2's native failure path has no live check; (c) nits:
`EncounterMapTracker.Reset()` test-only, `Step` counts a null game as asked, `MapPrefetch` keeps its own lookup, a
redundant `[SetUp]` in BattleCamerasTests, one 162-character line in docs/modding.md.

## B542 auron-menu-arm: LANDED 8729fc4f1 (lane 0047dbc99)
Menu figures hide parts by the pose set they play (battle idle shows Auron's free arm, field idle the tucked arm);
the game swaps only Auron's arm pair by motion set. Opus-high lane, Opus-medium review: land with follow-ups, no fixes;
207/207, old rule fails 3/13 MenuFigure tests; StateView3D change only in the reserve-portrait branch. Batch 206
POSTLAND OK. Follow-ups: (a) a reserve portrait's first frame cuts parts before its idle clip is known (not drawn
until its first pose, so likely unseen); (b) a live battle run with Auron in reserve on his battle idle.

## B540 ui-fixes-7: LANDED a19996693 (lane 46485d79d)
Slider handle centred on the track with the fill ending at it (all eight sliders one style); the Sphere Grid dock is
laid out from the footer's measured height. MiniMax-M4 trial lane, muse-ember review: land with follow-ups, 2 fixes
(source scan catches qualified Slider constructions; footer reserve resets on close and the dock min is clamped).
432/433 (1 skip), live slider + grid-stats PASS on x-boss. Batch 207 POSTLAND OK. Follow-ups: (a) a census against
the game's own longest node strings if a node is ever taller than the stand-ins; (b) the footer's fixed strings
("Unlocked by", hints) are English-only.

## B463a airship-world-map: LANDED 42943e1e2 (lane 6a927ef2a)
Tech half of B463: a 3D board of Spira on the airship (map 382) that drives the game's own destination list by taps
(learned list, one tap in flight, never acts while the game's question is up), behind `--airship-map-board`.
muse-wonder-full lane, muse-ember review: land with follow-ups, 4 fixes (Esc cancels a drive, no NavMap read while
the list is shut, every search place checked against land within one cell, delegate-free label layout + hover only on
selectable pins). 212/212, lockstep 9/9, sweep 3/3, open +1.70 ms main / +1.14 ms GPU; batch 205 POSTLAND OK.
Follow-ups: (a) password places use stand-in uvs; (b) 19/20 vs bits 4/6 pairing unverified on a single-bit save;
(c) default-on is a design call once B463b's Look lands; (d) profile the open cost if felt; (e) search_2 pin draws
just off the sampled coastline (B463b).

## B524 auto-run-until: LANDED 28f0b4eed (lane 99bf6a525)
Owner request (build 231, bika03): "Auto-run Until" in Smarter Autobattle, run in circles until a condition. API 51
`ffxu.loop` (one owner, host-driven FieldLoopDriver, ring/leg planner on the walk mesh), lib/autorun.lua window with
None / Captured all. muse-ember lane, muse-ember-high review: land with follow-ups, 4 fixes (cutscene ends the run at
once, paused state + loop_changed paused/resumed, grace timestamp reset across runs, FieldLoopPlanner extracted with
tests, short refusals). EditMode 542/543 (1 skip), live devsave 62 x-boss + x-left PASS; batch 204 POSTLAND OK.
Follow-ups: (a) live proof still missing for Captured-all stop, battle pause/resume, leg fallback steering, owner room
bika03; (b) game over has no dedicated loop end; (c) item-count condition (entry below); (d) B523 must reconcile
CurrentApi/mod.toml to 51+ when it lands.

## B523 smart-autobattle-2: capture-weapon swap idea (later, low priority)
Owner (2026-12-17 reports batch): when a fiend still needs capturing, swap in a member with a capture weapon equipped
so the capture lands. Needs first: the mod API does not expose a reserve member's equipped weapon, so the host would
have to report it (like the reserve Steal/Mug flags) before a rule can ask. B523's `swap_has:<command>` is the shape
such a rule would take once the data exists.

## B524 auto-run-until: item-count stop condition for Auto-run Until (not started)
Owner request (build 231 report, Sanubia Desert West): a third Auto-run Until condition beside None and Captured
all — stop when an item count exceeds a threshold (farming drops until stocks are full). B524 shipped None and
Captured all; the owner said the item threshold is "best left for a separate ticket later", and the B524 brief
made it a BACKLOG entry only. When picked up: a third list row in lib/autorun.lua plus a threshold control;
counts come from the inventory reads the mod API already exposes; stop via the same captures_changed-style
check on the inventory-changed event if one exists, else on battle_end loot.

## B464 autobattle-editor: LANDED de42659ca (lane c79a02c20)
Owner request (build 206): a profile manager, rule editor and live flow chart for Smarter Autobattle; round 3 the
owner's build-235 report ([P] did nothing, Resume made the UI vanish). muse-wonder lane, glm54-high review over four
rounds: land with follow-ups (W1-W7 host window fixes incl. the list clipped as a ScrollView and the over-HUD layer
for framed windows, C1-C4 chart caps/rebuilds, T1-T2 turn hand-off and the T key, P1-P8 profile file handling).
Union EditMode 514/515 (1 skip); batch 203 POSTLAND OK. Follow-ups: (a) node-graph editor (brief item 4) not
started; (b) no text entry in the window API (rename = copy + delete); (c) chart capped at 240 nodes/edges, list at
64 rows; (d) Rules.decide is O(rules) a turn, index by character; (e) mod keys share FFXU's key space, could be rows in
Settings › Mods; (f) a budget stop shows no toast; (g) a mod can't choose the list/body share (45/55); (h) the party
panel could give way under a window covering it (B349), and the mod's avoid_hud panel still runs under it at 720p;
(i) the self-test on devsave 7 waits its whole timeout on a GAME OVER: fail at once and name the save's battle;
(j) the mod's run drew 351 draws vs 380/383 without it, unexplained. Full list: the lane's REVIEW.md follow-ups 1-18.

## B525 walk-model-keep: LANDED 6f43f3f8e (lane 674008c57)
Owner reports: the chosen walking model fell back to Tidus after a chest, on Sin's platforms, after room changes and on
the Thunder Plains. The B483 gate ("revert at the first camera cut after control loss") is replaced by: a scene needs a
window open AND a present leader playing a non-field motion; the walker ends only without control, in the same room,
in such a scene. IsMinigame no longer counts reason 10 (Thunder Plains dodging, set only by kami00/kami03). muse-ember
lane, muse-ember-high review: land with follow-ups, harness/doc fixes only (encounter-tolerant walk legs, driven field
waits, fail-soft event legs). EditMode 454/457 (3 skip), event devsave 6 PASS (58 transitions), cutscene devsave 71
PASS, sweep 3/3 exact. Follow-ups: (a) sins04 chest/platform beats unexercised live (no devsave at map 204); (b) scene
hand-back pinned by tests only (devsave 71 had 0 leader frames); (c) the kami03 walk harness dies on random encounters,
not re-passed by the reviewer; (d) accepted trade-off: a hidden leader, or a field-table move with a window open, keeps
the walker on Tidus's skeleton; watch devsave-71-class scenes.

## B501 map-fog-walls: LANDED 67d506155 (lane 8bc81b369)
Owner reports (builds 219+): the map's fog was a flat slab that hid the walked corridor at an angle. Root cause after six
rounds: the fog volume's ground lookup took the pixel's NDC from the vertex shader (raw projection) while the rasterizer
used the GPU-flipped one, so walls sampled the mirrored pixel's ground; the fragment now reads SV_POSITION through one
formula shared by shader, census and tests. Opus-high review: land with follow-ups, 7 fixes (fog state ring recorded on
every draw in normal play → census only; no alloc/log per wall rebuild; one named wall-clear constant; NDC source pin
ignores layout; QuitCodes failing on a raw Application.Quit). 132/133 (1 skip); census 0/0 omeg00 + sins02 on Vulkan
and OpenGL (first OpenGL run); fog +0.03-0.07 ms GPU at 1080p and 4K, main flat, 0 B. Six game-frame PNGs the lane
committed were purged from its history before landing (the pre-purge backup ref was deleted after post-land).
Follow-ups: omeg01 Classic pitch-88 6-texel sliver; the booster-tap change is a self-test
timing workaround; devsave 105 sometimes loads the wrong room; one D3D census on a Windows build. Owner check 483.

## B530 lua-eval: LANDED a02e205f5 (lane 3600a484d)
Owner request 2026-12-18: run a throwaway Lua script in a running player with one command (`--lua-eval` dev builds
only; compiled out of release builds; a normal mod never sees `ffxu.dev`). glm54-high review: land with follow-ups,
fixes: a wait no longer holds the game's frame, a short memory read is an error (never zeros), a timeout names only its
own wait's error, screenshots 0600. 396/396; native 1103/0/4; live x-boss: 20 round trips (median 2.5 ms), waits,
pause/step, reads/writes, every refused script refused. Follow-ups: a real x-left run of the client's ssh path; shot
pixels unchecked; writes while paused wait ~60 host frames; a 50 ms budget stops at ~65 ms; session copies truncate
arrays past 64; BattleWinShortcut and StateOverlay still drain RequestResults() themselves. No owner check (dev tool).
  Lane B545 (lua-eval-followups) closed: paused writes (applied where the game parks, no update), the budget stop
  (within 5 ms; `over_ms` in the reply; an instruction-limit stop says so), session copies (whole to a 65536-byte cap,
  a cut marker and a log line), one answer drain for every caller (`RequestAnswers`: the shortcut, the F12 panel,
  the room graph and the host listen, the self-tests `Take`; a test reads every source file for a caller that reads
  the queue itself) and the x-left ssh run. Still open: shot pixels unchecked; answers carry no request id, so an
  "err ..." refusal is taken by every caller that waits; the call's own overhead around the slices (sandbox build, a
  few milliseconds, more when the garbage collector runs) is outside the budget and shows in `ms`, not `over_ms`.

## B512 battle-entry-effect: LANDED 40a881247 (lane 200efad82)
Owner reports (build 229, airship): the story-battle entry effect drew an inset white panel. BattleEntry decodes the
game's opus_encount5 records (lines from the middle to the ring end, fade on the texture coordinate only, kinds 1-3),
EntryPass is a zoom blur with a memory stepped per game update. muse-ember-high review: land with follow-ups, 2 fixes
(decoded line floats bound-checked, red test first; a per-update blur trace print guarded). 86/86; x-boss probes PASS
both looks + ×2 (white stage 35 updates at ×1 and ×2); sweep 3/3 exact; GPU +0.26 ms while playing, 0 when idle.
Follow-ups: the game's radial line shader and HD blur shaders (flat colours now); the trail keeps moving through a load
stall while the lines hold; ×4 live pace; native capture under --no-battle-entry still costs one call per update; a
native test for swirl() record offsets. Owner check 482.

## B536 exchange-stolen-autosale: LANDED 186499f80 (lane 873fc0843)
Owner reports 2026-12-18 02:59/03:02 (bika03): the Stolen card stayed in the gear exchange, and auto battle results
stopped at the exchange even with every won piece for sale. One rule (ExchangeCards.Shows) fades Stolen with gil/items;
the skip uses the screen's own mark lookup (WonGearMark), taps the list state's Done once, and logs the pieces left
behind. muse-ember lane, muse-ember review: land with follow-ups, 6 fix commits (bounds guard on partial won records,
TapsExchange accepts list state 0x20, stage 08 stages a real exchange); 332/333 (1 skip); live x-boss runs 6/7 PASS both
looks; batch 199. Follow-ups: the 16:9 openWhole panel-frame self-test check is flaky (0.0 px movement, no whole frame
found before the exchange) — rerun on ffxu-dev, then fix the settle window; a legend-weapon spoil marked for sale stops
at the game's notice (no wrong swap); an empty-name close log prints an empty suffix. Owner check 481.

## B535 capture-region-rooms: LANDED 96ac0add6 (lane 0014e303a)
URGENT owner report: the Arena helper's region window was empty in rooms whose event-map key differs from the
encounter region. Census of all 96 region fields, lookup moved onto B506's tracker; an unknown region picks nothing;
the unfolded heading and 10 fiends are drawn on screen at the default size (card cap 220→140, final 90/420), with a
drawn-bounds test in EditMode and the live self-test. muse-ember lane, muse-ember review: land with follow-ups, 4 fix
commits; 416/418 (known GC flake passes alone, 1 skip); batch 198. Follow-ups: EnemyEditorView LiveMapId uses the same
key; at the 260 px minimum height the list still scrolls; ~3 cards at default size (a taller default window is the
lever). Owner check 480.

## B519 ko-body-stays: LANDED deedd6d93 (lane da203aa47)
A KO'd member's body is held from the KO to the revive, through an aeon's summon and dismissal (KoBodyDraw +
RagdollDirector hold; StateView3D gate). Opus-high lane, muse-ember review: land with follow-ups, fix 4894a14d2 (a fall
outside the arena no longer lowers the shared floor); 163/163, one-KO run 7/7, two-KO run 8/9 (the kick check missed by
geometry); body proven present at the dismissal (clip2 upd 3519/3531/3565); batch 198. Follow-ups: F7 back to
Remastered while the aeon is out brings no body back; aeon KO, Escape and Change have no live legs; the HoldInView log
never fires; per-body floors; `--assume-focus`. Owner check 479.

## B510 voice-line-missing: LANDED 8354d9899 (lane 8ac720f06)
At ×2 and above a voice line bound to a window that closed before it started is released instead of playing late
under the next subtitle (native voice_cue guard on six host seams; --voice-log census). glm54 lane, muse-ember review:
land with follow-ups, no fixes; native voice_cue 18/18, EditMode 37/37; hiku08 ×2 24 reads / 23 starts, Cid voiced
once; ×1 read/start order identical line by line; batch 198. Follow-ups: root cause open (the window closes one tick
after it opens at ×2+), so a released line is subtitle-only; devsave 52's late cues 0x1ffba504/0x2002e5cb are never
bound by the guard; Brother's "Sin!" is never read at ×2/×4; AtelExecSoftWareReset asks every tick; only
Native_VoiceStandby_End standbys are watched. Owner check 478.
## B400 completionist: LANDED e4f17d38f (lane a3937489b)
A bundled Completionist mod (API 49): an Esc › Mods checklist of seven groups (aeons, airship destinations, primers,
celestial weapons, Dark Aeons, Jecht Spheres, arena captures) and a "what's left here" card on the airship
destination screen, from a native reader per group. Began on DeepSeek-Flash, moved to glm-5.3-flash; glm54-high
review: land with follow-ups, 20 fixes (aeons from the party save flags, airship ids from API 17, primers from B399's
guide, a half-powered celestial counts as held, Jecht Spheres from B485, arena slots from B506, no save reads in
plain play, stale notes, pad scroll); 418/418, live PASS; batch 197. Follow-ups: census the celestial and Dark Aeon
rows from the event scripts (they come from ff33 notes now). Owner check 474.

## B527 sin-water-load-flash: LANDED 751aeab50 (lane 18023776f)
Sin's water (sins00) no longer flashes flat or missing on a load: its animated FXDR sequence landed an update late;
it is now prefetched and decoded in step, with a reveal gate. muse-wonder lane; muse-ember-high review: land with
follow-ups, 1 fix acbc06209 (shared 12 ms budget, the Update/LateUpdate gate lag, bounded families); 223/223;
pendingTextures 31 → 0; batch 197. Follow-ups: F7 has no reveal hold; no live battle-return or plain room-change run;
the gate hold logged 0 times on the sins00 warp, so its 8 s cap is code-checked only. Owner check 475.

## B528 battle-free-cam: LANDED c388b3d1c (lane 7bff7d83d)
F toggles the free camera in battle and the camera bar gets a Free button; a command confirm never toggles it;
Controls off names the setting; the bar's label follows a rebind and clears the turn-order tags. muse-ember lane;
glm54-medium review: land with follow-ups, 5 fixes (focus-less button, behaviour tests); 126/126, live PASS;
batch 197. Follow-ups: no pad or keyboard-only path to Free; the setting dropped on some path (REVIEW.md); B497's
indicator disagrees with the bar; no live shot of the refused toast. Owner check 476.

## B533 fiend-plate-entry: LANDED 34bbe3d3a (lane cedefb481)
Fiend plates (Boss Bars and badges) start above their fiend from the first frame: the spawn pose had poisoned the
follow envelope in StepWorld, and plates off screen at entry are now held until placed. Fixed in the host, so every
follow group gains. muse-ember lane; muse-ember-high review: land with follow-ups, no code fixes; 96/96, red 4/5,
live 3 battles PASS; batch 197. Follow-up: the Flan shatter still swings the plate for about 4 frames.
Owner check 477.

## B506 arena-helper: LANDED ee13e1130 (lane 74dbacec9)
A bundled Arena Helper mod: a draggable, resizable window that does the arena keeper's job (regions, species,
creations, fiends with capture counts) and a field counter naming the room's region and its captures (API 45-50).
Region from a majority vote over the game's encounter data, keyed by the game's jump map, from an all-rooms census;
boss-only fields and maca01 hide. Capture Helper's old Region window migrates once. DeepSeek-Flash lane; muse-ember
review: land with follow-ups, 3 fixes (region keyed by the jump map so rooms rolling a neighbour's field resolve,
stale area names cleared, migration newline); 494/494 filtered, native 1085/0, x-boss counter + window legs PASS;
batch 195 skipped it (filter missed CaptureFloat/AbilitiesUnlearn), batch 196. Follow-ups: B535 dedupes its own
jump-map keying against this; window.lua "row N" fallback wording vs its docs; a folder settings.toml can override
the migrated saved file. Owner check 473.

## B511 menu-model-fixes: LANDED 347b53a1a (lane b225cd1d3)
The party chooser draws the whole party on one scale and one camera distance (the tallest member sets the frame),
Auron's two arms through the room's own submesh rule, and wedding Yuna's back feathers through the field's chain
builder (moved to shared code). glm54 lane; glm54 review: land with follow-ups, fixes incl. a reserve portrait's
chains moved twice and an idle loop seam taken for a cut; batch 195. Follow-ups (REVIEW.md 1-13): reserve chains live
run + test; loop-seam pop measured on real models; `MenuFigure.Build` timing; census developer saves for the other
mask branches; the chooser's 38-85 ms worst open frame is not the picker's own (≤5.9 ms), find whose; `shared.sh`
line 135 slot wait (build-tools owner); F7 with the chooser open; `--picker-closeup` takes the Remastered model only;
Classic wedding Yuna dark fragment at the hem from behind (lowest bones 9.96 below the soles); owner's call median
vs tallest (owner check 472); swaps measured on their own model. Owner check 472.

## B526 small-ui-fixes-6: LANDED 38e53f65d (lane 8b9dc0db8)
Four owner items from build 231: the lightning-strike window sits under the minimap and the minimap hides while it
or a held scene is up; Settings sliders ignore the mouse wheel; the Stolen card alone is wide enough for its name;
a desert cactuar autosave mark in bika* rooms. muse-wonder lane finished by muse-ember; Opus review: land with
follow-ups, 3 fixes (Stolen-only card width + name census, cactuar sheet off the main thread + level dedupe,
minimap under held scenes / setting off); batch 195. Follow-ups: under-minimap memory not reset on a room change;
slider wheel, Classic and resize reasoned not run live; live steal + gear in one battle (three columns) only by
census; Remastered bika start-up flake (diagnostics in place). B536 builds on its spoils layout. Owner check 471.

## B531 flora-near-shrink: LANDED a1f5d0d73 (lane 13c26401f)
The B295/B404 view-share shrink is gone from every flora layer (grass, bush, cover, detail, joint plant, underwater,
vine, crystal): drawn size varies only with the far fade; a piece at the lens dithers away in all three passes (no
shrink, no pop). Clearance stays with placement. muse-ember lane; muse-ember review: land with follow-ups, no fixes,
201/201, x-boss maca00 close-up series + klyt10 + bsyt00 PASS; crystals +0.31 ms GPU (pieces that used to shrink
away). Follow-ups: crystal facets read coarse at very close range (owner's B532 call); `--flora-legacy-b295` no
longer reproduces the old shrink. Owner check 470.

## B522 urn-helper-2: LANDED ac98dcc3f (lane 2788ed01b)
The Magic Urn helper lost the right urn after the first pick: the native `hit_mask` was read through the wrong worker
of each urn (the latch lives in m202 worker1 / m255 worker0), so it started at 16 and one good urn was never badged.
muse-ember lane; glm54-medium review: land with follow-ups, 3 fixes (hit_mask from the owning worker, red then green;
`ffxu.off` frees a removed handler's slot in ModHost (B62 latent bug); the TARGET poll runs only in urn battles, was
147 GC blocks per update in a fight). Native 1081/0/4, EditMode 395/395, x-boss urn-hit PASS; batch 194.
Follow-ups: (1) a mod cursor event (`target_changed`) to make TARGET pure event (about 23 GC blocks per update in the
fight today); (2) `ModHost.Handles` answers true for one dispatch after a cross-event `ffxu.off`; (3) owner's call: a
`rolled` flag so the mod shows nothing before the urns are rolled; (4) urn-hit harness keeps its old target after a
fight restart. Owner check 469.

## B521 watermark-nits: LANDED 5154593a7 (lane daed27f9b)
B494 watermark font prewarm review items 1-7: a re-attach after a mod reload rebuilds the layers, counts prepare their
digits, the warm report logs only with `--watermark-probe`, suffix labels placed where drawn, warm-up patience capped
(a word draws after 90 frames at any speed), warm flag drops when the font cache clears. glm54 lane; glm54-medium
review: land with follow-ups, one fix commit per wrong item, red shown against the pre-lane runtime; batch 194.
Follow-ups: `FindHudRoot` has no EditMode test; warm report/probe lines are live-only; the age>=90 gate keeps three
frames at its cap; B494 review item 8 untouched; a count changing while hidden is re-prepared each change. No owner
check (code only).

## B499 save-editor-3: LANDED 9e9a31f53 (lane 72de90efe)
The Save Editor's Equipment & Auto-Abilities page: each character's weapons and armour with their auto-abilities and
slot counts; refuses an auto-ability the piece already holds and a slot count below the last filled slot (in native
code); Close wins over a running redraw in all four Save Editor windows. Opus lane; Opus-high review: land with
follow-ups, 8 fixes. Native 1093/0/4 clippy clean, EditMode 428/428, live gear self-test on devsave 108 PASS; batch
192. Follow-ups in the lane's REVIEW.md (slot-count changes and clears live-only by tests; developer-save values before
gear read as the bonus alone until the first in-game load). Owner check 468.

## B488 underwater-ragdoll-cost: LANDED e71bf8a5f (lane 0e1115489)
Underwater KO bodies: a settled body sleeps and is drawn swaying (hips root turns alone within its joint limits) instead
of simulating each limb; falling 0.38 ms, lying 0.21 ms (was about 0.64), 0 B per frame on x-left. glm54 lane;
muse-ember review: land with follow-ups, no fixes. 112/112; landed by hand after an OWNER-CHECKS conflict; batch 194.
`--ragdoll-sway=sim` gives the old sway. Follow-ups: hips can still twist 5-9° past the joint limits (look decision).
Owner check 467.

## B520 free-cam-nits: LANDED eacfc97e8 (lane 071960ccb)
Follow-ups to B497 free-cam-keys: in Free, nothing pressed reaches the game, P included (P pauses/runs the game with the
camera still yours, toast says so); the pause take-back lives in GameHost.HoldPause, and a source-scan guard found and
removed two hand-rolled copies (FoliageRuntime, ModRuntime); P can't hold a Gameplay action (Controls refuses it,
Reset moves game actions off P); summaries say what Free does with input in battle; Controls note built once per
Refresh. muse-ember lane; glm54-medium review: land with follow-ups, 4 fixes (wiring tests through Update + real
GameInput.Poll tests, battle summaries, Controls note, take-back behaviour test). 97 filtered (96 + 1 inconclusive:
owner's player), full EditMode 6026/6071 0 fail, live battle-free-camera devsave 7 PASS; batch 191 post-land 99/99.
Follow-ups: (1) P in the very frame Free is first drawn can still reach the game (decide the camera mode before
GameHost polls); (2) once, on load, move a pre-B520 Gameplay binding off P; (3) CameraSummaryGuard bans phrases, a
rule-reading test would guard more; (4) tools/unity.sh: the reviewer's filtered run `UiOrderTests|RealDataIsolation`
ran the full suite, cause not found.

## B529 autofill-sweep-legs: LANDED 5750cf211 (lane 5e23ffb5b)
Owner reports (build 235): Auto-fill walked past side gains Move & Sweep would take, and with few S.Lv stopped at the
first stop. Auto-fill now plans each leg with PlanSweep (the Move & Sweep rule) so it lights every reachable node on
or beside its route; locks split a leg and use a key by B508's held >= locks rule. muse-ember lane; muse-ember review:
land with follow-ups, fixes: S.Lv was charged twice on 2+ segment legs (4e64865fb, red 0 lights -> green), unsplit
walk when the sweep costs more than held, keyed-route test (a5737bf59), and the owner's Stop/Esc toast now says
"Stopped" (2329706cf, owner check 456). Census saves 27 and 109: 0 left on route; plan 1.3-2.5 ms warm, on a worker.
Land conflict with B515 in SphereGridSelfTest (stats vs census modes) resolved by hand; batch 189 post-land.
Follow-ups: live run on a save with key spheres; census over more saves; a typed "Needs N S.Lv" refusal.

## B515 sphere-grid-stats: LANDED ffb08681a (lane e54aaac71)
A stats panel on the Sphere Grid (T or the Stats button): per character, what the grid can still give per stat
(nodes left, "+N left", lock lines, an "at most" Sphere-made note), expandable rows. muse-wonder lane (2 rounds);
muse-ember review: land with follow-ups, fixes: stats recompute keyed on a stats key, 0 B (2f1ca4bb2); the body
scrolls and the wheel no longer zooms the grid under it (efea0cc31); amount-0 kinds skipped; arrows set at
construction. EditMode 181/181; layout guard mutation-checked. Batch 187 POSTLAND OK. Owner check 465.
Follow-ups: pad binding for the toggle; stats strings through UiText + longest-language layout test; a scroll hint;
lock rows as remaining-only; a board-change counter instead of the per-frame stats key.

## B509 shop-lists: LANDED f1603aaaf (lane e5f8c4763)
Owner reports (build 229, airship shop): the shop hint wrote "Enter confirm" and "Z Sell Marked" as words; Sell
Marked slowed down whenever the walk scrolled the page; Page Up/Down stopped one page short of both ends (rows 2-9
shown, Page Up did nothing). Hints are `HintLine` templates drawn as key badges, with a census test that no hint
literal names a bare key. `ListPager` is one paging rule: a page moves FFXU's window by its own rows, past an end the
window is the full first or last page, and the game's cursor is walked there by page taps or steps (no cursor
write). Shop batch, Equipment and the Items gear list use it. glm54-medium review: land with follow-ups, 4 fix
commits (cursor outside a wheel-scrolled page, page key mid-walk retargets instead of reaching the game, held page
dropped on a short walk or a resize, quiet page taps in all drivers, battle-end hints badged). Live x-boss devsave 55:
page down/up 6 taps 4.42 s to both ends; batch 30 rows 13.91 s (0.46 s a row). Batch 186 POSTLAND OK. Owner check
464. Follow-ups:
1. Two-column game lists (Items usable, Abilities, Overdrive) and target windows still take the raw page key.
2. Items, Abilities, ExtraMenus, PartyPicker and Arena hints write Confirm and Back as words while Shop and
   Equipment use badges: badge them all and extend the census.
3. No live self-test for the Equipment and Items page key (tests and reading only).
4. A 37-row batch is not live (devsave 55 has 40 sellable, 30 marked).
5. Self-test per-row tap counts can lag a row.

## B514 walk-model-yuna: LANDED 2567e6dbf (lane af0fea199)
Owner reports (build 229): Yuna as the walking model walked with Tidus's gait and idle legs, her hair didn't move with
the wedding skin, and her dress went through the floor in 2D rooms. A walking model now plays its own character's
walk, run and turn moves when it has them (party c001-c007; Rikku has no turns, so she keeps the retarget), else the
leader's motion through the retarget rig; hair springs on every model with hair; cloth chains feel the body's motion
(body damping, air drag, origin-speed cap), so skirts and belts trail when running; a floor pass hides the parts below
a rebuilt 2D room's walk floor. Flags switch each part off (`--no-walk-own-moves` and others). Opus lane; Opus-high
review: land with follow-ups, 1 fix (8115da3c2: the wall self-test passed a leader that never moved; new WallRunMeter
with a 2-unit travel floor and jump filter, 5 tests from the lane's own logs). Full EditMode 5945, 0 failed; sweep
7/15/27 3/3 exact; 3D room cost within noise. Batch 185 POSTLAND OK 337/363 (26 skip). Owner check 463. Follow-ups:
1. The floor pass hides with the 0.5-alpha skirt, about 5.8 units past the walk mesh: hide with the core or inner
   collar only, or check one ledge room.
2. `WalkFloor.TryPlaneUnder` is an O(n) triangle scan per drape actor per Tick; add a grid for big walk meshes.
3. `RetargetClipPose.TryCreate` is retried every frame for a pair that can't be made; remember the failure.
4. Watch the FFX-2 skirt (B507) walking with body damping live (tests pass on the merge).

## B503 decal-flicker: LANDED 8ba1bc959 (lane 9c86a8e4f)
Owner report (build 219, Remastered): an Omega Ruins wall glyph flickers and clips as the Third camera moves. This
round lands the probe only: `--selftest-decal-flicker` with an owner-pose mode and a third mode, two test hooks
(`EffectDrawView.TestHide`, `CameraModes.PinOrbitForTest`; one bool read per draw / two per Third frame when off) and
the near-plane rule tests; the near-for-coplanar branch stays parked on `lane/decal-flicker-nearfor-coplanar`.
Opus lane; glm54-medium review: land with follow-ups, 13 fixes, 12 tests (hooks cleared on destroy, isolation reset
in RealDataIsolation, dead DepthBufferStep removed). Lead resolved the RealDataIsolation conflict with B497 (both
resets kept). Batch 184 POSTLAND OK 5992/6035 (43 skip). No owner check (nothing player-visible). Follow-ups:
1. Live run: the contrast probe's positive control (third-mode line must come back inconclusive or with a real
   whole-frame change); until then what draws the omeg00 glyph is open and the parked branch undecided.
2. Live run: third mode on the landed tree; if the 0.25-unit posed-orbit tolerance is too tight the run FAILs on the pin.
3. Live run: the owner's state with the glyph glow on.
4. Third mode has no brightness gate; calibrate one from the logged disc glyph px.
5. Move the lane's census scripts into tools/.

## B507 x2-yuna: LANDED 343408ada (lane 61ae7c2e4)
Owner reports (12-17): FFX-2 Gunner Yuna (x2_c001) had a lump on her crown, her skirt and rope passed through her
legs when walking, and her hair tail snapped to the other shoulder in idle. General rules for every swapped model: a
skull rule drops chain links inside 1.2 skull radii (crown error x2_c001 0.291 -> 0.017, x2_c201/c026/c202 too),
unmapped runs keep real cloth, and a skin pass pushes skin samples out of the legs (<=768 samples, 0 B/frame). Opus
lane; Opus-high review: land with follow-ups, 1 fix (3c20696e9: a link pushes only skin it has leverage on, so skin at
a chain's pivot no longer swings Auron's coat; red test first) and the census now covers c002/c003/c006/c007 on
Tidus's walk. Cost +0.04 ms main, GPU flat. Batch 182 POSTLAND OK 296/320 (24 skip). Owner check 462. Follow-ups:
1. Lulu (c006) on Tidus's walk: walk depth 0.665 -> 0.938 (belt skin past the shin's axis pushed out the near side).
   Push along the side the sample came from; then lower the c006 WalkDepthLimit ratchet from 0.96 to about 0.70.
2. The skull rule drops c007's braid joints 80-83, so the Hair.0.1 strand swings less; keep joints below the skull's
   lower half.
3. x2_c026's ponytail keeps the rigid 97->98 segment.
4. No Tick allocation test covers the skin pass (add one to AllocationWindowsRuleTests or the cloth tests).
5. Add an explicit NaN guard on skin points (safe today only because the comparison fails on NaN).

## B404 macalania-flora: LANDED d657b0095 (lane b91b611d7)
Owner reports (builds 195-201): Macalania's vines didn't fit, and Baaj underwater and Moonflow needed their own flora.
Per-region flora sets picked by a reusable scene classifier (region, not room). Macalania gets crystal leaves, sprays,
shards, motes and thin crystal strands. Each piece wears a window cut from the room's own crystal and leaf textures,
lit toward the room's crystal-card light (`FloraCrystal` shader, DepthNormals for SSAO). Cost in mcfr00: GPU
2.451 -> 2.660 ms, main 2.14 -> 2.26 ms; the worker takes 61-247 ms, off the main thread. Kilika klyt01 is unchanged.
Opus lane, 4 look rounds after lead looks; Opus-high review: land with follow-ups, 3 fixes (FloatSort median + nullable
guard, crystal rim NaN, census recomputed by the shipped C# classifier). Batch 131 POSTLAND OK 5974/6016 (0 fail, 42
skip). Owner check 461. Follow-ups:
1. **Baaj underwater and Moonflow are not done** (named in the brief): add region entries and sets; Baaj needs an
   underwater variant of FloraCrystal or of the region set.
2. Run the classifier at runtime for every region, not only regions with a set, so others can reuse it.
3. FloraCrystal has no ShadowCaster pass (no map shadow).
4. mcfr04 shards behind the save sphere are dark (0.75x); mcfr00 sprays in front of the sphere's glow read dark.
5. scene-census.py should store hue unrounded, or the census test keeps its 0.1 edge allowance.

## B518 save-editor-5: LANDED 3182e5ec6 (lane 05965b224)
Save editor slice 5, blitzball: each team's players, levels (1..99, tech slots follow 3/7/12/20/30), learned techs by
name (pages 1/2), the five equipped techs, team sizes; typed, queued edits at the frame boundary, refused during a
blitzball game. Mod API 47 (`ffxu.save.blitzball`, `ffxu.cheats.save_blitz_*`). DeepSeek-Flash lane, finished by
muse-ember-1.1; Opus-high review: land with follow-ups, 1 fix (8d4d95205: a click just after a pick acted on the new
player; handlers now take the drawn player and slot; red test first). Batch 130 POSTLAND OK 5898/5939 (0 fail).
Owner check 460. Follow-ups:
1. Slice 2 has the same stale-press bug: `toggle_ability(a)` (main.lua ~699) and the stat steps read the live
   `attr.chr`; pass the drawn character into the handler.
2. Toasts over mod windows: move the pickup feed clear of an open mod window, or let mods place their toasts (also
   raised by save-editor-4's review).
3. Optional: when a level goes down, clear equipped bytes past the new slot count (inert today, as in the game).

## B494 watermark-font-prewarm: LANDED 09426d040 (lane 8f582a0dd)
B491 follow-up: the first FINAL FORM frames allocated up to 4.98 MB and took 18-33 ms of main-thread work. A watermark
font declared by a mod HUD is now made and its characters added before the watermark first shows, under a 0.75 ms
per-frame budget, and the label is prepared ahead. Placing frame 20-23 -> 6.6-14.3 ms; the watermark's own draw costs
0.05 ms and 0 B. glm54 lane; glm54-medium review: land with follow-ups, 5 fixes and 6 tests. Batch 129 POSTLAND OK
5892/5933 (0 fail). Owner check 459. Follow-ups 1-7 -> B521 watermark-nits (muse-ember, running): re-attach test, a
counting watermark's own label, diagnostics behind a flag, prepare at drawX, a cap on the gate's patience, end the warm
scan, remove `_probe`. Item 8 (the blur's first draw) stays here.

## B497 free-cam-keys: LANDED 81a354032 (lane 858fb5dc5)
Owner requests (2026-12-17): F toggles the free camera in the field (holds the game; P pauses and resumes while Free
is drawn, with a "[P] game paused" toast) and in a battle (never holds the battle; a toast names the key while the
camera controls are on). Opus-high lane; glm54-medium review: land with follow-ups, 3 fixes (FFXU's own list helpers
walked the game's lists while the camera had the keys; a refused hold handled two ways; the bar's Auto lit under the
free camera). Batch 129 POSTLAND OK 5892/5933 (0 fail; the BossBarsApi14 zero-bytes failure in batch 128 was a flake).
Owner check 458. Follow-ups 2, 3, 4, 5, 7 -> B520 free-cam-nits (muse-ember, running). Owner decisions (not in B520):
1. Free entered in a battle another way (operations Mode row, `--camera=free`, a self-test's `Ask(Free)`) still holds
   the battle; F's rule doesn't apply. Should "battle keeps running" hold for every way in? RagdollSelfTest relies on
   the hold for its afloat stage.
6. Field Free with P letting the game run through a room change: the camera stays where it was until F. The owner may
   want Free to return to the game's camera on a room change or load.
8. Not checked live: P with the battle camera controls off; no Classic-look pictures of the toasts.

## B492 message-mark-nits: LANDED 0c26a8102 (lane cfd02235b)
B461 follow-ups 3, 7, 9. The next-page mark fades from its own per-window phase and releases its texture on teardown
(4da33e15a); the results frame ring is written only while `BattleEndView.LogFrames` is on (dev self-test only;
44.4-45.1 ns a frame before, nothing after) (7083ee9e7); `tools/check-test-filter.py` + 18 tool tests +
docs/dev-tools.md: fails when a lane's EditMode filter leaves out a test class the branch changed (41c46a899,
0dcf22793). Opus-medium review: land with follow-ups, fix 094454d94 (the check ignores the user's git diff settings,
which had made it pass everything; PlayMode classes no longer count against an EditMode filter). Review 284/284,
tools 18/18; lane whole EditMode 5781/5822 (41 skip), live gear-exchange PASS. Owner check 447. Follow-ups:
1. Wire the check into the lane PROMPT template, RULES and land-batch.sh (lead).
2. The tool found a second B461 miss: `SettingsChoiceGroupsTests` (+87 lines) never ran under its lane filter (only in
   full-suite post-lands).
3. Known limits: inherited tests count only if the base class changed; `partial` classes by their test-holding parts.

## B489 results-chest-flag: BLOCKED, nothing landed (lane report 26ed431e6, evidence .scratch/landed/results-chest-flag)
B461 follow-up 2 (an empty battle's results read as a chest's exchange). The game's `g_AtelMenuOtakaraFlag` does not
tell a chest from a battle: it reads 0 the whole time a real chest's exchange shows (devsave 32, Mi'ihen Highroad
worker 25, bag full, two runs) and 0 on a battle's results (devsave 79). The port sets it only in the battle end
callback's queue (after `MS_BATTLE_FREE`, or script native 0xc024) and the event loader's done step clears it, so it
marks "the battle end callback ran", not which screen is up. With "flag wins", real chests were titled "Battle
results". The lane reverted everything (no FXBV version 7, no ABI bump; B461's content rule and tests stay).
Follow-up: find a real "a battle stands behind the results" signal: who started the exchange screen (a field
script's treasure native vs `TkBtlEndCtrl`), or the battle module still allocated while it shows. The chest sweep
(`chest-sweep.patch`, recipe in the report) reaches a full-bag equipment chest on devsave 32.
- B437 option B (owner check 439, 2026-12-17): the owner said no; keep the original look. No cut-outs for painted
  counters; the 20-room option is closed.

## B491 boss-bars-nits: LANDED d260d0539 (lane 9cd1eb44a)
B429 follow-ups 2, 3, 5, 9. The FINAL FORM watermark box is padded by its outer ring and text shadow, derived from
the same values the drawing uses (39d063b79); a test pins the bundled Cinzel font's advance table to its `hmtx`
(f0c74ed10); the boss plate's name path allocates 0 B per update at 720p and 1080p (d11b2bd5a); the self-test logs a
per-phase hitch line (c6b635b60). Opus-medium review: land with follow-ups, fixes 4ebdd04ce (a reused label whose
pad changed at the same place kept the old offset) and f981b32f2 (dropped the lane's boot warm-up of the two UI
filter shaders: it warmed only no-keyword variants, cost 1.1-13.6 ms at boot and bought nothing; first frames
18-33 ms with or without). Review 90/90; batch 114 post-land compile ok, EditMode 89/90 with one inconclusive (TextCoreTestFonts: the owner's
live player saved its settings mid-test), which passed alone 7/7. Owner check 448. Follow-ups:
1. The watermark's first-use hitch (207 KB on its first frame, 4.98 MB on its 8th, 18-33 ms main work): measured and
   fixed in lane B494. The hitch line's recorders ran 5 frames late, so the "4th frame" was the frame the word was
   placed on, and it paid two first uses: the font's glyphs (the smaller part) and the label's first layout and draw
   (the larger). The 4.98 MB is not the watermark's: a ~64 KB allocation that is not the watermark's either (its draw
   takes 0 B) lands 0 to 8 frames after the word in all ten runs with frame-by-frame rows, and the 4.98 MB lands the
   frame after it in the two whose rows reach it.
   The HUD now warms the font from the declaration and, on a quiet frame, draws
   the label once unseen while the battle loads: the placed frame went from 20.4-22.6 to 6.6-14.3 ms of main work and
   from 137-143 to 67-132 KB (x-boss headless, 3 runs each), of which the watermark's own draw is 0.05 ms and 0 B;
   with only the font warmed it is 18.0 ms. The preparation's own frame at battle start took 21.0 / 26.2 / 71.6 ms of
   main work (2.3-2.9 ms and 61 KB the HUD's own), where the same moment without it takes 35.3 / 42.3 / 56.9 ms: the
   game loads in those frames. Left: the first visible frame's other 67 KB, which is not the watermark's draw.
2. The blur's cost while the watermark shows was not measured.

## B490 devboot-sphere-totals: LANDED 144b28285 (lane f80f3ff11)
B484 follow-up 1 (closes it). A developer save's boot (`--devsave=N`) runs the game's own load-path rebuild
(`eiAbmParaGet`: ability map, node sums, `MsSetSaveParam` for all eighteen) on the frame after the developers' loader
copies the block, as the first frame-job observer (native devboot.rs, 3 calls in game.rs); in battle it waits up to
600 frames then gives up with a line. Devsave 108: Tidus Strength before gear 15 -> 55, max HP 520 -> 4420 (same as
an in-game load). SaveEditorAttributesSelfTest now teaches a non-grid ability before forgetting it (grid-taught ones
correctly can't be forgotten now). Opus-high review: land with follow-ups, no fixes; native 1057/0/4, EditMode 55/55,
live x-boss devsave 108 + devsave 7 smoke PASS. Follow-ups:
1. `--shadow` CompareParty compares the save file's max HP/stats with the live party: after the rebuild saves like
   108 differ (4420 live vs 4520 file); compare after the same rebuild or skip derived stats.
2. A dev-save request now gives two RequestResults lines (load + rebuilt); tag the second or log it only
   (RoomWarpSelfTest keeps the last line).
3. Add `--selftest-save-editor-attributes --devsave=108` to release.sh's checks (a late-save check).


## B493 menu-open-confirm: LANDED 0aaf95cc4 (lane 945c29d43)
B491 follow-up. tools/release.sh `menu_open_verdict`: when both x-boss menu-open tries failed only the open timing gate
(and x-boss was neither busy nor held), the brief's bench runs once on `x-left --exclusive`; a pass is a WARN line with
cold/warm ms, one flakes.txt line and rc 0; FAIL/crash/timeout/no PASS line keeps rc 1 and says why. Busy/held WARN
paths unchanged. New tools/tests/test_release_menu_open.sh (7 cases). Opus-medium review: land with follow-ups, fix
e0ce0db6c (confirm only when BOTH tries failed only the open gate; stale try-1 log dropped; 2 new tests, mutations
14/14 + 2). Follow-ups:
1. No confirm has run live yet: read the first such release's `menu-open.summary`.
2. After a menu-open WARN the end-of-release table still prints x-boss's FAIL line.
3. A confirm can wait on x-left's GPU lock (slower release, not a failure).

## B495 brand-crumb: LANDED fc7f59276 (lane acf977818)
Owner request 12-17: the project's name stylized, `FFX|Unity` alone on the Esc/Settings root page, `FFX|U` when more
crumbs follow (decided inside ShellHeader.Crumbs, so every shell page gets it); setup wordmark long form. MiniMax-flash
lane; lead review: land with follow-ups, no fixes (119/119, live esc-shell PASS, lead looked at the pictures, including
the first-run setup screen's FFX|Unity wordmark). Owner check 449. No open follow-ups.

## B496 devboot-followups: LANDED 44e626106 (lane c918a95ed)
B490 follow-ups 1 and 2 (closes them; 3 is B500 release-checks-2). (A) `--shadow` saveLoad on a developer-save boot
no longer compares the six party fields the rebuild writes (max HP/MP, stats, merged commands, current HP/MP clamped):
they are unsupported with a MsSetSaveParam reason; every other party field is still compared. (B) The rebuild's three
native lines start `devboot: ` and `FfxGame.RequestResults()` drops them centrally, so every reader gets request
answers only (RoomWarpSelfTest, ShadowHarness, ...). Red tests first (native + EditMode). glm-5.3-flash lane (moved
from DeepSeek-Flash); lead review: land with follow-ups, no fixes. Native 1058/0/4, EditMode 143/143; live devsave 108
shadow 72919/72919 match (saveLoad 366/366), attributes + devsave 7 smoke PASS. Follow-ups:
1. `docs/dev-tools.md` may still quote the un-prefixed rebuild line.
2. Log greps for the rebuild line: it is now `ffx: devboot: ...`, not an `ffx: request:` line.

## B517 soundtrack-toggle: LANDED 54c0202b1 (lane d0106587f)
Owner idea: switch the soundtrack (Arranged / Original) from FFXU's settings, even mid-fight. Native `soundtrack.rs`
writes the game's byte `g_SaveData+0x5ec` and calls `iMusicRefreshBgmType` once at the frame boundary (save editor's
ticket queue); refused on no game, title, opening, loading screen and movie. Settings › Audio row; steps made while a
switch runs are queued and settle on the last choice. DeepSeek-Flash lane, finished by muse-ember-1.1; lead review:
land with follow-ups, 1 fix (third rapid step was dropped; fail-first test 3a315ca3d, fix 817e973c4). Native 1063/0/4,
EditMode 72/72 (lane), post-land 169/169; live x-boss field + Garuda both ways. Owner check 455. Follow-ups:
1. No Lua API for the soundtrack (the setting belongs to the save); add one only when a mod needs it.

## B516 magic-urn-helper: LANDED 050febb66 (lane 3086757c8)
Owner idea: mark the right Magic Urn in the Cavern of the Stolen Fayth urn fights (`nagi05_06`, `nagi05_50`). Bundled
cheat mod `magic-urn-helper` (off by default) on mod API 46 (`ffxu.state.magic_urn`: scene, pick, outcome, hit_mask;
`magic_urn` event on change). Rule from the game's scripts: pick 1..4 -> the real urn (slot 20) while alive and un-hit;
pick 0 -> the lowest living un-hit copy (21..24); the trap (20 + pick) is never marked; a hit urn is spent. Hit latches
read live (m202 worker1 v4 = storage 3 +0x10, m255 worker0 v8 = +0xc; battle workers by actor byte w+0xc0, storage 3
via u32[w+0xb8]). DeepSeek-Flash lane, finished by muse-ember-1.1; lead review: land with follow-ups, fix round
(pick-0 lowest copy, spent urns). Native magic_urn 5/5, EditMode 385/385, post-land 392/392; live x-boss nagi05_06 pick 4 badge on
Magic Urn A, gone after the hit (pictures checked). Owner check 457. Follow-ups:
1. pick 0 with the badge moving to a second copy has no live run (EditMode covers it).
2. `is_hit` in main.lua reads badly (`mask ~= math.floor(mask) == false`); correct, tidy when next touched.

## B508 sphere-autofill: LANDED 44c504858 (lane 4c28667cf)
Auto-fill on the Sphere Grid: planner off the UI thread over a board snapshot, allow-list of spheres (ordinary
activators + keys), keys spent only when held >= locks of that level and only for more gains; driver stamps the board
before and after every operation and stops on divergence. glm54 review: land with follow-ups, 1 fix (stops and refusals
said "Sweep", 005e65ff2 with failing test ef124a0ac). 171/171. Owner check 456. Follow-ups:
1. Keyed route never run live (no save needed a key): owner check 456 (a).
2. Plan time with many openable locks: the drop-each-key loop is up to k^2 searches and a cancelled plan runs to its
   end in the background; measure, then cap the loop and add a cancellation flag if slow.
3. The Stop button now toasts "Cancelled" (was "Stopped"); owner's call (check 456).
4. Pause is shown only for Auto-fill; Move & Sweep could use it too (`TogglePause` allows it).

## B505 slider-control: LANDED 53f5f8c71 (lane b471dd4b6)
Owner report (build 227): sliders were hard to grab and ugly; wanted click-anywhere, a bigger knob, a bar half the
knob's height, and typed values (click the value or Ctrl+click). One shared `PcMenuSlider` now drives every Settings
slider (Audio, Interface scale, Subtitle size); no other value slider exists in Runtime/UI or the Lua mod UI. Interface
scale keeps its log positions, stops and apply-on-release. 26 failing-first tests + live self-test on x-boss at
1280x720 and 2974x1338 (Ctrl press synthesized, labelled). DeepSeek-Flash then glm-5.3-flash lane; Opus-medium review:
land with follow-ups, 2 fixes (36cb30694: Space/C typed into the field applied it, since Confirm includes them; two
value fields could be open at once). 436/437 (1 skip). Owner check 454. Follow-ups:
1. Rerun `--selftest-slider-control` on x-boss with the next build (the review fix changed key routing, not re-run live).
2. Clear the static `_openEntry` on detach (harmless stale reference today).

## B502 aeon-ko-body: LANDED 0498037d3 (lane 532bde146)
Owner report: a KO'd member's body vanished when an aeon was summoned. Cause: the game itself hides the whole party at
a summon (hidden flag 0x12, alpha 0); StateView3D's KeepShown still applied ActorFader alpha, so the body fades out
with the party and comes back with it, which matches the game. The lane's Retain/rebind change in RagdollDirector was
reverted by the Opus-high review (1c0c354e9): Hold binds only weapons so Retain/Rebind ping-ponged every frame, it
reused pooled-node bones, and Reach(false) is not a pause; the lane's 12 runs logged 0 kept/rebound lines. What lands:
`AeonKoSelfTest` body mode (+393, deliberate taps, retap guard cap 4 -> 5). DeepSeek-Flash then glm-5.3-flash lane;
review: land with follow-ups. Batch 123 POSTLAND OK. Owner check 453. Follow-ups:
1. Live-log a Change/Escape of a KO'd member (only the summon path was run live).
2. Owner's call (2026-12-17): yes, keep the body on the field and let aeons/Yuna's run push it -> B519 ko-body-stays.
3. AeonKoSelfTest doc comment (l.23-27) still describes the reverted director change.

## B513 face-shadow-stripes: LANDED 4634446b1 (lane a34421a4b)
Owner report: fine diagonal stripes on faces in Remastered. Cause: URP SSAO's InterleavedGradientNoise per-tap phase
aliases to a 9.69 px diagonal (predicted 0.09025/-0.05010 cycles/px, measured 0.0905/-0.0500); shadow bias,
resolution and directional shadows ruled out. Fix: `Look/AmbientOcclusion/StableSSAO.shader` (URP's SSAO with only
the tap phase replaced by a stratified 4x+7y mod 16 pattern, fixed per frame), set as the URP global settings' SSAO
shader; every receiver, not just faces. Guard test checks the real material, compile and pass order by index;
`tools/check-ao-stripes.py` picture probe. Cheek amplitude .2134 -> .0617 (limit .12); cost flat; 5801/0/41,
sweep 3/3. gpt-6.3-astra lane, lead review: land with follow-ups, no fixes. Batch 122b POSTLAND OK 55/55.
Owner check 452. Follow-ups:
1. Owner to recheck the exact cinematic (the lane used devsave 106 + model-detail camera).
2. On URP upgrades, recheck the noise call in `PickSamplePoint` (the test catches pass order, not the call site).

## B504 results-open-glass: LANDED 11f6d9e75 (lane 4e625eff1)
Owner report (build 227): the battle-results panel was mostly see-through until the S.Lv rows filled in (the root
was held at opacity 0 for up to 0.6 s, then the whole panel faded). BattleEndView now draws the root at 1 from the
first frame; only the content fades in over 0.26 s (`ApplyContentOpacity`); `GlassHoldsText` rule, a
`panel-alpha.csv` clip log for `--results-glass-clip=`. Live: glass 0.012 -> 1.000 on the first frame, both looks.
glm-5.3-flash lane (began on DeepSeek-Flash), lead review: one fix 8b541f290 (a close inside the fade-in started the
close fade from the content's value, a one-frame darker jump; now from the root's drawn opacity, fail-first
1.000 -> 0.218). Batch 121 POSTLAND OK 247/247. Owner check 451. No follow-ups.

## B500 release-checks-2: LANDED 8f6c036ed (lane 89b5e3e32)
B490 follow-up 3 + B493 follow-up 2. tools/release.sh: a sixth check, `save-editor` on x-left (the save-editor
attributes self-test; needs `--mods --language=en`); one `$keep/NAME.state` per check (set_check_state) read by both
the summary and the end table, so a menu-open WARN no longer prints x-boss's FAIL row; named verdict lines
`ffx selftest NAME: PASS|FAIL` accepted. New tools/tests/test_release_checks_table.sh (5 cases). glm-5.3-flash lane,
glm54-medium review: land with follow-ups, fix 3a393b352 (a verdict word must stand alone: `PASSING`/`FAILED` detail
lines are not verdicts; one rule shared with the menu-open confirm) + docs 0773e6b35. Follow-ups:
1. The save-editor check has run live only on x-boss (22 s): read build 231's `save-editor` row on x-left;
   `FFXU_RELEASE_SKIP=save-editor` drops it for one build.
2. Seven named self-tests log `ffx selftest NAME PASS: ...` (space, no colon); if one joins the checks, widen the
   verdict regex (release.sh:365/:373) first (today it would fail safe).
3. The table reads `FAIL (no result line)` for a timeout after a PASS line; a reason in the state would show why.

## B498 subtitle-speaker-badge: LANDED 0e99e1cd3 (lane 3e8cde3a2)
Owner request 12-17: "Subtitle speaker" default Badge (MessageView.SubtitleNameStyleDefault, also the out-of-range
fallback); SubtitleNameStyleVersion migration moves an old file's 0 (Tinted) to Badge once, other picks kept.
5 tests (SubtitleNameStyleTests), 215/215. DeepSeek-Flash lane (trial), lead review: land, no fixes. Owner check 450.

## B503 follow-up: nearfor-coplanar branch parked (branch lane/decal-flicker-nearfor-coplanar @ 27f86f961)
Split out of the decal-flicker lane (reverts 3d44f9ebe/2ac8a1b4b/47ed0e24a/208134747, tests 17eba0ca4): NearFor (own
modes draw with the scene's near, 32b4e0535) and CoplanarBias (ranked coplanar layers keep the game's draw order via
ClassicSurface.hlsl, 2cca9c568 + 7fadbe40a + 4c3110d9b) live on that branch, local only — class-proven (census: 180
rooms, 25,832 ranked clusters, fail-first tests + ordered-drawing fix; the census scripts and outputs are in the
lane's ignored scratch, kept under `.scratch/landed/decal-flicker/`, not tracked) but **live-neutral so far**: round 6
measured with the Third camera pinned at the owner's pose (OpenGLCore, ×2; the glyph's glow off, unlike the owner's
frame) and the still-camera disc flicker is ~0 in every column (before-glcore near 0.5: 0.01/3 px/frame; after-glcore
near 1.0: 0.00/0; after-vulkan: 0.01/1; owner-glcore: 0.00/0). What draws the omeg00 glyph is not settled: hiding
every effect draw changed no pixel in the probe's frames, but that probe read its hidden frame before it rendered
(review 2026-12-17), and the census finds 12,188 coplanar pairs in omeg00. Revive this branch if a real coplanar
z-fight ever reproduces; the glcore depth-step numbers (near 0.5 vs 1.0 at far 65536) are in
`.scratch/decal-flicker/REPORT.md` (B503 round 6).
