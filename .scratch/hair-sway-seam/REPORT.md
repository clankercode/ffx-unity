ready c1d856e28

# B227 hair-sway-seam: report

Lane tip c1d856e28: the lane's commits with ffxu-dev 7451817fe merged in (no conflict; ffxu-dev's 18 files are movie-watch's,
none of this lane's). The player of every final picture, of the sweep and of the cost is eede8fbd9's. The commit after it,
dd4d666c8, takes out a switch that was off by default, and the merge changes no hair code, so no player was built again; on the
merged tree compile and the tests ran again (below). The lead's copy of the owner's guad06 quick save Q-68 was used from the run
folder only, is not in git, and is gone from both boxes (end of this report).

## 1. The seam at the back of the head: fixed for the class

The class: hair cards that hang from their own roots, on every party model (HD c101-c107 and standard c001-c007).

**Cause.** Where the free end of one card lies over the rooted top end of another, B198 pins the lower end (weight 0) while the
card over it swings, so a gap opens to the darker layer behind. With sway off nothing moves and the hair is one sheet. Evidence
(hiku08, developer save 105, HD Yuna, close-up from behind and above, fixed camera): the old sway has 339 new dark pixels in the
still and 273 on average in the clip (467 at most), in one or two pieces of 170-240 pixels; sway off against itself has 0 and 6.

**What did not work.**
- (a) "A card may not swing more than what lies under it", one factor per card (the stack rule): the cap stopped, the long cards
  over it kept their swing and opened larger gaps (the lead read 3-4 wedges; the back was darker than at rest over 746 pixels
  with the rule, 177 without). It is taken out (dd4d666c8).
- The lead's second form, the mean weight of the cards around a vertex, three ways (plain; only beyond B198's root band; the
  band held whole): none closes Yuna's seam, and the plain mean lifts hair within half a band of the roots from B198's 0.023 to
  0.367 on Yuna and from 0.009 to 0.155 on Tidus.
- (b) "Swing follows the stand-off from the skull": not built. The cap's free end and the fringe tips are 0.94-1.15 from the
  head's centre alike, so a stand-off law that leaves the fringe moving leaves the cap lifting (previous report).

**The fix: the least field.** For every free vertex of a hanging card, each hanging card within reach (2.5 sigma, sigma being the
radius, 0.10 bind units) gives a kernel-weighted average of its own weights around that vertex, roots counting as 0. The least
of these averages is the most the vertex may swing. The hold rises smoothly from 5 % to 35 % of the votes coming from other
cards, so hair with no other hanging card near it keeps its own weights to the digit. Nothing ever swings more than before, roots
are never touched, and upright cards (the fringe, the spikes) are not in the field.
`unity/FFXUnity/Assets/FFXU/Runtime/Look/Hair/PartyHairMeshPrep.cs:119-124` (knobs), `:776` (the call), `:837-955` (`ApplyField`).

Why the least and not the mean: at the seam a free end lies over a rooted top end, which stays at 0 whatever its neighbours do,
so a mean of the neighbours never comes down to it; only the card over it can give way. This is read from the weights and from
the stack rule's notes, not seen card by card.

Fixed camera, Yuna HD, new dark pixels (sway off against itself: 0 in the still, 6 on average in the clip, 41 at most):

| rule | still | clip mean | clip most | sway weight left |
|---|---|---|---|---|
| old sway (B225) | 339 | 273 | 467 | 100 % |
| mean 0.12 | 398 | 321 | 503 | 93 % |
| mean 0.12, only beyond the root band | 404 | 392 | 1199 | 92 % |
| mean 0.12, root band held | 461 | 369 | 605 | - |
| least 0.05 | 208 | - | - | 67 % |
| least 0.07 | 2 | 17 | 83 | 58 % |
| **least 0.10, the default** | **1** | **13** | **56** | **48 %** |
| least 0.12 | 0 | 13 | 77 | 44 % |

- Radius 0.10 is the lead's decision: 0.05 fails, 0.07 shows a faint speck in frame 0, 0.10 and 0.12 are clean, and 0.10 keeps
  more sway. The switches of the experiments (mean, root band, beyond band, parallel reach) are out of the shipped code; a dev
  build has `--hair-field=R` only.
- Counting only the cards that lie on a vertex (parallel within 45 degrees, or in front of or behind it along a normal) instead
  of every card within reach moved the sway kept by one point (c001 64 against 63 %, c101 62 against 61 %), so every card
  within reach counts and that switch is out too.

**Final player at defaults** (hiku08, HD models on, same fixed camera; `logs/final-chain.out`, `logs/final-rikku.out`):

