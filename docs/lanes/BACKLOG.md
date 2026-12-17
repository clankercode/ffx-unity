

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

## B489 results-chest-flag: BLOCKED, nothing landed (lane report 26ed431e6, evidence .scratch/landed/results-chest-flag)
B461 follow-up 2 (an empty battle's results read as a chest's exchange). The game's `g_AtelMenuOtakaraFlag` does not
tell a chest from a battle: it reads 0 the whole time a real chest's exchange shows (devsave 32, Mi'ihen Highroad
worker 25, bag full, two runs) and 0 on a battle's results (devsave 79). The port sets it only in the battle end
callback's queue (after `MS_BATTLE_FREE`, or script native 0xc024) and the event loader's done step clears it, so it
marks "the battle end callback ran", not which screen is up. With "flag wins", real chests were titled "Battle
results". The lane reverted everything (no FXBV version 7, no ABI bump; B461's content rule and tests stay).
Follow-up: find a real "a battle stands behind the results" signal: who started the exchange screen (a field
script's treasure native vs `TkBtlEndCtrl`), or the battle module still allocated while it shows. The chest sweep
(`chest-sweep.patch`, recipe in the report) reaches a full-bag equipment chest on devsave 32.
- B437 option B (owner check 439, 2026-12-17): the owner said no; keep the original look. No cut-outs for painted
  counters; the 20-room option is closed.

## B491 boss-bars-nits: LANDED d260d0539 (lane 9cd1eb44a)
B429 follow-ups 2, 3, 5, 9. The FINAL FORM watermark box is padded by its outer ring and text shadow, derived from
the same values the drawing uses (39d063b79); a test pins the bundled Cinzel font's advance table to its `hmtx`
(f0c74ed10); the boss plate's name path allocates 0 B per update at 720p and 1080p (d11b2bd5a); the self-test logs a
per-phase hitch line (c6b635b60). Opus-medium review: land with follow-ups, fixes 4ebdd04ce (a reused label whose
pad changed at the same place kept the old offset) and f981b32f2 (dropped the lane's boot warm-up of the two UI
filter shaders: it warmed only no-keyword variants, cost 1.1-13.6 ms at boot and bought nothing; first frames
18-33 ms with or without). Review 90/90; batch 114 post-land compile ok, EditMode 89/90 with one inconclusive (TextCoreTestFonts: the owner's
live player saved its settings mid-test), which passed alone 7/7. Owner check 448. Follow-ups:
1. The watermark's first-use hitch (207 KB on its first frame, 4.98 MB on its 8th, 18-33 ms main work) is most likely
   `ModFontRegistry.ResolveWatermark("cinzel")` creating a 1024x1024 SDFAA font asset and rasterising its glyphs on
   first use: prewarm that asset and the "FINAL FORM" glyphs at boot or battle load (as PauseView does), then
   re-measure with the hitch line.
2. The blur's cost while the watermark shows was not measured.
