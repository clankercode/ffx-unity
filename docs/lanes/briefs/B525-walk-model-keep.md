# B525 walk-model-keep: the walking model falls back to Tidus

Owner reports, build 231, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-17e/reports/2026-12-17_1923_sins04/` (Sin, City of Dying Dreams): "when opening chests and travelling on moving platforms
   and changing rooms and other things like this, the character model changes back to tidus. it'd be neat if it
   didn't do that."
2. `.scratch/owner-2026-12-17e/reports/2026-12-17_1940_kami03/` (Thunder Plains North): "Custom character models don't seem to work at all on the
   thunderplains".

## What is known

- Walk-model mod (B483, `StreamingAssets/mods/walk-model/`, `Runtime/.../WalkModel.cs`). B514 walk-model-yuna is in
  review and changes `WalkModel.cs`/`StateView3D.WalkPose.cs`: **start after B514 lands**.
- Likely class: the swap is undone whenever the game re-poses or re-binds the leader (event scripts that take the
  leader: chests, lifts, room entry), and Thunder Plains rooms (kami00-04) may load the leader another way (rebuilt
  3D rooms, R13?). Find each path that rebuilds the leader's drawn model and re-apply the walk model there.

## Do (fix the class, tests first)

1. List every path that rebuilds or hides the leader's drawn model; the walk model survives all of them (chest,
   moving platform, room change, cutscene end, battle return, look switch).
2. Thunder Plains: find why it never applies there and fix the cause for every room like it (a census over all field
   rooms: does the walk model apply?).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "WalkModel|Rooms3D|StateView3D|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live developer saves in sins04 (chest, platform), kami00/kami03 and one room change, stills before/after:
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/walk-model-keep`; sweep `7 15 27`.
