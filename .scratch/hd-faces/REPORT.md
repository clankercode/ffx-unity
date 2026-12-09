ready ef9f44d9

# Lane B158 (`hd-faces`): High-detail field models move like the game's

## 1. Eight-model census (`c001..c008 -> c101..c108`)

### Non-bone mouth/face motion (`Ch_Mouth`, `txAn`)
- In FFX (`upstream/ffx-rust/crates/ffx-chara/src/parts.rs:858-973`), `Ch_Mouth` drives speech in two ways:
  1. Rotates skeleton option point `13` (`0xd`, jaw bone) by `chr + 0x4dc` tenths-of-degree (every `c001..c008` and every `c101..c108` has option point `13` as its jaw bone).
  2. If `chr + 0x6fc != 0`, updates mouth `txAn` frame. `c001..c008` and `c107` carry `textureanimationchar.ags.phyre`; `c101..c106` and `c108` do not — native cutscene `c10x` models animate speech via the jaw bone under `faceRoot` (owning 3–4 lower-lip/chin/teeth children).
- Because the game poses `c00x` during swapped field/cutscene playback, driving `c10x`'s `faceRoot` jaw bone from `c00x`'s option point `13` (in head-local rest space) reproduces speech on all 8 models without requiring `txAn` on `c10x`.

### Per-pair retargeting, eye, hand, and cloth census (Before -> After)

| Pair | Character | Head `L->H` | Jaw `L->H` | Before bugs (`7cea49cb`) | After (`ef9f44d9`) |
|---|---|---|---|---|---|
| `c001 -> c101` | Tidus | `61 -> 101` | `63 -> 104` | Wrist `17` won as head (`jaw=0`); Pass 2 stole `H[28,84]` (`dot=-0.71`, no offset); 4/4 cloth skipped | `exact=126, chain=0, fingers=40, jaw=1 (H[104]<-L[63]), eyeFix=0`; `cloth=4 surf` (hood/shorts) |
| `c002 -> c102` | Yuna | `60 -> 100` | `64 -> 103` | Wrist `17` won as head (`jaw=0`); Pass 2 stole thumbs `H[43,88]` (`dot=-1.0`, no offset -> backward thumbs); sleeves/obi cloth skipped | `exact=127, chain=2, fingers=40, jaw=1 (H[103]<-L[64]), eyeFix=0`; `cloth=11 surf` (sleeves/obi/earring/skirt; 4 unmatched fall back to `HighDetailClothDrape`) |
| `c003 -> c103` | Auron | `44 -> 45` | `46 -> 49` | Legacy dummy `H[47]` (`sk=0`) stole `L[46]` (`jaw=0`); tucked wrist `H[168]` (`x=0.18`) & palm hubs `56/104`; Pass 3 stole `H[190,192]` | `exact=148, chain=3, fingers=40, jaw=1 (H[49]<-L[46]), eyeFix=0`; `cloth=5 surf` (coat/straps) |
| `c004 -> c104` | Kimahri | `10 -> 10` | `18 -> 25` | Legacy dummy `H[18]` stole `L[18]` (`jaw=0`); low wrists `28/55` had 11 desc > 10 (`fingers=0`) + Pass 2 stole thumbs `H[90,136]`; **eyeball yaw `45/49` rolled 129.3° around X in GLB bind pose** | `exact=103, chain=0, fingers=40, jaw=1 (H[25]<-L[18]), eyeFix=2 (45,49)`; `cloth=14 surf` (mane/braids) |
| `c005 -> c105` | Wakka | `38 -> 42` | `40 -> 45` | Pass 2 stole thumbs `H[120,167]` (`dot=-1.0`, no offset); **`c005` hair `p3/p4` is PS2 cloth while `c105` hair `p1/p5/p8` is rigid (no cloth/bones)** | `exact=117, chain=0, fingers=40, jaw=1 (H[45]<-L[40]), eyeFix=0`; `cloth=2 surf + 3 disp` (live hair displacement onto `p1/p5/p8`) |
| `c006 -> c106` | Lulu | `134 -> 175` | `136 -> 212` | Wrist `90` won as head + legacy `H[177]` stole `L[136]` (`jaw=0`); Pass 3 stole 10 fingers; **braids are 100% PS2 cloth (braid bones `138..169` have 0/32 animated clips)** so braids stuck out horizontally | `exact=130, chain=8, fingers=40, jaw=1 (H[212]<-L[136]), eyeFix=0`; `cloth=7 surf` (all 4 braids `p6..p9` + dress/fur) `+ 1 disp` (front hair bangs) |
| `c007 -> c107` | Rikku | `72 -> 117` | `86 -> 160` | Wrist `15` won as head and mapped finger `H[26]<-L[17]` as jaw; Pass 2 stole thumbs `H[46,98]`; scarf/braids cloth skipped | `exact=155, chain=0, fingers=40, jaw=1 (H[160]<-L[86]), eyeFix=0` (`txAn` blink); `cloth=10 surf` (scarf/braids) |
| `c008 -> c108` | Seymour | `85 -> 86` | `91 -> 99` | Pass 3 mapped legacy dummy `H[92]<-L[91]` (`jaw=0`); Pass 3 stole thumbs `H[154,220]`; `Angle(L85, H86) = 10.55°` head tilt; sleeves/robe cloth skipped | `exact=129, chain=11, fingers=40, jaw=1 (H[99]<-L[91]), eyeFix=0` (0.00° jaw rest error via head-local offset); `cloth=5 surf` (sleeves/robe/collar) |

