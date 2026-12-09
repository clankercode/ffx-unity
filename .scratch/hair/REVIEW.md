review hair: land with follow-ups
5b512b96

Reviewer: Opus high (independent review of B185 hair, lane ready acc9b471, report aa273d68).
Merged ffxu-dev twice (557c75ac; d41e5251 with B188 look-switch-mesh, B190 speed-fixes). ffxu-dev has since
taken B181 (87cf3434); `git merge-tree` with it is clean (no conflicts).

## Findings and fixes (one commit each)

1. **Jelly fix bypassed at ×2/×4, under 60 fps and on hitches** (5f3a43a0).
   `Effects/ClothView.cs:622` (`UploadDisplacementGroup`): the B185 cluster filter only stepped when its last
   step was exactly the previous snapshot (`st.LastUpdate == prev.Update`). Whenever two or more game updates
   land between drawn frames (×2/×4, low fps, any hitch) it snapped every frame, so the raw PS2 displacement
   (the jelly the lane fixed) came straight back at speed. Now `ClusterFilterSteps` (`ClothView.cs:676`)
   bridges gaps up to 8 updates and `ClusterFilterResponse` compounds the per-update response over the gap,
   so ×4 matches ×1. Test `HairLaneTests.ClusterFilterBridgesMultiUpdateGapsAtHighSpeeds` (`:259`).
2. **Re-rented slot inherited the previous model's filter state** (d456e391, test d26fc29e).
   `_clusterFilters` is keyed by (slot, bone, cluster); a slot moved to another model instance (pool swap,
   F7 look switch, model-detail switch) eased out of the old model's offsets. The state now records its
   `ClassicLibrary.Instance` (`ClothView.cs:189`, `:609`, `:636`) and starts fresh when it changes. This is
   B188's merge note ("clear `_clusterFilters` per slot when ActorClothRevision changes") without snapping
   every frame while B188's revision is pending. Test `ClusterFilterStateResetsWhenTheSlotIsReRented` (`:281`).
3. **Merge with B188** (d41e5251): `ClassicLibrary.ApplyInstanceMeshes` (`ClassicLibrary.cs:504-516`) keeps
   B185's hair block, then `SwapSkinnedMesh`; `HairInfo`/`HairRenderer` are set only when the swap landed
   (a refused bindpose swap keeps the old mesh, which has no UV4/UV5 weights). Both `ClothView` field blocks
   kept (B188 `ResetBindings`/`NeedsRebuild` + B185 `ClusterFilterState`).

