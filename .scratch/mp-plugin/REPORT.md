ready 99b7304f899c6bf177043f667fa080f4f3aa4cb3

# mp-plugin (B604): the bundled multiplayer mod, stage 2 (lobby)

Off by default in every build (`mod.toml`: `enabled = false`, `net = true`, `api = 58`).

## Exposed

- `mods/multiplayer/`: `main.lua` joins the parts and pumps the link; `lib/proto.lua` (protocol-2 messages),
  `lib/room.lua` (the room, settings, dropped channels), `lib/handover.lua` (who hosts; every offer declined, why 3),
  `lib/ffxu_announce.lua` (channel 0xF0), `lib/lobby.lua` (the window), `README.md`.
- The window: link state, name and colour (kept), room list, create (Wander, 2-8), join by code and password, members,
  leave. Co-op, Fiend Master and Hunt rooms are grey; a line under the list says why. When the relay goes, it names the
  room that went with it.
- Peer rules (PLAN 4.5) kept: Wander only, no Pose capability claimed, channels 3, 9 and 10 dropped unread and never
  sent on, one sticky announce on 0xF0.

## Tests

- EditMode with the real relay on loopback (`tools/tests/net_relay_tests.sh "<filter>"`), on 99b7304f8: exit 0, 1117 cases,
  1116 passed, 0 failed, 1 skipped (`ModdingTests.Api41EveryFieldResolves...`, needs the game). 142 cases are
  `MultiplayerModTests`.
- `tools/unity.sh build linux64` on 961bea3ea: exit 0. No runtime or native code changed after it, only this mod's Lua,
  tests and documents.
- That build with this head's mod files on x-boss (hidden, devsave 7, loopback relay over ws, two bots): connected, listed
  both rooms, joined the Wander one, showed both members, and named the room when the relay was killed. Both looks, 1080p and
  720p. Pictures (not in git): `.scratch/mp-plugin/visual7/sheet-*.png`. Leaving a room live was last run on 9e673f058.
- Findings one by one: `.scratch/mp-plugin/fix-1.txt` to `fix-4.txt`.

## Frame cost

Target: under 1 ms with 8 members and a 64-room list. **Met in EditMode; the player was not timed again after the fixes.**

| Where | Mean | p99 | Worst | Over 1 ms |
| --- | --- | --- | --- | --- |
| EditMode, 300 rooms, 64 shown (at most 4944 steps) | 0.038 ms | 0.438 ms | 0.453 ms | 0 of 200 |
| EditMode, room of 8 with poses (at most 4119 steps) | 0.046 ms | 0.351 ms | 0.727 ms | 0 of 1000 |

- The times are the run on 99b7304f8. Earlier runs had single slow room frames (31.8 ms in round 2, 2.562 ms in round 3);
  their causes were not looked for.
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

- mp-net: a mod cannot learn the relay's host:port, so the window's Server row cannot show it (visual review, major).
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
