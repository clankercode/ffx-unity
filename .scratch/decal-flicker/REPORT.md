ready 406cabc83

# B503 decal-flicker — round 6 + split: still-camera flicker ~0 under the owner's exact conditions; NearFor/CoplanarBias reverted on the branch (parked on lane/decal-flicker-nearfor-coplanar); only test hooks remain in the diff

Round 6 corrects round 5's conditions and its one wrong claim, per the lead. The owner's snapshot says
`Camera: Third`, `GraphicsApi: OpenGLCore`, `GameSpeed: 2×` — so round 5's "the owner's camera is the game
camera, which drew near 1.0" was **wrong twice**: the owner drew the third-person orbit (an FFXU own mode,
whose drawn near was 0.5 before NearFor, 1.0 after), and the snapshot's `== Camera ==` block is the game's
PCamera data, not the drawn camera's planes. Round 6 re-measured with the same instrument as a 2×2:
before/after × OpenGLCore/Vulkan, the Third boom pinned exactly on the owner's snapshot pose (eye
(-566.6,-292.4,496.8), rot (24.2,269.3,0), FovY 31°), game speed ×2, pan + dolly, and — per the lead's
still-camera directive — a 240-frame still-camera control in every column, because a fixed screen-space
glyph mask counts a moving camera's pixels even when nothing flickers.

## (6.1) The decisive number: still-camera glyph-mask flicker, 240 frames at the owner pose, ×2

Flicker = a pixel moving >8/255 between frames, counted inside the glyph's own mask (5873 px, settle-scan
peak). The camera is pinned: no pan, no dolly, no follow drift — the drawn Third orbit is exactly the
owner pose every frame (`PinOrbitForTest`; boom-pose log: pose 0 −74.95 units off, pose 1 **0.00** units
off, glyph at viewport (0.43,0.64), 31 units).

| column | tree | GraphicsApi (player log) | drawn near / far | still flicker mean / peak |
|---|---|---|---|---|
| before-glcore | decal-flicker-before (NearFor reverted, CoplanarBias stubbed) | `Forcing GfxDevice: OpenGL Core` (OpenGL 4.6) | **0.500 / 65536** | **0.01 / 3** |
| after-glcore | lane tree 7dbea05d9 (NearFor + CoplanarBias active) | `Forcing GfxDevice: OpenGL Core` (OpenGL 4.6) | 1.000 / 65536 | **0.00 / 0** |
| after-vulkan | lane tree 7dbea05d9 | `[Vulkan init]` (default API) | 1.000 / 65536 | **0.01 / 1** |
| owner-glcore (owner-mode contrast column) | lane tree 7dbea05d9 | `Forcing GfxDevice: OpenGL Core` | 1.000 / 65536 | **0.00 / 0** |

Run stamps: before `20261217-210016-3565870`, after-glcore `20261217-205435-3364884`, after-vulkan
`20261217-205643-3442284`, owner-glcore `20261217-203839-2753781` — all x-left, log-scan clean, self-test
PASS 3 clips each.

**Verdict, per the lead's rule: the owner's bug does NOT reproduce.** The still-camera glcore count in the
BEFORE tree — the column that combines everything the owner had, with near 0.5 where the 24-bit depth step
at 52 m is coarsest — is 0.01 mean / 3 peak px per frame (worst single frame 3 px of 5873), not nonzero in
any flicker-meaningful sense, and Vulkan is the same. Round 5's "no repro" therefore **stands, now measured
under the owner's exact conditions**: Third, OpenGLCore, ×2, their pose. The split of NearFor/CoplanarBias
stays ((5), with corrected reasoning).

## (6.2) The pan/dolly counts are the mask-sliding artifact, not flicker
The glyph mask is fixed in screen space and the camera moves, so a glyph sliding across it changes pixels
every frame even when nothing flickers — the lead's point, now demonstrated: Third pan/dolly glyph-mask
counts are large (before-glcore pan mean 4154/f peak 9816, dolly mean 2366/f peak 6813; after-glcore
4159/9740 and 2352/6828; after-vulkan 3644/8561 and 2123/6848) while the **same pose held still is 0–3
px/frame**. The before/after pan and dolly sums also match each other (within 0.3%), confirming both trees
draw the same motion. Only the still-camera controls measure flicker honestly; they are (6.1).

