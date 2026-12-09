review blitz-radar-2: land with follow-ups
8550240b

# B175 blitz-radar-2 review (Opus medium, trial)

Reviewed the lane at 709211ab (report on 4cb1686f) and fixed one thing (8550240b). This file is committed on top.

## Findings

1. **Medium, fixed in 8550240b: a keeper who left his goal tilted the plot.** At `BlitzRadar.cs:218` (before the fix),
   `ResolveAttack` turned the plot by the raw vector from our keeper to theirs, in live x/z. Keepers do leave the line
   to block shots. In the B154/B167 logs they stay at x = 0, but nothing in the game holds them there. A keeper at
   (-300, -200) would have turned the plot about 21°, so the opponents' goal would no longer sit straight left. Every
   `bltz` script puts both goals on the game's z axis (x = 0, z ±580; game guide-map angle +π/2), so the turn is now
   snapped to the nearest axis: `ResolveAttack` → `SnapToAxis(ResolveRawAttack(..))` (`BlitzRadar.cs:220-227`).
   - The sign still comes from the keepers, so a swap of ends or `PlayerIsTeamB` still flips it.
   - Test: `AKeeperOffHisLineDoesNotTiltThePlot` (`BlitzTests.cs:294`), four cases: off-line keepers of both teams,
     swapped ends, Team B. It fails without the snap (x = 0.36 in case 1).
2. **Info: teams do not swap ends at half time.** The live x-boss log (lane run 20261209-152457) has 255 samples over
   both halves, kick-off and a goal. Slot 5 is always (0, -520, -580) and slot 13 always (0, -520, +580), except at
   the script's own set-up (slot 5 at +580 with slot 13 at the origin, 8 samples, kept by the fallback). The goal at
   u4161 ("キッパ　とれない！　ゴール！") put the ball at z -587, our keeper's end, and the score went 0-0 → 0-1 for
   the opponents. So our goal is -z, plotted right; theirs is +z, plotted left. That matches the owner's rule.
   The swap code costs nothing and stays.
3. **Info: `PlayerIsTeamB` is never set from game data.** It is always false: single-player FFX always gives the
   player Team A (slots 0-7, the native reader's doc), and the tutorial goes through its own `Tutorial` path (slot 5
   is the target keeper, worker 7 at z +580). That is right for this game; the field is only a seam for tests.
   Follow-up only if a mod ever lets the player control the other side.
4. **Info: left/right are not mirrored.** In the pictures (`after-xleft-16x9-remastered.png`, `after-xboss-half2.png`),
   the opponents' keeper (orange square) is at the left bar, ours (blue square) at the right bar. Opponents' heading
   arrows point left, toward our goal. `ScreenHeading` uses the same rotation as `Map`, and a test pins it.
5. **Size and clearance: OK.**
   - 16:9: 310 pt box, 300 pt plot. That is 1.42× the old 212 pt diameter (about 1.5× asked, 2.0× area). At
     1280×720, the box runs y 245-553, clear of the 3 stat rows (end y ≈ 210) and the TIME box (starts y 560).
   - 4:3 and 21:9: the same clearance in the pictures.
   - Classic keeps square corners and border.
   - Clearance at 5 stat rows is only covered by the layout test, not by a picture.
6. **Per-frame work: none added.**
   - `Cover` calls `ApplyLayout` every frame (`BlitzRadar.cs:320`), but it returns on an unchanged panel size before
     touching styles.
   - `DrawGoalBar` and `DrawNow` use only `Painter2D` calls and value types; the labels change only on new key values.
   - The repaint per game update is the same as before. Not benched (no real work added).
7. **Text findings: both confirmed, not FFXU's.**
   - `Msg Missing:bltz0002`: the B167 message census (`.scratch/landed/blitz-fixes/census/{en,jp}/bltz0002.toml`)
     has 68 of 68 `bltz0002` messages as the game's own placeholder in both languages.
   - Kana names: the devsave memcpy load skips the game's rename, and the run defaulted to `jp`. This matches B171's
     review and B152's (`おてたげ` and `ぅずさてつ` on devsave 12).

## Checks

- Before the fix (4cb1686f + report):
  - `tools/unity.sh check`: `FFXU compile ok`.
  - `tools/unity.sh test EditMode "Blitz|UiText|Message"`: 76/76 passed, 0 failed.
- After the fix (8550240b):
  - `tools/unity.sh check`: `FFXU compile ok`.
  - `tools/unity.sh test EditMode "Blitz|UiText|Message"`: 77/77 passed, 0 failed.
  - `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- Live x-boss, headless, 8550240b: `--devsave=24 --assume-focus --selftest-blitz --blitz-warp=62,0 --blitz-drill=0`: room 62 match reached, 111 match
  records to clock 115/300, 0 exceptions. Keepers: 93 records at (0, -520, -580) / (0, -520, +580) and 11 set-up
  records (slot 5 at +580, slot 13 at the origin, kept by the fallback). Stopped by me at 115 s, my instance only.
  No pictures in this run (no `--blitz-shots`): on the axis, the snap turns the plot exactly as in the lane's 20
  pictures. The first two tries were mine: `--mute` is refused on headless runs, and I left out `--selftest-blitz`.
- No sweep: only blitz UI code changed.

## Follow-ups

- The lane's self-test ends `FAIL (time out ...)` in the second half: the drill keeps playing until the run's time
  limit. It is a self-test timing matter (all match checks passed before it), not a radar bug. Worth a stop once
  half 2 has been pictured.
- `PlayerIsTeamB` has no game source (finding 3); wire it only if a mod adds play as Team B.
- A picture of the 5-stat-row case at 16:9 would back the layout test.
