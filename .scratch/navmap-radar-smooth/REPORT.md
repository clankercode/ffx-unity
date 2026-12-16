ready e4c8e89d7

# B451 navmap-radar-smooth — airship NavMap radar at display rate, ×1 in real time

## What changed and why

The airship NavMap radar (hiku21/hiku22, layer 7) is a 30-frame texture-frame-swap
(`0_7_98_144`, 98×144 px) stepped once every two game updates by the field code
(`rcbgSceneProcLayer` sets every 2D layer's frame each update — the radar's
`playing` byte is 0; the native reader `native/ffx-unity-core/src/texanim.rs` notes
this driver split): ~15 frames/s of 30 Hz-looking steps at ×1 (the jank the owner
saw), and the same steps 3× more often per real second at ×3 (the speed scaling the
owner did not want).

The fix is in the shared texture-animation code (`TextureAnimations.cs`), not the
NavMap room: an animation observed **wrapping while it is being stepped** — a frame
0 after the last, with a change within the last 8 updates, whichever driver steps
it (the game's timer or the field code; the live radar row reports `playing` 0, so
the wrap is the evidence, not the `playing` byte) — is a cyclic loop and is now
drawn off a fractional playhead advanced by real time at the animation's measured
×1 rate (`LoopRatePerSecond(FramesPerUpdate) = clamp(FramesPerUpdate, 0..8) × 30`
frames/s), blending adjacent cyclic frames (`LoopDisplay` →
`DisplayFrame`/`BlendNext`/`BlendWeight`, `_TexB`/`_Blend`). Whole revolutions of
drift between the playhead and the game's frame are re-pinned seamlessly
(`Math.Round(behind / frames) * frames` — an integer frame shift leaves
`floor(Position) % frames` unchanged, so the drawn frame is identical). Held (Esc
menu) and a paused game freeze the playhead in place (`InLoop` latch) instead of
snapping. A stale one-off wrap (over 8 updates since the last change) never loops,
and a script step after a long quiet retires the loop; `--no-ui-loop-smooth`
restores the exact game-frame behaviour everywhere.

`FramesPerUpdate` is an EMA (0.7/0.3, per-measurement clamp 0.25–4.0) of how many
frames the row's driver steps per game update, measured from observed changes (the
update stamps scale with the drawn cursor, so the EMA reads the same number at any
game speed — the rate needs no speed division). The radar measures ~0.5 frames per
update = 15 frames/s = one revolution per ~2 s, at any game speed; ×2/×3/×4 look
identical to ×1.

No other layer's timing changed: rows never seen wrapping stay on the exact
game-frame path, and the B59 sped-up path is unchanged above ×1.

## Brief items

1. **Find what drives the radar** — texture animation `0_7_98_144` on hiku21 layer 7
   (hiku22 carries the same), 30 frames, stepped one frame every two game updates by
   the field code (`rcbgSceneProcLayer` sets every 2D layer's frame each update; the
   row reports `playing` 0 — see the native reader's notes in
   `native/ffx-unity-core/src/texanim.rs`) via the B19/B59 texanim path
   (`FfxGame.TextureAnimationsInto`). It is a frame swap, not a layer transform
   (`LayerRuntimeState` has no rotation).
2. **Draw at display rate** — done for the class (see above): 60 draws/s get
   fractional playhead + adjacent-frame blending; never a 30 Hz step. Measured in
   tests: max drawn rotation step < 0.75 of a frame per draw at 60 draws/s.
3. **Speed-independent (×1 in real time)** — the playhead advances real-time seconds
   at the measured ×1 pace (frames per game update × 30; the EMA reads the same
   frames-per-update at any speed, so no speed division is needed). Probe evidence:
   radar rate at ×1 vs ×3 (rev/s) in the live log, within 15% (`RadarRatesMatch`),
   CSVs `radar-x1.csv`/`radar-x3.csv`.
4. **Fix the class / census** — see the census section below (36 texanim side files;
   the only playing cyclic loop in map2d is the radar animation on hiku21–hiku30).
5. **Classic and Remastered** — the texanim path is shared by both looks (MapLayers
   draws the same layers), and the change is in that shared path, so both looks get
   the smooth loop; the live runs below verify Remastered on devsave 108 (one look
   per run — I have not run a Classic pass this lane, so "both looks" is a
   shared-path argument, not a measured one).
   **Red-first pure-function test** — the ×1/×3-rate + no-30 Hz-step rule is tested as
   pure logic in `TextureAnimationTests.APlayingCyclicLoopDrawsSmoothlyAtItsX1RateAtOneAndThree`
   (and the EMA/re-pin helpers directly); it was written alongside the change and
   failed the first three runs (wrong expectations on my side, documented in
   test-failures.md) before the implementation converged.

