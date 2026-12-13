ready 676b21628

# B268 macalania-cloister: report

The owner reported three things (build 152, save 290):
1. The skip was offered in Macalania's cloister on the way in, before Seymour.
2. "Skip + Destruction Sphere" chosen there did something early.
3. The skip did not work on the way out.

All three are fixed (commit 19d740298). Each fix has a test that fails without it. Live runs on x-boss pass on the new build.

## The real unsolved state (mcyt0500, room 239)

| Script entry | What it does |
|---|---|
| on load | If story < 1530, it sets story to 1530. This is the way in: the pieces are laid out solved. |
| `w32 e1` | Lays out the unsolved pieces only when 1542 <= story < 1550. |
| `w35 e4` (completion) | Runs only when `!v101 && 1542 <= story < 1550`, and writes 1550. |
| `w19 e2` (Destruction Sphere chest, Luck Sphere) | Has no story guard. |
| `w44 e4` | MapChange(106, 1): forward to the Great Hall (mcyt02). The escape goes on from there (`mcyt0200 w35 e11` writes 1557, then the road, room 153). |
| `w45 e4` | MapChange(80, 0): back to the antechamber (mcyt06). |

So the trial is really unsolved only on the way out, after Seymour: story 1542-1549. At 1530 (the way in) and at 1550 or later it is solved.

## Causes and fixes

1. **Offer on the way in.**
   - Cause: `unfinished_trial` was `story < done_story` (1550), so 1530 counted as unsolved.
   - Fix: `Trial.unsolved_from` plus `Trial::unsolved(story) = unsolved_from <= story < done_story`. One rule now decides the offer, the start and the record (`unfinished_trial`). Unity's TestHelper `CloisterSites` mirrors it (`UnsolvedFrom`, `Unsolved()`, state "not yet open").
   - Reproduced on old build 153 with in-1530.pack: `FAIL: offer unexpectedly shown (room=239, story=1530)`.
2. **Early "Skip + Destruction Sphere" on the way in.**
   - Cause: the chest has no story guard, so the prize request took the Luck Sphere at 1530 (c5c |= 0x08, 0x480 = 1). The completion step could never run at 1530, so the skip waited and ended STOP_LEFT. The save was left with the prize taken while the trial was still ahead.
   - Fix: `start` is refused outside the unsolved window (STOP_UNSAFE): no chest request, no step, no record. The visit counter still counts that visit, so the way-out visit is a new visit with its own offer.
3. **The skip on the way out.**
   - Cause: Macalania's exit step was `w45 e4`, the back door to the antechamber (room 80). A skip ended at 239 → 80 with story 1550, while a real play-through leaves forward through `w44` into the Great Hall (106), where the escape goes on.
   - Save 290 (room 80, previous room 239, story 1550, c5c 0x0f, 0x480 = 1) is exactly that back-door end. Old build 153 reproduced it from out-residue.pack: `skip ok: room 239->80 story 1545->1550`.
   - Fix: step 2 is `w44 e4`, and the TestHelper exit room is 106.
   - Also hardened (not a cause, review finding 1): Unity's `CloisterOfferState` kept the dismissed visit number when the native visit count restarted, which happens only on a game stop. The dismissed visit now resets when the count goes back.
   - With old build 152 on the way out, the owner also saw choice 1 greyed, because the chest had already been opened on the way in (fault 2).

## The rule: one window per cloister

The offer, start and record all use `unsolved_from <= story < done_story`, and `g_CurrentMapNo` must equal the trial room.

| Cloister | Room | unsolved_from | done_story | Why |
|---|---|---|---|---|
| Besaid | 122 | 0 | 164 | completion entry has no lower story guard |
| Kilika | 108 | 0 | 344 | no lower guard |
| Djose | 214 | 0 | 998 | no lower guard |
| Macalania | 239 | **1542** | 1550 | `w32 e1` / `w35 e4` need 1542 <= story < 1550; the room is set to solved (1530) on the way in |
| Bevelle | 306 | 0 | 2145 | no lower guard |
| Zanarkand | 320 | 0 | 2775 | no lower guard |

Macalania is the only cloister passed solved before it is played. Its value is in the native table, so the class is fixed in one place.

## Tests (each fails without its fix)

Mutation runs (`runs/mutate.sh`): each fix is undone in turn, the filter is run, then the file is restored with `git checkout`. Output is in `runs/mutate.out`.

| Fix undone | Run | Fails |
|---|---|---|
| unsolved window → old `story < done_story` | `native.sh test linux cloister` | `every_trial_offers_exactly_in_its_unsolved_window`, `macalania_way_in_is_not_unfinished_and_way_out_is`, `macalania_way_in_refuses_a_skip_and_leaves_no_record` |
| step 2 `w44` → `w45` | same | `room_table_has_all_six_cloisters_and_exact_steps` |
| Unity dismissed-visit reset removed, and CloisterSites without `unsolvedFrom: 1542` | `unity.sh test EditMode "Cloister\|TestHelper"` (13/16) | `AChoiceOnTheWayInDoesNotHideTheOfferOnTheWayOut` (restart half), `MacalaniaIsUnsolvedOnlyOnTheWayOut`, `TheSixCloistersMatchTheSkipsTable` |

The way-in half of `AChoiceOnTheWayIn...` takes native's `unfinished: false` as given. The native `macalania_way_in_*` tests are the regression tests for that answer (review finding 2; the test comment now says so, commit 676b21628).
After the review commit: `unity.sh test EditMode CloisterSkipTests` 9/9.

