land with follow-ups
reviewed head 563110fb1

# Review — B336 x2-hair-see-through

Reviewed implementer head `4a5bc91eb` (`68850079a` report) and landed four review fixes through `563110fb1`.

## 1. The rule as a class (full FFX + FFX-2 census)

Checked `ClassicMaterials.UsesTwoPassCard` against all 829 FFX character/fiend/NPC/summon/weapon models (3,144 materials, from B225 census) plus all 4 FFX-2 models (72 materials):

| Category | Models / Materials | Caught by `UsesTwoPassCard`? | Verdict |
|---|---:|---|---|
| FFX `chrlit` `Transparent` (`SRC_ALPHA`/`INV_SRC_ALPHA`, `DepthWrite=true`, non-glass) | 1,221 mats (incl. `c0xx`: 96, `c1xx` HD: 64, `m`: 519, `n`: 329, `s`: 74, `w`: 85, `c2..c8`: 84, `f`: 59 combined with coverage) | Yes (core `>=0.9` opaque + fringe `<0.9` `ZWrite Off`) | Good; 0 have `DepthWrite=false`, 0 non-alpha-over blend, 0 `MaterialColour.a < 0.99`. |
| FFX `chrlit` `Opaque` `alpha_to_coverage` (`UATFOPQ`, no PS `AlphaThreshold` read) | 89 mats (e.g. `c102` HD Yuna, `c104` HD Kimahri, `c001`, `c002`) | Yes | Good; same two-pass split removes fringe depth holes while keeping soft edges. |
| FFX-2 `x2_c001`, `x2_c201`, `x2_c026`, `x2_c202` cards (`UATFOPQ` + `ALPHA_ENABLED`) | 42 mats (43 submeshes: 25 `UATFOPQ`, 17 `ALPHA_ENABLED`) | Yes | Fixes the reported `bvyt05` / `hiku08` cutouts in both looks. |
| FFX + FFX-2 opaque & opaque MASK cutouts (incl. `x2_c001 m10`) | 1,701 FFX + 30 FFX-2 | No (`FFXU_CardCore` disabled, `_CardCoreCut=2`) | Unchanged. |
| FFX lenses (`ALPHA_ENABLED` + `SPECULAR_SUGIMOTO`, e.g. `c041:m01`, `c101:m09`, `c103:m08`, `c107:m15`) | 86 mats | No (single-pass q3100, `ZWrite On`, no shadow) | Unchanged (B40 preserved; verified live on Auron's glasses in PartyPicker). |
| FFX `postTransparent` character cards (`m121:m02,m03`, `m281:m02,m03`) | 4 mats | No (single-pass q3800, `ZWrite On`) | Unchanged. |
| Non-`chrlit` (`PhyreDefaultLitShader`: `f128`, `m143..m274`, `n999`) | 43 mats | No (`character=false`, `ClassicMap.shader`) | Unchanged. |
| Synthetic / future `depth_write=false` or additive/subtractive character passes | 0 shipped today | **Was Yes** -> **Fixed to No** (`9fe081821`) | Previously hijacked into opaque `Blend One Zero` `ZWrite On` core + shadow caster. |

## 2. Pass order & consumers

- **SSAO & DepthNormals:** `PC_Renderer.asset` runs `ScreenSpaceAmbientOcclusion` (`AfterOpaque=1`, `Source=DepthNormals`) at `AfterRenderingOpaques`. `ClassicPost.CardCorePass` runs at `BeforeRenderingTransparents` (after SSAO, before `GroundShadowView`, `HorizonFillPass`, `RoomSideFill`, and `RenderTransparents`), so background wall AO creases are never projected onto hair cores.
- **Shadows & GroundShadows:** `ShadowSettings.Material` preserves `ShadowCaster` and `_ShadowReceive` for two-pass cards (and stops casting when `UsesTwoPassCard` is off on `depth_write=false` passes). `FFXU_CardCore` writes stencil bit `128` before `GroundShadowView` (`LookPasses.Enqueue` runs after `CardCorePass`), blocking flat ground shadows on hair/cloth cores.
- **Outlines:** `BattleTargetOutline` (`FFXU_TargetMask` pass 5, `FFXU_TargetId` pass 6) and `TalkHoverOutline` preserve pass indices `0..6` (`FFXU_CardCore` is pass 7). `PortraitOutline` and `PartyPickerComposite` needed separate Porter-Duff alpha blending for stacked `ZWrite Off` fringes (Fixed in `563110fb1`).
- **See-through fade (B104/B115):** `SeeThroughClip` skips `FFX_CHARACTER`; dithered foreground scenery leaves depth holes through which both `CardCore` and fringes draw cleanly.
- **Reflections (`WaterRuntime.MirrorPass`, B204):** Draws `OpaqueList` -> `CardCoreList` -> `TransparentList` with `SetInvertCulling(true)` and zero per-frame allocations.
- **Cloth, Hair Sway/Strands, CTA, Petrify/Tint:** `ClothView.Bind` and `BindDisplacement` preserve `FFXU_CardCore` across shader swaps to `ClassicCloth`; `FFXU_CardCore` shares `Vert` and `Frag` shading (including `FFX_CLOTH`, `FFX_CHAR_CTA`, hair sway/braids, HSV/stone, actor tint, shadows, fog) for a seamless `0.90` split.
- **`ActorFader` & `ActorFadeDepth`:** Fade clones disable `FFXU_CardCore` and set `_CardCoreCut = 2` (with `_ZWrite = 0`), so both core and fringe fade together smoothly in `UniversalForward` at `FadedQueue` (`3600..3789`) and restore cleanly on `Dispose()`.
- **Offscreen stages (`BattlePortraits`, `PartyPickerStage`, `SpoilsModelStage`, `EnemyModelPreview`, `LoadingView`):** Found and fixed unsorted draws in `LoadingView` (`543cad659`), unmerged held weapon/armour draws in `PartyPickerStage` (`6cfb7d84c`), and unconfigured default-material false positives in `TryGetCardCorePass` (`9fe081821`).

## 3. Findings & fixes (commits, each with a verified fail-before test)

1. **`9fe081821` — Guard `UsesTwoPassCard` and `TryGetCardCorePass`**
   - `ClassicMaterials.UsesTwoPassCard` did not check `s.Write` or `SrcAlpha`/`OneMinusSrcAlpha`/`Add`, so a `depth_write=false` or additive/subtractive character pass would be split into an opaque depth-writing core pass and gain a shadow caster.
   - `ClassicMaterials.TryGetCardCorePass` only checked `GetShaderPassEnabled`, returning `true` for unconfigured `new Material(ClassicCharacter)` instances (such as `StandInHumanoid`) whose `_CardCoreCut` defaults to `2`. Added `_CardCoreCut < 1.5f` guard, disabled `FFXU_CardCore` in `StandInHumanoid`, and fixed the stale `AfterRenderingOpaques` comment in `ClassicCharacter.shader`.
   - Tests (`HairBlendTests.NonDepthWritingOrAdditiveCharacterPassesStaySinglePass`, `TryGetCardCorePassRejectsUnconfiguredDefaultCharacterMaterials`): failed before (`15/17`, 2 failed), passed after (`17/17`).
2. **`543cad659` — Sort `LoadingView` showcase draws by render queue**
   - `LoadingView.CollectDraws` prepended `FFXU_CardCore` and appended `UniversalForward` without sorting by `renderQueue`. Any opaque submesh ordered after a card submesh (e.g. `x2_c201` opaque `s17` after cards `s2..s16`) drew after the card's `ZWrite Off` fringe and overwrote it.
   - Added zero-allocation insertion sort by queue (`CardCoreQueue = 2450` vs `material.renderQueue`).
   - Test (`CachedDrawsTests.LoadingViewSortsOpaqueAndCardCoreBeforeCardFringes`): failed before (`7/8`, 1 failed), passed after (`8/8`).
3. **`6cfb7d84c` — Merge and queue-sort held weapon/armour draws in `PartyPickerStage`**
   - `PartyPickerStage.DrawCell` drew `m.Draws` (including `ZWrite Off` card fringes at `3020..3099`) before `m.Weapon.Draws` and `m.Armour.Draws` (opaque at `2000`), letting weapon/armour opaques behind hair/cloth fringes overwrite them.
   - Added `PartyPickerStage.CellDrawsOf` (reusable `_cellDraws` scratch buffer, zero allocation, fast path when no gear) matching `BattlePortraits`.
   - Test (`PartyPickerTests.CellDrawsSortHeldWeaponAndArmourOpaquesBeforeBodyCardFringes`): failed before (`41/42`, 1 failed), passed after (`42/42`).
4. **`563110fb1` — Separate Porter-Duff alpha blend on `ClassicCharacter` & `ClassicCloth`**
   - With `ZWrite Off` on ordered card fringes, multiple fringes can blend over the same pixel on transparent offscreen canvases (`PartyPickerStage`, `BattlePortraits`). Single-factor `Blend [_SrcBlend] [_DstBlend]` applied `SrcAlpha` to alpha too, driving interior coverage below `PortraitOutlineMask.InsideDivisor` (`1.0 -> 0.75 -> 0.625 < 0.70`, leaking outline/rim inside hair) and writing `a^2` over clear canvas (`src.rgb / a^2` brightening halo in `PartyPickerComposite`).
   - Changed `UniversalForward` to `Blend [_SrcBlend] [_DstBlend], One [_DstBlend]` (exact Porter-Duff Source-Over coverage; bit-identical for opaque `One Zero`).
   - Test (`HairBlendTests.CharacterAndClothShadersUsePorterDuffAlphaBlendForStackedFringes`): failed before (`17/18`, 1 failed), passed after (`18/18`).

## 4. Checks (at `563110fb1`)

- `tools/unity.sh check`: `FFXU compile ok` (exit 0).
- `tools/unity.sh test EditMode "ModelDetail|X2|Hair|Retarget|Cloth|LookSwitch|Backface|Shadow|ActorFade|PartyPicker|BattlePortrait|CachedDraws"`: **373 passed, 0 failed, 26 skipped** (exit 0).
- `tools/unity.sh build linux64 --full`: `FFXU build linux64: Succeeded (0 errors)` (`ClassicCharacter` + `ClassicCloth` `FFXU_CardCore` compiled cleanly for Vulkan and GLCore, 4 variants each).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/x2-hair-see-through-review tools/xleft.sh --host x-left sweep 7 15 27`: **3/3 PASS, 3 exact map/update matches, 3/3 within 12/255**, `7: 9.326`, `15: 6.897`, `27: 6.681`, median/worst **6.897 / 9.326**.
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## 5. Visual inspection & cost

- **Visuals inspected directly:**
  - `bvyt05` (`x2_c201`, Remastered & Classic: front, back, `t065`/`t245` side, `t030`/`t210` 3/4, `zoom-crown.png`) and `hiku08` (`x2_c201` Remastered/Classic, `x2_c001`, `x2_c202`) from `.scratch/x2-hair-see-through/shots-before/` & `shots-after/`: all railing/frieze/sky cutouts and SSAO crown creases are gone; hair volume is solid with soft feathered tips and zero dark halos.
  - `PartyPicker` at `563110fb1` (`.scratch/x2-hair-see-through/review-shots/picker-rem.png`, `picker-cls.png`, and zoomed upper-body crops `crop-picker-{rem,cls}-{left,right}.png`, all 7 party members with weapons & armour, both looks): solid hair/cloth, crisp feathered tips, Auron's lenses preserved, smooth gold selection rim strictly outside Yuna's hair silhouette with zero interior rim leak and zero halo.
- **Cost & allocations (RX 5700 XT Vulkan, `x-left --exclusive`, 1861x1024, `563110fb1`):**
  - `bvyt05` (`devsave=72`, Remastered, `--bench=field --probe-alloc`): main work `3.56/4.97/5.96 ms`, render `0.78/1.03/1.49 ms`, GPU `2.55/3.93/4.79 ms` (mean/p95/p99), `135 draws`, `0.7 KB/frame` GC (`GPU during the run: others 14.8% avg, 53.3% max; shader 800-2020 MHz, mem 100-875 MHz; box CPU 58% avg, 72% max`).
  - `bvyt05` (`devsave=72`, Classic, `--bench=field --probe-alloc`): main work `2.78/3.96/5.04 ms`, render `0.59/0.78/1.06 ms`, GPU `1.75/1.98/2.00 ms` (mean/p95/p99), `98 draws`, `2.7 KB/frame` GC (`GPU during the run: others 15.7% avg, 53.0% max; shader 800-805 MHz, mem 100-875 MHz; box CPU 53% avg, 61% max`).
  - `PartyPicker` (`devsave=105`, 7 members + weapons/armour, Remastered): shut `main-work 5.41/8.26/9.87 ms, render 0.98/1.57/2.06 ms, gpu 3.58/4.78/4.83 ms, gc 177 B/f`; open `main-work 15.61/18.46/20.66 ms, render 6.24/7.66/8.54 ms, gpu 7.54/7.57/7.58 ms, picker 1.14/1.37/1.56 ms, gc 716 B/f` (`GPU during the run: others 9.1% avg, 14.1% max; shader 800-1440 MHz, mem 100-875 MHz; box CPU 56% avg, 62% max`).
  - `PartyPicker` (`devsave=105`, 7 members + weapons/armour, Classic): shut `main-work 3.96/6.24/7.44 ms, render 0.80/1.35/1.76 ms, gpu 2.32/2.43/2.46 ms, gc 172 B/f`; open `main-work 13.38/15.91/17.79 ms, render 5.76/7.14/7.55 ms, gpu 4.59/4.61/4.63 ms, picker 1.12/1.34/2.31 ms, gc 711 B/f` (`GPU during the run: others 9.6% avg, 14.4% max; shader 800-800 MHz, mem 100-875 MHz; box CPU 55% avg, 64% max`).
  - Added per-frame allocations from B336 + review fixes: **0 B/frame** (pooled RenderGraph data, static lambdas, reused `_cellDraws`/`_drawQueues` scratch lists).
  - Note: `x-left` does not carry `FFX2_Data.vbf`, and `x-boss` was blocked for >48 min by an unrelated exited lane (`spectral-keeper-review` PID `2110293` holding `~/.ffxu-mp-hold.lock`; logged in main tree `.scratch/build-waits/x2-hair-see-through.md`). Both `x-left` and `x-boss` review run folders were cleaned with `clean --all`.

## 6. Follow-ups

1. Once `x-boss`'s `~/.ffxu-mp-hold.lock` clears, optionally capture one quick `PartyPicker` shot with `--x2-yuna --x2-rikku` on `x-boss` to double-check FFX-2 Yuna/Rikku hair edges under `PartyPickerComposite` (already proven on FFX models exercising the exact same two-pass card + Porter-Duff alpha path on `x-left`).
2. B105 (`tools/xboss-hold.sh`): release `~/.ffxu-mp-hold.lock` promptly when `tmc` exits so an orphaned ssh wrapper cannot hold `x-boss` after a lane finishes (details in `.scratch/build-waits/x2-hair-see-through.md`).

## Owner Check

try in build NNN: load Bevelle The Inquisition (`bvyt05`) or Airship Bridge (`hiku08`) with FFX-2 Yuna and Rikku on, plus open the Party Picker (Status/Abilities) in both Remastered and Classic looks; confirm hair and cloth edges stay solid with soft feathered tips, no background cutouts, no interior gold rim leak on the selected character, and clean weapon/hair overlap.
