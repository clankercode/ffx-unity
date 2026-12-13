ready 8791e766a

# B275 sphere-playback

**Cause.** Build 150 shipped B248's rule in `EffectDrawView` (drop any primitive with |UV| ≥ 64). It applied the rule
to every draw. Recorded spheres draw a full-view water sheet that has no texture (flags 0x2, NoTexture, One/One). The
game never writes that sheet's UV channel, so it holds leftover floats (e.g. -4.3e8). Different triangles of the sheet
dropped out each frame. That made the dark, hard-edged, flickering holes (maca00 `maca00-fp12`; kami03 `kami03-fp38`).
It was worse at ×2. B261 (d607d4852, first in build **153**) checks UVs only for textured draws. HEAD already draws the
sheets whole. Classic was hit the same way (same path).

**Game's effect.** One untextured One/One sheet of up to 480 vertices over the whole view. It holds 1–248 unused
UVs that change every frame. Its look comes from the vertex colours alone.

**Change (no product change needed at HEAD).**
- Test `FxCaptureCostTests.SphereSheetWithLeftoverUvsIsDrawnWholeByBuild`:
  - the untextured sheet keeps all 384 indices;
  - a textured sheet drops exactly the triangles with stale UVs.
- `--pose-warp-scene` (warp into a scene map with no control).
- The pose warp polls the jump gate before it jumps, and counts the map number as arrival.
- `--underwater-probe` counts untextured draws holding unused UVs.
- Docs: dev-tools.md, Underwater README.

**Census** (15 `??mm????` sphere maps from `ffx-import maps`, dev save 7 + warp, probe at HEAD;
`.scratch/sphere-playback/census/`):
- All 15 PASS.
- 10 have a full-view untextured sheet holding unused UVs:
  - maca00 fp12, bsvr00 fp9, mihn02 fp5, lchb02 fp10, genk01 fp12, kami03 fp38, bvyt10 fp17, bvyt09 fp70,
    mtgz01 fp38, mcfr03 fp23.
- 331 and 332 give the same state in Remastered and Classic, at ×1 and ×2.
- Distortion is flags 7 everywhere: the game skips that pass.

**Tests.**
- `unity.sh check` ok.
- EditMode `FxCaptureCostTests|PoseSelfTest|Underwater`: 92/92.
- Mutation to the build-150 rule: the new test fails (384 → 219).

**Clips** (60 fps, kami03 sphere, `.scratch/sphere-playback/clips/`), one-frame pops:

| Clip | Pops | What they are |
|---|---|---|
| b150 ×2 Remastered | 8 | dark sheets |
| b150 ×2 with `--keep-unset-colours` | 10 | lightning only |
| HEAD ×2 Remastered | 3 | lightning only |
| HEAD ×2 Classic | 4 | lightning only |
| HEAD ×1 Remastered | 1 | lightning only |
| HEAD ×1 Classic | 0 | — |

The lightning flashes are the game's own and appear in both looks. Stills: b150-vs-head.png, pops.png, keepunset.png.

**Sweep.** 7 15 27 on x-left: 3/3 exact.

**Review.** Opus medium: land with follow-ups. Its should-fix and three nits are fixed (e11d5e084).

**Owner check:** "In build 153 or later, play Jyscal's sphere (Guadosalam) and the Macalania sphere at ×2 in
Remastered and in Classic: the water sheet stays whole with no dark flickering blocks. Lightning flashes are the
game's own."

**Left in .scratch:** sphere-playback/ (census logs + summaries, clips 1.4 GB, stills, REVIEW.md). Both boxes are
cleaned and the ffx_278 copy is deleted.
