land with follow-ups
reviewed head ee8633d0b

## Findings
- **Medium, fixed (ee8633d0b):** Mimic CTB cells fell back to "M". `BattlePortraits.cs:1200` now draws the off-world mesh-matrix pieces (`StateView3D.OffWorldMeshMatrixDraws`, `MeshMatrixDraws.AppendRendererMeshes`). It frames them with `AimPieces` (whole-pile box). There is a new EditMode test.
- **Medium, fixed (ee8633d0b):** at ×2/×4 the pieces blended from the last *decoded* update, not the game's previous update, so they drifted against their body. `MeshMatrixDraws.cs:88` `Read` now takes `previousUpdate` and fetches it when it is not the kept one. Caller: `StateView3D.cs:1958`.
- **Nit, fixed:** a misplaced doc comment on `Renderers`/`LookupActorForMeshMatrix` (StateView3D.cs).
- **Sound, no change:**
  - hook chaining (read-only, `is_main` guard);
  - mapped-checked reads;
  - no panics across the FFI;
  - 4-slot ring and copy-out match the header and C#;
  - the off-world rule (IDs + 801..899, matching the class flag +0x20 and cluster +0x1234).
- **Follow-up:** `tests/smoke.c` does not call `ffxu_mesh_matrices`. NativeExportsTests covers it by reflection.

## Checks
- **Before:**
  - clippy clean;
  - native 778/1/2 (flake `msg_skip::voice_hold…`, rerun 31/31);
  - build + install ok;
  - compile ok;
  - EditMode filter 125/0/6.
- **After:** compile ok; EditMode 126/0/6.
- **Live (x-boss):**
  - mimic-look m256 PASS in both looks: 93 pieces, height 29.74, vs 24 pieces / 4.43 before;
  - the CTB cells show the pile in both looks;
  - Thunder Plains 34,0,0 portraits PASS (5/5);
  - devsave 7 bsil00 at update 281 PASS in both looks, no stray pieces.
- **Not live-verified:** `--portrait-until=Mimic` times out because the party dies to the chest. The self-test only attacks; Mimic needs Steal.

## Stills (.scratch/mimic-look/review/stills/)
- m256_{battle,closeup}_{before,after}_{rem,cla}.png
- ordinary-34-0-0-screen.png
- field7-{rem,cla}.png

## Follow-ups
1. Add a `ffxu_mesh_matrices` call to smoke.c.
2. Portrait self-test path for Mimic (Steal first, or a CTB shot from MimicLookSelfTest).
