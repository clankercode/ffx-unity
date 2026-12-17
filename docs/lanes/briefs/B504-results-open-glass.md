# B504 results-open-glass: the Battle results panel is see-through until its S.Lv rows fill in

Owner report, build 227 (after B461 ui-polish-5), Remastered. Read only its text, screenshot, `map.png` and
`snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-17b/reports/2026-12-17_1304_kino01/` (Mushroom Rock Valley, kino01): "the battle screen is like mostly transparent until
   S.Lv stuff is filled in? Not sure why, but it seems unnecessary." The screenshot is after the fill: the panel looks
   right (dark glass, all rows).

## What is known

- Results panel: `Runtime/UI/BattleEndView.cs` (backdrop `_backdrop.GlassFade`, `ShowBackdropLayer`),
  `UI/PcMenuBackdrop.cs` (`GlassFade`), `UI/ResultsBackdropCapture.cs`, `UI/Battle/ResultsSizeAnimator.cs` (rows
  grow in; `RowContentOpacity`), self-tests `ResultsGlassSelfTest`, `ResultsSmoothSelfTest`. Lanes: B50 results-glass,
  B106, B461 ui-polish-5 (panel-height fixes).
- Likely: the panel's glass/backdrop fades in over the same time as the rows grow, or its opacity is tied to the
  panel's growing height, so the first ~second shows the field through an almost clear panel.

## Do

1. Measure it: a 60 fps clip from the battle's end into the filled results (`ResultsGlassSelfTest --results-glass-clip=`
   does this), the panel's glass alpha and the backdrop's per frame in the log.
2. Fix it so the panel's glass and background are fully there from the panel's first frame (a short fade of the whole
   panel together is fine, but the glass must never be clearer than its text); the rows may still grow in.
3. Fix the class: every FFXU panel that animates its height or content in (results, Esc shell pages, gear, toasts)
   keeps its background opaque while the content animates. Check them; list any you change.
4. Tests that fail first (EditMode): the glass alpha rule for the first frames.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BattleEnd|Results|PcMenuBackdrop|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (use the real class names) and `python3 -I tools/check-test-filter.py` on it.
- Live on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/results-open-glass`, developer saves only: the clip and 4
  frames (first panel frame, 0.25 s, 0.5 s, filled), before and after, both looks. The lead looks at them; you measure
  the panel's mean alpha per frame from the log.

Runner: DeepSeek-Flash (trial); Opus-medium review; the lead checks the pictures.
