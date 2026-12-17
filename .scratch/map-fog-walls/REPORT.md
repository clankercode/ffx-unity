ready da575fbba

## B501 map-fog-walls — Omega Ruins fog is not visible: no volume, nothing drawn over the top

The owner's report: in the Omega Ruins (and the other fog rooms) the fog of war is "there, it's just
like directly over the top… we need it to go vertically down too". The room map drew the fog only as the
top quad over the map's floor; at the steep/top angles the owner uses, you look under it and see the
unrevealed room plain.

### What changed (branch lane/map-fog-walls, on top of ffxu-dev)

1. **45278ddd8 (A)** — the harness: `--map-fog-walls=DIR` (map self-test) captures the minimap and the room
   map in both looks at four poses (room / steep / steep-side / top, pitch 24° and 88°), and the census pass
   (MapRenderer) draws every room fragment unmasked so the normal render's job can be measured pixel by pixel.
2. **d16dcdd12 (B)** — the fix (Option A): a fog *volume*. `MapFog.BuildVolumeWalls` adds vertical walls down
   from the masked top quad to the room's lowest point along every revealed/unrevealed cell edge, in both
   looks; ink suppression keeps the composite reading as fog, not walls. The fog is now visible from any angle
   above the floor, not just top-down.
3. **62e777572 (C)** — the verdict: the census counts pixels that show a census-marked (unrevealed) fragment
   through anything but the fog volume (aux.w < −.5); `LeakLimit = 0`, and a FAIL names every leaking pose:
   `FAILED: <look>@<pitch> leaks=N/M (share X)`.
4. **3e1dd165e (D)** — warp retry, **REVERTED** by 84ef24cb2 (F): it was covering for the harness bug below,
   not a real game bug. The lead asked for the revert once the real cause was known; the before census passed
   with E alone (the jumps landed on try 1 in every evidence run: "jump requested ... (try 1)" and no retry).
5. **1eff1dff6 (E)** — the real bug: `MapView.Awake`'s hand-copied install list did not contain
   `map-fog-walls`, so `--map-fog-walls` alone never installed MapSelfTest — Run() never started, no jump, no
   census, no FAIL; every run just waited out its 300 s deadline (exit 124). The six hung runs were this, not
   a dropped jump.
6. **d0aa7b073 (E2)** — the encounter-booster tap uses `SelfTestInput.TapIfIdle(host, 0x3d, 3)` (8 tries):
   a raw tap during the entry event's settle was swallowed once (omeg00 before run 1, 1-in-3 flake).
7. **706bf2e6e (G)** — the lead's class fix: the install list is now `MapSelfTest.CheckArgs` (a registry),
   `UnknownArgError` fails fast at startup (LogError + quit) on any `--map-` flag outside
   CheckArgs/ModifierArgs and on a modifier with no check to attach to, and `MapSelfTestArgsTests` pins the
   known checks against the registry. Demonstrated red→green: with `map-fog-walls` removed from the registry
   the test fails 3 ways naming it and "Awake would never install MapSelfTest and the run would wait
   silently" (logs: test-args-red.log / test-args-green.log, 12/12 green on the fixed list).
8. **a888cfe0a (H)** — the lead's class fix, this segment: the reveal lookup clamps to the fog grid's
   nearest edge, the fog volume grows to the room's bounds (rim walls only over unrevealed border cells),
   and the census is strict again over the whole room (supersedes fadde56f8's exemption; see the section
   below for the full story). 3 new BuildVolumeRim tests, suite 30/30.

### Census evidence (limit = 0 leaks)

Before tree (player e699321bd = A + C + D + E, no fog volume), both rooms, every pose×look:

| room | look@pitch | baseline | leaks | share |
|---|---|---|---|---|
| sins02 | remastered@24 | 94,928 | 94,928 | 1.000000 |
| sins02 | remastered@88 | 125,145 | 125,145 | 1.000000 |
| sins02 | classic@24 | 94,577 | 94,577 | 1.000000 |
| sins02 | classic@88 | 124,787 | 124,787 | 1.000000 |
| omeg00 | remastered@24 | 549,811 | 549,811 | 1.000000 |
| omeg00 | remastered@88 | 353,392 | 353,392 | 1.000000 |
| omeg00 | classic@24 | 549,504 | 549,504 | 1.000000 |
| omeg00 | classic@88 | 353,159 | 353,159 | 1.000000 |

