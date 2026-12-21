ready 7fac5b951

# B584 sins06-auron-pyreflies: no pyreflies around Auron in the Dream's End close-up

Opus 5.5 at high effort. Branch `lane/sins06-auron-pyreflies`. ffxu-dev is merged (7fac5b951).

## Answer

**Why there were no flies.** B581's near rule did not hide them. The flies were never in the picture at all.
- At frame 2268 the 8 field pyreflies of `sins06-fp23` circle Auron's (c103) root at (2.71, 0, −131.72).
- The camera frames his head and shoulders. His drawn body is 12-16 units nearer the camera than his root.
- So every fly falls far off the left edge, at screen x −650 to −3100 px (`probe-rem-2268/flies.tsv`).

**Classic.** The game's own Classic look draws no flies in this shot either. Remastered matched the game exactly.

**What changed.** The owner expects flies around Auron, who is unsent, so Remastered now adds a few. I chose to add them only in Remastered. The reasons are under "Decisions".

## Route used to reach the shot

- No developer save reaches Dream's End, so the lane used developer save 110 and warped there.
- It set story 3400 (`write_u16(0x0112ca90+0xbec, 3400)`) and called `ffxu.dev.warp(325, 0)`. Event `si/sins0600` then plays and reaches the close-up at about update 2270.
- The farplane probe held the exact frame (`--farplane-event=si/sins0600:2268`) in both looks.
- Plain `ffxu.dev.shot` scans of the run gave the stills before the fix.
- No owner save was loaded or copied. Only the report's text and screenshot were read.

## Cause, in detail

- **B581 rules.** `PyreSmokeMath.NearCap` and `NearFade` keep every fly beyond twice the near plane. They never remove all flies from a close-up, and `PyreSmokeJobsTests.NearCapAndFadeGuardTheirEdges` already pins this. Not the cause.
- **The game's own placement.** FieldPyreflies places flies at the game's card positions, around the actor's root. A cutscene camera framing a face keeps the root far off screen. So any close-up of a person the swarm circles shows no flies, in both looks.
- **Probe numbers.** Before the fix: 8 flies on 8 cards, 0 on the picture. In `probe-rem-2268/actors.txt`, c103's renderers span view y −9.6..1.7 and depth 5.3..20.0, so his body fills the picture.

## Fix (the class, not the shot)

The fix adds **close-up keepers** to `Runtime/Look/Fire/FieldPyreflies.cs`. It contains no per-room code.

**When keepers appear.** All of these must hold:
- the game is in a cutscene (not player control, battle or a map change);
- no field fly is on the picture;
- a drawn person (actor kind 0/2 with a live model) fills at least half the picture's height;
- the swarm circles that person's root, within the keeper reach.

**What they look like.**
- Up to 6 keepers. They copy the tracked flies' own motion, scaled into the framed body's box.
- Their anchor sits 35% of the way into the body's depth, so they are in front of the face, not behind it.
- Light is 0.6 of a normal fly. On-screen half-width is capped at 24 px on a 540-line picture.
- They use only spare capacity (`Capacity − ActiveCount − companions`), so other flies are never pushed out.
- They go away when the shot ends or a real fly comes back on the picture.

**Logging.** `Describe()` now ends with `keepers N (reason)`, so a probe or log line says why keepers are off.

**Tests.** Both are in `FieldPyrefliesTests`, built from the sins06 numbers:
- `ACloseUpOfAPersonTheSwarmCirclesKeepsSmallDimFliesOnThePicture`: count > 0, each keeper on the picture, each within the 24 px cap, light ≤ 0.6.
- `CloseUpFrameRefusesFarShotsAndBadInput`: far shots, a small person, NaN input, and a camera inside the box are all refused.

**Fail first.** With `PlaceKeepers` disabled, the first test fails: "the close-up keeps flies on the picture. Expected: greater than 0 But was: 0". Result XML: `.scratch/unity-EditMode.mOXGxE24.xml`, 18/19.

## Decisions (owner asked for no questions; reasons here)

