land with follow-ups
reviewed head 20aa0274a19e78519f89668c38ce0a619bffa8b4

# Review of B407 blitz-xp: docs/blitzball-xp.md (medium effort, document review)

The lane head was f3f7af3d4. `ffxu-dev` was merged before the review (7201f8dbc) and once more at the end
(20aa0274a), because it had moved 40 commits meanwhile. The branch is 0 behind and 9 ahead of `ffxu-dev`.
No `docs/lanes/B407-*.md` brief exists on any branch, so the brief used was `.scratch/blitz-xp/PROMPT.md`.
Nothing was run in the game: every check below is a read of the listings and the data.

## What was checked, with counts

- Award census. A script listed every store into the match EXP array, in bltz0000 and in bltz0002.
  754 award stores in each. All 754 have the form `v9[slot] += N * (1 + hiRisk[slot])` and the clamp at
  250 right after; 0 awards without the clamp. N is only 1 to 5 (280, 228, 180, 26 and 40 stores). One store
  of 0 per script, the kick-off reset.
- The award table: 24 rows, 49 cited line numbers. Each single-line citation was opened and its amount and
  slot match. The technique-number-to-N mapping was re-derived for 6 player-worker entries (passes,
  tackles, shots, two copies each) and matches the table. The technique numbers agree with the ones in
  FFXU's technique menu code (Nap Tackle 29, Wither Tackle 32, Aurochs Spirit 60 and others).
- Hi-Risk: technique 56 in a player's five technique slots (0x1266), flag set at 3397, cost 180
  (3394-3424), doubling through `v236` in all 754 awards.
- Level curve: all 60 rows of the growth table read (c0 = 0, c1 = 5, c2 = 0.7, type 3). need(L) was
  recomputed in 32-bit floats in script order at 15 levels (1, 2, 3, 5, 9, 10, 19, 20, 29, 30, 49, 50, 69,
  70, 98): 5, 12, 21, 42, 101, 120, 347, 380, 733, 780, 1925, 2000, 3677, 3780, 7212. The doc's table
  matches.
- Rounding: with wider-than-32-bit intermediates the same sums give 119, 379, 779, 1999, 3779 at levels
  10, 20, 30, 50, 70. The ffx-rust script VM keeps 32-bit words and truncates at the store
  (`crates/ffx-script/src/vm/mod.rs`, `store_float`), so FFXU shows the whole number.
- Top level 99 (next EXP is 9999 at level 99, and a level-up needs a total that is not 9999). Technique
  slots at levels 3, 7, 12, 20 and 30. The transfer loop (bltz0201 16534-16610), the level-up block
  (18978-18989) and its jump back (24471).
- Match length: clock 0 to 300, limit set at 3634, one tick per 15 game frames (`WaitFrames 15` at
  1221357), so 9,000 frames for two halves. Story start at 180 (3629-3631).
- The 4 rows of the "Where the numbers live" table, against the variable tables and save.md.
- Mode byte, the 7-case menu switch, 10 rounds per season (bltz0200 25688-25694), the exhibition rule
  (bltz0201 13576 and 16475), the win counter and its 3 guards, contracts (40800), simulated-match EXP
  (37255-37268), the full-time outcome byte (bltz0000 1222176-1222213), the overtime text (bltz0201
  32940-32951), and the 4 empty bench workers (8, 9, 16, 17).
- Arithmetic: the matches-needed table (25 cells) and the 4 lines of the worked example recomputed by
  hand. All correct.
- Style: 0 lines over 120 characters, no home or outside paths, no game tables or text dumps.

## Fixes, one commit each

- 50e29b31b award table sources. The bltz0002 sentence was wrong (it names the same `v9`; its Hi-Risk
  flag is `v234`, not "one lower"). The kick-off zero store is at 3537, not in 3561-3650. Entry numbers
  corrected for shots (e34, e35) and the second tackle entry (e30). The keeper's 8 needs `v273 == 2`.
  The "dead code" note was false: that award is the `v258 == 0` case of a switch, and a second 1
  (1440028) and a 3 (1715851) to the ball holder were missing. Copies in w36 e6 listed. The source of
  the technique names named.
- 74c58ecc4 Hi-Risk. A player under 180 HP at kick-off is set to 0 HP and gets no Hi-Risk (3403-3409).
  Six per-player arrays are halved while it is on (34564-34609). Strategy 1 now says so.
- 8a94ba32a a draw goes to overtime only in Tournament mode, with save byte 0x1454 at 1
  (1222176-1222202). A League draw ends as a normal result. Strategy line and unverified item 3 follow.
- e9fc9444d the transfer is an animation that can raise a player several levels in one match. The
  rounding item named levels 9, 19 and 29, which show 101, 347 and 733; the question is at 10, 20, 30.
- 3fb69aeee stat caps cited (99 and 9999, lines given; no floor of 1 found). The stacking claims are
  marked as not followed through one play. Unverified items 12 to 16 added.

## Still unverified

Each has a "what would settle it" line in the doc. None of them blocks landing.

1. Action durations, so EXP per real minute is not ranked.
2. The trigger of the +3 at 1346125 and of the ball holder's 1 / 1 / 3 awards.
3. That one technique-shot goal, or one completed technique pass, passes all the awards the notes stack.
4. Overtime and the EXP of the first two halves; forfeit and quit; outcome byte 2.
5. Rounding at levels 10, 20 and 30 on builds other than FFXU's script VM.
6. Game speed (reasoned from per-frame stepping, not measured) and the 60 Hz assumption.
7. Tournament length and prizes, a new League season, and the cap on simulated matches.
8. Tutorial and story matches; technique learning; Tidus outside the award code.
9. Technique names for the numbers FFXU's code does not list, what `v273 == 2` means, and which six
   arrays Hi-Risk halves.

Not re-checked in this review: the stat formulas by type (only the caps), the note that a technique pays
when its animation plays, the Anti-X and Super Goalie roll, and the per-shot amounts of simulated matches.

## Follow-ups worth a small lane, none blocking

- Play one League match on a developer save, read the 16 bytes of match EXP at save 0x140a on the results
  screen, and compare with the table (the "cheap check" at the end of the doc).
- Trace `v258`, `v164` and `v273` if a complete list of what each play pays is wanted.

## Left in .scratch

The lane's listings, `ebp/`, `text/` and `scripts/`, plus this review's helpers in
`.scratch/blitz-xp/review/`: `census.py`, `jumps.py`, `whojumps.py`, `curvedata.py`, `technums.py`, the
superseded `awardcheck.py` and its outputs, and `checks.txt`. All ignored by git.
