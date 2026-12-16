# Underwater (lanes R8 and B93)

FFXU's own underwater look for the Remastered look. Under water, the game lays an overlay over the screen: a murky
sheet and a sheet of light in every underwater battle, a haze at Baaj, a murk in Via Purifico. In Remastered those
overlays go, and FFXU's own look takes their place: soft caustics on the world, a light blue-green colour, fog only
beyond the scene's own distance, subtle light shafts and a few drifting motes. A battle stays as easy to read as on
land: its fighters keep full contrast, and the picture is never bent. Classic keeps the game's overlay exactly as it is.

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

### Every overlay (lane B93)

The owner saw the game's caustics sheet still drawn in the Sinspawn Echuilles fight (2026-12-06): R8 hid only the ids
it listed. Lane B93 probed every underwater battle (the formation's own `underwater` flag, from `ffx battle list` and
`ffx battle export`) and the underwater field rooms with `--underwater-probe` (build 062, local-box). The overlays are the
same kind of draw everywhere: **a map's own effect (`level-fpN`) in the main effect pass, laid over a large share of
the view**, a murk sheet (128×128, alpha blended) and a light sheet (additive), with ids that differ per map:

| Scene | How reached | Overlay (share of the view) | Found by | Hidden in Remastered |
| --- | --- | --- | --- | --- |
| Sinspawn Echuilles (`slik02_01`, level `slik11`) | dev save 12, `--battle=9,1,0` | `slik11-fp1` murk (1.00), `fp0` light (1.00) | kind | yes (R8: no) |
| Besaid's fight (`cdsp00_a`) | dev save 7, `--battle=3,0,0` | `cdsp00_a-fp1` murk, `fp0` light (1.00) | list, kind | yes |
| Besaid's random fights (`bsil03_a`) | dev save 7, `--battle=5,0,0` | `bsil03_a-fp0`, `fp1` (1.00) | list, kind | yes (R8: no) |
| Gagazet's underwater passage (`mtgz07_a`) | dev save 7, `--battle=67,0,0` | `mtgz07_a-fp0`, `fp1` (1.00) | list, kind | yes (R8: no) |
| Via Purifico's fights (`stbv00_a`) | dev save 7, `--battle=55,0,0` | `stbv00_a-fp3`, `fp4` (1.00) | list, kind | yes (R8: no) |
| The Extractor (Moonflow, `genk09`) | dev save 7, `--battle=32,0,0` | `genk09-fp3` murk (1.00), `fp4` light (0.6-1.00) | kind | yes (R8: no) |
| Luca's Sahagin Chiefs (`lchb08`) | dev save 7, `--battle=16,0,0` | `lchb08-fp1` (1.00), `fp2`-`fp4` light (0.50) | kind | yes (R8: no) |
| Tros (`cdsp07`) | dev save 7, `--battle=4,0,0` | `cdsp07-fp11` light (0.27-0.40, as the camera turns) | kind | yes, once over a quarter of the view, then for the room |
| Baaj's Sahagin and Geosgaeno (`bjyt02`) | dev save 7, `--battle=1,0,0` / `1,0,1` | none over a quarter of the view (the swim grid only) | - | nothing to hide |
| Evrae Altana (`stbv00` group 1) | dev save 7, `--battle=55,1,0` | none (a spell's `magic-013b` light) | - | nothing to hide; spells stay |
| Baaj, the field (`bjyt02`) | owner save 30 | `bjyt02-fp22` haze (0.27) | list (the game's flags read dry) | yes |
| Via Purifico, the field (`stbv00`) | dev save 76 | `stbv00-fp37` murk (1.00), and the swim grid tinted blue | kind | yes; the grid's tint too (its ripple stays) |
| S.S. Liki deck (`slik04`), Gagazet's pool (`mtgz06`), Via Purifico 2 (`stbv01`), Besaid's lagoon (`bsil00`), Kilika/Besaid shores (`cdsp00`, `cdsp07`) | dev saves 12, 93, 78, 6, 3/5, 4 | no overlay: the flags read dry and the big draws are the rooms' own light (`cdsp00-fp4`, `bsil00-fp0`, drawn on land too) | - | not touched |
| Kilika's inn (map 152, `ptkl14`) and tavern (map 151, `ptkl08`), both drawn from 2D layers only | dev save 14 (the inn); `--devsave=13 --underwater-dry=151` | none; the field's water bits read **14** (`g_AtelInWater`, the event's and the map's water bytes) from the first update of a fresh load, the same as Via Purifico's field, with no grid and no overlay; the tavern draws its own `ptkl08-fp0` (0.47 of the view) | - (the room's own, kept) | a false underwater before lane B93 (the owner, 2026-12-06: the 3D models waver, a blue edge, the side fills tinted): now dry (below) |

**A dry room with wet flags (lane B93).** The field's flags alone do not make a room under water: Kilika's inn and
tavern read them wet (bits 14, the same as Via Purifico's real water) while the game draws nothing of its under water
there, and Classic shows a plain room. In the field the flags now count only while the game also draws under water:
its distortion grid (the swim ripple; Via Purifico tints it blue, 0.89/1.21/1.50) or one of its overlays
(`UnderwaterSense.FromFlags(water, battle, drawn)`); a battle's flag still counts alone (the formation says so). And a
room drawn from the game's 2D layers only (`StateView3D.LayersOnly`) never gets the look: the pass rebuilds world points
from depth, which a painted backdrop and B11's side fills beside it do not have (that is where the waver, the blue edge
round the models and the green side fills came from). Nor is anything there looked for by kind
(`UnderwaterSense.WetForKind`): the tavern draws its own map effect `ptkl08-fp0` over half the view, which the search
took for an overlay and hid until the live dry check caught it. The dock (`ptkl01`), the residential rooms (`ptkl13`,
`ptkl16`) and the woods read dry throughout.

**How it is found.** While the game's flags say under water (`UnderwaterSense.WetByFlags`: the battle's
`MsBattleWater`, or the field's `g_AtelInWater`), a map effect (`level-fpN`, never a spell's `magic-N`) drawn in the
main pass whose points span at least a quarter of the view (`UnderwaterSense.KindArea`, the screen box of its points in
front of the camera, as the probe measures it) is the overlay (`UnderwaterSense.ByKind`). Once found it is kept for the
room (it may fade or turn away without flickering back) and forgotten on the next room. Each one found is logged once
(`ffx underwater: overlay found by kind: ID in LEVEL (..., covers 1.00 of the view ...); not in the list`).

