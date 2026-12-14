ready 84f0e3c81

# B362 blitz-sleep-marker: report

**Cause.** The match record ("FXBZ" v2, 800 bytes) carried no status, so every marker took its team's colour
whether the swimmer was awake or asleep.

**Field (read-only).** Sleep is the Atel script variable `v95[slot]` of `bltz0000` (`v94` in `bltz0002`): a tick
countdown, not a bit. From the shipped script's disassembly and macro dictionary 26: it is set to 800 where
" falls asleep!" (entry 79) is shown (@30083, @1352128), counted down while above 0 (@1290591) and cleared after
" wakes back up!" (entry 78, @1363338); the game's own minimap swaps to marker 512 while `v95[slot] > 0` (@4800).
Not seen live: no sleep tech landed in the run, and guest writes are barred, so a real sleep awaits the owner
check. Other statuses are other variables (poison `v70`, `v226`, `v281`; wither `v71`-`v76`, `v233`): listed
only, not carried.

**Change.**
- ABI v3, 848 bytes: `800 u8[16] status` (0x01 asleep), `816 u16[16] sleep` ticks; v2's 800 bytes unchanged; size
  asserted on both sides; a v2 record is refused, never read as awake.
- Radar: the same marker and arrow at 65% of the team colour (about a third of its light, 3.6:1 or better on the
  pool), in both looks, normal again on waking.
- Lua `swimmers[i].asleep` and `.sleep`. `BlitzCards` left: its technique card shows only for a holder of ours
  under the game's Action Commands, which a sleeping player never has.
- `--blitz-sleep`: a direct-state drill (three live swimmers drawn asleep, then the game's state again).

**Tests that failed first.** Native `a_sleeping_swimmer_is_read_and_encoded_per_slot` and
`a_later_match_reads_sleep_from_its_own_numbering` (`native-red.log`); EditMode
`TheSleepBlockDecodesEachSwimmersStatusAndTicks`, `ASleepingSwimmersMarkerIsHisTeamColourDarkenedAndStillReadable`
and `WakingRestoresTheMarker` (3 of 3 on the skeleton, `unity-red.xml`). All pass now.

**Checks.** Native: `clippy` clean; `test linux` 819 passed, 0 failed, 4 ignored; `build` and `install-unity`
(installed plug-in identical to the built one). Unity: `check` ok; `test EditMode "Blitz"` 47/47; `Modding`
filter ok; Linux player built. Live (x-left headless, developer save 24, warp 62,0): `--blitz-sleep` PASS, slots
0, 8 and 5 darkened (`3e72a5`, `a5612e`) in both looks, every marker back after; box cleaned. `sweep 7 15 27`
exact, 3/3.

**Pictures** (not opened; `.scratch/blitz-sleep-marker/pics/`): `005-t.png` before, `006-sleep-remastered.png`,
`007-sleep-classic.png`.

**Left in `.scratch/blitz-sleep-marker/`:** `PROMPT.md`, the check logs, `live-player.log`, `pics/`.

**Owner check.** 326. **Blitzball radar: a sleeping player's marker is darkened** (B362 blitz-sleep-marker,
84f0e3c81). In a match, land a sleep tech (Nap Shot, Nap Tackle, Nap Pass): that player's dot goes dark and
brightens when he wakes.
