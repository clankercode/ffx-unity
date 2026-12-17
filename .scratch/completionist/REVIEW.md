land with follow-ups
reviewed head f401eb45a

# B400 completionist: review

Lane `completionist`, ready 35bd7dffb, report 7d5cf3e8f. Reviewed by glm-5.4 at high depth: the native module,
mod API 49 and the bundled mod. ffxu-dev was merged six times during the review; the reviewed head carries it at
ee13e1130. The last merge brought API 50 (B506, arena-helper), so 49 stayed this lane's, as the lead ordered it
(B464 48, B400 49, B506 50). Its conflicts were resolved keeping both sides, and one guard came out of it (the
paragraph after finding 20).

Not a plain `land`: every gate is green on the reviewed head and the counts are the game's own now, but the
rows the celestial pieces and the Dark Aeons sit under come from ff33's playthrough notes, not from the game's
event scripts as the brief asked. That census is the first follow-up.

The review fixed twenty things. Four of them it found only when its own tests first ran on the reviewed code,
after nineteen commits of fixes: a dropped aeon, a checklist that read the save all through ordinary play, note
rows that went stale, and a pad scroll that had never worked where the checklist lives.

## 1. What was checked

- Every group's reader in `native/ffx-unity-core/src/completionist.rs`, against what the game keeps.
- API 49 in `ModHost.Api49.cs`: the gate, the cache, per-frame allocation, the sandbox.
- The bundled mod, `StreamingAssets/mods/completionist`: the checklist and the NavMap card.
- The tests: which fail on the lane's ready code, and which native tests fail when a reader is put back.
- Live, on x-boss, hidden, devsave 108 at 1280x720: the checklist self-test and a walk over the NavMap rows.
- What the lane had put in git.

The brief asks for four groups checked against a source of truth. Seven were:

| Group | Source | Result |
| --- | --- | --- |
| Aeons | the party save's flag bytes, which `save_editor.rs` already reads | the lane read 3 of 8 |
| Airship | API 17's destination catalog | two ids and two bits crossed |
| Primers | Primer Helper's guide (B399), read from the event scripts | 16 of 26 rows wrong |
| Celestial weapons | ff33's playthrough notes and the developer saves | one bit misread, rows missing |
| Dark Aeons | ff33's playthrough notes | two rows wrong, Penance counted |
| Jecht Spheres | `jecht_spheres.rs` (B485) | the tenth counted too early |
| Arena | the arena helper's reader (B506) | 139 slots against 104 fiends |

## 2. Findings and fixes

Each fix is one commit with the test that fails without it.

1. **Logs and scratch copies were in git.** The ready head tracked the lane's test and build logs (one has
   29,634 lines), a copy of the mod's Lua and its live-run logs. f64bf2148 untracks them (`git rm --cached`,
   the files stay on disk). `REPORT.md` and the two live-run scripts stay: small and useful. The remaining
   `.scratch` files and the tests' fixtures hold no item table, text or bytes from the game data; three
   comments name one weapon, as the repo's older tests do.

2. **Aeons: 3 of 8 at best.** The lane read one optional-aeon byte, so the five story summons were never done
   and the group could not reach 8. 7268da1d3 reads the party save's own flags (`g_PlySave` slots 8..17:
   bit 0 can be summoned, bit 4 ever joined), the bytes `save_editor.rs` reads for `ffxu.save.party()`.
   The record is 232 bytes. Guards: `aeons_come_from_the_party_save_flags` (native),
   `Api49AeonsComeFromThePartySaveFlags`. The first version of this fix dropped the Sisters when the save kept
   them by the old byte alone: finding 17.

3. **A celestial weapon counted as held only by its held bit.** The game can leave that bit clear after the
   half step (five developer saves keep a half-powered weapon with the bit at 0). Held is held | half | full
   (a943fe61b). Guard: `Api49AHalfPoweredWeaponCountsAsHeld`.

4. **The tenth Jecht Sphere was done as soon as any sphere was placed.** The taken count summed the placed
   bits. It follows the story gate the game keeps it behind, 1450, which `jecht_spheres.rs` already names
   (a943fe61b). Guards: `Api49JechtTenthSphereWaitsForTheSpringScene`,
   `jecht_spheres_count_nine_placed_bits_and_the_story_tenth`.

