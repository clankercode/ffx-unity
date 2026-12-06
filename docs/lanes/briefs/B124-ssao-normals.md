# Lane B124 `ssao-normals`: ambient occlusion that works in Remastered, or off and free

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree). Note "Fix the class, not the
  instance": one fix for every FFXU shader, checked in every room the sweep reaches.
- `docs/lanes/BACKLOG.md`, the entry "SSAO likely draws nothing: no FFXU shader has a DepthNormals pass".
- R11 `water`'s review, which found it: `.scratch/landed/water/REVIEW.md` (main tree).
- The setup: `Assets/FFXU/Settings/PC_Renderer.asset` (the `ScreenSpaceAmbientOcclusion` feature: `Source: 1`
  DepthNormals, `AfterOpaque: 0`, Intensity 0.4, Radius 0.3), `PC_RPAsset.asset`, and the FFXU shaders under
  `Assets/FFXU/` (16 have a `DepthOnly` pass, none has `DepthNormals`). How water, blob shadows, footprints and
  Remastered fire get depth today (`WaterRuntime.DepthCopyPass` → `_FfxuWaterDepth`, and their own copies).
- B114 `char-shadows` (landed 29aead62, `.scratch/landed/char-shadows/REPORT.md`): the character shaders' passes as
  they are now.

Write in English. One commit per step (or more).

## The problem

URP runs SSAO with DepthNormals as its source, so it draws a DepthNormals prepass into `_CameraDepthTexture` and skips
its CopyDepth. No FFXU shader has a `DepthNormals` pass, so the prepass draws nothing: depth reads as sky everywhere
(R11 saw 0 of 477,689 water pixels with depth), and SSAO has no normals to work with. The prepass and SSAO's blur
likely cost GPU time in both looks and darken nothing. Anything else that samples `_CameraDepthTexture` gets an
empty texture too.

## What to do

1. **Confirm and measure.** On x-left, in a few rooms (an outdoor one, an indoor one, a battle): pictures with SSAO
   on and off in Remastered and Classic, and the GPU time of the prepass plus SSAO (Frame Debugger names or the GPU
   profiler markers). Say what `_CameraDepthTexture` holds today, and which FFXU passes read it.
2. **Make it work in Remastered** with one rule for every shader: a `DepthNormals` pass in the Classic map,
   character, cloth, flora and foliage shaders, normals from the game's own vertex normals (cut-out and
   alpha-tested surfaces clip as their colour pass does); or SSAO `Source: Depth` with depth after opaques, if it
   looks as good for less. Pick by pictures and cost, and say why. Then:
   - Classic stays exactly the game (no SSAO in Classic; the sweep stays exact);
   - the depth copies water, blob shadows, footprints and fire made for themselves: keep them or switch them to the
     now-filled `_CameraDepthTexture`, whichever costs less, and show each still works;
   - tune Intensity/Radius so contact shadows read under characters, props and in corners without dark halos
     around the game's painted shading.
3. **A Settings row** under Graphics (Ambient occlusion: Off / On, or Low / High if both are worth it), with the cost
   on the row as other Graphics rows show it. If the pictures show it isn't worth its cost, turn the feature off by
   default, save the cost, and say so.

## Checks

- EditMode tests for the rule (which shaders have the pass, the setting's effect on the renderer feature, Classic
  forces it off); `tools/unity.sh check`; `tools/unity.sh test EditMode '<your filter>'`.
- Pictures on x-left windowed, Remastered on/off and Classic, in at least five rooms, plus one battle. Look for
  halos at characters' edges and on alpha-cut leaves.
- `tools/xleft.sh sweep 7 15 27` stays exact; cost on x-left `--exclusive` (main-thread work, render thread, GPU,
  mean and p95/p99) before and after, in one outdoor and one indoor room.

## When done

Write `.scratch/ssao-normals/REPORT.md` in the worktree, first line `ready <sha>`: what SSAO did before (pictures,
cost), the rule you chose and why, the shaders it covers, the pictures, the cost, the Settings row and the test
totals. Commit it with `git add -f` as the last commit, and stop.
