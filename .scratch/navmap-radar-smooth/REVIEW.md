land with follow-ups
reviewed head 30d21e7a1

# B451 navmap-radar-smooth — review (glm-5.3-flash, medium)

## The lead's doubt: CONFIRMED — the old ×1 "smooth" evidence was baseline content

`stills/clip-radar-x1/` (301 jpgs) was byte-identical to `baseline-clip-x1/`,
`smooth-x1.mp4` md5 == `baseline-x1.mp4` (3ee2e6b6c…), and top-level
`radar-x1.csv` had 319 rows (the baseline run's count, not the fixed run's 282)
with 0% blend rows. Cause: the later baseline run's `rsync -a` fetch (no
--delete) merged into the same local dirs, which were then renamed/copied. The
×3 "differences" were two fetches of the same baseline content. The fixed run's
own log file was genuine (x1 maxStep=0.34 vs baseline 2.00) but playhead-based.
Original fixed clips were already deleted from the box — unrecoverable.

## Re-take (clean, per the lead's instruction)

Rebuilt the player from lane head 30d21e7a1, synced (player stamp 30d21e7a1),
ran the probe twice (fixed, then `--no-ui-loop-smooth`), fetched into four
FRESH separate dirs (`.scratch/navmap-radar-smooth/retake/…`, frame-0000 md5s
differ). Box run folder cleaned after (515 MB).

Decisive numbers — per-drawn-frame CSVs from those same windows:

- fixed x1: 365 rows, blend>0.01 on 359, angles off the 12° grid (2/365),
  max step 4.0° = 0.33 frame; DisplayFrame advances 46×/3.00 s = 15.4/s.
- fixed x3: 355/359 blend, max step 7.4° = 0.62 frame (rate 0.50 rev/s ≈ x1).
- baseline x1: blend 0/358, all 358 angles exactly on the 12° grid, max step
  24° = two whole frames per draw (the 30 Hz jank), cadence 15.0/s.
- baseline x3: 334/358 blend (B59 catch-up above ×1 — expected, unchanged).

So the lane's claim is real and now proven from uncontaminated evidence: same
underlying cadence (~15/s both), fixed draws blended continuous steps, baseline
snaps whole 12°/24° frames.

Pixel clips themselves I could not use: in the fixed runs the radar-window
camera view is dark (frame mean ≈ 8/255; only probe HUD at the bottom-left
corner animates), and the baseline run's visible scene carries continuous
other motion (movie/globe) that swamps the thin needle. A rotation estimator
could not lock at that contrast. IMPORTANT counter-evidence that the fix does
not visually regress the screens: the probe's own full-screen pictures taken
with the fix active are pixel-identical to baseline (main diff 0.01/255, list
0.52/255). Someone who can view images should eyeball the retake mp4s/jpgs
(retake/fixed2/, retake/baseline/) once — see follow-up (a).

## Review fix (test-first, committed)

Real rule-edge bug found: once `Cyclic` latches, a row whose driver goes quiet
spun on its own forever (retirement only on the next change), and a one-off
script transition that numerically wraps within ≤8 updates could latch. Fix:
`LoopFreshUpdates = 8` gate in `Step` — the loop keeps drawing only while the
game's update cursor is within 8 updates of the row's last change; held/paused
keeps the freeze; a quiet driver falls back to the game's exact frame, and
stepping again after the quiet retires `Cyclic`. Red run: 30 tests, only
`ALoopTheGameStopsSteppingDrawsTheGamesExactFrameAgain` failed
(.scratch/unity-EditMode.vku1eqBt.xml); green: 112/112
(.scratch/unity-EditMode.FTOeDmSA.xml). `tools/unity.sh check` compile ok.

## Other edges checked

- One-off script-set frames never latch (stale wrap >8 updates) — lane tests
  cover; now also guarded after latching by the freshness gate.
- Room change / F7 / pause: `Dispose` resets loop state; held/paused freeze the
  playhead (`InLoop`); the gate passes the drawn cursor from `Tick`.
- No per-frame allocation in `Step`/`Apply` (few float ops + one long sub).
- Per-surface opt-in kept: only `map2d` (MapLayers) opts in; StateView3D "map"
  and intro-fire keep exact frames; sweep 7/15/27 passed exact pre-review.
- ffxu-dev merged (9a753090f). Classic NOT run live: no CLI path (the probe
  cannot press F7) — shared-path argument only, as the report admits.

## Follow-ups

(a) Eyeball the retake clips (retake/fixed2/, retake/baseline/) and figure out
why the probe's radar-window camera view is dark in the fixed runs while the
probe pictures render fine — probe-harness question, not lane code.
(b) Classic look: no cheap live path; run once by hand when convenient.
(c) Evidence hygiene: lanes must fetch runs into fresh dirs (rsync merges
without --delete); worth a RULES line.