## (6.3) Contrast caveat, stated plainly
In our steady state the glyph is dim (Third crop max g 44/255, mean g 4.0 — the settle glow has faded), so
the run **cannot see a depth fight whose two surfaces differ by ≤8/255**. What the instrument does see:
- The settle scan catches the bright glow phase every run (owner-glcore: 33..296 cluster cells over 60
  frames, identification frame at the 296-cell/5873-px peak — `stills/identify-full.jpg`); the dim state is
  measured separately, and the bright phase's own stability is measured by the pulse windows ((0): teal
  6037 px frozen, biggest step 0/255, all four configs).
- The TestHide contrast probe: decal-on vs all-effect-draws-hidden is **mean 0.0/255 inside the glyph mask
  (9005 px), whole frame 0 px over 4** — the two frames are pixel-identical. `identify-full.jpg` and
  `identify-hidden.jpg` are identical to the eye as well. So there is no decal-vs-wall pair to flip at any
  contrast: see (6.4).

## (6.4) What draws the glyph (the lead's question — and why neither fix can touch it)
- The only renderer whose projected bounds overlap the glyph region is the whole-room merged map mesh
  `GameHost/map/omeg/omeg00/root/8_root/8_0/8_0Shape` (shader `FFXU/Classic/Map`, queue 2000);
  solo-drawing it reproduces 0 glyph px ((1)).
- Hiding **every** EffectDrawView draw (TestHide) leaves the whole frame pixel-identical ((6.3)).
- Conclusion: the glyph is **not** drawn by the effect draw loop, not by any single effect renderer, and
  not by a separate decal draw — it is part of the room's own map-mesh surface/material (the `FFXU/Classic/Map`
  mesh and whatever scene composition tints it). Round 5's "effect-overlay" hypothesis is dead.
- Consequence for the fixes: NearFor changes only FFXU's own camera planes and CoplanarBias orders
  *separate* renderer draws; there is **no coplanar draw pair at the glyph** for either to order or separate.
  If the owner's flicker ever reproduces in a glow-active state, the fix must target the thing that draws
  the pixels — the merged map mesh's material/texture path — not depth ordering.

## (5, rewritten) Decision on NearFor and CoplanarBias — split both (corrected reasoning)
The directive: keep them only if they help the green glyph. Round 6's numbers say they change nothing live:
- Still-camera flicker at the owner's exact Third pose on OpenGLCore ×2: 0.01/3 before vs 0.00/0 after —
  no repro to fix, and no difference the fixes make.
- There is no coplanar draw pair at the glyph at all ((6.4)) — CoplanarBias orders separate renderers;
  the glyph has none.
- The owner's drawn camera was Third (own mode): before NearFor it drew near 0.5, after 1.0 — so NearFor
  *could* have mattered, and round 6 tested exactly that contrast and found none.

**Split stands**: NearFor (32b4e0535) and CoplanarBias (2cca9c568 + 7fadbe40a) go to BACKLOG — class-proven
(census, fail-first tests) but live-neutral here, with the bias changing drawing in all 180 ranked-cluster
rooms without a live repro. This lane lands the census, the fail-first tests, and the round-6 instrument
(pinned Third at the owner pose, still-camera controls, GLAPI/near/far logged per column).

## (2, corrected) The owner's pose reproduced
Warp omeg00 entrance 2 (devsave 6, `--flicker-warp=omeg00:2`), two camera paths at the owner's snapshot
pose: owner mode (direct pose) and `--flicker-mode=third` with the pinned boom placed on the owner's eye
(the Third pivot converges in one iteration; pose log 0.00 units off). Game speed ×2 for every clip
(the pulse-block restore no longer hard-codes ×1). Camera planes logged per row in the tsvs ((6.1) table).

## (3, superseded by 6.1) Glyph-masked flicker
Round 5's before/after tables remain valid for owner-mode at 60 fps ×1, and their zeros agree with round 6;
the honest flicker numbers are now (6.1)'s still-camera controls at ×2 under the owner's conditions. The
pan/dolly crop shimmer (dim carved stone around the decal under camera motion) is motion, quantified in
(6.2), and zero of its pixels flicker when the pose is held.

## (4) Clips
60 fps mp4s, both trees, so the lead can watch:
`clips-after/`: `thirdpan.mp4`, `thirddolly.mp4`, `thirdstill.mp4` (after-glcore), `still.mp4`, `pan.mp4`,
`dolly.mp4` (owner-glcore). `clips-before/`: `thirdpan.mp4`, `thirddolly.mp4`, `thirdstill.mp4`
(before-glcore). The still clips are 240 frames ≈ 4 s of a held owner pose — the no-flicker proof; the
pan/dolly clips are the motion columns for contrast.

