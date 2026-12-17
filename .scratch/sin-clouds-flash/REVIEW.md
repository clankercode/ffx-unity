land with follow-ups
reviewed head 16ce69ba7

# B405 sin-clouds-flash: review

Reviewed lane head 8c315c1c8 (ready 41e8b1a29). ffxu-dev (ae4ecee6a) was already merged; no merge needed. One fix
commit: 16ce69ba7.

## Findings

1. **The test fails first and is not tautological.** I forced `GrowthHold.BlendUnwritten` to true (WithholdUndrawn
   off) without committing it, then ran `CloudSlotNoIndexUsesIsNotBlendedFromWhenItIsDrawn`. Result: 2/2 failed,
   "Expected: 0.0f But was: 1.0f" (the leftover alpha 1 used as the blend start). Restored, both pass. The test builds
   the stale slot from index coverage alone: same vertex and index counts in both updates, in-range UVs, and set
   colours. So only B479's index-coverage rule can pass it. It also checks the start-colour flags path against
   `StartsReference`, that the other 47 quads still blend, and that exactly 4 vertices are withheld.
2. **The diagnostics stay out of the draw path.** `FlashQuads`, `DumpQuads` and `FlatUvCensus` are called only from
   `CloudFlashSelfTest`. Nothing in `Build` or the frame path calls them, and they add no per-frame fields or
   allocations to normal play: three lazily sized scratch arrays on `EffectDrawView`, empty until the self-test runs.
   The bounds are safe:
   - Corner reads stop at `VisibleVertices` (or `Vertices` in DumpQuads), which is no more than the frame's arrays.
   - `_dumpUsed` reads only `q..q+3` under `q+4 <= Vertices`.
   - StartAlpha and the start reads in the dump are guarded by `StartColours.Length >= at + 4`, and
     `StartPositions` is grown together with it in `EffectBlend.Starts`.
   - `_dumpIdx` is sized `3*IndexCount+3`, enough for AppendPrimitives' output.
3. **Fixed: the 256-entry alpha buffer was safe but truncated.** Each draw stopped counting at 256 quads, so on a
   draw with more than 1024 vertices the quads past 256 were never checked for HotStarts. That is a silent false
   PASS for `--cloud-tex` on larger draws. The buffer now grows to the draw's quad count (16ce69ba7).
4. **Fixed: the self-test did not fail closed.** It was gated by `BuildFlavor.IsDev` (correct), but had three gaps:
   - If the deadline hit mid-measurement, the loop exited, and with 0 hot starts the run reported **PASS** having
     measured little or nothing.
   - A run that never saw a cloud quad (wrong room, wrong `--cloud-tex`) also passed.
   - A malformed `--cloud-cam` threw in the coroutine, so the player never quit.

   Now the run must see all `--cloud-updates` updates and at least one quad, or it FAILs ("not measured: …").
   `--cloud-cam` is parsed with TryParse and checked for 6-7 finite numbers, with a FAIL message on error. An
   `Update` watchdog FAILs the run 30 s after the deadline if the coroutine died or stalled (16ce69ba7).
5. **Dead diagnostics: none.** The self-test writes `DumpQuads` to `quads.txt` and `FlatUvCensus` to
   `flat-uv-census.txt`; both are the lane's evidence (the flat-UV cause was ruled out with the census). They are
   kept as is.

## Checks (after the fix)

- `tools/unity.sh check`: FFXU compile ok.
- EditMode `Effect|Fx|GameFrames|Flicker|AtOne|Sin|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|TextCoreTestFonts`:
  **282 total, 278 passed, 0 failed, 4 skipped**, including both new cases.
- Red run (withhold forced off, not committed): 2/2 failed as expected.
- No live run: the fix touches only the dev self-test and diagnostics, not drawing. The lane's own live numbers stand
  (HEAD ×4/×1 0 hot starts, B479 off ×4 8).

## Follow-ups

1. The cloud-colour difference against the owner's video is still open (lane report follow-up 1). It is a look-parity
   question, not this bug.
2. The luma detector counts moving particles such as the ×4 sparkle streak (lane report follow-up 2).
3. The self-test's 60 fps clip still runs after a FAIL-worthy count. It is harmless and is the evidence, so I left it.
