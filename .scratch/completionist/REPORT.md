ready 35bd7dffb

# B400 completionist — REPORT

Lane: B400 completionist (DeepSeek-Flash trial), branch `lane/completionist`, worktree `/data/projects/ffx-unity-wt/completionist`.
PROMPT: `.scratch/completionist/PROMPT.md`.

## What shipped

1. **API 44 (slice 1, commit 18eb57912)** — `ffxu.progress`:
   - `read()` → `{ valid, mirror, primers_count, story, league_wins, groups[11] }`; each group
     `{ id, done, total, members[] }` plus per-group extras (`best`/`dodged` on lightning,
     `seen`/`maxed` on arena). Members carry `id, done, region, missable` and per-group extras
     (`half`/`full` on celestials, `known` on aeons, `min`/`sec`/`tenths` on chocobo, `bit` on airship).
   - `navmap()` → `{ active, row, last_row, destination, map, region }` — the NavMap cursor.
   - Caching: both results are keyed on a save fingerprint / nav stamp; an unchanged save and cursor
     rebuild nothing (allocation test: 0 B over 30 updates).
2. **Bundled mod `completionist`** (on by default; Esc › Mods → "Checklist (N done)"):
   collapsible group rows "▸ Celestial Weapons (2/7)", members under a click (done ✓, to-do ·,
   missable in gold), lightning best-streak and arena seen/maxed notes. 11 groups.
3. **NavMap window** `completionist-nav` — "Left in <region>" listing only the selected destination's
   undone members (region key from the game's place data), follows the cursor, shuts with the screen,
   sits bottom right (`x = -12, y = -120`, w 280, safe area) clear of Airship Helper and Primer Helper
   (top right) in both looks. The offsets are a plain translate: positive x is always right and
   positive y always down whatever the anchor, so a `bottom_right` anchor insets with **negative**
   values (`x = 12, y = 120` pushed this window wholly off-screen — the round-2 bug; docs/modding.md
   now spells this out, and ModWindows logs one warning when a shown anchored window's rect is wholly
   off-screen).
4. **Localized text**: region titles from the game's place names (`ffxu.places.name`, "Area - Room"
   cut like Primer Helper); primer member names from `ffxu.data.key_item_name`; celestial/aeon names
   from `ffxu.save.party`. FFXU's own words only where the game has no read (group titles, "Dark …"
   titles, chocobo course names, unnamed airship password/search destinations).
5. **Tests** (`CompletionistModTests.cs` + the API 44 tests in `ModdingApi44Tests.cs`): group counts
   on a synthetic save, region filter, NavMap selection read, no per-frame allocation, the checklist
   and NavMap windows against the real Lua, the read-only view (a group-field write refuses).

## Two test assertions the lead asked about — expected vs the game's data

### (a) Primer III rides the Kilika ferry region (test changed to expect `kilika`)

- **What the test first expected:** member 3 of the primers group has region `"besaid"` (the test
  author assumed primers group by location).
- **What the game's data gives:** `mods/primer-helper/guide.lua` line 43 puts Primer III on the
  S.S. Liki ferry: `{ n = 3, numeral = "III", region = "liki", place = 55, also = 214 }`, and
  `guide.lua` line 18 maps `"liki"` → place 55 — a distinct place from Kilika (place 63).
- **Why the test was wrong and not the code:** the ferry leaves the game world (Kilika's harbour is
  unreachable afterwards) and the NavMap has no "S.S. Liki" destination, so API 44's completion
  regions fold the ferry into the `"kilika"` region on purpose — otherwise "Left in Kilika" would
  never list the primer the player missed on that boat. `PrimerRegions[2] = "kilika"` in
  `ModHost.Api44.cs` is that deliberate fold. The test expectation was the error; it now asserts
  `g(1).members[3].region == "kilika"` and passes. Honest caveat: the game's own place data keeps
  S.S. Liki (place 55) separate from Kilika (place 63); API 44 collapses them deliberately for
  completion tracking, this is an FFXU design choice, not a read of a game field.

### (b) Arena `seen`/`maxed` (test changed to expect `2 1 true`)

- **What the test first expected:** with the fixture writing capture slot 0 = 10 and slot 1 = 3,
  the assertion demanded `seen=1 maxed=1` (`"1 1 true"`).
