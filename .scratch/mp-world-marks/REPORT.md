ready f07441155

# B602 mp-world-marks (mod API 62)

All four items are done and review round 1 is fixed. `ffxu-dev` is merged in up to 33340b875 (mp-net, mp-field-read).

| Commit | What |
| --- | --- |
| d583b5757 | Map markers: icons `player`/`ping`/`waypoint`, `heading`, `over_fog`, caps of 64 a mod and 128 together from API 62 |
| 6702c6ef8 | `ttl`: fades over the last second, then goes and frees its place |
| fe82baa5d | `ffxu.world.label{...}` with `:set{...}` and `:remove()`, 32 a mod |
| 9725040dd | docs/modding.md `## API version 62`, and a test that runs the page's own example |
| 98969d1df | Merge of `ffxu-dev`. One conflict, in ModHost.cs (`StopApi56` / `StopApi62`): both kept. `CurrentApi` stays 62 |
| ba4d1e878 | Merge of `ffxu-dev` with mp-field-read: both blocks kept, 59 before 62 |
| 483faf5af | A label has one size, shown or hidden: no flicker beside the HUD |
| 5d64ea89d | A label without `room` returns `false, why` while no room is known; the docs example uses `room_enter` |
| ab03e485d | Labels keep clear of mods' HUD groups; docs on older mods' limits and the 24 characters |
| d0580fbaf | Map look: coral pings, small rings, halo on "You", smaller close peers, a ring for a player without a heading, legend clear of the key hints |
| fd8062f1c | A ping's ring steps at 30 Hz; one projection for a heading |
| f07441155 | `--selftest-world-marks`, and labels stay hidden until the next room is drawn |

Every finding's disposition and test: `.scratch/mp-world-marks/fix-1.txt` in the worktree.

## Choices to check in review

- The three new icons stand exactly on their spot (the map's crowd spacing skips them) and are pinned to the minimap's
  rim by default.
- `ttl` runs on the host's clock, in real time: neither a pause nor the game's speed changes it.
- A 33rd label returns `false, why`. A marker past its cap raises an error, as API 37 already did.
- A label that would touch the HUD or a mod's anchored window is not drawn; it is never pushed aside.
- Labels fade over 0.2 s when control is lost (cutscene, talk). Every other reason hides them at once.
- Walls do not hide a label.
- Older mods keep 16 markers a mod and 64 together.

- Only a ping with a `ttl` pulses. At 1280x720 a legend with every entry wraps to two rows, because the key hints without
  their words did not free enough room.
- In the legend, the coral "Ping" is close to "Creatures" (255,150,120). The colour is the lead's ruling.

## Tests

All at f07441155, on the committed tree unless noted.

- `tools/unity.sh check`: exit 0, compile ok.
- EditMode, filter `ModWorldMarks|ModdingApi|Modding|ModNet|ModBytes|ModFieldRead|MapFog|RoomMap|MinimapMouse|HudAnimAvoidance|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`:
  exit 0, 981 total, 967 passed, 0 failed, 14 skipped. 12 skips are mp-net's (they need tools/tests/net_relay_tests.sh,
  not run), 1 needs a graphics device and 1 needs the game folder.
- `tools/check-test-filter.py`: ok, selects all 4 changed classes.
- `tools/unity.sh build linux64`: exit 0, built just before the commit from the same files.
- x-left, `--selftest-world-marks` with that player: exit 0, PASS. Labels: alpha 1 in the field, 0 in all 158 frames
  judged under the Esc menu, 52 of a room load and 445 of a battle, and 1 again in the new room. The first 2 frames of
  each state are not judged. A ping with `ttl = 2`: alpha 255, 127 at 1.5 s, gone at 2.5 s.
- x-left, `--map-shots` in Remastered and Classic: exit 0, `ffx map: PASS`. This player had the G1-G5 code; f07441155
  changed no map code.

## Frame cost

x-left (Radeon, Vulkan, headless, 1280x720), devsave 7, `--bench=field`, 20 s a run, player from 9725040dd, load 1-5 on
16 cores. Main-thread work minus waits; averages of the runs' own mean and p95.

| Mod | Runs | Mean ms | p95 ms | GPU mean ms | GC KB/frame |
| --- | --- | --- | --- | --- | --- |
| none | 3 | 4.302 | 6.748 | 3.234 | 1.64 |
| idle, with an update handler | 2 | 4.276 | 6.661 | 3.230 | 1.84 |
| 8 labels | 2 | 4.311 | 6.698 | 3.243 | 1.86 |
| 64 markers | 2 | 4.492 | 6.916 | 3.353 | 1.90 |
| 64 markers + 8 labels | 3 | 4.539 | 6.965 | 3.378 | 1.92 |

Both together cost +0.24 ms mean and +0.22 ms p95 against no mod. Nearly all of it is the 64 markers (+0.22 ms against
the idle mod). The labels' +0.035 ms is within the spread between runs of one kind (up to 0.045 ms). Most of the extra
GC comes with any mod that has an update handler.

After the fixes, the same bench with 64 markers, 3 runs each. In the second row stars stand in for the 16 pings.

| Mod | Mean ms | p95 ms | GPU mean ms | GC KB/frame |
| --- | --- | --- | --- | --- |
| 64 markers, 16 of them pulsing pings | 4.461 | 6.828 | 3.335 | 1.81 |
| 64 markers, no pings | 4.506 | 6.907 | 3.363 | 1.82 |

Pulsing pings add nothing measurable. The markers themselves still cost about 0.16-0.20 ms over the table's no-mod runs,
which were not run again. The gain on round 1's 4.492 ms is within the spread between runs.

## Pictures (not in git)

In `/data/projects/ffx-unity-wt/mp-world-marks/.scratch/mp-world-marks/pics/`, after the fixes:

- `fix1/minimap-both-zoom.png`, `fix1/room-both-zoom.png`: both looks. Coral pings, the small ring under the waypoint
  pin, the halo on "You", the smaller close peer, the ring of a player without a heading.
- `fix1/legend-both.png`: the legend with Ping, Player (arrow and ring) and Waypoint beside the key hints at 1280x720.
- `fix1/rings-check.png`: a ping with a `ttl` beside a still one.
- `fix1/shots-remastered/`, `fix1/shots-classic/`: the whole pictures.

From round 1, before the fixes: `map-shots/minimap.png`, `map-shots/room.png`, `marks1.png`.

## Not done or not verified

- The labels' fade in a cutscene, and `over_fog` in a fogged room: rule tests only. No devsave for either was to hand.
- The legend with all 15 entries: layout test only. Primer and One way were not on screen in the live pictures.
- While the room map opens, the narrower panel wraps the legend for a moment.
- No IL2CPP build.
- Two mods over the shared 128 cap were tested in EditMode only, and no real second player was involved.
- The "No encounters" panel over the room map's title is older than this lane and not touched.
