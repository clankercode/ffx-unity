ready 4a5bc91eb

# B336 x2-hair-see-through

## Cause

In the Steam D3D11 data, FFX-2 Yuna's hair and cloth cards (`x2_c201`, `x2_c001`) use `USE_ALPHA_TO_COVERAGE_FOR_OPAQUE` (`alpha_to_coverage=true`, `blend=null`, `depth_write=true`), while FFX-2 Rikku's cards (`x2_c202`, `x2_c026`) use `ALPHA_ENABLED` (`Transparent`, `blend=SrcAlpha/InvSrcAlpha`, `depth_write=true`) plus 2 `UATFOPQ` hair cards on `x2_c026`. Lane B225 emulated coverage cards (and drew `ALPHA_ENABLED` cards) as single-pass `Blend SrcAlpha OneMinusSrcAlpha` with `_ZWrite = 1` in `CardQueue` (`3020..3099`). On `x2_c201` (and `x2_c001`), outer hair (`m05` at q3088 on `x2_c201`; `m11` at q3097 on `x2_c001`) drew before inner hair layers (`m13..m16` / `m12..m13`), cloth (`m06..m12`), other characters, and blended room geometry (q3100+): every semi-transparent fringe pixel (`0.125 <= alpha < 1.0`) blended against the far sky/wall and locked the depth buffer, depth-rejecting inner hair and scenery behind it and punching bright background cutouts through the hair.

A secondary Remastered artifact was also caught during zoomed inspection of `bvyt05`: running the new opaque core pass at `AfterRenderingOpaques` placed it before URP's `AfterOpaque` SSAO pass while transparent-queue hair was absent from `DepthNormals`, projecting background wall AO creases onto the hair. Moving `ClassicPost.CardCorePass` to `BeforeRenderingTransparents` eliminated it cleanly.

## Rule

One general two-pass rule for all ordered character alpha cards (`ClassicMaterials.UsesTwoPassCard = character && IsOrderedCard(x) && !post`, covering both `UATFOPQ` coverage and `ALPHA_ENABLED` hair/cloth on FFX-2 and FFX models alike; opaque parts, `SPECULAR_SUGIMOTO` lenses, and `postTransparent` cards remain single-pass with `FFXU_CardCore` disabled and `_CardCoreCut = 2`):

1. **Core pass (`FFXU_CardCore`)**: opaque (`Blend One Zero`, `ZWrite On`, `ZTest [_ZTest]`, `Cull [_Cull]`, Stencil 128) on `ClassicCharacter.shader` and `ClassicCloth.shader` (appended last to preserve pass indices `0..6`), clipping `c.a - _AlphaThreshold` and `c.a * _MaterialColour.a - _CardCoreCut` (`_CardCoreCut = 0.90f`). Drawn by zero-alloc `ClassicPost.CardCorePass` at `RenderPassEvent.BeforeRenderingTransparents` (after `AfterOpaque` SSAO, before `GroundShadowView`, `HorizonFillPass`, `RoomSideFill`, and `RenderTransparents`), in `WaterRuntime.MirrorPass`, and at queue `2450` in `PartyPickerStage`, `BattlePortraits`, `SpoilsModelStage`, `EnemyModelPreview`, and `LoadingView`.
2. **Fringe pass (`UniversalForward`)**: `Blend SrcAlpha OneMinusSrcAlpha`, `_ZWrite = 0`, `CardQueue` (`3020..3099`), discarding `c.a * _MaterialColour.a >= _CardCoreCut` so only soft fringe pixels `[cut, 0.90)` blend over the already-sorted solid cores without locking depth.
3. **Consumers**: `ShadowSettings.Material` treats enabled `FFXU_CardCore` as depth-writing for cards (preserving `ShadowCaster` and `_ShadowReceive`); `ClothView` preserves `FFXU_CardCore` across shader swaps; `ActorFader` disables `FFXU_CardCore` (`_CardCoreCut = 2`) on faded material clones.

## Census (all 4 shipped FFX-2 models, 72 materials)

Every non-opaque material across `x2_c001`, `x2_c201`, `x2_c026`, `x2_c202`: **42 ordered alpha cards (43 submeshes)** — 25 `UATFOPQ`, 17 `ALPHA_ENABLED`, 0 `SPECULAR_SUGIMOTO` lenses, 0 `postTransparent`, plus 1 hard `Opaque` alpha-test cutout (`x2_c001 m10`) and 29 plain opaque materials.

