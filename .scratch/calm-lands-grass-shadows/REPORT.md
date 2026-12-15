ready 4cb2b6765

# B401 calm-lands-grass-shadows

**Cause.** `ShadowSettings` only gave shadows to solid (One/Zero) map materials. The game draws grass tufts and leaf
cards blended (SrcAlpha/OneMinusSrcAlpha) with alpha test and depth write, so they never took the room's shadow and
never cast one. Also, the nagi00 tuft parts are about 260 units across, so the map-caster pass dropped them as too big
to cast.

**Fix (the class).**
- Cut surfaces (blended, alpha-tested, depth-writing, cutoff > 0) now receive the shadow.
- The FFXU/Foliage/Map plant copies receive with an up normal, and their translucency glow dims in shadow.
- The plant caster is Cull Off with the wind sway.
- `FoliageRuntime` draws plant submeshes of non-casting parts shadow-only.
- FloraUnderwater receives too.
- Classic is untouched.
- New dev flags: `--shadows-legacy-plants` (before look) and `--shadows-sun=DEG`. foliage-cam `@` tags follow the
  leader.

**Pictures** (`.scratch/calm-lands-grass-shadows/pics/`, top or left = before):
- `crop-owner-low/high`: the owner's view. Tufts were flat lit cards; now each sits in its own soft shadow (sun at
  20°) or contact shadow (sun at 65°).
- `crop-lead-yuna`: tufts inside the party's shadow were lit; now they darken.
- `crop-lead-counter`: the post's shadow stopped at the blended rug; now it crosses it.
- `crop-side-low-ground`: new tuft shadows on the ground.
- `cmp-mihn-side`, `crop-mihn-tufts`: mihn00 (devsave 32); 29 plant submeshes now cast, grounded, no acne.
- `classic-diff-side`, `classic-diff-mihn`: Classic differs only on animated characters, cloth and plant sway timing;
  the ground is identical.

**Census** (276 maps):
- 128 rooms have 1139 plant materials.
- 299 of those plant materials, in 55 rooms, were blended+cut+depth-writing (no receive, no cast): most in bsil07_a
  (24), mihn00/04 (23), mihn08 (19); nagi00 has 2.
- 2,108 such materials room-wide now receive.
- 83 rooms have plant meshes mixed with solid materials.

**Cost** (x-left exclusive, nagi00 1861×1024, plants phase, before → after):
- GPU 3.504 → 3.514 ms (p95 4.132 → 4.172).
- Main-thread work 3.297 → 3.283 ms (p95 5.279 → 5.183).
- Render thread 0.898 → 0.908 ms.
- About +0.01 ms GPU, within noise.

**Checks.**
- `unity.sh check`: compile ok.
- Fail-first: 4 of 58 failed on the old code (3 new B401 tests + the HairBlend card expectation).
- Filtered EditMode `Foliage|Flora|Shadow|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`:
  204/204.
- Sweep 7 15 27 (x-left): 3/3 PASS, exact map/update match, worst mean 9.2/255.
- Live runs (both looks, nagi00 sun 20°/65°, mihn00): 6/6 exit 0, log-scan ok.
