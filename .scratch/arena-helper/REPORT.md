ready a9931ae39

# B506 arena-helper — REPORT

Lane branch `lane/arena-helper` in worktree `/data/projects/ffx-unity-wt/arena-helper`. The Arena
window (regions/species/creations, resizable, API 45) + the Region counter chip; capture-helper keeps
battle effects. Everything below is what was verified and how; anything not run is named as such.

## Slices

| Slice | Commit | What |
|---|---|---|
| 1 | becb9a8f6 | Mod API 45: resizable mod windows (`resizable/min_width/min_height/max_width` window spec, grip, clamp, remember), plus the window spec plumbing the arena mod needs |
| 2a | aef94ba21 | Native keeper-area-names read (`ffxu_editor_arena_help`), C# join, Lua `ffxu.state.arena.names` / `ffxu.state.arena.area_names` (read-only tables, versioned push) |
| 2 | 78bca0a13→recommit | Bundled mod `arena-helper` (window.lua + counter.lua + main.lua), off by default |
| 3 | ee76e7d39 | capture-helper's Region window migrated to the Arena window; region.lua deleted; 12 new tests |
| 5 | 3201075c3 + 7554f8228 + 0b7431ac2 + 0a12956ca | Live self-test `--selftest-arena-helper=window|counter` + `--arena-cost`, ModRuntime.ResizeWindowForTest, docs bullet; rewritten after run 1 and fixed twice after matrix2 (see Live-run story) |

## Checks run

- EditMode full/filtered per slice (counts below). Wrapper PID waited on before parsing XML.
- `tools/unity.sh check` after every C# change (compile).
- check-test-filter (tools/check-test-filter.py) on the committed tree: selects all 6 changed classes — ok.
- Native gates (slice 2a): clippy / test / build / install-unity ran at aef94ba21; the installed
  `libffx_unity_core.so` contains the export (`strings … | grep -c ffxu_editor_arena_help` = 2).
