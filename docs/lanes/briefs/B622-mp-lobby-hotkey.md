# B622 mp-lobby-hotkey: Hotkey to toggle the multiplayer window

Owner report, build 305 (`138a753b`), Remastered, game speed 2×. Read only its text, screenshot, `map.png` and
`snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2027-01-01b/reports/2027-01-01_1856_omeg00/` — `omeg00` (Omega Ruins, map 258, Mods menu showing
   `Show the chat window` and `Show the multiplayer window`):
   > "We should give the 'show multiplayer window' option a hotkey to toggle it too. maybe next to the chat hotkey
   > whatever that is."

## What is known

- Relevant files:
  - `unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/lib/lobby.lua` (`lobby:menu()`, `lobby:toggle()`)
  - `unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/lib/chat_ui.lua` (for reference: `KEYS = { "Slash", "L", "N", "B" }`)
  - `unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/main.lua` (`ffxu.on("key", ...)` dispatch)
  - `unity/FFXUnity/Assets/StreamingAssets/mods/multiplayer/README.md`
  - `unity/FFXUnity/Assets/FFXU/Tests/EditMode/MultiplayerModTests.cs`
- The chat hotkey binds the first free key from `{ "Slash", "L", "N", "B" }` (`/`). On a standard QWERTY layout,
  `Period` (`.`) is right next to `Slash` (`/`) and `Comma` (`,`, ping), and is currently unused across FFXU and bundled
  mods. Use a clean fallback list starting with `"Period"` (e.g. `{ "Period", "Backslash", "O", "K" }` — verify none
  collide with core FFXU / common mod defaults).
- Keep the menu item checkbox in sync whenever the hotkey toggles the window (call `lobby:menu()` or update the toggle
  state cleanly so Esc › Mods always reflects open/closed state, and show the bound key in the menu description/hint
  just like other bound multiplayer actions).

## Do

1. Bind a toggle hotkey for the multiplayer window when the multiplayer mod loads (`ffxu.keys.bind("lobby", key, ...)`
   with fallback list starting at `"Period"` — `.` right next to `/` chat).
2. Wire `"lobby"` in `main.lua`'s `ffxu.on("key", ...)` handler to toggle the lobby window and keep the `"Show the
   multiplayer window"` menu checkbox in sync (respecting typing/focus rules if needed — `ffxu.keys` already suppresses
   keybinds while typing in text fields, verify!).
3. Update `mods/multiplayer/README.md` keybind list and add deterministic EditMode tests (failing first) in
   `MultiplayerModTests.cs` verifying:
   - Key binds `"Period"` by default (and falls back cleanly if held by another binding).
   - Pressing the hotkey toggles the multiplayer window open/closed and keeps the menu checkbox in sync.
   - No new `ffxu.ui.toast` strings that break `ModdingToastFitTests`.

## Checks

- `tools/unity.sh check`
- `tools/check-test-filter.py` then `tools/unity.sh test EditMode "MultiplayerModTests"`
- `python3 -I tools/check-privacy.py`

## Not this lane

- Keep `mods/multiplayer` disabled by default (`enabled = false`). Do not touch `chat_ui.lua` (active in `B621`).