**The list stays as the fallback** (`UnderwaterSense.Overlays`): Baaj's haze (the flags read dry there, and it covers
only about a quarter of the view) and the battle-only levels (`btlmap/*_a`). A listed overlay drawing is itself a sign
of water (Baaj); field maps' ids are left out of the list for that reason (a dry room's light sheet must never turn the
look on), and the rule by kind takes them only under the flags.

**Classic, both versions.** The owner saw the overlay "in both gfx versions". In Classic it is the game's own overlay,
drawn exactly as before (Classic never creates the runtime: the sweep proves it). In Remastered, before lane B93, the
Echuilles fight drew the same overlay under R8's own look as well, because its ids were not listed: that is what the
owner saw in Remastered.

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

### Only below the surface in a partly dry room (lane B381)

The owner (build 176, `bjyt02`): "underwater look in remastered still looks wrong ... we have like caustics playing
over above-water stuff". The cause: at Baaj the sense comes from the drawn overlay (`Why` "overlay", the flags read
dry), and the look then covered the whole view. The surface light's depth fade is 1 above the surface, so the dry
stone platform (camera at y 210.6, water at 121.3) got the grade, the fog, the caustics, the shafts and the motes.

The gate (`UnderwaterParams.Wet`, the shader's `Wet`, `_UwGate`) holds the look to the part of the view below the
room's surface, eased over ±3 units (`GateSoft`), **only** when the sense is "overlay" and the room has a surface
(`UnderwaterSense.GatesBySurface`). A battle ("battle"), a room whose flags say wet ("field", Via Purifico) and the
swim grid keep today's full look: there the eye is in the water whatever the surface finder says (bjyt08's finder
reads a puddle at −4 while the camera swims far below the room's real water). In a gated room the eye's own side is
eased over the same band, so the look never jumps as the camera crosses the surface (`Wet` = the point's share, plus
the rest of the way to 1 as the eye goes under). Above the surface a pixel the look does not reach is copied as is.
`--underwater-gate=off` (dev builds) draws without the gate, for before-and-after pictures.

Classic at bjyt02 draws the game's own overlay: a flat grey haze over the water and nothing on the platform.
Remastered keeps the platform dry the same way and adds, below the surface only, the clear look: the blue-green
grade and fog, caustics on the sunken floor, the shafts and the motes.

## How the overlay is hidden, Remastered only

`EffectDrawView.Build` counts the listed overlay effects as it builds the frame's draws and leaves them out while
`UnderwaterRuntime.Replaces` is true: Remastered, with the look on (Settings › Graphics › Underwater: On;
or `--underwater=on`). A listed overlay drawing is itself a sign of water, so whenever one is hidden the look is on in
its place. Under the Classic look (`--look=classic`, the sweep)
`UnderwaterRuntime` is never created, so `Replaces` is always false and every draw is as before. With the setting
Off, the same holds in Remastered. The distortion grid is never touched.

## The look (lane B93: clear)

One full-screen pass (`Resources/UnderwaterLook.shader`, pass 0) runs after the world's geometry and the footprints,
and before the game's Main effects. The game's own bubbles, spells and particles therefore still draw on top, as they
did over the classic overlay, and the battle UI, damage numbers and outlines draw after it, unbent. It reads the
world's colour (a copy) and depth, rebuilds each pixel's world point, and writes the result back. A second draw in the
same pass (pass 1) adds the motes. The look eases in and out over a quarter of a second.

The owner (2026-12-06): "the underwater look should stay fairly clear btw and easy to see for battle screens". R8's
look washed the fighters out: its fog started at 6 m and a battle's camera sits 15-40 m away, so every fighter was
seen through the full murk, and its wobble bent the whole picture while the outlines (lane B85) and the UI were drawn
unbent. Lane B93's numbers (`UnderwaterParams.For(preset, battle)`):

| Part | Battle, Clear | Field, Clear | Atmospheric (battle / field) | R8 as landed |
| --- | --- | --- | --- | --- |
| Fog | from 45 m, at most 55% of the water's colour | from 18 m, 70% | from 30 m, 75% / from 10 m, 90% | from 6 m, 100% |
| Water's colour | a lighter blue-green (0.02, 0.07, 0.085) | same | deeper (0.012, 0.045, 0.065) | near-black blue (0.004, 0.02, 0.036) |
| Colour | red ×0.95, a small cool lift | red ×0.93 | red ×0.90 / ×0.87 | none |
| Caustics on the world | 0.45 (soft) | 0.6 | 0.7 / 0.85 | 0.9 |
| Light shafts | 0.035, 4 steps | 0.05, 4 steps | 0.06 / 0.09 | 0.10, 6 steps |
| Wobble | none | none | none / far water only (beyond 30 m) | the whole picture |
| Motes | 110 | 160 | 180 / 260 | 320 |

Why it reads clear: nothing between the camera and the fighters is fogged, so they keep their own colours and
contrast; the tint is a gentle multiply, never a wash; the caustics are light on surfaces that face the surface
(projected on the world, never a screen texture); and nothing bends where the UI and outlines sit. The far walls and
the open water still fall off into a lighter blue-green, which is what reads as "under water".

**The wobble, far water only.** With `_UwWobble.w` above 0 a pixel nearer than that distance is never bent (it eases in
over 10 m), and a bent pixel never takes a nearer pixel's colour (no fighter's edge smeared into the water behind).
Battles use none, so the outlines (B85) always match the bodies.

