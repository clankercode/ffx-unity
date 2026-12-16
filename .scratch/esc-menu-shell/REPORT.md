ready a37584801

# B453 esc-menu-shell

**What changed:** the Esc menu and FFXU's own windows share one shell (`ShellChrome.cs`), built to the owner's
marked-up screenshot. Code f9cc1b22f; docs a37584801. C#, not Lua: core pause/input code (`PauseView`).

**Brief items:**
1. **Shell:**
   - TL: clickable breadcrumb ("FFX Unity › Settings › Mods").
   - TR: ← Back (hidden at Home) and × Close (= Resume). The B435 Back/Resume bar is gone.
   - BL: `ButtonGlyphs` badges; Back, Close, Confirm and Filter click.
   - BR: `.panel-foot` rounds to the panel's inner radius; `ShellChecks.CornerFaults` checks the class (test + live).
2. **Left column:** breadcrumb, map, place/time, and a "Go to" list of top sections where it fits (hidden at 21:9
   and 150%). Dropped, with mockups in the gallery: big map, quick actions, party.
3. **Key-help census:**
   - Badges: PauseView, Saves, Rename, GameStopped, NameEntry, Cloister.
   - Text kept: SphereGrid "Stop [Esc]" caption; dev panels (Operations, DebugLauncher, TestHelper, BugReports).
   - Game windows are B403's.
4. **Inputs:** Esc, pad East and mouse back go back a level; Start closes from any page; ←, × and crumbs click.
5. **Coverage:** UI 100%/150%; 16:9, 21:9, 4:3; Classic and Remastered. All live.

**Tests:** compile ok. Filtered EditMode 394 run, 393 passed, 0 failed, 1 skipped (HairColdPrep, unrelated). New:
`EscShellTests` + Saves/Rename/ModActions tests.

**Live (devsave 7, x-left):** `--selftest-esc-shell` PASS, 20 pictures, 0 layout faults. Before (e97b7600a): 20.

**Cost (pc-menu-bench, `--exclusive`; 3 before, 5 after):**
- The gate fails at baseline: cold `menu_ms` 3.0–5.4 ms before.
- `pause_edge` swings 0–4 ms, so `menu_ms` is noise.
- Own systems unchanged: UI repaint 1.3–1.6 ms both; warm open call 0.25–0.30 vs 0.27–0.36 ms.
- Warm frame-0 work 5.4–6.2 ms before, 6.0–6.9 after (two outliers near 10): ≤ ~0.5 ms, within noise.

**Stills:** `.scratch/esc-menu-shell/stills/{before,after,dropped}/`.

**Gallery:** http://x-boss:10435/ffxu/esc-menu-shell/index.html (in galleries.html, "To look at").

**Follow-ups:**
1. pc-menu-bench needs a steadier pause-edge reference (median over runs).
2. `build-gallery.py` writes lines over 120 chars (all galleries; shared tool).
3. B465 covers plain-label `[X]` text in game windows.
4. No live pad-badge picture (EditMode covers it).