4. **Review bench seams, test-only** (721fbb9d, 5b512b96). `Look/Hair/PartyHairSelfTest.cs:95-120`:
   `--selftest-hair-cost` takes `--battle=F,G,N` (waits for the battle's models) and `--party=HEX`, so a
   three-member party battle can be benched (the lane's bench was 2 field actors).

## What I checked and found right

- **Stencil bit 128 (class fix):** set by ClassicCharacter/ClassicCloth UniversalForward (Ref 128, WriteMask
  128), cleared only by ClassicMap (WriteMask 128); ground shadow pass 0 tests ReadMask 128 Equal 0.
  Other stencil users: FfxuRoomFloor bit 64 only (no overlap), SMAA its own depth-stencil RT, renderer
  default stencil override off, portrait/outline/see-through/water/SSAO have no stencil state. Blended map
  draws (queues 2510, 2600+) also clear bit 128 but draw after the shadow pass
  (BeforeRenderingTransparents), so they cannot change it. Characters no longer receive ground shadows on
  their own pixels (that was the faceting/stipple); floors next to them still do.
- **Classic:** `PartyHairSettings.Enabled` false; mesh prep skipped when `LiveLook.ClassicOnly`; a live F7 to
  Classic keeps the cloned meshes but `_FfxuHairActive` is cleared to 0 (no motion, no draw change).
- **Leaks:** hair clones live in `_hairMeshes` per library entry and are destroyed in `Dispose`
  (`ClassicLibrary.cs:666-669`), the same lifetime as draped/smoothed meshes.
- **Zero GC / IL2CPP:** driver reuses one MaterialPropertyBlock, `HairColliders` is a struct, no LINQ, no
  closures, no reflection; `ResolveBones` reads `smr.bones`/`bindposes` (allocates) only on a model change.
- **Smooth motion:** driver uses blended `Snapshot.GameTime` (×1-×4, any fps), dt 0 while paused/Esc/frozen,
  holds during room loads, snaps on cuts and >0.35 s jumps.

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (merged head; again after 721fbb9d and 5b512b96).
- `tools/unity.sh test EditMode` with the prompt's filter plus `LookSwitch|MeshSwap`
  on the merged head: total 205, passed 202, failed 0, skipped 3 (census tests without `FFX_HD_CENSUS_DIR`).
  `HairLaneTests.ClusterFilterBridgesMultiUpdateGapsAtHighSpeeds` and
  `ClusterFilterStateResetsWhenTheSlotIsReRented` pass.
- Native build + install ok; `tools/unity.sh build linux64` Succeeded (0 errors).
- `tools/xleft.sh sweep 7 15 27` (x-left): 3/3 self-checks PASS, 3/3 exact map/update, 3/3 within 12/255;
  mean RGB diff 9.284 / 6.897 / 6.667.
- Live x-boss (all logs 0 exception/error lines):
  - devsave 7 ground shadows: PASS (casters=6, onBoxes=222, offBoxes=0, 7665 of 921600 pixels changed).
  - devsave 29 lchb08 Classic: PASS (0 swapped, globalClothSegs=2).
  - devsave 30 luca06 high-detail ×1: PASS, 4 swapped; c002 r=0.988, c005→c105 r=0.958 (cloth 2surf+3disp),
    c004 14surf eyeFix=2, c006 7surf+1disp; 453-frame clip.
  - devsave 73 Yuna Remastered ×1 `--hd-faces-allow-unswapped`: PASS (0 swapped, globalClothSegs=54); hair
    prepared on c002 (536 verts), c006, c003, c004; 357-frame walk clip.
  - devsave 73 Yuna Classic: PASS (globalClothSegs=54), no hair prepared.
  - devsave 30 luca06 ×4: FAIL on jaw lip-sync only, and the same on ffxu-dev HEAD (control below).
- **Control, luca06 ×4 on ffxu-dev HEAD** (published build 108 = 9eb82b20, read-only, synced to x-boss), same
  command (`--devsave=30 --speed=4 --hd-faces-warp=107,0 --high-detail-field-models=on --selftest-hd-faces
  --hd-faces-tap=2.5 --hd-faces-seconds=16 --hd-faces-clip=8`), two runs, then this lane again:
  | run | c005→c105 jaw r (lowMax / highMax) | c006→c106 slot 4 jaw r |
  |---|---|---|
  | ffxu-dev 108 #1 | 0.049 (136.93° / 6.31°) | 0.209 (22.87° / 5.10°) |
  | ffxu-dev 108 #2 | 0.087 (136.93° / 6.59°) | 0.401 (22.77° / 6.61°) |
  | lane #1 | 0.140 (134.73° / 5.99°) | 0.582 (22.67° / 6.31°) |
  | lane #2 | 0.047 (136.92° / 6.79°) | 0.333 (22.81° / 6.91°) |
  Both builds fail the same way, so it is B158's jaw check at ×4, not this lane (follow-up below). c002 passes in
  all four (r 0.97-0.99). The low model's jaw peaks at ~135° (a wrapped angle or a cut inside the window), and at ×4
  the 16 s window runs past luca06 into luca01 (the log loads luca01's map).
- **Cost** (x-left `--exclusive`, uncapped, ABAB off-1/on-1/off-2/on-2; main = main-thread work minus present
  waits; values ms, mean (p95)):
  - Ground shadows, devsave 7 Classic, true 1920×1080 (fullscreen; windowed clamps to 1861×1024), 6 casters:
    | | main | render | GPU |
    |---|---|---|---|
    | off (avg of 2) | 1.457 (1.725) | 0.585 (0.749) | 1.474 (1.502) |
    | on (avg of 2) | 1.508 (1.812) | 0.640 (0.816) | 1.557 (1.589) |
    | delta | +0.05 (+0.09) | +0.055 (+0.07) | **+0.083 (+0.087)** |
    Remastered with Shadows Off (1861×1024): GPU +0.035 (+0.11), render +0.02, main +0.01. This includes the depth
    copy `GroundShadowView.cs:619` `ConfigureInput(Depth)` forces; the pass registers only on frames with casters
    (`SetRegistered(built > 0)`, :419), so a room with no casters pays nothing. Under 0.3 ms: no fix needed.
  - Party hair in battle, devsave 12 `--battle=34,0,0 --party=01000405ff020306` (Yuna, Tidus, Wakka: 3 chains,
    FFX battles show three), 1920×1080:
    | | main | render | GPU |
    |---|---|---|---|
    | off-2 | 3.04 (5.08) | 1.23 (1.71) | 2.89 (3.36) |
    | on (avg of 2) | 3.08 (5.19) | 1.25 (1.76) | 2.96 (3.36) |
    | delta vs off-2 | **+0.04 (+0.11)** | +0.02 (+0.05) | +0.07 (0.00) |
    off-1 read 0.7 ms lower on main (2.37) because it ran in the battle's quieter opening; off-2 sits with the on
    phases. 2-actor devsave 7 battle (Garuda, 1861×1024): on minus off within ±0.1 on all three. Under 0.3 ms.


## Pictures and clips

- Lane `compare_lchb08_mid.png` (Classic, devsave 29): before, Tidus's arm and shoulders faceted and the hair
  stippled; after, smooth skin and hair, floor glyphs and floor shadow intact.
- Lane `compare_luca06_wakka_closeup.png`: Wakka's pompadour solid on the bandana, no torn top-left cards;
  Yuna's hair clean.
- Lane `yuna_walk_after_turn.png` (devsave 73): Yuna's bob sits on head and shoulders, no clipping; the
  camera is far, so the sway itself is hard to judge from it.
- My clips (x-boss, 60 fps): luca06 ×1 and ×4: Wakka's pompadour stays pinned, frame-to-frame difference median
  1.37 / p95 4.07 at ×1 and 2.44 / 7.15 at ×4 (×4 moves 4× as much game per frame); no pops in the strips.
  Yuna Remastered walk (devsave 73): the bob sits on her head and shoulders, no clipping through the face; the
  camera is far, so the sway is small on screen. A luca06 frame (`closed_c005.png`, wide shot): Wakka, Lulu,
  Kimahri and Yuna in the Luca square, pompadour solid on the bandana, Yuna's and Lulu's hair clean, ground shadows
  under each; too far to see the mouths, so the ×4 jaw result rests on the self-test numbers.

## Owner check

Remastered, High-detail field models on: watch Wakka in the Luca dock scene (luca06) at ×1 and ×4: his
pompadour should stay pinned to the bandana and move softly at both speeds, never wobble like jelly. Walk Yuna
around (any field) and turn: her bob should trail a little and settle without going through her face or
shoulders. Press F7 to Classic and back: hair motion stops in Classic and returns in Remastered. In Classic,
the Luca stadium pool scene (lchb08): Tidus's and Wakka's skin and hair smooth, no flat polygons or speckles;
ground shadows still on the floor.

## Follow-ups

- **B158 jaw lip-sync at ×4** (not this lane: ffxu-dev 108 fails the same way). `--devsave=30 --speed=4
  --hd-faces-warp=107,0 --high-detail-field-models=on --selftest-hd-faces --hd-faces-tap=2.5
  --hd-faces-seconds=16`: `c005->c105: jaw correlation r=0.049 < 0.85 (lowMax=136.93, highMax=6.31); c006->c106:
  jaw correlation r=0.209 < 0.85 (lowMax=22.87, highMax=5.10)` (108 #1). The low jaw's 135° peak points at an
  angle wrap or a cut mid-window, and at ×4 the window crosses into luca01; the self-test may need to stop at the
  room change or unwrap the angle before the high model is blamed.
- Census tests (3) skip without `FFX_HD_CENSUS_DIR`; run them once with the cache.
- The lane's Yuna clip is shot from far away; a close-up turn clip would judge the sway better.
- 144 fps and model-detail-switch smoothness were checked in code (blended `GameTime`, `ClusterFilterKeepsState`
  per model instance) and by the ×4 clips, not with a 144 Hz capture.
