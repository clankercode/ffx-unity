ready 43589f6d3

# mp-figures-polish: B600 follow-ups a to e

| Item | Commit | What changed | Failed before (new tests on the old behaviour) |
| --- | --- | --- | --- |
| a. late pose | 32ba9daf0 | The step back from a guessed place is eased over 100 ms, position and facing. A teleport, another room, or 60 units and more from the drawn place still snap. | 5 of 40; longest one-frame step 2.0, 4.0 and 7.3 units for a stop 150, 200 and 300 ms late, 6.1 for a turn |
| b. tags over covers | 9024616d0 | Tag opacity = 1 - cover: held black, the game's fade, the effects' fade, a closing menu's glass. | 2 of 37 |
| c. first room frame | e4441ceb1 | The stage runs after the mods (order 152, was 130). Hidden tags keep their size (new `RemoteFigureLabel.cs`). | 2 of 39 |
| d. scene gate | 91fc9f778 | The gate is reset from the moment the game takes a load until its cover goes. A load only asked for changes nothing. | 1 of 40 |
| e. crossing tags | b17171c08 | A tag is held beside the one it meets (48 px at most), then goes over or under it. Stacked tags swap at 6 units of depth (was 1). | 23 of 63; overlaps up to 15 px |

## Review 1 fixes
| Finding | Commit | What changed | Failed before |
| --- | --- | --- | --- |
| 1, major | bfae140bc | A figure not drawn for more than 400 ms (menu, battle, hidden) comes back at its true place. It used to slide there from its old guessed place. A late stop while drawn still eases over 100 ms. | 3 tests; first sample at x = 47.3 instead of -10 |
| 2, minor | this report | The cut of stacked tags is stated as intended, under "When a tag is cut". | - |
| 3, minor | 43589f6d3 | A moving tag no longer crosses the leader's head or a HUD area. | 28 tests; up to 20 px on the head in the reviewer's probe |

Red and green runs and probe numbers: `fix-1.txt`.

Cause of c, from a player with per-frame logging: poses passed on by a mod (order 150) were drawn in the next frame, and a
hidden tag had no size, so it came one frame after its figure. Details of every red and green run: `impl.txt`.

## Checks (tree of 43589f6d3)
| Command | Result |
| --- | --- |
| `tools/unity.sh check` | exit 0, "FFXU compile ok" |
| `python3 -I tools/check-test-filter.py "<filter>"` | exit 0, selects both changed test classes |
| `tools/unity.sh test EditMode "<filter>"` | exit 0: 227 total, 225 passed, 0 failed, 2 skipped |
| `python3 -I tools/check-privacy.py` | clean |
| `tools/unity.sh build linux64` | exit 0 at b17171c08; not built again after the review fixes |

Filter: `RemoteFigure|WalkModel|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`.
The 2 skipped are `WalkModelHairTests` that need `FFXU_HD_CENSUS_DIR`. The figures' zero-allocation tests passed.

## When a tag is cut
A cut tag goes from full opacity to none in one frame and fades in at its new place (about 0.15 s).
- **Stacked tags that change order: intended.** When one figure walks from behind another to in front of it, their tags swap
  places, and one is cut and fades in at its new height. Moving it there in view would draw it over the other tag.
- **Tags that pass sideways: never**, as long as the leader's head is not in the way. One is held beside the other, then goes over it.
- **At the leader's head: sometimes.** A standing tag squeezed between a passing tag and the head is cut once per pass; it was
  before the review fixes too. New with the fix of finding 3: a tag that passes the head at about 600 pixels a second or
  more can be cut once, where it used to cross the head.
- In a dense group: 8 cuts in 6 s for seven figures in circles (simulated before the review fixes).

## Seen live (hidden player on x-boss, Remastered; pictures in `live/`, not in git)
All of this was seen with the player of b17171c08, before the review fixes.
- Warp 70 -> 19: figures and tags are in the first frame that is not black (`warp-first2.png`), with a mod that passes poses on
  in every frame and with players who are already in the room.
- With the older test mod, which looks for the leader only 15 times a second, they came one frame later (`wp-first.png`).
  That is the mod's timing: the host has no pose for the room until then.
- Three figures passing each other: no overlap in 72 rendered frames looked at (`ci-tags.png`). The player ran at about 10 frames
  a second while taking pictures; 30, 60 and 144 are covered by the tests only.

## Known limits
- **Tags look brighter than the room during the fade.** With the room at 7% of its final brightness the letters are at 30%; at 48%
  they are at 73%. Opacity is 1 - cover as briefed, but the UI blends in linear light and the fade does not. Converting the
  opacity to linear should match them; not done, as it departs from the briefed rule.

## Not verified live
- The review fixes: coming back from a menu or a battle, and tags at the leader's head. Unit tests and probes only.
- a: a late packet over a real connection. b: the menu closing. d: loading a save made in a scene. All three are unit-tested.
- Classic look, high-detail models, tags at the screen's edge.
- Frame cost, on x-left or anywhere else.

`docs/modding.md` was out of scope: its "Tags" and "Playout" notes do not mention the 6-unit order margin or the 100 ms ease.
Its sentence that tags never lie on the leader's head now holds while they move, too.

Left in `.scratch/mp-figures-polish/`: `impl.txt`, `fix-1.txt`, `fix1-probe/`, `final-checks.txt`, the red and green logs, `live/` (sheets and scripts).