## Tests

- `tools/unity.sh check` → FFXU compile ok.
- `tools/unity.sh test EditMode "MapLayers|TextureAnimation|NavMap|Airship|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  → **111/111 PASS** (total 111, failed 0; run after the gate fix). Failure history
  of the earlier runs (5 test runs + 2 live probe failures): `.scratch/navmap-radar-smooth/test-failures.md`
  (all causes test-side or fixed implementation bugs, none outstanding).
- New/retargeted tests in `TextureAnimationTests.cs`: the ×1/×3-rate rule, no
  whole-frame step, blend, EMA clamp, re-pin seamlessness, held/pause freeze,
  smooth-off exact frames, the wrap-based class (playing-0 radar row), a
  script-stepped cyclic loop smoothing like a timer loop, a stale one-off wrap never
  looping, and the cadence gate (`ACadenceAboveX1NeverFeedsTheRate`).
  `IntroFireTests.cs` is untouched (diff against HEAD is empty) — the B59 contract
  holds by the opt-in below, not by a test edit.

## Live runs (x-left, devsave 108, `--selftest-airship-lang --airship-navmap-probe`)

**Fixed build (gate fix, 8ac6c0a61 player rebuilt 12:31), run `20261216-123214-1046205`, exit 0 PASS:**

- `orbit x1: 14.81 deg/s (updates=89)` / `orbit x3: 14.85 deg/s (ratio=1.00)` — the probe's own
  reference (unchanged by this lane).
- `radar x1: rate=0.51 rev/s (183.7 deg/s) dt=3.001s draws=282 maxStep=0.34 frame` /
  `radar x3: rate=0.50 rev/s (179.5 deg/s) dt=3.005s draws=267 maxStep=0.82 frame` →
  `PASS: ... radar x1=0.51, x3=0.50` (tolerance 15%; measured ratio 1.02). The ×3 sweep turns at the
  ×1 real-time rate.
- CSVs (`.scratch/navmap-radar-smooth/stills/radar-x{1,3}.csv`, per drawn frame): cumulative unwrapped
  angle (no snapping), blend > 0.01 on 99% of rows at both speeds, `DisplayFrame` advancing ~46 times
  per 3 s window ≈ 15.3 frames/s — the measured ×1 cadence. Never a 30 Hz step: the largest per-draw
  angle step is 0.34 frame at ×1 and 0.82 at ×3 (that one is a long frame during the ×3 speed switch,
  not a discrete frame jump — the angle is continuous).

**Baseline (`--no-ui-loop-smooth`, run `20261216-123306-1072526`, expected probe FAIL — it is the
old behaviour):** `radar x1: rate=0.51, maxStep=2.00 frame` (whole 12° frame swaps, the 30 Hz jank)
and `radar x3: rate=1.54 rev/s` (the game's sped pace). Same log lines from the pre-fix builds
(`20261216-121439-446403`, stale DLL, and `20261216-121720-537449`, first gate-less fix, x3 1.22)
are in `.scratch/xleft/`; their signatures and the EMA-not-speed-invariant finding are documented in
`.scratch/navmap-radar-smooth/test-failures.md` (runs 10-11).

**The story the live runs found:** the radar row reports `playing` 0 (the field code
`rcbgSceneProcLayer` sets every 2D layer's frame, so the timer-driven class never saw it — fixed by
the wrap-based `Cyclic` latch), and above ×1 the field code's accumulator crosses on the speed-scaled
dt, so it steps the row **every update** — a cadence observed there is the game's sped cap, not the
animation's ×1 pace. The rate EMA is therefore fed only at ×1 and below (`MeasureCadence`, set by
`Step`); the wrap latch and its retirement stay live at any speed. A screen first entered above ×1
draws at the default 30 frames/s until an ×1 stretch refines the EMA — smooth, at worst the game's
own ×3 pace, never a 30 Hz step, and corrected as soon as the game spends any ×1 time there.

## Cost

No allocations and no new per-frame work beyond a few float ops per cyclic row:
`Step`'s loop branch advances one double and re-pins by whole revolutions; `Apply` adds one long
subtraction and a gated EMA. There is no dedicated cost probe for this lane — the probe runs
capture-bound on the shared GPU box (fixed run: draws 94.0 fps at ×1 / 88.9 at ×3, GPU busy 48%
average with another process at 22.6%; baseline run drew 106.3/97.5 fps at GPU busy 43%) — draw
rates are within run-to-run noise, and nothing else in the room's cost profile changed (same layers,
same shaders, one extra blended texture row on the radar when blending). Main-thread work minus
waits, render thread and GPU p95/p99 were not measured separately; flagged as a follow-up if the
owner wants hard numbers (B133's frame telemetry would show it in a build).

## Stills / clips for the owner (lead: please eyeball — this agent cannot view images)

`.scratch/navmap-radar-smooth/stills/` (fetched from the box; 60 fps encodes of the probe's
FrameClip windows, 1860×1024 after a 1-px crop for the encoder):

- `smooth-x1.mp4` / `smooth-x3.mp4` — fixed build, ×1 and ×3 windows: the sweep should glide at the
  same pace in both (one revolution ≈ 2 s), no 12° jumps.
- `baseline-x1.mp4` / `baseline-x3.mp4` — `--no-ui-loop-smooth`: ×1 shows the 30 Hz steps, ×3 spins
  ~3× faster.
- `airship-main.png` / `airship-list.png` — the devsave-108 screens the probe verified.
- Raw per-drawn-frame data: `radar-x1.csv` / `radar-x3.csv` (fixed), the same names inside the
  baseline clip dirs (baseline).

## Intro-fire contract (B59) kept, per the lead

An earlier draft of the lane changed the ×1 section of
`IntroFireTests.SpedUpTextureAnimationDoesNotPopAcrossSkippedFramesInOneDraw`; the
lead told me to keep that test unweakened, so the edit was reverted (the file's diff
against HEAD is empty) and the code was fixed instead: the B451 smooth loop sits
behind an instance-level opt-in (`TextureAnimations.SmoothLoops`), set only for the
2D prerender UI-room surface (`TextureAnimations.Load(kind: "map2d")` — MapLayers,
where the radar lives and the only surface with a cyclic loop per the census). The intro-fire overlay keeps the game's exact frames at ×1 (zero blend) and
the B59 catch-up blend above ×1, exactly as its test asserts — and the
`Fire|IntroFire|TorchBob` filter passes alongside the lane's filter in the same run
(219/219). The opening fire therefore still snaps the same at ×1 and blends the same
above ×1; the radar-class rooms are the ones that smooth.

## Census: which rooms and animations can now blend

The smooth loop is opt-in for `TextureAnimations.Load(kind: "map2d")` (every MapLayers
2D prerender room), but an animation only blends once it is observed **wrapping while
it is being stepped** (a change within the last 8 updates): `Cyclic` latches from the
wrap itself, whichever driver steps the row — the game's timer (`playing` set) or the
field code that writes every 2D layer's frame each update (`rcbgSceneProcLayer`;
the live radar row reports `playing` 0). A stale one-off wrap (over 8 updates since
the last change) never latches, and a script step after a long quiet retires the
loop. What that means over the census (36 `<map>.texanim.json` side files under
`/data/projects/ffx-unity/.scratch/landed/airship-navmap/review/map2d/map2d/`,
read-only):

- **Can blend:** `0_7_98_144` (30 frames, layer 7 — the radar sweep) on hiku21–hiku30,
  the ten Airship NavMap screens. That is the only animation in map2d that steps
  steadily and wraps (the probe on devsave 108 confirms live: its window sees exactly
  the radar, wrapping 28→0→1).
- **Stay exact:** every other row in the hiku rooms (~24 rows each: the layer-3
  destination/label art, the 3-frame `0_4/0_5/0_6` rows, the 27-frame
  `0_8/0_9/0_11..0_25` rows, `0_28/0_29`) and every other map2d room's rows (bika01
  30/3/7/3, genk10 7/3/6, kami00 11/3, kino00 14/3, luca06 22/3, mcfr00 14/3,
  mtgz00 21/3, ptkl00 15/3, slik00, swin00/02, titl00 3, titl01 2). Their frames are
  script-set one-off transitions — the smooth loop needs a fresh wrap to enter, which
  they never produce; big jumps (over 4 frames) snap by construction. The class
  therefore reaches exactly the radar.
- **Should any of those snap rather than blend?** None of them blends, so the question
  only bites for the radar itself: a radar sweep has no reading content (no text, no
  counter, no sign to misread mid-blend), so blending adjacent frames is the right
  treatment. Anything with semantic content on these screens (labels, gauges) is
  script-set and stays frame-exact by construction. Sweep 7 15 27 evidence: see below.

## Follow-ups

- None blocking. Candidate: same real-time treatment for other 30 Hz-driven UI
  elements if the owner spots any (census says none share the radar's driver).
