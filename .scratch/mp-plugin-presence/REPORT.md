ready 4f185e200

# B605 mp-plugin-presence: players in one room see each other

## What is exposed
- lib/pose.lua: the Pose (channel 1, kind 1, 40 bytes) and its sender: at most 15 a second while something changes, one a
  second when nothing does, sticky. caps and caps2 are always 0, slot 255, key 0.
- lib/avatars.lua: one `ffxu.field.figure` a member; the avatar row in the window (Auto or one of seven, kept).
- lib/place.lua: the Place (channel 2, kind 10), sent on joining and on each room change; the members' cards show the
  place's name and "here". Display only.
- lib/room.lua: `room:open` and `room:newest`, for channels of which only a member's newest message counts.
- README.md: the presence section.

## Fix round 1 (notes, with every finding: .scratch/mp-plugin-presence/fix-1.txt)
- Poses, Places, figures and the window's drawing now count in the frame's work, and what finds no room waits. Before, 8 players
  and 8 who watch walking through a door together came to 23,779 steps in a frame, 26,007 after a 500 ms stall.
- Of the settings that wait, only the newest are read: a host sending them at the relay's limits no longer closes the link.
- Cards: "here" first and green, one line for the place, "Elsewhere" and "Unknown". Letters of names no longer get lost.
- mod.toml and the README say what is shown and what is sent.
- Kept: a member on Auto becomes the figure before when somebody ahead of them leaves. It is the desktop design's rule.
- Upstream, B600 mp-figures: a tag's line ends in the air over the figure's head. Not a leftover of the old avatar's height.
- Deviation from the fix plan: KEEPING 170 and DRAWING 4000, not the parent's values, which break the plan's own step limit.

## Commits
First round: 736c38c66 codec; 43d7aacfd sender; 4051db200 figures and avatar; e79ee0a7e places; 22a76a881 and 890d9b44f README.
Fix round: 30bc0ce56 texts; b3ef28926 the frame's work and the settings; c1f56cde6 cards and names; d05ee7f2f, 21edb19ce,
3c0535756 and 4f185e200 README costs. Merged: ffxu-dev 40888fd90, mp-plugin 23603e4e2, mp-field-read 661ab55bf, mp-figures c45b75985.

## Tests (tree of 4f185e200)
- `tools/unity.sh check`: exit 0, "FFXU compile ok".
- `tools/tests/net_relay_tests.sh` with the lane's filter, a loopback relay and the relay's presence vectors: exit 0,
  1129 total, 1128 passed, 0 failed, 1 skipped. The skipped one needs the game's folder. The filter is in .scratch/mp-plugin-presence/filter-fix.txt; check-test-filter.py: ok.

## Cost (x-boss, EditMode, 3000 frames a run)
Steps: at most 17,761 in one frame of any test, of the free 20,000 (the tests' limit is 18,000). Everybody walking: about 2,900 a
frame with 8 members, 4,800 with 8 more who watch. Time: 0.25 to 0.4 ms and 0.4 to 0.5 ms on average, p99 1 to 3 ms. Single
frames of up to 54 ms, cause not looked into (the reviewer saw at most 1.4 ms outside the editor).

## Live check (x-left, Remastered, relay and ffxmp-bot on x-boss's 127.0.0.1 through an ssh tunnel)
- Player built from 606618c34 (after it only README.md changed): 1280x720, devsave 7, three bots, two of them changing avatar.
  Window, cards, figures and tags are right. visual/runs/fix1-last-20261223-181729. Not in git.
- Player built from 76b9b903b: five more runs on tags and lines, two rooms, up to 1920x1080, listed in fix-1.txt.
- First round, player from d492ecb6f: our Poses and our Place reached a bot (room 70, "Besaid - Beach", caps 0, caps2 0).
- Every relay, bot, tunnel and player I started is gone (checked by PID).

## Not done, not verified
- No real desktop player: the bot stands in for one. No two FFXU players in this lane.
- Our own character did not walk in a live run, so 15 Hz is proved by the EditMode tests only.
- Live: no room change, no battle or scene, no link cut, no avatar click. This round's pictures are Remastered only.
- With 16 members at 10 fps and a host flooding settings, up to 481 messages wait for a while (151 after 55 s, where the test ends).
- Needs Runtime/: a filled chip, a brighter place line with a tooltip, tabs of equal width.

## For review
- Figures are played out by the relay's server_ms, not the Pose's tick: the desktop's tick counts poses.
- A Place goes out again when the same room's name is corrected; the brief says room change only.
- "here" follows a member's last Pose before their Place, since the relay keeps no Places for late joiners.
- "Typing" is a letter typed within the last 3 s. In a room this version has no text field, so the bit waits for chat.
