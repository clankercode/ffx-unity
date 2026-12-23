ready 6f055b358

# mp-net (B595), mod API 56: one link to a multiplayer relay

## What a mod gets
- `net = true` in mod.toml, plus Settings > Mods > "Allow network mods" (off by default; `--allow-network-mods` for one run).
- `ffxu.net.allowed()`, `ffxu.net.connect{ name, color, features }`, `link:send/poll/state/stats/now/close`, event `net_state`.
- The host owns the socket, TLS, framing, Hello, token, Ping, Ack, resume, resend ring and Bye, off the game's thread.
- The relay is `--net-relay=URL` or the saved `UserSettings.NetworkRelay`. No default. Automated runs take a loopback flag only.

## Choices
- `ffxu.net.allowed()` is an addition: a mod can grey its UI without trying to connect.
- `net_state` goes to the link's owner only, so no mod sees another's link.
- A bad `--net-relay`, or one without a value, is an error, never a fall back to the saved address.
- The WebSocket client is our own (`Net/NetWebSocket.cs`): Mono's `ClientWebSocket` cannot be stopped while a peer is silent.
- A link closed while resuming tries for up to 5 s to come back, only to say Bye.
- An operator's kick or ban closes the link; it does not reconnect by itself.
- `NetworkRelay` has no Options row yet: stage 2 decides the default and where it is typed.
- The protocol vectors are read from the relay checkout (FFXU_TEST_RELAY_VECTORS), not copied.
- One `connect` a second per mod. A `bad_message` error from the relay ends the link for good.

## Tests (6f055b358, after review 1; details in fix-1.txt)
- `tools/unity.sh check`: exit 0.
- `net_relay_tests.sh`, real relay on loopback, exit 0: 827 of 828 passed, 1 skipped (needs FFX_GAME_DIR). Filter:
  `ModNet|ModManifest|Modding|ModActionsView|ModsPageUi|SettingsChoiceGroups|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`.
  Includes the vectors, 3 cut connections each over tcp and ws with no frame lost or doubled, silent ws and wss peers,
  a Bye from a link closed while its connection is gone, and the token-not-in-log test.
- `--selftest-net` on x-boss, Mono and IL2CPP players: tcp PASS, ws PASS, self-signed wss refused PASS.

## Notes for the merge
- Without FFXU_TEST_RELAY_BIN the relay tests skip with a reason; run them with `tools/tests/net_relay_tests.sh`.
- `string.byte` gives 63 for a byte of 255 in the vendored Lua. Left to mp-bytes (API 57). When that lands, drop the
  "Reading bytes" paragraph of the API 56 section in docs/modding.md; `string.unicode` in its example keeps working.
- The event trace-name array in ModRuntime is now sized from EventNames (it was a fixed 32, and net_state is the 33rd).

## Not done, not verified
- A trusted wss link was only tried by hand on loopback, under the editor's Mono with a scratch CA: it worked. Not in the
  suite, not in a player, not against a real host (no internet host allowed).
- The operator's kick was tested against a scripted relay, not a real one.
- A name lookup has no time limit of its own; the link gives up on time, its thread ends when the resolver does.
- No Windows player.
- Resume was tested in EditMode over real sockets, not in a player.
- The Options row was tested in EditMode, not looked at on screen.
