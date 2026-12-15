# B426 menu-models-sharp: party chooser characters fuzzy; Tidus still turned away

Owner reports, builds 198 and 200, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16a/reports/2026-12-16_0040_nagi07/` (Calm Lands gorge, `nagi07`, Sphere Grid › Choose a member, build 198): "These
   characters are a bit fuzzy still. Do we render them at a smaller resolution or something?"
2. `.scratch/owner-2026-12-16a/reports/2026-12-16_0051_nagi07/` (same room, Abilities › Choose a member, build 200): "on the party member chooser,
   the others are facing the camera but tidus is not."

## What is known

- `Runtime/UI/PartyPicker/PartyPickerStage.cs` draws the models into an offscreen canvas and atlas (`_canvas`,
  `_atlas` RenderTextures, MSAA from `PortraitOutlineMask`); size, MSAA, upscale, mips or filtering may make them
  soft at 2394×1347.
- B382 party-chooser-poses (000997405, in builds 198 and 200) capped Tidus's yaw (`MaxInwardYawFor("c001") = 48°`,
  `CharacterYawOffset -8°`). In 0051 Tidus is in slot 0 and still three-quarter turned (sword out to the left);
  in 0040 he is in the last slot, also turned. The owner wants him facing the camera like the others: drop the
  foreshortening yaw for him and fit his sword by scale/framing instead.
- B150 party-picker, B252 menu-models.

## Do

1. Render the chooser models at the screen's pixel size (or higher with a proper downsample); measure sharpness
   against an in-world close-up; keep the cost small.
2. Every member faces the camera in every slot; long weapons fit by framing, not by turning.
3. Tests that fail first: atlas cell size ≥ drawn size at 2394×1347; Tidus's yaw within the others' range.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "PartyPicker|Portrait|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/menu-models-sharp`: chooser pictures at 16:9 1080p and 1440p,
  21:9, before/after 1:1 crops; Tidus in first and last slot; cost before/after.

Runner: agy Neon.
