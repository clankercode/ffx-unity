review fire-looks: land with follow-ups
30ab4141

# Review of lane B131 `fire-looks` (Opus, effort high)

Reviewed `lane/fire-looks` at 7e70c1c9 (code 3e9547bb, merge b006fd18), after merging `ffxu-dev` (18d66583, docs
only). One fix commit (below); everything else is a finding or a follow-up.

## Verdict in one paragraph

The owner's complaint is fixed: Al Bhed Home and the Bikanel wreckage now read as the game's faint wisps
(fire-area p95/p99 brightness on screen: `azit03` Classic 0.49/0.70, Remastered 0.52/0.71; `bika04` 0.64/0.88 vs
0.62/0.92; before the lane Remastered was 0.99/1.00 in both). The Kilika road braziers stayed bright (`klyt01`
0.93/0.98 vs 0.87/0.98). The strength rule is one rule, its inputs are measured at run time, and the hot path
allocates nothing and stops measuring once a fire is settled. Some bright fires lost too much: the Kilika
temple braziers (`klyt05` 0.84/0.96 → 0.63/0.83) and the Besaid braziers and lanterns (`bsyt05` 0.69/0.96 →
0.55/0.67, `bsyt04` 0.68/0.86 → 0.58/0.77) are now dimmer than the game, and the Remiem `nagi06`
brazier nearly disappears. The census can't see it: it compares vertex
colours with the Remastered shader's analytic profile, not the screen (follow-up 1). The hero campfire's look
followed every capture (fixed).

## Findings

Severity: **bug** (fixed here), **gap** (written up as a follow-up), **nit**.

1. **bug, fixed in 30ab4141: the hero campfire's look never settled.** `FireReplacement.UpdateCampfireBounds`
   copied `obs.Look` from every new capture, so the campfire's intensity, alpha, smoke and ember count followed
   each capture's particle count and could step at 30 Hz. The catalogued fires use a median over the latest
   window, locked after 18 captures (`FireRuntime.MeasuredSlot`). The campfire now reuses that slot
   (`ObserveCampfireLook`), resets on a room change, and is tested by
   `CampfireLookSettlesThenStaysLockedForTheVisit`.
