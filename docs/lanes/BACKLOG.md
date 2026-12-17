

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

## B490 devboot-sphere-totals: LANDED 144b28285 (lane f80f3ff11)
B484 follow-up 1 (closes it). A developer save's boot (`--devsave=N`) runs the game's own load-path rebuild
(`eiAbmParaGet`: ability map, node sums, `MsSetSaveParam` for all eighteen) on the frame after the developers' loader
copies the block, as the first frame-job observer (native devboot.rs, 3 calls in game.rs); in battle it waits up to
600 frames then gives up with a line. Devsave 108: Tidus Strength before gear 15 -> 55, max HP 520 -> 4420 (same as
an in-game load). SaveEditorAttributesSelfTest now teaches a non-grid ability before forgetting it (grid-taught ones
correctly can't be forgotten now). Opus-high review: land with follow-ups, no fixes; native 1057/0/4, EditMode 55/55,
live x-boss devsave 108 + devsave 7 smoke PASS. Follow-ups:
1. `--shadow` CompareParty compares the save file's max HP/stats with the live party: after the rebuild saves like
   108 differ (4420 live vs 4520 file); compare after the same rebuild or skip derived stats.
2. A dev-save request now gives two RequestResults lines (load + rebuilt); tag the second or log it only
   (RoomWarpSelfTest keeps the last line).
3. Add `--selftest-save-editor-attributes --devsave=108` to release.sh's checks (a late-save check).


## B493 menu-open-confirm: LANDED 0aaf95cc4 (lane 945c29d43)
B491 follow-up. tools/release.sh `menu_open_verdict`: when both x-boss menu-open tries failed only the open timing gate
(and x-boss was neither busy nor held), the brief's bench runs once on `x-left --exclusive`; a pass is a WARN line with
cold/warm ms, one flakes.txt line and rc 0; FAIL/crash/timeout/no PASS line keeps rc 1 and says why. Busy/held WARN
paths unchanged. New tools/tests/test_release_menu_open.sh (7 cases). Opus-medium review: land with follow-ups, fix
e0ce0db6c (confirm only when BOTH tries failed only the open gate; stale try-1 log dropped; 2 new tests, mutations
14/14 + 2). Follow-ups:
1. No confirm has run live yet: read the first such release's `menu-open.summary`.
2. After a menu-open WARN the end-of-release table still prints x-boss's FAIL line.
3. A confirm can wait on x-left's GPU lock (slower release, not a failure).

## B495 brand-crumb: LANDED fc7f59276 (lane acf977818)
Owner request 12-17: the project's name stylized, `FFX|Unity` alone on the Esc/Settings root page, `FFX|U` when more
crumbs follow (decided inside ShellHeader.Crumbs, so every shell page gets it); setup wordmark long form. MiniMax-flash
lane; lead review: land with follow-ups, no fixes (119/119, live esc-shell PASS, lead looked at the pictures, including
the first-run setup screen's FFX|Unity wordmark). Owner check 449. No open follow-ups.

## B496 devboot-followups: LANDED 44e626106 (lane c918a95ed)
B490 follow-ups 1 and 2 (closes them; 3 is B500 release-checks-2). (A) `--shadow` saveLoad on a developer-save boot
no longer compares the six party fields the rebuild writes (max HP/MP, stats, merged commands, current HP/MP clamped):
they are unsupported with a MsSetSaveParam reason; every other party field is still compared. (B) The rebuild's three
native lines start `devboot: ` and `FfxGame.RequestResults()` drops them centrally, so every reader gets request
answers only (RoomWarpSelfTest, ShadowHarness, ...). Red tests first (native + EditMode). glm-5.3-flash lane (moved
from DeepSeek-Flash); lead review: land with follow-ups, no fixes. Native 1058/0/4, EditMode 143/143; live devsave 108
shadow 72919/72919 match (saveLoad 366/366), attributes + devsave 7 smoke PASS. Follow-ups:
1. `docs/dev-tools.md` may still quote the un-prefixed rebuild line.
2. Log greps for the rebuild line: it is now `ffx: devboot: ...`, not an `ffx: request:` line.

## B504 results-open-glass: LANDED 11f6d9e75 (lane 4e625eff1)
Owner report (build 227): the battle-results panel was mostly see-through until the S.Lv rows filled in (the root
was held at opacity 0 for up to 0.6 s, then the whole panel faded). BattleEndView now draws the root at 1 from the
first frame; only the content fades in over 0.26 s (`ApplyContentOpacity`); `GlassHoldsText` rule, a
`panel-alpha.csv` clip log for `--results-glass-clip=`. Live: glass 0.012 -> 1.000 on the first frame, both looks.
glm-5.3-flash lane (began on DeepSeek-Flash), lead review: one fix 8b541f290 (a close inside the fade-in started the
close fade from the content's value, a one-frame darker jump; now from the root's drawn opacity, fail-first
1.000 -> 0.218). Batch 121 POSTLAND OK 247/247. Owner check 451. No follow-ups.

## B500 release-checks-2: LANDED 8f6c036ed (lane 89b5e3e32)
B490 follow-up 3 + B493 follow-up 2. tools/release.sh: a sixth check, `save-editor` on x-left (the save-editor
attributes self-test; needs `--mods --language=en`); one `$keep/NAME.state` per check (set_check_state) read by both
the summary and the end table, so a menu-open WARN no longer prints x-boss's FAIL row; named verdict lines
`ffx selftest NAME: PASS|FAIL` accepted. New tools/tests/test_release_checks_table.sh (5 cases). glm-5.3-flash lane,
glm54-medium review: land with follow-ups, fix 3a393b352 (a verdict word must stand alone: `PASSING`/`FAILED` detail
lines are not verdicts; one rule shared with the menu-open confirm) + docs 0773e6b35. Follow-ups:
1. The save-editor check has run live only on x-boss (22 s): read build 231's `save-editor` row on x-left;
   `FFXU_RELEASE_SKIP=save-editor` drops it for one build.
2. Seven named self-tests log `ffx selftest NAME PASS: ...` (space, no colon); if one joins the checks, widen the
   verdict regex (release.sh:365/:373) first (today it would fail safe).
3. The table reads `FAIL (no result line)` for a timeout after a PASS line; a reason in the state would show why.

## B498 subtitle-speaker-badge: LANDED 0e99e1cd3 (lane 3e8cde3a2)
Owner request 12-17: "Subtitle speaker" default Badge (MessageView.SubtitleNameStyleDefault, also the out-of-range
fallback); SubtitleNameStyleVersion migration moves an old file's 0 (Tinted) to Badge once, other picks kept.
5 tests (SubtitleNameStyleTests), 215/215. DeepSeek-Flash lane (trial), lead review: land, no fixes. Owner check 450.

## B503 follow-up: nearfor-coplanar branch parked (branch lane/decal-flicker-nearfor-coplanar @ 27f86f961)
Split out of the decal-flicker lane (reverts 3d44f9ebe/2ac8a1b4b/47ed0e24a/208134747, tests 17eba0ca4): NearFor
(own modes draw with the scene's near, 32b4e0535) and CoplanarBias (ranked coplanar layers keep the game's draw
order via ClassicSurface.hlsl, 2cca9c568 + 7fadbe40a + 4c3110d9b) live on that branch, local only — class-proven
(census: 180 rooms, 25,832 ranked clusters, fail-first tests + ordered-drawing fix) but **live-neutral**: round 6
measured under the owner's exact conditions (Third camera pinned at their pose, OpenGLCore, ×2) and the
still-camera glyph-mask flicker is ~0 in every column (before-glcore near 0.5: 0.01/3 px/frame; after-glcore near
1.0: 0.00/0; after-vulkan: 0.01/1; owner-glcore: 0.00/0). The omeg00 glyph is drawn by the merged map mesh's own
surface (TestHide leaves the frame pixel-identical), so there is no coplanar draw pair at it for CoplanarBias to
order. Revive this branch if a real coplanar z-fight ever reproduces; the glcore depth-step numbers (near 0.5 vs
1.0 at far 65536) are in `.scratch/decal-flicker/REPORT.md` (B503 round 6).