## Instrument fixes this round (for the record)
- `CameraModes.PlaceOrbitForTest` + `PinOrbitForTest`: the pinned branch skips the pivot follow-lerp
  (~10%/frame of the leader distance), the boom easing, and the floor/scenery clamps, so the drawn orbit is
  exactly the posed frame. Without it, per-frame re-posing cannot win (boom landed 168–526 units off).
- Third mode now applies the owner eye when `--flicker-eye` is unset (previously only owner mode did — the
  first round-6 Third columns posed the closeup default eye and the glyph was out of frame; re-ran).
- Speed restore after the pulse block restores the clip's `--flicker-speed` (was hard-coded ×1).

## (7) The split (lead's directive, done)

NearFor and CoplanarBias are **kept for later** and **reverted on this branch**, no history rewrite:

- `git branch lane/decal-flicker-nearfor-coplanar 27f86f961` (local only, no push) — the full state with
  NearFor (32b4e0535) and CoplanarBias (2cca9c568, 7fadbe40a, 4c3110d9b) active, plus round-6 instrument.
- Revert commits on lane/decal-flicker: 3d44f9ebe (coplanar plane key), 2ac8a1b4b (ordered coplanar
  drawing — removes the ClassicLibrary.cs hook and the ClassicSurface.hlsl hunks), 47ed0e24a (bias tests —
  deletes CoplanarBias.cs/.meta + CoplanarBiasTests.cs/.meta), 208134747 (NearFor — StateView3D back to
  `!gameCamera ? OwnModeNear : ...`), 17eba0ca4 (NearPlaneRuleTests.cs/.meta deleted; UnderwaterTests
  cases back to OwnModeNear). CoplanarBiasTests and NearPlaneRuleTests leave with their code, since they
  live on the kept branch.
- BACKLOG entry 406cabc83 points at the kept branch: class-proven (180-room census, 25,832 ranked
  clusters, fail-first tests), live-neutral ((6.1) numbers), revive if a real coplanar z-fight reproduces.
- Kept from this lane: the census tool, DecalFlickerSelfTest, DecalFlickerVerdictTests, PinOrbitForTest.

**Hunks left in `git diff ffxu-dev...HEAD` (9 files) and why each is inert without the self-test:**

| file | what remains | why it changes nothing live |
|---|---|---|
| CameraModes.cs (+51) | `PinOrbitForTest` field + `PlaceOrbitForTest(pivot,yaw,pitch)` + `if (!PinOrbitForTest)` gate + pinned branch in Third() | the flag is false unless the self-test sets it; normal Third follows/lerps exactly as before |
| EffectDrawView.Rendering.cs (+7) | `internal static bool TestHide;` + `if (TestHide || ...) continue;` | TestHide is only set by the self-test's contrast probe; false means the original condition |
| StateView3D.cs (+11) | `DepthBufferStep(near, distance)` census helper + comments | pure helper called only by the census/self-test; NearFor reverted, near-plane choice unchanged |
| DecalFlickerSelfTest.cs (+1113) | the instrument | only runs under `--selftest-decal-flicker` |
| DecalFlickerVerdictTests.cs (+54) | verdict tests | EditMode only |
| docs/dev-tools.md (+12) | probe docs | docs |
| .scratch REPORT, meta files | — | no code |

No ClassicSurface.hlsl edit, no ClassicLibrary.cs edit, no camera near-plane change, no CoplanarBias.cs —
product drawing is ffxu-dev-identical.

**Checks after the split (step 4):** `tools/unity.sh check` ok (FFXU compile ok, chain exit 0 with
per-step fail guards); filtered EditMode
`DecalFlicker|CameraModes|OpsCameras|Underwater|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`
(names validated with tools/check-test-filter.py): **172 Passed / 0 Failed / 0 Skipped**
(.scratch/unity-EditMode.1TlLzEmB.xml), touched classes 109 Passed. x-left self-test on the split tree
(stamp `20261217-214237-1151954`, glcore, log-scan ok): **PASS (3 clips)** — and the instrument's numbers
reproduce the before-glcore column exactly: near **0.500**, still-camera glyph-mask flicker **0.01 mean /
3 peak** px/frame over 240 frames at the owner pose, pan 4154/9816 and dolly 2366/6820 (the motion
artifact), contrast probe disc mean 0.00/255 — same as (6.1), confirming the instrument is unchanged
without the fixes.

Sections (0) pulse, (1) glyph identity, cause-with-numbers, census, and tests are unchanged from round 5
and remain the class background.
