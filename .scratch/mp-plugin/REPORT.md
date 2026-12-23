ready 41c3ba5e9

# mp-plugin (B604): the bundled multiplayer mod, stage 2 (lobby)

Off by default in every build (`mod.toml`: `enabled = false`, `net = true`, `api = 58`).

## Exposed

- `mods/multiplayer/`: `main.lua` joins the parts and pumps the link; `lib/proto.lua` (protocol-2 messages),
  `lib/room.lua` (the room, settings, dropped channels), `lib/handover.lua` (who hosts; every offer declined, why 3),
  `lib/ffxu_announce.lua` (channel 0xF0), `lib/lobby.lua` (the window), `README.md`.
- The window: link state, name and colour (kept), room list, create (Wander, 2-8), join by code and password, members,
  leave. Co-op, Fiend Master and Hunt rooms are grey, "needs a later version".
- Peer rules (PLAN 4.5) kept: Wander only, no Pose capability claimed, channels 3, 9 and 10 dropped unread and never
  sent on, one sticky announce on 0xF0.

## Tests

- EditMode with the real relay on loopback (`tools/tests/net_relay_tests.sh "<filter>"`), on 41c3ba5e9: exit 0, 904 cases,
  903 passed, 0 failed, 1 skipped (needs FFX_GAME_DIR). 48 cases are `MultiplayerModTests`; one brings two lobbies
  together through the relay, over tcp and over ws.
- `tools/unity.sh build linux64` on 9e673f058: exit 0.
- Live on x-boss (hidden player, devsave 7, that build, loopback relay over ws, two `ffxmp-bot`s), exit 0: the mod
  connected, listed the bot's Wander room, joined it, showed "Yuna* Tidus", left, disconnected. Relay, bots and player
  were stopped by exact PID. The mod was switched on in a copy, for that run only.
- Pictures (not in git): `.scratch/mp-plugin/live/lobby-list.png`, `.scratch/mp-plugin/live/lobby-room.png`. Log:
  `.scratch/mp-plugin/live/mod.log`. The script is `live/live.sh` beside them.

## Frame cost

Target: under 1 ms with 8 members and a 64-room list. **Met by the mean and p99, not by every frame.**

| Where | Mean | p99 | Worst | Over 1 ms |
| --- | --- | --- | --- | --- |
| EditMode, 300 rooms, 64 shown (at most 1861 steps) | 0.022 ms | 0.255 ms | 0.398 ms | 0 of 200 |
| EditMode, room of 8 with poses (at most 5485 steps) | 0.037 ms | 0.194 ms | 1.191 ms | 1 of 1000 |
| Player, 2 rooms listed, connect included | 0.164 ms | under 0.70 ms | 31.395 ms | 6 of 783 |
| Player, room of 2 | 0.111 ms | under 0.30 ms | 5.910 ms | 1 of 962 |

- The EditMode rows are the last of four runs; earlier ones had single frames up to 4.3 ms (room) and 1.9 ms (list).
- The player's 31 ms frame came about 8 frames after the window opened and the link was asked for; its 5.9 ms frame was
  the first after the join. First-run work (JIT, building the window) would fit, but nobody measured the cause. A
  31 ms frame is a visible hitch: worth a look before the mod is switched on for players.
- The mod host did not stop the mod: a call under 20,000 steps is excused from its 2 ms limit.
- In the first live run the mod WAS stopped "over its 2 ms budget". That was the frame where the check's own driver
  sorted 900 timings. With the sort gone, the second run was not stopped. The cause was not measured separately.

## Choices worth a look

- A shared-battle room is left after 5 s when a member who was there at the join (or when its mode changed) has not
  announced FFXU. A player who joins later starts no wait: one desktop player could otherwise empty an FFXU room.
- The room list shows 64 rooms at most and says how many more there are.
- The window says why a room was left. There is no toast: the toast rule (ModdingToastFit) wants a fixed text.

## Not done or not verified

- The live build is from before the last merge of the three stage-1 lanes (41c3ba5e9). That merge has EditMode runs only.
- In the player nobody clicked a button or typed in a field: the check calls the functions the buttons call. The keys
  mp-text-input added last (Enter, Tab, Esc, pad) were not tried with this window.
- 8 members and 64 rooms were measured in EditMode only, not in a player.
- No desktop client was tried, only `ffxmp-bot`. No wss, no Windows player, no IL2CPP player.
- Presence, poses and hosting are later lanes. Channel 1 poses are received and counted as ignored.
- Settings from the relay are not measured against the 4096-byte limit when read, only when sent; the relay enforces it.

## Gaps in the stage-1 lanes

- mp-net: a mod gets no label for the relay, by design, so the window's server row can only say that it is the player's
  own. The Settings pages have no row for `NetworkRelay` (settings.json or `--net-relay` only).
- mp-bytes: `ffxu.json` cannot write back a list that holds a null, so a room's settings with one cannot be sent on
  unchanged (`room.write_settings` answers nil and why). A null at the END of a list is lost without a word: `[1,null]`
  goes out as `[1]`. Nothing here sends a room's settings back yet; the host lane will. A null sentinel would close both.
- mp-text-input: none found.
