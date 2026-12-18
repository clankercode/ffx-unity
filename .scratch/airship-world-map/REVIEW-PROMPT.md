You are the independent reviewer (and fixer) for lane B463a airship-world-map (the tech half of B463) in
/data/projects/ffx-unity-wt/airship-world-map (branch lane/airship-world-map, ready bf63d6d87, report 09b8b3517).
Work only in this worktree. Merge ffxu-dev first if it moved (keep both sides; if `native/` comes in, rebuild and
install the plug-in and check `nm -D` before any player run). B463b (airship-map-design, a separate lane) owns
`Runtime/AirshipMap/Look/`: don't edit those files.

Read first: docs/lanes/RULES.md, the brief docs/lanes/briefs/B463-airship-world-map.md, .scratch/airship-world-map/METHOD.md
and REPORT.md. Diff: `git diff ffxu-dev...HEAD` (46 files, ~6k lines: AirshipMap runtime, destinations table, board
host, list lock-step, NavMap read wiring, Rooms3D under-floor pass, UiOrder layer moves, self-tests, tests).

Lead's picture check (done; x-left stills in .scratch/airship-world-map/live/xleft-clip/): the greybox board reads
Spira's real coastline from map 382 with labels and a route line; hover/selected states show. "Besaid - Ancient Road
#2" (search_2) sits in the open sea; the REPORT says 5/6 search places land on land and the cause is unknown. That is
a class bug if the uv mapping or the land test is wrong near coasts/edges: find the cause, fix the class (every place
checked against land, with a test), not this one place. If the game's own trigger box really is off the coast, prove
it and say so.

Review hard, then fix what you find (commit each fix, red test first where it is code):
1. The list lock-step (steps K-M): it must never tap while a tap is in flight, never act on the answers' read while
   the game's question (layer 29) is up, and end a drive on a stall or move cap only. Can it ever leave a held input,
   pick the wrong destination, or loop? What happens on Esc/back, a room change, a load, or the list closing under it?
2. Ownership of the game's input: when the 3D screen is open, does any game input leak through, and does closing it
   give the game's own list back in a sane state (cursor, layers, music)?
3. Rooms3D under-floor pass and the two UiOrder layer moves: do they change anything outside the airship screen?
   (other rooms, HUD/mod layers order, Classic look). Prove with the existing Rooms3D/UiOrder tests or a census.
4. Cost: +1.7 ms main / +1.1 ms GPU while open (0 when closed?). Check closed cost is truly zero (no per-frame work,
   no allocations while the screen is shut) and look for cheap wins in per-frame label layout (no per-frame string or
   array allocs). Don't do long cost-cutting rounds.
5. Destinations table: 26 list ids, bits and maps from data; the password places still use stand-in uvs (follow-up,
   not a blocker). Check nothing writes game memory beyond the documented taps.
6. Checks: tools/unity.sh check; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` starting from
   `AirshipMap|Airship|NavMap|WorldMap|Rooms3D|FrameClip|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests|StaticTablesGuard`
   (widen it if needed), then tools/unity.sh test EditMode with it. Write the final filter to
   .scratch/airship-world-map/filter.txt. After any code fix: rerun live chain (developer save 108, x-boss hidden) and
   one x-left clip with FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-world-map; sweep `7 15 27` since Rooms3D drawing
   changed. Developer saves only. PIDs 2496191, 1664712 and 3191551 are the owner's players; never touch them.

Rules:
- Never push, never run tools/wt.sh land, never edit the main tree.
- Run players only via tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs ($!, tail --pid).
  Never end your turn to wait.
- Developer saves only; never open ~/.config/unity3d/.
- Nothing of the game goes in git: `git diff --name-only ffxu-dev...HEAD` must hold no picture, frame, clip or dump.
- Before each commit: restore any re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/; git add;
  python3 -I tools/check-privacy.py; commit. No attribution lines.
- Clean both boxes at the end.

Finish with .scratch/airship-world-map/REVIEW.md:
- line 1 `land`, `land with follow-ups` or `do not land`;
- line 2 `reviewed head <sha>`;
- then findings, fixes (with commits), checks with numbers, an "Implementer quality (muse-wonder-full)" section,
  follow-ups, an owner-check paragraph (airship bridge, open destinations: the 3D board shows Spira with labelled
  places; pick one with mouse/keys/pad and the game's own question comes up for that place; Esc gives the game's list
  back), and the paths of any new stills.
Commit it last with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head sha and the
filter you ran. Send that to "ffx-unity", then stop.