- **What the game's data gives:** `docs/modding.md` line 307 documents arena `captures` as "0..10
  per fiend", and lines 755-761 document `captures[1..139]` — "how many of each arena fiend the
  arena holds, 0 to 10; max: 10". So "seen" is "slots with a capture > 0" and "at ten" is
  "count == 10": the fixture's two non-zero slots (one of them maxed) give **seen=2, maxed=1**.
- **Why the test was wrong and not the code:** the old assertion contradicted its own fixture — it
  wrote two filled slots and then expected the summary to have seen only one of them. The code's
  rule (seen = count>0, maxed = count>=10) follows the game's documented capture semantics
  (docs/modding.md, the same table `ffxu.state.arena` exposes). Assertion changed to `"2 1 true"`
  and passes.

### (c) Found during the reruns: a real API 44 bug — the test was right, the code was wrong

The read-only assertion (`st.groups[1].done = 1` must refuse) failed the other way: the write
**succeeded silently**. Cause: `ModHost.Api44.cs` wrapped the groups container, each member row and
the top root, but `SetGroup` put the **raw** group tables into the groups list and `Group` placed
the **raw** members containers — so a mod could write through `st.groups[1].done = 1` and change
what the checklist shows. Per the lead's rule the **code** was fixed, not the test: `Group` now
wraps the members container read-only and `SetGroup` wraps the group table (every level of the view
refuses a write; the pcall-based assertion is the regression test).

## Left-out groups / members, and why

No group was dropped — all 11 are in. Within them, left out because no reliable read exists:

- Story aeons: `known=false`, `done=false` (not read from the save — groups.md "Unknowns").
- Dark aeon titles: composed "Dark <name>" (the save has no title strings); Penance named directly.
- Chocobo course names: FFXU's own labels (Wobbly/Dodger/Hyper Dodger/Catcher).
- Airship password/search destinations: no names from the game (labels "Password destination N",
  "Search N").
- Per-fiend arena members (139 capture slots) → B506 arena-helper owns that window; the checklist
  carries the two-member summary (first capture / every fiend at ten) with seen/maxed notes.
- Also not read (no verified source): Remiem Temple flags, the butterfly hunt, the Jecht Shot bit,
  overdrive modes, the cactuar prayer stones beyond the village byte, crest/sigil key-item ids.

## Checks run (verified, with evidence)

- `tools/native.sh clippy` — exit 0 (after fixing dead-code lints in `completionist.rs` and one
  `manual_range_contains`; /tmp/clippy-b400b.log).
