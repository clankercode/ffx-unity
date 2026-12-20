# B577 cloth-round: wedding-dress feathers through the arms, the dress's back too soft, dress flicker on floors, Rikku's scarf in ragdoll

From the 2026-12-20 report audit (`.scratch/report-audit-2026-12-20/AUDIT.md`): cloth reports that earlier lanes only
partly fixed, plus B571's open cloth follow-up. Owner reports, Remastered. Read only their text, screenshots,
`map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-16j/reports/2026-12-16_1951_bvyt09/` (Bevelle, build 216): "the wings on the back of yuna's
   wedding dress clip through her arms when she runs and during other animations. not sure if there's anything we can
   do about that? whatever we do, it has to be a strict improvement. it's pretty good how it is now."
2. `.scratch/owner-2026-12-16j/reports/2026-12-16_1952_bvyt09_2/`: "also her dress looks a little bit too flexible
   near the back when she runs."
3. `.scratch/owner-2026-12-20z/reports/2026-12-18_0206_maca01/` (Macalania, build 236, walking model): "bad flickering
   of dress in this room. But good progress on making it interact with the ground! (we should do this for all
   walkable surfaces)"
4. `.scratch/owner-2026-12-20z/reports/2026-12-18_0211_nagi00_a/` (Calm Lands, build 236): "rikku's scarf goes crazy
   sometimes with ragdoll"
5. B571 follow-up (1) (BACKLOG): `ClothChainCensusTests.OutfitChainsKeepTheCrownTheLegsAndTheirSideCensus` fails with
   the new census cache: the c121 dress walks 0.959 of a leg radius into the leg on c001/c002 (limit 0.25); B534
   follow-up 1.

## What is known

- `docs/cloth.md` (the knobs); B438 costume-cloth (`ClothChains`), B439 wedding outfit, B469 wedding-dress-cloth (legs,
  feather rest pose, hair, panel/skirt body collision; "Smoothness is unchanged"; no arm collision), B514
  walk-model-yuna (floor pass; follow-up 1: "the floor pass hides with the 0.5-alpha skirt, about 5.8 units past the
  walk mesh"), B534 walk-model-physics-2, B208 cloth-drape, R5/B345 ragdolls.
- Census cache: `FFXU_HD_CENSUS_DIR=.scratch/landed/hd-census-cache/chr` (B571).

## Do

1. Feathers vs arms: add upper-arm/forearm capsules to the body-collision set the feather sprays see, without making
   them stiff or popping; a strict improvement over today (side-by-side run clips, the owner's rule). If it can't be
   a strict improvement, keep today's look and say why with clips.
2. Back panel: stiffen/damp the back-panel chain so it reads as heavier fabric when running; clips before/after.
3. Dress flicker (B514 follow-up 1): hide/clip by the core or inner collar, not the 0.5-alpha skirt; then extend the
   floor pass from rebuilt 2D rooms to every walk surface the walker stands on (3D rooms, ledges, stairs), the class
   the owner asked for. Census of rooms checked.
4. Ragdoll: decide what cloth chains do while the body is ragdolled (follow the ragdoll's bones with damping and a
   speed cap, or settle to rest); no chain may explode. Reproduce with Rikku KO'd (developer save, a battle).
5. Fix the c121 leg census failure (5) or show the limit is wrong with pictures.
6. Tests that fail first (collision sets, the floor-pass rule, the ragdoll speed cap, the census).

## Checks

`tools/unity.sh check`; `python3 -I tools/check-test-filter.py "<filter>"` then `tools/unity.sh test EditMode
"Cloth|WalkModel|Ragdoll|Wedding"` (adjust) with the census cache set; live 60 fps clips with
`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cloth-round` (x-left), developer saves only; cost before/after; sweep `7 15 27`.

## Not this lane

New outfits, hair, the walker rules (B573).

## Added 2026-12-20 (17:16 report)

6. `.scratch/owner-2026-12-20y/reports/2026-12-20_1716_znkd06/` (Zanarkand Ruins, intro cutscene, build 270):
   "rikku's hair braids out the back still don't act like hair properly, even in intro cutscene." Earlier: B305
   hanging-braids (owner check 285); B507 follow-up 2 ("the skull rule drops c007's braid joints 80-83, so the
   Hair.0.1 strand swings less; keep joints below the skull's lower half"). Make the braids hang and swing like hair
   in cutscenes and the field.