Gates on 19d740298:
- `tools/native.sh clippy` OK.
- `tools/native.sh test linux cloister` 22/22.
- Native build + install-unity OK.
- `tools/unity.sh check` OK.
- `tools/unity.sh test EditMode "Cloister|TestHelper"` 16/16.

## Live runs (x-boss, hidden, player 19d740298)

Packs are copies in the box run folder, with CRCs fixed by `.scratch/macalania-cloister/tools/fixcrc.py`:
- out-clean: room 239, story 1545, c5c 0x07.
- out-residue: the same, plus the early prize (c5c 0x0f, 0x480 = 1), as the owner's early choice left it.
- in-1530: the way in.

| Run | Result line |
|---|---|
| way out, out-clean, Skip + Destruction Sphere | `prize ok: room 239->106 story 1545->1550 bits 0x07->0x0f roomFlag=True fallback=False result='Prize taken: Luck Sphere · Trial skipped'` |
| way out, out-clean, Skip it | `skip ok: room 239->106 story 1545->1550 bits 0x07 fallback=False result='Trial skipped'` |
| way out, out-residue (prize taken early), Skip it | offer with choice 1 greyed (`grey1=True`); `skip ok: room 239->106 story 1545->1550 bits 0x0f` |
| way in, in-1530 | `PASS: no offer shown in room 239 (story 1530, unfinished=False)` |
| owner save 290 (copy) | `PASS: no offer shown in room 80 (story 1550, unfinished=False)`: done, nothing offered |
| Besaid stand-in (room 122, story 162) | `skip ok: room 122->103 story 162->164 bits 0x06 fallback=True result='Trial skipped'` |

The prize, item and story match RESEARCH.md for Macalania:
- Luck Sphere from `w19 e2`.
- c5c |= 0x08 and 0x480 = 1.
- Story 1550, then the Great Hall (106).

Items went from 39 to 40 with the prize and stayed at 39 with Skip it.

Old build 153, same packs, for contrast:
- in-1530: `FAIL: offer unexpectedly shown (room=239, story=1530)`.
- out-residue: `skip ok: room 239->80 story 1545->1550`.

Pictures, in `.scratch/macalania-cloister/shots/`:
- `out-clean-prize/panel.png`: the offer in the cloister.
- `out-clean-prize/end.png`: the Great Hall with "Prize taken: Luck Sphere · Trial skipped".
- `out-clean-skip/`, `out-residue-skip/`, `besaid-skip/`: panel.png and end.png each.

Save 290 is a done state (story 1550, already out), so on it the check is "no offer". The way out was run from packs at story 1545 made from the lane's own Macalania pack (B38), not from save 290.

Besaid: devsaves 7 and 8 do not reach Besaid's cloister (B44's report says so too), and the brief allows no other owner save. The Besaid run used a stand-in: the Macalania pack with its room words (0x40, 0xfa, 0x100) set to 122, story set to 162, and c5c bit 0x01 cleared. The game loaded it in Besaid's cloister, showed the offer, and the skip ended where B33's ended (122 → 103, 162 → 164, fallback=True).

## Sweep

`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/macalania-cloister tools/xleft.sh sweep 7 15 27` on x-left:
- 3/3 PASS; 3 exact map/update matches.
- 3/3 within 12/255.
- Median / worst mean RGB difference: 6.893 / 9.219.

## Review

Opus high (one subagent, read-only), `REVIEW.md`. Verdict: **land with follow-ups**. No correctness bugs.
- The reviewer reran native cloister 22/22 and clippy, and checked every script fact against `small-fixes/asm/mcyt0500.asm`:
  - way in: Great Hall → 239 ent 0 → `w45` → 80;
  - way out: 80 → 239 ent 1 → `w44` → 106;
  - no other cloister has a lower story guard.
- Finding 1 (low): the dismissed-visit reset is defensive, not a cause of the owner's fault. A player build never restarts native in the same process, and the old way-in and way-out visits already had different numbers. Taken: the causes above are the 1530 start and `w45`.
- Finding 2 (low): the way-in half of the Unity test passes on the old code. Taken: test comment (676b21628). The table above names the real regression tests.
- Finding 3 (cosmetic): CloisterSites shows Macalania "not yet open" at any story below 1542, including early game. The other five say "not done". Left as is: it is a dev-tool label, and docs/dev-tools.md describes it.
- Finding 4 (info): no native test runs the exit; the live 239 → 106 runs are the proof (kept above).
- Finding 5 (info): save 290 is past the trial, so "both choices on save 290" can't run. No offer there is right. The owner's save needs no repair: walk 80 → 239 (solved) → `w44` → Great Hall and the escape goes on.

## Files

- `native/ffx-unity-core/src/cloister.rs`: `unsolved_from`, `unsolved()`, `unfinished_trial`, the Macalania w44 step, and 3 new tests plus the table test.
- `unity/.../UI/Cloister/CloisterRules.cs`: the dismissed visit resets when the visit count restarts.
- `unity/.../Debug/TestHelper/CloisterSites.cs`, `CloisterWarp.cs`: the unsolved window, Macalania's exit 106, and the "not yet open" wording.
- `unity/.../Tests/EditMode/CloisterSkipTests.cs`, `TestHelperTests.cs`: new tests.
- `docs/dev-tools.md`, `docs/upstream/ffx-wasm-cloister-skip.md`: the window and the w44/w45 correction.
