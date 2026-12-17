land with follow-ups
reviewed head a6c1561ea2fd99955475d82c11d009d47ebfb663

Review of B531 flora-near-shrink (lane head 4d7cc2dd6 + report 288964ba6; reviewer merged
ffxu-dev 9e9a31f53 cleanly as a6c1561ea, no conflicts, no code changes needed).

Findings
1. Rule holds class-wide. Grep of Foliage.hlsl + all 8 instanced flora shaders (grass, bush,
   cover, detail, joint plant, underwater, vine, crystal): no FloraViewFade/FloraViewShare/
   FLORA_VIEW_* remains; the only _FloraViewFadeOff left is the dev --flora-legacy-b295 switch
   now gating FloraNearKeep. Underwater's distance smoothsteps (motes 6-22 m, kelp 8-22 m) and
   crystals' per-piece 12-24% screen-share + mote 30-80 m shrink are gone. MossMap/PathMap/
   FoliageMap are per-pixel map shaders and never had the fade. Kilika vines keep nearKeep=1 by
   design (they never shrank; restyled strands dither). Drawn scale now varies only with the
   far fade near _MaxDistance.
2. Clearance by placement still does the work (walk field + camera-path thinning in
   FloraMacalania/SceneClassifier, unchanged by this lane); nothing new pokes through. My own
   x-boss close-ups (below) show crystals never crossing the lens, path, door or character.
   Kilika temple door (klyt10) and Besaid (bsyt00, jump 42) pictures are clean; both
   self-test runs PASS.
3. Near dither verified live (see Checks): crystals at the lake stay solid/full-size to
   near45; at near65/near75 foreground crystals are progressively screen-door discarded
   (speckled, no shrink, no hard pop, no sliver at the lens). The band is ~3 near depths of
   the piece's nearest point, as coded.
4. Tests pin the rule: DrawnScaleIsConstantAsTheCameraApproaches (constant scale 4-120 m for
   9 representative layer pieces + near-band values), NoFloraShaderShrinksNearTheCamera
   (source scan: no view-share calls, dither in all 3 passes of all 8 shaders + vine),
   FloraPiecesCarryNoColliders (no Collider/AddComponent<Mesh in Flora/Foliage sources,
   DrawMeshInstancedProcedural pinned). On old code: NoFloraShaderShrinks fails (old hlsl has
   FloraViewFade) and the old EveryFloraShaderFadesItemsThatFillTheView asserted the opposite
   rule, so the suite does fail-first. Numbers are generic (per-layer size/scale/maxD), not
   one room's values.
5. Cost: FloraNearDitherClip is `if (keep < .999) clip(keep - IGN)` — zero per-pixel work
   outside the near band; lane measured crystals +0.31 ms GPU / ~flat main, which is the cost
   of drawing pieces that used to shrink away, not dither overhead. No C# change, no
   per-update allocation introduced (shader-only + tests).

Fixes: none needed. No code fix was made, so no rebuild/sweep rerun was required beyond the
live runs below (prompt asked for a run after any code fix; there was none).

Checks
- tools/unity.sh check: compile ok, exit 0 (editor fallback, no csproj stamp).
- python3 -I tools/check-test-filter.py "Flora|Foliage|QuitCodes|SelfTestRetapGuard|
  FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests": ok, selects FloraWrongPlacesTests.
- tools/unity.sh test EditMode (that filter): 201/201 passed (XML testcasecount=201,
  result=Passed), incl. the 3 B531 tests. Then tools/unity.sh build linux64: Succeeded.
- Live x-boss (FFXU_XLEFT_DIR=/data/shared/ffxu-runs/flora-near-shrink, devsave 7):
  maca00 jump 164 close-up series step1/step5/near15/25/35/45/55/65/75 PASS — crystals keep
  size; near65/75 show screen-door only. klyt10 (jump 108) and bsyt00 (jump 42) PASS.
  (--foliage-walk=108/42 from devsave 7 fails at bsil00 exits — pre-existing walk graph limit,
  not this lane; --foliage-jump reaches both rooms.)
- Sweep 7 15 27: not rerun — no drawing/build change by reviewer; lane's sweep was 3/3 exact
  and this build's shader change only affects the near band (sweep cameras are far).
- Privacy: python3 -I tools/check-privacy.py clean. Settings/*.asset re-saves restored.
  Boxes cleaned (x-boss lane folder emptied). Owner player PID 2496191 untouched; no
  RealDataIsolation inconclusive (201/0/0).

Implementer quality
Good: fixed the class (all layers + crystals' bespoke share logic + underwater smoothsteps),
kept placement clearance untouched, dither in all three passes so shadows match, mirrored-math
tests plus a source-scan guard, honest cost note (before-cost ≈ dither-off on same build),
answered both lake questions with pictures, numeric proof in numbers.md. Minor: the vine's
non-restyled (Kilika) path intentionally has no near dither — correct (it never shrank) but
worth knowing; --flora-legacy-b295 no longer reproduces the old shrink (renamed semantics,
REPORT states this honestly).

Follow-ups
- B532 crystal look (already queued): near65/75 shows at very close range the crystals'
  facets read coarse — owner's B532 call, not this lane.
- Reviewer close-up pictures are in .scratch/flora-near-shrink/review-shots/ (near35/45/65/75
  full frames in .scratch/xleft/out-review{,4}/); lead may want near65 added to the strip.

Owner check paragraph
In the next build, open Lake Macalania Agency Front (maca00) Remastered, Free camera, and
dolly toward the crystal rock/ridge as in your five reports: the crystals should keep their
size and solidity all the way in; only when a crystal is right at the lens (within ~2 m)
should it speckle away instead of filling the screen. Also confirm the lake ice looks whole
(no hole) in Remastered vs Classic (F7). Nothing should block paths, doors or walking.