1. **Remastered only. Classic stays as the game draws it (no flies).** Classic is meant to match the game, and the game draws none here.
2. **Few, small and dim: 6 keepers, light 0.6, ≤24 px.** The brief says close-ups keep flies "shrunk and dimmed". A few flies drifting past Auron's face read as pyreflies without covering the shot.
3. **Keepers copy the motion of the game's own tracked flies.** They need no new emitter or new art, and they follow the game's own swirl.
4. **Gate on "the swarm circles this person's root".** Without this gate, every close-up in every room near any swarm would grow flies.
5. **The brief's example test (a camera 0.5 m from a body) passes on today's B581 rule.** B581 caps and dims flies but keeps them. The real failing class was flies off the picture, so the fail-first test is the keeper test.

## Results

**The shot after the fix**, probe at 2268 on f41a93fc6:
- Remastered: `keepers 6 (close-up)`. Small, dim flies show around Auron's head (`probe-after2-2268/remastered.png`).
- Classic: unchanged, no flies (`probe-after2-classic-2268/classic.png`).

**Held-view cost of the shot.** 17 frames at 1280×720, mean/p95/p99 in ms, Remastered after the fix:

| Thread | mean | p95 | p99 |
|---|---|---|---|
| main work | 4.93 | 3.63 | 3.63 |
| render thread | 1.30 | 1.28 | 1.28 |
| GPU | 7.48 | 3.82 | 3.82 |

GC is 0 B/frame. The mean is above p95 because one long frame sits in a short window. Before the fix: main 6.74/6.00/6.00, render 1.49/1.41/1.41, GPU 8.27/3.66/3.66.

**B581 endgame 200-fly kill cost**, the same command as B581. x-left `--exclusive`, r 57, 10 segments, 1861×1024. Log: `logs/cost-after.log` and x-left run `20261221-171927-1522826`.

| | B581 (landed) | This lane |
|---|---|---|
| GPU, with-segments, mean/p95/p99 ms | 4.68/4.97/6.33 | 5.06/5.84/6.07 |
| GPU, without-segments, mean/p95/p99 ms | 3.52/4.45/4.48 | 4.03/4.54/4.58 |
| GPU cost of the burst (median) | +1.16 ms | +0.69 ms |
| Main work, with-segments, mean/p95 ms | 3.11/3.75 | 5.75/13.33 |
| Main work, without-segments, mean/p95 ms | 3.18/3.78 | 5.40/12.25 |

- The burst's own GPU cost did not rise.
- Main work rose in both columns by the same amount. That comes from the box, not the lane: segments 9-10 ran with x-left CPU busy at 97% of 16 cores (another job). Segments 1-8 show main 3.67-5.42 ms.
- Keepers cannot run in a battle (they are cutscene-only), so the kill path is unchanged by construction.
- Both runs print the self-test's own "budget 0.5 ms NOT within" line, as B581's did.

**Kill still.** `pics/kill-after/fx-pyreflies-03.png` (and 00-05) on f41a93fc6: PASS, two native deaths, flies drawn as before.

## Checks

- **Compile.** `tools/unity.sh check` ok (`logs/check1.log`), and again after the merge (`logs/check-merged.log`).
- **EditMode** `PyreSmoke|IntroFire|FieldPyreflies`: 132/132 on f41a93fc6 (`.scratch/unity-EditMode.jjWvDy2d.xml`). After the merge: `logs/test-merged.log`, 132/132 (`.scratch/unity-EditMode.AJcTxPHY.xml`), compile ok.
- **check-test-filter.** OK on the merged tree. It selects FieldPyrefliesTests, the only test class this lane grew (+149 lines, 19 tests).
- **Sweep 7 15 27.** 3/3 PASS, exact map/update. Mean RGB difference median 6.895, worst 9.263 (B581: 6.895 / 9.258). Report: `.scratch/sweep/`.
- **Full suite.** Not run: no shared code changed (only FieldPyreflies and its tests).
- **IL2CPP.** The new code uses plain structs, a delegate and lists, with no reflection.

## Census: cutscenes with pyreflies near a close-up camera

