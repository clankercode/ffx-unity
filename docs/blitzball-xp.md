# Blitzball EXP and levelling: how it works, and how to farm it

Reverse engineered on 2026-12-15 (lane B407) by reading the game's event scripts. Nothing here was measured
in a played match. Each claim has a source: `script, worker W entry E, lines`. The line numbers are those of
the `ffx script disasm` listing of the event in ffx-rust. "Unverified" marks what was not checked, or only
partly understood; the last section says what would settle each item.

## The short version

- EXP is paid per action in fixed amounts. It does not depend on the opponent, the score, the result, the
  minutes played, the team average, or the mode (League and Tournament pay the same).
- Every award is doubled when the player has Hi-Risk equipped, and the total is capped at 250 per player
  per match.
- Only the six players on the pitch earn EXP. The two bench players earn nothing.
- A player's EXP total is never reduced. A player goes from level L to L+1 when the total reaches
  `5L + 0.7L²`, rounded down. All 60 players share this curve. The top level is 99.
- Exhibition matches pay nothing once the story is past the Luca section (story progress above 582).

## Where the numbers live

| What | Save block offset | Type | Script variable |
| --- | --- | --- | --- |
| Match EXP, per squad slot | 0x140a | u8 x 16 | bltz0000 `v9`, bltz0201 `v14` |
| EXP total, per player | 0x1568 | u16 x 60 | bltz0201 `v35` |
| Level, per player | 0x13ce | u8 x 60 | bltz0201 `v13` |
| Team wins | 0x1566 | u16 | bltz0201 `v34` |

The file offset is 0x1ec plus the block offset (`upstream/ffx-rust/docs/formats/save.md`, lines 280-292).
Squad slots 0-4 are our field players, 5 our keeper, 6-7 our bench, 8-12 their field players, 13 their
keeper, 14-15 their bench.

## EXP per action

Every award in the match script is the same two statements. bltz0002 has the same 754 award stores, with
the Hi-Risk flag named `v234` instead of `v236`:

```
matchExp[slot] = matchExp[slot] + N * (1 + hiRisk[slot])
if (matchExp[slot] > 250) matchExp[slot] = 250
```

`hiRisk[slot]` is 1 when the player has Hi-Risk equipped, otherwise 0. The match starts with
`matchExp[0..15] = 0` (bltz0000 worker 0 entry 1; the store is at 3537). `N` is a constant per action:

| Action | N | Who gets it | Source (bltz0000) |
| --- | --- | --- | --- |
| Match start | 2 | both keepers | w0 e1, 3645 (slot 5) and the same for slot 13 |
| Pass completed | 1 | passer | 1360691 |
| Technique pass, tier 1 / 2 / 3 (Venom, Nap, Wither Pass) | 1 / 2 / 3 | passer | w2 e18, 24807-24983 |
| Shot attempted | 1 | shooter | 1337911 |
| Plain shot that scores | 2 | shooter | 1630994 |
| Technique shot that scores | 2 | shooter | 1472570 |
| Jecht Shot used | 2 | shooter | w2 e34 75934-76220, w2 e35 109557-109843 |
| Sphere Shot used | 1 | shooter | same |
| Invisible Shot used | 2 | shooter | same |
| Jecht Shot 2 used | 5 | shooter | same |
| Aurochs Spirit used | 5 | shooter | same |
| Venom, Nap, Wither Shot used, tier 1 / 2 / 3 | 1 / 2 / 3 | shooter | same |
| Technique tackle used, tier 1 / 2 / 3 | 1 / 2 / 3 | tackler | w2 e24 27597-27883, w2 e30 40615-40901 |
| Volley Shot | 3 | shooter | 1359709, 1440840 |
| Winning the ball in a defensive play | 3 | the player who takes it | 1346125 (trigger not traced) |
| Good Morning! triggers | 4 | the player | 1363734, 1373089, 1476186, 1485541 |
| Good Morning! triggers, other copy | 4 | the player | 1553790, 1563145, 1637632, 1646987 |
| Anti-X triggers (Venom, Nap, Wither, Drain) | 1 | the player | w2 e27 29549, 30434, 32383, 33044 |
| Anti-X triggers, other player worker | 1 | the player | w2 e28 35010, 36959, 37620 |
| Keeper catches a plain shot | 2 | keeper | 1634178, 1634371 |
| Keeper fumbles a plain shot | 4 | keeper | 1636377, 1636570 |
| Keeper saves a technique shot | 8 (4 + 4) when `v273 == 2` | keeper | 1552468-1552543, 1552728 |
| Keeper's Super Goalie triggers | 2 | keeper | 1469186 |
| Keeper's Anti-X blocks a status shot | 1 | keeper | 1351692, 1352577, 1353293 |

