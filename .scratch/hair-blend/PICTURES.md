# B225 hair-blend: pictures before the fix

Player a7b3d1a6 (lane base), headless x-boss, 1920x1080, the owner's quick save guad06 Q-68 (Great Hall; copy in
`.scratch/hair-blend/saves/guad06-q68`, never committed). One player command for every set:

`--loadpack=<save>/ffx_001 --selftest-pose --camera=third --pose-closeup=c002 --pose-watch=14 --pose-clip=120 --selftest-timeout=200 --assume-focus --language=en`
plus the switches of the row. `--camera=third` is needed because the game camera culls Yuna in this save (hide 0x8).

## Read these first: 7 contact sheets in `.scratch/hair-blend/sheets/`

Every tile is the centre 432x432 px of one 1920x1080 frame (the head fills the tile), taken from the *turn clip*
(the camera goes round the head, front to back, in 120 frames: 0 = front 0 deg, 30 = 46 deg, 60 = side 91 deg,
90 = 137 deg, 119 = back 180 deg).

| sheet | tiles |
|---|---|
| `sheet-back-classic.png` | back 180 deg: Classic (standard c002, HD c102) over Remastered default (standard, HD) |
| `sheet-side-91deg-classic.png` | side, same four |
| `sheet-front-classic.png` | front, same four |
| `sheet-back-remastered.png` | back, Remastered: rows standard (default, sway off, SSAO off / shadows off, sway+SSAO off), HD (default, sway off, SSAO off / shadows off) |
| `sheet-side-91deg-remastered.png` | side, same nine |
| `sheet-front-remastered.png` | front, same nine |
| `sheet-turn-default-swayoff.png` | clip 119 / 90 / 30 (back, 137 deg, 46 deg) for standard default, standard sway off, HD default, HD sway off |

## Every picture

Raw sets are in `.scratch/hair-blend/pics/<set>/` (816 MB in all; delete after landing):
`watch-map-01.png`, `watch-03.png`, `watch-end-04.png` (game camera, before the close-up),
`closeup-c002-02-front.png`, `closeup-c002-02-back.png` (PNG stills), `clip-closeup-c002-02/0000..0119.jpg`
(turn clip, JPG 92), `clip.csv`, `player.log`, `run.log`, `run.txt`.

File names always say `c002`. With `--high-detail-field-models=on` the HD field model c102 is what is drawn
(the player log names `c102/...dae.phyre`), which is the model the owner's build 119 drew (owner log tail).

