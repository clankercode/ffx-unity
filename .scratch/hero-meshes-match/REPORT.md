ready 71428e1e1

# B561 hero-meshes-match

Owner picks (2026-12-19): maca05 round 2, "colour, textures, etc. need a little better matching"; maca03 option A (three
frozen ledges with candles), "match the colour and textures a bit better". Visual only, Remastered only.

## What changed

- maca03 wall seep is option A, seeded (`tools/blender/macalania/wall_seep.py --ledges 3`, the default now):
  5,286 verts / 10,046 tris (B550 shipped the plain sheet, 3,356 / 6,326). Commit 9a4521d4d.
- FloraHero.shader: the piece is drawn the way the room draws its material. Lit texel at full contrast x material colour
  x (1 + emissiveness) x the room's baked light on that material, then the room's shadow, fog and colour curve. Ice
  (`_Ice` 1) is that material lit as the room lights its ice: 1.5x the material's light in the thick body, 2.1x where it
  thins (an optional deeper core, `core=`, is off by default, see Choices); light through it (rim, back light, gloss,
  pale tips, own glow) is the texture's brightest colour added before the curve, as FloraCrystal does, so thin edges clip
  to the room's cyan-white.
- Texel density: FoliageRuntime measures, per room material, the metres of surface one texture repeat covers (median
  over sampled triangles of sqrt(world area / uv area)); a piece takes its skin's measure unless its placement sets
  `texscale=` (held to 1-40 m, 8 m when unknown). The plan's log line says which, plus the light and mean colours.
- BACKLOG B550 follow-ups: (a) the hue is the lit colour's own before the curve, never read back from a clamped colour;
  (b) `[branch]` on the uniform `_Ice`, so an ice-0 piece computes nothing of the ice; (c) the `Ice` doc and
  `Foliage/README.md` describe the new rule.

## Why it read wrong (the general cause)

Every Macalania ice and rock texture is pale (luminance about .66-.71); the room's depth of colour comes from its baked
light and the curve. B550's ice path threw the texture's contrast away (grain squeezed to +-13%) and painted a flat
colour at the sky's level, so both pieces read pale, grey and smooth beside the room's art. Measured in the B550 frames:
the same seep in the wall skin through the room path read as dark rock; in the ice skin, teal; shipped, pale. The room's
ice is its rock material lit 1.6x (maca03 wall: predicted (51,73,100), measured (55,72,100) after the curve) to 2.0-2.4x
(maca05 crystals), bluer than the rock (blue/red 1.9 against 1.5). The new rule takes those numbers.

## Choices (decided here, owner asked for no questions tonight)

- Shader and C#, not Lua: the change is a per-pixel material rule and a per-room measure on the worker thread; Lua has
  no place in either. The look keys stay per placement in `placements.txt` (hot-swappable with `--hero-dir`).
- BACKLOG B550 entry not edited in the lane (the lead edits BACKLOG on ffxu-dev; a lane edit would conflict). Text for
  it is in "BACKLOG note" below.
- Texel density from the room's UV sets (Uv1 where the material maps it, else Uv0), median over the sampled triangles:
  the median ignores UV seams and stretched strips; a set `texscale=` still wins, and 8 m stays the fallback for a skin
  with no readable mapping.
