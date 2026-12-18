land with follow-ups
reviewed head e83a6a95aabca322b1ba803bc06697090a0290c5

## Findings

1. **Source scan had a false-pass hole (fixed).** `NoOtherValueSliderExistsInTheRuntime` matched only
   `new Slider(` / `new SliderInt(`. A probe file constructing `new UnityEngine.UIElements.Slider()`
   passed it (verified: test Passed with the probe present). Hardened to allow dotted qualifiers.
2. **Stale reserve across open/close (fixed).** The close path hides `_root`; the footer's
   GeometryChangedEvent never fires while hidden, so a raised `bottom` from a tall footer survived
   into the next open until the footer re-laid out (one-open dock lift). Now reset on close.
3. **Dock min-height could overflow a tiny column (fixed).** When the footer + topbar exceeded the
   window, `dockMin` stayed positive and the flex-grow dock could be pushed back into the footer.
   Clamped to the height the column actually has.
4. **Geometry tests do not fail against the full old slider by themselves.** With the old
   PcMenuSlider.cs (plus test accessors) under the NEW stylesheet, all 5 pass: the new USS is
   self-consistent with the old `left`-only layout. The pair (old code + old USS) fails to compile
   against the tests (missing FillForTest/KnobDotForTest), so the class as shipped is guarded, but
   the geometry assertions alone do not pin the old bug. A deliberate knob-offset probe
   (margin-top -20px) fails `HandleIsCentredOnTheTrackAndFillEndsAtTheHandle` (verified red).
5. **8-language census is stand-in text, honestly labelled.** `TallTextByLanguage` uses synthetic
   strings at roughly the longest node-text length per language; EditMode tests never read the
   game's text files. It proves disjointness for tall footers in all eight languages' scripts at
   four windows, collapsed and open, and includes the guard that some case would have overlapped
   under the fixed 114 px reserve. It does not prove the game's own longest string is covered;
   the live self-test (below) covers the game's own text for its node only.
6. **First-frame flicker: possible in principle, bounded.** On open, `SyncFooterReserve` runs in
   `StepCameraAndVisuals` before layout settles, and via the footer's GeometryChangedEvent.
   Until the footer has a measured height the stylesheet's 114 px reserve applies; a footer
   taller than that can overlap on the first frame or two before the event fires. The geometry
   test's two-pass pattern (layout, sync, layout) is exactly the settle path. No flicker seen in
   the live stills; the worst case is a transient overlap at open with a very tall footer.
7. **Per-frame cost: none when idle.** `SyncFooterReserve` writes styles only when the computed
   values move by more than 0.5 px (cached), so steady state costs two layout reads per frame.
   No allocation in the path.
8. **Sliders: census holds.** Every value slider is `PcMenuSlider` (Audio 6 via PcMenuAudioRow,
   Interface scale, subtitle size). No `Slider`/`SliderInt`/`MinMaxSlider` constructions, no
   `.uxml` sliders, no other `.pc-slider*` consumers in runtime C#. Scroll views untouched.
   Pointer behaviour (press-takes-track-position, device-screen-x drag, lost-release tick,
   Ctrl+click/value-label entry with Enter/Esc) is unchanged code from B505; only the drawing
   and `Layout()` changed. `SetPosition` now always calls `Layout()` (guarded on width), which
   also fixes the fill ignoring resizes before first layout.
9. **Min/max ends verified in tests** (positions 0, 0.01, 0.99, 1 at three widths, plus both
   Settings pages at 1920x1080 and 1024x768): handle centre within 1 px of track centre, fill
   ends at handle centre, track >= 8 px (10 px), handle taller than track.

## Fixes

- `6db6579a1` lane(ui-fixes-7): review - source scan also catches a qualified Slider
  (red first: probe passed the old scan, fails the hardened one; probe removed)
- `97880e0f3` lane(ui-fixes-7): review - reset the footer reserve on close, clamp dock min
  (close-path style reset + caches; dockMin clamped to remaining column height)
- Merge of ffxu-dev (docs + airship-map tests only; no lane-file conflicts), ending at
  e83a6a95aabca322b1ba803bc06697090a0290c5.

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (before and after fixes).
- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`: ok, selects both grown
  test classes.
- `tools/unity.sh test EditMode "<filter>"` (`PcMenuSlider|SphereGrid|Settings|UserSettings|
  SubtitleSize|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|
  UiOrderTests|StaticTablesGuard`, written to .scratch/ui-fixes-7/filter.txt): 433 total,
  432 passed, 0 failed, 1 skipped (pre-existing HairColdPrepTests census skip), per the result
  XML. Same numbers before fixes, after fixes, and after the ffxu-dev merge.
- Live on x-boss hidden, developer save 7, player built from 97880e0f3:
  `--selftest-slider-control` PASS (0 misses; click-mid, ctrl-click entry, typed 80, Esc cancel,
  arrow step all pass) at 1920x1080; `--selftest-sphere-grid=stats` PASS at 1024x768
  (6 shots, both looks). After-stills read: handles centred on tracks with fill ending at the
  handle (Music selected row gold); Grid Stats panel clear of the node-info footer.
- Red probes: knob margin-top -20px -> geometry test Failed (1/1); qualified-Slider probe ->
  old scan Passed (hole), hardened scan Failed naming the probe file.
- `git diff --name-only ffxu-dev...HEAD`: 8 text files, no pictures/frames/clips/dumps.
  Privacy check clean before each commit.
- Owner PIDs 2496191, 1664712, 3191551 untouched; all runs via tools/xleft.sh --host x-boss.

## Implementer quality (MiniMax-M4)

Got right: the root cause (column-axis `align-items` centring sideways only) and the clean fix
(absolute track/knob on the centre line, fill ending at handle centre inside the track border).
The dock fix is the general one — measured footer height, not a bigger constant — with a
deliberate guard that at least one census case would have overlapped under the old reserve.
Tests are real Yoga layout tests (canvas passes, world-bound rects), including both Settings
pages and both window sizes, and the state test checks hover/selected/drag colours against
resolved styles. Honest report: it flags its own wrong first diagnosis, the stand-in nature of
the language census, and that stills predated the merges.

Missed: the source scan's qualified-name hole (finding 1) — a guard that only works for the
spelling the author imagined. The close-path stale reserve and the tiny-window overflow
(finding 2/3) are the kind of lifecycle edges a first pass tends to skip. Testing the geometry
against the old stylesheet+code pair would have shown the tests lean on the new accessors
(finding 4). None of these are live bugs in the shipped behaviour; the scan hole was the only
one that could let a future regression through silently.

Cleanliness: small, scoped diff (3 runtime files), no drive-by changes, commits with clear
subjects, .meta committed for the new test file, no stray assets. The test file is long but
structured. Overall a competent trial lane: correct mechanism, good tests, with the usual
edge-case gaps a review exists to catch.

## Follow-ups

- Consider a census against the game's own longest node strings (from text files at build
  time, not in EditMode) if a node is ever found taller than the stand-ins.
- The footer's fixed English strings ("Unlocked by", hints) remain English-only; outside this
  brief, already noted by the implementer.
- Subtitle-size row has no before-still (implementer's note; after-still exists in the sheet).

## Owner check

In Settings > Audio and Interface every slider handle sits on its track and moves the same
way; in the Sphere Grid with Grid Stats open, the stats never cover the node-info footer, at
4:3 and wide, in both looks.

## New stills

- .scratch/ui-fixes-7/review-slider-audio.png (1920x1080, Audio page, post-fix player)
- .scratch/ui-fixes-7/review-grid-remastered.png (1024x768, Grid Stats expanded, post-fix player)
