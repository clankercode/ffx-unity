# B404 macalania-flora: Macalania Woods and Baaj underwater get their own foliage that fits their look

Owner request, build 195, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves (none were copied).

1. `.scratch/owner-2026-12-15d/reports/2026-12-15_1923_mcfr00/` (Macalania Woods - South, map 110 `mcfr00`): "the vines here are kinda cool but
   also don't exactly fit the macalania vibe. we should have separate foliage for macalania that blends in more."

## Added 2026-12-15 23:4x: Baaj underwater (owner report, build 198)

2. `.scratch/owner-2026-12-15f/reports/2026-12-15_2217_bjyt02/` (Ruins - Underwater Hall, map 49 `bjyt02`): "The
   baaj underwater grasses should match the aesthetic of baaj more. darker, tagled vines / seaweed, some grass still,
   less colorful." The screenshot shows bright saturated green grass blades over the whole floor of the sunken hall.

The per-region set this lane adds covers Baaj too: a Baaj underwater set (darker, desaturated, tangled vines and
seaweed with some grass) next to the Macalania one, using the same region rule (B394 seagrass-pattern and R8/B93
underwater are the earlier work there). Pictures of bjyt02 before/after in the Checks too.

## Added 2026-12-16: Moonflow (owner report, build 201, Remastered)

`.scratch/owner-2026-12-16b/reports/2026-12-16_0355_genk16/` (Moonflow - North Bank Road, map 97 `genk16`): "This
environment is a good target for additional remastered flora (should be new and should match the environment; not
as green as besaid/killika)". So the lane builds per-region flora sets: Macalania, Baaj underwater and Moonflow
(drier, yellower riverbank plants), each picked by region, not by room.

## What is known

- The screenshot shows bright green leafy hanging vines (R12 kilika-woods, `Runtime/Look/Flora/FloraVines.cs`)
  over Macalania's blue/cyan crystal trees. They read as Kilika jungle, not Macalania.
- Flora: R9 flora, R12 kilika-woods, B100 kilika-flora, B199 flora-rooms (rules per room), B394 seagrass-pattern
  (decorrelated placement, may land first). Grass: R6/B141.

## Do

1. Add a per-region flora set (a "biome" rule picked from the room id, alongside the per-room rules). Fix the class:
   a region gets its own set rather than a mcfr special case.
2. Macalania set: vines and plants that match its palette and material (translucent blue/teal, crystal-leaf
   strands, faint glow that fits the room's own light; take colours from the room's textures, not typed in). Or no
   vines where nothing fits. List every mcfr/mcyt/mtgz-style room it applies to.
3. Make sure other regions don't change (Kilika is unchanged, pictures prove it). Classic stays untouched.
4. Write tests that fail first: the region rule maps the Macalania rooms to the new set and Kilika to the old one.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Flora|Foliage|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/macalania-flora`, developer saves only: mcfr00 at the owner's
  view plus two more Macalania rooms, before/after, and one Kilika woods room unchanged. Run sweep `7 15 27` and
  measure cost. Look at every picture and say what it shows.

## Owner direction, 2026-12-17 (this is the goal; it outranks the narrower items above)

"the existing flora that we've added prior I'd consider bare minimum quality. We want to really exceed that quality
by a lot, though. Players should feel like Macalania is more detailed, vibrant, alive, dense, etc, so that they feel
a sense of amazement and wonder, as well as accentuating all the emotional plot moments that happen while
travelling through. It should blend in seamlessly, so that it's not obvious (to veteran players when seeing it for
the first time) what is new and what isn't. We should categorize all of the different objects and surfaces in these
maps/rooms/scenes so that we can apply our flora improvements procedurally. As much of this categorization should be
automatic and general so that it can be reused for all other areas we want to remaster, too."

So this lane is in two layers:

1. **A general scene classifier** (reused by every later region remaster): every room's meshes and materials sorted
   into kinds (ground by type: soil, sand, rock, crystal, ice, wood, paving, water edge; walls/cliffs; tree trunks,
   canopies, crystal trees, roots; props; painted backdrop; sky; water), with surface facts per triangle patch
   (slope, height above walk mesh, distance to walk mesh and to the camera path, shelter, light, dominant texture
   colour and its hue/brightness spread). Derive it from the room's own data (geometry, textures, materials, the walk
   mesh, the existing `FoliageKind`/`FloraBiome` census signals in `Runtime/Look/Foliage` and `Look/Flora`), never a
   hand list of rooms. Keep the hand-tuned exceptions table tiny and explicit. Write it to a census file per room
   (like `docs/rooms-3d-census.md`) and a census tool that runs over all rooms, so the next region lane starts from
   it. Tests on the rules, plus a census sanity report (counts per kind per region; spot pictures).
2. **Macalania on top of it** (mcfr*/mcyt* woods, lake, and the related rooms; list them): dense, layered,
   procedural placement by surface kind: crystal-leaf undergrowth and ground cover, hanging crystal strands and
   vines, glowing motes/spores, small luminous flowers, roots and moss on trunks, ice/crystal shards at edges, sway
   and light shimmer that follow the room's own wind and light. Colours and materials sampled from the room's own
   textures so new pieces sit in the scene (no hue the room doesn't already have). Density falls off near the walk
   path and the camera so nothing blocks the view or the player; more in the distance and the sides.
   The moments: the woods' walk to the lake, the spring (Yuna and Tidus), Seymour's attack aftermath: lighting and
   motes can respond to the story moment (e.g. calmer, deeper glow at the spring) if a room/event flag gives a clean
   signal; say what signal you used.

Baaj underwater and Moonflow (above) come after Macalania in this lane only if time allows; otherwise list them as
the next lanes on the same classifier.

Quality bar: veteran players should not be able to point at what's new. Judge every picture yourself against the
original look (Classic) and say plainly where it still reads as added. Work in rounds: draft, look, improve; at least
three rounds on mcfr00 and the spring. Cost: measure on x-left; aim for ≤ +1.0 ms GPU in the densest room, say if more.

Owner gallery: put before/after pairs (Classic, Remastered before, Remastered after) of every Macalania room you
touched into a served gallery under `~/served-html/ffxu/macalania-flora/` (the served-gallery skill, manifest +
build script) and list it in `~/served-html/ffxu/galleries.html`. Owner links use x-boss:10435.
