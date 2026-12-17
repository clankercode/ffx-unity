# B513 face-shadow-stripes: diagonal shadow lines over faces in Remastered

Owner reports, build 229, airship. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-17d/reports/2026-12-17_1601_ssbt01/` (Remastered, Tidus close-up) and `.scratch/owner-2026-12-17d/reports/2026-12-17_1602_ssbt01/` (Classic, same frame, no
   lines): "remastered has these weird shadow lines running from TL to BR (though angle is quite steep). we've
   previously tried to fix this unsuccessfully ... it's most obvious on faces." Runner: gpt-6.3-astra (owner's pick).

## What is known

- Character shadows: R7 shadows, B114 char-shadows, B158 hd-faces (key-shadow bias pinned in the shaders, c76e8ff18),
  B165 shadows-outlines, B124 SSAO normals, B143 faceted-models. Steep diagonal bands on curved skin look like
  self-shadow acne (depth bias / normal bias / cascade resolution) or SSAO banding; earlier tries didn't hold.

## Do

1. Find the cause with numbers: render the close-up with each pass off in turn (shadows, SSAO, contact shadows,
   outlines), then vary depth/normal bias and shadow resolution; measure the stripe contrast on the face.
2. Fix the class for every character face and skin at every camera distance, without peter-panning (shadow gap at
   contact) or losing the shadows the face should get. A test that fails first (a shader/param rule test plus a
   picture probe that measures the stripe contrast).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<real shadow/SSAO/face test classes>|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  and `python3 -I tools/check-test-filter.py`.
- Live on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/face-shadow-stripes`, developer saves only: before/after
  close-ups of three faces, a full-body shot and a contact shot; GPU cost before/after; sweep `7 15 27`.