Notes on the table:

- A technique pays when its animation plays, whether or not it succeeds. The award sits after the
  animation call, before the success roll.
- A technique shot that scores should pay three times: use (1-5), attempt (1), goal (2), so Aurochs
  Spirit and Jecht Shot 2 pay 8 for a goal and 6 for a miss. One play was not followed through all
  three awards (unverified 13).
- A tier-3 technique pass that is completed should pay 3 + 1 = 4, on the same basis.
- Tackle tiers: Venom, Nap, Wither and Drain Tackle, each in three tiers.
- Anti-X and Super Goalie need a random roll and enough HP; each trigger then costs HP.
- Technique names are not in the scripts. Jecht Shot, Sphere Shot, Venom Shot, Wither Shot, Nap Pass 3,
  Nap Tackle, Wither Tackle, Anti-Venom 2 and Aurochs Spirit have the same numbers in FFXU's technique
  menu code and tests (`blitz_tech_menu.rs`, `BlitzTechMenuTests.cs`). The other names are unverified.
- The ball holder gets 1 in two places that the match brain picks with a switch on `v258` when
  `v164 == 0` (1346582-1346585, 1715252-1715260): 1346597 for 0 and 1440028 for 1. A third award of 3 to
  the ball holder sits at 1715851, after a look at the ball holder's technique slots (1715703). What
  triggers any of these was not traced, so when they pay is unverified.
- A plain shot with an exhausted shooter (the roll at 1335526-1335615 is 0) pays 1 and is then rushed.
  It needs a shooter with almost no EN left. Unverified how often it happens.
- A count of all 754 award stores finds further copies in the match brain (w36 e6): goals 1746729 and
  1905153, Good Morning! 1750345 and 1911791, Super Goalie 1743345, a keeper save 1826647, a catch
  1908337 and a fumble 1910536.

## What pays nothing

- Bench players. The workers for slots 6, 7, 14 and 15 have no code at all.
- Winning, losing, the score, and the score difference. The win counter (`v34`) is raised at bltz0201
  73297, 111246 and 115115, and no EXP is added there.
- The opponent's level, your team's average level, and the team level shown in the menu (wins / 5 + 1).
- Minutes played. EXP is per action only.
- Tidus. No award in the match script looks at the slot or the player identity. Not searched everywhere
  else (for example the team menus), so "no special case" is only true for the award code.
- Contracts. A contract runs down by one per match (bltz0201 40800); EXP is not touched.

## Hi-Risk, and the 250 cap