5. **Penance was a ninth Dark Aeon win.** Its unlock byte was read as one. The group has eight members and
   the record a `penance_unlocked` field (the byte, or the NavMap's own bit) (a943fe61b).
   Guards: `Api49PenanceIsAnUnlockNotAWin`, `dark_aeons_use_bit_7_and_penance_is_its_own_byte`.

6. **The arena's "all maxed" could not be reached.** It asked for all 139 capture slots at ten, and an Arena
   Creation's slot never passes 1. Now 104 capturable fiends, and "every Creation beaten" is its own member
   (a943fe61b). Guards: `Api49ArenaCountsTheFiendsAndTheCreationsApart`, `arena_captures_count_species_seen_and_maxed`.

7. **Airship members crossed two ids and two bits** against API 17's catalog (a943fe61b).
   Guard: `Api49AirshipMembersAreTheApi17Catalog`.

8. **Destination 6 was read as Mushroom Rock.** It is Djose Highroad: the NavMap event's own list and worker
   9's map dispatch say so (7268da1d3). Guard: `navmap_dest_map_matches_the_hiku2100_dispatch`.

9. **Primers: 16 of 26 regions under the wrong NavMap row** (Primer II under Kilika, XI under Mushroom Rock,
   the Home primers under the Thunder Plains), and the missable marks on IV and XV instead of XIX to XXII.
   The lane's tables were written from memory. 99b6dd8ba makes them follow Primer Helper's guide, which is
   read from the event scripts, and Rikku's weapon moves to the row its password's chest is on.
   Guard: `Api49PrimerRegionsAndMissablesMatchThePrimerGuide` parses the guide and holds every row to it.

10. **Celestial pieces and the Dark Aeons sat under the wrong rows.** The lane's research list is marked
    "game knowledge, unverified" and the lane copied it: each weapon had one row (Yuna's the wrong one), so
    a crest or sigil kept in another region was never listed there, and Dark Shiva was put on Mt. Gagazet.
    A member now has an `also` field for the other rows its pieces lie in, and the card lists it under each.
    Tables from ff33's playthrough notes (393e9c669, corrected by 8e79b9dd1).
    Guards: `Api49CelestialPiecesAndDarkAeonsSitUnderTheRightRows`,
    `CompletionistNavWindowListsAMemberUnderEveryRowItsPiecesLieIn`.

11. **Region names came through a hand-typed place index.** The index for Baaj named the salvage ship and
    the one for Mt. Gagazet the fayths' cavern; where it was right, the words were the place's and not the
    list's. Names now come from the NavMap row labels the card's title uses (22ce619ae).

12. **The NavMap card titled itself from the cursor's row offset** through a hand-kept block table, so the
    Bevelle rows entered from the Calm Lands were titled "Sin". The title follows the row's destination id,
    and the mod logs each row's id for the self-test (0ece4a137).
    Guard: `CompletionistNavWindowFollowsTheCursor`.

13. **Three note rows** where the save says more than the members can: Penance's unlock, the arena's three
    counts, the lightning best streak (0ece4a137). Guard: `CompletionistNotesCarryWhatTheMembersCannot`.

14. **The checklist's scroll had no test**, though round 3 changed the shared wheel and pad code.
    7cc0fe737 adds one for the wheel and the pad's right stick, a walk through the Besaid rows, the Highbridge
    from the Calm Lands and the Djose row, and a public test seam for the pad scroll's frame time in `ModWindows`.
    The test itself was wrong twice before it was right (section 3), and right it found finding 20.

15. **Docs did not say where the counts come from.** 2841f7d57: the `read()` and `navmap()` paragraphs in
    `docs/modding.md` name each source and the 25 destination ids.

16. **Native tests ran on hand-built bytes only.** 7268da1d3 adds a test that reads the game's 110 developer
    saves and checks each group's structural rules on every one. Its first draft had four rules the saves
    break; the saves are right and the module's header says so now (a celestial weapon's held bit can lag
    its half bit, bit 3 of the optional-aeon byte rides with Yojimbo's, Dark Yojimbo's low bits are the
    cavern's visit state, the cloister byte has a statues-lit flag).

17. **The Magus Sisters were not counted when the save kept them by the old byte alone.** The aeons read of
    finding 2 gave +0xc7b's three bits to Anima and Yojimbo only; the Sisters' branch looked at their three
    party-save slots and nothing else, so that save read 7/8 (f2e05743c: either source, for all three).
    Guard: `Api49AeonsComeFromThePartySaveFlags`, whose third phase had expected the wrong line.

18. **The checklist read the save every frame of ordinary play.** It is a `pc_menu` window: when the player
    leaves the Esc menu the host hides it, but the mod's own flag still said open, so its update handler went
    on polling `ffxu.progress.read()` for a window nobody saw, until the game closed. The poll now waits for
    `ffxu.state.menu` (690fdbecb). Guard: `CompletionistChecklistPollsOnlyWhileTheEscMenuIsUp`.

19. **The checklist's note rows and best times went stale.** It redrew when a group's done count moved, and a
    dodge, a capture, the Penance unlock or a chocobo time moves none. The host hands back the same table
    until the save's record changes, so the poll now compares the table itself (690fdbecb).
    Guard: `CompletionistNotesCarryWhatTheMembersCannot`.

20. **The pad's right stick never scrolled the checklist.** Round 3 made a capped window's body the stick's
    target in `ModWindows.GamepadScroll`, but that routine returns while FFXU's overlays are "hidden", and an
    open Esc menu is that: over the menu only the mouse wheel moved it. The stick now scrolls there too and
    the triggers stay the menu's (ac1022931). Guard: `CompletionistChecklistScrollsWithTheWheelAndThePad`.

Smaller, in the same commits: `nav_row` was a global in the mod (690fdbecb); a stray summary paragraph on a
test and four expectations written blind (f2e05743c, 690fdbecb).

Out of the last merge (f401eb45a): the merged `ModWindows` gave a resizable window (API 50) its own scroll body
after this lane's capped wrap had run, and that swap took the wrap out of the tree, leaving the view a dead scroll
view for the pad's stick to pick over a cards list. The wrap now leaves a resizable window alone. No bundled mod
asks for both, so this one has no test.

The tests that pass on the lane's own code, untouched, pin what it had right: the API gate (a mod below 49
gets nil, no error), the cache until the save changes, the refusal without a save, no allocation while
nothing changes, the NavMap read of the cursor, "Nothing left in this region", and the card kept clear of the
other helpers.

### Are the tests real guards

- On the lane's ready code (its API 49 and its Lua, with the review's tests): 24 run, 7 passed, 17 failed.
- Native: 13 tests, every group's reader among them. Two readers were put back to see a test fail
  (`no-party-save` rc=101, `region6-mushroom` rc=101); the other readers were not put back.
