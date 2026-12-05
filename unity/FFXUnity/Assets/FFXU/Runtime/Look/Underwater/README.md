# Underwater (lane R8)

FFXU's own underwater look for the Remastered look. Under water, the game lays an overlay over the whole screen: in
underwater battles, in some cutscenes, and at Baaj with the Sahagin. In Remastered that overlay goes, and FFXU's own
look takes its place: caustics on the world, depth fog whose colour falls off over distance, light shafts from the
surface, drifting motes and a gentle refraction wobble. Classic keeps the game's overlay exactly as it is.

Nothing here reads the game's files: every pattern is computed (FFXU's caustics field, sines and hashes).

## What the game's overlay is

The probe (`--underwater-probe`, below) logged every screen layer and every effect draw covering more than a quarter
of the view, in the Besaid underwater fight (dev save 7, formation 3) and at Baaj with the Sahagin (the owner's save
30). It showed that the overlay is **map effects**: sheets the game draws over the whole view, with stable ids
(`level-fpN`, as `EffectView` names them):

| Where | Effect | What it is |
| --- | --- | --- |
| Besaid underwater fight (`btlmap/cdsp/cdsp00_a`) | `cdsp00_a-fp1` | a 128×128 sheet over the whole view, alpha blended (the murk) |
| | `cdsp00_a-fp0` | a 128×128 sheet over the whole view, additive (the light) |
| Baaj (`bjyt02`) | `bjyt02-fp22` | a 256×128 sheet over about a third of the view, alpha blended (the grey haze) |

Leaving each out (`--underwater-skip=ID,...`) and comparing the pictures confirmed it: without `bjyt02-fp22` Baaj
loses its grey haze and nothing else; the bubbles (other `bjyt02` effects) and the Sahagin scene's own effect
(`magic-0176`) stay.

It is not the field's distortion grid (`yiScreff`), though that was the first guess. In the fight the grid is not
shown at all. At Baaj and in the other swimming rooms (`bsil00`) the grid is shown with a plain white tint (alpha 0):
the swim ripple, a gentle bend of the picture. The same grid is the game's heat haze in hot rooms. It stays in both
looks.

## How FFXU knows the scene is under water

From the game's own flags, which the native battle view (`ffx_unity_battle.h`, FXBV) carries in and out of battles
in header byte 50, `0x80 | bits` (0 from a library before this lane):

| Bit | Flag | What it says |
| --- | --- | --- |
| 1 | `MsBattleWater` (`g_BtlUnderwater`, `0x0112c9ce`) | the battle is under water (the formation's byte 3); counted only while a battle runs |
| 2 | `g_AtelInWater` (`0x01326b83`) | the field: the map's flag, or the camera below the room's water level (`AtelUpdateWaterStatus`) |
| 4 | save event `+0x28` | "in water", set by the events (`Atel_SetEventWaterFlag`) |
| 8 | save event `+0x29` | the map's underwater flag |

In a battle, bit 1 decides; outside one, bit 2. Bits 4 and 8 are carried for the probe and later use. A short
hold (0.35 s) keeps a missing update from flickering the look.

### The search for a field state, and the list as a fallback

Battles have a clean flag (`MsBattleWater`). For the field and cutscenes the candidates were:
- `g_AtelInWater` (`0x01326b83`): `AtelUpdateWaterStatus` keeps it, from the map's flag (`yiGetMapStatus`, save event
  `+0x29`) outside battles, or the camera's height against ctrl work 0's water level (`+0x208`).
- the save event's `+0x28` ("in water", `Atel_SetEventWaterFlag` from an event's work byte or `g_AtelInWater`) and
  `+0x29` (the map's flag).
- `MCFP_IN_WATER` (`0x01326cf0`, `AtelSetMCFPInWater`): four words the scripts set; not read (no clear meaning).

At Baaj (owner save 30, `bjyt02`) the probe showed these flags at 0 for most of the scene: bits 2 and 4 come on for
about a seventh of it, during the opening, and stay 0 while the player swims, while the game draws its underwater
overlay all along. So the field's flags don't cover Baaj, and the list of overlay ids stays as the fallback, in one
table (`UnderwaterSense.Overlays`, a comment naming each map): a listed overlay drawing counts as under water when the
flags read dry. The swim ripple (the distortion grid with its white tint) counts only with an older library that has
no byte 50, never alongside the flags, because the same grid is heat haze in hot rooms.

The room's water surface (foliage's water finder, `FoliageRuntime.WaterLevel`, R6) is read when the room has one, to
fade the surface light with depth below it.

## How the overlay is hidden, Remastered only

`EffectDrawView.Build` counts the listed overlay effects as it builds the frame's draws and leaves them out while
`UnderwaterRuntime.Replaces` is true: Remastered, with the look on (Settings › Graphics › Underwater: On, the default;
or `--underwater=on`). A listed overlay drawing is itself a sign of water, so whenever one is hidden the look is on in
its place. Under the Classic look (`--look=classic`, the sweep)
`UnderwaterRuntime` is never created, so `Replaces` is always false and every draw is as before. With the setting
Off, the same holds in Remastered. The distortion grid is never touched.

## The look

One full-screen pass (`Resources/UnderwaterLook.shader`, pass 0) runs after the world's geometry and the footprints,
and before the game's Main effects. The game's own bubbles, spells and particles therefore still draw on top, as they
did over the classic overlay. It reads the world's colour (a copy) and depth, rebuilds each pixel's world point, and
writes the result back. A second draw in the same pass (pass 1) adds the motes. The look eases in and out over a
quarter of a second.