| Model | Alpha materials (submeshes) | Kind | Cloth | Raw AT -> Eff Cut | Queue | Before | After |
|---|---|---|---:|---:|---:|---|---|
| `x2_c001` (17 mats) | `m01,m03,m04,m06..m09,m11..m13` (`s1,s3,s4,s6..s9,s11..s13`, 10) | `UATFOPQ` | 5 (`m03,m04,m06..m08`) | `0.500`/`0.800` -> `0.125` | `3090..3099` | UF Blend `ZW=1` | `CardCore(ZW=1, >=0.9)` + `UF(Blend, ZW=0, <0.9)` |
| `x2_c001` | `m10` (`s10`, 1) | `Opaque` MASK | 0 | `0.500` -> `0.500` | `2000` | UF Opaque `ZW=1` | Unchanged (single-pass cutout, `CardCore` off) |
| `x2_c201` (17 mats) | `m02` (`s2,s7`), `m05` (`s5`), `m06..m12` (`s8..s14`), `m13..m16` (`s15,s16,s18,s19`) (13 mats, 14 subs) | `UATFOPQ` | 7 (`m06..m12`) | `0.410`..`0.800` -> `0.125` | `3087..3099` | UF Blend `ZW=1` | `CardCore(ZW=1, >=0.9)` + `UF(Blend, ZW=0, <0.9)` |
| `x2_c026` (20 mats) | `m01..m08,m11` (`s1..s8,s11`), `m09,m10` (`s9,s10`) (11) | `ALPHA_ENABLED` | 11 (`m01..m11`) | `0.667` (`m09,m10`: `0.000`) | `3087..3097` | UF Blend `ZW=1` | `CardCore(ZW=1, >=0.9)` + `UF(Blend, ZW=0, <0.9)` |
| `x2_c026` | `m12,m19` (`s12,s19`, 2) | `UATFOPQ` | 0 | `0.667`/`0.800` -> `0.125` | `3098..3099` | UF Blend `ZW=1` | `CardCore(ZW=1, >=0.9)` + `UF(Blend, ZW=0, <0.9)` |
| `x2_c202` (18 mats) | `m04..m06,m09..m11` (`s4..s6,s9..s11`, 6) | `ALPHA_ENABLED` | 5 (`m05,m06,m09..m11`) | `0.450` -> `0.450` | `3094..3099` | UF Blend `ZW=1` | `CardCore(ZW=1, >=0.9)` + `UF(Blend, ZW=0, <0.9)` |

## Tests & Checks

