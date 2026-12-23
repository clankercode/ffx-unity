ready 4ad85b3bb04bea3f1a0fec883109a0d100ba34cc

# mp-text-input (B597), mod API 58

A mod window can hold text fields the player types into. Review round 2 is worked in: the major, the 3 minors and the
lead's finding G-A are fixed. From round 1, minor 4 still needs a person at a real keyboard (see Owner check).
`CurrentApi` is 60, from the merge with mp-figures.

## What is exposed

- Window item `text_input`: `id` (required), `value`, `placeholder`, `max` (1-256, default 64), `password`, `focus`,
  `width`, `on_change(text)`, `on_submit(text)`. Only for mods at `api = 58` or above.
- `ffxu.ui.focus(window [, id])` gives a field the keys, or takes them away without an id.
- While a field has the keys, no key reaches the game, FFXU's shortcuts or open screens, a mod's bind or `on_key`.
- Esc leaves the field only. Enter calls `on_submit` and keeps the focus. Tab and Shift+Tab go round the window's fields.
  A click on a field focuses it, a click elsewhere leaves it. Pad South focuses the field under the pointer, East leaves.
- Documented in `docs/modding.md`, "API version 58". Live check `--selftest-text-input` in `docs/dev-tools.md`.

## Fixed in round 2

- Beside the airship password screen, a click on a mod's field keeps the keys there. When the field lets go, the screen's
  own box has them again.
- A field filled by `value =` or `ffxu.ui.set` has the colour of typed text. Only an empty field is dim, with or without
  the keys.
- When the game stops, a field keeps the keys until nothing was typed for 1 s, then the recovery screen has them. At once,
  the rest of a chat line would press that screen's buttons.
- Marks that draw nothing (zero-width space, byte order mark, soft hyphen, word joiner, direction controls) are dropped.
  U+200C and U+200D stay: scripts and emoji need them.
- The copy and cut keys do nothing in a password field while an input method is composing.

## Fixed in round 1

- Open FFXU screens (operations menu, launcher, test helper, room graph, Atel view, editors, save screen, stopped screen,
  room map) no longer act on keys typed into a field.
- A mod cannot hold the player in a field. After the player leaves, its asks are refused until it has asked for nothing for
  1 s, or the player clicks its window or uses something of it.
- A `pc_menu` window cannot take the keys from the Esc menu by code. A click on its field still works.
- A refused `text_input` leaves the window's drawing as it was.
- Copy and cut do nothing in a password field.
- One mod's ask no longer drops another mod's waiting ask.
- The placeholder is dimmer than typed text, and a field takes the keys with the caret at the end.

Each finding with its tests, and every raw key reader with its verdict: `fix-1.txt` and `fix-2.txt` in
`.scratch/mp-text-input/` (not in git).

## Tests, on 4ad85b3bb

- `tools/unity.sh check`: compile ok, exit 0.
- `tools/unity.sh test EditMode "$(cat .scratch/mp-text-input/filter-r2.txt)"`: 1225 total, 1211 passed, 0 failed, 14
  skipped, exit 0. 84 of them are the lane's own (`ModTextInput`), all passed.
- The skips are none of this lane's: 12 need the test relay or its TLS peer, 1 the game folder, 1 a graphics device.
- `tools/check-test-filter.py` with the same filter: ok.
- `tools/unity.sh build linux64`: succeeded, 0 errors.
- Player on x-boss, hidden and muted: `--selftest-text-input --devsave=7 --mods --assume-focus`: PASS, 27 checks, no
  exception in its log. New checks: the colours of a filled and an empty field, the caret after code set a longer text, and
  select all with Backspace. x-left was off limits.

## Pictures (not in git)

In `.scratch/mp-text-input/live/r2/` of this worktree, from that run:
- `empty-filled-focused.png`: a focused filled field, an empty one, and one filled by `value =` without the keys.
- `code-focused.png`, `password-focused.png`: those fields focused. `left.png`: after Esc and a walk, no field focused.

## Tested by reading the source only

Room graph, Atel view, editors, save screen and room map: their tests check that the gate stands before the key reads. The
other screens are tested with real key edges.

## Owner check

Type into a mod's field on a real keyboard: plain text, dead keys, and an input method (Japanese, Chinese, Korean) if one is
set up. The live run uses virtual devices and sends typed characters to the panel as key events, so nobody has done this yet.

## Not verified

- The airship password screen in a player: its fix is tested in EditMode, with FFXU's real name entry view on a panel.
- The stopped game's screen in a player, with a field in use. Tested in EditMode.
- A real input method: the composing case is tested through a test switch.
- A real pad. Clipboard copy and paste in the player. Windows and IL2CPP builds.
- `focus = true` waiting under the loading screen or a movie, in the player.

## Limits

No on-screen keyboard, and the mods' windows have no pad cursor: a player with only a pad cannot fill in a field.

## For landing

- ffxu-dev at 40888fd90 (mp-figures) is merged in and tested.
- The merge brings the native export `ffxu_player_gait`: a native library older than mp-field-read must be rebuilt.
- Files touched outside the lane's own: a gate or hook of a few lines each in the screens named above, `PauseView`,
  `NameEntryView`, `StateOverlay`, `FfxuKeys`, `ModKeys`, `GameInput`, `GameHost`, `ModUi`, `ModRuntime`, and a few lines in
  `ffxu.uss`.