| set (`pics/...`) | model | look | switched against the default |
|---|---|---|---|
| `before-rem-default` | standard c002 | Remastered | nothing (sway, SSAO, shadows on; HD off) |
| `before-rem-nohair` | c002 | Remastered | `--remastered-hair=off` |
| `before-rem-nossao` | c002 | Remastered | `--ssao=off` |
| `before-rem-noshadow` | c002 | Remastered | `--shadows=off` |
| `before-rem-nohair-nossao` | c002 | Remastered | `--remastered-hair=off --ssao=off` |
| `before-rem-hd` | HD c102 | Remastered | `--high-detail-field-models=on` |
| `before-cla-default` | c002 | Classic | `--look=classic` |
| `beforehd-rem-default` | HD c102 | Remastered | `--high-detail-field-models=on` (the owner's picture) |
| `beforehd-rem-nohair` | HD c102 | Remastered | HD on, `--remastered-hair=off` |
| `beforehd-rem-nossao` | HD c102 | Remastered | HD on, `--ssao=off` |
| `beforehd-rem-noshadow` | HD c102 | Remastered | HD on, `--shadows=off` |
| `beforehd-cla-default` | HD c102 | Classic | HD on, `--look=classic` |

`before-rem-hd` and `beforehd-rem-default` are the same settings (two runs); numbers agree to 0.1.

## Numbers (mean luma 0-255: whole frame / head box = centre half height x third width)

Columns are clip frames 0 (front), 60 (side), 90 (137 deg), 119 (back), then the two PNG stills (back, front).

| set | front | side | 137 deg | back | still back | still front |
|---|---|---|---|---|---|---|
| before-cla-default | 50/44 | 72/70 | 62/54 | 44/41 | 44/41 | 50/44 |
| before-rem-default | 40/37 | 69/66 | 61/51 | 39/34 | 30/26 | 25/24 |
| before-rem-hd | 38/41 | 69/83 | 58/54 | 38/38 | 26/25 | 23/25 |
| before-rem-nohair | 36/34 | 69/66 | 61/51 | 39/34 | 27/23 | 22/20 |
| before-rem-nohair-nossao | 49/43 | 73/71 | 66/58 | 43/40 | 37/34 | 33/29 |
| before-rem-noshadow | 41/38 | 69/66 | 61/51 | 39/34 | 30/26 | 25/24 |
| before-rem-nossao | 38/33 | 73/71 | 65/57 | 43/40 | 27/25 | 22/19 |
| beforehd-cla-default | 50/44 | 72/70 | 64/56 | 43/41 | 44/41 | 50/44 |
| beforehd-rem-default | 38/41 | 69/83 | 58/53 | 38/38 | 26/26 | 23/25 |
| beforehd-rem-nohair | 47/51 | 70/83 | 58/54 | 38/38 | 34/34 | 34/37 |
| beforehd-rem-noshadow | 44/48 | 69/83 | 59/54 | 38/38 | 30/30 | 29/31 |
| beforehd-rem-nossao | 47/50 | 74/92 | 64/59 | 42/41 | 32/31 | 30/32 |

What the numbers say (my reading, no eyes):
- The two PNG stills are taken 2 frames after a camera jump and come out dim in Remastered by a varying factor
  (0.58-0.91 of the settled frame, whole frame including the room). Classic stills equal the clip (41/41). So judge
  brightness from the clip frames only; the stills still show the structure.
- Back of the head, settled: Remastered 34 (standard) / 38 (HD), Classic 41. SSAO off gives 40 / 41 = Classic.
  Shadows off and sway off change nothing at the back (34 / 38, 0.1).
- Front (face), HD model: default 41; sway off 51; shadows off 48; SSAO off 50. Standard model: 37 with none of
  the three changing it (34, 38, 33). So on the HD model the face is darkened by its own hair: sway on, the
  real-time shadow and SSAO all remove ~10 of 255.
- The side view (frame 60) is where the head box holds mostly the bright room: HD 83 against standard 66.

## Material facts behind the pictures (from the game-derived GLB extras, scratch only)

- The owner's model is HD c102. Its hair is material m22 (4272 triangles on the head bone, `alphaMode MASK`,
  `AlphaThreshold` 0.8, **no** `ALPHA_ENABLED`); the same effect variant draws the head parts m16-m20.
  The game's mapped `Opaque` pass of that variant has `alpha_to_coverage = true`, no blend, and the pixel
  program reads no `AlphaThreshold` (0 discards). FFXU forces `FFX_ALPHA_TEST` on every character material and
  cuts m22 at 0.8: hard card edges where the game has a soft coverage edge and no cut.
- Standard c002: `ALPHA_ENABLED` materials m04, m05, m08, m10, m11, m12, m18. The game's `Transparent` pass
  blends SRC_ALPHA / INV_SRC_ALPHA, writes depth, and discards below `AlphaThreshold` (0.35; m10 0.40).
  FFXU draws them opaque with the cut (only `ALPHA_ENABLED` + `SPECULAR_SUGIMOTO` "glass" blends).
- Covered texels (alpha over the drawn UV area): m22 91 % >= 0.95, 1 % in [0.01, 0.8); c002 m04/m05 100 % >= 0.95,
  m08/m18/m10 about 4 % partial.

# After the fix (player 8f7630ba, Mono quick build of a7b3d1a6 + lane/hair-blend)

## Read these: before | after contact sheets in `.scratch/hair-blend/sheets/`

Every tile is the centre 400x400 px of one 1920x1080 frame of the turn clip, at 200 px. Columns: before (a7b3d1a6) | after (8f7630ba).

