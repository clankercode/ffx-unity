pending e83fc9869

Draft, not ready. Unity check, EditMode, the sweep and the live shots stay pending until the lead says to merge `ffxu-dev` and run them on x-left (`FFXU_UNITY_HOST=x-left`), after B556. This machine is under 10 GB available, so no Unity job was started here.

## Done (e83fc9869)

The four shaders that replace ClassicMap on map geometry (`FloraLakeMap`, `FloraMossMap`, `FloraPathMap`, `FoliageMap`) each have ClassicMap's TargetMask and TargetId passes. The program is one include, `Shaders/Resources/MapTargetPass.hlsl`, not four copies. `ClassicMap.shader` was not edited, so Classic stays the source of truth.

The nine other flora shaders' Properties floats now sit in `ClassicSurface.hlsl`'s one `UnityPerMaterial` buffer. A second buffer is illegal. Instancing offsets, textures, structured buffers and per-draw blocks that are not Properties stay outside (`_InstanceBase`, the vine MPB floats, `_FoliageGrassDebug`, `_HeroToWorld`).

`FloraLakeTests.MapReplacingShadersHaveClassicMapTargetPasses` reads `MapRenderer`'s family list and every Look script that copies a Resources shader onto a classic material, and requires those shaders to have ClassicMap's passes via the shared include. A bake shader that does not copy the classic material is not in that set.

This stayed in shaders and C#. It needs engine shader passes, so Lua does not fit.

## CBUFFER (re-checked, no Unity)

The four map shaders declare no `UnityPerMaterial` of their own and no loose float uniforms. Each forward pass includes a surface file that includes `ClassicSurface.hlsl`. Each target pass includes `MapTargetPass.hlsl`, which includes the same file. One buffer, same member order, including the B563 floats after `_FloraLakeMat, _PathReliefScale`. The nine other shaders include that same file and add no second buffer.

## Pending

- `tools/unity.sh check` — pending
- EditMode `Flora|Foliage|BattleTarget|Outline|AllocationWindowsRuleTests`, after `tools/check-test-filter.py` — pending
- Sweep `7 15 27` — pending
- Live before/after: a battle on lake ice (map 164, `maca00`; save 58 is not cited until the log shows that room) and Kilika woods (developer save 15, battle `10,0,0`). Shot paths will be listed here. Pictures are not judged.
- SetPass before/after in one room (the foliage cost line `draws N, setpass N`) — pending
- Merge `ffxu-dev` before the ready line — pending

## Choice

A shared HLSL include, not UsePass and not four pasted passes. ShaderLab does not expand an include of Pass blocks, so each shader keeps ClassicMap's Cull / ZTest / ZWrite and the include is the program. The outline draws battler materials and Z-tests the scene depth; the passes are what the brief asked for, so that ground is ClassicMap ground to the outline. If the live shots still show a bleed, the next step is drawing those map occluders through TargetMask. That choice will be written here, not asked of the owner.