- The palette (`PaletteSource`) does not take the measure: nothing in the palette needs it; only the heroes' skins.
- Tuning by placement keys (hot-swappable with `--hero-dir`), shader constants only from the calibration numbers above.
- No deeper core by default (`core` 0, commit ddfe8f147), for every piece, not per placement. Measured at equal
  luminance on the game cameras (`look/bylum.py`: the room's own blue pixels in boxes clear of the piece, against the
  piece's pixels found by diff to B550), the median saturation per luminance band .25-.70:
  room's ice maca05 .54/.52/.50/.49, maca03 .45/.46/.47/.43; core 1 (first take) maca05 about .57-.62, too
  saturated and darker in the thick body; core .4 between; core 0 maca05 .50/.50/.49/.48, maca03 .56/.53/.51/.48,
  and the blue-minus-red at each band within .02-.06 of the room's. The painted strokes and the cyan-white tips stay;
  only the extra saturation and darkening of the thick body go. `core=` still opts in (1 as the B548 crystals).
- maca03 keeps the wall skin (`wall`, the room's rock lit as ice) rather than the ice skin: tried both at core 0 and 1
  (`heroes/i0`, `heroes/i1`), the ice skin (GroundIce, mat 89) reads teal, saturation .75-.87 and green/blue about
  1.0 against the wall's ice .45 and .75. The wall skin sits in the gorge wall's own palette.

## Checks

- `tools/unity.sh check`: compile ok (ddfe8f147, `runs/check2.log`). `tools/unity.sh build linux64`: Succeeded on ddfe8f147
  (`runs/build2.log`) and again on the ffxu-dev merge 71428e1e1 (`runs/build3.log`, B559 lake-polish in).
- `check-test-filter.py "FloraHeroes|FloraLake|FloraMacalania|AllocationWindowsRuleTests|UiOrderTests"`: ok (selects
  FloraHeroesTests). EditMode filter: 81/81 on 83005a09d (`runs/editmode2.log`), and 82/82 on the merge 71428e1e1
  (`runs/editmode3.log`). No shared code touched (`GameHost`, `StateView3D`, `Ui`, saves), so no full suite.
- Sweep `7 15 27` on x-left (merged player): 3/3 PASS, 3 exact map/update matches, median / worst mean RGB 6.893 / 9.263.
- Live plan lines (x-left, merged player, `--flora-set-log`):
  `maca03: wall-seep 10046 tris, wall from mat 47 Mound lum 0.68, tex 4.4 m (room's), light 0.16,0.21,0.26, mean 0.61,0.70,0.77`
  `maca05: lip-icicles 13840 tris, ice from mat 16 Mound lum 0.70, tex 3.1 m (room's), light 0.15,0.20,0.24, mean 0.65,0.72,0.79`
- Reviews: round 1 (independent, medium, on 4a84294b2) "fix first": the room's texel measure reached the palette but not the
  heroes' skins; fixed in d28b74984 + 84a5ef371 with a tested helper and the Rim/Pale docs. Round 2 (glm54, medium, on
  ddfe8f147) "land with follow-ups", no must-fix: should-fix 1 (run check + filter on HEAD) done above; 2 (shader header) and
  nit 6 (generator docstring) fixed in 83005a09d; 3 (this report) and 4 (cost + sweep) done here. Nits 5 and 7 are follow-ups.
- Merge: `git merge ffxu-dev` at 71428e1e1 (B559 lake-polish landed). Clean merge; the final shots, cost and sweep are on it.
  In the piece boxes the merged frames equal the pre-merge ones (mean |d| 0.15-0.73/255, as Classic's run-to-run); the saturation
  table below matches within .01.

## Cost

x-left, `--foliage-cost=6`, `--exclusive`, uncapped, 1861x1024, devsave 54; `+heroes` against `+lake` (main-thread work
minus waits, render thread, GPU; mean / p95 / p99):

| room | main-thread work | render | GPU | delta main / GPU | B550 delta |
|---|---|---|---|---|---|
| maca03 | 2.064 / 3.510 / 3.899 ms | 0.893 / 1.225 / 1.643 ms | 3.100 / 3.252 / 3.300 ms | +0.037 / +0.005 ms | -0.031 / +0.012 |
| maca05 | 1.967 / 3.234 / 3.988 ms | 0.839 / 1.098 / 1.244 ms | 2.781 / 3.252 / 3.350 ms | +0.003 / +0.007 ms | -0.003 / +0.015 |

Within run noise, as B550 (option A's 10,046 tris against the plain sheet's 6,326 do not show). Draws and setpass unchanged by the
heroes phase (380 / 203 maca03, 206 / 79 maca05). Logs: `runs/cost-maca03.log`, `runs/cost-maca05.log`, `runs/cost.out`.

## Record page

http://x-boss:10435/ffxu/hero-meshes-match/ (in the gallery index under "Macalania hero pieces matched (record)"): per shot
(maca03 and maca05, game and near cameras) one flip viewer Classic / B550 as shipped / Matched (B561), and 1:1 and 2x crops of the
piece. Frames from the merged player. Nothing to answer.

Judged by 1:1 and 2x crops (`look/*.jpg`, `page/compare.py`) and measured (`look/bylum.py`, `look/bylum-merged.txt`): median
saturation per luminance band .15-.70, room's own ice beside the piece / B561:

- maca05 game: room .54/.54/.52/.50/.49, matched .52/.50/.50/.49/.48 (first take with core 1: .51/.59/.58/.56/.50).
- maca05 near: matched .51/.50/.50/.50/.48 (first take .61/.60/.58/.56/.50).
- maca03 game: room .48/.45/.46/.47/.43, matched .51/.55/.53/.51/.48 (first take .53/.62/.57/.52/.46).
- Texture contrast in the piece's crop box (sd of luminance, 0-255), B550 -> B561: maca03 game 39.0 -> 48.9, near 30.2 -> 46.1;
  maca05 game 53.0 -> 55.2, near 60.5 -> 62.3. Mean colour of the box moves toward the room's blue (maca03 game
  (41,58,77) -> (45,67,91)).
- The white fleck by the maca05 lip in some near frames is a room particle: it moves between takes and shows in the same run's
  Classic frame, where no hero piece is drawn.

## BACKLOG note

For the B550 entry, after "(e) no third piece (maca05 falls spray held back).":
"(a)-(c) done by B561 hero-meshes-match (the room's lit material at its texel density, ice 1.5-2.1x the material's
light, light through added before the curve, `[branch]` on `_Ice`, docs)."

## Follow-ups

- No unit test covers `FoliageRuntime.cs:1410` (the room's census measure handed to the heroes' skin sources); the tests set the
  source's measure by hand. The live plan lines ("tex 4.4 m (room's)", not "(fallback)") prove it today. Review 2 nit 5.
- The measured texel sizes (4.4 m maca03 mat 47, 3.1 m maca05 mat 16, 3.8 m GroundIce mat 89) were not checked against a
  surface of known size; they are plausible beside B550's hand-set 6 m and read right in the crops. Review 2 nit 7.
- No placement uses `ice=0` with a rock skin yet; the `[branch]` path for it is compiled and reviewed, not seen live.
- maca03's seep stays on the wall skin; a placement on GroundIce (mat 89) reads teal (saturation .75-.87) and would need its own
  tint if a future piece wants the lake's ice.
