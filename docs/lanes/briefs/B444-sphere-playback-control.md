# B444 sphere-playback-control: Yuna's sphere at the Moonflow plays as a cutscene

Owner report, build 203, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16c/reports/2026-12-16_0658_mihn01/` (Mi'ihen Highroad, map `mihn01`, the field): "This cutscene, where is yuna's
   sphere playback, doesn't work right. it lets you control the player in a weird way and it doesn't control the
   camera like it should."

## What is known

- B275 sphere-playback drew the recorded-sphere scenes. This report is about control and camera: the player can
  walk during the playback and the camera isn't the scene's.
- Third-person and first-person cameras (B26, B41) and click-to-move (B70) take over when the game says the player has
  control; the snapshot says "the field (the player has control)", so the game's own flag may be set during playback.

## Do

1. Find how the game marks a sphere playback (worker, flag or camera mode) and treat it as a cutscene: no player
   control from FFXU, the game's camera. Do it for every recorded-sphere scene, not just this one.
2. A test that fails first on the rule that decides "cutscene", from a recorded snapshot.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Sphere|Camera|ThirdPerson|ClickToMove|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sphere-playback-control`, developer saves only (find one at or
  near a sphere playback). A clip of the playback.