**The swim grid's tint.** Under water in Remastered with the look on, the game's distortion grid (the swim ripple)
keeps its bend but is drawn untinted (`DistortionView`, `UnderwaterRuntime.NeutralGrid`): Via Purifico's field tints it
(0.89, 1.21, 1.50), which multiplies the whole picture (a cast over everything). Elsewhere and in Classic it is the
game's.

| Part | How | Cost |
| --- | --- | --- |
| Caustics on the world | FFXU's caustics field (`Look/Caustics/Caustics.hlsl`) at each pixel's world point, projected along the light's direction, on surfaces facing the light (the normal from the depth's slope), fading with depth below the surface. Map and characters alike | in the pass |
| Fog, colour falling off | Each channel absorbed at its own rate with distance (red first, then green; blue carries furthest), towards the water's colour, from the start distance and eased in over as much again | a few instructions |
| Colour | `colour * grade + lift` (linear) | a few instructions |
| Light shafts | A 4-step march along the view ray through slowly drifting columns of light | most of the pass |
| Drifting motes | Instanced quads in a box that follows the camera, depth-tested against the world | one instanced draw |
| Refraction wobble | Far water only, or none (above) | in the pass |

### Smooth at every frame rate and speed

Every moving term (the caustics' clock, the shafts' drift, the motes' paths and twinkle, the wobble) is a function of
one time: the game's clock, interpolated between its updates (`EffectClock`, as the recreated effects use). At
60, 144 or 240 frames a second each frame shows a new moment, never a 30 Hz step. At ×2 the water moves twice as fast,
and while the game is paused or a menu holds it, the water holds still. Only the ease in and out runs on real time, so
a menu over a paused game still finishes it.

### With the camera that draws (lane B462)

Owner report (build 206): after free cam → game cam the overlay "eased" in front of the camera. The game's
camera-attached effects (the underwater dome among them) are placed at the game's eye; in battle the KO framing
(`KoFraming`) moves the drawn camera back from that eye, and on the return to Game mode it eased back from zero. Now,
while the framing moves the game's camera, its attached effects are drawn for the camera that actually draws (the own
effects camera and cull bypass, as in the own modes: `CameraMath.SendDrawnCamera`/`BypassVfxCull`), and a camera-mode
switch or a camera cut puts the framing where it is needed at once (`KoFraming.Step`, `snap`). Tests:
`KoFramingSwitchTests`.

