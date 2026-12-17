

## B492 message-mark-nits: LANDED 0c26a8102 (lane cfd02235b)
B461 follow-ups 3, 7, 9. The next-page mark fades from its own per-window phase and releases its texture on teardown
(4da33e15a); the results frame ring is written only while `BattleEndView.LogFrames` is on (dev self-test only;
44.4-45.1 ns a frame before, nothing after) (7083ee9e7); `tools/check-test-filter.py` + 18 tool tests +
docs/dev-tools.md: fails when a lane's EditMode filter leaves out a test class the branch changed (41c46a899,
0dcf22793). Opus-medium review: land with follow-ups, fix 094454d94 (the check ignores the user's git diff settings,
which had made it pass everything; PlayMode classes no longer count against an EditMode filter). Review 284/284,
tools 18/18; lane whole EditMode 5781/5822 (41 skip), live gear-exchange PASS. Owner check 447. Follow-ups:
1. Wire the check into the lane PROMPT template, RULES and land-batch.sh (lead).
2. The tool found a second B461 miss: `SettingsChoiceGroupsTests` (+87 lines) never ran under its lane filter (only in
   full-suite post-lands).
3. Known limits: inherited tests count only if the base class changed; `partial` classes by their test-holding parts.
