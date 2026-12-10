ready 698129c6

All four built. Compile, tests and sweep at 698129c6; cost runs at 21f2efd3 (the merges since
brought B217's files and docs only).

**Causes and fixes**
- (a) Each 2D-room tick read `ffxu_layer_states` and reset every layer's block and `enabled`
  (base `MapLayers.cs:303,314`). The plug-in counts its changes (`layer_state.rs:247-298`,
  `abi/layer_state.rs:36`); `RefreshStates` (`MapLayers.cs:346-363`) asks once a game update,
  reads only after it moved, setting a block only for a state the renderer was not given
  (`:335`).
- (b) Without states an overlay's layers stay undrawn (`MapLayers.cs:325`; base `:304` drew
  them; seen live: bsil00, kino04); one warning a run (`MapLayers.cs:406-413`).
- (c) `LayerVariant` notes the depth write in tag `FFXU.LayerDepthWrite`
  (`ClassicMaterials.cs:242-253`); `LayerPass` puts it back (`:278-280`).
- (#67) Layers tick without a game camera too (`StateView3D.cs:362-369`), in the snapshot's
  layer window (`MapLayers.cs:316`, `381`); the 3D rebuild still waits (`:417`). Camera
  valid in all 20 logged room loads (`room-loads.txt`);
  `ffx: 2D layers: N frames without a game camera` says otherwise.

**Checks** (`.scratch/maplayers-cost/`)
- `tools/native.sh` clippy, test (2 new), build, install (`native.sh`; `native-chain3.out`):
  505 + 16 passed, 0 failed, 4 ignored.
- `tools/unity.sh check`: compile ok, no new warnings (`check-10.log`).
- `tools/unity.sh test EditMode "MapLayers|Water|Overlay|Room|LayerVariant"` (6 new,
  `MapLayersTests.cs`): 314 passed, 0 failed, 4 ignored (`test-7.xml`).
- `tools/xleft.sh sweep 7 15 27 18 45 52`: 6/6 PASS, 6 exact, median / worst 7.293 / 9.223
  (`sweep-merge.log`).

**Cost** (x-left `--exclusive`, mean / p95 ms, `cost.txt`; before: base plus probes, fb4a487d;
after: 21f2efd3)

| room | | main work less wait | render | GPU | GC KB/frame |
|---|---|---|---|---|---|
| bsil00 (7) | before | 3.522 / 4.879 | 1.066 / 1.439 | 2.853 / 3.848 | 0.645 |
| | after | 3.502 / 4.925 | 1.063 / 1.468 | 2.849 / 3.802 | 0.645 |
| kami01 (52) | before | 3.853 / 5.697 | 0.663 / 0.903 | 1.897 / 1.929 | 0.521 |
| | after | 3.809 / 5.602 | 0.669 / 0.898 | 1.917 / 1.948 | 0.503 |

Frame times: within run-to-run spread. Path itself, same frames: `layers/states`
3.8 → 0.2 µs (bsil00), 8.0 → 0.3 µs with `layers/blocks` 3.4 → 0 (kami01).
GPU during the run: others at most 1.3%. Left out: two runs that met another player
(`bench-after*-d7.log`).

**Not run:** an old plug-in (rule test only); a drawn overlay scene (no developer save
reaches one): (b) live as above, (c) by test.

**Owner check:** S.S. Winno and S.S. Liki travel-map cutscenes: the translucent route map
fades in and draws as before.

**Next:** alpha and transform in ffx-state's `Layers` snapshot retire that reader.
