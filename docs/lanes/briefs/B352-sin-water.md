# B352 sin-water: Remastered water on Sin's back has harsh edges and is far too reflective

Owner bug reports 2026-12-14 21:43 (build 179, Remastered, field, speed 2x, `sins00`, map 322, "Sin - Near
Airship"). Text copies with screenshots (no saves) under
`/data/projects/ffx-unity/.scratch/owner-2026-12-14-h/reports/`:
- `2026-12-14_2143_sins00/`: "in the remastered look here, there's some harsh edges to the water that aren't
  visible in the classic look."
- `2026-12-14_2143_sins00_2/`: "and the water here is like way too reflective in the remastered look compared to
  classic."
Each folder has `report.md`, `snapshot.txt` (camera and leader position), `screenshot.png` and `map.png`.

## What is known

- The Remastered water is `Runtime/Look/Water/` (R11 water, B127 water-2, B142 water-3, B164 water-edges, B296
  water-looks). `README.md` there has the survey table of every room's water and the switches
  (`--water=classic|clear|reflections`, `--water-debug=floor|reflection`, `--water-f0`, `--water-sea`).
- `sins00` is not in the survey table. Sin's back is not a lake or sea: the water may be a thin sheet over Sin's
  body, a non-level or curved surface, or a material the rules treat as open sea.

## Do

1. Find out what the `sins` rooms' water is made of (material, bounds, level or not, what is under it), and why
   the Remastered look gives it hard edges and a near-mirror. Look at both report pictures.
2. Fix the class, not this room: whatever rule picks the reflection strength, the sea depth/clarity and the edge
   fade for this water must give sensible results for every water of the same kind. Add `sins00`-`sins07` and any
   other room the same rule touches to the README survey. Classic stays exactly as the game draws it.
3. EditMode tests that fail first for the rule you change (reflection strength / edge fade from the surface's
   properties), and an all-rooms census of water surfaces the rule now treats differently, with before/after.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Water|FallingWater|Underwater"`.
- Live on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sin-water`), developer saves only (devsave 109 is in
  `sins02`; warp to `sins00` if no save is there): pictures of the owner's two views in Remastered before and
  after, and Classic, plus two other water rooms (Kilika dock `ptkl01`, Besaid `bsil00`) to show they did not
  change for the worse. Look at the pictures yourself.
- GPU cost of the water in `sins00` before and after (mean and p95).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/sin-water tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Report

`.scratch/sin-water/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; the cause, the rule, the census, tests
(fail before / pass after), pictures, cost, and an owner-check line. Commit it last with `git add -f`.