The census source is `/data/projects/ffx-unity/.scratch/landed/field-pyreflies/b79-survey.json` (B79's field-pyrefly survey), with notes in `census-rooms.txt`.

The rule is generic, so it covers every room that has field pyreflies. The rooms where a cutscene frames a person whose swarm sits at their root, and so can lose its flies the same way, are:

- **Unsent and sending scenes**
  - sins05 / sins06 / sins07 (Dream's End: this report, and Auron's farewell in the ending)
  - lmyt01 (Belgemine's sending)
  - kino07 (Mushroom Rock sending)
  - znkd05 (Auron/Jecht flashback)
  - znkd06 / znkd07 / znkd10 (Zanarkand harbour, ending)
- **Fayth chambers**
  - dome03 / dome06 (Zanarkand Dome)
  - bvyt13 (Bevelle)
  - azit04 (Home sanctum)
- **Farplane**
  - ikai01 / ikai06 / ikai08
- **Others with script-bound flies near people**
  - bvyt00 / bvyt05 (Bevelle wedding, Inquisition)
  - dome00 / 01 / 04 / 05 (Zanarkand Dome halls)
  - maca04 (Macalania lake bottom)

Ambient-only rooms are not cutscene close-ups, so the gate never fires there:
- mcfr00-14, guad00-04, nagi05, zkrn00-03;
- genk01's always-on flies.

Only sins06 was checked live. The other rooms are covered by the same rule, and the B581 kill and the sweep show nothing changed elsewhere. A live census of the ending (sins07, Auron's farewell) is the obvious follow-up for the owner check.

## Pictures and evidence (all under `.scratch/sins06-auron-pyreflies/`; game frames, never committed)

- **Owner report (read only):** `/data/projects/ffx-unity/.scratch/owner-2026-12-21a/reports/2026-12-21_1330_sins06/screenshot.png`
- **Before, Remastered scan:** `pics/before-scan/r01.png` … `r90.png`, `pics/scan1.jpg`, `pics/scan2.jpg`, `pics/scan3.jpg`, `pics/scan-auron.jpg`
- **Before, Classic scan:** `pics/before-classic/c01.png` … `c40.png`, `pics/scan-classic.jpg`, `pics/classic-pairs.jpg`
- **Before/after comparisons (earlier rounds):** `pics/cmp1.jpg`, `pics/cmp2.jpg`, `pics/cmp3.jpg`, `probe2268.jpg`
- **Probe before (Remastered):**
  - `probe-rem-2250/{remastered.png, remastered-nofarfade.png, cards.png}` + actors.txt, flies.tsv, groups.tsv
  - `probe-rem-2268/{remastered.png, remastered-nofarfade.png, cards.png}` + actors.txt, flies.tsv, groups.tsv
- **Probe, first fix attempt (keepers behind the body, none visible):** `probe-after-2268/{remastered.png, remastered-nofarfade.png, cards.png}` + tsv/txt
- **Probe after (Remastered, keepers visible):** `probe-after2-2268/{remastered.png, remastered-nofarfade.png, cards.png}` + tsv/txt
- **Probe after (Classic, unchanged):** `probe-after2-classic-2268/classic.png` + tsv/txt
- **Side by side, before | after:** `pics/before-after-2268.jpg`. Crop of the after picture: `pics/after2-crop.jpg`.
- **B581 kill stills after:** `pics/kill-after/fx-pyreflies-00.png` … `fx-pyreflies-05.png`, `pics/kill-after/kill-03.jpg`
- **Logs:**
  - `logs/check1.log`, `logs/test1.log`, `logs/test2.log`, `logs/failfirst.log`
  - `logs/build1.log`, `logs/build2.log`
  - `logs/after-probe-player.log`, `logs/after2-probe-player.log`
  - `logs/cost-after.log`, `logs/kill-still.log`, `logs/sweep.log`
  - `logs/check-merged.log`, `logs/test-merged.log`

## Commits

- f9a5d1158: close-up keepers and tests.
- 178098725: the test allows projection round-off.
- f41a93fc6: keepers in the front part of the body's depth; Describe names the reason.
- 7fac5b951: merge ffxu-dev.

## Follow-ups

- A live check of Auron's farewell (sins07, ending). The same rule should cover it.
- Keepers copy the motion of the first 6 tracked flies. If the owner wants more or fewer, `MaxKeepers` and `KeeperLight` are the two knobs.
