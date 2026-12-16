land with follow-ups at 02760db54

# Review of lane B461 ui-polish-5 (review-and-fix, 2026-12-17)

Lane head reviewed: 4dcf32899, on the merged head 20e909873. Review head: 02760db54 on `lane/ui-polish-5`.
Nothing is pushed; the main tree is untouched.

## The six checks

1. **Next-page mark.** The lane's mark tests had never run: the lane's filter missed `MessagePages`, and on
   the lane head they failed ("beside a 22 pt body: 10 x 6 Expected: (10, 6) But was: (14, 8)", "the base's
   middle is solid Expected: greater than 240 But was: 227"). Fixed in 1bcdfd6c5: two test hooks
   (`FadeMoreForTest`, `MoreOpacityForTest`), the MessagePages tests, and a test that the mark's whole
   fade cycle allocates nothing. Where the mark sits (about 60 px right of the line end, B248's anchor) is
   not changed here; it is a follow-up.
2. **Stolen card.** Tests added in 07ee6e512 (ResultsStolenTests: the card's rows come from the spoils'
   height, a stolen item counts as a drop, a chest's exchange lists none of a battle's steals).
3. **Chest or battle.** 8f06b70d7: gil or drops make the results a battle's too, with tests. The snapshot
   has no surer word (the game's chest flag `g_AtelMenuOtakaraFlag`, 0x0132_70f0, is not in it, and the
   battle flag is already off while the results are on), so it stays a content rule. One case is left
   open, see the follow-ups.
4. **Held list, one height.** The list has one height from its top to its bottom in every live run since
   the first: 653.8 px on the lane head, 680.0 px on the review head, at the top, at row 14 and at the
   bottom. The first run's 646.3 against 652.5 px was read while the panel was still growing; the
   per-frame log of the next run showed the growth is real, and it came from the three causes below.
5. **Settings chip rows.** 07ee6e512 adds the PcMenuChoiceRow check that a row's name does not overflow
   its cell (LayoutReport).
6. **Self-test picture flip.** Not verified live by this review: no OpenGL player was run. By code only.

## Findings and fixes (one commit each, each test failing first on the lane head)

**A. The pointer resized the panel (5f43f0aa8).** The spoils row's target height counted the detailed
record's own detail (a stats line, a formula line when it has one, one or two ability rows). Live on the
lane head: the pointer on held row 2 grew the panel 695 -> 715 px in one frame and shrank it back.
EditMode, lane head's view and sheet: "with no pointer on the list the panel is 594.0 px; a pointer on a
row moved it by up to 21.0 px" (16:9 and 4:3). Now a hidden twin of the detail panel shows the tallest
case once per exchange, the Tick reads its height, and the slots under both inline details keep it: every
detail has the tallest one's height, whichever record is detailed.

**B. The panel grew after the held column was visible (b3ad05d6c).** The cross-fade into the exchange
started on its first frame, with the spoils height worked out from estimates, and the held list was read
while its column faded in. Live on the lane head: 653.8 -> 692.5 px after the cross-fade, with one last
+2.5 px at 3.02 s. EditMode, lane head: "from the frame the held column is whole (frame 17, panel 655.0
px) the panel does not change: it moved 38.0 px at frame 26". Now the exchange's first frame stages the
held column out of the row, unseen; the Tick reads the whole list at the column's final width and the
tallest detail, and only then starts the cross-fade; at its half the view waits until no animator that
can change the panel's height runs any more (at most 1 s), and the held column fades in at the final
height. EditMode on the fix: "the held column whole at frame 28, panel 740.0 px; worst change after it
0.00 px".

**C. The opening carried on after the panel was whole (f2278e36e).** Live on the lane head the results
panel grew 483.8 -> 575.0 px between 0.05 and 0.45 s and was whole on screen at 0.27 s (527.5 px): 47 px
of growth after it was fully opaque, so by the lead's rule it had to end by then. The cause is the party
rows that join after the results' first frame: their join is the only height animation at the opening
that is not snapped. EditMode with three rows joining late, lane head: "from the frame the results are
whole on screen (frame 15, panel 495.0 px) the panel does not change: it moved 21.0 px at frame 25"
(16:9, 4:3 and 16:9 at 162%). Now the fade-in waits, for at most 0.6 s, while anything that changes the
panel's height still moves. On the fix: "whole at frame 33, panel 474.0 px, worst change after it 0.00
px".

**D. The live self-test reads the panel's frames (02760db54).** It measured the panel once, after a fixed
wait, and so missed A, B and C. The view now keeps its last 2048 frames (panel height, the results'
opacity, the held column's opacity, the cross-fade's phase) in a fixed ring that allocates nothing, and
the self-test reads them: the panel must not change once the results are whole on screen, nor from the
frame the held column is whole; and it hovers every shown row and checks that nothing resizes.

## Tests and compile on the review head 02760db54

- The review's EditMode filter: 490 cases, 489 passed, 0 failed, 1 skipped (not this lane's). Before
  the new tests, on 07ee6e512: 483 / 482 / 0 / 1. The 7 new cases (A x 2, B x 2, C x 3) all fail on the
  lane head's view and sheet, and all pass on the fixes.
