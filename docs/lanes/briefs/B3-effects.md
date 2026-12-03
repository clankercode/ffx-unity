# Lane B3 `effects`: the game's effects, cloth and screen effects in Unity

Read, in order: `docs/lanes/RULES.md` (follow it throughout), `docs/superpowers/specs/2026-12-03-ffx-unity-design.md`
(sections 2a, 7.1, 7.3), `docs/porting-godot-to-unity.md` (follow it exactly: shaders, space, render states),
`docs/superpowers/plans/2026-12-03-phase-b-unity-runtime.md` (B3), `docs/reference-oracle.md`, and
`unity/FFXUnity/Assets/FFXU/Interop/README.md`. Write in English.

## Goal

Everything the game draws beyond the map and the characters' skinned meshes is drawn by FFXU in the classic path,
matching gd-ffx: the effects (save spheres, magic, summons, field sparkles), the characters' cloth and hair, the
screen fades, the screen filters and the distortion.

## What you build on

- B1: `GameHost.Instance.Game` (`FFXU.Interop.FfxGame`) and `.View` (`GameStateView`), `FFXU.Gd.Space` (the only
  space conversion). The library's calls: `ffxu_effect_draws` / `_held` / `_address`, `ffxu_effect_draw_owners`,
  `ffxu_cloth_held` / `ffxu_cloth_address` (`native/include/ffx_unity_core.h`), `ffxu_classic_effect_switches`
  (`ffx_unity_classic.h`). Held buffers are valid until the next call: copy them into kept buffers (gd-ffx's
  `ClothInto`, `Held.CopyInto`).
- B2: `ClassicMaterials` (the shader families, the global look values, render states from the extras),
  `ClassicPost` (the gamma intermediate target and the glow), `StateView3D` (the camera, `ActorRoot`, the
  characters' bones; line 458 marks where effects and cloth attach), `ClassicLibrary`, `TextureFetcher`.

## Scope: port from `upstream/gd-ffx/godot/src`

- `EffectDrawView.cs`, `EffectView.cs`: the effect geometry (FXDR) drawn with the game's blend, depth and cull states
  and textures, in the classic path's gamma target. One preallocated, reused mesh set; no allocations per frame.
  `EffectOwners` where the owners decide visibility or order.
- `ClothView.cs`: the cloth segments placed on their characters' models (the cloth shader family is yours: add it to
  `Runtime/Shaders/Resources/` beside B2's, same conventions), `FFX_NO_CLOTH=1` and `FFX_CLOTH_DEBUG=1` as gd-ffx.
- `ScreenFadeView.cs`, `ScreenFilterView.cs`, `DistortionView.cs`: fades, filters and distortion as URP renderer
  features or passes (RenderGraph), in the right order with `ClassicPost`.
- `--selftest-effects --devsave=7` (your own check, `Runtime/SelfTests/EffectsTest.cs`): Besaid's effects drawn by id
  (the save sphere's glow among them), Tidus's cloth placed on his model and moving relative to him (gd-ffx's Besaid
  check's cloth part: no segment without a surface), and the counts logged with gd-ffx's wording where it has one.
  Leave B2's `BesaidTest.cs` as it is.

Your files: `Runtime/Effects/` (new), your shaders in `Runtime/Shaders/Resources/`, `Runtime/SelfTests/EffectsTest.cs`,
your tests. If you need a hook in B2's files (for example where `StateView3D` creates actors), keep it to a few lines
and name it in the commit message.

## Gate

- HEAD `check` and `test` green (`FFXU_UNITY_SOURCE=head`); EditMode tests for the pure parts (FXDR and CLTH
  decoding, render-state mapping).
- The Linux player under Xvfb (always under `timeout`): `--selftest-effects --devsave=7` passes; a full picture of
  save 7 with characters (`--shot=.scratch/b3/devsave-7.png --hold-shot`, the reference's hold update) compared with
  `tools/compare-refs.py` against `.scratch/refs/gd-ffx/classic/devsave-7.png`: the save sphere is there and the
  mean difference is under 12/255. Do the same for at least two other saves whose references show effects or
  cloth up close (pick them from the classic pictures; say which and why).
- A battle with an effect playing: devsave 7 with battle 3,0,0 (B4 is wiring the `--battle=F,G,N` flag for its battle
  check; until it lands, your check can call `Game.RequestBattle(3, 0, 0)` itself, as B5's `BenchTest` does), a few
  pictures while the battle's effects play (`--shots=N` as gd-ffx's); describe what you see against gd-ffx's (a
  reference picture is not required).
- Frame cost: the effects' and cloth's CPU time per frame in the F3 stats with Besaid's effects playing; no GC
  allocations per frame in steady state.
- Privacy clean; nothing of the game in git.

Commit on `ffxu-dev`, path-scoped, `lane(effects): ...`. Report at most 400 words.
