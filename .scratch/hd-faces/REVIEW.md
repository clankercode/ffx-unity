review hd-faces: land with follow-ups
01bbd96f (lane 32b47780 + review commits 8dabb44f, c76e8ff1, 01bbd96f)

# B158 hd-faces: Opus-high review

Reviewed lane head 32b47780 (report ready ef9f44d9). The review added three commits, each with its own test or check:
- 8dabb44f: env-gated real-data census test over all eight swapped pairs.
- c76e8ff1: shader-source tests for the face-shadow bias and the cloth displacement gate.
- 01bbd96f: `--hd-faces-warp=MAP,ENTRANCE`, so developer saves reach the reported rooms.

There are no product-code changes, and no blocking defects were found.

## Findings

1. **Census of all eight pairs was unverified for c003 (Auron) and c007 (Rikku). Now covered.** The report's census only
   ran rooms with the reported characters. I imported all 16 models with ffx-import (local `.scratch`, deleted at the end) and
   added `Tests/EditMode/ModelDetailCensusTests.cs`. It is gated by `FFXU_HD_CENSUS_DIR`, like RigMapTests, and is ignored
   when unset, so no game data is needed in CI. On every pair it asserts:
   - jaw=1, under the face root, with one high bone per low jaw;
   - a midline head is found;
   - 40 finger phalanxes;
   - an eye-rest repair only on c004 (2);
   - cloth binds stay inside their low segment, the U+V+W weights sum to 1, and displacement slots are contiguous.
   Result 2/2. Per pair (exact/chain/jaw H<-L/head H<-L):
   - c001 126/0 104<-63 101<-61;
   - c002 127/2 103<-64 100<-60;
   - **c003 148/3 49<-46 45<-44**;
   - c004 103/0 25<-18 10<-10 eyeFix 2;
   - c005 117/0 45<-40 42<-38;
   - c006 130/8 212<-136 175<-134;
   - **c007 155/0 160<-86 117<-72**;
   - c008 129/11 99<-91 86<-85.
   Fingers=40 on all eight, so the Pass 3 removal loses no finger on any model. Chain matches still find the 0-11
   chain bones.
2. **The face-shadow fix had no test. Now pinned.** `Tests/EditMode/CharKeyShadowBiasTests.cs` has 4 tests:
   - `FfxuKeyShadow` (Shadows.hlsl:63) samples an offset point with a slope term and a grazing fade.
   - `FfxuMapShadow` (ground, Shadows.hlsl:46) still samples the surface itself, so contact shadows stay attached.
   - The only caller is inside `FFX_CHARACTER` (ClassicSurface.hlsl:244).
   - Non-displacement cloth keeps the game's lerp (ClassicSurface.hlsl:76).
   All 4 pass, and the assertions fail against the ffxu-dev shaders.
3. **`--selftest-hd-faces` had no room warp.** The lane's live runs used `--loadpack` copies of the owner's saves
   (ffx_000/099/119/129/131). The brief allowed that, but they were **not developer saves**. I found no copies left
   on x-left (`/data/shared/ffxu-runs`) or locally. Added `--hd-faces-warp` (HdFacesSelfTest.cs) so a developer save reaches
   any room. Note: lchb03 has two maps. Map 87 is `lchb0300`, the plain dock. Map 268 is `lchb0301`, the event variant,
   and a jump there redirected to luca08.
4. **Shadow offset size (follow-up, not blocking).** The receiver offset is `n*(0.28+0.55*slope) + toLight*0.15`, up to
   about 0.98 world units on a ~22-unit character, about 4.5% of its height. Self-shadow detail under the chin and arms is
   softened, and faces turned from the light lose key shadow entirely (smoothstep 0.05-0.35). Ground and contact shadows
   are untouched (finding 2). Feet in the before/after crops (build 102 vs HEAD, devsave 7 bsil00 + klyt00) are the same.
5. **Minor (follow-ups):**
   - `StateView3D.ActorRawBoneTransform` (StateView3D.cs:2754) allocates through `GetComponentsInChildren`. Only the
     self-test calls it.
   - `ModelRetarget` and `HighDetailClothRetarget` caches (ModelRetarget.cs:87, HighDetailClothRetarget.cs:184) are
     static, keyed by model name, and never cleared at runtime. That is fine for fixed game data but holds memory for
     the session.
   - The cloth tick clamps triangle indices to the live segment (`Math.Min(b.A, c.Count-1)`, ClothView.cs:~419), so a
     short segment cannot read out of bounds. The census test proves the binds are in range on all 8 pairs.

## Checks
- `tools/unity.sh check`: PASS (FFXU compile ok).
- `tools/unity.sh test EditMode "ModelDetail|ModelRetarget|ProceduralBlink|Retarget|Cloth|Shadow|CharShadow|Outline"`:
  106/106 PASS at lane head. New tests: ModelDetailCensus 2/2 (with the census dir), CharKeyShadowBias 4/4.