| model | still: new dark px | clip of 60 frames: new dark mean / most px | sway off against itself | sway weight left |
|---|---|---|---|---|
| Yuna HD (c002) | 1 | 13.6 / 163 | 6.3 / 41 | 48 % |
| Tidus HD (c001) | 4 | 3.3 / 18 | 2.5 / 12 | 61 % |
| Lulu HD (c006) | 0 | 1.1 / 6 | 0.5 / 3 | 67 % |
| Rikku HD (c007) | 0 | 1.7 / 6 | 0.4 / 4 | 61 % |

Pixel counts are not motion (the background and the sway's phase differ between runs); the weight left is the measure.

**One thing for the lead to look at.** In Yuna's first final run two frames (24, 25) hold one dark sliver each, 93 and 138 pixels
(a thin strip about 150 px long at luma 24, the threshold being 28). Three more runs of the same clip took none: their worst frames
have 69, 50 and 51 px, in pieces of 61, 36 and 27 px at most, with means of 17.2, 10.6 and 12.2 px (`logs/yuna-repeat.out`). The
sheet is `crops/f-c002-dark-frames-rows-off_final1-4_l10_old-23-24-25.jpg`. I cannot say from numbers alone whether the sliver
shows at playing speed.

**The fringe keeps moving.** The census prints the greatest front tip weight 1.000 on every model at 0.10 (B198's own values
where they are lower: c004 0.695, c005 0.641, c104 0.589, c006 0, unchanged), and the greatest root weight 0.0000 on every model.
B198's fringe tests (`HairLaneTests`) are in the filter and pass. In the synthetic test the fringe tip stays at 1.000.

## 2. Dark first frames: the game's own fade (as in the previous report; nothing to fix in the player)

The save opens on the scene in which the party enters the hall; its fade-in from black ends at game update 172, and the self-test
took its close-ups from update 163 on. The dip was a function of that update (168: x 0.74 of the brightness, 173: none), with
sway on in 8 of 15 runs and off in 7, and the whole frame was darker in equal measure. Dev tooling only: the close-up now waits
for the game's fade, the effects' fade and the loading screen (`Runtime/SelfTests/PoseSelfTest.cs:509`); `--pose-closeup-under-cover`
keeps the old timing on purpose. The 12 final close-up runs of the final player each say `ffx selftest pose: PASS`.

## 3. Hair shades the hair: hair-only cards stop casting; the ground shadows stay

- Change: `Looks.ShadowSettings.CastsCard(card, hair)` (`Runtime/Look/Shadows/ShadowSettings.cs:329-338`). A submesh that is hair
  (it carries hair weights) no longer casts. A submesh that is not hair but draws with a hair material keeps casting through a
  copy of the material that the asset owns and destroys with itself: `ClassicLibrary.cs:359` (`_hairMaterials`), `:363` (`HairCopy`),
  `:549` (after the hair weights are prepared), `:730`, `:743` (`StopHairCasting`), `:777`, `:790` (`HairOnlyMaterialsOf`).
  `--shadows-hair-casts` keeps the old way in dev builds.
- The first form (509dd8cf6) switched by material index. That was wrong where a submesh that is not hair draws with the hair's
  material (c001 submesh 4; c003 submeshes 1 and 16; c006 submesh 1): a body submesh lost its shadow. 5318deda2 fixed it; six
  tests cover it.
- Other users of submesh and material indices, read one by one for the same mix-up: `ClassicLibrary.Instantiate`, `MaterialsOf`
  and the texture animations, `ClothView.Bind`/`BindDisplacement`, `HiddenParts`, `PartyPickerStage`, `BattlePortraits`,
  `EnemyModelPreview`, `SpoilsModelStage`, `LoadingView`, `GetOrCreateDraped` with `HighDetailClothRetarget.ApplyDisplacementUvs`,
  `PartyHairRuntime.ApplyBlocks`/`DisableRenderer`, `ShadowSettings.Renderer`, `WaterRuntime`, `FoliageRuntime`. None of them
  mixes the two index spaces.
- Live dumps of the final player (`ffx pose: close-up materials`, `PoseSelfTest.cs:602`): HD Yuna's head part has slots 5 and 6
  (q3094, q3099) "HAIR no cast" and every other slot "casts"; HD Tidus: slots q3097 and q3098 "HAIR no cast"; Auron standard:
  the hair slot "HAIR no cast" while the same material q3093 on two other slots casts; Auron HD: the hair slot "HAIR no cast". The
  body parts cast everywhere. In guad06 the final player prepares c101, c102, c103, c104, c106 and c107 with "hair does not cast".
- The 6/255 is gone (`logs/shade-final.txt`, guad06, the final player, sway off on both sides, same game update, hair casting
  against not): the head box of the close-up from behind has 53.1 % of its pixels darker with casting, by 6.4/255 on average; the
  whole picture 55.2 % by 6.1/255; from the front 13.4 % by 6.3/255. This corrects the "0.09 % of the close-up" of the previous
  report, which was measured on a pair taken before the self-test waited for the fade.
- Ground shadows stay: in the game-camera picture only 0.167 % is darker with hair casting (3,461 px, 8.6/255 deep: the hair's own
  shadow on the floor and the body) and 0.07 % is lighter; everything else, the head's and body's shadows included, is the same.

## Changes (at c1d856e28)
- `Runtime/Look/Hair/PartyHairMeshPrep.cs`: the field: `:59-60` (`FieldVertices`, `FieldShift` of a component), `:119-124`
  (`FieldDefaultRadius` 0.10, `FieldOtherMin` 0.05, `FieldOtherFull` 0.35, `FieldForced` for tests, `--hair-field`), `:776`,
  `:800` (`HairCard`), `:837-955` (`ApplyField`). The stack rule, its constants, `ApplyStackRule`, `StackLedge`, `StackAllow`,
  the stacked-card count, the card's stack factor, limit and driven vertices are gone.
- `Runtime/Look/Shadows/ShadowSettings.cs:329-338`; `Runtime/ClassicLibrary.cs:359, 363, 549, 696, 709-714, 730-790`.
- `Runtime/SelfTests/PoseSelfTest.cs`: `--pose-warp=MAP,ENT` (`:51`, `:158`, `:427`), `--pose-closeup-under-cover` and the wait
  for the fade (`:145`, `:509`), the per-slot cast dump (`:602`).
- `Tests/EditMode/HairStackTests.cs`, 8 tests: the cast (`:213`, `:244`, `:257`, `:285`, `:307`, `:326`); the field on a synthetic
  skull, cap, nape strand and fringe (`:343`: the cap over the strand swings less, a ledge lower no more, the card under keeps
  its sway, never more than without the field, roots of both cards stay 0, hair alone and the fringe unchanged); the census on the
  real models c001-c007 and c101-c107 at radii 0.07, 0.10, 0.12, 0.15 and 0.20 (`:401`).
- `Tests/EditMode/HairLaneTests.cs:691`, `Runtime/Look/Hair/PartyHairSelfTest.cs:851`: `AnalyzeStrands` has one `out` fewer.

## Census (EditMode, radius 0.10, `logs/check-tests-stack.out`)

| model | hanging cards | in the field | free vertices lowered | sway weight left | lying pairs more than 0.30 apart, without -> with | prepare, ms, without -> with |
|---|---|---|---|---|---|---|
| c101 Tidus HD | 84 | 84 | 6843 of 8524 | 61 % | 2329 -> 48 | 16 -> 43 |
| c102 Yuna HD | 52 | 52 | 2340 of 2825 | 48 % | 2462 -> 4 | 10 -> 29 |
| c103 Auron HD | 40 | 38 | 1052 of 2119 | 68 % | 272 -> 16 | 7 -> 13 |
| c104 Kimahri HD | 8 | 4 | 11 of 116 | 95 % | 0 -> 0 | 2 -> 2 |
| c105 Wakka HD | 1 | 0 | 0 of 2788 | 100 % | 0 -> 0 | 7 -> 8 |
| c106 Lulu HD | 12 | 11 | 1410 of 2012 | 67 % | 556 -> 8 | 7 -> 14 |
| c107 Rikku HD | 60 | 60 | 2211 of 3543 | 61 % | 504 -> 58 | 10 -> 28 |
| c001 Tidus | 87 | 87 | 3029 of 3851 | 63 % | 400 -> 36 | 7 -> 20 |
| c002 Yuna | 14 | 11 | 107 of 410 | 94 % | 4 -> 0 | 9 -> 3 |
| c003 Auron | 4 | 0 | 0 of 866 | 100 % | 8 -> 8 | 2 -> 3 |
| c004 Kimahri, c005 Wakka, c006 Lulu, c007 Rikku | 1-5 | 0 | 0 | 100 % | 0 -> 0 | 1-2 -> 1-2 |

"A lying pair" is two cards' vertices within 0.10 of each other. The prepare times are single measurements of the same test run,
so differences of 2 ms are noise; the field costs at most 27 ms per model, once, when the model loads.

## Checks (c1d856e28 unless said)
- `tools/unity.sh check`: compile ok (on eede8fbd9, on dd4d666c8 and on the merge).
- EditMode `Hair|PartyHair|HairStack|ClassicLibrary|ShadowSettings`: 43 of 43 at eede8fbd9; 40 of 40 at dd4d666c8 and on the
  merge (the three stack tests went with the rule). The brief's filter and the lead's together,
  `Hair|PartyHair|HairStack|HairBlend|ClassicLibrary|ClassicMaterials|ShadowSettings`: 41 of 41 on the merge.
- Sweep `7 15 27` on x-left with the lane's player (eede8fbd9's tree): 7 PASS (checkpoint matched, mean 9.263), 15 PASS (6.893),
  27 PASS (6.681); 3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255.