2. **gap: some bright fires now read dimmer than the game.** Fire-area brightness on screen, p95/p99 (pixels where
   the lane's own Classic and Remastered "after" pictures differ, autosave toast masked;
   `review/fire_screen.py`):

   | room | Classic | Remastered before | Remastered after |
   |---|---|---|---|
   | `azit03` Al Bhed Home | 0.49/0.70 | 0.99/1.00 | 0.52/0.71 |
   | `azit00` Al Bhed Home | 0.54/0.64 | 0.99/1.00 | 0.49/0.61 |
   | `bika04` Bikanel | 0.64/0.88 | 1.00/1.00 | 0.62/0.92 |
   | `klyt01` Kilika road | 0.93/0.98 | 0.98/1.00 | 0.87/0.98 |
   | `bsvr00` Besaid village | 0.77/0.86 | 0.78/0.87 | 0.77/0.87 |
   | `klyt05` Kilika temple | 0.84/0.96 | 0.99/1.00 | 0.63/0.83 |
   | `bsyt05` Besaid braziers | 0.69/0.96 | 0.99/1.00 | 0.55/0.67 |
   | `bsyt04` Besaid lanterns | 0.68/0.86 | 0.62/0.97 | 0.58/0.77 |

   The wreckage, the road and the village match. The temple braziers and lanterns overshot from too bright to too
   faint. My own x-left shots (30ab4141) show more of the same: `klyt05`'s floor braziers are dimmer, slimmer
   cones than the game's (intensity 0.46, alpha 0.48). The Remiem `nagi06` brazier almost disappears (intensity
   0.35, alpha 0.39, light 0.23), while Classic draws a bright violet plume. Luca (`lchb06`/`07`) and `guad06`
   stayed bright (`guad06` rule intensity 1.02, alpha 0.99), and so did the `klyt03` road braziers. Cause: the Classic side of the census (and of the rule's input) is the mean *vertex* colour of each
   quad, before the texture and before stacked additive quads add up. `klyt05` draws 22 stacked bright quads whose
   vertex colours read faint (mean 0.23, peak 0.53), so the rule gives intensity 0.46 / alpha 0.48. The Remastered
   side is the shader's analytic profile, not the screen, so the census MAE (0.320 → 0.070) measures the proxy
   agreeing with itself, not the picture. Not fixed in review: it needs a screen-space or texture-weighted
   measurement, not a retuned constant (follow-up 1).
3. **gap: census rows far off Classic, and why.**
   - *Warmth 0.92 vs Classic 0.37-0.75 (and 0.00 on `lchb06/07`, `kino02`, `bsvr06`, `nagi06`).* Classic warmth is
     taken from vertex colours alone; those rooms draw white/grey vertex colours over an orange texture, so they
     score 0. Remastered's ramp is always orange. The rule doesn't read warmth, so no fire changes because of it,
     but the column means little until the texture is in the measurement.
   - *Smoke 0.00 → 0.35 on `bjyt08`, `nagi06` (and 0.09-0.22 on the wreckage rows).* That's the rule's
     `faintWispSmoke` term: any fire with at least 16 flame quads, peak < 0.52 and opacity < 0.45 gets up to 0.35
     smoke even when Classic draws no smoke quad. It's the deliberate "faint wisps read as smoke" guess, and it's
     what makes Al Bhed Home look right, but on the Bevelle and Remiem temple braziers it adds smoke the game
     doesn't draw. Left as is (it's still one rule); listed in follow-up 2.
   - *3 occluded rules (`guad00` p1, `guad07` p3/p4) at Classic 0.00.* Those fires aren't drawn at the census
     camera, so they and their siblings fall back to `UnmeasuredFallbackLook` (mid-strength torch). They switch to
     their own measurement the first time their draws appear (within 18 captures, about 0.6 s). Correct behaviour;
     the census just can't score them from that view.
   - *`nagi06` blue-violet flames drawn orange.* Classic vertex colour is (0.72, 0.72, 0.97), warmth 0. The rule
     has no colour output, and `nagi06` p1 was catalogued before this lane, so Remiem gets an orange fire where the
     game's is blue-violet. Owner's call (follow-up 3).
   - *`kino02` p3 Remastered peak 0.98 vs Classic 0.73, `bsvr00` p1 0.79 vs 0.98.* Within what the proxy can tell.
4. **checked, fine: the rule is one rule.** `FireCatalogue.ApplyStrengthRule` takes only `FireLookMetrics` and
   the type's *style* (taper, turbulence, max embers, ember scale); no room key, program or type branch, no
   per-room constant. Every input comes from `MeasureCataloguedFire` at run time; nothing measured is written into
   the catalogue. Settling: 18 captures per fire, median of the last 9 (spawn ramp-up dropped), then locked; the
   screen fade is a separate overlay and doesn't change effect vertex colours. A fire culled at entry borrows a
   program sibling's look (scaled), else the fallback, until it's first seen. Nit: the legacy look-based path
   (`DetectExtraFires`, only with `LegacyDetection`) feeds the rule a guessed `PeakLum = mean × 1.6` and a
   fixed flicker 0.08.
