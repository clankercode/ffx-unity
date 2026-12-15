# B382 party-chooser-poses: the party chooser's poses, order and FFX-2 Yuna/Rikku

Four owner reports about the party chooser (B150 party-picker, Triangle menu, and the swap-party avatar). Read only
their text and screenshots; never load or copy a report's saves:

1. `.scratch/owner-2026-12-14-c/reports/2026-12-14_1139_mtgz06/`: "tidus could be facing the camera more, and each
   character when selected/highlighted should be drawn in front of it's neighbours".
2. `.scratch/owner-2026-12-14-e/reports/2026-12-14_1808_lmyt00/`: "yuna and rikku on this screen (party chooser)
   should use the ffx idle animations + have their ffx weapons. ... we should be sure that rikku's pose isn't too
   immodest (as it might be considered now)."
3. `.scratch/owner-2026-12-15/reports/2026-12-14_2240_sins02_a/`: "yuna and rikku's ffx-2 model in the swap party
   avatar is using their ffx-2 idle battle anim instead of using the ffx idle battle anim + showing their weapons
   (like for the other characters)".

## What is known

- The chooser stage: `Runtime/UI/PartyPicker/` (`PartyPickerStage.cs`; B150, B260 picker-framing, B252 menu-models,
  B277 party-bars). The FFX-2 models for Yuna/Rikku come from B302 x2-models (`docs/lanes/briefs/B302-x2-models.md`,
  `Look/ModelDetail/`, `StateView3D`, `UserSettings`): they are FFX-2 meshes on FFX-2 skeletons with FFX-2 clips.
- Other characters in the chooser play their FFX battle idle and hold their FFX weapon (B284 reserve-weapons for
  weapons). FFX-2 Yuna/Rikku play FFX-2 idles and hold nothing.
- The FFX idle on an FFX-2 skeleton needs a retarget (B172 anim-clip-overrides, B176/B203 retarget). If a clean
  retarget isn't possible, say so and use the closest FFX-2 standing idle that reads as the FFX one, with the
  weapon attached to the FFX-2 hand bone.

## Do

1. **Draw order:** the highlighted character draws in front of its neighbours (sorting, depth offset or layer), with
   no change to the others' look; works with mouse hover, keys and pad.
2. **Tidus faces the camera more:** turn his chooser pose towards the camera (a per-character yaw in the stage's
   layout, not a change to the model); check the others don't need the same.
3. **FFX-2 Yuna and Rikku:** in the chooser and the swap-party avatar, play the FFX battle idle (retargeted) and hold
   their FFX weapon, like the others. Rikku's pose reads modest from the chooser camera (no low camera angle up a
   skirt, no pose that reads as suggestive); say what you changed and why.
4. **The class:** every other screen that shows a party model posed (Formation B117, Status/Aeons pages, the menu
   models B252, the results screen) uses the same rule for FFX-2 Yuna/Rikku; list each and fix those that share the
   code.
5. Tests that fail first (the draw-order rule, the per-character yaw, the idle/weapon choice for FFX-2 models).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "PartyPicker|Formation|Portrait|ModelDetail|MenuModels|AnimClip|Reserve"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/party-chooser-poses`, developer saves only (one with the full
  party; turn the FFX-2 models on with the setting): pictures of the chooser with each character highlighted in both
  looks, with FFX-2 models off and on, and the swap-party avatar. Look at every picture yourself and say what it
  shows.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/party-chooser-poses tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Not this lane

- Cloth physics on Yuna's FFX-2 skirt and her battle hands (task #302); her hair transparency.
