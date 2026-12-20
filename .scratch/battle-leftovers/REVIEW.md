land with follow-ups
reviewed head fe6d36470

Short re-review (glm54 high) of lane B576's fix commits: 102ba3630 (the fix), cd5155a94 (merge of ffxu-dev) and
3cc9a8ed9 (REPORT). The native fix is unchanged since the Opus review and stays sound. Its three self-test findings
are fixed as described, but two of the three rules were right for the Sisters and Ifrit only. Both are made general
here, one commit each, and all three now have a test that fails without them.

## Findings 1-3

1. "Away at once" counts aeon bodies only. 102ba3630 keeps kind-3 actors with ids 0x3001-0x3012. Right for the
   Sisters (their pieces are 0x301a-c) but not the class: that range also holds s005 and s012 (no such models) and
   s013-s018, other summon models that are kind 3 like the Sisters' pieces. Another summon's pieces at the origin
   would fail a good build the same way. Its test (`OnlyAeonBodiesCountNotSummonProps`) is id arithmetic and never
   builds a snapshot, so it passed without the fix.
   Fix 7cb63eddb: `SummonPlaces.IsAeonId` is the ten body models, 0x3001-0x3004 and 0x3006-0x300b (the list
   `AeonModelCache` and the aeons page use, AeonModelCache.cs:42 and AeonsPageTests.cs:934). Test
   `APropAtTheOriginIsNotAwayABodyIs`: pieces at the origin (0x301a, 0x301b, s013) are not away, one body at the
   origin is, a hidden body does not count. It fails on the pre-fix `AeonPlaces`.
2. `gone` means no aeon body drawn for 60 updates in a row. Right in general: any drawn body restarts the count,
   so the Sisters' staggered hides and a one-update hide are not an exit. It was inline arithmetic in
   PoseSelfTest, with no test.
   Fix 9fafb58e1: the rule is `SummonPlaces.Gone` (and `SummonPlaces.AnyAeonDrawn`). Tests
   `GoneNeedsSixtyUpdatesWithNoBodyDrawn` and `AnyAeonDrawnNeedsABodyNotAProp`: not gone on the 59th update, gone
   on the 60th, a show or a drawn body starts the count again, one hidden Sister with another drawn is not
   "none drawn", a drawn piece is not a body.
3. `--pose-summon-aeon=N` checks that battler 8+N is on the field instead of trusting the Down count. Better than
   the count, but not right in general: the summon list shows only the aeons a save owns, so row N is battler 8+N
   only on a save with every aeon before it. On any other save it fails a good build, or accepts another aeon. No
   test.
   Fix e04cdcc00: the self-test reads the confirmed row's own id at the confirm tap and takes its battlers
   (`SummonPlaces.BattlersOf`: 8-14 as before; the Sisters' row 0x30ff is 15-17). 8+N only when no row id was
   seen. Test `TheListRowDecidesTheBattlers`. On a save with every aeon (devsave 109) this is the lane's check.

No assertion weakened: tests were only added. The lane's ids are still where it put them (its three bodies in the
ten, its two pieces out) and its three `IsAeon` lines are unchanged. `SummonPlaces.FirstAeonId` and `LastAeonId`
are gone; nothing else used them.

## Merge cd5155a94

`git show --remerge-diff cd5155a94` is empty, and `git merge-tree --write-tree cd5155a94^1 cd5155a94^2` gives
cd5155a94's own tree (390208a7): a clean auto-merge of ffxu-dev at 4ec9852db, nothing of it lost. ffxu-dev moved
since (39f6ecf8b): merged here as 44534d908, clean as well. After it `git diff --name-only ffxu-dev HEAD` lists
only the lane's own files.

## Findings 4-8

