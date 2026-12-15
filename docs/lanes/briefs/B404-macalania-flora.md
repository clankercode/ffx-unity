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
