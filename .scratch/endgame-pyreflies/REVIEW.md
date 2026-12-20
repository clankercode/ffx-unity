land with follow-ups
reviewed head 43d67a772

# Review B581 endgame-pyreflies (Opus, effort high)

## Findings

1. Count rule and the 400 total. `CountForRadius` is one line by body size (12 up to r 10, +4 per unit, cap
   MaxFlies 200). There is no list of bosses. Bodies with r < 23 get the same count as before; only r ≥ 23 rise past
   64. Fixed buffers fit the worst case: 50,336 vertices ≤ 65,535 (16-bit index buffer), MaxItems 664, Flies[200]
   per burst. When several 200-fly deaths overlap (Sin's fins, Omnis's 4 × m106 at 169-184 plus m131 at 78), MakeRoom
   ends the oldest bursts to stay ≤ 400. Cost is bounded and degrades gracefully. The visual cost is that an early
   burst can be cut before it has been seen (follow-up 1).
2. Held and cutscene deaths. KeepBody samples while the body is drawn (every 4 updates). The sample is taken on
   fire (TakeKeptBody) and freed on Drop/Undone (ForgetKeptBody) and on Kill(). Kill() runs on a level change, F7 or
   master off, SetEnabled(false), Dispose and Reset, and RemasterRuntime clears `_pending` there too. A later death in
   the same slot replaces the sample, so no stale body can be used for it. No leak found.
3. Near rule. NearCap and NearFade live in PyreSmokeMath and are called by both the jobs and managed paths. The tests
   call the real PyreSmokeMath, not a copy, and the swarm-camera A/B test builds both meshes. pxPerDist =
   ViewHeight/540, so 720p, 1080p, 1440p and 21:9 all cap at the same share of the view height (width does not
   enter). The near plane gives fade 0; depth ≤ 0 and NaN fall to 0 and the cap guards dist ≤ 0 (edge-guard tests).
   Classic does not draw PyreSmoke, so it is untouched.
4. Shader. FragFlash gains one multiply by b.z. There are no new keywords or variants. Plain arithmetic is fine on
   Vulkan and GL. The C# uses no reflection or generic virtuals, so it is IL2CPP-safe.
5. Cost. NativeArrays are Persistent, sized once and disposed in DisposeJobBuffers. The kept-body arrays are
   preallocated. No per-frame allocation found. The 400 total bounds the worst case. Estimate: the REPORT's +1.16 ms
   GPU for 200 flies on x-left is ~0.006 ms per fly, so 400 flies is ~2.3 ms GPU. That is linear and not measured
   (follow-up 3). Main and render thread stayed flat in the REPORT.
6. PyreCensusSelfTest installs only with `--selftest-pyre-census` and writes only the TSV path it is given (the run
   folder). It is harmless in normal play. Rule break: it started its steps with StartCoroutine instead of
   SelfTestSteps.Start (RULES, B543), so a throw would end in a silent wait until the run's limit. Fixed (below).
7. Tests fail first. I made the caps 64/192 again and turned NearCap/NearFade into no-ops, then restored them. With
   filter "PyreSmoke|FxSandbox|CutsceneDeaths": 86 total / 71 passed / 15 failed / 0 skipped. Failed:
   CutsceneDeathsTests.SeymourOnGagazetIsARow; PyreSmokeJobsTests swarm-camera A/B, edge counts (expected 192),
   NearCapAndFadeGuardTheirEdges, NearCapHoldsTheScreenWidth ×2; PyreSmokeTests held-boss, bulk-radius scaling,
   TheBodyRadiusSetsTheFlyCount ×7 (24.4, 56.5, 57, 200, 1e38, MaxValue, +Inf). I found no weakened assertions.
   Changed assertions follow the new caps (for example, max capacity is now 2 × radius-80 plays) and still check exact
   values.

Census check (review run, x-left, devsave 110, battle 65,0,0 = m142 Seymour Flux): bulk radius 23.1, 64 → 64 flies.
The row's Flies 64 → 0 ("count from the body") keeps Seymour at 64 per burst, so there is no regression.

Stills (.scratch/endgame-pyreflies/clips/*-1.5s.png): `far` is clearly denser (64 → ~140). The `near` before frame is
not washed either, so these stills do not reproduce the owner's wash. `bfa` is black on both sides (the game's death
fade), so it shows nothing. The owner's report (sins06 field cutscene close-up) is washed by placed flies' glow and
flares. The lane covers placed lights (NearFade) and placed trails (NearCap in EmitRibbon), but there is no in-scene
before/after. **The close-up wash is not shown gone by the lane's evidence.** The rule is right in tests; it still
needs an owner check or a sins06 clip (follow-up 2).

## Fixes

- 9454d8a05 lane(endgame-pyreflies): census self-test steps under SelfTestSteps. PyreCensusSelfTest.Start now
  calls `SelfTestSteps.Start(this, Run(), seconds, detail => Finish(false, detail))`.

## Checks

- `tools/unity.sh check`: FFXU compile ok, before and after the fix (editor fallback; no csproj stamp).
- `python3 -I tools/check-test-filter.py --base ffxu-dev "PyreSmoke|FxSandbox|CutsceneDeaths|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`:
  ok, selects all 3 changed test classes.
- `tools/unity.sh test EditMode` with that filter on the final code (free 24 GB available): 117 total / 117 passed /
  0 failed / 0 skipped (.scratch/unity-EditMode.ySW7ro0B.xml).
- Fail-first run: 86 / 71 / 15 / 0 (above).
- Live run: census m142 PASS on x-left (devsave 110). Run folder cleaned on x-left (347 MB) and x-boss (empty).
- ffxu-dev did not move (b2070e9b9 is in HEAD); no merge needed.

## Follow-ups

1. Overlapping big deaths: MakeRoom ends the oldest bursts, possibly before they were drawn. Consider scaling new
   bursts down (or sharing the 400) instead of cutting old ones, when several 200-fly deaths fire at once (Sin fins,
   Omnis).
2. No in-scene before/after of the owner's sins06 cutscene close-up (story 3400). Take a sins06 clip with the near
   rule on and off.
3. The 400-fly GPU cost (~2.3 ms on x-left) is estimated from the 200-fly figure, not measured. Run a 2 × 200 bench
   with `--exclusive`.
4. The BFA clip is black on both sides (death fade). Retake it a few frames earlier so the ~139 flies show.

Owner check: watch the Sin sins06 Seymour/Maester close-up cutscene (no white wash from pyreflies), and a big aeon or
boss death such as BFA (about 140 flies leave the body instead of 12).
