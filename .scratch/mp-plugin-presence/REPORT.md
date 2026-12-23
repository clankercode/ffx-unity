ready 9ae8b5060

# B605 mp-plugin-presence: players in one room see each other

## What is exposed
- lib/pose.lua: the Pose (channel 1, kind 1, 40 bytes) and its sender: at most 15 a second while something changes, one a
  second when nothing does, sticky. caps and caps2 are always 0, slot 255, key 0.
- lib/avatars.lua: one `ffxu.field.figure` a member; the avatar row in the window (Auto or one of seven, kept).
- lib/place.lua: the Place (channel 2, kind 10), sent on joining and on each room change; the members' cards show the
  place's name and "here". Display only.
- lib/room.lua: `room:open` and `room:newest`, for channels of which only a member's newest message counts.
- README.md: the presence section.

## Commits
736c38c66 codec; 43d7aacfd sender; 4051db200 figures and avatar; e79ee0a7e places; 22a76a881 and 890d9b44f README.
Parents merged one at a time, last: mp-plugin 3434982f0, mp-field-read (nothing new), mp-figures 2740898b4.

## Tests (tree of 4ba9ad72d; after it only README.md changed)
- `tools/unity.sh check`: exit 0, "FFXU compile ok".
- The brief's filter plus `|ModdingTests|WalkModelFigurePoseTests`: exit 0, 1024 total, 1008 passed, 0 failed, 16 skipped
  (15 need a relay, its vectors or a TLS peer; 1 needs the game's folder).
- The brief's filter alone does NOT pass check-test-filter.py: it leaves out three classes the parent lanes added
  (ModTextInputTests, RemoteFigureApiTests, WalkModelFigurePoseTests). The longer one passes. The brief's ran on
  d492ecb6f: exit 0, 461 total, 446 passed, 15 skipped.
- The relay's presence vectors: all 6 cases and 9 decode-only ones, read from FFXU_TEST_PRESENCE_VECTORS, not copied.

## Cost (x-boss, EditMode, 8 members, 3000 frames a run)
Mean 0.28 to 0.43 ms a frame, p99 1.0 to 3.1 ms, window open or shut: under the 1 ms mean. Single frames up to 38 ms, cause
not looked into. Steps: about 3,650 a frame; at most 18,476 of the free 20,000 in the floods. A first version came to
20,006 in frames that also drew the window; drawing now has a larger share of the work (DRAWING 3000 to 4500).

## Live check (x-left, devsave 7, room 70, player built from d492ecb6f)
Relay and ffxmp-bot on x-boss on 127.0.0.1; the player on x-left reached them through an ssh tunnel that listened on
x-left's 127.0.0.1 only. Script: live/pair.sh, a scratch copy of lane mp-pair's tools/mp-pair.sh.
- Run 1, our room, the bot joins: PASS. 10 Poses reached the bot, 40 bytes each, one a second (standing still). One
  decoded: room 70, x -316.25, y -9.04, z -469.38 (the leader's place), caps 0, caps2 0.
- Run 2, the bot's room, we join: PASS. Our Place arrived: room 70, "Besaid - Beach".
- Pictures: live/runs/20261223-162538-3386958/A.png (figure, name tag, window) and
  live/runs/20261223-162638-3415317/A.png and A-2.png (the figure further round its circle). Not in git.
- Relay, bot, tunnel and player of both runs are gone (checked by PID); my folder on x-left is removed.

## Not done, not verified
- No real desktop player: the bot stands in for one. No two FFXU players in this lane.
- Our own character did not walk in a live run, so 15 Hz is proved by the EditMode tests only.
- Live: no room change, no battle or scene, no link cut, no avatar click, Remastered only.
- The live player is older than the last merge (mp-text-input's focus rules came after it).

## For review
- Figures are played out by the relay's server_ms, not the Pose's tick: the desktop's tick counts poses.
- A Place goes out again when the same room's name is corrected; the brief says room change only.
- "here" follows a member's last Pose before their Place, since the relay keeps no Places for late joiners.
- "Typing" is a letter typed within the last 3 s. In a room this version has no text field, so the bit waits for chat.