- The four late findings each have a test that failed before the fix: 17 (`aeons 1 8 false false true false`),
  19 (the note still said "37 dodges"), 20 (the stick left the offset at 238).
- Not proven red on the lane's code: 18's test was written with the fix. The lane's handler has no menu test to
  run it against, and its first line was the count of `read()` calls that the fix removes.

### API 49 surface and the card

- Gated: `ffxu.progress` exists only for `api >= 49`; below that the table is nil
  (`Api49OnlyAModAtApi49OrLaterSeesProgress`).
- Stale reads: `read()` fingerprints every byte it reads and hands out the cached table until the fingerprint
  changes, so a load or a room change is seen on the next poll (`Api49ReadIsCachedUntilTheSaveChanges`).
- Allocation: `Api49PollingAllocatesNothingWhileNothingChanges`, and `AllocationWindowsRuleTests` and
  `UiOrderTests` run in the lane's filter and pass.
- Lua budget: while the checklist is on screen the mod calls `ffxu.progress.read()` once an update; on the
  NavMap `read()` and `navmap()` once each. Both are cached host reads. It redraws the checklist only when the
  host hands out a new record or a group is folded, and the card only when the row, the region or the
  destination changes.
- Sandbox: the mod uses only `ffxu.*` calls (`progress`, `save.party`, `airship.destinations`, `data.key_item_name`,
  `menu.action`, `state`, `ui`, `log`, `on`, `places`); it opens no file and loads no code.
- No work while hidden: the update handler returns first when no window is on screen, and the checklist counts
  as on screen only while the Esc menu is up (finding 18).
