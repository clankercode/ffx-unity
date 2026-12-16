# B451 navmap-radar-smooth: the airship NavMap radar animates smoothly and at its ×1 speed

Owner request, 2026-12-16 (screenshot only, no report folder): `.scratch/owner-2026-12-16d/navmap-radar.png` (the red
square, bottom left of the airship destination screen `hiku21`/`hiku22`, the NavMap):

> "In the airship select menu UI, this animation (red square bottom left) runs at 30fps and looks a bit janky. It
> should run at whatever fps we run at, nice and smoothly, and it should run at a speed independent of the game's
> current runspeed (similar to how the world map rotates at a speed independent of game speed)."

## What is known

- The NavMap is a 2D UI-prerender room drawn by `Runtime/MapLayers.cs`. B380 airship-navmap
  (`.scratch/landed/airship-navmap/REPORT.md`) fixed its widescreen layout and made the globe's orbit camera turn at
  ×1 whatever the game speed (`native/ffx-unity-core/src/orbit_camera.rs`). The radar is in the left-column layers
  (`pxMin < 150`: "left buttons/HELP bar/radar/list rows").
- 2D layers animate in two ways; find which one the radar uses before changing anything:
  1. **Texture animations** (B19 room-animations, `Runtime/TextureAnimations.cs`): frames come from the game once per
     update (`FfxGame.TextureAnimationsInto`); B59 added a smoothed playhead that blends frames above ×1
     (`BlendWeight`, `Step(Time.unscaledDeltaTime, RunningSpeedNow, held)`).
  2. **Map-part / layer transforms set by the event script** (rotation, frame, colour per game update), drawn as-is
     each update. These step at 30 Hz and speed up with the game.
- FFXU's ×1 mechanisms: B43 always-1x, B170/B177 minigames-1x, B331 light-flicker-1x, B380's orbit camera. Smooth
  between updates: B36 smooth-3d, B27 game-frames, B146 follow-smooth.

## Do

1. Find what drives the radar (layer ids, the script lines or animation names, rotation vs frame swap). Write it in the
   report.
2. Make it draw at the display rate: interpolate between the game's last two states (rotation angle, or a blended
   frame), never a 30 Hz step.
3. Make its speed ×1 in real time whatever the game speed (×2/×3/×4 must look the same as ×1), the same way the globe
   does. Don't change any other layer's timing.
4. Fix the class: list the other 2D UI-prerender rooms with the same kind of looping UI animation (census of the
   driver you found) and apply the same path where it is the same code. Say which ones in the report.
5. Classic and Remastered both. A test that fails first: the interpolation/×1 rule as a pure function.

## Checks

- `tools/unity.sh check`.
- `tools/unity.sh test EditMode "MapLayers|TextureAnimation|NavMap|Airship|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/navmap-radar-smooth`, developer save 108 (B380's NavMap save) and
  `AirshipLanguageSelfTest`'s `--airship-navmap-probe`: a 60 fps clip of the radar at ×1 and ×3, plus the radar's
  angle (or frame) per drawn frame at both speeds, showing one rate and no 30 Hz steps. Cost line.
- Native checks if native changes (`tools/native.sh clippy`, `test linux`, `build linux`, `install-unity linux`).

Runner: glm-5.3-flash (owner's suggestion); review glm54 medium.