- Each fix's commit was run on its own files: 5f43f0aa8 2/2, b3ad05d6c 4/4; the files of f2278e36e are
  byte-equal to the ones the full filter ran on.
- `tools/unity.sh check`: "FFXU compile ok".

## Live runs (devsave 79, battle 17,0,1, 1600x900, headless through `tools/xleft.sh`)

On the review head, one run per look, run twice (before and after the commits), all four PASS:

- Remastered: "388 logged; results whole on screen from frame 110 (575.0 px), worst change until the
  exchange (frame 267) 0.0 px; held column whole from frame 307 (742.5 px), worst change after it 0.0
  px". Hover rule: "6 rows hovered, panel 742.5 -> 742.5 px, worst 0.0 px". Held list 680.0 / 680.0 /
  680.0 px at the top, row 14 and the bottom; panel 742.5 px at all three.
- Classic: "402 logged; results whole on screen from frame 110 (575.0 px), worst change until the
  exchange (frame 273) 0.0 px; held column whole from frame 315 (742.5 px), worst change after it 0.0
  px". Hover rule 0.0 px; list 680.0 / 680.0 / 680.0 px.

So the opening's growth is over before the panel is whole (575.0 px at frame 110, where the lane head was
whole at 527.5 px), nothing moves after the held column is visible, and nothing moves under the pointer.

Not done: no stills were saved. The self-test's `--gear-exchange-shots` wrote no picture that this review
could read (an unrooted folder lands under the player's own data, which the review may not open; a rooted
folder in the run folder stayed empty in a headless run). The evidence is the frame log.

Release 225 comparison: not run. Release 225's view was swapped in, but the lane's self-test and the
lane's tests use members it does not have, so it did not compile. By reading, c26524b84 has the same
detail-height terms and the same detail estimate, so A and B were there before this lane.

## Follow-ups

1. The next-page mark sits about 60 px right of the line end (B248's anchor).
2. A battle with no party rows, no gil and no drops (an aeon's alone that gives nothing) still reads as a
   chest's exchange: the snapshot carries no chest flag.
3. The fade phase is taken from the clock, not the clock's own phase; the mark's per-window texture is
   not released on teardown; the chip rows were checked at the review's sizes, not the owner's.
4. The self-test's picture flip on OpenGL was not run live.
5. The exchange panel is taller than before: 742.5 px against 695 px at 1600x900. The detail keeps the
   tallest detail's height, and the list fills the room that leaves.
6. The results' fade-in now holds while late party rows join (about 0.3 s in the EditMode case, at the
   opacity it had reached), and the held column shows about 0.15 s later than before: the cross-fade
   waits for the panel to stand still. Nobody has judged either by eye.
7. The frame ring costs four stores a tick while the results are open; it was not put in a benchmark.

## Owner check

Build with lane B461: win a battle with a full inventory (or devsave 79, battle 17) and look at the
results and the gear exchange.
- The results panel comes on screen at one size and never grows or shrinks afterwards.
- In the exchange, moving the pointer down the "Equipment held" list changes the text under the list
  only: the panel, the list and the two columns keep their size (the detail box has a fixed height, so a
  piece with few lines has room left under them).
- The exchange panel is a little taller than in the last build (about 47 px at 1600x900) and shows
  whole: nothing slides or grows after the held list has appeared.
- Scrolling the held list from top to bottom keeps one height.
- The results' fade-in can pause briefly at partial opacity while the rest of the party's rows join,
  then finish.
- Next-page mark (message text): its size and fade are tested; it still sits about 60 px right of where
  the last line ends.
