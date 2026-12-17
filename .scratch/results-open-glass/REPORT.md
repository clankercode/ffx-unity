ready 98257011b

# B504 results-open-glass — the results panel's glass is there from its first frame

## Lead review fix (commit 8b541f290)
The lead review found the one leftover: `StartCloseFade` (the old call at ~line 917) started the
whole-panel close fade from the content's appear value, so a close that begins inside the 0.26 s
fade-in (fast skip, auto battle at x4) made the root jump from 1 to ~appear in one frame — the
glass pops darker. The fix starts the fade from the root's real drawn opacity
(`CloseFadeStart(DrawnOpacity(_root), _fadeOut)`; the root sits at 1 while the opening runs, so
the fade descends from there and `CloseFadeStart` keeps a current fade that is already lower),
while the content keeps its own fade, so the drawn text only ever moves as the two fades
multiply. The trigger is now `StartCloseFade()` (test seam `NotifyClosingForTest`); production
behaviour when fully open is unchanged.
- Fail first (EditMode): `ACloseThatStartsInsideTheOpenFadeDoesNotJumpTheGlassOrTheText` — open,
  stop at appear 0.3, mark the backdrop as present, close, one frame: **glass 1.000 → 0.218
  (allowed one step, 0.135)**. Evidence `.scratch/results-open-glass/closefade-failfirst.xml`.
- After the fix: both new rules green; the brief's filter rerun **240 total / 240 passed / 0
  failed / 0 skipped** (`.scratch/unity-EditMode.QfAcMS6J.xml`); `tools/unity.sh check` compile
  ok before and after re-merging ffxu-dev (98257011b). `CloseFadeStartMatchesAppearOpacity…`
  gained the root-at-1 case (`CloseFadeStart(1, 1) == 1`).

## Owner report (build 227)
The battle-results panel was mostly transparent until the S.Lv stuff was filled in: the old
opening (`OpeningHolds`/`OpenHoldMax`) kept the whole root at opacity 0 for up to 0.6 s while
rows joined, then faded the whole panel together (glass + background + gradient + text) over
0.26 s. Live measured before the fix: the panel's glass was 0.012 on its first frame and only
reached 1.000 about 2 s later (both looks).

## What changed
- `BattleEndView` (unity/FFXUnity/Assets/FFXU/Runtime/UI/BattleEndView.cs, commit ff3439c1e):
  - The root's opacity is 1 from the panel's first frame, so the panel's glass, background
    and the backdrop behind it are fully there at once; the close fade
    (`FadesPanelOnClose` → root opacity) is unchanged.
  - Only the content fades in over PanelIn 0.26 s: new `ApplyContentOpacity(e)` fades
    `_head, _apSection, _spoils, _fullBox, _hintRow` (its applied state is cached, drift
    ≤ 0.002 skips a write). Rows may still grow in under the steady glass.
  - `OpeningHolds`/`OpenHoldMax`/`_openHoldT` removed (dead).
  - New rule function `GlassHoldsText(glassFade, textFade) => glassFade + 0.002 >= textFade`
    and test accessors `PanelGlassFadeForTest`, `ContentFadeForTest` (drawn opacity =
    resolvedStyle.opacity walked up the parent chain).
  - Frame ring (B461) stride extended to 5 floats: +[4] `PanelHeightMoving`; new
    `LoggedHeightMoving(int)`; `[1]` now stores the content fade so the B386 exchange
    self-test's "whole on screen" is content-whole, with its stability window moved to
    "after the last height-moving frame before the exchange" (`GearExchangeSelfTest.cs`).
- `ResultsGlassSelfTest` (`--results-glass-clip=`): new `panel-alpha.csv` per frame —
  clip/update, open/end_state/results_done, panel px, panel glass, content fade, held,
  phase, height-moving, gradient/backdrop (mode, fades, dim alpha, has visual), look.
  `BattleEndView.LogFrames` is on only while the clip reads it. Documented in
  `docs/dev-tools.md` (from commit 0dd4a923d, the same commit as the ring/instrumentation).
- `PcMenuBackdrop`: internal `DimAlpha` for the clip log (0dd4a923d).

