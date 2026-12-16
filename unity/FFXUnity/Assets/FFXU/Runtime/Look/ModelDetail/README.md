# Model detail: smooth hands & high-detail field models (lanes B90, B116)

Two Remastered-only character fidelity options under **Settings › Graphics**:

## Smooth hands (default On)

- Runs one level of pure-C# Charles Loop (1987) subdivision (`LoopSubdivider.cs`) restricted to detected hand and
  finger bones on humanoid characters (`c*` playable characters/outfits/cutscene models and `n*` NPCs) in both
  field and battle.
- Welds UV seams while keeping double-sided hair/cloth cards separate (`NormalSmoother.cs`), locks cloth submeshes
  100% untouched (indices, positions, and `TEXCOORD_2` cloth channel stay intact), uses crack-free Red-Green
  transitions, carries over all 8 UV channels and blend shapes, and blends/sanitizes top-4 skin weights.
- Runs on a worker thread (`Task.Run`) once per character asset on `ClassicLibrary.Asset` and caches the smoothed
  `Mesh` alongside the original. Toggling **Settings › Graphics › Smooth hands** or switching look via **F7** swaps
  `sharedMesh` live with no restart. Pinned Classic (`--look=classic`, sweep) skips subdivision completely.
- CLI override: `--smooth-hands=on|off` (alias `--model-smooth=subdiv-hands|off`).

## High-detail field models (experimental, default Off)

- In **field rooms only** (Remastered), swaps playable party models `c001`–`c008` to their higher-detail cutscene
  counterparts (`c101`–`c108`, 1.53x–2.38x triangles, 2048² textures). Lane B176 moved these models onto the shared
  animation layer: `ModelRetarget.BuildRigMap` turns its bind-pose GLB matches into a canonical `RigMap` (with sockets
  and `IRigView`), and `RetargetRig.BuildFromMatch` poses them through the Burst `DecodeRetargetElementsJob` /
  `RetargetJob` drawn-moment pipeline (`PoseJobs.cs`), with zero-GC per-frame blending at ×1–×4 and 60–144 fps and
  nearest-mapped-bone following for detached unmapped helpers (excluding cloth-driven bones). The old pairwise
  `RetargetOffset` path in `ComputeLocalsJob` was removed.
- **Battle uses normal battle models** (`Snapshot.World.Battle || IsBattleLevel`), except Yuna and Rikku: lane B482
  (`HighDetailBattleEnabled`, `BattleHighDetail`) shows `c102`/`c107` in Remastered battle in every outfit (FFX here,
  FFX-2 and wedding swaps below). Classic keeps the game's battle models; menu figures keep theirs
  (`ResolveMenuModel`). The other characters stay on battle models (cost and battle-only parts: see the B482 report).
  Cutscenes that already request `c10x` keep their own pool key and full native facial/cloth animation.
