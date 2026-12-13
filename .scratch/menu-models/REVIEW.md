land with follow-ups
reviewed head 4dcd46dd7 (implementer head e85f7e84b + ffxu-dev merges 826925794, 7d3064624 + 3 review fixes)

# B252 menu-models review (Opus, high)

## What I checked and found

1. Causes against the game
   - Gear root = holder element frame + the point's offset, no turn (`Ch_CalcElement`): class rule, no model ids.
     `--pose-gear` dumps show root `r 0,0,0` for every bound party weapon (w002 w012 w031 w045 w062 w068 w073
     w082 w087 w098); the rigid "game" vs "rest" frames differ only by the exporter's 180° Z (FlipXY). Battle,
     field and B145 reserve poses do not use `PartyPickerStage.GearRoot`; they are unchanged (sweep exact).
   - Rigid parts at their model's base element: the base is the u16 at each model's +0 in the `.chr` model
     table (same read as ffx-rust `matrix::base()`); class rule, entries 40 B from 0x1314, 24 B before.
   - Chain-follow (Rikku's w062): matched by structure (single-child chain from joint 1, same parents, bone
     lengths within 5 %), no ids. Only Rikku's claw matches among party weapons; the others keep rigid placement.
   - Cloth-only chains hang down: found by census of cloth-submesh weights, no ids. **Defect found**: Rikku leans
     forward in her idle, so straight down from her headband/braid roots ran through her chest and in front of her
     shorts (fix-169 02-b; the battle reference has them behind her back and hip). Fixed (below).
   - Pre-existing, not new: `ApplyRikkuArmHide` still keys on "c007" (the game's `MsHideArm(6,1)` is per model too).
2. Pictures: Tidus's sword level from the hand (as ref-c001 battle); Rikku's claw on her forearm (as ref-c007
   close-up); Auron's sword on his shoulder; Kimahri, Lulu unchanged; Yuna's staff head up. Both looks, 16:9 and
   21:9. All 7 party members' weapons are in save 109 (w002 w041 w062 w035 w016 w052 w024), so every character's
   weapon class is seen. Aeon avatars fill their circles and idle (Valefor 0x1000, others 0x1001).
3. Native ABI (`ffxu_classic_model_bases`, `ffxu_classic_battle_idle`): sound. Returns the full count, copies
   min(len, cap), null out / cap 0 allowed, negative cap -> 0, -1 on unknown/empty, `checked_add` bounds, caps
   on entries/count, wrapped in `boundary`. Unit tests cover short, empty and broken tables; game-gated tests cover
   w002/w045/w098/w068, cap 1, null/cap 0, null/unknown name.
4. Costs
   - Aeon idle: `ReserveIdle.TryIdleOf` reads the `.chr` off the main thread (FrameWorkers + generation guard);
     the preview draws nothing until the idle is known (no blocking first frame); `Release` resets idle state on
     page close/aeon change, `Dispose` destroys the bake mesh. Code-checked; the lane's 0.15 ms/frame card cost
     was not re-measured.
   - Picker per frame (x-left exclusive, devsave 109, same merged head, A/B on the drape): own work
     0.74 ms without drape -> 0.86 ms with it (mean; p95 0.82 -> 0.96); main-work mean 10.94 / 10.93 ms;
     GC 205 / 203 B/frame (shared menu, unchanged). HangChains/KeepOut/PoseBody allocate nothing.
   - Follow-window keep-out: one Rect test per placement; fine.
5. Mutations (one pass, all four planted together): 4/4 rule tests failed, 30 others passed
   - GearRoot turned by 180° Z -> `GearRootIsTheElementFrameMovedByThePointsOffset` fails
   - PlaceRigidParts returns early -> `RigidPartsSitAtTheirModelsBaseElement` fails
   - MatchFollow returns empty -> `AWeaponThatRepeatsTheHoldersChainFollowsIt` fails
   - KeepOut ignores the body -> `HungChainsDrapeOverTheBodyNotThroughIt` fails
6. "Not changed" items
   - Yuna's plume across her face: the plume is the game's element 2 on her staff in this idle; right to leave.
   - Tidus's sword past the cell edge: at 16:9 his blade leaves the left screen edge (he is the first card).
     Framing with gear bounds would shrink or shift every member's cell; not cheap/safe here -> follow-up.

## Fixes

- d5943747c hung ribbons drape over the body: capsules fitted to each skinned part's non-cloth vertices
  (reusing `ClothFallback.FitBody`), posed per frame; each hung bone turns only as far as the body allows.
  Capsules holding a chain root shrink or drop (cloth view's rule). Test `HungChainsDrapeOverTheBodyNotThroughIt`.
- 412604464 drop capsules no chain can reach at stage time. Test `BodyCapsulesKeepOnlyThoseAChainCanReachAndNotItsRoot`.
- 4dcd46dd7 bounding-sphere skip before segment closest points (drape cost +0.32 -> +0.12 ms).

## Pictures judged from (all in .scratch/menu-models/)

after/fix-169, after/fix-219, after/picker-169, ref/ref-c001, ref/ref-c007, after/aeon-169*;
review/rv169 (16:9) and review/rv219 (2520x1080), both looks; crops review/rikku-before-after.png (Classic),
review/rikku-rem-before-after.png (Remastered), review/rem-before-after.png (whole row).

## Checks

- `tools/native.sh clippy` exit 0; `tools/native.sh test`: 69 + 4 + 2 + 540 passed / 0 failed / 2 ignored, game-gated 1 + 1.
- `tools/unity.sh check`: compile ok (after each change).
- EditMode "PartyPicker|AeonPreview|ReserveIdle|FollowPlacement|AeonsPage|Pose|Portrait": 178/178 at the head.
- Picker self-test devsave 109: PASS at 1920x1080 and 2520x1080 (x-boss), both looks, 2 cycles; 1861x1024
  x-left exclusive 20 cycles PASS, first open worst 24.08 ms; 2 opens/closes keep models 7->7, RTs 40->40.
- Sweep 7 15 27 on 4dcd46dd7 (x-left): 3/3 PASS, 3 exact map/update matches, worst mean RGB 9.225/255.
- Player sha: synced 4dcd46dd7 to both boxes before the final cost and sweep; boxes cleaned
  (menu-models-review and the lane's old menu-models folders removed on x-left and x-boss).

## Follow-ups

- Tidus's blade leaves the screen at 16:9 when he is the first card: frame cells with gear bounds.
- `BattleCameraBar.DrawnBound` is static and not reset when the battle HUD is disposed; a window placed after a
  battle ends but before the next HUD render could keep out of a stale rect. Reset it in `BattleHudView.Dispose`.
- `FfxGame.ClassicModelBases` does an archive read and allocates on the main thread once per gear stage; move it
  into the gear load task.
- Drape is capsule-based: thin cloth can still pass between capsules on extreme poses; the picker idles are fine.

## Owner check

Party picker (Triangle menu > Status), devsave 109, both looks: Rikku's blue ribbons fall behind her back/hip,
not through her chest; claw on her forearm; Tidus's sword level in his hand; aeon page avatars fill and idle.