- 4, wrap at read time in `MsBtlGetPos`: still a follow-up (the REPORT's next-lane note), unchanged.
- 5, shared places and `actor_at`: now said on `remap` (8ba15a61d). On Keeper (stage 68) places 0, 1 and 2 are one
  spot: the three Sisters and Ifrit all stand at (1206, -1142) in the round 10 logs, so the REPORT's "the Sisters
  keep separate places" does not show on that stage.
- 6, the docs' "Yuna back within 40": the lane's fix already says `win` and a battle that ends check only the 400.
- 7, tests arithmetic only: SummonPlacesTests now has the four rule tests above, 10 in all.
- 8, REPORT placeholders: none left. `grep -n -E 'SHA|RESULT|WAITNOTE' .scratch/battle-leftovers/REPORT.md`
  prints nothing.

## Evidence: round 10 on x-left at cd5155a94

The logs exist (`.scratch/xleft/`) and say what the REPORT says.
- `20261221-000258-3356432.log`, Sisters, dismiss, fix on: PASS, "Yuna back 0 from her start (limit 40), at most
  65 away (limit 400); 25 report(s)"; "aeon battler 15 on the field (15 16 17)"; s009, s010 and s011 at
  (1206, -1142), 32 from the party; "the aeon left at update 1038 after 4 press(es)". It also loads the Sisters'
  pieces (`chr/sum/s026`, `s027`), which the new rule leaves out of the place check.
- `20261221-000258-3356433.log`, Sisters, dismiss, `--no-aeon-place`: FAIL as wanted, "an aeon stands away from
  the party: s010#15 at (0, 0) 1636 from the party".
- `20261221-000358-3389018.log` and `-3389020.log`, Sisters, fight and win: PASS, "the battle ended; Yuna at
  most 65 from her start (limit 400)".
- `20261221-000555-3502885.log` and `-3502886.log`, Ifrit, fight and dismiss: PASS, "Yuna back 0 from her
  start (limit 40), at most 56 away (limit 400)", 22 and 16 reports; battler 9, s002 at (1206, -1142).

Each fixed run logs "ffxu aeon-place: group 0 has 7 aeon spot(s); aeon places past it moved in: 0xf 7->0, 0x10
8->1, 0x11 9->2". `build-4.log` says "FFXU build linux64: Succeeded (0 errors)", `check-10.log` "FFXU compile
ok", and `unity-EditMode.lLHO0oCP.xml` is 162 run, 162 passed, 0 failed, 0 skipped.

## Fixes made here, one commit each

- 7cb63eddb the ten aeon bodies, not an id range (finding 1, with its test)
- 9fafb58e1 the gone rule in `SummonPlaces.Gone` (finding 2, with two tests)
- e04cdcc00 the summon list's confirmed row decides the battlers (finding 3, with its test)
- 10cea8c2a dev-tools.md: the summon check says what the code checks
- 8ba15a61d aeon_place.rs: which aeons now share a place (finding 5)
- 44534d908 merge ffxu-dev at 39f6ecf8b
- fe6d36470 REPORT: the self-test lines match the code, the re-review line

## Checks (x-left only; nothing ran on x-boss), code at 44534d908

- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`: OK, it selects every changed test class.
- `FFXU_UNITY_HOST=x-left tools/unity.sh check`: "FFXU compile ok".
- `FFXU_UNITY_HOST=x-left tools/unity.sh test EditMode "<filter>"`: total 166, passed 166, failed 0, skipped 0
  (`.scratch/unity-EditMode.oJU7SAxQ.xml`); SummonPlacesTests 10 of 10. The lane's 162 plus the four new tests.
- Filter: `Summon|Aeon|Magus|BattleModel|Reflection|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`,
  the lane's. It selects SummonPlacesTests, the only test class touched.
- The log is `.scratch/battle-leftovers/review-checks.log`. The check step waited 22 minutes behind another lane's
  build on x-left (moonflow-flora).
- Not run: cargo (the Rust change is a doc comment) and live players (no finding needed one).

fe6d36470 changes REPORT.md only, so the code checked is the code at fe6d36470.

## Follow-ups

1. Wrap kinds 4 and 7 at read time in `MsBtlGetPos`, so a later group change (stat 0x1c) to one with fewer spots
   cannot read past the table.
2. The "away at once" rule has met the Sisters and Ifrit only. The other eight aeons' entrances have not been run:
   one `--pose-summon --pose-summon-exit=dismiss` each (N=0..6) on x-left would show whether any of them brings
   a piece from s013-s031, which the old range would have counted.
3. The row-id rule (e04cdcc00) has not run live. It is the lane's check on a full list; a live summon check, and
   one on a save that lacks an aeon, are its proof.

Owner check: Sanctuary Keeper (mtgz08): summon the Sisters, then Dismiss. Say if Yuna still walks away instead of
back to her place. Shiva at Remiem, both looks: say if the ice or a face still flickers, and when.

## Earlier review (Opus high, do not land)

do not land

The native fix is sound. Checked against ffx-battle: aeon index i-8 (save_param.rs:1041), `locate` rejects index >= rec+5, and the hook runs before `ms_push_btl_pos_all` (read.rs:461). It handles count 0 or less and flat files, never touches in-table indices, and writes only the +0x4fe actor byte. Live: with --no-aeon-place s009-s011 are drawn at (0,0,0); with the fix at (1206,-1142). The blocker is the self-test's final commit, which never ran live (every player was synced from 72d1f0c42 or earlier).

1. PoseSelfTest.cs:532, SummonPlaces.cs:67, must-fix. The "away at once" check counts every drawn Kind-3 actor's `Position`. In the fixed runs (xleft/…205655, …211421), s026-s028 (0x301a-c, the Sisters' props) are `shown` `at (0.0, 0.0, 0.0)`. So at 4aa30eda4 the Sisters `--pose-summon` FAILs on a good build, and plain `--pose-summon` gets the same check. Fix: aeon ids 0x3001-0x3012 only, or skip zero/loading positions. Then rerun Sisters dismiss with and without --no-aeon-place at HEAD.

2. PoseSelfTest.cs:1450, should-fix. `gone` uses FindAeon (the first Kind-3 actor), and the Sisters hide and show mid-fight. The fight run logged "the aeon left … after 0 press(es)", then "Yuna back 65 (limit 40)", a false FAIL. Require every aeon to stay undrawn for N updates.

3. PoseSelfTest.cs:425/442, should-fix. --pose-summon-aeon counts Down presses blind. If one press drops, a single aeon is summoned instead and the run passes even with the bug present. Check the summoned aeon's id.

4. aeon_place.rs:66-76/119, should-fix (follow-up). The remap runs once, at set-up, for the group in +0x4fc then. A script that later changes group (stat 0x1c, minor.rs:1984) to one with fewer spots brings the fault back. For the whole class, wrap kinds 4/7 in `MsBtlGetPos` itself, or re-run on group changes.

5. aeon_place.rs, nit. Aeons now share places (7,8,9 → 0,1,2), and `actor_at` (m5_battle.rs:2636) finds the first match. Only debug paths use it today: add a comment.

6. dev-tools.md:955, nit. "Yuna back within 40" doesn't hold for `win` or a battle that ends during the exit: those check only the 400 bound.

7. SummonPlacesTests, nit. Arithmetic only; they would not have caught 1. The Rust `fix_places` tests are the useful ones.

8. REPORT.md still has placeholders (ready SHA, UNITYRESULT, FIGHTRESULT, BEFORERESULT, WAITNOTE).

No GPL code or game files in the diff. The C# is C# 9 and IL2CPP-safe; allocations happen once per report or battle, in self-test and trace paths only.
