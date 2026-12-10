blocked b9122a947

# B227 hair-sway-seam: report

Lane tip b9122a947: 13 commits on c81125b7e (MERGED ffxu-dev b889fc145 into the lane: b9122a947). **The seam is not fixed** (part 1). Parts 2 and 3 are done and were
checked in guad06 with the copy of the owner's quick save Q-68 the lead put into `.scratch/hair-sway-seam/saves/` at 08:33; that copy and its
copies on the boxes are deleted again.

## 1. The seam at the back of the head: not fixed

- Class: hair cards that overlap or meet with different weights. HD Yuna (c102, 53 cards): the cap's halves over the nape strands 20-22
  (the cap's lower edge 0.37 and 0.86 over roots at 0), and the long cards 13, 17, 19, 23 over the cap.
- Direction (a), "a card may not swing more than what lies under it": built. A hanging card whose free end lies 0.15-0.50 above the
  rooted top of another hanging card is scaled as a whole to (gap / 0.75)^2 (unity/FFXUnity/Assets/FFXU/Runtime/Look/Hair/PartyHairMeshPrep.cs:108-933). Its tests pass, its picture fails. hiku08, close-up from behind, sway on against off: the back of the hair darker by more than 20 over 177 pixels with B225's sway and 746 with the rule; the lead's tear region (x 960-1040, y 400-500): 2-4 before, 151 after. The cap stops, the long cards over it keep their swing and open larger gaps. So the rule is off by default
  (PartyHairMeshPrep.cs:124); a dev build starts it with `--hair-stack`. Players get B225's sway.
- Direction (b), "swing follows the stand-off from the skull": not built. From the card table the cap's free end and the fringe tips are
  0.94-1.15 from the head's centre alike: a stand-off law that keeps the fringe swaying (B198: tips 0.45-0.50 and more) keeps the cap lifting.
- Census of the rule on the real models (EditMode `HairStackTests`): 36 of 469 cards bound: c001 6 of 94 (least factor 0.061), c101 9 of 93 (0.052),
  c102 7 of 53 (0.077), c103 14 of 58 (0.093); none on c002-c007 and c104-c107. B198's invariants hold: roots 0, tips 0.85-1.00, Rikku's front tips 1.00.
- guad06 cannot show the seam: there sway on against off moves 777 pixels of the close-up.
- What is left: one amplitude for a position, shared by the cards that overlap there (weight and chain mix both), not a factor per card. Taking the
  heaviest weight around lifts the cap to the long cards' swing; taking the lightest holds the whole back still. Neither is built.

## 2. Dark first frames: the game's own fade; the pose self-test now waits for it

- In 15 guad06 runs with the old self-test the dip is a function of the game update the clip began at: 168: x 0.74 of the brightness; 169: 0.82;
  170: 0.88-0.90; 171: 0.92-0.97; 172: 0.98-1.00; 173: none. Sway on in 8 of them, off in 7: the darkest (168) had sway on, the second (169, sway off) x 0.82.
- It is the whole frame in equal measure: over the darker pixels RGB 59/52/57 against 78/69/75, x 0.755 each. Hair changes only its own pixels.
- Cause: the save opens on the scene in which the party enters the hall. Its fade-in from black (the game's screen filter, fade slot) ends at
  game update 172; the self-test took its close-ups at update 163-170, as soon as the HD models were loaded. With the fade logged per frame
  (`s-on`, `--pose-closeup-under-cover`): frame 0 luma 47.2 at fade 0.126 is 54.0 undimmed, the 54.1 the waiting clips begin at.
- Fix (dev tooling only): unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/PoseSelfTest.cs:510-542: the close-up waits until the game's fade filter, the effects' fade and the
  loading screen are at most 0.02 (20 s at most), says what it waited for, and `clip.csv` has the columns `gamefade,fade,black,loading`. After:
  6 runs, each waited 0.15-0.23 s (cover 0.33-0.46 when asked); each begins at update 175 with frame 0 at x 1.04 of frame 19 (the camera turning);
  every still is logged "screen clear".
- The player has nothing to fix: the fade is the game's own and is drawn as the game has it.

## 3. Hair shades the hair: hair-only cards stop casting

- Change: `Looks.ShadowSettings.CastsCard(card, hair)` (unity/FFXUnity/Assets/FFXU/Runtime/Look/Shadows/ShadowSettings.cs:330, 338); the asset's materials know their hair submeshes once the hair weights are prepared (unity/FFXUnity/Assets/FFXU/Runtime/ClassicLibrary.cs:365, 694). The hair submeshes are 96.5-100 % hair. `--shadows-hair-casts` keeps the old way in dev builds.
- guad06, sway off, same game update: with hair casting 0.09 % of the close-up from behind (about 1,900 pixels) and 0.05 % from the front are darker,
  by 7-10/255. That is the shade, as deep as the 6/255 B225's reviewer measured; it is gone when hair does not cast.
- Ground: watch pictures, hair casting against not: 4,400-4,750 more dark pixels, 10-15/255 deep, in two or three patches on the floor (x 840-1020 and
  300-480, y 780-900): the hair's own shadow on the ground. The characters' other shadows are the same (the lighter side of the difference is 0.05-0.11 %).
- hiku08 (developer save 105): 9.85 % of the pixels of the close-up differ between hair casting and not; the head box is 162.0 against 162.5.
- The close-up material dump still prints "casts" for every material because it lists other parts than the hair-bearing one; the hair preparation
  log line says "hair does not cast" or "hair casts".

## Changes
- `Runtime/Look/Hair/PartyHairMeshPrep.cs`: the stack rule (66: each card's factor and limit; 850: the rule), off by default (124).
- `Runtime/Look/Shadows/ShadowSettings.cs` 330, 338; `Runtime/ClassicLibrary.cs` 365, 694.
- `Runtime/SelfTests/PoseSelfTest.cs`: `--pose-warp=MAP,ENTRANCE` (156, 428); the wait for the fade (510-542).
  No developer save shows Yuna in guad06 (10 tried, `logs/probe.out`), so the owner's save was needed.
- `Tests/EditMode/HairStackTests.cs`: 4 tests (rule boundaries, a synthetic cap over a strand's rooted top, cards that cast and do not, the census).

## Checks (tip b9122a947)
- `tools/unity.sh check`: FFXU compile ok.
- EditMode `Hair|PartyHair|HairBlend|ClassicMaterials`: 37 total, 37 passed, 0 failed, 0 skipped.
- Sweep `7 15 27` on x-left with the lane's player (57077f869's tree): 3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.895 / 9.301 (0–255).; Sweep results: /data/projects/ffx-unity-wt/hair-sway-seam/.scratch/sweep; SWEEP EXIT 0
- Cost, guad06 with the whole party, x-left windowed `--exclusive`, one 20 s window each, two runs per player, measured on dafc07a8a (the later
  commits change weights prepared at load and a self-test only):

| player | main work mean/p95 ms | main work minus present wait | render thread mean/p95 ms | GPU mean/p95 ms | draws |
|---|---|---|---|---|---|
| base, run 1 / 2 | 3.26/4.76, 3.24/4.68 | 2.90/4.38, 2.89/4.33 | 0.95/1.29, 0.94/1.28 | 2.36/3.38, 2.35/3.38 | 365, 365 |
| lane, run 1 / 2 | 3.25/4.77, 3.25/4.75 | 2.90/4.43, 2.89/4.38 | 0.93/1.29, 0.95/1.28 | 2.36/3.43, 2.36/3.42 | 361, 360 |

  "GPU during the run: others 0.4-0.5 % on average, 1.3 % at most (gnome-shell)"; GPU busy 57-60 %; box CPU 25-27 %.

## Owner check (for the lead to place)
"With high-detail field models on, anywhere in HD: the shade on the hair under the back of Yuna's hair is gone while her shadow on the ground still shows
her head and body. The seam at the back of her hair with sway on is still there (not this lane's fix)."

## Lua
Nothing exposed to Lua: hair weights and shadow casting are mesh and material state fixed when a model loads.

## Pictures and scratch
`/data/projects/ffx-unity-wt/hair-sway-seam/.scratch/hair-sway-seam/PICTURES.md` (before and after, what each shows), `LEAD-READING.md`, logs in `logs/`
(`q2.txt`, `s.txt`, `ground.txt` for guad06; `after-numbers.txt` for hiku08). No owner save was read or written: only the lead's copy went into the runs.