- Sweep `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches, means 9.418/6.897/6.667. The lane reported
  9.314/6.896/6.667.
- Battle (Classic and High-detail Off): `--devsave=12 --battle=34,0,0 --selftest-aspects --aspect-scene=battle
  --high-detail-field-models=off`, Classic and Remastered, on build 102 (merge base) and HEAD.
  - All runs PASS.
  - The Classic pictures show the same battle state: CTB order, HP, party and menu. The mean difference is 4.6/255,
    only the boss's animated parts, because the shots are not held at one update.
  - The lane's shared-shader changes are gated: key-shadow is FFX_CHARACTER-only, and cloth displacement only applies
    when `_ClothBase.z` is set.
  - The exact battle proof is the sweep's checkpoint match, plus never in battle (ClassicLibrary swaps only in the
    field).
  - The first attempt, Garuda `--devsave=7 --battle=8,0,4`, failed as documented: a scripted tutorial whose command
    menu never opens.
- Char shadows before/after (build 102 = merge base 60c8f31f vs HEAD, `--selftest-char-shadows --devsave=7`): both PASS.
  Feet and ground shadows look the same in the crops (`.scratch/hd-faces/review/cs/cmp-*.png`).
- Cost, x-left `--exclusive`, Besaid, 1920×1080 Remastered:
  - High-detail On: 225.3 fps; work 4.05 mean / 5.55 p95 / 6.24 p99 ms; render 1.24; GPU 3.18 / 4.61 / 5.67.
  - High-detail Off: 236.5 fps; work 3.83 / 5.11 / 5.68; render 1.24; GPU 3.02 / 4.13 / 5.28.
  - On minus Off: +0.22 ms work mean, +0.16 ms GPU mean; 0.6 KB GC per frame in both (the lane adds none).
  - The lane's +0.13/+0.10 compared before and after the lane, both with High-detail On.
  - Off is the cost when the setting is off. Swapped-only code is gated by `IsModelSwapped`, so it does nothing there.
- Live, x-left, developer saves only, High-detail On:
  - klyt11 (`--devsave=15 --hd-faces-warp=45,0`): PASS. 5 swapped actors, 34 cloth segments.
    - Lulu c106: cloth 7 surfaces + 1 displacement. Her braids hang straight down her back (no horizontal spikes).
    - Wakka c105: 2 surfaces + 3 displacement.
    - Kimahri c104: eyeFix 2, 14 surfaces.
    - Nobody spoke in the window, so the jaw r value was not measured (r=NaN, lowMax 0-0.28°). Kimahri stands with his
      back to the camera here, so his eyes were judged from the lane's close-up still (forward).
  - lchb03: not reached from a developer save.
    - `--devsave=22 --hd-faces-warp=268,0` and `=87,0` both landed in luca08: the room's own event redirects at
      that story point. Seymour's dock scene needs a later story value than any Luca developer save has (exit 124,
      0 exceptions).
    - Seymour (c008->c108) is covered instead by the census line (jaw 99<-91, head 86<-85, fingers 40) and the shader
      tests.
    - The lane's lchb03 PASS (r=0.920) came from an owner save copy (ffx_129).
    - Follow-up: keep a developer pack at Seymour's arrival (the debug launcher's kept-pack mechanism) for live jaw
      checks.
- Teardown: `TickSwappedActor` falls back to `DisableActorCloth` when there is no retarget, frame or cloth. Room change
  rebuilds the actor's instance (new bindings). F7 and the setting toggle rebuild the swapped models through StateView3D.
  Swapped cloth runs only while `IsModelSwapped`.
- Privacy check clean on every commit.

## Follow-ups for animation lane 6 (anim-b90-onto-layer)
- Keep `HighDetailClothRetarget` + `ClothView.TickSwappedActor` whenever a c10x stands in for a c00x. Braids, sleeves and
  Wakka's hair come from the PS2 cloth simulation, not from bone tracks.
- Jaw offsets go in head-local space (Seymour c108's head is tilted 10.55° in its bind pose). Release the legacy dummy jaws
  under Head on c103/c104/c106/c108.
- On c104, apply the eye rest override (`RestRotationOverrides`) when no eye tracks drive the eyes.
- Run the census test (`FFXU_HD_CENSUS_DIR`) after any retarget change. It covers all eight pairs, including Auron and
  Rikku, whom no live room in this lane used.
- Get a live speaking measurement (jaw r) from a developer save for each of Lulu, Yuna, Tidus and Seymour, using
  `--hd-faces-warp` and `--hd-faces-tap`. The lane measured these only on owner save copies.
- Consider a smaller key-shadow receiver offset or one scaled by texel size (finding 4) if self-shadow under the chin is missed.
