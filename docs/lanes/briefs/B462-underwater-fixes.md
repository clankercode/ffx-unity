# B462 underwater-fixes: camera water overlay misplaced after free cam; KO bodies drift with currents; KO eyes

Owner reports, build 206, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or
copy a report's saves.

1. `.scratch/owner-2026-12-16f/reports/2026-12-16_1054_slik11/` (Calm Lands arena, underwater battle vs Shinryu): "the
   water effect over the camera is behaving oddly after going into free cam. In the normal game camera, i can now see
   the water effect camera overlay in front of the camera -- it moves from the correct position if i go to free cam
   them back to game cam. [...] changing back to game camera makes the over-cam effect semisphere transition forward
   (in the direction of the camera) easing to somewhere in front of the camera."
2. `.scratch/owner-2026-12-16f/reports/2026-12-16_1051_slik11/` (same battle): "when ragdolls have their eyes open it's a
   bit odd looking [...] maybe we can figure something better out if closed is an option? Also, rikku is floating here
   in water (good) but seems to be static now (less good). Ragdolls in the water should sort of be slowly pushed and
   rotated and things by the underwater currents. maybe when big attacks land near by there can be like a little
   delayed perterbation as the vorticies and eddies and whatever move through the water."

## What is known

- 1: `Runtime/Look/Underwater/UnderwaterRuntime.cs` (R8, B93, B381) and the camera modes in
  `Runtime/Cameras/CameraModes.cs` (Free/First/Third). The overlay is likely placed from a smoothed or cached camera
  pose that is not reset on a mode switch, so it eases from the free camera's pose to the game camera's.
- 2: KO bodies: B345 ragdoll-float, B425 ko-body (`Runtime/Cameras/KoFraming.cs`, ragdoll code under
  `Runtime/Animation/`); `--ragdoll-cost` lying phase waits `Medium.Settle` in water. Eyes:
  `Look/ModelDetail/ProceduralBlink.cs` (can it hold the lids shut?). The underwater current surge field exists for
  flora (BACKLOG near line 3807: "underwater current surge field").

## Do

1. The overlay is attached to the camera actually drawing, with no ease across a camera-mode switch (and across any
   camera cut). A test that fails first on the switch.
2. Floating KO bodies keep moving: slow drift and turn from the same current field the flora uses, and a delayed
   push from big hits nearby (a travelling disturbance). Bounded, cheap, smooth at every speed. Settled dry-land bodies
   are unchanged.
3. KO bodies close their eyes (lids shut through the blink path, or the closed-eye face if the model has one), every
   party model incl. HD and FFX-2 costumes; open again on revive.
4. Tests that fail first where the rules live; clips for 2 and 3.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Underwater|Ragdoll|KoBody|KoFraming|ProceduralBlink|CameraModes|FreeCamera|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Clips (60 fps) with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/underwater-fixes`, developer saves only: an underwater
  battle with a KO (`--battle` on a devsave at an underwater fight), game cam → free cam → game cam. Cost of the drift
  (main thread, mean + p99).