## What stays the game's

- Its bubbles, spells and particles (the effect draws), drawn on top as before.
- Its fades and colour filters (`ScreenFadeView`, `ScreenFilterView`).
- The distortion grid in every use: the swim ripple under water, heat haze elsewhere. Under water with the look on,
  its bend stays and its tint goes (lane B93, above).
- The world's own materials and lighting: the look is drawn over them, never into them.

## Settings and flags

- Settings › Graphics › **Underwater: Clear / Atmospheric / Off (the game's)** (`UserSettings.Underwater`; Off is the
  default — the owner, 2026-12-15: the game's overlay stays under water unless the player opts in; Clear and
  Atmospheric are opt-in, and an older settings file that still holds Clear gets Off once on load). Clear: FFXU's clear
  look under water in Remastered. Atmospheric: moodier water (deeper colour, nearer fog, the far water bends in the
  field), still clear in battle. Off: the game's overlay. Under `--look=classic` it reads "Off (classic look)".
- `--underwater=off|clear|atmospheric` (`on` = clear): the setting for one run.
- Dev builds: `--underwater-preset=r8|clear|atmospheric` draws that set of numbers whatever the setting (`r8`: R8's
  look as it landed, for before-and-after pictures). `--underwater-probe` logs the frame's screen layers once a second
  and whenever they change (the fade, the grid and its tint, the filters, every effect draw over a quarter of the
  view, the water bits; lane B275: and how many untextured draws hold UVs outside `EffectDrawView.UvSet`, which
  the game never writes for them). `--underwater-skip=ID,...` leaves effects out by id (to find an overlay).
  `--underwater-debug=1|2|3` shows the rebuilt world point, the normal, or the caustics alone. `--selftest-underwater`
  is the live check (below); with `--battle=F,G,N` it starts that fight (Echuilles: dev save 12, `--battle=9,1,0`).
  With `--underwater-dry=MAP` it warps to that room once the player has control and passes only if the room stays
  dry: no look, no overlay left out, no reason from the sense (Kilika's tavern: `--devsave=13 --underwater-dry=151`).
- Dev builds, lane B381: `--underwater-gate=off` draws without the surface gate (above). `--underwater-census=DIR`
  logs, for each room in `--underwater-census-rooms=SAVE:MAP[:ENT][@X/Z;X/Z...][+dive|+swim[S]],...` (MAP 0: the
  save's own room; MAP may be a room code, `lchb05`) and each look in `--underwater-census-looks=rem,cla`: one row a
  frame (`frames-TAG.tsv`: the sense, the strength, the surface, the eye, the game's screen layers, the view's
  brightness), each frame's 16x9 grid of brightness (`cells-TAG.tsv`) and one summary line (`rooms.tsv`: frames the
  look drew, flips of the look and the sense, the biggest whole-view step, and cell flashes: a cell that steps over
  3/255 and back within two frames). `@` walks the leader there with the game's stick, `+swim` swims and dives first,
  `--underwater-census-still` walks first and then measures standing, `--underwater-census-fps=N` sets the frame
  rate, `--underwater-census-clip=N` keeps the first N frames as JPGs and `--shot-dir` takes a picture per room.

## Files

| File | What |
| --- | --- |
| `UnderwaterRuntime.cs` | The setting, the hide, the pass, its clock and its ease |
| `UnderwaterSense.cs` | Whether the scene is under water: the game's flags, the drawn overlay as a fallback; the overlay rule (listed ids, found by kind) |
| `UnderwaterParams.cs` | The look's numbers per preset (Clear, Atmospheric, R8) and scene (battle, field), and the caustics' pattern |
| `../../Effects/EffectDrawView.Rendering.cs` | Where an overlay draw is matched (`IsUnderwaterOverlay`, `ViewShare`) and left out |
| `../../Effects/DistortionView.cs` | The swim grid, untinted under water with the look on |
| `Resources/UnderwaterLook.shader` | The full-screen pass and the motes |
| `UnderwaterProbe.cs` | `--underwater-probe` (dev builds) |
| `UnderwaterCensus.cs` | `--underwater-census=DIR` (dev builds, lane B381): per room and look, what the look did and whether anything over the screen flashes |
| `UnderwaterSelfTest.cs` | `--selftest-underwater` (with `--battle=F,G,N` any fight; `--underwater-cost=S` the cost of Off, R8, Clear and Atmospheric; `--underwater-dry=MAP` a dry room) |

## Evidence (lane B93)

- Kilika, `--underwater-dry` on local-box (2026-12-06): the inn (152) PASS, 457 frames, no look, nothing left out,
  water bits 14, no reason. The tavern (151) first FAILED: no look, but its own `ptkl08-fp0` (0.47 of the view) was
  left out in all 459 frames, found by kind from the raw flags; `UnderwaterSense.WetForKind` now keeps rooms of 2D
  layers only out of the search.
- 60 fps clips (test-box, `--selftest-game-frames`, x1): Clear and Off for Echuilles (dev save 12, `--battle=9,1,0`),
  Besaid's fight, Baaj (owner save 30) and Via Purifico's field; every run PASS at 57-60 fps drawn.
- Pictures and clips for the owner's pick: the lane's choice gallery (Clear, Atmospheric, R8 as landed, the game's).
- Cost on test-box, exclusive, 1080p Vulkan, 8 s a phase twice, uncapped (mean/p95/p99 ms; others on the GPU 0.0%):
  - Besaid's fight (dev save 7): main work 1.97/3.10/3.47 (Off) vs 1.97/3.03/3.36 (Clear), render thread
    0.85/1.11/1.23 vs 0.87/1.15/1.23; GPU Off 2.138/2.451/2.458, Clear 2.196/3.277/3.291 (+0.058 mean),
    Atmospheric 2.207/3.277/3.292 (+0.069), R8 2.254/3.520/3.540 (+0.116). Clock: 0 repeats, 0 jumps.
  - Echuilles (dev save 12, `--battle=9,1,0`): main work 2.63/4.55/5.31 (Off) vs 2.70/4.56/5.09 (Clear), render
    thread 1.00/1.33/1.57 vs 0.99/1.35/1.60; GPU Off 2.663/3.352/3.365, Clear 2.762/4.172/4.189 (+0.099 mean),
    Atmospheric 2.755/4.167/4.186 (+0.092), R8 2.828/4.410/4.433 (+0.165). Clock: 0 repeats, 0 jumps.
  - The picture runs on a shared GPU failed only the clock check (2-7 repeats); with the GPU to itself it is clean,
    and the look off logs the same misses under load: frame stalls, not the look.

## Evidence (lane R8)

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