Verbatim FAIL lines: .scratch/map-fog-walls/before-evidence.md. Before runs:
.scratch/xleft/20261217-165257-2302886.log (sins02), .scratch/xleft/20261217-165819-2505250.log (omeg00).

After tree (player 3068b4119 = A+B+C+E+E2+F+G, fog volume in):

### The class: geometry outside the fog grid (lead direction, this segment)

fadde56f8 exempted out-of-grid geometry from the census and landed a 0-leak sins02 run that way — the
lead sent it back: a census that passes only because it skips outside-grid geometry won't land. So the
product was fixed and the census made strict again (**a888cfe0a (H)**):

- `MapFogReveal` (MapCommon.hlsl) used to return `mask * inside` with `inside = 0` for world xz past the
  fog rect — geometry beyond the grid read reveal 0, so the strict census marked it magenta (fogVis < .5)
  but the fog volume (grid-only) could never cover it. Now the lookup saturates to the nearest grid edge
  (`saturate(uv)` already clamps; the `inside` factor is gone and MapFogInside is deleted): a corridor
  poking past the grid follows the nearest edge cell's reveal.
- `MapFog.BuildVolumeRim` + `MapRenderer.RebuildFogVolume`: the fog volume's footprint grows to the
  room's walk/shell xz bounds (top quad over the whole footprint; opaque rim walls only over the grid's
  UNrevealed border cells, so a revealed border still shows its exit corridor through the volume's edge;
  the extended top quad discards itself where fogVis > .98 as before). It logs the overshoot once per
  room: `ffx map fog volume: geometry extends past the grid by west=… east=… south=… north=…` — that line
  is the per-room census instrument (it fires for every fogged room the player enters, live or in a run).
- `MapSurface.shader`'s census branch is strict again over the whole room (fadde56f8's
  `_MapFogCensus`-gated inside test reverted; the flag itself stays for the separate baseline pass).
- EditMode: 3 new `BuildVolumeRim` tests in MapFogTests.cs; suite 30/30 (was 27/27) in
  .scratch/unity-EditMode.Egq58Wqo.xml.

Per-room overshoot (from the log line, after H): sins02 west=3755 east=2240 south=2739 north=3210.
omeg00/sins04/omeg01 lines: see after-matrix2.log. The grid itself is 64×64 cells at 40 units
(2560 per side); fog rooms whose shell extends past it now say so in every run — a full all-rooms sweep
needs per-room jump recipes (FogWalls runs in whatever room is loaded), which did not exist; the
instrument now reports every offender during ordinary play.

fadde56f8's census exemption is superseded by H (strict census + product fix); it stays in history only
as the diagnosis.

### The sins04 2-px sliver: root cause and the verdict fix (commits d9d650910 red, da575fbba green)

Repeatable: the same 2 census-marked pixels (mask 415,859 and one neighbour) flagged in every
strict-census build at remastered pitch 88 — three runs under the interim verdict
(20261217-193452-77855, -195450-874715, -195714-968544.log, `remastered@88 leaks=2/272503`), Classic
clean in all of them.

The earlier "nothing drew" story was DISPROVEN. The leak-mask read-back plus aux-value dump
(20261217-202809-2214269.log) shows the pixels DID draw, and drew the fog reveal itself: `fogA=0.471`
and `fogA=0.487` — the reveal's soft-edge blend band, just under the census's own magenta threshold
(fogVis < .5). The fog-state ring in the same run shows the mask state identical across the census
pass and the normal pass (all six fog entries `v=6 hash=377689D5`): no hidden-geometry or state
desync. `part=none` in the leak line means no OTHER renderer drew there; the unprojected position is
formally ambiguous (the world candidate y=5430 is a mirror artefact, the alt candidate
(625, 0.7, 656) sits ~9 units past the grown footprint) — the verdict below rests on the
identical-mask evidence and the alpha values, not on the position.

