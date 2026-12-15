# B419 mimic-look — Report

## Stock Game vs FFXU

Omega Ruins Mimics (`m251`, `m252`, `m253`, `m256`) are floating swarms of 24 rigid unskinned chest/metal/stone pieces (`MeshNode0..23`, 1 opaque single-sided `PhyreChrLitShader.fx` material per monster, textures `m251.dds` / `m252.dds` / `m253.dds` / `m256.dds`) posed onto a 140–229 bone animated monster skeleton around a glowing VFX core with fire/smoke puffs.

- **What FFXU drew before (both Remastered & Classic):** Only the base model's 24 rigid parts stacked together on the static tail bone `SkeletonNode_116` — a ~4.5-unit dark clump hidden inside the glowing core VFX while all 43–93 animated floating pieces were missing.
- **Root cause (two halves):**
  1. FFXU never observed or drew `graphicAddMeshMatrix` (`0x00639170`, rendered by `PhyreScene_DrawMeshMatrices` `0x0066b360`), which `opp_mimic` (`0x0080eb50`) calls every update to submit 43–93 posed chest/metal/stone pieces (`prod = diag(1000) * (B * W)`).
  2. `graphicCharacterLoad` (`h3_glue14.rs:732`) sets `ClassCharacter +0x20 = 1` for off-world IDs `0x10fb`, `0x10fc`, `0x10fd`, `0x1100` (`m251`/`m252`/`m253`/`m256`) and `801..899`, placing their base meshes into PhyreScene's unrendered cluster `+0x1234` instead of world cluster `+0x11e4`. FFXU rendered those base meshes in the normal pass, producing the collapsed lump.

## Class & Archive Census

- **341 monster `.chr` files:** 29 unskinned multi-model monsters (`skins == 0, models > 1`), of which **4** are the Omega Ruins Mimics (`m251` 141 bones / 61 draws, `m252` 140 bones / 43 draws, `m253` 229 bones / 71 draws, `m256` 196 bones / 93 draws) plus 4 `"Mimic Parts"` (`m257`/`m260`/`m261`/`m262`, 24 bones, debug formations only).
- **1,026 `jppc` battle formations:** 4 gameplay Mimic formations (`omeg00_13`..`omeg00_16`, field 88 group 0, formations 12–15) + 4 debug formations (`zzzz00_251..253`, `zzzz02_56`).
- **Additional `graphicAddMeshMatrix` callers:** `magic_0555` and `magic_0544` submit extra weapon draws with `model_id = -1`, handled by the same pipeline.

## Changes & Commits

Stayed in Rust/C# (not Lua) because it chain-hooks native game memory (`graphicAddMeshMatrix` / `graphicSceneClearList_0063dac0`) and drives pooled Unity `MeshRenderer` transforms every frame.

- `367c18893` — Native read-only chain hooks and 4-update `Kept` ring (`mesh_matrices.rs`), C ABI `ffxu_mesh_matrices` (`abi/mesh_matrices.rs`, `ffx_unity_mesh_matrices.h`), wired before `snapshots::observe` in `game.rs`.
- `c6a1a64dc` — C# interop (`FfxGame.MeshMatrices.cs`), pooled zero-alloc `MeshMatrixDraws.cs` (`Sx * C * M^T * Sx` coordinate conversion, smooth pose interpolation, material/property-block/shadow/layer mirroring, `model_id == -1` support), `StateView3D.cs` off-world base-part suppression and `Renderers()` inclusion (outlines/picking), `MeshMatrixDrawsTests.cs`, and `MimicLookSelfTest.cs`.

- `cabe93234` — Initial B419 report.
- `9e71af0f6` — Clean merge of `ffxu-dev` (`cfdd78e54`, including B402 `a8d93bca7`, 0 conflicts).

*CTB portrait note (B402 `--portrait-until=Mimic`):* No Mimic CTB portrait still was captured. After merging `ffxu-dev` and inspecting `BattlePortraits.cs`, both `BodyBounds(model.Parts, ...)` and `ListOf(model, ...)` read only `model.Parts` (whose base renderers are disabled while `OffWorldHidden == true`) and do not include `StateView3D.MeshMatrices` pooled renderers, so Mimics fall back to `"M"` and `hud.Portraits.Ready` stays false until `BattlePortraits.cs` is updated to read active mesh-matrix renderers. Stopped before starting that follow-up per Lead note 2.

## Verification

- **Native:** `tools/native.sh test linux -p ffx-unity-core --lib -- mesh_matrices` (5/5 passed), `clippy` (0 warnings), `build linux`, `install-unity linux`, `nm -D` verified `ffxu_mesh_matrices`.
- **Unity EditMode:** `tools/unity.sh check` ok; `MeshMatrix|BattleVfxActorDraws|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests` (**34/34 passed**, 0 failed); `BattleModel|Census|MultiPart|MeshMatrix` (**21 passed, 0 failed**, 6 pre-existing `[Ignore]` party-hair/cloth census tests).
- **Live on `x-boss` (`--devsave=110`, Rikku Steal on Treasure Chest `m211`):**
  - `m251` (`--battle=88,0,12`, `omeg00_13`): PASS — 61 draws, height `4.49 -> 23.34`, size `(43.72, 23.34, 39.72)`, 0 exceptions.
  - `m252` (`--battle=88,0,13`, `omeg00_14`): PASS — 43 draws, height `4.59 -> 13.20`, size `(33.10, 13.20, 24.40)`, 0 exceptions.
  - `m253` (`--battle=88,0,14`, `omeg00_15`): PASS — 71 draws, height `4.91 -> 96.52`, size `(96.59, 96.52, 106.49)`, 0 exceptions.
  - `m256` (`--battle=88,0,15`, `omeg00_16`): PASS — 93 draws, height `4.43 -> 31.01`, size `(78.49, 31.01, 78.72)`, 0 exceptions.
  - Remote run folder `/data/shared/ffxu-runs/mimic-look` cleaned (`clean --all`).

## Stills (before & after, Remastered `_rem` & Classic `_cla`, battle & close-up)

All 32 stills under `.scratch/mimic-look/stills/`:
- `m251` (`omeg00_13`): `m251_battle_{before,after}_{rem,cla}.png`, `m251_closeup_{before,after}_{rem,cla}.png`
- `m252` (`omeg00_14`): `m252_battle_{before,after}_{rem,cla}.png`, `m252_closeup_{before,after}_{rem,cla}.png`
- `m253` (`omeg00_15`): `m253_battle_{before,after}_{rem,cla}.png`, `m253_closeup_{before,after}_{rem,cla}.png`
- `m256` (`omeg00_16`): `m256_battle_{before,after}_{rem,cla}.png`, `m256_closeup_{before,after}_{rem,cla}.png`