## Fail first (EditMode, pre-fix tree 0dd4a923d)
Filter `BattleEnd`: **56 total / 54 passed / 2 failed** — the two new cases
`TheResultsGlassIsThereFromItsFirstFrameWhileTheRowsGrowIn` (16:9 UI scale 100% / 162%)
failed with "frame 0: glass 0.01, text 0.01". Evidence:
`.scratch/results-open-glass/editmode-failfirst.xml`.

## Tests after (committed tree ff3439c1e)
`python3 -I tools/check-test-filter.py` on the brief's filter: ok (selects all of
`BattleEndGearExchangeTests`, the only touched class). EditMode filter
`BattleEnd|Results|PcMenuBackdrop|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`:
**238 total / 238 passed / 0 failed / 0 skipped**
(`.scratch/unity-EditMode.OQIDUgNS.xml`). `tools/unity.sh check`: compile ok. No ModdingTests
flake in this filter.

## Class audit — panels that animate height/content in
Only the battle-results panel changed. The rest were checked and left as they are:
- **Battle results (BattleEndView)** — the only panel whose background lagged its content
  (root-fade opening). Changed as above.
- **Esc shell pages** (pc-menu shell/B7): the whole card layer fades in together — glass and
  text arrive with the same alpha, so the glass is never clearer than the text. No change.
- **Gear / gear exchange** (B386): cross-fade between columns; the panel background is drawn
  throughout; the exchange self-test still passes (its "whole on screen" rule updated to
  content-whole after the last height-moving frame). No change.
- **PickupFeed toasts**: each row's background and text fade together as one row. No change.
- **IntroSkipHint, AutosaveChocobo toast, CtbBar, SpoilsModelStage, PcMenuModCard,
  AnywhereLoadView**: not panels whose own background lags their content (hints/toasts/over
  -the-field layers, or opaque chrome present from the first frame). No change.

## Live evidence (x-left, developer saves only; devsave 7, battle 6,0,0, windowed, muted)
Baseline player from instrumentation commit 0dd4a923d, fixed player from ff3439c1e.
`panel-alpha.csv` per frame (clip frame = JPEG index), 4 frames each look:
first panel frame, +0.25 s, +0.5 s, filled.

| look | run | first panel frame glass/text | filled at | verdict |
|---|---|---|---|---|
| Remastered | 20261217-150119-1227868 (baseline) | **0.012 / 0.012** → 1.000 only at ~f143 | clip f145 | before FAIL |
| Classic | 20261217-150243-1283621 (baseline) | **0.012 / 0.012** → 1.000 only at ~f149 | clip f151 | before FAIL |
| Remastered | 20261217-151216-1681212 (fixed) | **1.000 / 0.012** (content fades 0.012→1.000 over ~16 frames) | clip f151 | after PASS |
| Classic | 20261217-151333-1737306 (fixed) | **1.000 / 0.012** | clip f152 | after PASS |

Worst glass−text margin after: +0.000 (glass == text) only during the whole-panel close fade
and once with both at 1.000 — the brief's rule holds. The backdrop's per-frame columns are in
each `panel-alpha.csv` (Remastered opens over the real capture: dim 0.60; Classic over the
gradient). Runs exited 0, log-scan 0 exceptions on all four.

Files in `.scratch/results-open-glass/`: `baseline-{remaster,classic}/` and
`fixed-{remaster,classic}/` (frames 0000.jpg…, `panel-alpha.csv`, `frames.csv`,
`frame-{first,q25,q50,filled}.jpg`), `*-summary.txt`, `editmode-failfirst.xml`,
`fix-battleendview.patch`, `clip-alpha.py`, build/check/test logs.

## Follow-ups
- Remastered's close fade still fades glass and text together (unchanged, per brief it is
  fine); if the owner ever wants the panel to keep its glass on close, that is a separate
  brief.
- `ResultsSmoothSelfTest`'s parent-walk opacity logic was compatible (all 238 pass); no
  change needed there.
- Lead: the 4 before/after frames per look are ready to look at in
  `.scratch/results-open-glass/{baseline,fixed}-{remaster,classic}/frame-*.jpg`.
