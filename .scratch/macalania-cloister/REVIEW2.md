land with follow-ups
reviewed head 676b21628 (lane), merged with ffxu-dev at e6ff74807 and 51ef9ec06; review fix cb41b5dfd

# B268 macalania-cloister: independent review (Opus, medium)

## 1. The rule for all six cloisters

- The rule `unsolved_from <= story < done_story` is right. In mcyt0500 (room 239), the completion entry w35 e4 is
  guarded by `v0 >= 1542 && v0 < 1550` and writes 1550. Below 1542 the room is the way in, already solved. The game
  doesn't run the completion there, so neither should the skip.
- The other five cloisters' completion entries have no lower story guard: bsyt0100 w30 e5, klyt1000 w37 e4,
  djyt0600 w6 e6, bvyt1100 w56 e4 and dome0700 w39 e46. 0 is right for all five. Bevelle and Zanarkand have no solved
  walk-through before the trial, so no other temple needs a lower bound.
- A save made mid-trial (story 1542-1549) still gets the offer. The native window test checks the bounds of all six
  cloisters, and the live out-* packs at story 1545 showed the offer.

## 2. The way out

- In mcyt0500, w44 e4 is `MapChange(106, 1)` (Great Hall, entrance 1). The old step w45 e4 is `MapChange(80, 0)` (back
  to the antechamber). The skip now runs the chest, then w35 e4 (the game's own completion, which writes 1550), then
  w44 e4. Story 1550 is the value the game writes itself, not one we make up.
- The escape scenes after the skip:
  - In the Great Hall (mcyt0200), w35 e1's 1545..1552 arrival branch loads music 43 and runs w35 e9/e10.
    e10 arms the trigger line w47 (`req w47 e4`).
  - Walking over that line runs w47 e2 → w35 e11, which writes 1557. That is the start of the Seymour escape.
  - So the story carries on as in the game, once the player walks.
  - My 180 s linger after the skip held room 106, story 1550, with no error lines (shot linger-end.png: Tidus on the
    Great Hall stairs, guards in place). Nobody walked, so the run didn't reach 1557, and that is expected.

## 3. The Destruction Sphere choice

- When `unfinished_trial()` is None, `Machine::start` returns STOP_UNSAFE before any chest request or Run step. The new
  native test macalania_way_in_refuses_a_skip_and_leaves_no_record covers this. Live in-1530: "no offer shown in room
  239 (story 1530, unfinished=False)".
- An allowed skip takes the chest exactly once per visit (PrizeRecord (visit, room)).
  - Live out-clean prize run: items 39→40, "Prize taken: Luck Sphere · Trial skipped". The chest was requested once
    (w19 e2).
  - Live out-residue skip run: items 39→39, chest already empty (grey1=True), with no second take.

## 4. Tests

- Mutation: setting Macalania's `unsolved_from` from 1542 to 1530 made 4 native tests fail: every_trial_offers_exactly_in_its_unsolved_window,
  macalania_way_in_is_not_unfinished_and_way_out_is, macalania_way_in_refuses_a_skip_and_leaves_no_record and
  room_table_has_all_six_cloisters_and_exact_steps. The file was then restored.
- The Unity test AChoiceOnTheWayInDoesNotHideTheOfferOnTheWayOut passes `unfinished: false` in by hand on the way in,
  so it doesn't fail on the old CloisterRules. The `_dismissedVisit` reset is defensive (see the sub-review's
  finding 1). This is a follow-up, not a blocker.

## Findings

1. **Info: the lane's live proof stopped at the room change.** The lane never showed the Great Hall after the skip.
   Fixed in review with `--cloister-linger` (below). The Great Hall is stable at 1550 and the escape is armed.
2. **Low: AChoiceOnTheWayInDoesNotHideTheOfferOnTheWayOut doesn't fail without its change.** (sub-review finding 2,
   confirmed).
3. **Low (cosmetic): CloisterSites State() says "not yet open" at any story below 1542.** The other five cloisters say
   "not done" for the same state. (sub-review finding 3, confirmed)
4. **Info: no native test runs the exit step.** The table tests compare constants. The live runs are the proof.
5. No correctness bug was found in the lane's native or Unity changes.

## Fixes

- cb41b5dfd `CloisterSelfTest --cloister-linger=S`: after a prize or skip pass, the self-test keeps running for S
  seconds. It confirms plain messages, logs each room/story change ("ffx selftest-cloister linger: room A->B story X->Y"),
  takes linger-<room>.png and linger-end.png, then finishes with the final room and story. The timeout grows by S, and
  the stall check is off while lingering. This is test-only code.

## Checks (all on this worktree)

- `tools/native.sh clippy`: OK. `tools/native.sh test linux cloister`: 22/22.
- Native build + install: OK. `tools/unity.sh check`: OK (before and after cb41b5dfd, and again after the 51ef9ec06
  merge). `tools/unity.sh test EditMode "Cloister"`: 10/10 (XML total 10, passed 10), again after the merge.
- Player built at cb41b5dfd. Live on x-boss with the lane's edited stand-in packs, all rc=0, log-scan 0 errors:
  - out-clean, prize, linger 180 s: room 239->106, story 1545->1550, bits 0x07->0x0f, items 39->40; held 106/1550.
  - out-residue, skip, linger 60 s: room 239->106, story 1545->1550, bits 0x0f, items 39->39.
  - in-1530, no offer: PASS, unfinished=False.
- `tools/xleft.sh sweep 7 15 27` on x-left: 3/3 PASS, 3 exact map/update matches, median/worst 6.891/9.224.
- Both boxes cleaned (`clean --all` on x-left and x-boss). The review run folder is gone.

## Follow-ups

- Make AChoiceOnTheWayInDoesNotHideTheOfferOnTheWayOut drive the way-in half through CloisterSites/Unsolved (story
  1530), so it fails on the old code.
- Macalania State() label before 1542: say "not done" like the others, or "solved on the way in" only in 1530-1541.
- Optional native test that the exit step's worker is the MapChange(106, 1) worker (needs script data, so it may only
  fit a local census rather than a unit test).
- Optional: a self-test walk onto the w47 line to prove 1557. Owner check below covers it.

## Owner check

Macalania cloister skip, way out (save made after Seymour's sending scene, inside the Cloister of Trials, story
1542-1549):
1. Walk into the Cloister of Trials. The skip offer shows. Take the prize: "Prize taken: Luck Sphere · Trial skipped",
   one Luck Sphere is added.
2. You arrive in the Great Hall (not back in the antechamber). Walk down to the trigger. The Seymour
   escape scene plays as normal.
3. On a save from the way in (before the trial), no skip offer is shown in the Cloister.
