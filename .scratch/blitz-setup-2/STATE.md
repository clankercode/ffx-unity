# B299 blitz-setup-2 STATE
- Step 0 (done): read brief, RULES, kill rules, three owner reports + screenshots.
- Running: nothing.
- Next: locate blitz set-up/mark/bracket UI code; find the selected-colour state source.
- Step 1 (finding): colour cause = MessageView.Layout skips blank extra lines ("{0a:41}" alone before the next row
  mark), so Markup's carried _color stays blue into the next row (Jumal/Jassu). Fix plan: colour at each piece's
  start from the raw text (game's rule: last {0a:xx} before it), tests with synthetic names.
- Alignment hypothesis: pitched blitz windows put body lines by line-height tag (top-anchored baseline) while rows are
  centred in pitch-high boxes; font shrinks with Interface scale (owner 70%), so body lines drift up vs rows and vs the
  game's 2D labels (LF..GL). Checking SetGamePitch / GameVerticalPadding / MenuList.
- Step 2 (uncommitted, in MessageView.Layout + BlitzTests.ARunOfPlacedPlayersEndsItsColourBeforeTheNextRow): every piece
  formatted once in text order (blank extra lines too). Baseline player build (HEAD 777ef8ea1, before the fix) running
  PID 296655 -> .scratch/blitz-setup-2/logs/build-before.log (for before pictures at 100/70/50/150%).
- Alignment model (from owner pics): rows = pitch-high boxes, text centred (scale-independent, ~2 PS2 rows above the
  game's 2D labels); pitched body lines = one label + <line-height> from the box top, so line centre = font ascent
  (scales with Interface scale) -> 4.6 rows above labels at 70%, ~3 rows below at 100% (B180 pic). Plan: centre body
  lines in their pitch bands (font metrics), then band centre to the game's.
- Step 3 (05:5x, uncommitted): colour test passed (42/42 Blitz filter, test1.log); item 3: BlitzCards "Mark:" card
  pinned by bottom-right corner (SetupOrigin/SetupBox/PlaceSetup + test at 16:9/4:3/21:9); item 2: pitched body lines
  centred in pitch bands (MessageView.PitchedLineOffset + Window.CentrePitchedLines, Body/Fill translate) + test.
  Baseline before-100 PASS (shots on /data/shared/ffxu-runs/blitz-setup-2/.scratch/20261214-053106-1449799/...);
  100% measured: names 2.5-3 px above LF..GL labels. live-before PID 1449541 (before-50 still running).
- Next: compile + test (filter Blitz|Subtitle|UiScale|Message), mutation runs, commit, merge ffxu-dev, after-player.
- Step 4 (06:1x): committed 689e13039 (3 fixes + tests; 148/148 filtered; mutations: each fix undone fails its own
  test, .scratch/blitz-setup-2/mut/status.txt). Merged ffxu-dev (82e3828d6, native changed).
- Running: live-after.sh PID 2004492 (install-unity, check+tests, sync x-boss,
  tours 100% + sizes 960x720/1680x720 and 70%) -> runs/status.txt "AFTER DONE"; shots on the box under shots-after-*.
- Next: look at after shots vs before, sweep 7 15 27, clean boxes, REPORT.md.
- Step 5 (06:1x): first after-run used a stale player (xleft.sh sync only copies .build/player; no build). Pictures
  matched before. Rerun: live-after2.sh (unity.sh build linux64 from HEAD, sync x-boss, tours 100%+sizes and 70%,
  shots-after2-*) PID in runs/live-after2.pid -> runs/status.txt "AFTER2 DONE".
- sweep.sh PID in runs/sweep.pid: waits for 'player built', syncs x-left, sweep 7 15 27 -> 'SWEEP DONE'
- Step 6 (06:3x, done): after2 on the rebuilt player: Positions + Set Mark rows on the LF..GL label centres at 100%
  and 70% (old code -3 / -7 px); colours right (placed blue, unplaced white); card bottom-right at 16:9/4:3/21:9
  both looks. Sweep 7 15 27 3/3 exact. Boxes cleaned (x-left + x-boss --all). Merged ffxu-dev (d0d0a4c87):
  compile ok, filtered EditMode 148/148. REPORT.md written (ready d0d0a4c87), pictures in pics/.
- Running: nothing. Next: lead starts the review.