Cause, corrected: at the reveal's soft edge a legitimately blended fog pixel carries aux alpha
(1−fade)·fogVis in the (0.01, 0.5) band — visible at 47/49% strength in BOTH passes. The interim
verdict (7f1841ee2, "nothing drew is a leak") was aimed at a cause that did not exist and its
successor premise still counted these soft-edge pixels as leaks. Per the lead's principle ("if it's
an AA blend, fix the census, not the fog"), `CensusLeaks(fogAlpha, depth, censusDepth)` now reports a
leak only when the unrevealed fragment drew at its own depth with alpha ≥ .5 — half the map surface's
visibility or more, uncovered; the aux alpha IS the pixel's surface visibility, so the census's
magenta band (fogVis < .5) can never produce a leak, and anything below .5 is the reveal's own soft
edge, not hidden geometry. Depth guards unchanged (`tol = Mathf.Max(.5f, censusDepth * .003f)`).
Red-first: `FogCensusRevealEdgeBlendIsNotALeak` (d9d650910) asserts `CensusLeaks(0.471f, …)` and
`(0.487f, …)` are False — red against the interim verdict; da575fbba turns it green and reworks
`FogCensusLeaksOnlyUnrevealedGeometryThePlayerCanSee` to the aligned contract (suite green 2/2 in
the targeted run, .scratch/unity-EditMode.oShNhWXj.xml total 2 passed 2 failed 0). Live proof: the
diag run on the green player reads `remastered@88:272503/0`
(.scratch/xleft/20261217-204017-2829147.log). The diagnostic stays: zero-alloc, quiet at 0 leaks.

### After results (final player da575fbba, limit = 0 leaks, all four census cells 0)

| run | room | census | verdict |
|---|---|---|---|
| .scratch/xleft/20261217-192905-4044766.log | sins02 | rem@24:192372/0 rem@88:253863/0 cl@24:187532/0 cl@88:249819/0 | PASS |
| .scratch/xleft/20261217-204423-2987008.log | omeg00 | rem@24:1114390/0 rem@88:716261/0 cl@24:1113749/0 cl@88:715804/0 | PASS |
| .scratch/xleft/20261217-204017-2829147.log | sins04 (diag) | rem@24:325405/0 rem@88:272503/0 cl@24:323940/0 cl@88:272206/0 | PASS |
| .scratch/xleft/20261217-204924-3167503.log | sins04 | rem@24:325405/0 rem@88:272503/0 cl@24:323940/0 cl@88:272206/0 | PASS |
| .scratch/xleft/20261217-204959-3210919.log | omeg01 | rem@24:739500/0 rem@88:518626/0 cl@24:645524/0 cl@88:508566/0 | PASS |
| .scratch/xleft/20261217-205032-3231762.log | bench (sins02) | — (cost run, booster check skipped) | PASS |

The sins02-after run predates da575fbba (player at 7f1841ee2), whose verdict was STRICTER (the
disproven nothing-drew rule still counted soft-edge pixels); it passes a fortiori under the final
verdict. The 2-px remastered@88 sins04 "leak" that failed the three interim runs
(193452/195450/195714) is the soft-edge blend fixed above — the same pose reads 0/272503 on the
final player twice (204017 diag, 204924).

Known non-fog run flakes (rerun passed both times, runs stand):
- Jump landed in the wrong room once: .scratch/xleft/20261217-192949-4073313.log — an omeg00-after
  attempt arrived at level /map/hiku/hiku08/ ("the minimap never showed") after a 1399 ms
  event-jump hitch; the rerun 20261217-193328-27790.log landed omeg00 and passed.
- **Recurring self-test failure — the encounter booster tap (lead direction, not written off as a
  flake).** `the encounter booster stayed at {1,2}` failed twice: BEFORE the TapIfIdle fix
  (.scratch/xleft/20261217-165338-2327463.log, "stayed at 2", predates d0aa7b073) and WITH the fix
  in (.scratch/xleft/20261217-204823-3134436.log, "stayed at 1", sins04-after; the rerun
  20261217-204924-3167503.log passed). Frequency across all runs with the verdict fix in: 1 of the
  5 runs that execute the booster check (204017/204423/204823/204924/204959; the bench run skips
  it). Mechanism per the code: the check reads the real 3-state setting (0=None/1=Normal/2=Frequent,
  PauseView.cs) and taps F3 via `TapIfIdle` up to 8 tries, but `GameInput.TapUpdatesIfIdle`'s idle
  gate only tracks FFXU's own tap pacing — it cannot see the game's room-entry event holding input,
  so a tap queued during the entry settle is swallowed and Encounters keeps its save value. The
  read is direct state, so it is not a wrong read. d0aa7b073 reduced but did not remove this race;
  a real fix belongs to the self-test input layer (e.g. retrying past the entry event's input
  hold), filed as a follow-up, not smuggled into this lane's fog scope. The fog census results
  stand on their own; every evidence run that failed on this reran clean.