## 2. Each report's root cause and fix

1. **`klyt11` — Lulu mouth closed; `klyt03` — Yuna mouth closed; `swin02` — Tidus mouth closed; `lchb03` — Seymour mouth closed:**
   - **Cause:** `FindHeadHigh` had no midline/faceRoot guard so lateral wrists won on Tidus/Yuna/Lulu/Rikku (`jaw=0`, or Rikku mapped a finger as jaw), while legacy dummy jaw bones outside `faceRoot` stole the low jaw on Auron/Kimahri/Lulu/Seymour. Additionally, `TryMapJaw` computed offsets in world bind space rather than head-local space, leaving a `10.55°` rest error on Seymour (`Angle(L85, H86) = 10.55°`).
   - **Fix (`ModelRetarget.cs`):** `FindHeadHigh` requires a non-root midline (`|x| < 0.6`) bone owning a `faceRoot` child (`>= 20` unmatched skinned descendants); `TryMapJaw` pairs `faceRoot`'s midline jaw (`>= 2` skinned lip/chin descendants) to the low leaf jaw, releases any legacy dummy outside `faceRoot`, and computes `HighOffsets` in head-local space (`lowHead^-1 * lowJaw` vs `highHead^-1 * highJaw`). Result: **8/8 exact jaw mappings** with 0.00° rest error.
2. **`klyt11` — Lulu's hair sticks out horizontally; `klyt03` — Yuna's sleeves stick out; `lchb13` — Wakka's hair doesn't move on `c105`:**
   - **Cause:** `ClothView` skipped swapped `c00x -> c10x` actors completely because `c00x` and `c10x` cloth submeshes have different vertex counts and piece IDs. Lulu's braids (`c006 p4/11/12/13 -> c106 p6..p9`) are 100% PS2 cloth (their braid bones never animate), and Wakka's hair (`c005 p3/p4`) is PS2 cloth on `c005` but rigid head-skinned geometry (`p1/p5/p8`) on `c105`.
   - **Fix (`HighDetailClothRetarget.cs`, `ClothView.cs`, `ClassicLibrary.cs`, `ClassicSurface.hlsl`, `StateView3D.cs`):**
     - **Direct barycentric cloth-to-cloth transfer:** matches `c10x` cloth submeshes to `c00x` cloth surfaces in field space `(x, -y, z)` with clamped normal offset `H` and evaluates live PS2 cloth triangles per update into `ClothView`'s existing float atlas (drives Lulu's 4 braids, Yuna's sleeves/obi/earring/skirt, Kimahri's mane/braids, Rikku's scarf/braids, Seymour's sleeves/robe, Auron's coat/straps, Tidus's hood/shorts).
     - **Single-bone cloth displacement transfer:** groups unclaimed `c00x` cloth segments dominated (`>= 60%`) by a matched bone (Wakka `c005 p3/p4` hair on head `38->42`, Lulu `c006` front bangs) and binds overlapping rigid `c10x` submeshes (`c105 p1/p5/p8`) via `TEXCOORD_2 = (slot, mask)` and `_ClothBase.z > 0.5` world-space displacement mode in `ClassicSurface.hlsl`, synced to `StateView3D.GameBone` with zero phase slip and `<= 2.0` clamp.