- Live runs on x-boss via `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/arena-helper tools/xleft.sh --host x-boss run --headless --fresh --mods --assume-focus --mute` (devsave via `--devsave=82`), 8-run
  matrix: counter/window × 1280x720/2974x1338 × remaster/classic, sequential, one player at a time.
  Final live evidence (self-test PASS lines, exact; both sizes 1280x720 and 2974x1338, remaster
  and classic):
  - Counter runs vs 74a38ccda (matrix4, `--arena-cost=6`, devsave 82) — 4/4 PASS, identical
    line each: `counter 'Calm Lands' at the start (map 223), 'Mi'ihen Highroad' (area 3, 0/8)
    at the region room (map 116), 'hidden' at the Monster Arena (map 307) — each matches the
    state`. Stamps: m4-cnt-1280-rem 20261217-215002-1469276, m4-cnt-2974-rem 20261217-215121-1536220,
    m4-cnt-1280-cla 20261217-215329-1629659, m4-cnt-2974-cla 20261217-215431-1673736; plus the
    confirming run fix-cnt-1280-rem 20261217-214522-1272932 (same PASS line) before them.
  - Window runs vs f4c6caed8 (matrix5, cost 0) — 4/4 PASS, identical line each: `window
    260x320 → 460x420 → 220x160 at (0,56), tabs species+creations active, first region card 4
    fiend rows`. Stamps: m5-win-1280-rem 20261217-224353-3799958, m5-win-2974-rem
    20261217-224418-3816055, m5-win-1280-cla 20261217-224444-3832978, m5-win-2974-cla
    20261217-224508-3849478. Every run's log carries `resized to 460x420 at 0,56` then `resized
    to 220x160 at 0,56` (the pre-fix player landed at 268x420 — see the matrix4 story), each
    run's `run-*.log` first line names `synced from f4c6caed8`, and all 6 pictures per run were
    fetched (24 files, one per stamp under `.scratch/xleft/<STAMP>/data/arena-shots/`).
  - Sent-back round vs 241140ea6 + 5b88d8ded (matrix6, cost 0, devsave 82): EditMode
    `ArenaHelper` filter 15/15 leaves PASS twice — clean run unity-EditMode.zYrCD31A.xml
    (top-level result=Passed) and, after the min_height bump, unity-EditMode.JUOQbJet.xml
    (all 15 leaves passed, failed=0; that run's top-level Failed(Child) is the
    RealDataIsolation fixture TearDown Inconclusive: a foreign live player PID 2496191 held
    the real data folder — the known environmental artifact, not a failure; it was still
    running, so a lone rerun could not clear it and none was taken). Counter runs 4/4 PASS
    (each logs the full keeper name, the chip sizing to its text, the agency hidden, 4
    pictures): stamps m6-cnt-1280-rem 20261218-013402-2765622, m6-cnt-1280-cla
    20261218-013510-2824563, m6-cnt-2974-rem 20261218-013621-2883391, m6-cnt-2974-cla
    20261218-013739-2938708. Window runs 4/4 FAIL as evidence the minimum had to grow —
    every run logged `only 2 card rows fit at the minimum 220x200` (m6-win-1280-rem
    20261218-013904-3001921, m6-win-1280-cla 20261218-013929-3024869, m6-win-2974-rem
    20261218-013953-3043664, m6-win-2974-cla 20261218-014018-3064305): the live font renders
    card rows taller than the editor did, identically at both sizes and in both looks.
  - Min-height fix round vs a9931ae39 (min_height 200→260 in 1ce16bfc0; matrix7, window specs
    only — counter.lua is untouched by the fix, so the m6 counter PASSes stand): window runs
    4/4 PASS, identical line each: `window 260x320 → 460x420 → clamped 220x120 at (0,56), 4
    card rows fit at the minimum 200x260, tabs species+creations active, first region card 4
    fiend rows`. Stamps: m7-win-1280-rem 20261218-022337-1126787, m7-win-1280-cla
    20261218-022402-1152201, m7-win-2974-rem 20261218-022428-1173851, m7-win-2974-cla
    20261218-022455-1198645; 6 pictures fetched per run (24 files), each run's log-scan ok
    (0 exception/error lines).
  - Cost numbers: none measured — the live self-tests print no rate/cost columns and this lane
    made no frame-time claims; `--arena-cost=6` is the counter runs' run-cost knob, not a
    measured cost.

## Test history (honest notes)

- Test counts over the lane: 359/366 → 7/8 → 7/8 → 8/8/0 → 368/368 (slice 3 filter) → full
  EditMode 5857 total / 5812 passed / 3 failed / 41 skipped / 1 inconclusive.
- The 3 full-suite failures (`BlitzScorersTests.Api21CardSectionCapAndUnresolvedNameRetryAndZeroAllocVersionPoll`,
  `ModdingTests.TasksGoWithTheirModOverAHundredReloads` (the known GC flake),
  `SaveEditorRoomFlagsTests.BundledRoomFlagsModCapsRowsAtTheActionLimit`) were rerun ALONE
  (filter union): 11/11 PASS — batch flakes, none in arena classes. The 1 inconclusive
  (`RealDataIsolationTests.TheRealDataFolderIsUnchangedByTheRun`) is not a failure.
- `TasksGoWithTheirModOverAHundredReloads` failed once in a batch (GC flake) and passed alone on
  rerun — logged here, no code change.
- `ModdingTests.NativeCapsStopHugeAllocationsAndPatternDos` is the known timing flake (RULES): rerun
  alone if it is the only failure.
- Live vs editor row height: the EditMode 3-rows test passed at min_height 200 while all four
  live window runs fit only two — the runtime font renders card rows taller than the editor's
  panel; the live runs set the rule and the minimum grew to 260 (1ce16bfc0).
- mark_color: the mod's dimmed rows now carry the gold/"muted" color after the review fix (the first
  draft used an orange hex the UI didn't render as intended).
- Wrapper fetch bug (lane-local run-matrix.sh, found before the final matrix): its fetch line
  called `xleft.sh fetch` without `--host x-boss`, and `fetch` itself re-files the copied dir by
  basename, so every run printed "fetch: none" while the pictures sat on x-boss. The runs'
  verdicts were never affected (they come from the game log's self-test lines). Fixed in the
  wrapper (fetch with `--host x-boss` + re-filed under `.scratch/xleft/<STAMP>/data/arena-shots/`);
  the confirming run's shots were fetched manually and the final matrix fetches per run.
- ffxu-dev merged into the lane at `da2de56fc` (no conflicts, no API renumber): `tools/unity.sh
  check` ok and the ArenaHelper filter again 12/12 on the merged tree (XML sG6PJBxv).
- Finding (kept): `ModWindow.Count` is the live item length; `Items` keeps a stale tail after
  shrink — the EditMode tests assert on `Count` where it matters.
- Finding (spec mirror): the window's selected card mirror (`Selected == 1`) is asserted in tests the
  same way the Lua sets it (`selected = picked`), matching API 28 semantics.
- Slip, fixed: during slice 2 the region.lua deletion was accidentally committed inside the slice-2
  commit; soft-reset and re-committed cleanly (region.lua's removal belongs to slice 3).
- Slip, reported: one stray player run was started against the MAIN tree folder by mistake early in
  the lane; it was stopped by PID immediately and no main-tree files were touched. Recorded in the
  ticket log.
- docs/dev-tools.md: capture-helper's stale 4-line Region-window bullet was REPLACED by the
  migration pointer in slice 3 (ee76e7d39), and slice 5 adds the `--selftest-arena-helper` bullet.

## Live-run story (honest notes)

- **Run 1 (window, devsave 108)**: the first self-test booted to NavMap (map 322) and its warp to
  map 17 landed in an arrival cutscene the input taps could not clear — exit 124 (timeout), no
  verdict. Diagnosis from the game log: the warp put the player inside a story trigger. Response:
  the self-test was rewritten (7554f8228) on **devsave 82**, whose start room is observed to be
  **map 223** (a town), with the B289-proven warp to 307 (Monster Arena), dialog taps inside
  WaitForField, field→field warps only for the counter path (223 → 120 → 307), and 5 s state logs.
- **Run 2 (counter, devsave 82, 1280 remaster, --arena-cost=6)** — the rewritten self-test worked
  as designed and **caught a real product bug**: at the start room the state read `known=True,
  area=0` (map 223 is a town) but the counter chip drew "Area 0", contradicting its own doc
  comment. Root cause (fix the class, not the instance): `ArenaRegion.ResolveInto` returns
  *true* (read resolved) even with 0 regions found, so `arena_region.known` is true with
  `area = 0` anywhere outside the Area Conquest areas (2..14); counter.lua gated on `known`
  alone. window.lua was already safe (area 0 never matches a region card). Fix 0b7431ac2:
  counter.lua gates on `(r.area or 0) >= 2` too; ArenaHelperTests gains the known=true/area=0
  hide phase; docs/modding.md's arena_region row now tells modders a town reads as known with
  area 0 and to gate on area 2+. EditMode `ArenaHelper` filter: 12/12 PASS (XML 3nlvjp8Z);
  player rebuilt and resynced at 0b7431ac2.
- **Process slip**: the first rerun of cnt-1280-rem was launched at 19:50:42, before the
  rebuild+sync finished at 19:57:57, so it ran the stale player and failed with the old
  symptom. That run's output is NOT evidence about the fix; the matrix above is the first
  evidence set against 0b7431ac2. Lesson: check the sync line's timestamp before relaunching.
- **Process slip 2**: after the diagnostic build (431321450) the wrapper run was launched
  without the separate sync step — `tools/unity.sh build linux64` does NOT push the player;
  `tools/xleft.sh sync` does, and run-matrix.sh never runs it. The wrapper's own line
  ("Player on the box: synced from 0a12956ca") named the stale player; the run repeated the
  known all-areas-0 failure and was thrown away. Lesson refined: after every rebuild, run
  `xleft.sh sync` and read the "Player synced to ... (commit)" line before any run.
- **unity.sh test-filter lesson**: `tools/unity.sh test EditMode "ArenaHelperTests"` matched
  **0 tests** (XML total=0 while the suite testcasecount was 5857); the proven form is the
  class-name prefix `"ArenaHelper"` (12 tests). Always read the XML named in the run log's
  `EditMode results:` line and check total > 0 — two older partial XMLs lying around held
  stale failures from before fixes.
- **Filter semantics (understood after the 0-test runs)**: the EditMode filter matches LEAF
  test-method names only, as prefixes. `"ArenaHelper"` selects all 12 ArenaHelperTests leaves;
  `"Api45"` selects the 10 ModdingApi45Tests leaves that start with Api45; class names never
  match; and a `"A|B"` union does NOT work (`"ArenaHelper|ModdingApi45"` ran only the 12
  ArenaHelper tests) — run one filter per class and parse both XMLs.
- **RealDataIsolation inconclusive (environmental)**: one `Api45` run reported 10 pass / 0 fail /
  1 inconclusive — the guard fired because a live FFXU player (another lane's, PID 1957776) was
  saving settings on the real data folder mid-run, and NUnit attributed the Inconclusive to the
  last-running test (`Api45AGripDragResizesTheWindowAndSavesIt`). Rerun alone → 1/1 PASS. Not a
  failure and not this lane's code; rerunning the affected test alone clears it.
- **matrix2 (8 runs vs the 0b7431ac2 player) FAILED 5/8 — and the first story I wrote here was
  partly wrong.** Corrections below are the honest version:
  1. *Resize read the wrong size*: after the host resize to 460x420 the window kept its
     player-set size on screen, but the self-test (and the frame painter and the drag clamp!)
     read the spec's `Width`/`Height`, which a mod redraw re-asserts without touching the
     player's `SizeW`/`SizeH` — so the test saw the resize "revert". Root fix (class, not
     instance): `ModWindow.CurrentWidth/CurrentHeight` (`HasSize ? SizeW : Width`), adopted by
     every current-size reader (ModWindows.cs frame Apply ×3, drag clamp, self-test readers);
     the API-45 EditMode test now asserts the accessor and the reopened window too. This fix
     class is real and stands.
  2. *The counter "passes" in matrix2 were VACUOUS, not evidence*: at the then-probed room the
     state read `known=True, area=0`, so counter.lua hid the chip and CheckCounter compared
     hidden against hidden. My earlier claim that map 120 "genuinely resolves with an empty
     arena-fiend union, correct output" was a misdiagnosis — matrix3 run 1 (vs the 0a12956ca
     player, whose self-test now probes all five Mi'ihen rooms {116, 95, 59, 115, 120} and
     requires `area >= 2`) showed **every one of them reads area 0** live. The probe chain did
     exactly what it was built for: it converted the vacuous pass into a loud failure that
     exposed the real product bug — the region counter never shows anywhere, because no
     Mi'ihen room's random-encounter union overlaps the arena list at run time. Root-cause
     hunt in progress with a one-shot diagnostic (`RegionProbe`, 431321450) that dumps the room
     read, the arena list and the btl.bin table's own map bytes; its finding and the fix are
     recorded in matrix3's story below.
  Gates on the fixed tree: `unity.sh check` ok; `ArenaHelper` 12/12 (XML OVT2JoPh); `Api45`
  10 pass + the environmental inconclusive, cleared alone (XML fHmiqEfn). Matrix3 below is the
  first evidence set against 0a12956ca.
- **matrix3 (vs the 0a12956ca player with the RegionProbe) FAILED the counter runs again — and
  the probe told us why.** The probe line (e.g. stamp 20261217-204157-2903209) showed the room
  read itself returning nothing, everywhere: all five probed Mi'ihen rooms (116, 95, 59, 115,
  120) read `roomMonsters=0`, `area=0`; `current_fields` was empty in every room (`current=[]`)
  while the whole table was there (`btl rows=96`); the only per-map hit anywhere was 223:1
  (a town, by coincidence — a different room's row carries that map byte). So the counter was
  never wrong about *showing*; it had no region to show anywhere. **Root cause, from the game
  data, not from a guess**: btl.bin keys its 96 field rows by an 8-byte ASCII name = the PS2
  field name (6 chars + NULs) — e.g. `mihn00` — which is the PREFIX of FFXU's room level name
  (`mihn0000`). Its own u16 `map` bytes are a different numbering: Mi'ihen's rows carry
  210/212/214/215/217/218 while FFXU's Mi'ihen room ids are 95/115/116/59/120, so native
  `list_fields`' `is_current = f.map == current_map` never matched a live room →
  `current_fields` empty → `roomMonsters` 0 → area 0 in every room → the counter never showed.
  (Towns and the arena have no rows at all — Luca and nagi07 are absent from the dump.) I
  verified this by extracting jppc's btl.bin (4,096 bytes) from FFX_Data.vbf with a read-only
  mirror of ffx-vbf's format and dumping all 96 rows (mihn00 map=210, mihn02 map=214,
  mihn04 map=217, mihn05 map=218, mihn07 map=215, mihn08 map=216; mihn04+mihn05 share a block
  set, mihn07+mihn08 share another; no mihn01/03/06 — the no-encounter rooms).
- **The fix (class, not instance; C#-only, edab67ac6 + 74a38ccda)**: `ArenaRegion.LevelFields` matches rows
  by the level name's basename front (OrdinalIgnoreCase prefix); the tracker passes
  `state.Level` (captured at schedule time) to the reader, and with a level the reader asks for
  the whole table (`EditorFieldsList(..., -1)` — native `is_current` false everywhere, all 96
  rows with names); without a level (the stubbed editor, old tests) the old map-byte read
  stands unchanged. A level that names no row (a town, an unknown name) falls back to
  `CurrentFields`, so towns still read empty → area 0 → the counter hides, as designed. The
  probe line now records `level='...'` so the run log carries the true level strings as
  evidence. `Api41ARoomsFieldsResolveByItsLevelName` (Api41 filter) covers the match
  (Mi'ihen-shaped rows, case-insensitive, path front, kilika1-vs-kilika2), the town fallback,
  the too-short level, the null/blank level and the malformed JSON; the tracker test asserts
  the level reaches the read (`reader.LastLevel`).
- **Class finding (NOT fixed this lane; BACKLOG)**: `EnemyEditorView`'s current-map highlight
  (`LiveMapId => World.Map` fed to `LoadFieldsListJson(..., liveMap)`) makes the same broken
  map-byte assumption — the editor's "current fields" column will be empty in live rooms too.
- Gates on the fix tree: `unity.sh check` ok; `ArenaHelper` 12/12 (XML KS1Gjp09); `Api41`
  10/10 (new test included).
- **The confirming run caught a second bug in the fix (74a38ccda)**: edab67ac6's confirming
  counter run (stamp 20261217-212347-229792) failed exactly like before — the probe line now
  carried `level='/map/mihn/mihn05/'` (so the new player, the pass-through and the whole-table
  read were all proven live), and still `roomMonsters=0` in every room. Cause: FFXU level names
  are full paths WITH a trailing separator, so `LastIndexOfAny` landed on that trailing '/',
  the basename split yielded "", no row's name is a prefix of "", and the -1 call's fallback
  `current_fields` was empty — again all rooms area 0. Fix (same class, C#-only, 74a38ccda):
  trim trailing separators before the split; the test now asserts
  `LevelFields(Rows, "/map/mihn/mihn04/") == {42}` explicitly. (Also caught my own test bug in
  the round: the first assertion used mihn05, which the test's Rows const has no row for;
  corrected to mihn04 before committing.) Gates re-run green on 74a38ccda: `unity.sh check` ok,
  `Api41` 10/10, `ArenaHelper` 12/12.
- **matrix4 (8 runs vs the 74a38ccda player) confirmed the counter live and caught a third bug —
  the resize clamp.** All 4 counter runs PASS (stamps 20261217-215002-1469276, 215121-1536220,
  215329-1629659, 215431-1673736; classic at 1280 and 2974 included), and the confirming run
  before them (fix-cnt-1280-rem, stamp 20261217-214522-1272932) drew 'Calm Lands' at the start
  (map 223), 'Mi'ihen Highroad' (area 3, 0/8) at the region room (map 116) and 'hidden' at the
  Monster Arena (map 307) — each matching the state. All 4 window runs FAILED with "resize
  landed at 268x420, wanted 460x420": the width stuck at the window's own width + 8 (matrix2's
  no-op 260x320 was this same bug before CurrentWidth; matrix3 failed identically at 268x420).
  Root cause (class, not instance): `WindowResize.Available`/`ModWindows.ResizeAvail` counted
  the room only to the right of the window's top-left corner, but a screen-anchored window is
  placed with its pinned edge fixed (`Layout` sets `style.right` for a col==2 anchor), so its
  width grows LEFTWARD — the clamp capped it at (16 anchor margin − 8 gap) past its own width,
  exactly 268 from 260; height grew fine (a top anchor grows down, the window sits near the top).
  Dragged windows are exempt: `TickAnchored` stops re-anchoring once `HasDragPos`, so they are
  genuinely top-left pinned and the old rule stays correct for them.
  Fix (C#-only, f4c6caed8): `ResizeAvail` computes each axis's room from the window's pinned
  edge — a right/bottom anchor grows toward the layer's far edge, a `center` anchor grows both
  ways, dragged and under-minimap windows keep the old top-left rule. The regression test
  `Api45ARightAnchoredWindowGrowsLeftwardAndClampsByItsLayer` (a 1280x720 layer: 460x420 lands,
  2000x700 clamps to 1256x696 by the layer, the right edge stays pinned while the window grows
  leftward); docs/modding.md's API 45 clamp paragraph now says which side the room is counted
  from. Gates on the fix tree: `unity.sh check` ok; `Api45` 12/12 (XML hH303di6, new test
  included); `ArenaHelper` 12/12 (XML lCqzWPZL). Matrix5 proved it live: all 4 window runs vs
  the f4c6caed8 player PASS with `resized to 460x420 at 0,56` in the log (see Checks run).

## The maca01 report (2026-12-17): another region's list inside the Lake Macalania Agency

The owner's build 231 listed Raldo, Mi'ihen Fang, Ipiria, Floating Eye, Dual Horn, Vouivre,
White Element, Bomb (Mi'ihen's own capture list) under "Captures here" *inside* the agency.
Probe over the original btl.bin + FFX.exe capture table:

- **No btl.bin field is named `maca01`.** Only `maca00`/`maca02`/`maca03` exist (field 40/44/43,
  PS2 map bytes 330/332/333) and none rolls random encounters. The agency's room id (215) simply
  has no encounter data.
- **Build 231's map-byte read matched by coincidence.** btl.bin's map bytes are the PS2 battle
  numbering, unrelated to the game's room ids; field 23 (`mihn05`, Mi'ihen New Road, block 21
  shared with `mihn04`) carries map byte 215. The old read therefore resolved the agency to
  Mi'ihen's fiends — the exact list the owner saw. The lane's fix keys fields by the PS2 field
  name (a name-front prefix rule over the room's level path), so a level room never consults
  the map byte.
- **Rule (b) picked: hide.** A room whose read holds no capturable fiend (shops, agencies, inns;
  boss-only rooms) resolves with area 0 and the counter chip hides; the Arena window is only
  ever opened by the player. Nothing of the outside is shown inside — no indoor→outdoor room
  graph is invented, the game's own data decides. The counter self-test now visits maca01
  (map 215) and fails if anything shows: it logs `hidden at the agency (map 215 maca01)` and
  takes the `<TAG>-counter-agency` picture.
- **The census caught a real second class: cross-area stragglers.** `mihn04` (block 21) rolls
  Mi'ihen's 8 own fiends *plus the Thunder Plains Thunder Flan* (0x011, listed area 7) — the
  game attributes each capture to the fiend's own row, so a room must not be named by one
  row's area. The old lowest-row rule would misname 5 rooms (a straggler whose area sits
  earlier in the list names the whole room). `ArenaRegion.ResolveInto` now takes the strict
  majority of the room's capturable fiends' areas (ties: the earliest row, which the census
  keeps impossible).
- **All-rooms census** (`census_encounter_rooms_map_to_the_majority_area_of_their_fiends`,
  native, over the original btl.bin + exe capture table): 45 encounter fields of 54 roll-capable
  each map to a strict-majority area; 9 boss-only rooms (`azit03 hiku02 hiku05 bvyt00 bvyt09
  stbv00 stbv01 dome00 tori00`) have no capturable fiends and hide; 5 were misnamed by the old
  lowest-row rule. Every formation file of every rolling group reads; the census fails on any
  unreadable file, any tie, or any room whose region is not its fiends' majority.

## Pictures (I don't read images — the lead checks them)

Each matrix run fetches its shots to `.scratch/xleft/<STAMP>/data/arena-shots/` (tag = the run's
first field). Filenames are deterministic from the self-test; what each should show:

Counter runs (cnt-*), 4 pictures each:
- `<tag>-counter-agency` — the Lake Macalania Agency (map 215 maca01, the 2026-12-17 report):
  no chip anywhere under the minimap and no capture window (rule (b): indoor no-encounter
  rooms hide).
- `<tag>-counter-start` — the town start room (map 223): the counter chip must NOT be visible
  anywhere under the minimap (outside the regions it hides — the run-2 bug drew "Area 0" here).
- `<tag>-counter-region` — the region room (the counter leg probes the Mi'ihen Highroad rooms
  in order 116, 95, 59, 115, 120 until one reads a real area 2..14; the run log names which
  room won, e.g. "region room is map 116"): the chip under the minimap with the region's
  keeper-screen name and a done/total count (e.g. "2/9" style, small text).
- `<tag>-counter-arena` — the Monster Arena (map 307): the chip hidden again (the arena is
  outside the regions).

Window runs (win-*), 6 pictures each, all over the Monster Arena (map 307):
- `<tag>-window-small` — the Arena window at its default size (Regions tab): region cards, no
  crash with the real native names.
- `<tag>-window-large` — the same window after the host resize to 460x420 (grip clamp + remember
  path): content reflows, nothing clipped off-screen.
- `<tag>-window-small2` — after a second below-minimum resize to 220x120 (clamps to the
  200x260 minimum since 1ce16bfc0): min sizes hold, content clamps, three full card rows
  still visible (live-verified at the new minimum by the m7 window runs; at the old 200
  minimum only two runtime-rendered rows fit — see Checks run).
- `<tag>-window-species` — the Species tab active (host tab click): species list.
- `<tag>-window-creations` — the Creations tab active: creations list.
- `<tag>-window-region` — back on Regions with the first area's card OPEN: its fiend rows listed.

## Not verified / open

- Only devsave 82 live (the owner's own saves were never opened); only the Mi'ihen region live
  (map 120) — the other regions' keeper names are covered by the C# join tests, not live runs.
- All live runs on x-boss (headless); x-left was not used by this lane.
- Resize exercised through the host's own resize path via ModRuntime.ResizeWindowForTest (clamp +
  remember, same path the grip uses), not by synthetic mouse drags on the grip pixel.
- No IL2CPP build in this lane (frequent builds stay Mono per repo policy); the lane's C# is
  IL2CPP-safe by construction (no unsafe, no reflection over generics), not build-verified here.
- The 3 full-suite failures were rerun alone (11/11 PASS) but not re-run in a full batch again.