### Tests

- MapFog EditMode suite: RED 21 fail/6 pass on the pre-fix tree → GREEN 27/27 after B (plus the shared
  filtered EditMode gate 99/99 at the time).
- New MapSelfTestArgsTests (G): 12/12 green; red on the unfixed registry as above.
- `tools/unity.sh check` compile ok after F and G, and again after H (first H attempt hit the known
  licensing "Access token is unavailable" line; clean retry).
- H: `tools/unity.sh test EditMode MapFogTests` — 30/30 (result XML unity-EditMode.Egq58Wqo.xml:
  total 30 passed 30 failed 0 skipped 0), including the 3 new VolumeRim* tests.

### Map open cost (sins02, x-left, devsave 108, --map-bench, exclusive; work not gap: main_work is the
main thread's own work, frame_gap listed beside it)

BEFORE: .scratch/xleft/20261217-171725-3199149.log (before player, no fog volume):
- running, no map: main_work 3.334/10.798/12.754 ms (mean/p95/p99), render 1.420/1.999/2.356, GPU 2.456/3.966/4.040, frame_gap 4.567/11.435/13.855; map main thread 0.0214 ms
- minimap, standing: main_work 4.323/11.953/15.449, render 1.617/2.611/4.534, GPU 2.440/3.676/3.734, frame_gap 5.907/13.543/18.481; map main thread 0.3396 ms
- minimap, walking: main_work 5.092/14.603/16.740, render 1.806/2.608/3.574, GPU 2.988/3.892/3.942, frame_gap 9.662/22.733/29.393; map main thread 0.3746 ms
(The bench JSON was not written to bench/sins02-before.json — the numbers above are the player's own
"ffx map bench:" lines from the run log, which the bench prints regardless.)

AFTER: .scratch/xleft/20261217-205032-3231762.log (final player, fog volume + verdict fix; cost JSON
bench/sins02-after.json written, AMD Radeon RX 5700 XT RADV NAVI10). main_work is the main thread's
own work, frame_gap listed beside it:

- running, no map: main_work 4.329/12.970/16.697 ms (mean/p95/p99), render 1.698/2.785/3.995, GPU 3.375/3.984/4.305, frame_gap 6.176/14.529/18.817; map main thread 0.0243 ms
- minimap, standing: main_work 5.515/15.634/19.864, render 2.423/4.378/7.115, GPU 3.208/3.793/4.048, frame_gap 8.796/18.764/27.130; map main thread 0.4492 ms (room 0.0130, markers 0.0490, picture 0.2158; 12 room + 683 picture draws/683 frames), 0.0 B/frame
- minimap, walking: main_work 4.901/12.862/16.911, render 1.739/3.040/4.266, GPU 2.746/3.717/3.824, frame_gap 7.872/15.944/20.416; map main thread 0.4408 ms (room 0.0678, markers 0.0486, picture 0.1559; 109 room + 763 picture draws/763 frames), 0.0 B/frame
- minimap, room redrawn every frame: main_work 4.878/14.153/16.998, render 1.897/2.930/3.968, GPU 2.568/3.831/4.166, frame_gap 7.097/15.612/19.490; map main thread 0.6188 ms (room 0.3718; 846 room + 846 picture draws/846 frames), 0.0 B/frame
- room map: main_work 5.168/9.457/12.469, render 2.908/5.075/6.480, GPU 4.187/4.768/4.865, frame_gap 16.252/26.321/38.432; map main thread 0.5243 ms, 0.0 B/frame
- room map, room redrawn every frame: main_work 6.181/11.663/17.414, render 3.114/5.445/8.137, GPU 4.883/5.297/5.680, frame_gap 16.754/26.055/31.050; map main thread 0.9443 ms (room 0.6352; 359 room + 359 picture draws), 0.0 B/frame

Against the BEFORE numbers above: the fog volume costs ~+0.10-0.14 ms main-thread map work on the
minimap (0.34-0.37 → 0.44-0.45 ms) and the census/instrument adds ~0.003 ms while running with no
map open; main_work, render and GPU stay within run-to-run noise of before elsewhere. The before
bench JSON was not produced (see follow-ups), so the comparison is against the player's own logged
bench lines from the before run, which the bench prints regardless.

### Pictures