- The card follows the highlighted row in the next update (`CompletionistNavWindowFollowsTheCursor`).

## 3. Where the review was wrong first

- 393e9c669 replaced the lane's location tables with the reviewer's own, written from memory after
  criticising the lane for the same. It was wrong in five places (Kimahri's weapon and sigil, Lulu's crest,
  Dark Shiva, Dark Anima, the Dark Sisters), and its commit message states two things that are false.
  8e79b9dd1 takes the tables from ff33's playthrough notes. The false message stays in the history.
- The developer-save test first assumed the files carry no party save and failed on 102 of 110 saves: they
  do carry it, from save 9 on. It also skipped silently without the game folder, so a green run could be an
  empty one. Fixed in 1d1a5c8c9; the test now prints how many saves it read.
- A fix of the review's did not compile for nine commits. a943fe61b wrote `(acquired | half | full) & (1u << n) != 0`
  without brackets (a `uint` and a `bool`). The last green compile was at 02:24, before it; the chains that
  should have compiled after it were stopped before their Unity steps, and the red run swaps the lane's API 49
  file in, so it could not see the error. 0afa28390 adds the brackets.
- Eleven of the review's tests failed the first time they ran, in that chain (387 run, 376 passed). They were
  written over nine commits and never run: six read a mod's chunk at load and waited for a second line from it
  (a chunk runs once; the phases sit in an update handler now), four expectations were typed without a run
  (one of them hid finding 17), and the scroll test opened no Esc menu, found no scroll view and blamed the
  code. Its pad half then failed on the real thing, finding 20.
- The first REVIEW.md draft said "no work while hidden" and "the checklist scrolls with the wheel and the pad"
  on the strength of the mod's header and the lane's report. Both were false (findings 18 and 20).

## 4. Checks

All on the reviewed head, after the last code change.

- Compile: `tools/unity.sh check`, "FFXU compile ok".
- Native (the module is unchanged since these ran): `cargo test` with the `completionist` filter, 13 passed,
  0 failed (`review/native-test.log`); the developer-save test read 110 saves, 0 broken invariants.
  `tools/native.sh clippy` is clean (`review/native-clippy.log`).
- Red: on the lane's ready code with the review's tests, EditMode 24 run, 7 passed, 17 failed
  (`review/red-summary.txt`).
- Test filter: `python3 -I tools/check-test-filter.py` accepts
  `Modding|LuaApi|ModWindows|Completion|Airship|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`.
- EditMode, that filter, on the reviewed head: 418 run, 418 passed, 0 failed (`unity-EditMode.oU5Ewthb.xml`).
  Before the last merge it was 388 of 388; the merge brought arena-helper's tests in.
- Live, x-boss hidden, devsave 108, 1280x720, a build of the reviewed head (`review/chain10.log`): the checklist
  self-test PASS, `ffx selftest completionist: PASS: checklist opens, folds, closes`; the NavMap walk PASS,
  `navmap main ready map=382`, 23 of the 24 rows' log lines in `review/nav-rows.txt` (row 0 is drawn as the screen
  opens, before the pull), no FAIL line. The same two runs passed before the merge (`review/chain9.log`).
  The player log also holds the unfolded checklist's rows on that save, 65 of 83 done
  (`.scratch/xleft/20261218-052434-1424687.log`): `Al Bhed Primers (25/26) |
  Celestial Weapons (7/7) | Jecht Spheres (5/10) | Aeons (8/8) | Dark Aeons (0/8) | Cloister Treasures (6/6) |
  Lightning Dodger (0/1) | Chocobo Courses (4/4) | Cactuar Village (0/1) | Monster Arena (1/3) |
  Airship Destinations (9/9)`.
- A first EditMode run of an earlier head died in Unity's build backend (no compiler error); the rerun counts.
- Build lock: no wait line in the last chain's logs.
- Privacy: `python3 -I tools/check-privacy.py` clean before each commit.
- After the last merge the whole chain ran again: compile, filter, EditMode, build, sync, both live runs.

## 5. Follow-ups

1. **A census for the celestial pieces and the Dark Aeons** from the game's event scripts, as the primer guide
   did (`.ebp` workers per room), to replace the guides' rows. One of them rests on a single source.
