# B548 progress notes (for stall checks)

- 19:2x r8 (61a9dadf5): masks still crack maca00's far ridge (magenta ridge band 16.7% vs lake 50.1%). Census: the
  ridge's mat 6 (GroundIce, 1136 tris) sits a median 3.4 m above the walk floor, 21 m out.
- 19:4x r9 rule (all rooms): full cracks to 0.5 m above the floor, none from 2 m; tilt within ~28° near the floor,
  ~10° from 30 m out. `--flora-lake=place` view added. rb.sh r9 (PID 1744299): build, round, masks, place.
- Next: tools/r9check.sh r9 (masks sheet + ridge/lake band shares), look at r9 rounds, commit the rule, then
  g1.sh r9 (new/subtle/strong/cur at 1920x1080, wind clip, exclusive cost), gallery.py, census with masks, sweep,
  tests, REPORT, Opus review.
- 20:0x lead: before g1.sh, (1) masks census of every lake room, before/after crack share in the REPORT (a lake losing
  cracks = regression), (2) one shore crop at 3x showing the 30 m tilt rule keeps sloped shore ice. Queued as
  tools/after-r9.sh (PID 1988037, waits on rb r9 PID 1744299): census r9m + census_masks + shore.py r7m r9m.
- 20:2x checks for the lead done (fixed hue classifier; the blue-only one counted the sky): census-r9-cracks.md, no
  lake loses cracks; 3x shore crop sheets/shore-owner-r9.jpg. Rule committed 28543cd12, ffxu-dev merged f905af7ad.
  check + EditMode filter 277/277 on f905af7ad. g1.sh r9 (PID 2605097) running: rounds, clip, cost.
- 20:4x sweep 7 15 27 on the r9 player: 3/3 PASS, exact map/update, worst mean 9.26/255. Opus-high review started
  (background agent, REVIEW-PROMPT.md). g1 at r9-cur; clip + cost next.
- 20:5x g1 r9 done: cost maca00 GPU 2.11 → 4.31 ms (+2.16), main +0.43; maca02 GPU +2.49, main +0.48 (GPU-bound
  frames; main = waiting). Old crystal look +0.24-0.31 GPU. Split by piece (ice/wind/snow) running
  (tools/cost-split.sh, PID 3131539); cost data sent to the Opus reviewer.
- 21:4x Opus review done: land with follow-ups, 1 fix 59fa6ff82 (premultiplied sheets take the lake on their straight
  colour) + test; REVIEW.md committed. ffxu-dev merged 02616e883. tests.sh on the merged tree (PID 317399), then
  tools/after-review.sh (PID 350496): build r10, round r10-new at 1920x1080, frame_diff vs r9-new. Then REPORT, clean
  boxes, final commit, tell the lead.
