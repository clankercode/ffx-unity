# B494 watermark-font-prewarm: no first-use hitch when FINAL FORM first shows

B491 follow-up 1 (BACKLOG, B491 boss-bars-nits). At a boss's final form, the first frames with the FINAL FORM
watermark allocate 207 KB (1st frame) and 4.98 MB (8th frame), and the 4th frame's main work is 18-33 ms (settled
hold: 4.4-5.1 ms). B491's reviewer showed the two UI filter shaders are not the cause (warming them bought nothing,
f981b32f2). The likely cause is `ModFontRegistry.ResolveWatermark("cinzel")` (Runtime/UI/ModFontRegistry.cs) creating
a 1024x1024 wide-padding dynamic SDF font asset and rasterising its glyphs the first time the watermark is drawn
(ModHudView.cs, the `watermark ?` lines).

## Do

1. Confirm the cause first: time `ResolveWatermark` + the glyph rasterisation on first use (a Stopwatch around them in
   the self-test, or the self-test's per-phase hitch line, `ffx selftest boss-bars: hitch phase ...`, B491 c6b635b60).
2. Prewarm off the hot path, the general way: whenever a mod HUD declares a watermark font (or the boss bars mod is
   loaded), create the watermark asset and add the characters it will draw ("FINAL FORM" and the mod's own watermark
   text, upper and lower case) at battle load or boot, the way PauseView warms its font (`_warmFont.TryAddCharacters`,
   batched, PauseView.cs ~544/591). Not per frame; once per font and text. Keep boot cost small (measure it).
3. If the cause is something else (layout, mesh, texture upload), fix that instead and say what it was.
4. Tests that fail first: an EditMode test that resolving + prewarming leaves every "FINAL FORM" glyph already in the
   watermark asset's character table (no glyph added on first draw), and that the prewarm runs once.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BossBars|ModFontRegistry|ModHud|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  (+ any class you add), and `python3 -I tools/check-test-filter.py` on it.
- Live, before and after, same box: `tools/xleft.sh --host x-boss run --headless --fresh --timeout 180 --
  --selftest-boss-bars=boss --devsave=100 --battle=<B491's battle 72 args: see BossBarsSelfTest.cs header and
  .scratch/landed/boss-bars-nits/REPORT.md> --mods --assume-focus`, 3 runs each; report the hitch lines (1st/4th/8th
  frame main work and allocations) and the boot or battle-load cost of the prewarm.

## Not this lane

The blur's own cost (B491 follow-up 2) unless it falls out of the measurement.
