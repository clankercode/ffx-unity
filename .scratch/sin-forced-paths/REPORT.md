blocked 3b158fc1b

# B579 sin-forced-paths: blocked on where the direction comes from

Nothing is committed: I found no rule that provably gives the allowed direction, and the map draws
nothing it cannot source ("Nothing is guessed").

## Found (evidence in EVIDENCE.md)
- The walk mesh has no one-way flag. The map id word (260,110 triangles) is kind, encounter, effect,
  dictionary, water, sound, shade. The water bits are never set; links are asymmetric only as flat
  slivers, none in sins02.
- The engine crosses every linked edge both ways: `Sg_IdWalk`'s one height check has a slack of 300
  field units. Live on x-left (devsave 109): a leader walks down the bank by the chest
  (t184, t180, t183, t182) until an event takes control.
- The forced direction is event script. sins02 has four event line triggers (workers of type 2 with
  a line and no exits, already in the gamedata JSON): 17 low on the chest floor, 18 mid-slope (this
  bank), 19 and 20 (a second bank). Crossing 17 from the chest side took control and carried the
  leader up the whole bank to (-116.8, 0, -527.1); walking down crossed 18 at
  (-145.5, -14.9, -522.7). The owner's bank is climb-only: the reverse of the brief's "down but not
  up".
- Census (`tools/trigcensus.py`, `data/trigcensus.tsv`): 140 such lines in 57 events; 62 lie on
  steep ground in 25 events. Type-2 lines also carry story and exit triggers, so a line plus the
  slope cannot say which way is allowed, nor whether the place is forced at all.

## Blocker (owner or lead decision)
1. Fund a script reader first (recommended): a native pass over each line's trigger entries that
   finds the move or stop of the player and exports an allowed direction per line. The map lane is
   small after that; sins02 lines 17-20 are its test case.
2. Or accept an approximate rule: non-exit event lines on steep ground, the arrow toward the linked
   higher floor. That puts unverified arrows in about 24 other events.

## Not done
No reader, marker, tests, build or live map pictures. No checks to run: the tree is unchanged at
3b158fc1b. Lua session stopped; run folders removed on x-left and x-boss.

Owner pictures, read by a glm53-flash subagent:
`.scratch/owner-2026-12-14-h/reports/2026-12-14_2150_sins02/map.png` and `screenshot.png` (the full
ROOM MAP): one flat teal path, no height cues, five chests, the player near the chest up-left.