| Part | How | Cost target (1080p, test-box) |
| --- | --- | --- |
| Caustics on the world | FFXU's caustics field (`Look/Caustics/Caustics.hlsl`) at each pixel's world point, projected along the light's direction, on surfaces facing the light (the normal from the depth's slope), fading with depth below the surface. Map and characters alike | in the pass: about 0.1 ms |
| Depth fog, colour falling off | Each channel absorbed at its own rate with distance (red first, then green; blue carries furthest), towards the water's colour. Clear for the first 6 m and eased in over the next 6 m, so the fighters near the camera keep their warmth and contrast | in the pass: a few instructions |
| Light shafts | A 6-step march (10 before the cost trim) along the view ray through slowly drifting columns of light that run along the light's direction, dimmer with depth and distance | in the pass: about 0.2 ms |
| Drifting motes | 320 instanced quads in a box that follows the camera, each on its own slow path upward, twinkling, depth-tested against the world | about 0.05 ms |
| Refraction wobble | The picture and its depth read through a slow, small (0.2% of the height) sine bend | in the pass |
| In all | One copy of the picture, one full-screen pass, one instanced draw | **under 0.6 ms** at 1080p; the budget is a guide |

Caustics went into the screen pass rather than a keyword in `ClassicSurface.hlsl`, for three reasons:
- the pass lights the map and the characters alike, with no change to their materials;
- it keeps clear of the shadows lane's lines (R7) in that file;
- Classic compiles nothing new.

### Smooth at every frame rate and speed

Every moving term (the caustics' clock, the shafts' drift, the motes' paths and twinkle, the wobble) is a function of
one time: the game's clock, interpolated between its updates (`EffectClock`, as the recreated effects use). At
60, 144 or 240 frames a second each frame shows a new moment, never a 30 Hz step. At ×2 the water moves twice as fast,
and while the game is paused or a menu holds it, the water holds still. Only the ease in and out runs on real time, so
a menu over a paused game still finishes it.

## What stays the game's

- Its bubbles, spells and particles (the effect draws), drawn on top as before.
- Its fades and colour filters (`ScreenFadeView`, `ScreenFilterView`).
- The distortion grid in every use: the swim ripple under water, heat haze elsewhere.
- The world's own materials and lighting: the look is drawn over them, never into them.

## Settings and flags

- Settings › Graphics › **Underwater: On / Off** (`UserSettings.Underwater`, On by default). On: FFXU's look under
  water in Remastered. Off: the game's overlay. Under `--look=classic` it reads "Off (classic look)".
- `--underwater=off|on`: the setting for one run (before-and-after pictures).
- Dev builds: `--underwater-probe` logs the frame's screen layers once a second and whenever they change (the fade,
  the grid and its tint, the filters, every effect draw over a quarter of the view, the water bits).
  `--underwater-skip=ID,...` leaves effects out by id (to find an overlay). `--underwater-debug=1|2|3` shows
  the rebuilt world point, the normal, or the caustics alone. `--selftest-underwater` is the live check (below).

## Files

| File | What |
| --- | --- |
| `UnderwaterRuntime.cs` | The setting, the hide, the pass, its clock and its ease |
| `UnderwaterSense.cs` | Whether the scene is under water: the game's flags, the drawn overlay as a fallback |
| `UnderwaterParams.cs` | The look's numbers and the caustics' pattern |
| `Resources/UnderwaterLook.shader` | The full-screen pass and the motes |
| `UnderwaterProbe.cs` | `--underwater-probe` (dev builds) |
| `UnderwaterSelfTest.cs` | `--selftest-underwater` |

## Evidence

- Probe logs: the fight shows `cdsp00_a-fp0`/`fp1` over the whole view and no grid; Baaj shows `bjyt02-fp22` and the
  white swim grid.
- Baaj, the game's overlay / `bjyt02-fp22` left out / FFXU's look: leaving that one effect out takes away exactly
  the grey haze. Pictures and 60 fps clips are in the lane's report.
- `--selftest-underwater` (dev save 7, the underwater fight), on local-box, 2026-12-06:
  - Remastered: in 626 of 626 frames the overlay was left out and the look was at full strength; the clock had no
    repeats or jumps; paused drift 0.00 ms; sense "battle".
  - `--underwater=off`: the overlay was drawn in all 623 frames, with no look.
  - `--look=classic`: the overlay was drawn in all 628 frames, with no runtime.
- Baaj (owner save 30, `--selftest-game-frames`, ×1 at 60 fps): On, Off and Classic all PASS at 59.8 fps. The sense
  read "overlay" or "field" for the whole scene.
- Cost on test-box, exclusive, 1080p, 8 s a phase, uncapped, 6 shaft steps:
  - GPU mean 1.832 → 2.262 ms (+0.429), p95 1.862 → 2.826 ms;
  - frame mean 3.394 → 3.389 ms, p95 4.962 → 4.784 ms.
  - With 10 shaft steps it was +0.563 ms.
- The fog starts at 6 m, because at 1.4 m the fighters close to the camera lost their warmth and contrast against
  the game's look.
- Sweep (7, 15, 27, Classic): 3/3 PASS with exact map/update matches; worst mean RGB difference 9.165.
