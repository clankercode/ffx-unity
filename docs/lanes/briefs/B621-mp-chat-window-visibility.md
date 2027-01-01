# B621 mp-chat-window-visibility: Multiplayer chat window not visible when enabled

Owner report, build 304 (`b0d26c48`), Remastered, game speed 2×. Read only its text, screenshot, `map.png` and
`snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2027-01-01a/reports/2027-01-01_1727_omeg00/` — `omeg00` (Omega Ruins, map 258, connected to Wander
   room `WMJW` with 2 players, Multiplayer window open on left, no chat window anywhere on screen):
   > "for multiplayer, there's an option for the chat window, but when it's enabled i don't see it at all."

## What is known

- Relevant files:
  - `unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/lib/chat_ui.lua`
  - `unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/lib/chat.lua`
  - `unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/main.lua`
  - `unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/lib/lobby.lua`
  - `unity/FFXUnity/Assets/FFXU/Tests/EditMode/MultiplayerChatTests.cs`
- Inspection of `chat_ui.lua`, `chat.lua`, and `main.lua` shows why enabling the chat window option silently produces
  nothing:
  1. `chat_ui:menu()` exposes `"Show the chat window"` (default `chat_shown ~= false`), while `chat.settings()` exposes
     a separate Settings → Mods toggle `"Chat"` (`default = false`, off by default!).
  2. `main.lua:408` only sends the `CHAT` feature bit on `ffxu.net.connect{ ..., features = ... + (talk.on and CHAT or 0) }`.
     If the player turns **Chat** on in Settings → Mods while already connected, `talk.able` is still `false`, so
     `talk:turn(true)` returns immediately without enabling chat or informing the player that a reconnect is required!
  3. `chat_ui:draw()` and `chat_ui:due()` both hard-gate on `self.talk.granted`. When the player turns on `"Show the chat
     window"` (or turns on `"Chat"` while connected, or connects to a relay without chat), **nothing appears at all**: no
     chat window, no placeholder/status window, and no toast/hint explaining why (not connected, Chat off in Settings →
     Mods, reconnect needed, or relay does not support chat).
  4. Verify also whether there is any actual bug preventing `talk.granted` or `chat_ui:draw()` from showing even when
     Chat IS turned on before connecting to a relay that supports chat (check `Welcome` feature bit parsing, `talk:hello`
     / `talk:open`, `ffxu.ui.window("chat", ...)`, `show = "field"`, `remember = true` off-screen saved position, and
     `away = elsewhere(...)`).
- Bonus log warning spotted in `1727_omeg00/player-log-tail.txt` (verify & fix if trivial in `lobby.lua`):
  `[mod multiplayer] window 'lobby', item 'mode' (#16), tab 1: unknown field 'value'`

## Do

1. Audit the full chat lifecycle end-to-end (`Settings → Mods → Chat`, `"Show the chat window"` menu toggle, relay
   handshake `CHAT` feature bit, `talk.able` / `talk.granted`, `chat_ui:draw()`, window positioning/visibility, and
   `remember = true` clamping):
   - Fix any real bug that stops the chat window from showing when Chat is enabled and the relay supports it.
   - Fix the silent-nothing UX when the user explicitly toggles `"Show the chat window"` ON (or enables `"Chat"` in
     Settings → Mods) while `talk.granted` is false: either show a clean, compact Chat window explaining the exact state
     and one-click / clear next step (e.g. *"Not connected to a relay."*, *"Chat is off in Settings › Mods › Multiplayer
     (turn it on and reconnect)."*, *"Chat will start on your next Connect — Disconnect and Connect again."*, or *"This
     relay does not have chat enabled."*), OR surface clear immediate feedback + visible chat window so enabling the
     option is never a dead/invisible switch! (Prefer showing the actual Chat window with the clear status message and
     action hint when `self.shown` is true, and closing cleanly when `self.shown` is false — while keeping the default
     behaviour non-intrusive when the player has NOT turned Chat on and has NOT explicitly clicked "Show the chat window"
     — check existing `MultiplayerChatTests` invariants so Chat stays opt-in and sends zero chat traffic when off!)
   - Check the lobby log warning (`window 'lobby', item 'mode' (#16), tab 1: unknown field 'value'`) and fix it cleanly
     if it's a stray field on a tab item.
2. Add deterministic EditMode tests (failing first) covering:
   - Enabling `"Show the chat window"` when disconnected, when Chat is off in Settings, when Chat was toggled on while
     already connected (reconnect needed), and when the relay does not grant chat — verifying the player sees clear
     visible feedback/window instead of silence, AND verifying zero chat wire frames are sent when Chat is off.
   - Normal chat enabled + relay grants chat: chat window draws cleanly on field, persists visibility properly, and
     never opens off-screen.
   - Zero `unknown field 'value'` warnings from lobby window rendering.

## Checks

- `tools/unity.sh check`
- `tools/check-test-filter.py` then `tools/unity.sh test EditMode "MultiplayerChatTests"` (targeted; do not run the
  entire 60-minute suite)
- Live verification with local loopback relay (`127.0.0.1` only, NEVER `wss://ffx-relay.xk.io`) or live UI screenshot on
  `x-left` (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mp-chat-window-visibility`, developer saves only) proving the chat
  window is visibly rendered on screen both in the gated-state explanation and in active chat.
- `python3 -I tools/check-privacy.py`

## Not this lane

- Keep `mods/multiplayer` disabled by default (`enabled = false` in `mod.toml`) and keep Chat opt-in by default
  (`default = false`, zero chat frames sent when Chat is off).
- Do not touch PvP duels (`duel_ui.lua`) or cloth physics (`B619`/`B620`).