| sheet | rows | clip frame |
|---|---|---|
| `sheet-after-back.png` | standard c002: Remastered default, sway off, SSAO off, shadows off, sway+SSAO off, HD on, Classic | 119 (back, 180 deg) |
| `sheet-after-side.png` | same seven | 60 (side, 91 deg) |
| `sheet-after-front.png` | same seven | 0 (front) |
| `sheet-after-hd-back.png`, `sheet-after-hd-side.png`, `sheet-after-hd-front.png` | HD c102 (the owner's model): Remastered default, sway off, SSAO off, shadows off, Classic | 119 / 60 / 0 |
| `sheet-party-back-remastered.png` | the seven party members from behind | 119 |
| `sheet-party-back-classic.png` | same, Classic | 119 |

Raw sets: `pics/after-*` and `pics/afterhd-*` (the same twelve settings as the before sets above, same commands);
`pics/beforepc-<look>-<model>` and `pics/afterpc-<look>-<model>` for c001, c003, c004, c005, c006, c007 (the owner's room holds the
whole party; the pose check closes up on that actor). All on headless x-boss.

The model close-up viewer (`--selftest-model-closeups`, `pics/census-before|after`, `pics/census-beforefiend|afterfiend`) shows no
difference at all (14 party models x 2 looks: 0.0 % of pixels differ): it draws from its own materials, so it is no evidence either way.

## Numbers (my reading only, no eyes: the lead reads the sheets)

Columns are clip frames 0 (front), 60 (side), 119 (back): mean luma whole frame / head box / edge count in the head box, before > after,
then the share of pixels differing by more than 8/255 (whole frame / head box).
stdrem-default | back 40/35/3625 > 40/35/3673 d0.3/0.7 | front 40/38/1981 > 44/42/2318 d14.0/6.0 | side 69/66/18291 > 69/66/18166 d5.5/17.5
stdrem-nohair | back 40/35/3692 > 40/35/3700 d1.4/4.0 | front 37/35/1816 > 43/40/2189 d30.9/24.6 | side 69/66/18253 > 69/66/18282 d5.6/13.4
stdrem-nossao | back 43/41/4413 > 44/41/4431 d2.1/3.9 | front 38/34/1753 > 49/43/2503 d62.9/64.7 | side 73/72/19702 > 73/72/19683 d7.2/14.2
stdrem-noshadow | back 40/35/3711 > 40/35/3716 d1.5/4.0 | front 41/39/2085 > 45/43/2369 d13.2/5.6 | side 69/67/18611 > 69/67/18436 d2.4/4.2
stdrem-nohair-nossao | back 44/41/4446 > 44/41/4445 d0.2/0.4 | front 49/43/2501 > 48/43/2456 d0.1/0.1 | side 73/72/19760 > 73/72/19742 d3.0/9.7
stdrem-hd | back 38/38/4038 > 38/38/4033 d2.0/6.2 | front 38/42/3144 > 47/52/4315 d53.6/60.1 | side 69/84/33314 > 69/83/33097 d7.5/19.8
stdcla-default | back 44/41/4306 > 44/41/4248 d4.1/14.1 | front 51/45/2814 > 51/45/2820 d0.2/0.2 | side 73/71/19441 > 73/71/19550 d1.7/2.5
HD rem-default | back 38/38/4008 > 38/38/3966 d3.6/12.8 | front 38/42/3162 > 47/52/4260 d53.2/59.2 | side 69/84/33596 > 69/84/33032 d10.1/22.5
HD rem-nohair | back 38/38/3856 > 38/38/3867 d3.0/10.6 | front 47/52/4224 > 41/44/3404 d38.5/41.8 | side 70/84/33045 > 70/84/33348 d8.7/18.2
HD rem-nossao | back 43/41/4089 > 43/41/4121 d0.9/1.7 | front 48/51/4252 > 46/49/4058 d1.6/1.5 | side 74/93/37656 > 74/93/37705 d3.1/10.4
HD rem-noshadow | back 38/38/4027 > 38/38/4046 d0.6/1.1 | front 44/48/3871 > 47/52/4276 d7.3/8.5 | side 69/83/32904 > 69/83/33094 d1.7/3.4
HD rem-nohair-nossao | back missing | front missing | side missing
HD rem-hd | back missing | front missing | side missing
HD cla-default | back 43/41/4244 > 44/41/4273 d0.4/1.2 | front 51/45/2836 > 51/45/2827 d0.1/0.0 | side 73/71/19284 > 73/71/19540 d1.8/3.8

- The owner's model (HD c102, Remastered default): back 38/38 before and after (edges 4008 > 3966, 12.8 % of the head box differs);
  SSAO off 43/41 before and after. So the back of the hair is as dark as before, and in Remastered it is still 5 under SSAO off.
- HD face (front): default 38/42 > 47/52, which is what "sway off", "SSAO off" and "shadows off" each read before. After the change
  the default front equals its own SSAO-off (46/49) and shadows-off (47/52) runs: the hair no longer darkens the face.
- Standard c002 in Classic: front and side the same picture (0.0-0.2 % and 1.7-2.5 % of the head box), luma the same; the back differs
  in 14.1 % of the head box (edges 4306 > 4248) at the same luma 44/41. HD in Classic: back 1.2 %, front 0.0 %.
- Battle portrait (`pics/chk-portraitsy-before|after/player.log`): Yuna's 22 draws list the same materials before and after
  (`Classic/Cloth zw=1 b=1/0 cut=0.35` x 12 and more): the rule is not reached there.

## Party from behind (clip frame 119), before > after
  c001 Tidus: back luma 67/76 > 67/76, edges 24198 > 24493, diff 3.3/13.1 % (whole/head)
  c002 Yuna: back luma 40/35 > 40/35, edges 3625 > 3673, diff 0.3/0.7 % (whole/head)
  c003 Auron: back luma 54/72 > 54/72, edges 3295 > 3371, diff 1.1/1.5 % (whole/head)
  c004 Wakka: missing (False/False)
  c005 Lulu: back luma 77/65 > 77/65, edges 17199 > 17193, diff 5.9/16.0 % (whole/head)
  c006 Kimahri: back luma 67/75 > 66/74, edges 10894 > 10651, diff 9.4/17.5 % (whole/head)
  c007 Rikku: back luma 78/68 > 78/68, edges 15964 > 15865, diff 1.4/4.7 % (whole/head)
sheet-party-back-classic.png: the seven party members from behind (clip frame 119), before | after.
  c001 Tidus: back luma 73/83 > 73/83, edges 27491 > 27459, diff 2.0/8.7 % (whole/head)
  c002 Yuna: back luma 44/41 > 44/41, edges 4306 > 4248, diff 4.1/14.1 % (whole/head)
  c003 Auron: back luma 62/77 > 62/77, edges 3648 > 3777, diff 3.5/6.8 % (whole/head)
  c004 Wakka: missing (False/False)
  c005 Lulu: back luma 79/69 > 80/69, edges 21218 > 21337, diff 11.4/18.0 % (whole/head)
  c006 Kimahri: back luma 69/80 > 68/77, edges 12823 > 12094, diff 9.1/16.0 % (whole/head)
  c007 Rikku: back luma 80/71 > 80/71, edges 16280 > 16282, diff 2.5/4.6 % (whole/head)

## The other checks

- Sweep `tools/xleft.sh sweep 7 15 27` on x-left, base then fixed player (`sweep-base`, `sweep-fix`): 3/3 passed both times, map and
  held update exact both times (7: bsil00 281; 15: klyt00 362; 27: lchb00 298). Picture check against the references (mean RGB of 255):
  save 7 9.224 > 9.263, save 15 6.895 > 6.889, save 27 6.681 > 6.681. The three rooms pose no character model (the logs say
  `0 character model(s) posed`), so the card rule cannot move these pictures; the 0.04 is run-to-run noise of the room.
- `--selftest-party-picker --devsave=7` (the menus' 3D previews): PASS before and after. Its pictures are on the box only
  (`shots/chk-picker-before|after`, not fetched); `pics/chk-*/player.log` has the logs.
- `--selftest-ssao --ssao-shots=s7,w42`: PASS before and after; SSAO on-vs-off diff in bsil00 1.78 mean (before: see the before log).
- `--selftest-char-shadows --char-shadow-shots=s7`, `--selftest-portraits --devsave=7 --battle=3,0,0`: exit 0 before and after.
- See-through circle: code, not a picture: the clip is skipped for every character pass (`ClassicSurface.hlsl`, `!FFX_CHARACTER`), so
  hair never faded and does not now. Outlines: the portrait and target outlines take the model's own alpha coverage and the unblended
  `TargetMask` pass; cards now write their real alpha there, as the lenses do since B87.

## Cost (x-left, windowed, `--exclusive`, one 20 s window each, alone on the GPU)

GPU others during the runs: 0.4 % on average, 1.2 % at most (gnome-shell), over 13 samples (the `fix-field` run; the other runs are in
`pics/<name>/run.log`). The hall is guad06 reached with `--bench-warp=141,0` from developer save 7: the player log names c001-c008 there.

| player / scene | room | frames | draws | main work mean/p95/p99 ms | render thread mean/p95 ms | GPU mean/p95/p99 ms | present wait ms |
|---|---|---|---|---|---|---|---|
| base-hall | /map/guad/guad06/ | 6042 | 372 | 2.93 / 4.41 / 4.93 | 0.93 / 1.28 | 2.36 / 3.42 / 4.14 | 0.34 |
| fix-hall | /map/guad/guad06/ | 6011 | 373 | 2.93 / 4.41 / 4.98 | 0.94 / 1.28 | 2.37 / 3.46 / 4.10 | 0.36 |
| base-field | /map/bsil/bsil00/ | 5161 | 580 | 3.43 / 4.76 / 5.25 | 1.05 / 1.43 | 2.79 / 3.58 / 4.66 | 0.40 |
| fix-field | /map/bsil/bsil00/ | 5105 | 580 | 3.48 / 4.81 / 5.31 | 1.06 / 1.42 | 2.82 / 3.64 / 4.55 | 0.40 |
| base-battle | /btlmap/cdsp/cdsp00_a/ | 5915 | 452 | 3.06 / 3.77 / 4.18 | 0.96 / 1.27 | 2.36 / 3.65 / 3.69 | 0.28 |
| fix-battle | /btlmap/cdsp/cdsp00_a/ | 5972 | 452 | 3.01 / 3.63 / 4.05 | 0.96 / 1.25 | 2.35 / 3.63 / 3.67 | 0.30 |

## Valid sets (2026-12-11, real players)

Every earlier "after" set, `chk-*-after`, the `fix-*` benches and `sweep-fix` came from the base player by mistake: `tools/unity.sh quickbuild` only
compiles. They were all retaken on a player built in full from the lane (its DLL holds `IsCharacterCard`; the player logged the lines below).

- Owner's view (behind and above, 27 degrees down, clip frame 0 flipped upright): `sheets/sheet-owner-back-above.png` (before | after per row:
  Remastered standard sway on, sway off, Remastered HD sway on, sway off, Classic standard, Classic HD), `sheet-owner-front-above.png`,
  `sheet-owner-back-above-clip30.png`. Raw: `pics/ob-*` (base player with the close-up camera, 6 sets) and `pics/oa-*` (card rule, 6 sets).
  Before: `ob-rem-hd-swayon/player.log` lists every card `b=1/0 cut=0.40..0.80 q2000 casts`; after: `oa-rem-hd-swayon/player.log` lists
  `b=5/10 cut=0.13|0.24|0.35|0.40 q3086..3099 GLASS`.
- Party census, both looks: `pics/census-before` and `pics/census-after` (sets `remastered`, `classic`); fiends before: `pics/census-beforefiend`.
- Party close-ups: `pics/afterpc-*`; the twelve switched sets `pics/after-*` and `pics/afterhd-*` (default, no hair sway, no SSAO, no shadows,
  Classic); checks `pics/chk-*-after` (portraits x2, picker, SSAO, shadows), `pics/sweep-fix`, benches `pics/fix-*`.
