# B563 flora-target-outline: battle target outlines behind lake, moss and path ground

BACKLOG B558 follow-up (d): the four flora map shaders (`FloraLakeMap`, `FloraMossMap`, `FloraPathMap`, the foliage
map shader) lack ClassicMap's `TargetMask`/`TargetId` passes (`BattleTargetOutline.cs:54`), so a battle target behind
lake, moss or path ground may show its outline through it. Also follow-up (c): nine other flora shaders keep
per-material floats outside `UnityPerMaterial` (SRP batching).

## Read first

- BACKLOG "B558 lake-gpu-cuts" entry; `Runtime/.../BattleTargetOutline.cs`; ClassicMap's shader and its
  TargetMask/TargetId passes; the four flora map shaders under `Resources/`.

## Do

1. Give each flora map shader the same TargetMask/TargetId passes ClassicMap has (shared include, not four copies),
   so the outline sees the ground as ClassicMap ground. Fix the class: every shader that replaces ClassicMap on map
   geometry (grep for copies made from ClassicMap materials).
2. A test that every map-replacing shader has the passes ClassicMap has (shader-pass census).
3. Live: a battle on lake ground (Macalania lake, developer save) and one in Kilika woods (moss/path) with a target
   partly behind ground: outline correct, before/after shots.
4. Follow-up (c): move the loose per-material floats of the other flora shaders into `UnityPerMaterial`; SetPass
   counts before/after in one room.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Flora|Foliage|BattleTarget|Outline|AllocationWindowsRuleTests"`
  with `tools/check-test-filter.py`. Sweep `7 15 27`. Classic unchanged.
- Live runs: `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/flora-target-outline`, developer saves only.

## When done

`.scratch/flora-target-outline/REPORT.md`, first line `ready <sha>` or `blocked <sha>`.
