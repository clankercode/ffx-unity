ready 9bc52c15c8c7ff2da795982df3db104cdf54095b

# mp-plugin (B604): the bundled multiplayer mod, stage 2 (lobby)

Off by default in every build (`mod.toml`: `enabled = false`, `net = true`, `api = 58`).

## Exposed

- `mods/multiplayer/`: `main.lua` joins the parts and pumps the link; `lib/proto.lua` (protocol-2 messages),
  `lib/room.lua` (the room, settings, dropped channels), `lib/handover.lua` (who hosts; every offer declined, why 3),
  `lib/ffxu_announce.lua` (channel 0xF0), `lib/lobby.lua` (the window), `README.md`.
- The window: link state, name and colour (kept), room list, create (Wander, 2-8), join by code and password, members,
  leave. Co-op, Fiend Master and Hunt rooms are grey; a line under the list says why. Rooms that can be joined come first,
  then by name and code. Notices stand under the link, above the list. When the relay goes, it names the room that went.
- Peer rules (PLAN 4.5) kept: Wander only, no Pose capability claimed, channels 3, 9 and 10 dropped unread and never
  sent on, one sticky announce on 0xF0.

## Tests

- EditMode with the real relay on loopback (`tools/tests/net_relay_tests.sh "<filter>"`, the lane's filter and
  `RemoteFigure|WalkModelFigurePose` for the merge), on 9bc52c15c: exit 0, 1210 cases, 1209 passed, 0 failed, 1 skipped
  (`ModdingTests.Api41EveryFieldResolves...`, needs the game). 146 cases are `MultiplayerModTests`.
- `tools/unity.sh build linux64` on 961bea3ea: exit 0. This lane changed only its Lua, tests and documents after it;
  the merge of ffxu-dev (mp-figures, runtime code) is not in that build and was run in EditMode only.
- That build with the mod files of c28d3760d (the same as this head's) on x-boss (hidden, devsave 7, loopback relay over ws, two bots): connected, listed
  both rooms, joined the Wander one, showed both members, and named the room when the relay was killed. Both looks, 1080p and
  720p. Pictures (not in git): `.scratch/mp-plugin/visual9/sheet-*.png`. Leaving a room live was last run on 9e673f058.
- Findings one by one: `.scratch/mp-plugin/fix-1.txt` to `fix-5.txt`.

## Frame cost

Target: under 1 ms with 8 members and a 64-room list. **The mean meets it; single frames do not always.**
On a loaded machine p99 comes near or over 1 ms (review 5: list 1.013 ms, room 1.200 ms), and a frame goes over when a
garbage collection falls in it. The player was not timed again after the fixes.

| Where | Mean | p99 | Worst | Over 1 ms |
| --- | --- | --- | --- | --- |
| EditMode, 300 rooms, 64 shown (at most 7168 steps) | 0.053 ms | 0.790 ms | 1.034 ms | 1 of 200 |
| the same in review 5, load average 12-15 (4944 steps) | - | 1.013 ms | 1.088 ms | 2 of 200 |
| EditMode, room of 8 with poses (at most 4119 steps) | 0.044 ms | 0.347 ms | 0.672 ms | 0 of 1000 |
| the same in review 5 | - | 1.200 ms | 96.795 ms | 16 of 1000 |

- The first and third rows are the run on 9bc52c15c. The list's most went from 4944 to 7168 steps: its last slice sorts it.
- Outside Unity review 5 found a collection in each of 5 frames over 1 ms (of 20,000; at most 3.71 ms). The 96.8 ms frame,
  and those of 31.8 ms and 2.562 ms in rounds 2 and 3, were not traced.
- Floods, in rooms of 8 and of 16, the relay's tables of pings included: at most 17,044 steps a frame in the tests, one
  sender at the relay's limits or a whole room at once, and 17,682 in 1,191 random mixes run outside the suite. A call under
  20,000 is never stopped for its time.
- A game that stood still for up to 120 s in a quiet room comes back with at most 11,256 steps in a frame (before: 42,078
  after 30 s in a room of 16, and the mod was stopped in some trials).
- One sender at the relay's limits does not fill the link's inbox at 10 fps or more. Several at once, or one at under 10 fps,
  can: the link closes with "inbox full" and the player is out of the room.
- Before the fixes a player had one frame of 31 ms near the first room list. Review 1 found 2 MiB allocated there by
  `ffxu.task`, which is gone; nobody has shown that this was the whole cause.

## Choices worth a look

- A room that is not Wander is left at once, unannounced, on joining or when its host changes the mode.
- A message over 8 KiB in a room, or over 128 KiB outside one, is dropped unread and only counted.
- During a flood the window is drawn once a second instead of five times.
- "Too fast" from the relay within 3 s of the announce sends the announce again: the relay does not say what it dropped.
- The room list shows 64 rooms at most and says how many more there are.
- The window says why a room was left. There is no toast: the toast rule (ModdingToastFit) wants a fixed text.

## Not done or not verified

- No flood and no stall was run in a player, only in EditMode. In a room of 16 the stall was tried without poses only.
- In the player nobody clicked a button or typed in a field: the check calls the functions the buttons call. The keys
  mp-text-input added last (Enter, Tab, Esc, pad) were not tried with this window.
- 8 members and 64 rooms were measured in EditMode only, not in a player.
- No desktop client was tried, only `ffxmp-bot`. No wss, no Windows player, no IL2CPP player.
- Presence, poses and hosting are later lanes. Channel 1 poses are received and counted as ignored.
- Settings from the relay are not measured against the 4096-byte limit when read, only when sent; the relay enforces it.

## Gaps in the stage-1 lanes

- mp-net: a mod cannot learn the relay's host:port, so the window's Server row cannot show it (visual reviews). The row now
  stands only before connecting, where it says whose choice the relay is.
  The Settings pages have no row for `NetworkRelay` (settings.json or `--net-relay` only).
- mp-bytes: `ffxu.json` cannot write back a list that holds a null, so a room's settings with one cannot be sent on
  unchanged (`room.write_settings` answers nil and why). A null at the END of a list is lost without a word: `[1,null]`
  goes out as `[1]`. Nothing here sends a room's settings back yet; the host lane will. A null sentinel would close both.
- mp-text-input: text a mod puts into a field that has a placeholder (`value`, `ffxu.ui.set`) is drawn in the placeholder's
  dim colour until the field has the keys. This mod goes round it: `field()` in `lib/lobby.lua` gives a filled field no
  placeholder. Other mods still have the fault, and their test only types into the field, so it does not see it. Test here:
  `AFilledFieldNeverLooksLikeAHint`; when the fault is mended, `field()` can always give its placeholder.
- Mod windows (no lane): cards end 5 px before buttons and fields; card chips are 11 px.
- `ffxu.task` costs 2 MiB each, for every mod.
- ModWindows (BACKLOG): `cards` end about 5 px short of the fields and buttons (its content has 4 px of padding on the right).
- ModWindows: a `text` item that is empty or only spaces has no height, so a mod cannot keep a line free for a message.