- Live: 17 runs of the final player, each `ffx selftest pose: PASS` (the fixed-camera stills and clips of the four HD models,
  three repeats of Yuna's, the five guad06 runs).

## Cost
guad06 with the whole party (six models), x-left, windowed 1861x1024, `--exclusive`, `--bench=field --devsave=7 --bench-warp=141,0`,
one 20 s window each, base player against the lane's, two runs each. HD models are off in this bench, as they are by default.

| player | main work mean/p95 ms | main work minus present wait mean/p95 ms | render thread mean/p95 ms | GPU mean/p95 ms | draws | frames over 6.25 / 10 ms |
|---|---|---|---|---|---|---|
| base, run 1 / 2 | 3.26/4.78, 3.25/4.76 | 2.91/4.44, 2.91/4.42 | 0.94/1.28, 0.94/1.28 | 2.36/3.37, 2.35/3.34 | 366, 366 | 6/2, 6/2 |
| lane, run 1 / 2 | 3.25/4.77, 3.25/4.76 | 2.90/4.40, 2.89/4.41 | 0.95/1.28, 0.95/1.29 | 2.36/3.48, 2.36/3.41 | 361, 361 | 6/2, 6/2 |

Main work minus the present wait: base 2.910 ms mean and 4.429 p95, lane 2.899 and 4.401 (-0.011 and -0.027: noise). No marker of
the main thread moved by more than 0.002 ms. GC 0.47 KB a frame on both. GPU during the run: others 0.4-0.5 % on average and 1.3 %
at most (gnome-shell), the same in the four runs. The field is work at load, not per frame: +27 ms at most per HD model (census).

## Owner check (for the lead to place)
"With high-detail field models on, look at Yuna from behind and above, close: the back of her hair is one sheet while it sways; no
dark tear opens between the hair cards, and her fringe still moves. The hair is no longer shaded grey where it lies over other
hair, and her shadow on the ground still shows head and body. Tidus, Lulu, Rikku and Auron in HD look the same."

## Limits and follow-ups
1. Yuna's first final clip has a dark sliver in two frames (above); the sheet is there for the lead.
2. The field holds hair to its stiffest neighbour. Yuna HD keeps 48 % of her sway weight, Tidus HD 61 %, Lulu HD 67 %, Rikku HD
   61 %, Tidus standard 63 %; the rest keep 94-100 %. The radius is the trade: smaller keeps more sway and opens the seam again.
3. guad06 cannot choose the radius (the old sway shows only 628 new dark px there, the default 82); hiku08 is the reference. The
   radius was chosen on Yuna alone: the others show no seam under any rule in the fixed camera.
4. Cards crossing each other (lying at an angle, not on each other) are not held by the "lying pairs" count: c101 279 -> 109 and
   c107 206 -> 164 crossing pairs more than 0.30 apart remain. No seam was seen from them.
5. `--pose-closeup` takes the game actor id (c002), not the HD id (c102); with a short `--pose-watch` a close-up can be skipped
   when the HD model is not loaded at the first report (Rikku's first final run).
6. The cause is read from the weights; no picture names the two cards of the seam.

## Lua
Nothing exposed to Lua: hair weights and shadow casting are mesh and material state fixed when a model loads.

## Pictures, scratch, saves
`/data/projects/ffx-unity-wt/hair-sway-seam/.scratch/hair-sway-seam/PICTURES.md` (every sheet and what it shows; the last section
is the final player), `LEAD-READING.md`, logs in `logs/`. The folder is 1.8 GB (stills, the cited clips, the sheets); other raw
frames, the watch pictures of the beach runs and the fetched run folders under `.scratch/xleft` are deleted.
Run folders: `tools/xleft.sh clean --all` removed `/data/shared/ffxu-runs/hair-sway-seam` on x-left (348 MB) and on x-boss
(3.8 GB); both say "Nothing on the box" now. The guad06 save copies (`.scratch/hair-sway-seam/saves/guad06-q68` in this worktree
and `.scratch/saves/guad06-q68` in the run folder) are deleted; `find` finds no `ffx_001` of guad06 under either. No other save of
the owner's was read or written.
