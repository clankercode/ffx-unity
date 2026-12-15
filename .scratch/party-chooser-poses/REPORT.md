ready ffe840b7c

# B382 party-chooser-poses

## Causes & evidence

Read from the three owner reports (text & screenshots only; no report saves loaded or copied):

1. **Draw order (`mtgz06`, `2026-12-14_1139_mtgz06`):** `PartyPickerView` drew each member's 3D quad directly inside its flex-ordered `Card.Model` (`0..6`), so right-hand neighbours (e.g. Wakka in slot 1) painted over a highlighted left-hand neighbour (e.g. Tidus in slot 0).
2. **Tidus turned sideways (`mtgz06`):** `PartyPickerStage.EnsureCellExtent` allowed inward edge-foreshortening yaw up to `MaxInwardYaw = 72°`, pushing Tidus on slot 0 to `60°` (21:9) / `66°` (16:9) / `72°` (4:3) to foreshorten his sword, and `CellViewDir` turned overridden cards 4° further away from the camera on focus (`restYaw = yawTarget - 4° -> yawTarget`), leaving his head nearly in profile looking at Wakka.
3. **FFX-2 Yuna & Rikku idles, weapons, and Rikku modesty (`lmyt00`, `2026-12-14_1808_lmyt00`; `sins02_a`, `2026-12-14_2240_sins02_a`):**
   - `PartyPickerStage` and `StateView3D` reserve swap portraits loaded `ReserveIdle` clips keyed by visual model (`x2_c001`, `x2_c026`) and suppressed FFX weapons via `PointsOf` (`IsX2Model -> weapon = -1`), so FFX-2 Yuna and Rikku played FFX-2 Gunner/Thief stances empty-handed instead of their FFX battle idles (`c002` `0x1047`, `c007` `0x1000`) with equipped FFX gear.
   - FFX-2 Rikku's (`x2_c026`) unmapped scarf chains (`Cloth.0`, `Cloth.1`) were not hung under gravity on offscreen stages, and the default low hero focus pitch (`0.025`) viewed her Thief outfit from near waist/low angle.

## Fixes & commits

All work stayed in C# (`Runtime/Animation`, `Runtime/UI/PartyPicker`, `Runtime/UI/Battle`, `Runtime/StateView3D`, `Runtime/Look/ModelDetail`): offscreen `CommandBuffer` framing, canonical bone retargeting, UI Toolkit batched quad sorting, and reserve gear attachment are engine rendering/staging internals with no Lua API surface needed.

