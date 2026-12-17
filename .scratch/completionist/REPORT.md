ready 56ab75541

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
   sits bottom right (x 12, y 120, w 280, safe area) clear of Airship Helper and Primer Helper (top
   right) in both looks.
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
- Live runs (strict script, below): **10/10 steps PASS, `LIVE_DONE fail=0`, script exit 0.**

## Live runs (strict script, `.scratch/completionist/live-runs.sh`)

Each step is passed only if the player log xleft pulls back **for that step's own run** carries the
step's PASS line: the log must exist and be newer than a start marker written just before the run,
so a previous step's leftover log can never be the evidence (the lead's rule). No PASS line, or a
non-zero xleft exit, prints `<name> STEP FAIL` and sets fail=1; the script ends
`LIVE_DONE fail=<0|1>` and exits 1 if any step failed. The `airship-lang` pattern was dropped from
the pass patterns per the lead.

Step results (verbatim lines from `.scratch/completionist/live/live-runs-main.log`):

- `chk-108-rem-720 EXIT=0 PASS: ffx selftest completionist: PASS: checklist opens, folds, closes; cost: window open 6s (960 frames): mainWork mean 2.423 ms / p95 3.142 ms, render mean 0.733 ms / p95 1.006 ms, gpu mean 1.307 ms / p95 1.747 ms; gap mean 6.251 ms / p95 6.254 ms`
- `chk-108-rem-1680 EXIT=0 PASS: ffx selftest completionist: PASS: checklist opens, folds, closes; cost: window open 6s (960 frames): mainWork mean 2.711 ms / p95 3.343 ms, render mean 0.826 ms / p95 1.099 ms, gpu mean 1.351 ms / p95 1.952 ms; gap mean 6.256 ms / p95 6.256 ms`
- `chk-108-cla-720 EXIT=0 PASS: ffx selftest completionist: PASS: checklist opens, folds, closes`
- `chk-108-cla-1680 EXIT=0 PASS: ffx selftest completionist: PASS: checklist opens, folds, closes`
- `chk-7-rem-720 EXIT=0 PASS: ffx selftest completionist: PASS: checklist opens, folds, closes`
- `chk-7-cla-720 EXIT=0 PASS: ffx selftest completionist: PASS: checklist opens, folds, closes`
- `nav-remastered-1280 EXIT=0 PASS: ffx selftest airship-lang: navmap main ready map=382 lang=1 asset=/map/hiku/hiku22/ size=1280x720 uiOverlay=True leftDocked=False shown=[0,1,2,3,4,5,6,7,8]`
- `nav-classic-1280 EXIT=0 PASS: ffx selftest airship-lang: navmap main ready map=382 lang=1 asset=/map/hiku/hiku22/ size=1280x720 uiOverlay=True leftDocked=False shown=[0,1,2,3,4,5,6,7,8]`
- `nav-remastered-1680 EXIT=0 PASS: ffx selftest airship-lang: navmap main ready map=382 lang=1 asset=/map/hiku/hiku22/ size=1680x720 uiOverlay=True leftDocked=True shown=[0,1,2,3,4,5,6,7,8]`
- `nav-classic-1680 EXIT=0 PASS: ffx selftest airship-lang: navmap main ready map=382 lang=1 asset=/map/hiku/hiku22/ size=1680x720 uiOverlay=True leftDocked=True shown=[0,1,2,3,4,5,6,7,8]`

The NavMap window's own evidence, the mod's region lines (identical in all four nav runs,
`[mod completionist] nav …` in the pulled player logs): the shared airship self-test moves the
cursor over two destinations (`--airship-rows=1,6` — two different regions, Besaid and Kilika):

```
[mod completionist] nav bevelle rows 1: Nothing left in this region.
[mod completionist] nav baaj rows 1: Nothing left in this region.
[mod completionist] nav besaid rows 2: · Sphere 1
[mod completionist] nav kilika rows 1: · Sphere 6
```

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

## Cost with a window open

- Round-3 live numbers, checklist open over the Esc menu on the late save (108), 6 s each, 60 fps
  headless (work = main-thread CPU frame time minus present waits — the rule: cite work, not the
  gap; the gap is reported beside it):
  - 1280x720 remastered (960 frames): **mainWork mean 2.423 ms / p95 3.142 ms**, render mean 0.733 /
    p95 1.006 ms, GPU mean 1.307 / p95 1.747 ms; gap mean 6.251 / p95 6.254 ms (vsync-bound).
  - 1680x720 remastered (960 frames): **mainWork mean 2.711 ms / p95 3.343 ms**, render mean 0.826 /
    p95 1.099 ms, GPU mean 1.351 / p95 1.952 ms; gap mean 6.256 / p95 6.256 ms.
  The window's cost is a small fraction of a 16.6 ms frame; the wide window adds ~0.3 ms of main
  work. Verbatim lines are in the step PASS lines above (the two `cost:` lines).

## Pictures

- 28 pictures, fetched from x-left into `.scratch/xleft/shots/` (all 450 KB+, 25 MB total — none
  black/empty by size):
  - Checklist, every step `01-checklist-folded.png` (window open over the Esc menu, all groups
    folded) + `02-checklist-open.png` (first group unfolded, member rows): `chk-108-rem-720`,
    `chk-108-rem-1680`, `chk-108-cla-720`, `chk-108-cla-1680`, `chk-7-rem-720` (early save, Besaid),
    `chk-7-cla-720`.
  - NavMap, every step `nav-<tag>-main.png` (destination screen) + `-list.png` + `-row1.png` +
    `-row6.png` (the window over two different selected regions): `nav-remastered-1280`,
    `nav-classic-1280`, `nav-remastered-1680`, `nav-classic-1680`.
- Honest caveat: this model does not read images — the visual evidence here is the drawn titles and
  region lines in the player logs (`checklist folded: title '…'`, `checklist open: first row
  unfolded`, `[mod completionist] nav <region> rows N: <first row>`, all quoted above), with the
  PNGs as the owner-checkable record. The lead checked round-2's pictures already.

## Notes

- Known flake `ModdingTests.NativeCapsStopHugeAllocationsAndPatternDos` did not fire in these runs.
- Mod budget: the polls are host work (BeginHost around the read; the cache means an unchanged save
  spends one fingerprint check, no allocation).
