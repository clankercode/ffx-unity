land with follow-ups
reviewed head 4dc8318e930ebc800799e1675a36447dd6429e05

# B544 autobattle-editor-followups — review

Scope read: RULES.md, the B544 brief, the lane REPORT, and
`git diff ffxu-dev...HEAD` (22 files: the rule index, the stop-toast box,
SelfTestGameOver, the B544 tests, docs). ffxu-dev has not moved since the
lane merged it (still dc90e97ef, ancestor of HEAD); no merge needed.

## Item 1 (d) — rule index

No code change. Every path that changes `app.rules` funnels through two
choke points in main.lua, and both reindex:

- `app:rules_changed()` calls `Rules.reindex(self.rules)` first, then bumps
  rules_version, saves, redraws. All editor verbs route through it:
  set_rule_field/toggle_rule/move_rule/delete_rule/add_rule_preset/
  set_all_rules/restore_defaults. editor.lua and ui.lua hold no direct
  `app.rules[...]=` writes (audited); the quick-list toggles go through
  `app:toggle_rule`.
- `app:adopt_profile()` replaces `self.rules` wholesale (profile load,
  boot, defaults restore through the same verb) and calls
  `Rules.reindex`. Boot loads via `load_profile(..., {sync=true})` →
  adopt_profile.

So add/remove/move/disable/edit-character/profile-switch all announce.
The one residual the REPORT names — an in-place character/id/place edit
with no announcement — cannot happen through the app verbs; it would need
direct Lua table tampering outside them. The index dropping its table on a
length change (kept()/upto guard) covers unannounced splice mistakes.
Documented limitation stands; see follow-ups.

Equivalence test strength: `B544TheIndexedTurnDecidesWhatTheScanDoes`
drives 120 seeded profiles × 12 turns (1440) comparing indexed vs scan
decisions field-by-field across modes, chest guard, skips, memo, and a
serialization compare, with census asserts (indexed>0, scanbuild>0,
stopped>0, early>0, with_skips>0, chest>0). Planted wrong order
(`local nxt = o ~= HUGE and o or a` — own-character before "any") in
ruleindex.lua: the test FAILED (code 2). Plant reverted, verified gone.
The test catches the order class the prompt asked about. Weakness noted:
the visited() census exempts position 1, but decision mismatches catch
order plants regardless.

## Item 2 — rewritten bounds prove no less

All four plants failed their tests (plants reverted, PLANT count 0):

- Wrong-order plant (item 1) → B544TheIndexedTurnDecidesWhatTheScanDoes
  failed.
- Walker-degrade plant (`return i+1`, full scan — the index skip removed)
  → B544ALongProfilesTurnWalksOnlyTheActorsOwnRules and
  B544TheAppsTurnsWalkOnlyTheActorsOwnRules both failed.
- Walk-stop plant (`looked % DECIDE_A_SLICE == 9999`, walk never stops at
  its first ask) → B544TheIndexedTurnDecidesWhatTheScanDoes failed via
  stopped/early counts.
- Census plant (second `feed?.Add(` in ModStopToast.SayToast) →
  EveryToastTheHostShowsForAModGoesThroughTheHostsCut failed.

The three bound rewrites (resumes counted against a turn's fixed ones;
the floor bench measuring walk-over-a-1-rule-floor with
indexWalk*4<scanWalk*3 and indexStops*3<scanStops; pause_stop counting
gathering asks on the empty profile so the stopped walk is isolated) hold
up under plant. B523's untouched check:
`git diff ffxu-dev...HEAD` on SmartAutobattle2ReviewBudgetTests.cs is
0 lines — B523PostlandWorstProfileResumesAreMeasured untouched, checked
twice.

## Item 3 (f) — one notice per budget stop

Lane design verified: stopped detection in ModRuntime.Toast
(`error && _host?.Find(modId) is { Running: false }`) after ModHost.Fail
stopped the mod first; whole line from ToastWhole; routed box-first via
Ui.SayModToast → ModStopToast.SayToast. Box or feed, never both; the box
wraps (`white-space:normal; text-overflow:clip`), max-width 90%, top-centre
at 70px (112px under the free-cam toast), above menus in the notice layer;
Tick early-returns hidden so no per-frame strings.