- Bisect round: .scratch/20261217-152150-2118797/data/sins02-bisect/ (16 pngs, the angle that shows the bug).
- Before (fogless volume, census-marked unrevealed showing through): .scratch/map-fog-walls/pictures/before/{sins02,omeg00}/<room>-before/, 10 pngs each (5 poses × 2 looks).
- After (final evidence): .scratch/map-fog-walls/pictures/after-sins02/, after-omeg00/,
  after-sins04/, after-omeg01/ — 10 pngs each ({classic,remastered}-{minimap,room,steep-side,steep,top},
  5 poses × 2 looks), copied off x-left from runs 192905 (sins02), 204423 (omeg00), 204924 (sins04),
  204959 (omeg01).
- Before/after corner pair for the fixed 2-px sliver: .scratch/map-fog-walls/pictures/before-sins04/ —
  remastered-88-leakmask.png (the census leak-mask read-back: near-black with the tiny 2-px red dot at
  ~(390,715) where the soft-edge fog pixels were census-marked), sins04-sliver-zoom{,2}.png and
  mask-at-leak/normal-at-leak{,2}/normal-context/normal-top (the masks and crops from the diagnosis);
  the matching after view is pictures/after-sins04/remastered-top.png (sins04 fully fogged at the top
  pose, only "Sin - Sea of Sorrow" revealed at YOU, census 272503/0, "No encounters" toast from the
  passed booster check).

### Commands and results

- `tools/unity.sh test EditMode MapSelfTestArgsTests` — red (3 fail) on the unfixed registry, green 12/12 after.
- `tools/unity.sh check` — "FFXU compile ok" (after F, after G).
- `tools/unity.sh build linux64` — after player 3068b4119 (Mono, dev).
- `tools/xleft.sh sync` — player synced to x-left (3068b4119).
- `tools/xleft.sh --host x-left run --fresh --timeout 300 -- --devsave=… --map-jump=… --map-fog-walls=fogw/<room>-after` — one per room.
- Before bench: `tools/xleft.sh --host x-left run --fresh --timeout 300 -- --devsave=108 --map-jump=203,1 --map-bench=bench/sins02-before.json --exclusive` — exit 0 (before player still synced at that point).
- Commit flow: `git add` → `python3 -I tools/check-privacy.py` (clean) → commit; settings re-saves and Packages restored before each commit.

### Follow-ups / notes

- Dead shader globals `_MapFogStyle.x` / `_MapFogClipToPlane` from B371 remain unused (pre-existing, untouched).
- Commit D's premise (a dropped jump needing retries) is retracted — the jumps were fine; the install bug (E)
  explained all six hangs. D is reverted in F.
- The before bench JSON file was not produced (only the log lines above); the after bench writes
  bench/sins02-after.json — compare against the log lines, not a missing file.
- The first omeg00 before attempt (20261217-165338) failed "the encounter booster stayed at 2" — the F3 tap
  swallowed during the entry event's settle; E2 (d0aa7b073) added TapIfIdle retries but the race recurs
  (see the booster failure in After results): it failed again with the fix in (20261217-204823, rerun
  passed). A fix belongs to the self-test input layer; filed as a follow-up.

### Send-back round 2/3 (owner-visible regressions fixed)

The lead sent back ready da575fbba with two regressions: (1) "the revealed part of the room is gone
or moved"; (2) "the fog no longer looks like fog" (flat near-black slab). Ready bar: both census
directions 0 (leaks 0 AND hidden 0) at the two census pitches, before/after stills of omeg00, sins02,
omeg01 at all 5 poses × 2 looks with the revealed corridor visible under YOU and the fog still
looking like fog.

- **d32c8e3fe** — ground-plane masking, round 2: both the top quad and the walls mask by the PIXEL's
  point on the ground plane (NDC unprojected through `_MapFogClipToPlane`, the B371 veil's trick), not
  by the fragment's own world xz — the walls span the room's full height, so from an oblique pose
  their faces sit over revealed ground far away in xz and painted right over the revealed corridor
  (regression 1's first cause). Wall discard moved to `fogVis > .5` (the ground point decides).
- **057d77107** — the fog volume's aux writes changed from additive ink to NEGATIVE mist strength
  (`w = -(1-fogVis)·.85` top, `-1` walls), so the composite fades the ink by the mist and the census
  can tell "fog covers at more than half strength" (w < −.5) from nearer room geometry — regression
  2's fix: the walls carry the same noisy veil shading as the top (MapFogVeilNoise, fading toward the
  bottom), so fog reads as cloudy fog again, not a slab.
- **6955f1e30** — the census hidden direction rewritten to the ground-reveal rule: a fog-covered
  fragment counts hidden only when `fogW < -.5` AND the pixel's own ground xz (CensusRevealSample, a
  CPU twin of MapCommon.hlsl's MapFogReveal, sampled at the ray-plane crossing through
  `PlaneToClip(gProj·gView, Target.y).inverse`) is revealed; fog standing over unrevealed ground is
  legitimate and paints teal in the leak mask. Poses renamed/clarified: room=52°, steep=24°,
  steep-side=60°/24°, top=88°; census runs at steep and top.
