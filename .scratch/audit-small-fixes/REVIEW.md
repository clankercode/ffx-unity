land with follow-ups
reviewed head 6f097b5f5

B575 audit-small-fixes: review (glm-5.4, medium), 2026-12-20. The lane's rule for a label as wide as its text is
right at the core, and so is its `flee` action. Around them six things were wrong or unproven; each has a commit of
its own, and every test added here fails on the lane's code first. The tree as tested is 86dfb7d4a (ffxu-dev
98dc152fc merged, no conflicts); the commit of this file changes nothing outside it.

## Findings and fixes

1. `KeyRunLabel` held every parent it followed, strongly (a leak by construction). Fixed in d18112d71.
   The state kept its parents in a `List<VisualElement>` that only grew, and each parent held the callback, an
   instance delegate of the state, which holds the label. A hint taken out of a row that stays was kept alive by
   that row until something called `Detach` on it; a row whose hint left it was kept alive by the hint; so was every
   parent the hint sat in before. The watch is a `ParentWatch` now that holds the parent and the state weakly, one
   per label, and takes itself off when the label is elsewhere or collected.
   Tests: `AHintTakenOutOfItsRowIsNotHeldByTheRow`, `ARowItsHintLeftIsNotHeldByTheHint` (1 alive on the lane's
   code, 0 now).

2. A label set never to break its lines had them broken. Fixed in c729a238b.
   `Layout` set `_wraps = true` for every label, beside a comment saying the opposite. The Equipment page's hint
   (`equip-shoulder-hint`, nowrap) showed 11 lines and the Party Picker's (`picker-hint`) 8 in the census at 16:9;
   both are one line before the lane. `_wraps` is the label's own style again.
   Test: `ALabelSetNeverToBreakItsLinesKeepsThem` (NoWrap and Pre: 2 cases).

