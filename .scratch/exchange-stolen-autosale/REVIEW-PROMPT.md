You are the independent reviewer (and fixer) for lane B536 exchange-stolen-autosale in
/data/projects/ffx-unity-wt/exchange-stolen-autosale (branch lane/exchange-stolen-autosale, ready a5642fabe, report
8b7ac70ae). Work only in this worktree. Merge ffxu-dev first if it moved, and keep both sides.

Read first: docs/lanes/RULES.md, the brief docs/lanes/briefs/B536-exchange-stolen-autosale.md, and
.scratch/exchange-stolen-autosale/REPORT.md. The owner's reports (text and screenshots only, no saves) are in the
main tree's .scratch/owner-2026-12-18e/reports/2026-12-18_0259_bika03 and 2026-12-18_0302_bika03: read-only
reference. Diff: `git diff ffxu-dev...HEAD` (ExchangeCards.cs, BattleEndView.cs, AutoBattleResultsSkip.cs,
EmptyResultsSkip.cs, GearExchangeSelfTest.cs stage 08, AutoBattleResultsSkipTests, BattleEndGearExchangeTests,
docs/dev-tools.md).

Lead's picture check (shots/, 1280x720 and 2738x1338):
- 01-exchange-hover: right. Equipment held | Equipment won, no Stolen card, no gil/items.
- 08-exchange-with-steals (both sizes): WRONG or mistimed. It shows the "Gear exchange" badge and the "equipment is
  full" banner, but the page is the normal spoils layout: Gil (+0), Items (No items), Equipment won (No equipment),
  no Equipment held list. So the still does not show the exchange with steals that stage 08 claims to test, and
  its "Stolen display=None" pass may be measuring a page with nothing stolen. Settle what stage 08 really reaches
  (battle 17,0,1 on devsave 79: does it win gear and steal?), then make stage 08 reach a real exchange with a
  non-empty Stolen card before the exchange, and check that the gil/items/stolen cards hide and the held list shows.
  If a page can show the exchange badge and banner with the normal layout, that is a product bug: fix it.

Review hard, then fix what you find (commit each fix, red test first where it is code):
1. Do 1: one rule for "cards shown in the exchange" (ExchangeCards), not a Stolen special case. Do Stolen, gil and
   items hide and come back the same way (fade, height, no snap; ResultsSmoothTests rules)? Does the page come back
   correctly when it leaves the exchange (0x1c-0x29 range ends, Done, swap)? B526's layout (stolen-only width,
   three columns with stolen + gear won) must be unchanged outside the exchange.
2. Do 2: the skip passes the exchange only when equipment is full AND every won piece is marked for sale. Check the
   mark lookup (own mark, auto-mark + remembered, WonGearMark / GearIdentity fingerprints): can a piece read as "for
   sale" when it is not (stale marks table, fingerprint clash, a won piece the marks table has never seen)? No marks
   or unreadable marks must stop at the exchange. The Select at 0x1c with nothing picked: is that the game's own way
   out of the exchange (won pieces left behind, nothing swapped, nothing lost from held gear)? Paced once, never
   repeated each update? Without auto battle (skip row off) nothing changes. One log line names the pieces left.
3. Do 2 was not run live. Make a live check if it can be done with developer saves: a self-test stage (or flag)
   that fills gear, marks the won piece(s) for sale, runs auto battle's results skip, and asserts the exchange was
   skipped with held gear unchanged; plus the negative leg (one won piece unmarked → results stop at the exchange).
   If a live run truly cannot be built cheaply, say why in REVIEW.md.
4. Cost: no per-frame allocations (the lane fixed one with a cached delegate + int fade key; check it holds).
5. Tests: do the new tests fail on the old code and pin the rule (all for sale / one not / none marked / marks
   unreadable; Stolen hidden in the exchange and back after)? The 16:9 openWhole panel-frame failure the lane calls
   a pre-existing flake: rerun it alone on ffxu-dev's code and say whether it is pre-existing.
6. Checks: tools/unity.sh check; `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"` starting from
   .scratch/exchange-stolen-autosale/filter.txt plus `|StaticTablesGuard|ResultsSmooth` (widen it if it misses a
   changed test class), then tools/unity.sh test EditMode with it. Write the final filter back to filter.txt. After
   any code fix: hidden x-boss runs of the gear-exchange self-test as the REPORT describes
   (FFXU_XLEFT_DIR=/data/shared/ffxu-runs/exchange-stolen-autosale, developer saves only), plus new stage-08 stills
   at 1280x720 Remastered and Classic. PID 2496191 / 1664712 are the owner's players; never touch them.

Rules:
- Never push, never run tools/wt.sh land, never edit the main tree.
- Run players only via tools/xleft.sh. Never use pgrep -f, pkill -f or killall; wait on exact PIDs. Never end your
  turn to wait.
- Developer saves only; never open ~/.config/unity3d/; never load or copy an owner save.
- Before each commit: restore any re-saved Settings/*.asset, ProjectSettings/*.asset and Packages/; git add;
  python3 -I tools/check-privacy.py; commit. No attribution lines.
- Clean the boxes at the end.

Finish with .scratch/exchange-stolen-autosale/REVIEW.md:
- line 1 `land`, `land with follow-ups` or `do not land`;
- line 2 `reviewed head <sha>`;
- then findings, fixes (with commits), checks with numbers, an "Implementer quality (muse-ember-1.1 trial)" section
  (what the lane did well and badly), follow-ups, an owner-check paragraph (what the owner should try in the
  build: the exchange with steals in bika03, and an auto battle with all won gear marked for sale), and the paths
  of the new stage-08 stills for the lead to look at.
Commit it last with `git add -f`. Your final answer is the hand-off: the first line of REVIEW.md, the head sha, the
filter you ran and the stills' paths. Then stop.