- Hi-Risk (script technique 56, in one of the player's five technique slots) sets `hiRisk[slot] = 1` and
  costs 180 HP at kick-off (bltz0000 3394-3424). It doubles every award the player gets, including the
  keeper's kick-off award.
- A player with less than 180 HP at kick-off is set to 0 HP and does not get Hi-Risk (3403-3409).
- While Hi-Risk is on, the player worker divides six per-player arrays by 2 (bltz0000 w2 e27, 34564-34609;
  the copy in e28 from 39140). They look like the values the player plays with, so a Hi-Risk player plays
  at half strength. Which array is which was not traced.
- The cap is applied after doubling. A player with Hi-Risk reaches 250 after 125 points of base actions;
  without it, after 250. No player can bank more than 250 EXP in one match.
- The 250 is per match, per player. It is not carried over: the next match starts again from 0.

## Match length, and game speed

- The half clock counts from 0 to 300 ticks, one tick every 15 game frames (bltz0000 1220886-1221357).
  The limit is set at 3634. A match is two halves: 9,000 game frames.
- If the game runs 60 frames a second, that is 75 seconds per half and 150 seconds per match, not counting
  menus and the team screen. The 60 Hz assumption is unverified.
- The clock is a separate loop, so it keeps running during animations and cut-ins.
- The clock only limits how many actions fit in a match. EXP is per action, so FFXU's x2 and x4 game
  speed does not change EXP per match; it makes the same match take half or a quarter of the real time.
  That is reasoning from the scripts being stepped per game frame, not a measurement.
- Story match only: with story progress 575 and `v17 == 0` the clock starts at 180 of 300 (3629-3631).

## League, Tournament, Exhibition

The mode is one save byte, 0x148e: `v32` in the team menu (bltz0200) and `v26` in the results event
(bltz0201). The menu lists League, Tournament, Exhibition, Tutorial, Team Data, Cancel, Reset Data, and
the switch on the menu's answer takes 0 to 6 in that order (bltz0200 37627-37655).

| Mode | Value | EXP for your players | Other things |
| --- | --- | --- | --- |
| League | 0 | yes | 10 rounds per season (bltz0200 25688-25694); the other fixtures are simulated |
| Tournament | 1 | yes | the other fixtures are simulated; draws are handled differently in the simulation |
| Exhibition | 2 | none once story progress is above 582 | see below |

- Exhibition: the results event copies the match EXP, then sets it to 0 for every slot when
  `story progress > 582` and the mode is 2, and skips the transfer (bltz0201 13576 and 16475).
  Before that point of the story, exhibition matches do pay.
- Your own match pays the same in League and Tournament: the transfer (16564-16610) has no mode test.

## Other teams' players

The fixtures you do not play are simulated (bltz0201, from 33041; the Tournament copy starts at 73631).
Per simulated shot the shooter gets 1; a goal adds 2 more; a save gives 2 to one of five defenders, picked
at random. That EXP goes straight into the player's total (37268). No cap was seen on this path.
Your own players' EXP comes only from the match you play.

## Levelling

- Transfer after a match (bltz0201 16534-16610) is an animation: it runs a little each frame while the
  player's match EXP is not 0. A step moves `need(level) - total`, or the rest of the match EXP if that
  is smaller, and never takes the total past 9999.
- Level-up (18978-18989): when `total >= need(level)` and the total is not exactly 9999, the level goes
  up by one. Level 99 is the ceiling.
- After a level-up the transfer goes on with the match EXP that is left (the jump back at 24471), so one
  match can raise a player by several levels. The "Matches needed" table relies on that.
- The EXP total is never reduced when the level goes up. `need(level)` is the total at which a player at
  that level moves up, not the cost of the single level.
- The curve (11302-11566, table `v151`, a float table of 240 entries, four per player) is the same for all
  60 players: `need(L) = int(5L + 0.7L²)`. The script adds in 32-bit floats and stores an integer by
  truncation, as ffx-rust models it (`crates/ffx-script/src/vm/mod.rs`, `store_float`).
- Rounding at L = 10, 20, 30 ...: in 32-bit floats the sum is the whole number or a hair above it (120,
  380, 780), so the truncating store keeps it. A build that kept more bits between the multiply and the
  add would get a hair below (119, 379, 779). The script VM in ffx-rust holds 32-bit words, so FFXU shows
  the whole number. Other builds are unverified.

| Level L | 1 | 2 | 3 | 5 | 9 | 10 | 19 | 20 | 29 | 30 | 49 | 50 | 69 | 70 | 98 |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| need(L) | 5 | 12 | 21 | 42 | 101 | 120 | 347 | 380 | 733 | 780 | 1925 | 2000 | 3677 | 3780 | 7212 |

Total EXP needed to be at a level, starting from level 1 with 0 EXP: level 10 needs 101, level 20 needs 347,
level 30 needs 733, level 50 needs 1925, level 70 needs 3677, level 99 needs 7212.

## Technique slots and stats

- A player gains one technique slot on reaching level 3, 7, 12, 20 and 30 (bltz0201 24342-24396; the
  second copy of the code at 40229-40259 sets the slot count by level).
- No table in these scripts says which technique is learned at which level. Learning comes from items
  and prizes, which these scripts do not cover. Unverified.
- Stats are computed at kick-off from per-player tables (bltz0000 storage 4, 240 floats, four per player:
  three constants and a type). By type: `c1*L + c0 - c2*L²`, `c1*L + c2*L² + c0`, or `c1*level + c0`.
  Results are capped at 99, and at 9999 for one stat, which is HP (bltz0000 418-425 and 946-953). No
  floor of 1 was found in that code. The constants differ per player and per stat.

## Edge cases

- Draw at full time in Tournament mode (mode byte 1), 0-0 included, with the save byte 0x1454 at 1: the
  match script sets the outcome byte 0x14b4 to 1 and goes to the results event (bltz0000 1222176-1222189).
  The results event shows "Overtime!" and returns to the team menu (bltz0201 32940-32969). So in a
  Tournament a draw is not a final result.
- In League mode (mode byte 0) that test fails and the outcome byte is set to 0 (1222202). A League draw
  ends like any other result.
- Overtime: the match is entered again. Kick-off sets every slot's match EXP to 0, so the EXP from the
  first two halves is probably lost. Unverified; do not test your luck with a draw while farming.
- Outcome byte 0x14b4 is set to 2 if the match ends while the state is "second-half kick-off"
  (bltz0000 1222211-1222213). The results event then does not count a win (bltz0201 73293, 111242,
  115018, 115111). What leads to that state at full time (a forfeit or a quit) was not traced.
- Quitting a match: the match EXP sits in the save block and is only turned into EXP totals by the
  results event, so a quit should bank nothing. Unverified.
- League draws in simulated matches are handled differently from Tournament ones (`v26 == 1` tests at
  36166, 44685, 53204). Not traced further.

## Strategies, ranked

The ranking is by EXP per action, because action durations were not measured. The second half of the
ranking (EXP per real minute) needs a timed match.

1. **Equip Hi-Risk on everyone who has it.** It doubles every award below. It costs 180 HP at kick-off,
   a player with under 180 HP does not get it, and a Hi-Risk player plays at half strength (see the
   Hi-Risk section). Weigh that against the doubled awards.
2. **Keep the ball and pass with technique passes.** A completed tier-3 technique pass pays 4, a plain
   pass 1. Passes are also the quickest way to give the ball to the next player.
3. **Shoot with the best technique shot the player has.** Aurochs Spirit and Jecht Shot 2 pay 6 per
   attempt and 8 per goal; a tier-3 status shot pays 4 per attempt and 6 per goal; a plain shot pays 1
   per attempt and 3 per goal.
4. **Tackle with technique tackles** when you lose the ball: 1 to 3 each, plus 3 if the play wins the ball.
5. **Let the keeper work.** A save of a technique shot pays 8, a fumble 4, a catch 2. This is the
   opponent's choice, not yours.
6. **Good Morning! and Anti-X** pay 4 and 1 when they trigger. They are passive.
7. **Rotate the bench between matches.** Bench players earn nothing in a match, so swap them in for the
   next one.

What to pick around the match:

- **Opponent:** the weakest team you can. EXP does not grow with the opponent's level, and a weak
  opponent lets you keep the ball and take more actions.
- **Mode:** League or Tournament. Exhibition pays nothing after the Luca section. A Tournament draw
  means overtime; see "Edge cases".
- **Players:** the six on the pitch with technique passes and a 5-EXP shot.
- **Game speed:** x4 in FFXU for the same EXP per match in a quarter of the real time.

### Matches needed

The cap is 250 per player per match. The other columns are example rates; which one a player reaches
depends on the techniques and on how the match goes, and was not measured.

| Target level | Total EXP | 250 a match | 120 a match | 60 a match | 30 a match | 12 a match |
| --- | --- | --- | --- | --- | --- | --- |
| 10 | 101 | 1 | 1 | 2 | 4 | 9 |
| 20 | 347 | 2 | 3 | 6 | 12 | 29 |
| 30 | 733 | 3 | 7 | 13 | 25 | 62 |
| 50 | 1925 | 8 | 17 | 33 | 65 | 161 |
| 99 | 7212 | 29 | 61 | 121 | 241 | 601 |

### Worked example

A League match against a weak team, at 60 EXP for each of five field players and 20 for the keeper:

- Team EXP per match: 5 x 60 + 20 = 320.
- Match time at 60 frames a second: 150 s at x1, 75 s at x2, 37.5 s at x4, plus menus.
- Team EXP per real minute of match clock: 128 at x1, 256 at x2, 512 at x4.
- One field player at 60 a match needs 121 matches for level 99: about 5 hours of match clock at x1,
  about 1 hour 15 minutes at x4, plus menus and the team screen between matches.

## Unverified, and what would settle it

1. **Action durations, so EXP per real minute can be ranked.** Time each action in one match (pass,
   technique pass, shot, tackle) with a stopwatch or a frame counter.
2. **What triggers the +3 "wins the ball" award** (bltz0000 1346125). Trace the match brain's state
   variable into that block.
3. **Overtime and the EXP from the first two halves.** Play a Tournament match to a draw, then compare
   the match EXP block (save 0x140a) and the totals (0x1568) before and after.
4. **Forfeit and quit.** Quit a match and read the same two blocks. Check whether the results event ran.
5. **Exhibition after Luca.** Play one exhibition match late in the story and read the totals.
6. **The rounding at levels 10, 20, 30 ... on other builds.** Read the "next EXP" value the team screen
   shows for a player at level 10, 20 or 30 (bltz0200 `v62`): 120, 380, 780 with 32-bit sums, one less
   with wider ones.
7. **Game speed.** Play the same match at x1 and x4 and compare the match EXP and the real time.
8. **Tournament length and prizes, and whether a new League season can be started at once.**
9. **The 250 cap on simulated matches** for other teams' players.
10. **Tutorial and story matches** (bltz0005, bltz0006): whether they pay EXP.
11. **Which technique is learned when.** Search the team menu and prize scripts for the learn tables.
12. **What triggers the ball holder's 1 / 1 / 3 awards** (1346597, 1440028, 1715851). Trace `v258`,
    `v164` and the code above 1715851 back to what sets them.
13. **That one play stacks the awards as the notes say**: a technique shot that scores getting use,
    attempt and goal, a technique pass that is completed also getting the +1. Each award exists; one
    play was not followed through all of them. Play one and read the match EXP block.
14. **Technique names** for the numbers FFXU's code does not list (2, 4, 6-10, 12-18, 20-22, 26-28,
    30-31, 33-37, 56). Open the technique screen on a developer save and read each number.
15. **What the keeper's 8 needs**: `v273 == 2` (1552468). Trace `v273` back to what sets it.
16. **Which six arrays Hi-Risk halves** (`v57` to `v67`). Trace their reads to the action code.

A cheap check of the whole table: play one League match with a developer save, read the match EXP block
at save 0x140a (16 bytes) on the results screen, and add up the awards above for what you did.