- `python3 -I tools/check-test-filter.py "Modding|LuaApi|ModWindows|Completion|Airship|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  — ok, selects all changed classes (preview on the working tree).
- `tools/unity.sh test EditMode "Api44|Completionist"` — 12/12 pass after the read-only fix
  (.scratch/unity-EditMode xml, newest by mtime).
- Full-filter EditMode run on this worktree after the `ffxu-dev` merge — **367/367 pass, 0 failed, 0 skipped**
  (filter `Modding|LuaApi|ModWindows|Completion|Airship|QuitCodes|SelfTestRetapGuard|FloatSortGuard|
  AllocationWindowsRuleTests|UiOrderTests`, .scratch/unity-EditMode.qdz6gm8q.xml, exit 0).
- Union-filter EditMode rerun after the panel-space fix round — **14/14 pass** (filter
  `Api44|Completionist|ModWindows`, .scratch/unity-EditMode.rPEBy2Gu.xml, exit 0).
- Round-3 EditMode rerun after the max_height/scroll + label fixes (and after restoring a swallowed
  `local` keyword in main.lua) — **14 total / 14 pass / 0 failed** (filter `Api44|Completionist|ModWindows`,
  .scratch/unity-EditMode.MxhuNxc8.xml, exit 0; .scratch/completionist/live/editmode-round3-final.log).
- Live runs (strict script, below): **10/10 steps PASS, `LIVE_DONE fail=0`, script exit 0** (round 2,
  `green-runs2.log`; round 3 on the fixed player, `.scratch/live-runs-round3b.log`).

## Live runs (strict script, `.scratch/completionist/live-runs.sh`)

Each step is passed only if the player log xleft pulls back **for that step's own run** carries the
step's PASS line: the log must exist and be newer than a start marker written just before the run,
so a previous step's leftover log can never be the evidence (the lead's rule). No PASS line, or a
non-zero xleft exit, prints `<name> STEP FAIL` and sets fail=1; the script ends
`LIVE_DONE fail=<0|1>` and exits 1 if any step failed. The `airship-lang` pattern was dropped from
the pass patterns per the lead.

Step results (verbatim lines from `.scratch/completionist/live/green-runs2.log`, the round-2 run):

- `chk-108-rem-720 EXIT=0 PASS: ffx selftest completionist: PASS: checklist opens, folds, closes; cost: window open 6s (442 frames): mainWork mean 2.693 ms / p95 3.316 ms, render mean 0.762 ms / p95 1.038 ms, gpu mean 1.552 ms / p95 1.792 ms; gap mean 13.579 ms / p95 15.271 ms`
- `chk-108-rem-1680 EXIT=0 PASS: ffx selftest completionist: PASS: checklist opens, folds, closes; cost: window open 6s (960 frames): mainWork mean 2.604 ms / p95 3.116 ms, render mean 0.822 ms / p95 1.017 ms, gpu mean 1.940 ms / p95 1.962 ms; gap mean 6.252 ms / p95 6.256 ms`
- `chk-108-cla-720 EXIT=0 PASS: ffx selftest completionist: PASS: checklist opens, folds, closes`
- `chk-108-cla-1680 EXIT=0 PASS: ffx selftest completionist: PASS: checklist opens, folds, closes`
- `chk-7-rem-720 EXIT=0 PASS: ffx selftest completionist: PASS: checklist opens, folds, closes`
- `chk-7-cla-720 EXIT=0 PASS: ffx selftest completionist: PASS: checklist opens, folds, closes`
- `nav-remastered-1280 EXIT=0 PASS: ffx selftest airship-lang: navmap main ready map=382 lang=1 asset=/map/hiku/hiku22/ size=1280x720 uiOverlay=True leftDocked=False shown=[0,1,2,3,4,5,6,7,8]`
- `nav-classic-1280 EXIT=0 PASS: ffx selftest airship-lang: navmap main ready map=382 lang=1 asset=/map/hiku/hiku22/ size=1280x720 uiOverlay=True leftDocked=False shown=[0,1,2,3,4,5,6,7,8]`
- `nav-remastered-1680 EXIT=0 PASS: ffx selftest airship-lang: navmap main ready map=382 lang=1 asset=/map/hiku/hiku22/ size=1680x720 uiOverlay=True leftDocked=True shown=[0,1,2,3,4,5,6,7,8]`
- `nav-classic-1680 EXIT=0 PASS: ffx selftest airship-lang: navmap main ready map=382 lang=1 asset=/map/hiku/hiku22/ size=1680x720 uiOverlay=True leftDocked=True shown=[0,1,2,3,4,5,6,7,8]`

The NavMap window's own evidence — the drawn-window check reads the UI tree (title, row count, first
row), compares the drawn rows with the mod's model line, and compares the **title with the game's own
census label** (round 3: see the census section below — round 2's check wrongly accepted whatever the
mod's own model said). Round-3 run, all four nav steps (pulled player logs, verbatim):

```
ffx selftest airship-lang: completionist nav row 1: 'Left in Baaj Temple' rows=[Nothing left in this region.] = model 'completionist: nav baaj rows 1: Nothing left in this region.'
ffx selftest airship-lang: completionist nav row 6: 'Left in Kilika Port' rows=[· Sphere 6] = model 'completionist: nav kilika rows 1: · Sphere 6'
```

The title follows the cursor ('Left in Baaj Temple' at row 1, 'Left in Kilika Port' at row 6 — two
different destinations, and the check FAILs if the title is the same at both rows). Round 2's lines
read 'Left in Salvage Ship' / 'Left in Kilika' — the model's region names, exactly the defect the
lead's picture showed; the census fix replaced them.

The fail-first demo (the lead asked the script be shown refusing a step whose log has no PASS
line; `.scratch/completionist/live/run-demo.txt`, verbatim):

```
== CASE 1: empty pulled log (must STEP FAIL, fail=1) ==
== demo-step ==
demo-step EXIT=0 STEP FAIL (missing 'ffx selftest completionist: PASS')
x-left run .scratch/demo exit 0
Log: /tmp/b400-rundemo-empty.log
log-scan: ok
driver: fail=1

