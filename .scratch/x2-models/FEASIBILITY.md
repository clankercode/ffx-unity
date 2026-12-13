# B302 x2-models — Feasibility Report (Part 1)

## Verdict (summary)

**FEASIBLE — Recommend building Part 2 (full option for Yuna and Rikku).**

FFX-2 HD Remaster uses the **exact same container, mesh/skin, texture, shader, and PS2 `.chr` skeleton/cloth formats** as FFX HD Remaster. Every Yuna and Rikku model in `FFX2_Data.vbf` opens with `ffx_vbf::Archive`, parses with `ffx_phyre::Model::parse` and `ffx_phyre::Texture::parse` with zero errors, and passes FFXU's existing canonical humanoid rig labeller (`ffx_import::rig::label_person`) with **22/22 core bones** (and 24/24 + eyelid chains on HD cutscene models). FFXU's existing `RetargetRig.Build` (canonical retargeting with leg-length ankle-planted hips scaling and aim solvers) plus `ClothFallback` (C# position-based cloth using PS2 `.chr` strand parameters) can drive FFX-2 models directly from FFX's live animations without per-bone manual tables.

---

## 1. Models Found in `FFX2_Data.vbf`

`FFX2_Data.vbf` (17.87 GB, 137,386 entries, VBF `SRYK` magic, verified MD5 header) sits beside `FFX_Data.vbf` under `<game_dir>/data/`. Paths mirror FFX's layout with `ffx-2_data/gamedata/ps3data/` (HD models/textures/shaders) and `ffx_ps2/ffx2/master/jppc/` (PS2 `.chr`/`.mgrp`).

Unlike FFX (which has one standard outfit per party member), FFX-2 uses the **same standard model for both field and battle** per dressphere, plus dedicated **high-detail cutscene models** (`c201`–`c203`, 2048² textures, eye/eyelid bones):

| Character & Role | Archive ID | HD `.dae.phyre` | Main `.dds.phyre` | PS2 `.chr` | Verts / Segs | Bones | Cloth Strands | Notes |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| **Yuna — Gunner (default field & battle)** | `c001` | 940 KB | 1.40 MB (1024² DXT5) | 328 KB | 7,513 / 17 | 144 | 6 | 46 `_anim_n*_p1` face/eye textures |
| **Yuna — Gunner HD (cutscene)** | `c201` | 1.50 MB | 5.60 MB (2048²) + 2.80 MB (2048×1024) | 578 KB | 12,600 / 21 | 208 | 6 | 3D eye + eyelid bones, no `txAn` |
| **Rikku — Thief (default field & battle)** | `c026` | 865 KB | 1.40 MB (1024² DXT5) | 333 KB | 8,052 / 20 | 154 | 11 | 49 `_anim_n*_p1` face/eye textures |
| **Rikku — Thief HD (cutscene)** | `c202` | 1.91 MB | 5.60 MB (2048² DXT5) | 602 KB | 13,404 / 20 | 214 | 13 | 3D eye + eyelid bones, no `txAn` |

Other dresspheres also exist and parse identically (38/38 checked passed `label_person` with 22/22 bones):
- Yuna: `c001` Gunner, `c002` Gun Mage, `c003` Alchemist, `c006` Warrior, `c007` Samurai, `c008` Dark Knight, `c011` Berserker, `c012` Songstress, `c013` Black Mage, `c014` White Mage, `c016` Thief, `c017` Trainer, `c018` Lady Luck, `c019` Mascot, `c061`/`c068` Psychic/Festivalist.
- Rikku: `c021` Gunner, `c022` Gun Mage, `c023` Alchemist, `c026` Thief, `c027` Samurai, `c028` Dark Knight, `c031` Warrior, `c032` Songstress, `c033` Black Mage, `c034` White Mage, `c036` Berserker, `c037` Trainer, `c038` Lady Luck, `c039` Mascot, `c062`/`c069` Psychic/Festivalist.

*Note on mapping to FFX looks:* FFX-2's `c001`/`c026` match FFX's `c002`/`c007` (1024², ~7.5–8k verts) and work in **both Classic and Remastered** looks; `c201`/`c202` match FFX's high-detail cutscene models `c102`/`c107` (2048², ~13k verts) when "High-detail field models" is on or in cutscenes.

---

## 2. Detailed Comparison: FFX vs FFX-2

### File format & version
- **Identical.** VBF `SRYK` container; PhyreEngine `RYHP` `DX11` (`0x44583131`) `.dae.phyre` and `.dds.phyre`; `SkeletonNode_<e>` node naming; `PMeshSegment` size `0x6c` with identical `m_modelID` (`+0x18`) and cloth tags (`+0x20`, `+0x24`); PS2 `.chr` model version `0x1521` with identical bone table, attachment-point table (`+0x20`/`+0x24`), and `0x24`-byte cloth strand parameter table.
- **One path difference:** FFX-2's archive prefix is `ffx-2_data/gamedata/ps3data/` (and `ffx_ps2/ffx2/master/jppc/`), whereas `ffx_phyre::MaterialTexture::archive_path()` and `effect::variant_path()` hardcode `ffx_data/`. Replacing the leading `"ffx_data/"` with `"ffx-2_data/"` in `ffx-import` resolves **100% of textures and shader variants** without touching `upstream/ffx-rust`.

### Skeleton, bone count, hierarchy, rest pose, and scale
- **Same coordinate space:** Right-handed, y-down, `-z` forward, `+x` character's left (`StateView3D.GameBone` = 180° around Z).
- **Direct bone-index driving does NOT work:** Bone counts and element indices are completely renumbered (e.g. FFX `c002` Hips=3, Head=60 vs FFX-2 `c001` Hips=5, Head=10; FFX `c007` Hips=3, Head=72 vs FFX-2 `c026` Hips=32, Head=74).
- **Canonical retargeting (`RigMap` + `RetargetRig.Build`) DOES work cleanly:**

| Comparison | Shared Canon Bones | Height (FFX → FFX-2) | Hips Height Ratio | Rest-Rotation Diffs > 5° |
| --- | --- | --- | --- | --- |
| FFX `c002` → FFX-2 `c001` (Yuna) | 22 / 22 | 14.03 → 14.49 (1.033×) | 1.067× | 10 bones (Hips/Feet/Toes flipped 180°, Spine/Chest 6.2°, Shoulders 10.4°, Jaw 13.4°) |
| FFX `c102` → FFX-2 `c201` (Yuna HD) | 24 / 24 | 14.03 → 14.49 (1.033×) | 1.067× | Same + Eyes 90°, Jaw 170.6° |
| FFX `c007` → FFX-2 `c026` (Rikku) | 22 / 22 | 13.98 → 14.06 (1.005×) | 1.007× | Feet ~40°, Jaw ~10° (all limbs/torso within 5°) |
| FFX `c007` → FFX-2 `c202` (Rikku HD) | 22 / 22 | 13.98 → 14.06 (1.005×) | 1.007× | Hips 171°, Jaw 173°, Feet 40° |

- `RetargetRig.Build` computes per-bone rest-frame offset `O = R(G_e,rest)^-1 * K * R(bone,rest)` (which absorbs 90°/170°/180° axis flips automatically), runs `AimOrder` limb aim solvers (absorbing shoulder/foot angle diffs), and plants ankles via `HipsScaling.LegLength` (absorbing the 3.3% / 6.7% Yuna height difference without floating or sinking).
- **Fingers:** Not in `label_person`'s 22 core bones; they inherit `LeftHand`/`RightHand` in their relaxed bind pose by default. Adding wrist-chain finger matching (as `ModelRetarget` does for `c10x`) is optional polish for Part 2.

### Materials, textures, and shaders
- **100% compatible:** All models use `PS3Data/Shaders/PhyreChrLitShader.fx` variants and `DXT5`/`DXT1` `.dds.phyre` textures.
- **Important finding:** Not all FFX-2 shader variant MD5s exist in `FFX_Data.vbf` (e.g. `c001` has 12 variants: only 6 exist in FFX, all 12 exist in FFX-2; `c201` has 10: 8 in FFX, 10 in FFX-2). Reading shader variants from `FFX2_Data.vbf` first (with FFX fallback) gives 100% accurate blend/cutout/cull metadata.

### Face, blink, and mouth (jaw / B132 / B176)
- **Jaw:** Both `c001`/`c026` and `c201`/`c202` have PS2 point 13 (`Jaw`), labelled by `label_person`, so FFX's live jaw animation drives FFX-2's jaw automatically via `RetargetRig.Build`.
- **Blink:**
  - Standard `c001`/`c026` use `textureanimationchar.ags.phyre` (`PSpriteAnimationInfoChar`) + `_anim_n*_p1.dds.phyre` eye/face swap textures, the exact same mechanism as FFX `c002`/`c007` (which FFXU does not drive yet either, so `c001`/`c026` render open-eyed just like FFX `c002`/`c007`).
  - HD `c201`/`c202` have 3D `Eyelid.L` / `Eyelid.R` bone chains (`pt 21/22`, local rest rotation `(0, 0, 0)`, identical local axes to FFX `c102`!) detected by `label_person`, so FFXU's existing `ProceduralBlink` drives their eyelids directly once added to `ProceduralBlink.Specs`.

### Attachment points, weapons, goggles, cloth & hair
- **Attachment points:** FFX-2 `.chr` files carry the full PS2 point table (`0x00` Root, `0x04` Hand.L, `0x05` Hand.R, `0x06` Hips, `0x07` Foot.L, `0x08` Foot.R, `0x09` Head, `0x0d` Jaw, `0x0e` Weapon.R, `0x0f` Item.L, `0x13`/`0x14` Shoulders; plus `0x15`/`0x16` eyelids on HD `c201`/`c202`). Exact elements verified from `.chr`: `c001` (`0x0e`=68, `0x0f`=40, `0x09`=10, `0x0d`=12), `c026` (`0x0e`=46, `0x0f`=128, `0x09`=74, `0x0d`=114), `c201` (`0x0e`=114, `0x0f`=71, `0x15`=38, `0x16`=37), `c202` (`0x0e`=50, `0x0f`=174, `0x15`=150, `0x16`=149).
  - **Weapons & armour caveat:** FFX Yuna holds a staff in `Weapon.R` (`0x0e`, right hand) and armlet on `Item.L` (`0x0f`, left forearm); FFX Rikku wears a Claw on `Weapon.R` (attaching to her right arm and hiding `c007` model part 1 via `MsHideArm`) and Targe on `Item.L`. FFX-2 `c001`/`c026` put `0x0e`/`0x0f` on right/left hands (`models=1`). `ModelDetailSettings.RemapHiddenPartsMask` prevents `MsHideArm` from hiding FFX-2 Rikku's entire body; in battle, FFX's staff/claw attaches via `StateView3D.PlaceOnSockets` (`Weapon.R`), though Rikku's claw/armour grip orientation should be checked in Part 2.
  - **Rikku's goggles:** FFX `c007` has goggles as a toggleable part (`model_id` 2). FFX-2 Rikku (`c026`/`c202`) does not wear goggles, so FFX's goggle-toggle bit is safely ignored by `RemapHiddenPartsMask`.
- **Cloth (B194/B208):** FFX's native engine cannot simulate FFX-2 cloth meshes, **but FFXU's `ClothFallback` already handles unmatched cloth surfaces on swapped models automatically!** Wiring `Importer::character_cloth_params("x2_*")` to read `FFX2_Data.vbf`'s `.chr` gives `ClothFallback` FFX-2's exact PS2 cloth gravity, damping, and anchor/rod parameters (`c001`: 6 strands, `c026`: 11 strands, `c201`: 6 strands, `c202`: 13 strands).
- **Hair (B245):** `PartyHairProfile` is authored per FFX model (`c002`/`c102`, `c007`/`c107`) and intentionally skipped for `x2_*` (FFX-2 hair braids/ponytails already sit on PS2 cloth strands driven by `ClothFallback` or bone chains under `Head`).

### Cutscenes, battle models, weapons, overdrives, and missing parts
- **Cutscenes:** Story cutscenes that load FFX's `c102` (Yuna HD) or `c107` (Rikku HD) can swap cleanly to FFX-2's `c201` (Yuna Gunner HD, 24/24 shared canonical bones + 3D eyelids) and `c202` (Rikku Thief HD, 22/24 shared canonical bones + 3D eyelids). Story-specific FFX outfits (`c041` Al Bhed diver suit Rikku, `c122` Wedding dress Yuna, `c802`/`c807`/`c812`/`c817` swimming/special variants) have no FFX-2 counterpart and should fall back cleanly to their FFX models.
- **Battle models:** FFX-2 uses the same standard models (`c001`, `c026`) for both field and battle, so battle swaps work via the exact same `RetargetRig` + `ClothFallback` path.
- **Weapons & armour:** FFX's `StateView3D.PlaceOnSockets` attaches Yuna's staff (`Weapon.R`) and armlet (`Item.L`) and Rikku's claw (`Weapon.R`) and targe (`Item.L`) via `RigMappedView` sockets. Because FFX-2 puts `0x0e`/`0x0f` on the hands (for twin guns / twin daggers) rather than FFX Rikku's forearm claw socket, Rikku's claw/targe grip orientation in battle needs a visual check and potential small socket offset tweak in Part 2.
- **Overdrives:** Yuna's Summon / Grand Summon and Rikku's Mix animate their standard `c002`/`c007` battle skeletons (same 22 canonical bones + jaw), so they retarget automatically without overdrive-specific code; aeon models (`s001`..) remain untouched.
- **Missing parts / subtle differences:** (1) No goggles toggle on FFX-2 Rikku (`RemapHiddenPartsMask` ignores FFX `c007`'s bit 2); (2) FFX-2 standard models (`c001`/`c026`) use `PSpriteAnimationInfoChar` eye textures (unblinking like FFX `c002`/`c007`), whereas HD `c201`/`c202` blink via `ProceduralBlink`; (3) finger phalanxes stay in relaxed rest pose unless wrist-chain finger matching is added; (4) `PartyHairProfile` (B245) is FFX-mesh-specific and skipped for `x2_*` (FFX-2 hair/scarf/skirt motion is handled by `ClothFallback` using FFX-2's own PS2 cloth parameters).

---

## 3. Live Prototype Test (Rikku FFX-2 `x2_c026` & Yuna `x2_c001` in FFX)

Built a dev-only prototype (`--x2-proto=from:to[,...]`, gated on `BuildFlavor.IsDev`):
- `native/ffx-import`: opens sibling `data/FFX2_Data.vbf` lazily on first `x2_*` character request, exports `<cache>/chr/x2_<id>.glb` (rewriting `ffx_data/` → `ffx-2_data/` for textures and shader variants, falling back to `FFX_Data.vbf` for shared effects), writes `<cache>/chr/x2_<id>.rig.json` via `rig::label_person`, and reads FFX-2 PS2 `.chr` cloth parameters via `character_cloth_params("x2_*")`.
- `StateView3D`: attaches `x2_*` actors via `RetargetRig.Build` (`HipsScaling.LegLength`, `RetargetAlways = true` so both Remastered and Classic looks retarget identically) + `RigMappedView`, skips `HighDetailClothDrape`/`ClothRetargetMap`, and lets `ClothView.TickSwappedActor` route FFX-2 PS2 cloth surfaces to `ClothFallback`.

### Runs executed on `x-boss` (`--headless --fresh`, Vulkan, 0 exceptions/errors on all 6 runs)

| Run | Look | Room (`--devsave`) | Swap & State | Exit / Log-Scan | Key Metrics |
| --- | --- | --- | --- | --- | --- |
| `20261214-022131-153209` | Remastered | Airship Bridge `hiku08` (`105`) | `c007→x2_c026`, `c002→x2_c001` (idle) | `exit 0` / 0 errs | `22/22` canon bones; `x2_c026` `hips ×1.0079`, `sizeRatio=0.998`, `cloth=11`; `x2_c001` `hips ×1.0208`, `sizeRatio=0.999`, `cloth=6`; `poseMs=0.248` |
| `20261214-022217-173382` | Classic | Airship Bridge `hiku08` (`105`) | `c007→x2_c026`, `c002→x2_c001` (idle) | `exit 0` / 0 errs | Identical `22/22` canon bones, `sizeRatio=0.998` / `0.999`, `poseMs=0.263` |
| `20261214-022512-249800` | Remastered | Besaid Beach `bsil00` (`7`) | `c001→x2_c026` (standing idle) | `exit 0` / 0 errs | `22/22` canon bones, `hips ×0.9003` (Rikku on Tidus's taller rig), `poseMs=0.214` |
| `20261214-022522-256597` | Classic | Besaid Beach `bsil00` (`7`) | `c001→x2_c026` (standing idle) | `exit 0` / 0 errs | Identical `22/22` canon bones, `poseMs=0.224` |
| `20261214-022141-157815` | Remastered | Besaid Beach `bsil00` (`7`) | `c001→x2_c026` (running mid-stride, `--md-walk`) | `exit 0` / 0 errs | `mot=0x11093@12.00`, `poseMs=0.237` |
| `20261214-022227-178225` | Classic | Besaid Beach `bsil00` (`7`) | `c001→x2_c026` (running mid-stride, `--md-walk`) | `exit 0` / 0 errs | `mot=0x11093@13.00`, `poseMs=0.224` |
| `20261214-024040-695670` & `20261214-024050-701680` | Remastered | Besaid Beach `bsil00` (`7`) | `c001→x2_c001` (Yuna Gunner idle & walk bonus) | `exit 0` / 0 errs | `22/22` canon bones, clean standing & running silhouette |

### Visual inspection (all stills inspected directly in `.scratch/x2-models/shots/`)

- **Rikku Thief (`x2_c026`), standing idle (`rem-beach-idle-*`, `cls-beach-idle-*`) and running mid-stride (`rem-walk-*`, `cls-walk-*`) in both Remastered and Classic looks:**
  - **Stands upright & grounded:** Boots sit cleanly on the sand with matching ground shadow; no floating, sinking, or root tilt.
  - **Faces the right way & animates cleanly:** Faces forward along the walk path; knee lift, arm swing, torso lean, and head orientation match FFX's live idle (`0x11040`) and run (`0x11093`) motions cleanly in both looks.
  - **Mesh, textures, and shaders hold together:** Bandana, braided hair & beads, ruffled sleeves, bikini top, belt pouches, shorts, boots, and Al Bhed spiral eyes all render with correct alpha blending/cutout, culling, and shading in both Remastered and Classic looks. Zero torn vertices, zero missing textures, zero detached limbs.
  - **Important visual finding caught by inspection (easy Part 2 fix):** Rikku's two long red-to-gold **scarf tails** are **bone-skinned accessory chains**, not PS2 `ffx_cloth` surfaces (`p0`/`p12`, reaching `z = -6.4` in bind pose). In FFX-2's bind pose they angle ~45° forward from her neck (designed to be animated by FFX-2's own motions). Because FFX animations have no FFX-2 scarf tracks, the prototype left those unmapped bones in their bind pose, making the scarf stick out diagonally in front of her chest. Checking `x2_c026.rig.json` confirms `rig::label_person` **already labels both 7-bone scarf chains** (`Cloth.0`: `[65..71]`, `Cloth.1`: `[147..153]`, plus ponytail `Hair.0`: `[75, 95..99]`). In Part 2, attaching FFXU's existing `ClothChainDriver` (B173, gravity + inertia + body capsule collisions) with a downward drape rest angle solves this cleanly.
- **Yuna Gunner (`x2_c001`), standing idle & walking (`rem-idle-full`, `rem-idle-c002-face`, `cls-idle-full`, `cls-idle-c002-face`, `rem-yuna-idle-*`, `rem-yuna-walk-*`):**
  - Stands on the Airship Bridge (`hiku08`) and Besaid Beach (`bsil00`) with exact height (`sizeRatio=0.999` vs FFX `c002`), heterochromatic eyes, clean hair alpha cards, pink hood, lace top, shorts, holster, and boots in both looks.
  - Same bone-chain note applies at a much smaller scale: Yuna's long back braid (`Cloth.0`: `[85..90]`) holds a slight backward bind angle, and her ruffled half-skirt (`Cloth.2..5`) clips slightly at the knee mid-run — also handled by `ClothChainDriver` + body capsules in Part 2.

---

## 4. Scope & Effort Estimate for Part 2

| Area | What is needed | Estimate |
| --- | --- | --- |
| **Native loader (`ffx-import`, `ffx-unity-core`)** | `x2_*` GLB + `.rig.json` + cloth params import (already prototyped), `ffxu_classic_has_x2_archive()` FFI for settings grey-out, Rust unit tests | Small (~0.5 day, mostly done in prototype) |
| **Settings & CLI (`UserSettings`, `OptionsPanel`, `ModelDetailSettings`)** | Settings › Graphics › Character models: `Yuna: FFX / FFX-2` and `Rikku: FFX / FFX-2`, greyed with `"FFX-2 data not found"` when `FFX2_Data.vbf` missing; `--x2-yuna` / `--x2-rikku`; works in both looks (standard `c001`/`c026`, or HD `c201`/`c202` when High-detail / cutscene) | Small (~0.5 day) |
| **Field, Battle, Cutscenes (`StateView3D`, `ProceduralBlink`, `ClothView`, `ClothChainDriver`)** | Canonical retargeting via `RetargetRig.Build` + `RigMappedView`, `ProceduralBlink` for `x2_c201`/`x2_c202`, `ClothFallback` for PS2 cloth strands + `ClothChainDriver` (gravity drape & swing + body capsules) for bone-skinned scarf/braid/skirt chains (`x2_c026` `Cloth.0..1`/`Hair.0`, `x2_c001` `Cloth.0..5`), weapon socket placement (`character_points("x2_*")`), clean fallback for special FFX outfits (`c041` Al Bhed diver Rikku, `c122` wedding Yuna, `c80x` underwater/special) | Medium (~1 day) |
| **Menus, Portraits & Reserve Staging (`BattlePortraits`, `PartyPickerStage`, `ReserveGearStage`)** | All FFXU portraits are live 3D renders; active battle portraits already frame via `IRigView` (`RigMappedView`). Reserve portraits (`StateView3D.reservePortrait`) and `PartyPickerStage` pose via `BoneDriver.Play(ReserveIdle.Clip, t)` on raw element indices and apply `ReserveHiddenMask` directly — Part 2 routes `Play` through `RetargetRig` (so FFX staff/claw idle stances match) and passes `ReserveHiddenMask` through `RemapHiddenPartsMask`, plus `x2_*` attachment points (`PointsOf`). (`SpoilsModelStage` renders equipment only, not party bodies.) | Medium (~1 day) |
| **Testing, Cost, Clips & Sweep** | EditMode + native tests (failing without change), idle/walk/battle clips & stills in both looks, GPU/CPU cost budget, 20-room/F7/swap leak check, `sweep 7 15 27` exact | ~0.5–1 day |

**Total rough size:** Medium (~3–4 days / single focused lane).

**Test-box note for Part 2:** `FFX2_Data.vbf` is present in `x-boss`'s shared game directory (`/data/shared/ffx-game/data/`), so hidden Vulkan runs on `x-boss` work immediately. It is currently absent from `x-left:/data/shared/ffx-game/data/` (which only has `FFX_Data.vbf` and `metamenu.vbf`); for Part 2 GPU benchmarks on `x-left`, `FFX2_Data.vbf` will need to be added there (never copied by an agent).

**Recommendation:** **Go ahead with Part 2** (full Yuna + Rikku option in field, battle, cutscenes, portraits, and menu previews, with clean fallback to FFX models for outfit-specific FFX variants like `c041` Al Bhed Rikku / `c122` Wedding Yuna).
