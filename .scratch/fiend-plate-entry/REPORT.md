ready 024a825dc

Lane B533 fiend-plate-entry: a followed HUD plate (boss-bars fiend plate) must not be
drawn until its battler has a valid screen point, and the first valid point must snap
(no plate starts at the top of the screen).

## What changed
- Probe + failing tests (a8c3a5691): FiendPlateEntrySelfTest (--selftest-fiend-plate-entry)
  numeric live check; FiendPlateEntryTests (HudFollowLayout seam).
- Fix (c68222f9e): body-envelope divergence snap in OverheadAnchorSmoother.StepWorld
  (settled head >2 heights from held offset restarts on the raw head instead of crawling
  back at the 0.3h/s drift cap); finite/depth validity filter in HudFollowLayout.Place.
- Off-screen gate (e3ff15452): a head off-screen (above/below/beside the layer) counts as
  no valid point for every follow group — nothing drawn, snap on first entry. Filter runs
  before the sort so a bad depth cannot poison ordering.
- Merges with ffxu-dev (4944812a4 dev-tools conflict kept both sides; 024a825dc clean).

## Checks (exact)
- tools/unity.sh check -> PASS (FFXU compile ok, exit=0) [.scratch/fiend-plate-entry/check2.log, check3.log, check5.log]
- EditMode fail-first (red1.log): 2790 total, 2755 pass, exactly 2 fail = the new tests
  (NaN head places plate; no-point frames place plate). AValidHeadNearTheTopStillPlaces passes.
- EditMode after fix, narrow filter validated with check-test-filter.py: narrow3 88/88,
  narrow4 (post-merge) 88/88, 0 failed (narrow3-results.xml, narrow4-results.xml). Broad 2760/2791 supplementary.
- Live numeric (x-boss hidden, devsave 58, canvas 1600x900, gap 6.7px):
  BEFORE 40,0,1 Ice Flan: headY 275.0 (f173) -> -170.4 (f330, plate pinned top inset 6.7)
  -> settles 409.6 (~f600); enriched run pins it: rawY~390-445 sane from f146 while published
  headY=-76..-115 (spawn-pose envelope drift). AFTER2: all 9 fiends across 40,0,0 / 43,0,1 /
  40,0,1 first-drawn with plateBottom exactly 6.7px above headY, nothing drawn while off-screen
  (Evil Eye first drawn f266 plateY=175.4 headY=203.8, was plateY=6.7 headY=-95.0; 43,0,1 Flan
  first drawn f199 plateY=226.7 headY=255.0, was plateY=6.7 headY=-277.5). PASS on all 3 battles.
  Traces: after2-40-0-0.txt, after2-40-0-1.txt, after2-43-0-1.txt; stills in shots/after2-*/.

## Known not working / not verified
- On 40,0,1 the Flan plate tracks the raw head's own emergence swing through the shatter
  (head inside the layer, plateY dips toward the inset for ~4 spawn frames) — faithful
  tracking of an on-screen head, not an off-screen clamp.
- Plates still draw during the battle-entry shatter, as before.

## Follow-ups
- None blocking. Reviewer may judge whether spawn-frame in-layer swing needs gating.

Lua exposure: none — host-side fix only; no new mod API.

.scratch leftovers (uncommitted, for lead): notes.md, find-battles.py, owner-report.md,
owner-snapshot.txt, traces before*/after*/after2-*.txt, logs check*/build*/red1/green1/
narrow*/sync*/after*/before*, narrow*-results.xml, shots/ (after* and after2-* stills),
shots-before/, shots-before-enriched/