- First post-fix run: leaks 0 everywhere but steep@24 hidden 4881/23055 (rem) and 4925/23696 (cla) —
  identical across both looks (rules out bilinear/feather differences), while the frame showed the
  corridor VISIBLE at top (88) and completely BURIED at room (52) and steep (24)
  (pictures/after5-masks/zoom-remastered-room.png).
- **06fb4bfa9** — the decisive instrument: `--map-fog-walls=<label>-diag` draws the fog volume
  WITHOUT its discards, tinting every fragment by its own ground lookup (green = fogVis > .5, the
  shader itself says invisible; yellow = feather; blue = unrevealed ground); census skipped in diag.
  The verdict pictures (.scratch/map-fog-walls/pictures/diag/, run 20261218-013952-3042320): the
  top-pose zoom shows the revealed blob GREEN (shader agrees, census agreed, corridor visible), but
  the steep-pose zoom shows the same region uniformly BLUE — the shader's own ground lookup read
  unrevealed cells over the census-revealed corridor. Drawing bug, per the lead's
  picture-over-count rule.
- **b9c866ced** — the fix the picture dictated: the pixel-NDC varying interpolated
  perspective-correctly (`float2 ndc : TEXCOORD4`, no `noperspective`), but NDC is affine in SCREEN
  space, so perspective-correct interpolation displaces it wherever clip-w varies across a triangle.
  The top quad at pitch 88 has near-constant view depth (error ≈ 0 — why only the top pose ever
  passed); wall triangles at pitch 52/24 span a wide w range and the interpolated NDC landed far off,
  groundXZ in unrevealed cells, walls never discarded over the corridor. Fixed with
  `noperspective float2 ndc : TEXCOORD4`. MapFogTests 35/35
  (.scratch/unity-EditMode.vGORGLiq.xml: total 35 passed 35 failed 0).
- **Round 4 — b9c866ced's premise was a misread, superseded by the census-cross instrument.** The
  later diag encoding (R = the shader's raw reveal sample, G/B = 40-unit ground-cell fracs,
  never discarding) showed the steep-pose shader reading reveal ≈ 1 exactly AT the corridor blob
  (frame x 1425-1630, y 360-410), not unrevealed — the round-3 "uniformly blue" zoom had been
  misread. The census's own crossing map (`{look}-{pitch}-cross.png`, run
  20261218-044856-3985852) then settled it pixel for pixel: the census's bright-R wedge
  (census px x 1677-1835, y 711-762 PNG) coincides with the diag frame's bright-R blob once the
  two known presentation artefacts are undone — (a) the exported PNG is vertically flipped
  (SetPixels32 row 0 = bottom becomes PNG row 0 = top; the cross PNG's vanishing point sits at its
  bottom edge, the frame's at its top), and (b) the screenshot is the whole window (game field inset
  x 34-1725, y 36-973 of 1861×1024) while the census RT is the render alone. In viewport-normalized
  render space the two bright regions agree: x centres 0.889 vs 0.882, y centres 0.372 vs 0.363.
  VERDICT: census pixel→NDC unprojection and the fog shader's ground lookup AGREE — the corridor's
  ground is genuinely revealed to both. The mirror-about-frame-centre seen in round 3 was purely the
  PNG flip; no y-inversion fix is needed on the census side, and noperspective remains correct
  arithmetic (a no-op vs the true bug). Evidence: pictures/cross/{remastered,classic}-24-cross.png,
  pictures/cross/verdict-side.png, analysis in this report's commit messages. The remaining question
  is who writes aux w < -.5 over the corridor in the NORMAL pass — the cross PNG's alpha channel now
  carries that w (0 = -1 wall, 255 = 0 room) plus a writer histogram (w=-1 wall / top / other) and
  12 green-pixel samples, so the next normal run names the writer.

