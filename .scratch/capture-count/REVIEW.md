land with follow-ups
reviewed head 77272ae4b4c3e11cb9bbe858a9a0e4b986e16270

B452 capture-count: independent review (glm-5.4, medium; no picture was read). One hole found and fixed, and two
more commits that pin what the review checked. ffxu-dev is merged twice. The lane adds no API number: the mod API
stays at 32.

## Commits on the lane, oldest first
- `deebc594d`, `373bc6f17`, `0b6644229` (report): the implementer's, unchanged.
- `aca933e9e`: merge of ffxu-dev. It brought native changes, so the plug-in was rebuilt and installed.
- `705b2d2b9`: pin: a kind at ten or more is never worded.
- `8f9b23444`: fix: a kept place is the fiend's own, by its kind.
- `3a69fbc3b`: test: kept places start over with battle and room.
- `77272ae4b`: merge of ffxu-dev (no native change). Owner check 400 is now 407.

## Findings and fixes

### 1. Fixed, `8f9b23444`: a word could start where another fiend had stood
`373bc6f17` keeps each battler's last drawn place for 1 s, by battler number only. Inside that second, a fiend of
another kind listed under the same number and not drawn yet (one that joins a battle in the number a dead one freed)
was given the dead fiend's place, and a word for it started there. That is for every mod that floats words.

The class is a place keyed by a number that a battle reuses. The smoothed anchors above a battler were already
keyed by the battler's identity (B375's `OverheadAnchorSmoother`, `ModBadges.cs`: each slot keeps an
`IdentityHash`, and the anchor snaps when it changes). The kept places were new in this lane and were not.

Fix: a kept place remembers the kind drawn there (`ModBattler.MonsterId`), and answers only while no fiend of
another kind is listed under the number (`LastDrawnHeads.TryGet(battler, now, listedMonsterId)`). A 0 on either
side means none was read, a party member or an aeon, and the place still answers, as it does for a dying fiend.
`docs/modding.md` says so.

Fails before, on `aca933e9e` with the new test and the review's filter: 319 run, 318 passed, 1 failed,
`AWordForAFiendNewInASlotIsNotFloatedWhereTheLastOneStood` ("the new fiend was never drawn: nothing to float over",
expected False, was True). Logs: `logs/baseline.out`, `logs/base.xml`.

The other wrong-battler cases, read at `77272ae4b`:
- A summon: an aeon has its own number, below 20 (`BattlerInfo.FirstMonster`); fiends are 20 and up. Never a
  fiend's place.
- The battle ended: the flag's change forgets every place (`BattlePlaceFrame`), and `ffxu.float_word` answers
  false outside a battle (`ModHost.Api32.cs:73`). No word can start on a place that outlived its battle.
- A new battle inside the second: the same change forgets them. Battles the game chains without the flag dropping
  have the 1 s expiry and the kind rule.
- A dying fiend still listed under its own number and not drawn (the case the commit was written for): keeps its
  place (`AWordForAFiendStillListedAsItDiesAndNotDrawnStartsWhereItWasLastDrawn`).
