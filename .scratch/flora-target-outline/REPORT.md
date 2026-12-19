ready 4b3ae959e

# B563 flora-target-outline

The four shaders that replace ClassicMap (`FloraLakeMap`, `FloraMossMap`, `FloraPathMap`, `FoliageMap`) UsePass ClassicMap's `TARGETMASK` and `TARGETID`. ClassicMap was not edited. An include-only program is dropped (Unity reads `#pragma` before expanding includes), so UsePass, not four copies. `MapTargetPass.hlsl` is gone.

The other flora shaders' loose Properties floats sit in `ClassicSurface.hlsl`'s one `UnityPerMaterial` buffer. Textures, structured buffers, `_InstanceBase`, vine MPB floats, `_FoliageGrassDebug` and `_HeroToWorld` stay outside.

`FloraLakeTests.MapReplacingShadersHaveClassicMapTargetPasses` requires those passes on every ClassicMap replacement. Classic/Water is an early return in `MapSurfaces.Of`, not a replacement, so it is not in the census. PathReliefBake does not copy ClassicMap.

This stayed in shaders and C#. It needs engine shader passes, so Lua does not fit.

## Checks

`tools/unity.sh check` EXIT:0 on the pre-UsePass tree. The final tree compiled in the linux64 build: `FFXU build linux64: Succeeded (0 errors)`. The wrapper printed EXIT:1 because `[[ -n $remote_host ]]` fails when the host is empty; ffxu-dev `9b1beccbd` (in this merge) fixes that. Player synced as `9ae86c2ca` before the merge. The merge does not touch shaders, so it was not rebuilt.

EditMode filter: 233/233 twice (remote `.scratch/unity-EditMode.xvFLFx3S.xml`, local `.scratch/unity-EditMode.i5YmxksG.xml`). `check-test-filter: ok` after the merge.

Sweep `7 15 27` on x-left: 3/3 self-checks PASS, 3 exact map/update matches, median / worst mean RGB 6.891 / 9.293. Classic verified.

## Live

After shots only. A paired before is another full shader compile, so it was not rebuilt. B558's published SetPass is a different player, not a before.

Kilika `--devsave=15 --battle=10,0,0`: log level `/btlmap/klyt/klyt00_a/`, self-test PASS (lulu). Shots `.scratch/flora-target-outline/shots/kilika/kilika-lulu-remastered.png` and `kilika-lulu-classic.png`. Not judged.

Lake `--devsave=58 --battle=40,0,1`: log level `/btlmap/maca/maca00_a/`, self-test PASS (rikku). Shots `.scratch/flora-target-outline/shots/lake/lake-rikku-remastered.png` and `lake-rikku-classic.png`.

SetPass, klyt00, `--devsave=15 --foliage-cost=6`: off draws 1033 setpass 557; r6 1266/561; +moss 1246/565; +detail 1250/565. Main-work about 5.4-5.7 ms. Not exclusive, so the gap is not a cost claim.

## Choices

Field flora is parked on `/btlmap/` (B427), so these battle grounds are ClassicMap, not the flora map shaders. The outline self-test does not move the camera behind ground. The outline draws battlers and Z-tests scene depth; UsePass alone does not change those draws. If a later look shows an outline through flora ground, the next step is drawing map occluders through TargetMask.

The named x-left EditMode PID was already dead. The build holding the local slot was stopped so EditMode could run locally, as asked. Local memory was about 19 GB free.
