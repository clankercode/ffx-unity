ready a1764402

# B176 `anim-b90-onto-layer` Report (Animation Layer Lane 6)

High-detail field models (`c101`–`c108`, replacing `c001`–`c008`) now move through the animation layer: `ModelRetarget` produces a validated `RigMap` (`source="model-retarget"`), `RetargetRig.BuildFromMatch` builds the retarget table for `PoseBatch` / `RetargetJob`, swapped actors use lane 5's drawn-moment blending (`×1`–`×4`, `60`–`144` fps) and `RigMappedView` sockets (§4.5), detached unmapped helpers follow their nearest mapped bone unless cloth drives them, and the old pairwise `RetargetOffset` path in `ComputeLocalsJob` / `BoneDriver` is removed.

`ffxu-dev` is merged through `13bc9804` (including B174 backfaces, B170 `minigames-1x`, and B173 `anim-readers-2`).

---

## 1. What moved (before vs. after, `file:line`)

| Area | Before (`b7cffa8e`) | After (`a1764402`) |
|---|---|---|
| **RigMap construction** | `RigMap` could only be constructed from `.rig.json` via `RigMap.Parse`. | `unity/FFXUnity/Assets/FFXU/Runtime/Animation/RigMap.cs:125-207`: added `RigMap.Create(...)` sharing `CheckTables(out error)` with `RigMap.Parse`. |
| **Matcher → RigMap source** | `ModelRetarget.BuildMap` produced only a pairwise `SkeletonRetargetMap` (`c00x → c10x`). | `unity/FFXUnity/Assets/FFXU/Runtime/Look/ModelDetail/ModelRetarget.cs:32-33,263-264,279-445`: stores `HighBoneCount` and `HighBindPoses`; `ModelRetarget.BuildRigMap(map, gameMap, importedHighMap, out error)` emits a validated `RigKind.Person` `RigMap` (`source="model-retarget"`), preserving midline `Head`, `faceRoot` `Jaw`, sockets, and chains (`Eyelid.*`, `Tail`, `Hair.*`, `Cloth.*`). |
| **Retarget table & unmapped helpers** | `RetargetRig.Build` only supported canonical `RigMap↔RigMap` replacements; unmapped detached helpers stayed at rest origin. `IdentityOf` checked `HasRetargetOffset`. | `unity/FFXUnity/Assets/FFXU/Runtime/Animation/RetargetRig.cs:41-44,81-85,321-451`: added `FollowBone`/`FollowPosOffset`/`FollowRotOffset`, `ShrinkHidden`, `HelperFollowers`/`HasFollowers`, `RetargetRig.BuildFromMatch(...)` (Pass 1/2 exact & chain use identity offset + `PositionFromGame`/`ScaleFromGame`; Pass 3 jaw & Pass 4 fingers use B158 head-local/wrist-local `Offset` with `PositionFromGame=0` so Seymour `c108`'s 10.55° bind tilt and 40 finger phalanxes hold exact rest hinges; legacy dummy jaws on `c103/c104/c106/c108` stay unmapped/released), and `BindUnmappedHelpers(...)` (shared by `Build` and `BuildFromMatch`, skipping cloth-driven bones). |
| **RetargetJob follower pass** | `RetargetJob.Execute` only posed mapped bones and their mapped-ancestor subtrees. | `unity/FFXUnity/Assets/FFXU/Runtime/Animation/RetargetJob.cs:108,198-235`: added `HasFollowers` flag on `RetargetTask` and a post-loop follower pass updating `Global*`/`Output` for detached unmapped helpers (zero cost when `HasFollowers == 0`), sequenced ahead of B173's `OverrideOffset` pass. |
| **Removed pairwise `RetargetOffset` path** | `NativeBoneDesc` carried `RetargetOffset` + `HasRetargetOffset`; `ComputeLocalsJob` applied pairwise offsets per bone; `BoneDriver.Locals` / `BoneDriver.Play` wrote `RetargetOffset`. | `unity/FFXUnity/Assets/FFXU/Runtime/PoseJobs.cs:112,540,601,664-720` & `unity/FFXUnity/Assets/FFXU/Runtime/StateView3D.cs:2449-2525`: removed `RetargetOffset` and `HasRetargetOffset` from `NativeBoneDesc`, `ComputeLocalsJob`, and `BoneDriver`. `PoseBatch.RunRetarget` passes `ShrinkHidden = rig.ShrinkHidden` and `HasFollowers = rig.HasFollowers`. Zero references to `RetargetOffset` remain in `Runtime/`. |
| **Actor attach, sockets, cloth & raw-bone lookup** | Swapped `c00x→c10x` actors wrote `BoneDriver.RetargetOffset` and ran on `ComputeLocalsJob`; `_socketProps` only ran for `mappedSeam || standIns`. | `unity/FFXUnity/Assets/FFXU/Runtime/StateView3D.cs:671-735,1796,1810,2449,2521,3119-3130`: `Attach` builds `ModelRetarget.BuildRigMap` → `RetargetRig.BuildFromMatch` → `RetargetState` (`RetargetAlways = true`) + `RigMappedView`, excludes cloth-driven elements via `CollectClothBoneElements`, keeps `HighDetailClothRetarget` + `ClothView.TickSwappedActor` and `RestRotationOverrides` (`c104` eye fix) intact, enables `_socketProps` when `HighDetailFieldEnabled`, and exposes `BoneDriver.RawElements` for fast `ActorRawBoneTransform`. |
| **HdFacesSelfTest undrawn guard** | `HdFacesSelfTest.SampleActors` sampled off-camera unposed actors (`a.Drawn == false`) against live game bones, causing a false failure in `swin02`. | `unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/HdFacesSelfTest.cs:324-328`: skips `!a.Drawn` and inactive `JawTransform`. |
| **Tests & docs** | 2 census tests; no `RigMap` / `BuildFromMatch` / unmapped-helper tests. | `unity/FFXUnity/Assets/FFXU/Tests/EditMode/ModelDetailCensusTests.cs` (+`EverySwappedPairProducesAValidRigMap`), `unity/FFXUnity/Assets/FFXU/Tests/EditMode/ModelDetailTests.cs` (+3 tests covering `BuildRigMap`, Seymour 10.55° tilt jaw + Kimahri eye fix + dummy jaw release + 144 fps drawn-moment blend, and unmapped helper follow vs. cloth exclusion), `unity/FFXUnity/Assets/FFXU/Runtime/Look/ModelDetail/README.md`. |

---

## 2. Census (all 8 pairs, before vs. after)

Run via `FFXU_HD_CENSUS_DIR=<temp-chr-cache> tools/unity.sh test EditMode ModelDetailCensusTests` (temporary cache deleted before commit).

- **Before (`b7cffa8e`):** 2/2 PASS (`EverySwappedPairMapsJawHeadFingersAndEyes`, `EverySwappedPairClothTransferStaysInsideItsLowSegment`).
- **After (`a1764402`):** 3/3 PASS (+ `EverySwappedPairProducesAValidRigMap`). Every match count, jaw/head bind, finger count, Kimahri eye rest fix, and cloth segment count is **identical** to B158, and all 8 pairs produce valid `RigKind.Person` `RigMap`s both with imported `c10x.rig.json` and matcher-only.

| Pair | Exact | Chain | Fingers | Jaw (`H<-L`) | Head (`H<-L`) | Eye Fix | Unmatched Skinned | Cloth (`surf+disp`) | `RigMap` (with `.rig.json` / matcher-only) | Sockets / Chains |
|---|---:|---:|---:|---|---|---:|---:|---|---|---|
| `c001→c101` (Tidus) | 126 | 0 | 40 | `1 (H[104]<-L[63])` | `H[101]<-L[61]` | 0 | 35 | `4+0` | `24 / 22` | `14 / 3` |
| `c002→c102` (Yuna) | 127 | 2 | 40 | `1 (H[103]<-L[64])` | `H[100]<-L[60]` | 0 | 35 | `11+0` | `24 / 22` | `14 / 4` |
| `c003→c103` (Auron) | 148 | 3 | 40 | `1 (H[49]<-L[46])` | `H[45]<-L[44]` | 0 | 35 | `5+0` | `23 / 22` | `14 / 2` |
| `c004→c104` (Kimahri) | 103 | 0 | 40 | `1 (H[25]<-L[18])` | `H[10]<-L[10]` | **2** | 33 | `14+0` | `24 / 22` | `14 / 5` |
| `c005→c105` (Wakka) | 117 | 0 | 40 | `1 (H[45]<-L[40])` | `H[42]<-L[38]` | 0 | 29 | `2+3` | `24 / 22` | `14 / 3` |
| `c006→c106` (Lulu) | 130 | 8 | 40 | `1 (H[212]<-L[136])` | `H[175]<-L[134]` | 0 | 32 | `7+1` | `24 / 22` | `14 / 8` |
| `c007→c107` (Rikku) | 155 | 0 | 40 | `1 (H[160]<-L[86])` | `H[117]<-L[72]` | 0 | 32 | `10+1` | `24 / 22` | `14 / 4` |
| `c008→c108` (Seymour) | 129 | 11 | 40 | `1 (H[99]<-L[91])` | `H[86]<-L[85]` | 0 | 33 | `5+0` | `24 / 22` | `14 / 8` |

---

## 3. Live faces, cloth, hair & 60 fps clips (developer saves only, setting On)

Per `LEAD-NOTE-1.md`, `lchb03` is unreachable from developer saves; Seymour (`c008→c108`) was verified live speaking in `guad0601` (`--devsave=50 --hd-faces-warp=217,0 --hd-faces-tap=2.2 --hd-faces-seconds=65`), where all 8 party models swap simultaneously (77 global cloth segments, 0 failures).

| Character | Room / Dev Save | Before (`b7cffa8e`) | After (`lane/anim-b90-onto-layer`) | Cloth / Hair / Eyes |
|---|---|---|---|---|
| **Lulu (`c006→c106`)** | `klyt11` (`--devsave=17 --hd-faces-warp=45,0 --hd-faces-entry-keys=up:3`) | `lowMax=6.11° highMax=6.11° r=0.984` | **`lowMax=6.01° highMax=5.61° r=0.954`** (PASS) | `7surf+1disp` (braids hanging cleanly) |
| **Tidus (`c001→c101`)** | `swin02` (`--devsave=20 --hd-faces-warp=94,0 --hd-faces-entry-keys=down:3`) | `lowMax=5.90° highMax=0.28° r=0.021` (off-camera sampling bug in test) | **`lowMax=5.30° highMax=5.13° r=0.940`** (PASS; also `guad0601` at `a1764402`: `5.80°/5.70° r=0.970`) | `4surf+0disp` (fist/hand poses natural) |
| **Seymour (`c008→c108`)** | `guad0601` (`--devsave=50 --hd-faces-warp=217,0`) | `lchb03` unreachable; `guad0600` had 7 actors | **`lowMax=6.91° highMax=6.90° r=0.973`** (`a1764402`; also `6.91°/6.46° r=0.977` at `27ea3e3b`, 10.55° head tilt preserved) | `5surf+0disp` |
| **Yuna (`c002→c102`)** | `klyt0300` (`--devsave=16 --hd-faces-warp=78,0 --hd-faces-entry-keys=up:3`), `guad0601` (`--devsave=50 --hd-faces-warp=217,0`) | `klyt03`: `lowMax=0.00° highMax=0.00°`, `cloth=11surf+0disp` | **`lowMax=0.00° highMax=0.00°` across 1062 (`klyt0300`) & 596 (`guad0601`) live samples** (`a1764402`, PASS; Yuna had no spoken lines during the developer-save windows; jaw bind `H[103]<-L[64]` + `RigMap` verified by 8-pair census and `RetargetJob` unit tests) | `11surf+0disp` (sleeves verified live in `klyt03` & `guad0601`) |
| **Wakka (`c005→c105`)** | `klyt11`, `klyt0300`, `lchb13` (`--devsave=28`) | `klyt11`: `6.49°/5.59° r=0.943`; `lchb13`: `2surf+3disp` | **`klyt11`: `6.39°/5.70° r=0.977`**; `klyt0300`: `6.29°/6.36° r=0.958` (`a1764402`); `lchb13`: `2surf+3disp` (537 samples, PASS) | `2surf+3disp` (hair verified in `lchb13` & `klyt11`) |
| **Auron (`c003→c103`)** | `guad0601` (`--devsave=50 --hd-faces-warp=217,0`) | — | **`lowMax=5.71° highMax=5.71° r=0.973`** (`a1764402`, PASS) | `5surf+0disp` |
| **Rikku (`c007→c107`)** | `guad0601` (`--devsave=50 --hd-faces-warp=217,0`) | — | **`lowMax=6.60° highMax=6.58° r=0.985`** (`a1764402`, PASS) | `10surf+1disp` |
| **Kimahri (`c004→c104`)** | `klyt11`, `swin02`, `guad0601` | `cloth=14surf+0disp eyeFix=2` | **`cloth=14surf+0disp eyeFix=2`** (PASS) | `14surf+0disp`, `eyeFix=2` |

Note on `klyt11` at `×4` (`after/klyt11_x4.log`): peak jaw amplitudes match (`Wakka 3.59° vs 3.56°`, `Lulu 5.11° vs 4.48°`); `HdFacesSelfTest`'s per-frame Pearson `r` drops to `0.662` / `0.530` only because `HdFacesSelfTest` compares unblended `snap.Current` (`t=1.0`) low jaw against `RetargetJob`'s drawn-moment blended (`t=Alpha`) high jaw, introducing a ~0.5-update phase shift across 1–2 update syllables. Drawn-moment smoothness at `×4` is directly verified in §4 (`worstExcess=0.000deg`).

### Pictures & 60 fps clips (kept under `.scratch/anim-b90-onto-layer/`, never in git)
- **Before stills (`b7cffa8e`):**
  - `.scratch/anim-b90-onto-layer/before/stills/klyt11_talk/{open_c006,closed_c006,open_c005,hero}.png`
  - `.scratch/anim-b90-onto-layer/before/stills/klyt03_talk/{closed_c002,open_c005,hero}.png`
  - `.scratch/anim-b90-onto-layer/before/stills/swin02_talk/{open_c001,closed_c001,hero}.png`
  - `.scratch/anim-b90-onto-layer/before/stills/lchb13_talk/{closed_c005,hero}.png`
  - `.scratch/anim-b90-onto-layer/before/stills/guad06_seymour/{closed_c001..c007,hero}.png`
- **After stills (`lane/anim-b90-onto-layer`):**
  - Lulu (`klyt11`, braids + open mouth): `.scratch/anim-b90-onto-layer/after/stills/klyt11_x1/{open_c006,closed_c006,open_c005,hero}.png`
  - Tidus (`swin02`, open mouth + hands): `.scratch/anim-b90-onto-layer/after/stills/swin02/{open_c001,closed_c001,hero}.png`
  - Seymour + Auron + Tidus + Rikku + full 8-actor party (`guad0601`): `.scratch/anim-b90-onto-layer/after/seymour/guad0601_speech_stills/{open_c008,closed_c008,open_c003,open_c001,open_c007,closed_c002,hero}.png`
  - Wakka hair (`lchb13`, `devsave=28`): `.scratch/anim-b90-onto-layer/after/yuna/lchb13_ds28_stills/{closed_c005,hero}.png`
  - Yuna sleeves (`klyt03`): `.scratch/anim-b90-onto-layer/after/stills/klyt03/{closed_c002,hero}.png`
- **After 60 fps clips (`klyt11`, ×1 and ×4, encoded H.264 60 fps):**
  - `.scratch/anim-b90-onto-layer/after/clips/klyt11_x1_60fps.mp4` (195 frames, 60 fps, ×1)
  - `.scratch/anim-b90-onto-layer/after/clips/klyt11_x4_60fps.mp4` (175 frames, 60 fps, ×4)

---

## 4. Smoothness (`--selftest-game-frames`, setting On)

Command: `--selftest-game-frames=gf_c10x --devsave=7 --high-detail-field-models=on --frames-speeds=1,4 --frames-fps=60,144 --frames-seconds=4 --frames-forward=3500` on `x-left --headless` (log: `.scratch/xleft/20261209-161051-3533929.log`). **PASS — 0 repeats, 0 backwards, 0 jumps, 0 unblended snaps, 0.000° worst excess across all 4 combos.**

| Speed / FPS | Actors | Moving | Repeats | Alpha Clamped | Backwards | Jumps | Cuts | Hokan Blends | Unblended Snaps | Worst Excess | Max Step |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| `×1 / 60 fps` | 231 | 216 | **0** | 11 | **0** | **0** | 1 | 4 | **0** | **0.000°** | 44.08° (game=44.08°) |
| `×1 / 144 fps` | 572 | 571 | **0** | 0 | **0** | **0** | 0 | 4 | **0** | **0.000°** | 10.71° (game=10.71°) |
| `×4 / 60 fps` | 241 | 236 | **0** | 4 | **0** | **0** | 0 | 2 | **0** | **0.000°** | 46.55° (game=46.55°) |
| `×4 / 144 fps` | 576 | 574 | **0** | 1 | **0** | **0** | 0 | 2 | **0** | **0.000°** | 28.08° (game=28.08°) |

---

## 5. Cost (`x-left --exclusive`, Besaid 10 s, 1920×1080 Remastered, Vulkan, RX 5700 XT)

All four runs ran exclusive on `x-left` with quiet background GPU (`others 0.1% avg / 0.7% max`, box CPU `24–26% avg`, memory clock `100–875 MHz`).

| Run | FPS | Frame p99 | Main Work (mean/p95/p99) | Render (mean/p95/p99) | GPU (mean/p95/p99) | Draws | GC / frame | `GPU during the run:` |
|---|---:|---:|---|---|---|---|---:|---|
| **Setting Off (`b7cffa8e`)** | 235.6 | 5.97 ms | `3.87 / 5.18 / 5.80 ms` | `1.26 / 1.67 / 1.85 ms` | `3.04 / 4.14 / 5.23 ms` | 593 | 0.6 KB | `others 0.1% avg, 0.7% max, 10 samples; GPU busy 54%; shader 800-2020 MHz, mem 100-875 MHz; CPU 26%/34%` |
| **Setting On BEFORE (`b7cffa8e`)** | 226.5 | 6.24 ms | `4.01 / 5.40 / 5.93 ms` | `1.28 / 1.69 / 1.84 ms` | `3.17 / 4.37 / 5.49 ms` | 589 | 0.6 KB | `others 0.1% avg, 0.7% max, 10 samples; GPU busy 52%; shader 800-2020 MHz, mem 100-875 MHz; CPU 25%/31%` |
| **Setting On AFTER (`996c805a`)** | 220.7 | 6.25 ms | `4.10 / 5.47 / 5.96 ms` | `1.33 / 1.69 / 1.86 ms` | `3.24 / 4.61 / 5.41 ms` | 589 | 0.7 KB | `others 0.1% avg, 0.7% max, 9 samples; GPU busy 53%; shader 800-1960 MHz, mem 100-875 MHz; CPU 24%/30%` |
| **Setting On AFTER FINAL (`a1764402`, merged B173+B174)** | **222.0** | **6.37 ms** | **`4.08 / 5.51 / 6.06 ms`** | **`1.30 / 1.68 / 1.86 ms`** | **`3.23 / 4.53 / 5.47 ms`** | **590** | **0.7 KB** | `others 0.1% avg, 0.7% max, 9 samples; GPU busy 49%; shader 800-2020 MHz, mem 100-875 MHz; CPU 24%/29%` |

Delta (Setting On AFTER FINAL vs. Setting On BEFORE): **+0.07 ms mean main work, +0.02 ms render, +0.06 ms GPU, +0.1 KB GC/frame** — well within noise while gaining full drawn-moment blending (`RetargetJob`), sockets, and B173/B174.

---

## 6. Classic sweep, tests & Lua API

- **Classic sweep (`tools/xleft.sh sweep 7 15 27` at `a1764402`):** **3/3 PASS**, 3 exact map/update matches, 3/3 within 12/255:
  - `7`: PASS, matched=True, mean=9.243
  - `15`: PASS, matched=True, mean=6.897
  - `27`: PASS, matched=True, mean=6.669
- **EditMode tests (at `a1764402`, with `FFXU_HD_CENSUS_DIR` set):**
  - Filtered (`ModelDetail|ModelRetarget|Rig|Anim|Retarget|Pose|Cloth|ProceduralBlink`): **143 passed, 0 failed, 1 skipped**.
  - Full EditMode suite (`StateView3D` touched): **2389 passed, 0 failed, 11 skipped**.
- **Player build:** `tools/unity.sh build linux64` at `a1764402` succeeded (0 errors).
- **Lua API:** No Lua files or bindings were changed in this lane. Skeleton matching reads GLB bind poses once at attach time and per-frame posing runs inside Burst jobs (`RetargetJob`); the `ffxu.anim` Lua surface belongs to lane 7 (B172).

---

## 7. "Experimental?" verdict

**Recommendation: Yes — the setting can drop "(experimental)" if the owner wishes** (left unrenamed per brief). All 8 field party models (`c101`–`c108`) now run through the canonical animation layer with drawn-moment blending (`×1`–`×4`, `60`–`144` fps), sockets, jaw speech, eye rest fixes, finger phalanxes, and PS2 cloth transfer, with zero Classic regressions and ~0.07 ms delta over the previous pairwise path.

**What still differs from the game (for the owner's decision):**
1. **Battle stays on normal battle models** (per owner's direction; setting is field-only).
2. **Cutscene facial expressions beyond jaw & blink:** `c00x` field animations do not carry brow, smirk, lip-shape, or eye-gaze tracks, so `c10x` field faces animate jaw speech + `ProceduralBlink` while upper-face/lip helpers hold rest pose.
3. **4 secondary cloth submeshes on Yuna (`c102`):** have no corresponding `c002` cloth primitive and keep static `HighDetailClothDrape` rather than live PS2 cloth transfer.
4. **Outfit variants without `c10x` counterparts** (e.g., `c041` Al Bhed Rikku) stay on their original models.
5. **Render/CPU cost vs. setting Off:** +0.21 ms mean main work and +0.19 ms mean GPU at 1080p Besaid (`222.0` vs. `235.6` fps) due to higher vertex/bone counts and cloth transfer.

---

## 8. Follow-ups for lanes 9–10

1. **`HdFacesSelfTest` at `×4` speed:** compare `c10x` jaw against the drawn-moment blended low jaw (`Alpha`-interpolated between `Previous` and `Current`) rather than unblended `snap.Current` so Pearson `r` remains `>= 0.90` at `×4` without a half-update phase shift.
2. **Cloth chains & `RetargetRigView` on `c10x`:** now that B173 landed `ClothChains` and `RetargetRigView`, lane 9/10 can optionally unify `HighDetailClothRetarget`'s surface/displacement exclusions with `ClothChains` metadata and expose `c10x` bones cleanly to clip overrides (B172) and creature rigs.
3. **Creature/non-humanoid `BuildRigMap` (lane 9):** `ModelRetarget.BuildRigMap` currently emits `RigKind.Person` for `c00x→c10x`; lane 9 can reuse `RigMap.Create` + `BindUnmappedHelpers` for Aeons/creatures with `RigKind.Quadruped`/`Other`.
4. **Per-frame `c10x` facial blendshapes / procedural gaze (lane 10+):** optional eye-saccade / brow-micro-motion layer on top of `faceRoot` helper bones when no clip override drives them.