3. A padded column lost its frame in `NaturalWidth`. Fixed in 953ec5d35.
   A column's natural width was the wider of its own frame and its widest child, so a padded, bordered column sized
   by its content (the Sphere Grid's `sg-footer-left`) passed for a box with a width of its own. Its hints were then
   laid out at the width of the line before them: after a short line `sg-footer-help` and `sg-footer-hints` were
   50 px wide in 8 lines, where the same line alone is one line of 346 px. A column's frame is added to its widest
   child now.
   Test: `AHintInAPaddedBoxKeepsItsLine`.

4. The census did not measure squeezing. Rewritten in 62dbc1422 (detail under check 1).

5. A mod id over 64 characters was asked of the host. Fixed in d4cef8fca.
   A profile rule's `mod_on:<id>` / `mod_off:<id>` took an id of any length; `ffxu.mods.enabled` throws on one no mod
   can have, and the throw came out of the turn, so such a profile stopped the mod's walk each turn. The term is
   answered where it is compiled now (`mod_on:` of it never, `mod_off:` of it always), and the skipped line says
   "no mod has an id over 64 characters".
   Tests: `AModIdNoModCanHaveIsAnsweredAtTheParse`, `AModIdNoModCanHaveDoesNotStopTheMod`;
   `AProfileSavedBeforeTheUrnRulesKeepsWorking` pins what the report says of an older `default.txt`.
   `docs/modding.md` says what such an id means.

6. The report said `ffxu.mods.enabled(id)` is mod API 54. It is 55 (B580 brings 54). Corrected in 55c220a60.

## The four checks

1. KeyRunLabel (item 1).
   - No loop, no allocation. `Layout` returns before it changes anything when the label's width, font size, font,
     anchor and (for a label as wide as its text) room are those it laid out with, so a geometry change that
     changes nothing ends the chain at once. `AHintAsWideAsItsTextLaysOutAgainWithoutAllocating`: 0 B over 8
     relayouts. The lane's rule is kept as it was.
   - Every other label as before. The census finds 65 hint rows over 13 screens: 4 as wide as their content
     (Overdrive, Status, Sphere Grid, Monster Arena), 61 with a width of their own, 8 set never to break their
     lines (0 wider than their box), 0 not laid out. The 61 own-width rows take `offer = width`, as before.
     Fix 2 restores the 8 never-breaking rows, which the lane had changed.
   - IL2CPP-safe by the project's rule: the new code is a nested class, two `WeakReference<T>` and managed UI
     Toolkit callbacks; no runtime code generation, no delegate to native code, no type found by reflection.
     It ran under the editor's Mono only: no IL2CPP build was made here.
   - Does the census really measure squeezing? Not as the lane wrote it. Run on the rule before the lane with this
     rewrite absent it passes 6 of 6 (run r7: 0 rows as wide as their content, 60 with a width of their own,
     7 never broken, 5 not laid out). Its oracle was `RoomForTest`, and under the old rule the room is the label's
     own width, so a squeezed label was as wide as its room; a row was judged before its line was shown, so the
     Monster Arena's own hint and the rows of two more screens were skipped as not laid out; never-breaking rows
     were skipped; the Monster Arena was not among the screens. The report's "none was squeezed" was true of
     nothing. Now the line is shown first, the long line alone is the oracle for the same line after a short one,
     never-breaking rows must show one line, no screen may go unmeasured, and rows as wide as their content must
     be found with the Monster Arena among them. On the rule before the lane 6 of 6 fail (run r5-old): Overdrive
     `so-hint`, Status `so-hint`, SphereGrid `sg-footer-help` and `sg-footer-hints`, Arena `arena-hint`.

2. Flee (item 3). Read in `rules.lua`, `main.lua`, `ModHost.Api55.cs`.
   - `flee` picks only a usable command out of the turn's own command maps: the game's Flee (0x3018), else a Smoke
     Bomb (0x2028), and gives it to `ffxu.autobattle.choose` with no target. With neither the rule is passed over.
     No cheat, no write outside the battle command path. A choose the game refuses comes back as Defend.
   - `urn_flee` needs `urn_battle`, which is `ffxu.state.magic_urn.known`: true in the two Magic Urn formations
     only, and `mod_off:magic-urn-helper`.
   - A battle that can't be fled has no usable Flee (the game greys it), so the rule passes it over; and the rule
     cannot be reached outside a Magic Urn battle in the first place.
   - `ffxu.mods.enabled(id)` returns `Find(id)?.Enabled == true`: a boolean, other mods' ids only, no path or other
     data; `ffxu.mods` is a read-only table. It throws on an id that is empty or over 64 characters (finding 5).
   - The Lua pattern fix is right: one pattern for `mod_on:`, one for `mod_off:`, since a Lua pattern has no
     alternation (the single pattern the lane wrote first matched neither term, as its report says).
   - A saved older `default.txt` keeps working: it parses whole (13 rules, none dropped), the mod runs on it, and
     a Magic Urn battle gets the vanilla pick, since it has no urn rule.

3. Items 2 and 4 are stated plainly. Item 2 ("|||" is Roman III in the game's US text): no change, no code.
   Item 4 (airship music) is "not solved, no cause found", and its next step is concrete: a bus dump in a plain
   run on the bridge (map 194) and the deck. Not tried here.

4. Tests. Fail-first holds for both items; no assertion was weakened (the lane's test changes were read against
   ffxu-dev's versions).
   - Item 1, rule before the lane with the lane's own tests (r1-old): 16 cases not passed of the 36 that cover it
     (ArenaTests 6, KeyRunLabelTests 10), the lane's number. Whole run: 74 total, 49 passed, 25 failed.
   - Item 3, mod files from ffxu-dev with the lane's tests (same run): 3 of 25 failed
     (`FleeTakesTheGamesOwnWayOutOfAUrnBattle`, `TheBundledModFleesTheMagicUrn`,
     `TheDefaultProfileParsesWithTheUrnRules`).
     The lane's fourth of 24 is the host's API test, which does not depend on the mod's files.
   - The review's own tests on the lane's code (6f097b5f5), with the review's fixes absent:
     r6-lane `KeyRunLabelTests|HintRowCensusTests|Arena` 96 total, 85 passed, 11 failed (the census 6, the padded
     box, the two collection tests, the two never-breaking cases); r5-old the census on the old rule 6 of 6 failed;
     r8 the two mod-id tests on the lane's `rules.lua` 2 of 2 failed.

## Checks with numbers

All EditMode runs after 21:30 were local on x-boss at nice 15 with 14 GB or more free, 1 to 4 minutes each (one
waited 5.5 minutes for a free slot of the shared build lock). The lead asked to prefer x-left while the v0.1.0
package build ran; they were not moved.
- No player run was made. Three fixes change what the lane's build would have shown, each back to one line (the
  Equipment page's hint, the Party Picker's hint, the Sphere Grid's footer), and none changes what ffxu-dev
  shows; each is pinned by an EditMode test on the real screen. The live look is the owner check at the end.

- `tools/unity.sh check`: exit 0, "FFXU compile ok" (22:17:56 on the committed tree, and 22:33:42 on the merged
  tree 86dfb7d4a).
- `python3 -I tools/check-test-filter.py --base ffxu-dev "<filter>"`: ok, "selects all 8" (both trees).
- Offline compile of the two trees that only a commit stands on (the watch alone, then the never-breaks fix):
  0 errors in the runtime and the test assembly (`review/csc-one.out`, `review/csc-two.out`).
- The tree as committed, ffxu-dev 181f1bdf7 merged (final2): 623 total, 621 passed, 1 failed, 1 skipped.
  The failure is `SmartAutobattleTests.IdleBattleFramesAllocateZeroBytes` (the bundled mod not `Running` after
  `LoadAll`: its load went over its 100 ms budget under the box's load). Reruns: the class 28 total, 27 passed,
  1 failed (a sibling over the same budget), the two alone 2 of 2 passed, the class again 28 of 28 passed.
  The skip is `ModdingTests.Api41EveryFieldResolvesByItsBattleMapWhenTheGameIsThere` (ignored by its own attribute).
- The merged tree 86dfb7d4a, the full filter (final3, 22:34:50): 623 total, 622 passed, 0 failed, 1 skipped
  (the same ignored ModdingTests case). The census line in all 6 cases: 65 hint rows, 4 as wide as their content,
  61 with a width of their own, 8 never broken (0 wider than their box), 0 not laid out.
- The filter:
  `KeyRunLabelTests|HintRowCensusTests|Arena|SmartAutobattle|Autobattle|Modding|AbilitiesUnlearn|CaptureFloat`

Evidence: `.scratch/audit-small-fixes/review/` (`r1-old`, `r5-old`, `r6-lane`, `r7-lanecensus-old`, `r8-modid-lane`,
`final2`, `final3` results and `.out` files; `summarize.py` reads the result XML).

## Follow-ups

1. Item 4, airship music (the lane's own next step): a bus dump in a plain run on the bridge (map 194) and the
   deck, to see whether a music command is sent there at all.
2. B580's merge will conflict on the API number: this lane is 55, B580 brings 54 (`ModHost.CurrentApi`, the mod's
   `mod.toml`, `docs/modding.md`'s version heading, and a test pinning 54). Keep both, this lane at 55.
3. A GC check on a `VisualElement` in EditMode must dispose its panel first: the test panel's layout runs no
   bindings phase, so an element that was in its tree stays alive until the panel goes or `UpdateVisualTree` runs.
   A frame of the game runs every phase, so this is a harness fact, not a game leak.
4. Optional: the host could answer `ffxu.mods.enabled` with false for an id no mod can have, instead of throwing
   inside the turn. The mod no longer asks, so nothing depends on it.
5. `SmartAutobattleTests` keeps a timing dependence on the mod's 100 ms load budget (flake above).

Owner check (next build with this lane): the Monster Arena's hint is one line after the fiend list; the
Equipment page's and the Party Picker's hints stay one line; the Sphere Grid's footer hint is one line after a
longer one; with smart-autobattle on and the Magic Urn helper off, a Magic Urn battle runs away by itself, and a
boss battle never does.