2. **The NavMap labels are an English transcription of drawn art.** Region names come from them; a language
   other than English still shows these words.
3. **Arena Creation slots**: "never passes 1" is read from the reader, not confirmed on a developer save.
4. **The cactuar quest's threshold (18 or more)** is not validated on a save.
5. **The Esc › Mods row count** refreshes on a map load and when the window opens, not when the save changes.
6. **The chocobo course bit 0x10** is set only while the race results are shown (transient).
7. **The mod logs one line per cursor move on the NavMap**, for the self-test. Gate it on the self-test flag
   before a release, or the player log grows with every row the cursor crosses.
8. **A celestial member can stand under three rows** (Lulu, Kimahri): right for the pieces, long on the card.
9. `ModHost.Api49.cs` keeps lines over 120 characters from the lane's rounds 1 to 3.
10. The build lock has no queue: an ordinary waiter lost its turn for half an hour while 28 later arrivals were
    served. Measured, with three ideas, in the main tree's `.scratch/build-waits/completionist.md` for B105.
11. **Over the Esc menu the pad reaches a mod window with the right stick only.** I found no pad pointer for
    its rows: they take the mouse. If the checklist should fold a group from the pad, that is new shared code.
12. **Every player pays one `read()` and a table build per map load**, for the Esc › Mods row's count, with the
    mod on by default. Small, and it could wait for the first Esc press.
13. Labels are rebuilt at a window's next redraw, not at a language change.

## 6. Implementer quality (DeepSeek-Flash, four rounds)

**Well.** A whole vertical slice: a native module with one reader per group and its unit tests, an API gated
by the manifest, a Lua mod with a checklist and a NavMap card, a self-test that walks all 24 rows, live-run
scripts, a short report that says which groups were left out and why. The plumbing is sound and its tests
were real: the gate, the cache, the refusal without a save and the zero-allocation poll pass on the lane's own
code. Across four rounds it took every note (the API renumbering to 49, a merge of ffxu-dev it did itself,
a fix to the shared pad scroll) and reported at the right strength.

**Badly.** It counted what it assumed the game keeps, not what the game keeps: six groups were wrong, and for
three of them a reader already in the tree had the answer (`save_editor.rs`, API 17's catalog,
`jecht_spheres.rs`) that it did not look for. It hand-typed every location table (26 primer rows, the celestial
rows, the Dark Aeons' places, a place index, a row-offset title table) from memory or from a research list that
marks itself unverified, where the brief asked for the event-script census. Its tests pinned its own tables,
so wrong tables passed: 17 of the 24 tests the reviewed head carries fail on the ready code. It said "no work
while hidden" and "wheel + pad right stick" in its report and its header without a test for either, and both
were false. It committed 29,634-line logs, tested native code on hand-built bytes only, and used three other
subject forms than `lane(completionist):` in rounds 2 to 4.

The lesson for a brief: name the readers that already exist for each group, say that a table of places is not
a read, and ask for a test beside each claim about cost or input.

## 7. Owner check

Esc › Mods › Completionist checklist: the groups as collapsible rows with done counts, the three note rows
(Penance's unlock, the arena's counts, the lightning best streak), and gold marks on Primers XIX to XXII and
not on IV or XV. Scroll it with the mouse wheel and with the pad's right stick (the stick did nothing there
before this review). Open it, leave the Esc menu, play a little and come back: a dodge or a capture should show
in its note row. On the airship's destination screen, move the cursor and watch the card's title and rows:
Djose Highroad lists Primer XI; Mushroom Rock Road lists Rikku's weapon while it is not held; Bikanel Island
lists the second copies of Primers I, V and XIV and Rikku's crest and sigil; Mt. Gagazet lists Kimahri's crest
and Dark Anima; the Thunder Plains list Kimahri's weapon and Lulu's sigil; Lake Macalania lists Kimahri's
sigil; Baaj Temple lists Lulu's weapon; Guadosalam lists Lulu's crest; the Calm Lands list the pieces of Tidus,
Yuna and Auron and Dark Yojimbo; Macalania lists Dark Shiva; Zanarkand lists Dark Bahamut; Mushroom Rock Road
lists the Dark Sisters. On a late save the Aeons row should read 8 of 8 and Dark Aeons 0 of 8 until each is
beaten.