- Handles compatibility gaps on swapped `c00x -> c10x` field actors (lanes B90, B116, B158):
  1. **Jaw, eyes, and fingers (`ModelRetarget.cs`):** disambiguates the midline head from lateral wrists, maps
     `faceRoot`'s real jaw (option point 13) to the low model's jaw while releasing legacy dummy jaw copies
     (`c103/c104/c106/c108`), repairs rolled eyeball gimbal rest poses (`c104` Kimahri elements 45/49), and pairs
     all 40 finger phalanxes per character via chain-coherent wrist matching with rest-frame offsets.
  2. **Live cloth & hair transfer (`HighDetailClothRetarget.cs`, `ClothView.cs`, `HighDetailClothDrape.cs`):**
     drives matched `c10x` cloth submeshes (Lulu's braids, Yuna's sleeves/obi/earring/skirt, Auron's coat/straps,
     Kimahri's mane/braids, Rikku's scarf/braids, Seymour's sleeves/robe, Tidus's hood/shorts) from `c00x`'s live
     PS2 cloth simulation via barycentric surface transfer, and transfers unclaimed single-bone cloth motion onto
     overlapping rigid `c10x` hair submeshes (Wakka `c005 -> c105` hair) via bone-local world displacement.
     `HighDetailClothDrape.cs` remains as a rest-pose fallback for unmatched strips.
     Lane B194: the eight `c10x` cloth parts with no `c00x` counterpart (`c102` m0p6/10/11/12/18/19, `c104` m0p5/10)
     and every cloth part of a character the game hid for its own camera (Third/First/Free, B159's wider view: the
     game then runs no cloth for it) are driven by the C# cloth (`Effects/ClothFallback.cs`); when the game's cloth
     comes back the surface blends into it over 6 game updates. Census: `ClothFallbackTests.EveryPartyClothPartIsDriven`
     (147 parts over c001-c008/c101-c108, all driven), live check `--selftest-hd-sleeves`.
  3. **Blinking (`ProceduralBlink.cs`):** lightweight procedural eyelid-bone blink on `c101`–`c108`
     (Auron `c103` and Lulu `c106` drive their single visible eye). `c107` was once left to `txAn`, which no code
     drives, so her HD model did not blink in battle; lane B462 added her lids (elements 145/146). A KO'd party
     member's lids shut over 0.35 s and stay shut until the revive (`ProceduralBlink.Shut`, set from
     `Battle/KoEyes.cs`); the game's own `c00x` models show their closed-eye texture frame (`_anim_n1_`) in the eye
     rect the game last drew (`CharacterTextureAnimations.Apply(closed:)`). Tests: `KoEyesTests`.
  4. **`HiddenParts` (`ModelDetailSettings.RemapHiddenPartsMask`):** maps `c001 -> c101` head/body bits and avoids
     forwarding incompatible arm/skirt/accessory toggle bits to `c102`–`c108`'s unified body model id.
  5. **Face self-shadowing (`Look/Shadows/Shadows.hlsl`):** adds receiver-side slope-scaled normal bias and
     grazing-angle fade on `FfxuKeyShadow` to eliminate diagonal shadow-acne striping across high-detail faces
     without touching ground shadows.
- CLI override: `--high-detail-field-models=on|off` (alias `--high-poly-models=on|off`).

## Character outfits (lanes B302, B439)

- **Settings › Graphics › Character models**: Yuna is FFX / FFX-2 / Wedding dress (stored `""`, `x2-gunner`,
  `wedding`); Rikku is FFX / FFX-2 (`""`, `x2-thief`). Both looks, field, battle, cutscenes and menu previews.
- FFX-2 outfits need `FFX2_Data.vbf` (that button greys out without it); the wedding dress is FFX data
  (`c043` standard, `c121` HD, which Remastered shows everywhere) and is always available. `c122`/`c044` are
  Seymour's wedding robes, not Yuna's.
- Only the party's own models swap (`c002`/`c102`, `c007`/`c107`); story outfits (`c041`, `c80x`) and the wedding
  scenes' own `c121`/`c043` keep their models, so the swap is a no-op there.
- Outfit models have their own skeletons (`IsCanonicalSwapModel`): posed through the canonical rig with their own
  cloth chains (gravity drape), held props on the retargeted holder's socket, never the `c00x`→`c10x` bone match.
- Held props (lane B482, `Animation/HeldGear.cs`): every retargeted holder takes its prop on its socket
  (`HeldGear.PlanFor`); a socket the shown rig lacks rides the nearest mapped bone. Joints of the prop that follow
  the holder's arm in the game (Rikku's claw over her forearm) are matched once and follow the shown arm; the
  other hand closes on two-handed weapons (staves) by a two-bone IK weighted by how close the game's own hand is.
  Rikku's claw replaces her forearm in the game (hidden-parts bit 1 on `c007`): a swap collapses the bone of the
  game's element 11 instead (`HiddenPartElement`), so the claw takes the sleeve's place rather than being hidden
  (B302's hide is gone).
- CLI: `--yuna-outfit=ffx|x2|wedding` (alias `--x2-yuna=...`; bare `--x2-yuna` is FFX-2), `--x2-rikku[=on|off]`,
  `--no-x2-data`. A command-line value locks the row.

## Self-test & verification

- EditMode tests: `tools/unity.sh test EditMode "ModelDetail|ModelRetarget|ProceduralBlink"`.
- Live jaw correlation, cloth/hair transfer, and 60 fps capture check: `--selftest-hd-faces` (`HdFacesSelfTest.cs`).
- Live capture / live toggle / 20-room leak probe: `--selftest-model-detail` (`ModelDetailSelfTest.cs`).