- **`904b95e4c` (`lane(party-chooser-poses): draw order, Tidus yaw, X2 FFX idle & gear`):**
  - `Runtime/Animation/RetargetClipPose.cs` (+ `ModelRetarget.ReadGltfSkeleton` `internal static`): zero-GC FK evaluator on an FFX `ReserveIdle.Clip` driving `RetargetRig` with exact `RetargetJob` math (canonical bones, aim-slot arc swing, helper followers), resolving FFX weapon/armour attach frames (`TryElementFrame`), matching/posing skinned limb-following weapon joint chains (`MatchFollowElements`/`PoseFollowJoints` for Rikku's claws), and collecting unmapped `Cloth.*`/`Hair.*` chains (`UnmappedRigChains`) for static gravity draping.
  - `Runtime/UI/PartyPicker/PartyPickerView.cs`: added `PickerDrawOrder.Build` (unhighlighted in lineup order, secondary highlight next, active highlight on top with `hoverOverCursor` tie-break for mouse hover vs keys/pad cursor) and `PickerEnsembleLayer` (single batched quad layer inside `_panel` right before `_cards` using `ChangeCoordinatesTo` so flex layout and CSS `translate`/`scale`/`opacity` transitions remain unchanged while `MemberStrip` keeps direct drawing).
  - `Runtime/UI/PartyPicker/PartyPickerStage.cs`: tracked `GameModel` vs `Model` (`PoolKey`), fixed `Prefetch`/`WarmOneStep` key mismatch for X2 models, routed retargeted X2 members through `RetargetClipPose` (`ResolveIdleModel`, `ResolveWeaponModel`, `PlayPose`, `PoseGear`, `CollectGearPoints`), and added per-character camera offsets (`PickerFraming.CharacterYawOffset`, `PickerFraming.CharacterPitchOffset`). For FFX-2 Rikku (`x2_c026`/`x2_c202`), elevated camera pitch by `+0.10` (gentle downward angle, never low-angle) alongside gravity-draped scarf chains (`Cloth.0`/`Cloth.1` falling down her front) and her FFX battle stance (`c007` `0x1000`).
  - `Runtime/UI/Battle/ReserveGearStage.cs` & `Runtime/StateView3D.cs`: battle swap-party reserve portraits now build `RetargetClipPose` for FFX-2 Yuna/Rikku, evaluate their retargeted FFX battle idles (`c002` `0x1047`, `c007` `0x1000`), and attach their equipped FFX weapons and armour (including limb-following claws).
  - `Tests/EditMode/PartyPickerTests.cs`, `Tests/EditMode/ReserveIdleTests.cs`, `Runtime/SelfTests/PartyPickerSelfTest.cs`: added TDD EditMode tests and `--picker-all-cards` capture option.
- **`ffe840b7c` (`lane(party-chooser-poses): tune Tidus yaw cap, live X2 key, hover check`):**
  - `Runtime/UI/PartyPicker/PartyPickerStage.cs`: refined Tidus (`c001`) framing to `CharacterYawOffset("c001") = -8°` on un-overridden views (`MemberStrip`, middle slots) plus `MaxInwardYawFor("c001") = 48°` (down from `72°`) with edge-overridden focus turning `4°` closer to the camera (`48° -> 44°` instead of turning `4°` further away). Other party members (`c002..c007`) verified visually and kept at `0°` yaw offset.
  - `Runtime/UI/PartyPicker/PartyPickerView.cs`: mixed `ModelDetailSettings.Revision` into `RenderCore`'s change key so live FFX-2 model toggles update an already-open picker immediately; renamed `PickerEnsembleLayer.Clear` -> `Reset` (clearing CS0108).
  - `Runtime/SelfTests/PartyPickerSelfTest.cs`, `Tests/EditMode/PartyPickerTests.cs`, `Runtime/UI/README.md`: fixed hover capture cursor-return wait, expanded Tidus edge-yaw unit assertions, documented B382 in UI README.

## Class census (every posed party model screen)

| Screen | Code path | Status |
|---|---|---|
| Triangle party chooser (Status / Abilities / Equipment / Overdrive / Sphere Grid / Items "Use on whom?") | `PartyPickerView` + `PartyPickerStage` | **Fixed** (draw order, Tidus yaw, FFX-2 Yuna/Rikku retargeted FFX idles & FFX weapons, Rikku modest framing) |
| Status & Overdrive compact member strip | `MemberStrip` (shares `PartyPickerStage`) | **Fixed automatically** (FFX-2 Yuna/Rikku retargeted FFX idles & weapons + Tidus `-8°` yaw) |
| Battle swap-party reserve avatars (`Change`, `0xa`) | `StateView3D` reserve portraits + `BattlePortraits` + `ReserveGearStage` | **Fixed** (shares `RetargetClipPose` for FFX battle idles & FFX weapons/armour) |
| Active battle CTB avatars | `BattlePortraits` + live `StateView3D` actors | Already retargeted live via `AttachX2Canonical` + `PlaceOnSockets` |
| Formation (B117) | `FormationView` | Pure UI Toolkit stat rows; no 3D models |
| Aeons page (B252) | `AeonsPage` + `AeonPreviewPane` (`EnemyModelPreview`) | Shows Aeons (`s001..s010`) only, never party members |
| Equipment preview & Results screen (B252) | `SpoilsModelStage` + `BattleEndView` | `SpoilsModelStage` spins `wNNN` weapons/armour only; victory backdrop is live `StateView3D` (already retargeted) |
| Loading screen showcase | `LoadingView` (`ShowcaseMemory`) | Picks weapons/objects (`w*`/`f*`) only, never party bodies |

## Tests that failed first (TDD)

Before implementation (baseline run `.scratch/party-chooser-poses/logs/editmode-red-baseline.xml`), the three new `PartyPickerTests` ran and failed (`0 passed, 3 failed`):
- `HighlightedCardDrawsInFrontOfNeighboursForCursorAndHover` (failed before `PickerDrawOrder`)
- `TidusFacesCameraMoreAndRikkuUsesModestCameraAngle` (failed before `CharacterYawOffset` / `CharacterPitchOffset`)
- `X2ModelsUseFfxBattleIdleAndKeepFfxWeaponsWhenRetargeted` (failed before `ResolveIdleModel` / `ResolveWeaponModel`)

Added `ReserveIdleTests.RetargetClipPoseDrivesRenumberedSkeletonAndResolvesWeaponSockets` to verify canonical FK retargeting + direct/ancestor weapon socket resolution on a renumbered skeleton.

## Checks & exact outputs

- **`tools/unity.sh check`:** `FFXU compile ok` (0 errors; 0 warnings in modified files).
- **`tools/unity.sh test EditMode "PartyPicker|Formation|Portrait|ModelDetail|MenuModels|AnimClip|Reserve"`:**
  `total="174" passed="171" failed="0" inconclusive="0" skipped="3"` (`7.07 s`, `.scratch/party-chooser-poses/logs/editmode-green-final.xml`).
- **`python3 -I tools/check-privacy.py`:** `privacy: clean`.
- **Sweep (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/party-chooser-poses tools/xleft.sh --host x-left sweep 7 15 27`):**
  - `7: PASS, checkpoint matched=True, mean=9.263, 20.2 s`
  - `15: PASS, checkpoint matched=True, mean=6.888, 23.3 s`
  - `27: PASS, checkpoint matched=True, mean=6.681, 20.5 s`
  - `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.888 / 9.263 (0–255).`
- **Live battle swap-party (`devsave=109 --battle=34,0,0 --party=00020301040506ff --x2-yuna --x2-rikku --selftest-battle-ux=part2-swap`, `x-boss`, `.scratch/party-chooser-poses/logs/swap-x2-16x9.log`):**
  `PASS (part2-swap (16x9): Party button opened 0xa (4 rows, 4/4 portraits ready, idles c002 0x1047 moved, c005 0x1011 moved, c006 0x1003 moved, c007 0x1000 moved), clicking row swapped 0 -> 4 cleanly, 0 idle poses after it shut)`; `log-scan: 0 exception/error line(s)`.
- **Live full picker self-test, 10 cycles & cost (`devsave=109 --x2-yuna --x2-rikku --selftest-party-picker --picker-cycles=10 --picker-cost=5`, `x-boss`, `.scratch/party-chooser-poses/logs/picker-x2-full-cost-cycles.log`):**
  - Retarget active: `c002 -> x2_c001 (23 canonical bones, 23 game elements, hips x1.0208, cloth=6, chains=6)`, `c007 -> x2_c026 (23 canonical bones, 23 game elements, hips x1.0079, cloth=11, chains=4)`.
  - 10 open/close cycles: `kept models 7->7, live 7->7, render textures 39->39, game objects 2472->2472, managed 85156 KB->85140 KB` (zero leaks).
  - Cost (`1920x1080` headless Radeon 8060S):
    - Shut: `picker mean 0.0001 p95 0.0015 p99 0.0018 ms`, `gc 251 B/frame`.
    - Triangle (prefetch): `picker mean 0.0172 p95 0.0573 p99 0.0715 ms`, `gc 263 B/frame`.
    - Open (with live FFX-2 retargeting): `picker mean 1.3185 p95 1.6435 p99 1.7879 ms`, `main-work mean 11.2716 ms`, `gpu mean 2.6629 ms`, `gc 607 B/frame`.
  - `PASS` across Status/Abilities/Equipment/Overdrive/Sphere Grid cards + click, keyboard scans/arrows, pad arrows, Back, strip L1/R1, 10 cycles; `log-scan: 0 exception/error line(s)`.

## Pictures inspected directly (`devsave=109`, `.scratch/party-chooser-poses/shots/`)

Every picture below was opened and inspected directly:

- **Party chooser — FFX-2 ON, 16:9 (`shots/x2-16x9/`, Remastered `01..08` & Classic `09..16`):**
  - `01-hi-0-tidus-remastered.png`, `09-hi-0-tidus-classic.png`: Tidus highlighted (gold rim & halo), facing toward the camera (`44°` focused) with open chest and sword inside the left edge, drawn cleanly in front of Wakka.
  - `02-hi-1-wakka-remastered.png`, `10-hi-1-wakka-classic.png`: Wakka highlighted, drawn cleanly in front of both Tidus and Rikku.
  - `03-hi-2-rikku-remastered.png`, `11-hi-2-rikku-classic.png`: FFX-2 Rikku (`x2_c026`) highlighted in front of Wakka/Kimahri, playing FFX battle idle (`c007` `0x1000`), wearing FFX claw (`w062`) and targe (`w098`), long red-gold scarf draped down her front, camera gently elevated (`+0.10` pitch) so the pose reads modest.
  - `04-hi-3-kimahri-remastered.png`, `12-hi-3-kimahri-classic.png`: Kimahri highlighted in front of Rikku and Yuna; spear and framing intact.
  - `05-hi-4-yuna-remastered.png`, `13-hi-4-yuna-classic.png`: FFX-2 Yuna (`x2_c001`) highlighted in front of Kimahri and Lulu, playing FFX battle idle (`c002` `0x1047`), holding FFX Nirvana staff (`w016`) in both hands and FFX ring (`w073`). (Nirvana's rigid red weapon tassel is identical to FFX Yuna with FFX-2 off; Yuna's FFX-2 skirt cloth physics is out of scope per task #302.)
  - `06-hi-5-lulu-remastered.png`, `14-hi-5-lulu-classic.png`: Lulu highlighted in front of Yuna and Auron.
  - `07-hi-6-auron-remastered.png`, `15-hi-6-auron-classic.png`: Auron highlighted in front of Lulu, greatsword cleanly inside right edge.
  - `08-hover-1-over-0-remastered.png`, `16-hover-1-over-0-classic.png`: Cursor on Tidus (slot 0, gold plinth & gold rim) while mouse hover is on Wakka (slot 1, pearl rim); Wakka draws cleanly in front of Tidus.
- **Party chooser — FFX-2 ON, 21:9 (`shots/x2-21x9/`):**
  - `01-hi-0-tidus-remastered.png`, `02-hi-1-wakka-remastered.png`: At ultrawide 21:9 (matching `mtgz06`), Tidus stands solidly over his own plinth facing clearly toward the camera (compared against `mtgz06`'s `60°` profile), drawn in front of Wakka when highlighted and cleanly visible beside Wakka when Wakka is highlighted.
- **Party chooser — FFX-2 OFF, 16:9 (`shots/ffx-16x9/`, Remastered `01..08` & Classic `09..16`):**
  - All 7 characters highlighted (`01..07`, `09..15`) plus hover-1-over-0 (`08`, `16`): FFX Yuna (`c002`) and FFX Rikku (`c007`) keep their exact FFX models, idles, and gear; draw order and Tidus yaw match FFX-2 ON identically; Wakka, Kimahri, Lulu, Auron unchanged.
- **Status page `MemberStrip` — FFX-2 ON (`shots/strip-x2/`):**
  - `03-status-strip-remastered-a.png`, `04-status-strip-classic-a.png`: Compact strip shows Tidus facing cleanly forward (`+6°`), FFX-2 Rikku in FFX battle idle with claw and draped scarf, FFX-2 Yuna in FFX battle idle holding Nirvana.
- **Battle swap-party reserve avatars — FFX-2 ON (`shots/swap-x2/`):**
  - `part2-list-16x9-remastered.png`, `part2-list-16x9-classic.png`: Circular reserve avatars in the bottom-left Party swap list show FFX-2 Yuna (`x2_c001`) holding her FFX Nirvana staff in her FFX battle idle (`0x1047`) and FFX-2 Rikku (`x2_c026`) in her FFX battle idle (`0x1000`), matching Wakka and Lulu.

## Kept in `.scratch/`

- `.scratch/party-chooser-poses/REPORT.md` (committed), `PROMPT.md`, `shots/` (`x2-16x9/`, `x2-21x9/`, `ffx-16x9/`, `strip-x2/`, `swap-x2/`), `logs/` (EditMode red/green XMLs and final live run logs).
- `.scratch/sweep/` (results of `sweep 7 15 27`).
- Both boxes (`x-left` and `x-boss`) cleaned with `tools/xleft.sh clean --all`.
