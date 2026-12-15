ready c2cef720c8a4725b4091512942ea186e87388272

B407 blitz-xp: `docs/blitzball-xp.md` is written and committed. It was made by reading the event scripts
(bltz0000, bltz0002, bltz0200, bltz0201); no match was played.

Found:
- Every award is `matchExp[slot] += N * (1 + hiRisk[slot])`, capped at 250 per player per match. The N
  table (pass, technique pass, shot, goal, technique use, tackle, keeper saves, Good Morning!, Anti-X) is
  in the doc with its script lines. Hi-Risk doubles everything; only the six players on the pitch earn.
- Nothing is paid for the result, the opponent's level, minutes played or contracts.
- One curve for all 60 players: level L to L+1 at a total of `int(5L + 0.7L²)`; EXP is never subtracted;
  top level 99; technique slots at levels 3, 7, 12, 20, 30.
- A match is 9,000 game frames (two halves of 300 ticks, one tick per 15 frames).
- League and Tournament pay the same. Exhibition pays nothing once story progress is above 582.
- A draw at full time shows "Overtime!" and re-enters the match.
- Strategies ranked by EXP per action, with a matches-needed table and a worked example.

Unverified (each has a "what would settle it" line in the doc):
- The trigger of the +3 "wins the ball" award.
- Whether the EXP from two drawn halves survives overtime (kick-off zeroes it, so probably not).
- Forfeit and quit paths; the outcome byte value 2 and what leads to it.
- Action durations, so EXP per real minute is not ranked; the 60 Hz assumption for seconds.
- Game speed x2/x4: reasoned from per-frame stepping, not measured.
- Rounding at levels 10, 20, 30 ... (120 against 119).
- Tournament length, cap on simulated matches, tutorial and story matches, technique learning by level.
- Tidus: no special case in the award code; the menus were not searched.

Not done: the optional test. The FFXU reader takes a live script snapshot, not a record, so a synthetic
test would have proved little.

Scripts used (in `.scratch/blitz-xp/scripts/`): `fold.py`, `expr.py` (stack folding), `view.sh`, `flow.py`,
`vars.py` (variable tables and offsets), `reqs.py`, `techxp.py`, `awards.py`, `curve.py` (growth tables),
`xpdoc.py` (level table and matches needed). Evidence kept: `folded/` listings, `ebp/`, `text/`.
The Ghidra copy is deleted.
