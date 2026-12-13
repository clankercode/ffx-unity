ready ce31e9537

# B269 small-followups

1. **Boot glyphs over updates (B263 a).** `PauseView` queues `WarmGlyphs` + active `LanguageGlyphs` (and language switches) and warms up to `WarmGlyphSliceSize = 2` uncached Lato glyphs (`HasCharacter`) per `_warmStep` after step 0, holding `_warm` until done; `GlyphWarmupSelfTest` logs `bootWarmMaxMs`, `bootWarmSteps`, and `stepsMs`.
   - *Test:* `UiWarmGlyphsTests.BootAndLanguageGlyphWarmUpSpreadsAcrossMultipleUpdates` passes; mutating `WarmUp` back to one synchronous `TryAddCharacters` fails (`HasPendingGlyphWarm` expected `True`, was `False`).
   - *Live (`devsave=109`, `x-boss --headless`, `--selftest-glyph-warmup --no-picker-3d`):*
     - `de`: before `5.882 ms` (1 update, `before-glyph-de.log`) → after 17 glyph updates (20 warm frames, `after-glyph-de.log`): step 0 `3.46 ms` (one-time Mono JIT of `TryAddCharacters`; 0 in IL2CPP), steps 1–16 mean `0.43 ms` / median `0.39 ms` (`0.26–0.67 ms`); all 6 opens `chars=+0`, PASS.
     - `es`: before `6.236 ms` (1 update, `before-glyph-es.log`) → after 19 glyph updates (21 warm frames, `after-glyph-es.log`): step 0 `3.40 ms` (Mono JIT), steps 1–18 mean `0.41 ms` / median `0.41 ms` (`0.23–0.60 ms`); all 6 opens `chars=+0`, PASS.

2. **ActorFadeDepth sizing test (B262 a).** Added `Prepare(Camera?)` + test seams in `ActorFadeDepth` and `ActorFadeDepthTests.PrepareRebuildsFullResolutionTargetOnSizeChangeAndRetiresOldOne`: verifies initial `1280×720` target, unchanged-size no-op, resize rebuild to `1920×1080`, retirement queue, and destroy after 4 `Prepare` calls. Mutating `Prepare` to keep the old size fails (`not same as RenderTexture`).

3. **Far-fly warmth vs fade (B262 b).** Aligned `PyreSmokeMath.FarWarmthFloorPx` to `FarGlowFloorPx` (`13f`, matching `PlacedGlow`). Removes warmth on unfaded 13–20 px flies while `ikai06` far flies (`devsave=51`, warp `193`, Remastered, `x-boss --headless`) keep their golden-green match at `dcam ~ 224` (`42.9°–45.4°` vs `cards` `48.3°–59.7°`, vs `--no-far-fly-fade` `56.7°–77.8°`; `ikai06-far-{before,after,cards}.png`, `ikai06-mid-{before,after}.png`).
   - *Test:* `PyreFarFlyTests.AFarFlyWarmsTowardTheGamesHueWhileANearOneStaysExact` covers near (`z=86`), 13–20 px mid (`z=147`), far (`z=340`), far death burst, and `--no-far-fly-fade` in Jobs and Managed; mutating `FarWarmthFloorPx` to `20f` fails.

4. **Docs (B262 d).** Updated `docs/dev-tools.md` (`--farplane-cam` from/look-at world points, not Euler angles; `--selftest-glyph-warmup` new fields) and `Runtime/UI/README.md`.

## Checks & cleanup
- `tools/unity.sh check`: ok (`0 Error(s)`).
- `tools/unity.sh test EditMode "UiWarmGlyphs|ActorFadeDepth|PyreFarFly|PyreSmoke|FieldPyreflies|PcMenuTests"`: **129 passed, 0 failed, 2 skipped** (Null-device R32F). Mutation run: **3/3 failed**.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/small-followups tools/xleft.sh sweep 7 15 27` (`ce31e9537`): **3/3 PASS**, 3 exact matches, mean RGB `9.224 / 6.888 / 6.681` (median `6.888`, worst `9.224`).
- Privacy clean (`tools/check-privacy.py`). Lua-first: stayed in C#/docs (TextCore atlas, URP RenderTexture lifecycle, Burst math, docs).
- Boxes cleaned (`x-boss`, `x-left` `clean --all`). Left in `.scratch/small-followups/`: `PROMPT.md`, `STATE.md`, `REPORT.md`, `REVIEW.md` (B257), `measure_flies.py`, cited logs (`{before,after}-glyph-{de,es}.log`) and pictures (`ikai06-{far,mid}-{before,after}.png`, `ikai06-far-cards.png`).