Fix committed (a08837995, "hold a boot stop whole for its box"): the
REPORT's known gap was real. Ui installs AfterSceneLoad and is deferred on
the setup path; mods load and can fail in that window. Before the fix a
stop in that window went to the feed's cut row (Ui present, box null) or
nowhere on screen (Ui null, `Ui.Instance?.` no-op). Now: ModStopToast holds
one whole stop line (latest wins, Hold/TakePending), Ui.SayModToast holds
when the box is null, Ui.SayHeldStop() says it fresh (6 s) in Awake right
after construction, and ModRuntime.Toast holds when Ui.Instance is null.
Non-stopped toasts are never held. Tests:
B544ReviewAStopBeforeTheBoxExistsIsHeldWholeForIt and
B544ReviewTwoStopsAtOnceAreOneNoticeEach (two stops at once; same mod again
inside the window — box replaces/re-times, feed stays row-free) — both
fail-before by construction (the members did not exist pre-fix; the
surrounding plant runs show the suite's sensitivity).

Live check (x-left, --api glcore, devsave 7, throwaway b544-stop-me burning
its budget at the 240th control update): fired once — log "b544-stop-me is
stopped; said over the game: Budget burner (B544 check) took too long and
was stopped; see Mods › Logs". The box IS in the stills: shots 14–17 of
run 20261218-190848-13036 (19:09:06–19:09:11). Kept still:
.scratch/autobattle-editor-followups/review-stop-toast-on.png (shot-15) —
whole box, mod named first, top-centre, clear of the FPS HUD (top-left)
and the minimap (top-right); band montage in review-toast-bands.png. The
box persists across the scene (room change/battle end do not clear the
notice layer) and hides after 6 s by Tick. Not separately live-verified:
Classic look and 4:3/UI-150% rendering (the box reuses the look-toast
styles in the SafeArea layer, so it inherits those proven paths); boss
bars sit away from top-centre. One overlap risk: the save notice is
top-right at 72px; a 90%-wide wrapped box's right edge reaches 95% width,
so a simultaneous save notice could touch it on narrow screens —
follow-up below.

## Item 4 (i) — SelfTestGameOver

Fix committed (4dc8318e9, "game over only from a seen code 11"). The
stateless Line's title-map half fired on any off-battle title landing:
flee, a won battle's return, a load's title return, even a run's start
(title is where runs begin). Scripted story losses do not produce load
code 11 (code 11 is the battle game-over state per LoadRoute/CameraModes).
New nested SelfTestGameOver.Watch remembers seeing code 11 in battle and
gates the title half on it; SmartAutobattleSelfTest notes every frame once
a battle is asked and resets per battle request, so loadmid's second
battle cannot inherit the first's loss. The FAIL line's battle id is the
--battle string as asked (default 88,0,12 — the exact battle this test
requests): correct. Test B544ReviewOnlyAWatchThatSawCode11FailsAtTheTitle
covers flee/results/won/reset false-positives and the real-loss line.
Red-before honesty: the Watch cases fail the old stateless Line by
construction (it has no memory).

Other battle self-tests not using it (census): AbilityCuratorSelfTest,
BattleInfoSelfTest, BossBarsSelfTest, CaptureHelperSelfTest,
FiendPlateEntrySelfTest, FollowSmoothSelfTest, MixTrackerSelfTest,
ModsSelfTest, NumberGhostSelfTest, OverheadBadgesSelfTest,
RonsoHintSelfTest, SaveEditorSelfTest, WalkModelSelfTest, RoomWarpSelfTest,
AtelViewSelfTest, FxSelfTest, GameFramesTest, EnemyEditorSelfTest,
SsaoSelfTest, TorchBobSelfTest, FoliageSelfTest, CharShadowCensusTest,
LiveLookSelfTest, AntiAliasingSelfTest, ShatterSelfTest, MimicLookSelfTest.
Wiring them is not small (each needs battle-ask tracking) — follow-up.

## Item 5 — timing asserts

No timing failure occurred: the full filtered suite passed first try,
including B523WorstProfile and SmartAutobattle2ReviewBudgetTests. No
alone-rerun was needed. The REPORT's earlier load flakes (52.3 ms at load
35) did not reproduce. Nothing loosened; B557 owns the class.

## Fixes in this review

- a08837995 lane(autobattle-editor-followups): hold a boot stop whole for
  its box (ModStopToast.cs, Ui.cs, ModRuntime.cs,
  ModdingB544StopToastTests.cs)
- 4dc8318e9 lane(autobattle-editor-followups): game over only from a seen
  code 11 (SelfTestGameOver.cs, SmartAutobattleSelfTest.cs,
  ModdingB544GameOverTests.cs)

Each pre-commit: Packages/ and re-saved Settings restored, explicit
git add, check-privacy clean, no attribution lines. (One self-inflicted
compile break mid-review — a field dropped in an edit — was caught by
check and restored before either commit.)

## Checks

- tools/unity.sh check: ok ("FFXU compile ok", exit 0; check3.log after
  the field restore).
- python3 -I tools/check-test-filter.py --base ffxu-dev
  "SmartAutobattle|Modding|LuaApi|ModWindows|AllocationWindowsRuleTests|UiOrderTests"
  → ok, selects all 4 (ModdingTests ×3 B544 files + ModdingToastFitTests).
- tools/unity.sh test EditMode with that filter: exit 0. Result XML
  (.scratch/unity-EditMode.kQnayDx5.xml): total 500, passed 499,
  failed 0, skipped 1, 29.1 s.
- Player build (tools/unity.sh build linux64): ok, synced (4dc8318e9).
- Live x-left check: see item 3. Run folder cleaned: xleft.sh clean
  emptied the .scratch (287M), then the review folder removed from x-left
  entirely; kept still review-stop-toast-on.png in lane scratch.

## Follow-ups

- Wire SelfTestGameOver.Watch into the other battle self-tests (census
  above); each needs its own battle-ask tracking.
- Rule index: unannounced in-place edits (only possible by tampering with
  app.rules outside the app verbs) stay invisible — documented in
  ruleindex.lua; consider a debug assert or a docs line in modding.md.
- Stop-toast box vs save notice: a 90%-wide wrapped box could touch the
  top-right save notice on narrow screens if both show at once.
- Classic look / 4:3 / UI 150% for the stop box not separately
  live-verified (inherits the look-toast path).
- REPORT's "Next lane" click-budget item stands as the lane left it.

## Owner check

Stop a mod by budget in a battle at 4:3 / UI 150% and in Classic: one whole
box top-centre naming the mod, no feed row. And in a devsave-7
smart-autobattle self-test run, fleeing the battle ends normally while a
lost battle FAILs at once naming battle and save.