3. **`klyt11` — Kimahri's eyes look weird:**
   - **Cause:** Kimahri `c104` eyeball yaw bones (`45, 49`) are exported rolled `129.3°` around X in GLB bind pose (`rot = [0.639, 0.303, -0.639, 0.303]` instead of `Inverse(eyePitch) = [0, +0.707, 0, +0.707]`), rolling pupils into the skull when not driven by a native `c104` clip.
   - **Fix (`ModelRetarget.cs`, `StateView3D.cs`):** `TryRepairEyeballRest` detects the FFX eyeball gimbal pattern (`faceRoot -> eyeYaw -> eyePitch (0 trans, ~90° Y) -> skinned eyeball`); when `Angle(eyeYaw, Inverse(eyePitch)) > 10°`, records `RestRotationOverrides[a] = MirrorX(Inverse(eyePitch))`, which `BoneDriver` applies to unmatched rest transforms. Repairs Kimahri `45, 49` with 0 false positives across all other 7 models.
4. **`klyt11` — Kimahri's fingers look bad; `klyt03` — Yuna's hand pose wrong (and thumbs/fingers across all 8 models):**
   - **Cause:** Pass 2 (`chain`) had no orientation guard and stole `90–180°`-flipped thumbs/fingers without rest offsets (causing Yuna's splayed backward thumbs in `klyt03`); Pass 3 (`close`) stole fingers across wrists; `TryMapFingers` skipped Kimahri's wrists (`lowDesc=11 > 10` due to 5 skinned grip bones) and Auron's tucked midline wrist (`x=0.18`).
   - **Fix (`ModelRetarget.cs`):** Pass 2 requires `rotDot >= 0.95f`; removed Pass 3 (`close`); `TryMapFingers` excludes the head subtree, detects wrists by `12..28` unmatched skinned descendants + `>= 4` finger-chain roots, filters out matched skinned grip bones and palm hubs (`>= 3` skinned kids), pairs finger chains coherently, and maps phalanxes monotonically with wrist-local rest offsets. Result: **16/16 wrists, 40/40 fingers** on every model.
5. **`lchb03` — Diagonal pattern over Seymour's high-detail face:**
   - **Cause:** Classic directional shadow-map self-shadow acne across curved high-detail faces under B114's tight URP caster biases (`0.14 / 0.14`, chosen for ground shadows) combined with `FfxuKeyShadow(i.world)` sampling raw world position with no receiver normal bias or grazing-angle fade under half-Lambert character lighting.
   - **Fix (`Look/Shadows/Shadows.hlsl`, `Shaders/ClassicSurface.hlsl`):** Updated `FfxuKeyShadow(float3 world, float3 normal)` (character shadow receiving only; `FfxuMapShadow` / ground shadows untouched) to add receiver-side slope-scaled normal offset (`0.28 + 0.55 * slope` along `n` + `0.15` toward light) and grazing fade (`smoothstep(0.05, 0.35, ndl)`).

## 3. What could not be fixed / limitations
- 4 secondary cloth submeshes on Yuna (`c102`) have no matching `c002` cloth primitive; they keep `HighDetailClothDrape` static downward rest pose as a clean fallback.
- Swapped `c00x -> c10x` actors receive speech (jaw), blinks (`ProceduralBlink`), body/finger poses, and live cloth/hair from `c00x`, but do not invent subtle non-jaw expressions (brows/sneers/smirks) that only exist in native `c10x` cutscene clips; those belong to lane 6 (`anim-b90-onto-layer`).

## 4. Pictures and 60 fps clips (under `.scratch/hd-faces/`, untracked)
- **Before (baseline `7cea49cb` + owner report screenshots under `/data/projects/ffx-unity/.scratch/owner-2026-12-08/reports/`):**
  - `.scratch/hd-faces/before/before_klyt11_cut.png`, `.scratch/hd-faces/before/before_klyt11_fld.png`
  - Owner reports: `1738_klyt11`, `1739_klyt11`, `1740_klyt11`, `1741_klyt11`, `1814_klyt03`, `1845_swin02`, `1904_lchb03`, `1905_lchb03`, `1906_lchb13`
- **After stills (windowed `x-left`, `91c4533c`, High-detail On, Remastered):**
  - `klyt11` (Lulu mouth closed vs open + hanging braids + Kimahri/Wakka): `.scratch/hd-faces/final_stills/klyt11_closed_lulu.png`, `.scratch/hd-faces/final_stills/klyt11_open_lulu.png`
  - `klyt03` (Yuna mouth closed vs open + natural hands/thumbs + draped live sleeves): `.scratch/hd-faces/final_stills/klyt03_closed_yuna.png`, `.scratch/hd-faces/final_stills/klyt03_open_yuna.png`
  - `swin02` (Tidus mouth closed vs open + natural hand): `.scratch/hd-faces/final_stills/swin02_closed_tidus.png`, `.scratch/hd-faces/final_stills/swin02_open_tidus.png`
  - `lchb03` (Seymour mouth closed vs open + zero face shadow-acne stripes): `.scratch/hd-faces/final_stills/lchb03_closed_seymour.png`, `.scratch/hd-faces/final_stills/lchb03_open_seymour.png`
  - `lchb13` (Wakka speaking + hair moving on `c105`): `.scratch/hd-faces/final_stills/lchb13_open_wakka.png`, `.scratch/hd-faces/final_stills/lchb13_end.png`
  - Close-ups (`--selftest-model-detail`): `.scratch/hd-faces/closeups/after-c004-face.png` (Kimahri centered forward eyes), `.scratch/hd-faces/closeups/after-c004-hand-l.png` (Kimahri fingers), `.scratch/hd-faces/closeups/after-c006-face.png` & `after-c006-body.png` (Lulu braids/bangs), `.scratch/hd-faces/closeups/after-c005-face.png` & `after-c005-hand-l.png` (Wakka hair/hand), `.scratch/hd-faces/closeups/after-c001-hand-l.png` (Tidus hand).
- **After 60 fps clips:**
  - `.scratch/hd-faces/clips/klyt11_after_60fps.mp4`
  - `.scratch/hd-faces/clips/klyt03_after_60fps.mp4`
  - `.scratch/hd-faces/clips/swin02_after_60fps.mp4`
  - `.scratch/hd-faces/clips/lchb03_after_60fps.mp4`
  - `.scratch/hd-faces/clips/lchb13_after_60fps.mp4`

## 5. Cost (High-detail On, Remastered, Besaid 1920x1080, `x-left --exclusive`)
Command: `--bench=besaid --bench-seconds=10 --high-detail-field-models=on --smooth-hands=on --mute -screen-fullscreen 1`

- **Before (`7cea49cb`):**
  - `233.0 fps`, `work 3.92 / 5.15 / 5.71 ms`, `render 1.20 / 1.59 / 1.73 ms`, `gpu 3.07 / 4.40 / 5.29 ms` (mean / p95 / p99), `551 draws`, `0.7 KB GC/frame`.
  - `GPU during the run: others 0.1% on average, 0.6% at most (21:41:31 gnome-shell:0.6), over 9 samples; GPU busy 52% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 35% at most`
- **After (`41343cc3`):**
  - `225.4 fps`, `work 4.05 / 5.54 / 6.15 ms`, `render 1.23 / 1.60 / 1.75 ms`, `gpu 3.17 / 4.83 / 5.47 ms` (mean / p95 / p99), `552 draws`, `0.7 KB GC/frame`.
  - `GPU during the run: others 0.1% on average, 0.7% at most (23:13:20 gnome-shell:0.7), over 9 samples; GPU busy 50% on average; shader clock 800-2015 MHz, memory clock 100-875 MHz; box CPU busy 25% on average, 31% at most`
- **Delta:** `+0.13 ms` main work mean, `+0.03 ms` render mean, `+0.10 ms` GPU mean, `+1` draw call (Wakka hair cloth displacement), `+0.0 KB` GC/frame.

## 6. Files changed
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/ModelDetail/ModelRetarget.cs` — midline+`faceRoot` head/jaw detection, legacy dummy jaw release, head-local jaw rest offset, Pass 2 orientation guard, removal of Pass 3, coherent 40-finger wrist matching (Kimahri grip filter, Auron tucked wrist/palm hub), Kimahri rolled-eyeball gimbal rest repair, `MirrorX(Quaternion)`, deterministic child ordering.
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/ModelDetail/HighDetailClothRetarget.cs` (+ `.meta`) — barycentric cloth-to-cloth surface transfer and single-bone cloth displacement transfer (`ApplyDisplacementUvs`, `ClosestPointOnTriangle`, `EvalTriangle`).
- `unity/FFXUnity/Assets/FFXU/Runtime/Effects/ClothView.cs` — live swapped-actor cloth/hair tick (`TickSwappedActor`, `UploadDisplacementGroup`, `BindDisplacement`).
- `unity/FFXUnity/Assets/FFXU/Runtime/ClassicLibrary.cs` — carry GLB mesh/primitive indices on `Part`, attach `ClothRetargetMap` on `Instance`, bind displacement UVs on swapped meshes.
- `unity/FFXUnity/Assets/FFXU/Runtime/StateView3D.cs` — apply `RestRotationOverrides` in `BoneDriver`, build/pass `ClothRetargetMap` on swapped actors, expose diagnostic helpers for `--selftest-hd-faces`.
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/Shadows/Shadows.hlsl` & `unity/FFXUnity/Assets/FFXU/Runtime/Shaders/ClassicSurface.hlsl` — `_ClothBase.z > 0.5` world-space cloth displacement mode; receiver-side slope-scaled normal offset + grazing fade in `FfxuKeyShadow(world, normal)` to eliminate face shadow acne without touching ground shadows.
- `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/HdFacesSelfTest.cs` (+ `.meta`) — live `--selftest-hd-faces` jaw correlation, cloth/hair transfer check, and 60 fps clip/still recorder.
- `unity/FFXUnity/Assets/FFXU/Tests/EditMode/ModelDetailTests.cs` — EditMode tests for `MirrorX(Quaternion)`, wrist-vs-head/legacy-jaw release, Seymour 10.55° head-tilt jaw offset, rolled-eyeball gimbal repair, coherent finger chains (flipped thumbs, tucked wrist, Kimahri grip bones), and barycentric cloth projection/eval.
- `unity/FFXUnity/Assets/FFXU/Runtime/Look/ModelDetail/README.md` — updated documentation for B158 and `--selftest-hd-faces`.
- **Lua changes:** None (0 Lua files modified; pure C#/HLSL fix).

## 7. Tests and verification
- `tools/unity.sh check` (post-merge `ef9f44d9`): **PASS** (`FFXU compile ok`).
- `tools/unity.sh test EditMode "ModelDetail|ModelRetarget|ProceduralBlink|RetargetTests"` (post-merge `ef9f44d9`): **PASS**.
- Full EditMode suite (`tools/unity.sh test EditMode`, post-merge `91c4533c`, since `StateView3D.cs` changed): **PASS** (0 failures).
- Live `--selftest-hd-faces` on `x-left` (High-detail On, Remastered, `91c4533c`):
  - `klyt11` (`ffx_000`): **PASS** — Lulu `lowMax=5.11° highMax=5.11° r=0.912 cloth=7surf+1disp`; Wakka `r=0.955 cloth=2surf+3disp`; Kimahri `cloth=14surf eyeFix=2`.
  - `klyt03` (`ffx_099`): **PASS** — Yuna `lowMax=6.85° highMax=6.75° r=0.963 cloth=11surf`; Tidus `lowMax=6.80° highMax=6.80° r=0.968 cloth=4surf`.
  - `swin02` (`ffx_119`): **PASS** — Tidus `lowMax=5.50° highMax=5.50° r=0.980 cloth=4surf`.
  - `lchb03` (`ffx_129`): **PASS** — Seymour `lowMax=6.91° highMax=6.81° r=0.920 cloth=5surf`.
  - `lchb13` (`ffx_131`): **PASS** — Wakka `lowMax=6.59° highMax=6.59° r=0.983 cloth=2surf+3disp`.
- Classic / High-detail Off untouched (`tools/xleft.sh --host x-left sweep 7 15 27`, `91c4533c`): **3/3 PASS** (`7: mean=9.314, 15: mean=6.896, 27: mean=6.667`; 3 exact map/update matches).
- `python3 -I tools/check-privacy.py`: **clean**.
- Remote run folders cleaned on both `x-left` and `x-boss` (`clean --all`).

## 8. Notes for lane 6 (`anim-b90-onto-layer`)
- Every `c10x` model nests its active facial rig + jaw (option point `13`) under a `faceRoot` bone beneath `Head`. Four models (`c103`, `c104`, `c106`, `c108`) ALSO keep legacy dummy jaw copies directly under `Head` that must stay unmapped/released.
- `c108` (Seymour) has a `10.55°` bind-pose rotation difference between `c008` Head (`85`) and `c108` Head (`86`); any retargeting layer mapping `c008 -> c108` jaw must compute jaw offsets in head-local space rather than world bind space.
- `c104` (Kimahri) eyeball yaw bones (`45`, `49`) are exported rolled `129.3°` around X in bind pose; any animation layer that does not drive eye tracks on `c104` must apply the neutral `Inverse(eyePitch)` rest override (`RestRotationOverrides`) so pupils face forward.
- `c006 -> c106` braids (`p6..p9`), `c002 -> c102` sleeves/obi/earring, and `c005 -> c105` hair (`p1/p5/p8`) are driven by PS2 cloth simulation, not bone tracks (`c106` braid bones `138..169` have 0/32 animated clips; `c105` hair has no hair bones). Keep `HighDetailClothRetarget` + `ClothView.TickSwappedActor` active whenever a `c10x` model stands in for a `c00x` actor.

## 9. Owner check text
- **B158 (`hd-faces`):** With **Settings › Graphics › High-detail field models** On in Remastered:
  - Load `klyt11` (`ffx_000` / `ffx_001`): walk up to trigger the Kilika temple cutscene — Lulu's mouth now moves in sync with speech, her braids hang down and sway naturally, Kimahri's eyes face forward normally, and his fingers bend coherently.
  - Load `klyt03` (`ffx_099`): Yuna and Tidus both lipsync, Yuna's thumbs/hands sit naturally, and her sleeves/obi drape and move with live cloth.
  - Load `swin02` (`ffx_119`): walk to the stern deck cutscene — Tidus lipsyncs naturally.
  - Load `lchb03` (`ffx_129`): walk down Luca Dock 3 to Seymour's speech — Seymour lipsyncs and the diagonal striping across his close-up face is gone.
  - Load `lchb13` (`ffx_131`): Wakka's hair moves with his head motion on `c105` as on `c005`.

## 10. Leftover files under `.scratch/hd-faces/` (untracked, kept for review)
- `.scratch/hd-faces/before/` (`before_klyt11_cut.png`, `before_klyt11_fld.png`)
- `.scratch/hd-faces/final_stills/` (12 PNGs: closed/open speech stills across `klyt11`, `klyt03`, `swin02`, `lchb03`, `lchb13`)
- `.scratch/hd-faces/closeups/` (16 PNGs: face/body/hand close-ups for `c001`, `c004`, `c005`, `c006`)
- `.scratch/hd-faces/clips/` (5 60 fps MP4 clips: `klyt11`, `klyt03`, `swin02`, `lchb03`, `lchb13`)
- `.scratch/hd-faces/BRIEF.md`, `.scratch/hd-faces/PROMPT.md`, `.scratch/hd-faces/CONTINUE.md`