- The lookup order is unchanged: this frame's drawn place, then the listed battler's own on-screen point (its own
  `X`/`Y` from this frame, never another's), then the kept place.
- Not tellable: two fiends of one kind in one number inside the second (follow-up 1).

### 2. `3a69fbc3b`: the battle and room rule is tested where it runs
The implementer's test covers `LastDrawnHeads.Clear()` itself. Nothing checked that the frames still call it: the
rule sat inline in `Screen2`. It is `BattlePlaceFrame(inBattle, map)` + `ForgetBattlerPlaces()` now, same rule.
New test `AKeptPlaceIsNotAnsweredAfterTheBattleEndsTheRoomChangesOrANewBattleBegins`, through
`BattlePlaceFrameForTest`: the room changes, the battle ends, a new battle begins in the room the last one was in.
Fails with the call site's clear removed (M4 below: "the room changed", expected False, was True).

### 3. `705b2d2b9`: pin for "more than 10"
The game counts a capture only while the kind is under ten (`ms_monster_capture`), so a kind never shows 11, and a
full kind has no badge, so it is never worded. `word_text(11, 10)` would read `CAPTURED 11/10`; the game cannot
reach it. The pin, `AKindAtTenOrMoreIsNeverWordedHoweverItsRowCountMoves`: a kind at 10 and one at 11 are never
worded whatever their rows do; only the kind under 10 is (20, `CAPTURED 10/10`). It is a pin: green before and
after. It has teeth: with the badge rule's `n < max` dropped, it fails ("a full kind has no badge"), and so does
B412's `AFiendSeenOnceIsNotTakenForACapturedOne` (M6: 31 run, 29 passed, 2 failed; `logs/mutations3.out`).

## The implementer's four tests of `373bc6f17`, each seen failing
They were never run on broken code. Each line below breaks one thing, runs `ModHudFloatWordTests`, restores the file.
Round 1 on `aca933e9e` (26 tests: B412's 19, the implementer's 4 and the review's first 3), `logs/mutations.out`.
Each line is run / passed / failed, then the implementer's tests that failed and how:
- M1, the grace never ends and a number with no slot is not refused: 26 / 22 / 4.
  - `LastDrawnHeadsKeepEachBattlersPlaceForTheGraceAndNoLonger`: "after that there is nothing to float over".
  - `AWordIsDroppedOnceItsBattlerHasBeenOffTheScreenLongerThanTheGrace`: "the grace is over".
  - `LastDrawnHeadsIgnoreANumberWithNoSlotAndATimeThatIsNotOne`: `IndexOutOfRangeException` in `Remember`.
- M2, the lookup of the code before the commit (the kept place is never asked): 26 / 24 / 2.
  - `AWordForAFiendThatLeftTheScreenAFrameAgoStartsWhereItWasLastDrawn`: "started, not dropped"
    (expected (1, 0), was (0, 1)).
- M3, `Clear` forgets nothing: 26 / 24 / 2.
  - `LastDrawnHeadsKeepEachBattlersPlaceForTheGraceAndNoLonger`: "the battle or the room changed: nothing
    is kept".

The fourth failure of M1 and the second of M3 are the review's hole test of finding 1; the second of M2 is the
review's "still listed as it dies" test. So all four of the implementer's tests fail on code that lacks what they
test. The two class-level tests later gained a fourth argument (the kind); their bodies are unchanged.

Round 2, the review's own tests, on `3a69fbc3b` (28 tests), `logs/mutations2.out`:
- M4, `ForgetBattlerPlaces` keeps the places: 28 / 27 / 1, the test of finding 2 ("the room changed").
- M5, the kind is not compared: 28 / 26 / 2,
  `AKeptPlaceAnswersForTheFiendDrawnThereAndNotForAnotherKindListedUnderItsNumberSince` ("a fiend of another
  kind is listed there, not drawn yet: the place is not its") and the hole test.

After every mutation the tree was clean again (`git status --short` in the logs).

## The count
By reading `main.lua` at `77272ae4b`, with the EditMode tests of the lane and of B412:
- First capture: `CAPTURED 1/10` (seen live).
- The tenth: `CAPTURED 10/10`. A kind under ten is badged, and its last slot's capture is worded.
- More than ten: never (pin above).
- Two of a kind in one hit, 5 to 7: 6/10 then 7/10, in battler order. The row owes a word for each capture past
  both the dying fiend's count and the last count a word named (`from = math.max(w.n, paid[row])`). With one slot
  left the second owes nothing and waits, harmlessly, for the battle's end. A kind captured twice in a battle has
  its word each time.
- By net or by ring: the same text. The setting only picks the effect's style (`word_spec`).
- A fiend that cannot be captured: no Capture weapon (the mod clears itself), a fiend the arena does not list, or a
  full kind: no badge, so never tracked, so no word. A fiend whose row filled while it was alive loses its badge and
  is not taken for a dying one.
- The word: 8 characters alone, 13 with `n/10` under ten, 14 at ten: inside the API's 16. The mod shows one
  language: the word and its settings are English whatever the game's language, so there is no longer form.

## Allocation and cost
- EditMode, `KeepingAndReadingTheLastDrawnPlacesAllocatesNothing`: 60 frames x 20 battlers, each kept and read: 0 B.
  By reading, the lane's per-frame work is one more field stored with each kept place (a struct copy into a fixed
  array) and a walk of the battler list only for a word whose battler is neither drawn nor on screen.
- Live, headless, B412's `--capture-cost=20` on x-left, 1280x720 Vulkan, about 5,300 frames a window, the mod off,
  on, off, on (the other bundled mods keep running). Run `20261216-143549-1097660`.

Time in ms, mean / p95 / p99 ("mods" is the host's whole mod frame, `ModRuntime.Tick`, where the lane's code runs):

| Window | mods | main work | render | GPU |
| --- | --- | --- | --- | --- |
| off-1 | 0.093 / 0.114 / 0.149 | 2.497 / 3.397 / 3.838 | 1.139 / 1.409 / 1.481 | 2.168 / 2.185 / 2.196 |
| on-1 | 0.127 / 0.157 / 0.189 | 2.532 / 3.393 / 3.833 | 1.163 / 1.416 / 1.482 | 2.165 / 2.182 / 2.191 |
| off-2 | 0.091 / 0.111 / 0.137 | 2.464 / 3.332 / 3.682 | 1.128 / 1.403 / 1.476 | 2.169 / 2.186 / 2.194 |
| on-2 | 0.125 / 0.156 / 0.182 | 2.517 / 3.402 / 3.845 | 1.115 / 1.402 / 1.489 | 2.167 / 2.184 / 2.193 |

Bytes a frame, mean / p95 / p99 (the frame GC column is the whole frame, outside the mods' counter):

| Window | mods alloc | frame GC alloc |
| --- | --- | --- |
| off-1 | 0 / 0 / 0 | 653 / 1872 / 1872 |
| on-1 | 0 / 0 / 0 | 1345 / 1872 / 1872 |
| off-2 | 0 / 0 / 0 | 638 / 1872 / 1872 |
| on-2 | 0 / 0 / 0 | 1327 / 1872 / 1872 |

With the mod on the mod frame is +0.034 ms a frame, main work +0.04 to +0.05 ms, GPU flat. Time between
frames, beside it: 3.7-3.8 ms mean, 4.4-4.5 p95.
- Not measured: the mod's cost against a build from before the lane (the implementer did not measure it either).
  The lane's own per-frame addition is one kind stored with each kept place and one comparison per lookup.
- The frame GC column: about 0.7 KB a frame more with the mod on. It is not the lane's. B412's own landed
  evidence shows the same before this lane existed (mod on 1,946-1,978 B a frame against 875-915 B off, mods
  alloc 0 B: `.scratch/landed/capture-float/capture-helper/live-cost-cap.player.log` and `-nocap.player.log`),
  and the lane changes nothing outside the mod frame (its runtime diff is `LastDrawnHeads.cs`, `ModRuntime.cs`,
  the self-test and the mod). See follow-up 2.

## Checks, on `77272ae4b`
- `tools/unity.sh check`: `FFXU compile ok` (14:31).
- EditMode, the review prompt's filter (`REVIEW-PROMPT.md`; 321 run, 321 passed, 0 failed, 0 inconclusive,
  0 skipped, `logs/final.xml`).
- Native: `tools/native.sh build linux` (release, 39 s) and `tools/native.sh install-unity linux` ("built at
  77272ae4b"). The native tests were not run: the review changed no native code, and the merged native changes are
  ffxu-dev's own.
- Player: `tools/unity.sh build linux64`: "Succeeded (0 errors)".
- Live, x-left, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/capture-count-review`, player synced from `77272ae4b`,
  developer save 7, battle 3,0,0, one job at a time under `nice -n 15` (`logs/live.out`):
  - Windowed `--capture-kill`, run `20261216-143525-1082055`: exit 0, `log-scan: ok`, `ffx selftest: PASS`.
    "kill: a fiend died: battler 20 gone from the list; arena row 59: 0 -> 1; words started 1, dropped 0"; "word
    'CAPTURED 1/10' seen over battler 20 (Ring) ... x=1073 y=481 reach=144 px on the 1636x900 canvas; the battler
    now: gone from the screen; where it was last drawn 0.02 s ago: head=(1182,319) centre=(1073,481)". GPU others
    0.6% on average, 1.0% at most.
  - Headless `--capture-cost=20`, run `20261216-143549-1097660`: exit 0, `log-scan: ok`, PASS, the table above.
- An earlier run of the filter on `8f9b23444` (321 of 321) ended with the suite's `RealDataIsolation` TearDown
  inconclusive: another live player was writing under the real data folder (`mod-data/smart-autobattle/logs/`) while
  the tests ran. Not from the change; the final run shows no such notice (`logs/fix2.out`).
- The mutation run M6 (14:52) compiled and ran on a tree that was then restored; the tree of every other check is
  `77272ae4b` itself.
- Not run by the review: the full EditMode suite (the rule is to test what was touched), the net style live (the
  implementer's net run passed and the review changed nothing in the style), any count but 1/10 live, two of a kind
  in one hit live, the sweep.

## Follow-ups
1. Two fiends of one kind in one battler number inside the grace cannot be told apart: a word for the second,
   asked before it is first drawn, starts where the first stood. To tell them apart needs a per-number generation,
   or an identity like the smoother's `IdentityHash`, kept with the place. Rare: the second must die captured
   before its first drawn frame, and the hit must land inside a second of the first fiend's death.
   Related, by reading and not reproduced: a capture the badge did not see (the mod loaded or reloaded a
   refresh before the kill) is not counted, so the next word can name a count one lower than the arena's.
2. With the capture-helper on, the whole frame allocates about 0.7 KB a frame outside the mods' counter (the mods'
   own frame is 0 B). Older than this lane: B412's evidence shows about 1 KB. Where it goes was not found; the
   candidates are the badge and label drawing of B375 and B412 (`ModHudView`), which this lane does not touch.
3. Float words are centred on their battler's canvas point and are not kept inside the canvas
   (`DrawFloatWord`, `ModHudView.FloatWords.cs`). B412's code. The lane's word is wider (284 px for
   `CAPTURED 10/10` on the 1600x900 canvas, the implementer's figure), so a fiend near a side edge is more likely
   to show a cut word. Not seen in any still.
4. The grace is 1 s of real time (the implementer's follow-up 2): a hitch longer than that between a fiend's last
   drawn frame and the mod's word still drops the word. The hit's first frame still loads its sound banks
   (their follow-up 4).
5. Owner check 407 asks for the count in play. Only `CAPTURED 1/10` was seen live, by the implementer and by this
   review. The tenth, two of a kind in one hit, and a kind past ten are EditMode only.
6. Two nits in B412's self-test, not changed here: `--capture-cost`'s line prints mod windows as `labels`
   (`mods.WindowsShown`), so it reads `labels 0` while two badges are drawn; and in this review's windowed run the
   four stills came about 1 s later in the word's life than in the implementer's (word ages 1.18 / 1.40 / 1.83 /
   2.73 s against 0.17 / 0.38 / 0.82 / 1.72 s). Both runs log `Framerate = 29.97 fps` lines around the kill, so
   that is not new with the review's commits.
7. `REPORT.md` cites owner check 400; it is 407 after the second merge. `ModRuntime.cs`'s class-opening brace is
   not indented: ffxu-dev's own, left alone.

## Stills for the lead
Not read by the reviewer (glm-5.4). From the player built at `77272ae4b`, windowed run `20261216-143525-1082055`,
in `.scratch/xleft/review-shots/`:
- `capture-captured-1.png`: word age 1.18 s, alpha 1.00.
- `capture-captured-2.png`: word age 1.40 s, alpha 0.99.
To check: `CAPTURED 1/10` whole, centred where the Piranha stood (x=1073 y=481 on the 1636x900 canvas), over no
other element. The implementer's own stills of `373bc6f17` are still in `.scratch/xleft/capture-shots/`
(`win-`, `net-`, `head-` sets).

## Left in the worktree, and what was cleaned
- `.scratch/capture-count/` (4.2 MB): the prompts, `REPORT.md`, this file, the implementer's scripts, the review's
  scripts (`rstage.sh`, `rxml.py`, `rmutations*.sh`, `rchain.sh`, `rlive.sh`) and `logs/` (every check, test,
  mutation, build and live output with the result XMLs cited above).
- `.scratch/xleft/` (18 MB): the player logs of the implementer's eight runs and the review's two, and the stills.
- `.build/player/linux64`: the player from `77272ae4b`. It goes with the worktree.
- Cleaned: on x-left the review's folder `/data/shared/ffxu-runs/capture-count-review` (298 MB,
  `tools/xleft.sh clean --all`), and the implementer's `capture-count` folder was already gone; on x-boss the lane
  has no run folder (`/data/shared/ffxu-runs/` holds no `capture-*` folder on either box). Locally the review's PID
  files and its copies of edited files. No job of the review is running.