- **EditMode rule test (fail before):** `tools/unity.sh test EditMode HairBlendTests` on base `a393ccb79` with new `TwoPassCard` + `X2AlphaCardsUseTwoPassDepthCoreAndNonDepthWritingBlendedFringe` assertions exited `8` (11 passed, **4 failed**: `AHairCardIsBlendedWithTheGamesPassStateAndCut`, `ACoverageCardIsBlendedWithoutTheHardCut`, `AClothBoundCardKeepsTheCardState`, `X2AlphaCardsUseTwoPassDepthCoreAndNonDepthWritingBlendedFringe`).
- **Compile check:** `tools/unity.sh check` at `ebe7996cb`: `FFXU compile ok` (exit 0).
- **EditMode suite (pass after):** `tools/unity.sh test EditMode "ModelDetail|X2|Hair|Retarget|Cloth|LookSwitch"` at `ebe7996cb`: **253 passed, 0 failed, 24 skipped** (exit 0).
- **Additional consumer regression tests:** `tools/unity.sh test EditMode "ClassicWorldTests|BackfaceTests|ShadowRuleTests|ActorFade|PartyPicker|BattlePortrait"`: **86 passed, 0 failed, 2 skipped** (exit 0).
- **Sweep (`x-left`):** `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/x2-hair-see-through tools/xleft.sh --host x-left sweep 7 15 27` at `ebe7996cb`: **3/3 PASS, 3 exact map/update matches**, `7: 9.002`, `15: 6.910`, `27: 6.679` (median/worst 6.910/9.002 <= 12/255).
- **Privacy:** `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Live Visual Verification

Note: `x-left`'s game folder does not carry `FFX2_Data.vbf` (same as B302), so FFX-2 live renders ran on `x-boss --headless` (Radeon 8060S Vulkan) while the sweep and exclusive GPU cost bench ran on `x-left` (RX 5700 XT Vulkan). Both boxes cleaned with `clean --all`.

- **`bvyt05` The Inquisition (`devsave=72`, `c102 -> x2_c201`):**
  - Straight front/back (`turn=0`), Remastered (`shots-before/bvyt05-rem/` vs `shots-after/bvyt05-rem/`) and Classic (`shots-before/bvyt05-cls/` vs `shots-after/bvyt05-cls/`): golden railing bleed and dark inter-strand fringe halos eliminated in both looks.
  - Side profile (`turn=65`/`t065`,`t245`, matching owner 18:51 view, `shots-before/bvyt05-turn65/` vs `shots-after/bvyt05-turn65/`): teal-and-red Bevelle frieze cutouts through Yuna's hair and the initial Remastered SSAO crown crease (`zoom-crown.png`) both completely eliminated at `ebe7996cb`.
  - Three-quarter (`turn=30`/`t030`,`t210`, matching owner 18:51_2 view, `shots-after/bvyt05-turn30/`): solid hair volume with soft feathered silhouette over ornate wall and glowing chandelier.
- **`hiku08` Airship Bridge (`devsave=105`, hair over Lulu, Wakka, hologram, bright sky):**
  - `x2_c201` Remastered & Classic (`shots-before/dev105/` vs `shots-after/dev105/`, `shots-after/dev105-cls/`): bright white/blue sky cutouts through solid hair and slits over Lulu's fur trim completely gone in both looks.
  - `x2_c001` standard Yuna (`shots-before/dev105-std/` vs `shots-after/dev105-std/`) and `x2_c202` HD Rikku (`shots-after/dev105-rikku-hd/`): solid cores with soft feathered tips, zero holes.

## Cost & Allocations (`AllocCounter`)

- **`x-left` `--exclusive` (`hiku08`, Remastered, 1861x1024, RX 5700 XT Vulkan, `--bench=field --probe-alloc`):**
  - Before (`a393ccb79`): work `4.89/7.33/8.77 ms`, render `0.94/1.49/1.87 ms`, gpu `3.38/4.63/4.68 ms` (mean/p95/p99), 553 draws, **`0.6 KB` GC/frame** (`GPU during the run: others 4.8% avg, 6.8% max; shader 800-2020 MHz, mem 100-875 MHz; box CPU 61% avg, 71% max`).
  - After (`ebe7996cb`): work `5.77/9.55/12.89 ms`, render `1.17/2.13/3.46 ms`, gpu `3.76/4.73/4.78 ms` (mean/p95/p99), 623 draws, **`0.6 KB` GC/frame** (`GPU during the run: others 8.5% avg, 10.7% max; shader 800-1365 MHz, mem 100-875 MHz; box CPU 68% avg, 75% max`; GPU p95 +0.10 ms despite lower shader boost clock and higher box load).
- **`x-boss --headless` (`hiku08`, Remastered, 1280x720, Radeon 8060S Vulkan, `x2_c201` + `x2_c202` active, `--bench=field --probe-alloc`):**
  - Before (`a393ccb79`): work `3.49/5.64/8.10 ms`, render `0.50/0.69/1.13 ms`, gpu `1.28/1.79/1.89 ms`, 534 draws, **`0.6 KB` GC/frame**.
  - After (`2f4db0f02`): work `2.51/3.87/12.03 ms`, render `0.38/0.51/0.60 ms`, gpu `1.04/1.66/1.80 ms`, 575 draws, **`0.5 KB` GC/frame**.
- Zero added per-frame managed allocations (`CardCorePass` uses RenderGraph-pooled data and a static render lambda).

## Lua

Stayed in C#/HLSL: this is a load-time shader/material pass rule and URP RenderGraph pass with no user-facing tunable or moddable UI surface.

## Scratch Kept

- `.scratch/x2-hair-see-through/shots-before/` and `.scratch/x2-hair-see-through/shots-after/` (cited before/after stills and zoomed crops).
- `.scratch/sweep/` (`sweep 7 15 27` comparison results).
- Temporary extracted GLBs, Unity logs, and both boxes' `/data/shared/ffxu-runs/x2-hair-see-through` folders were deleted.

## Owner Check

try in build NNN: load Bevelle The Inquisition (`bvyt05`) or the Airship Bridge (`hiku08`) with FFX-2 Yuna on in both Remastered and Classic looks; rotate around Yuna's hair over the wooden railing, Bevelle wall trim, bright sky, and other party members and confirm her hair is solid with soft feathered tips and never punches background holes through layers behind it.
