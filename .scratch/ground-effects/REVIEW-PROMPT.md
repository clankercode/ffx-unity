# Review and fix B354 ground-effects (agy Gemini 4 Neon, high)

You own the independent review of lane B354 in `/data/projects/ffx-unity-wt/ground-effects` (branch
`lane/ground-effects`). The implementer reported `ready 3b53fdfb0`; its report is `.scratch/ground-effects/REPORT.md`;
the brief is `docs/lanes/briefs/B354-ground-effects.md` (owner report 2233: Leaping Swing drew a giant flat grey
polygon; find the cause and fix every effect of the same class). The diff is `git diff ffxu-dev...HEAD` (21 files,
about 1300 lines: native `rwtt.rs` read-only hook on `PhyreScene_setEnableRenderWorldToTexture` + 96-byte ABI
`ffxu_fx_rwtt`, `RwttTarget.cs`/`RwttPass`, `EffectDrawView.LookOf` forms 5-11, depth-only Z-clear draws,
`D3D11FrameBuffer`, NClip cull, alpha clip, `ClassicEffect.shader`, `OffscreenRoomClip` overloads,
`GroundEffectsTests`).

Claimed cause: special VSP shaders without bit 0x8 were drawn untextured (Form 3); depth-only Z-clears were dropped;
`RWTT` and `D3D11FrameBuffer` had no source because FFXU skips the game's world renderer; cull and alpha-test state
were wrong. Census: 581 magic files scanned; Leaping Swing, Double Reaper, Heave and 7 more `movie_disp2` moves,
every petrify/shatter break mesh (`VSP_GRAY_SCALE`), Z-clears, noise blur, screen filter, DTT special.

## Do

1. First merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. Native: the hook is read-only and post-observer (never changes the game's call or memory), the struct offsets
   (`+0xfaf4`, `+0xfc04`, `+0xfc44..+0xfc5c`) are right against `upstream/ffx-rust` (`h3_glue63.rs`) and the exe,
   generation handling is race-free, the ABI layout matches C# (`include/ffx_unity_fx.h`, size test), clippy clean.
3. Every new form (5-11): does each match the game's own pixel shader (DXBC/WGSL in `vfxshader_fx.txt`) for colour,
   alpha, depth and blend, in both looks and on Vulkan and OpenGL Core? Is any shader that was right before now
   classified differently (a regression in ordinary effects)? Check the census rows marked "unchanged".
4. RWTT target: allocated only when a draw needs it, released on battle end, look change, resolution change and
   quit; no per-frame allocation or FFI when RWTT is off; the camera math matches the game's; MSAA, render scale
   50% + FSR1, SMAA, HDR off, 21:9.
5. Z-clears and screen copies: no effect on later draws outside the effect (characters, HUD, water, SSAO, outlines,
   ground shadows, the stencil users); `UNITY_REVERSED_Z` and OpenGL forward-Z both correct.
6. Cost: GPU and main thread with and without a ground move (mean + p95), idle battles flat.
7. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Effect|Battle|Fire|Summon|GroundEffects|OffscreenStage|Water|Shader"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ground-effects-review`, developer saves only: Leaping Swing
  (`--devsave=109 --battle=77,0,3`) both looks, Vulkan and `--api glcore`; the Iron Giant shatter (`kami03_00`); one
  ordinary battle with summons and magic to show nothing else changed. Look at the pictures yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ground-effects-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/ground-effects/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks, follow-ups and the owner-check line. Commit it last
(`git add -f` for REVIEW.md only, then commit it), then stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working.
- Players only through `tools/xleft.sh`; developer saves only; never `~/.config/unity3d/`; nothing derived from the
  game in git (no pictures, no game text); clean the boxes after (`--host x-left clean --all`,
  `--host x-boss clean --all`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