5. **checked, fine: cost and allocations.** Measuring stops at 18 samples per fire; `MeasuredSlot`s are pooled
   (64) with a shared scratch array; `RecordMeasureTri` writes into static arrays; the smoke mesh and arrays are
   made once in `EnsureResources` and destroyed in `Dispose`; F7 (`Kill` → `SuspendExtraFires`) and room changes
   (`ResetAnchors`) only reset counts. Nothing runs in Classic: `FireEntriesFor` returns early and
   `StepDetection` returns before measuring. The per-call allocations (`MeasureRemasteredFire`'s `float[18]`,
   `DescribeProgramDraws`' `StringBuilder`) are only reached from the census self-test.
6. **checked, fine: `bsyt05` and the triage.** In the lane's after picture the upper sanctuary sconces are back
   (drawn by the game) and the two p0 braziers get the Remastered fire. The 7 warm uncatalogued programs the brief
   named (`sins06` p0/p8, `bika04` p13, `klyt09` p2, `klyt10` p13/14/28) are all excluded with a reason that holds
   (cutscene inferno, inactive, cyan/teal sconces, burning doorways, 0.01-scale glyph sparks); the lane also
   dropped `bsyt05` p2/p3, which were hide-only layers of the same 184-unit ring, which is right.
7. **gap: the merged head ran a stale native plug-in.** After merging `ffxu-dev` (b006fd18), the worktree's
   installed `libffx_unity_core.so` was still from 05:35 and lacked B129's `ffxu_hidden_restore_ready`, so a
   player built from the merged head threw `EntryPointNotFoundException` every frame (12,727 lines; the census saw
   0 fire rooms). The lane's own runs were built before the merge and are clean (0 such lines). Rebuilt and
   installed here (`native.sh build linux` + `install-unity linux`, 190 exports); nothing to commit. The lead's
   landing build will do the same.
8. **tests.** The new tests check real behaviour: luminance/opacity/smoke from built frames, flicker from
   alternating alpha through `FireRuntime.StepDetection`, faint vs strong through `BuildSource`, smoke-mesh
   emission, and the `bsyt05`/triage table. What they don't catch is finding 2 (the rule matching the screen).

## Checks (on 30ab4141, merged with `ffxu-dev`)

- `tools/unity.sh check`: compile ok (before and after the fix).
- `tools/unity.sh test EditMode 'Fire|IntroFire|TorchBob'`: 38/38 before the fix, 39/39 after.
- Census on x-left, 9 rooms (`lchb06`, `lchb07`, `guad06`, `nagi06`, `bjyt08`, `klyt05`, `klyt03`, `znkd06`,
  `guad03`): `ffx selftest fire-census: PASS` (77 expected fires, 0 doubled, 0 missing, 0 extra setups). Log scan
  0 exceptions. Classic/Remastered pictures are in `review/rv-shots/`, and the composites in `review/cmp*/`.
- Cost, x-left `--exclusive`, devsave 66 (`azit03`, 24 fires), 10 s per side, GPU others 0.5 % (max 1.2 %):
  bypass off: main-thread work 2.222 ms (p95 4.608, p99 4.981), render 0.879 (1.222 / 1.568), GPU 2.525
  (3.643 / 4.776). Bypass on: main 2.226 (5.051 / 5.857), render 0.906 (1.231 / 1.410), GPU 2.564
  (4.158 / 4.978). These match the lane's 2.199 / 0.877 / 2.549.
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, exact map/update matches (means 9.281 / 6.901 / 6.667).
- The native plug-in was rebuilt and installed after the merge (190 exports); see finding 7.

## Follow-ups

1. **Measure the screen, not vertex colours.** Feed the rule a texture-weighted Classic measurement (and make the
   census compare screen pixels), so stacked or textured fires aren't under-read. This fixes `klyt05`, `bsyt05`,
   `bsyt04` and `nagi06` being too faint, and it also makes the warmth column mean something.
2. **`faintWispSmoke` only where the game draws smoke-like quads.** Today it adds smoke to `bjyt08` and `nagi06`,
   which have none in Classic. Revisit it after follow-up 1, still as one rule.
3. **Owner's call: should `nagi06` (Remiem) be a blue-violet fire?** The rule has no colour output; one option is
   to tint the ramp from the measured Classic colour when warmth is about 0.
4. Nit: the legacy `DetectExtraFires` path gives the rule guessed peak (mean × 1.6) and flicker (0.08).
5. Lead: rebuild and install the native plug-in when landing (the B129 export, `ffxu_hidden_restore_ready`).
