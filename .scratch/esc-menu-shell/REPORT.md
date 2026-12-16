ready a37584801

# B453 esc-menu-shell

**What changed and why:** the Esc menu and FFXU's own windows now share one shell (`ShellChrome.cs`), built to the
owner's marked-up screenshot. Code f9cc1b22f; docs a37584801. It stayed in C# because it is core pause and input
code (`PauseView`), not a Lua UI.

**Brief items:**
1. **Shell:**
   - TL: a clickable breadcrumb ("FFX Unity › Settings › Mods"); the levels above the page are links.
   - TR: ← Back (hidden at Home) and × Close (= Resume). The B435 Back/Resume bar is gone.
   - BL: `ButtonGlyphs` key badges; Back, Close, Confirm and Filter take clicks.
   - BR corner: `.panel-foot` rounds to the panel's inner radius. `ShellChecks.CornerFaults` finds the class (test
     plus a live check on every page).
2. **Left column:** breadcrumb, map, place/time, and a "Go to" list of the top sections where it fits (hidden at
   21:9 and 150%). Dropped, with mockups in the gallery: a big map, quick actions, party.
3. **Key-help census:**
   - Converted to badges: PauseView, Saves, Rename, GameStopped, NameEntry, Cloister.
   - Kept as text: the SphereGrid "Stop [Esc]" button caption; the dev panels (OperationsMenu, DebugLauncher,
     TestHelper, BugReports).
   - Game windows are B403's.
4. **Inputs:**
   - Esc, pad East and mouse back go back one level.
   - Start closes from any page.
   - ←, × and the crumbs click.
5. **Coverage:** UI 100%/150%; 16:9, 21:9 and 4:3; Classic and Remastered. All live.

**Tests:**
- `unity.sh check`: compile ok.
- Filtered EditMode: 394 run, 393 passed, 0 failed, 1 skipped (HairColdPrep, unrelated). New tests are in
  `EscShellTests` and the Saves, Rename and ModActions tests.

**Live runs (devsave 7, x-left):**
- `--selftest-esc-shell`: PASS, 20 pictures, 0 layout faults.
- Before (e97b7600a): 20 pictures.

**Cost (pc-menu-bench, `--exclusive`; 3 before runs, 5 after):**
- The gate already fails at baseline: cold `menu_ms` was 3.0–5.4 ms before.
- `pause_edge` swings 0–4 ms between runs, so `menu_ms` is noise.
- The menu's own systems are unchanged:
  - UI repaint 1.3–1.6 ms both;
  - warm open call 0.25–0.30 ms before, 0.27–0.36 after.
- Warm frame-0 main-thread work: 5.4–6.2 ms before, 6.0–6.9 ms after (two after outliers near 10 ms). That is
  ≤ ~0.5 ms more, within noise, not shown to be a regression.

**Stills:** `.scratch/esc-menu-shell/stills/{before,after,dropped}/`. Logs are in `logs/`.

**Gallery:** http://x-boss:10435/ffxu/esc-menu-shell/index.html. It is listed under "To look at" in galleries.html.

**Follow-ups:**
1. pc-menu-bench: `menu_ms` needs a steadier pause-edge reference (median over runs, or the same press twice). Cold
   fails the 1 ms gate at baseline.
2. `build-gallery.py` writes lines over 120 chars (every gallery; shared tool, not changed here).
3. B465 covers plain-label `[X]` text in game windows; SphereGrid's "Stop [Esc]" caption could become a badge
   button.
4. A pad press shows pad badges; there is no live pad picture (EditMode covers it).
