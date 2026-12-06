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
  counterparts (`c101`–`c108`, 1.53x–2.38x triangles, 2048² textures) using 5-pass bind-pose GLB skeleton retargeting
  (`ModelRetarget.cs`, zero-GC Burst `PoseJobs.cs` offsets).
- **Battle always uses normal battle models** (`Snapshot.World.Battle || IsBattleLevel`). Cutscenes that already
  request `c10x` keep their own pool key and full native facial/cloth animation.
- Handles B90's three compatibility gaps on swapped `c00x -> c10x` field actors:
  1. **Cloth (`HighDetailClothDrape.cs`):** single-bone horizontal protruding cloth strips (e.g. Yuna's earring and
     obi tassels, Auron's straps) are draped downward into a natural static rest pose; multi-bone animated chains
     (Lulu's braids, Rikku's scarf tails) stay bone-driven.
  2. **Blinking (`ProceduralBlink.cs`):** lightweight procedural eyelid-bone blink on `c101`–`c105` and `c108`
     (`c107` Rikku already uses `txAn`; `c106` Lulu is omitted because her right upper eyelid bone carries near-zero
     vertex weight in the game's HD mesh).
  3. **`HiddenParts` (`ModelDetailSettings.RemapHiddenPartsMask`):** maps `c001 -> c101` head/body bits and avoids
     forwarding incompatible arm/skirt/accessory toggle bits to `c102`–`c108`'s unified body model id.
- CLI override: `--high-detail-field-models=on|off` (alias `--high-poly-models=on|off`).

## Self-test & verification

- EditMode tests: `tools/unity.sh test EditMode ModelDetailTests`.
- Live capture / live toggle / 20-room leak probe: `--selftest-model-detail` (`ModelDetailSelfTest.cs`).