== CASE 2: pulled log with the PASS line (must PASS, fail=0) ==
== demo-step ==
demo-step EXIT=0 PASS: ffx selftest completionist: PASS: checklist opens, folds, closes
driver: fail=0
```

#### Why the first live rounds failed — three self-test bugs, one evidence line added to the mod

The checklist flow passed in-game only after round 3. Each cause was confirmed by the pulled player
log before the next fix; none of them changed the mod's or the API's behaviour (except one added log
line, below).

1. **The checklist is a `pc_menu` window and was asked for over the plain field.** `show = "pc_menu"`
   (main.lua:234) is visible only over FFXU's Esc menu: `ModWindows.ShouldShow` shows pc_menu windows
   only while the pc menu is up and no other full-screen page (save screen, sphere grid, name entry)
   covers them (ModWindows.cs ~1780, fed by `SetPcMenu` at ModRuntime.cs:654; `pcMenu` is
   `Ui.Instance is { Pause: { Blocking: true } }`, ModRuntime.cs:570). The first self-test version
   waited for the field with no menu, so the window could never show. Fixed in the self-test: tap
   Escape and wait for `Pause.Blocking` before `RunAction` — the same home as the landed
   jecht-spheres checklist (`show = "pc_menu"`, jecht-spheres/main.lua:84).
2. **The self-test started a new run every frame.** `Update()` called `StartCoroutine(Run(...))`
   unguarded, so while the field gate spun, a new flow started per frame (~281 parallel runs); their
   open/close action toggles fought each other. Fixed with the ModsSelfTest guard
   (`if (_started || ...) return; _started = true;`, ModsSelfTest.cs:143-147).
3. **The unfold assertion looked at the wrong signal.** The first version checked `DrawnFold` — the
   title-bar fold mark, which exists only on `collapsible` windows (ModWindows.cs:1726); the
   checklist is not collapsible, and its unfold is the list row's `on_select`. The mod now logs the
   fold state itself — `ffxu.log("checklist group " .. i .. " unfolded|folded")` in `on_select`
   (main.lua:193) — and the self-test waits for that line in `ModRuntime.Logs` (log lines are
   `modId + ": " + text`, ModRuntime.cs:1758), the same evidence style as the NavMap's
   `nav <region> rows N` lines. The FAIL line now also carries `PickedAt` (what the click hit).
4. **In-game PASS, step EXIT=124.** The self-test never quit the player, so the wrapper's 300 s cap
   was the exit path and the step's own PASS line was judged against a timeout. Fixed: `Finish`
   ends with `SelfTestExit.Quit(ok ? 0 : 1)` — the house rule (SelfTestExit.cs:16; used by
   ModsSelfTest.cs:594 and AirshipHelperSelfTest.cs:756).

## Fail-first demo: the new drawn checks failed on the round-2 build (the lead's red step)

The drawn-window checks were built first and run against the round-2 player (old Lua, commit 56ab75541)
before the fixes — both failed exactly where the lead's pictures said they would
(`.scratch/completionist/live/red-evidence.txt`, verbatim):

```
ffx selftest completionist: FAIL: the checklist covers the Esc menu's × close button: window (x:1283.75, y:16.25, width:300.00, height:331.25) x close (x:1311.25, y:195.00, width:35.00, height:35.00)
ffx selftest airship-lang: FAIL: completionist nav window drawn off the screen: bound (x:1316.25, y:921.25, width:280.00, height:82.50) at 1280x720
```

The nav line is the smoking gun for the root cause: `x = 12, y = 120` on a `bottom_right` anchor is a
plain translate away from the screen (bound xMin 1316 > 1280, yMin 921 > 720). The checklist line shows
the same disease on the right edge (xMax 1583 > 1280) crossing the × band — hence the docked position
below.

**Correction after the first green run (the check itself was wrong, then fixed):** the drawn off-screen
check above compared the nav window's `worldBound` against `Screen.width/height` — but `worldBound`
lives in the UI panel's coordinate space, which maps onto the screen with a scale factor (~1.3125× at
1280×720; the Esc menu's own × sits at x 1311..1346 in that space on a 1280-wide screen). So the first
green run failed all four nav steps with "bound x:1292.5 at 1280, x:1792.5 at 1680, identical y:682.5"
— the window was in fact fully visible, the comparison was in the wrong space. The class fix: the check
now compares the drawn bound against the panel's own visible rect (`ModWindows.VisibleBoundOf` /
`ModRuntime.DrawnVisibleBound`, and `WarnOffScreen` uses the same comparison for its one-line warning);
algebraically this is the same test as converting both to screen pixels via `ScreenPoint`'s proven
linear mapping. The red-step lines above are still the fail-first evidence — those checks fired on the
genuinely broken build — but the round-2 build runs the corrected panel-space check, and it is the one
that passed all four nav steps in `green-runs2.log`.

## Round 3 (lead): the open checklist fits inside the screen — max height, body scroll, drawn check

The lead's round-2 picture showed the checklist's opened Primers group running past the 720 bottom
(Primer XVII cut at the screen edge, rows spilling below the window frame, no way to reach the rest).
Red first — the new drawn check was run against the round-2 player before the fix and failed exactly
there (`.scratch/completionist/live/red-evidence3.txt`, verbatim):

```
ffx selftest completionist: FAIL: the open checklist runs past the visible panel: bound (x:963.75, y:256.25, width:300.00, height:817.50) visible (x:0.00, y:0.00, width:1600.00, height:900.00) at 1280x720
```

(bound yMax 1073.75 > visible 900 — 174 panel px below the screen bottom.)

The fix is the shared class, not the instance:

- **Completionist window** (main.lua): `max_height = 900` on the checklist window — it asks the host
  to cap and scroll.
- **ModWindows.cs** (all max_height windows): the body is wrapped in a vertical `ScrollView`
  (mouse wheel scrolls it natively, the pad's right stick too when the window has no cards); and the
  height cap is now measured against the **visible panel's bottom minus the window's drawn top**
  (`VisibleBoundOf` vs the drawn root, both panel-space `worldBound`s — the same panel coordinates
  the drawn checks use, never screen pixels), so a window docked low stops at the panel's own edge.
  Windows without `max_height` are untouched.

Measured after the fix (pulled round-3 player logs, verbatim):

```
ffx selftest completionist: rects open: checklist (x:963.75, y:256.25, width:300.00, height:640.00) visible (x:0.00, y:0.00, width:1600.00, height:900.00) at 1280x720
```

The open window now draws 640 panel px tall (was 817.5), its bottom at panel y 896.25 vs the panel's
900 — inside the check's 2 px guard. On screen at 1280×720 the frame ends ~y 712, inside the screen
in all three re-shot opens (chk-108-rem-720, chk-108-cla-720, chk-7-rem-720; all looked at), with the
scroll rail drawn and Primer XIX the last visible row in chk-7 (the gold/green/grey marks unchanged).
The step-2b overlap check against the Esc menu's × close button still runs and still passes — the
capped window covers none of the shell's rows.

## Round 3 (lead): the NavMap title is the game's own list label — a 24-row cursor census

The lead's round-2 picture: the game's cursor on 'Baaj Temple', the window saying 'Left in Salvage
Ship'. The old title came from `region_name(nav.region)` — the API's completion-region key — which is
a place name, not the list row the player reads. The game's NavMap list text is **baked into the
game's localized 2D art** (no message table holds it; hiku2100's messages are located strings,
macrodic holds region/place names, not list rows), so the only source is pictures: a census of all 24
list rows on devsave 108 (x-left run 20261217-212723-383754, `.scratch/xleft/navdump/census-row0..23.png`,
each row highlighted and read). The transcription, in the game's order:

| row | region | list label | old title said |
|---|---|---|---|
| 0 | bevelle | Sin | Left in Bevelle |
| 1 | baaj | Baaj Temple | Salvage Ship |
| 2–5 | besaid | Besaid Island / Besaid Ruins 1 / Besaid Ruins 2 / Besaid Falls | Left in Besaid (all four) |
| 6 | kilika | Kilika Port | Left in Kilika |
| 7 | luca | Luca | (same) |
| 8–9 | miihen | Mi'ihen Highroad / Mi'ihen Ruins | (same) |
| 10–11 | mushroom | Mushroom Rock / Battle Site | (same) |
| 12–15 | djose / moonflow / guadosalam / thunder | Djose Highroad / Moonflow / Guadosalam / Thunder Plains | (same) |
| 16 | macalania | Lake Macalania | Macalania |
| 17–18 | bikanel | Bikanel Island / Sanubia Sands | Left in Sanubia Desert (both) |
| 19 | bevelle | Highbridge | Left in Bevelle |
| 20 | calm | Calm Lands | (same) |
| 21 | omega | Omega Ruins | (same) |
| 22 | gagazet | Mt. Gagazet | Cavern of the Stolen Fayth |
| 23 | zanarkand | Zanarkand Ruins | Left in Zanarkand |

Nine destinations were wrong (Sin→Bevelle, Baaj Temple→Salvage Ship, Besaid Ruins 1/2→Besaid,
Kilika Port→Kilika, Lake Macalania→Macalania, Bikanel Island & Sanubia Sands→Sanubia Desert,
Highbridge→Bevelle, Mt. Gagazet→Cavern of the Stolen Fayth, Zanarkand Ruins→Zanarkand).

The class fix (main.lua `DEST_LABELS`): the game's own list labels per region, keyed by the offset
from the region's first listed row (so a list that is shorter before unlocks still names its first
row right); the title is `"Left in " .. label`, falling back to the region place name only for
unseen states. Two supporting fixes in the same class: `nav_row` now joins `nav_region` in the
redraw condition, so a cursor move **within** a region (Besaid Island → Besaid Ruins 1) redraws the
title too (the EditMode test caught this: round 3's first run asserted 'Left in Besaid Ruins 1' and
got 'Left in Besaid Island'); and the mod's `nav <region>` log line is written once per region, not
per frame.

The self-test no longer compares the title with the mod's own model — `CheckNav` (CompletionistSelfTest.cs
`NavExpectations`) compares the drawn title with the census label for the cursor row, the drawn rows
with the model line, requires the title to change between rows 1 and 6, and keeps the drawn-bound
inside the visible rect. `CompletionistNavWindowFollowsTheCursor` (EditMode) walks the Besaid block
Island → Ruins 1 and asserts both census titles. Green evidence in the round-3 live runs:

```
ffx selftest airship-lang: completionist nav row 1: 'Left in Baaj Temple' rows=[Nothing left in this region.] = model 'completionist: nav baaj rows 1: Nothing left in this region.'
ffx selftest airship-lang: completionist nav row 6: 'Left in Kilika Port' rows=[· Sphere 6] = model 'completionist: nav kilika rows 1: · Sphere 6'
```

Pictures (all looked at): nav-classic-1680-row1 (highlighted 'Baaj Temple' / window 'Left in Baaj
Temple' — the lead's exact failure, now fixed on screen), nav-classic-1680-row6 ('Kilika Port' /
'Left in Kilika Port', row '· Sphere 6'), and the same two rows in the Remastered look
(nav-remastered-1680-row1/-row6).

## The checklist is docked inside the Esc menu's free top-right space

The checklist docks away from the shell's × close button: `anchor = "top_right", area = "safe",
x = -320, y = 240`. The offsets were chosen from the drawn rects the red step measured at 1280×720 —
the × close button spans x 1311..1346 / y 195..230 and the unchecked default position put the window at
x 1283..1584 / y 16..347, straight across it. With the dock, the window's right edge sits 47 px left of
the ×'s left edge and its top 26 px below the × band; either condition alone rules out an overlap, so
the placement is clear at 1280×720 and 1680×720 (1680 only widens the gap to the ×). The drawn check in
step 2b reads the actual `PauseView` close button's `worldBound` and the window's drawn bound and FAILs
on any overlap, so this cannot regress silently — and its `rects:` log line gives the reviewer the same
numbers this was derived from.

## The Classic look's plain black box is the shared mod-window style

The checklist does not bring its own style: mod windows take the shared `ModWindows.Apply` frame, and that
frame is look-aware on purpose (ModWindows.cs `Apply`, the `classic` branch): Remastered draws the glass
`ui-panel` panel (`ModWindows.Back`), Classic draws the same panel as a flat black box (`backgroundColor`
black at 0.78 alpha, a 1 px 65%-white border, square corners) — the same rule every bundled mod's window
gets in Classic (primer-helper's NavMap window, airship-helper's, jecht-spheres' checklist all draw this way;
the only exceptions are `bare` windows and the API 21 blitz-card style, which is explicitly Remastered +
Classic). So the plain black box in the chk-*-cla pictures is the shared Classic mod-window style, not a
completionist-specific one; no style change was made.

## The gold rows in chk-7: missable members

The orange/gold rows (Primer IV, XV, XXI, XXII in chk-7-rem-720's opened Primers group) are the members the
API 44 `progress.read()` flags `missable = true` — undone items the game lets you pass permanently: the
primers inside rooms that become unreachable (Kilika's temple, Bevelle, Home, the …). The mod draws them in
the shared "gold" colour (`color = m.done and "good" or (missable and "gold" or nil)`, main.lua
`window_items`), the same colour rule as the checklist of jecht-spheres. Rows that are merely not done yet
but can still be picked up any time stay grey (muted); done rows are green-marked with ✓.

## Cost with a window open

- Round-2 live numbers (`green-runs2.log`), checklist open over the Esc menu on the late save (108),
  6 s each, 60 fps headless (work = main-thread CPU frame time minus present waits — the rule: cite
  work, not the gap; the gap is reported beside it):
  - 1280x720 remastered (442 frames): **mainWork mean 2.693 ms / p95 3.316 ms**, render mean 0.762 /
    p95 1.038 ms, GPU mean 1.552 / p95 1.792 ms; gap mean 13.579 / p95 15.271 ms — the gap is a
    busy-box artifact (other lanes' runs shared the GPU during this step; work is the measured load).
  - 1680x720 remastered (960 frames): **mainWork mean 2.604 ms / p95 3.116 ms**, render mean 0.822 /
    p95 1.017 ms, GPU mean 1.940 / p95 1.962 ms; gap mean 6.252 / p95 6.256 ms (vsync-bound).
  The window's cost is a small fraction of a 16.6 ms frame; verbatim lines are in the step PASS lines
  above (the two `cost:` lines).

## Pictures

- 32 pictures, the round-3 set, fetched fresh from x-left into `.scratch/xleft/shots/` (stamps
  filtered from this run's step logs; mtimes 22:11–22:23, none from an earlier run):
  - Checklist, every step `01-checklist-folded.png` + `02-checklist-open.png`: `chk-108-rem-720`,
    `chk-108-rem-1680`, `chk-108-cla-720`, `chk-108-cla-1680`, `chk-7-rem-720`, `chk-7-cla-720`.
  - NavMap, every step `nav-<tag>-main.png` + `-list.png` + `-row1.png` + `-row6.png`:
    `nav-remastered-1280`, `nav-classic-1280`, `nav-remastered-1680`, `nav-classic-1680`.
  - The lead's re-shoot list, each looked at directly before this report was written:
    `chk-108-rem-720` / `chk-108-cla-720` / `chk-7-rem-720` `02-checklist-open.png` (window capped,
    scroll rail drawn, frame inside the screen at 720; chk-7 ends at Primer XIX, gold/green/grey
    marks correct) and `nav-classic-1680` / `nav-remastered-1680` `-row1.png` / `-row6.png`
    (highlighted 'Baaj Temple' → 'Left in Baaj Temple'; 'Kilika Port' → 'Left in Kilika Port',
    '· Sphere 6').
- Plus the census set, `.scratch/xleft/navdump/census-row0..23.png` (devsave 108, all 24 list rows,
  run 20261217-212723-383754) — the source of the DEST_LABELS table above.
- Log evidence alongside: the drawn titles and region lines in the pulled player logs
  (`checklist folded: title '…'`, `checklist open: first row unfolded`, `rects open: …`,
  `ffx selftest airship-lang: completionist nav row N: '…' = model '…'`, all quoted above).

## Notes

- Known flake `ModdingTests.NativeCapsStopHugeAllocationsAndPatternDos` did not fire in these runs.
- Mod budget: the polls are host work (BeginHost around the read; the cache means an unchanged save
  spends one fingerprint check, no allocation).

## Round 4 (lead): merge ffxu-dev + API 49 — ready 35bd7dffb

The lead's round-4 instruction: merge ffxu-dev (181 commits behind), take mod API 49 (ffxu-dev was at
46; 47 = B518 save-editor-5, 48 = B464 autobattle-editor), rebuild + install the native plug-in, run
compile + the union test filter, and one live checklist + nav run at 1280x720 on the merged player.

1. **Merge** — 5dc4a8727, 148 files; 4 conflicts (ModManifest.cs, ModHost.cs, docs/modding.md,
   ModHost.Api44.cs), both sides kept. CurrentApi comment line now lists 42-49 with lanes.
2. **API 49** — `ModManifest.CurrentApi = 49`; ModHost gate/stop renamed `Api49`/`StopApi49` in
   `ModHost.Api49.cs` (git mv with .meta, GUID kept); tests `ModdingApi49Tests.cs` (git mv with
   .meta) with `Api49Services`/`Api49Record()` and the 7 renamed test methods; CompletionistModTests
   now `CompletionistServices : Api49Services`; pin tests in ModdingApi41Tests + ModdingTests say
   "49 is completionist (B400); 48 B464, 47 B518; 46 is magic-urn-helper (B516); …". docs/modding.md:
   my section retitled "## API version 49" and sits after 46's (47/48's sections and the 43-45 gap
   note come from the other lanes' merges). mod.toml `api = 49`; main.lua comments say API 49.
   The gate `Api >= 49` means mods at API 48 and below see `ffxu.progress` as nil — same promise the
   docs made at 44.
3. **Native** — rebuilt + installed (`tools/native.sh install-unity linux`, "built at 5dc4a8727");
   `tools/native.sh test linux` → 978 passed / 0 failed / 2 ignored, exit 0. The first run's output
   pipe masked one FAILED line (1 failed of 977 — grep ate the exit code); per the rerun-alone rule
   it reran clean, so it was a one-off flake, not a regression. (.scratch/completionist/native-test-merge.log)
4. **Tests** — check-test-filter: the old narrow filter started failing after the merge ("leaves out
   2 of 4"); switched to the post-merge union filter used by REPORT line 97
   (`Modding|LuaApi|ModWindows|Completion|Airship|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`),
   which selects all 4 changed files. EditMode then failed twice for real reasons, both mine:
   - run 1: CS0103 `StopApi49` — the `\bApi44\b` sed skipped `StopApi44`/`Api44Services`/`Api44Record`
     (word-boundary trap: `\b` does not match before a word char), fixed 74443cf41.
   - run 2: 6 test failures, "attempt to index a nil value" — my test fixture mods still wrote
     `api = 44` (`p44`/`new44`), so the new gate stopped giving them `ffxu.progress`. Fixed 35bd7dffb:
     fixtures renamed `p49`/`new49` with api 49; the below-gate `old43` fixture stays at 43 (it
     asserts nil).
   - Final run: **371 passed / 0 failed / 0 skipped, Unity exit 0** (.scratch/unity-EditMode.58xfMy0W.xml,
     log .scratch/completionist/editmode-merge2.log).
5. **Build + live** — `tools/unity.sh build linux64`: "FFXU build linux64: Succeeded (0 errors)";
   synced with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/completionist tools/xleft.sh sync` (player at
   35bd7dffb). Round-4 live script `.scratch/completionist/live-runs-round4.sh` (same per-step PASS
   gate + marker freshness + `LIVE_DONE fail=<n>` protocol), both steps PASS:
   - `r4-chk-108-rem-720`: "ffx selftest completionist: PASS: checklist opens, folds, closes"
     (devsave 108, 1280x720, remastered).
   - `r4-nav-rem-1280`: "ffx selftest airship-lang: navmap main ready map=382 … shown=[0..8]"
     (navmap main/list/row1/row6 pictures).
   `LIVE_DONE fail=0`. Pictures fetched with `xleft.sh fetch` and looked at directly: the open
   checklist caps and scrolls inside its panel at 720 (window "Completionist 60/83", 11 groups,
   Al Bhed Primers 25/26 expanded with ✓ marks), and the NavMap HUD card matches the highlighted
   row ("Left in Sin — Nothing left in this region" on row 0; "Left in Kilika Port · · Sphere 6" on
   row 6) — the round-3 behaviour survives the merge unchanged.
