ready ce160c33c84be537007cd31483c9acdad05b7674

# mp-text-input (B597), mod API 58

A mod window can hold text fields the player types into. Review round 1 is worked in: 3 of 3 majors fixed, 6 of 7 minors
fixed, and minor 4 needs a person at a real keyboard (see Owner check). `CurrentApi` is 59, from the merge with
mp-field-read.

## What is exposed

- Window item `text_input`: `id` (required), `value`, `placeholder`, `max` (1-256, default 64), `password`, `focus`,
  `width`, `on_change(text)`, `on_submit(text)`. Only for mods at `api = 58` or above.
- `ffxu.ui.focus(window [, id])` gives a field the keys, or takes them away without an id.
- While a field has the keys, no key reaches the game, FFXU's shortcuts or open screens, a mod's bind or `on_key`.
- Esc leaves the field only. Enter calls `on_submit` and keeps the focus. Tab and Shift+Tab go round the window's fields.
  A click on a field focuses it, a click elsewhere leaves it. Pad South focuses the field under the pointer, East leaves.
- Documented in `docs/modding.md`, "API version 58". Live check `--selftest-text-input` in `docs/dev-tools.md`.

## Fixed in this round

- Open FFXU screens (operations menu, launcher, test helper, room graph, Atel view, editors, save screen, stopped screen,
  room map) no longer act on keys typed into a field.
- A mod cannot hold the player in a field. After the player leaves, its asks are refused until it has asked for nothing for
  1 s, or the player clicks its window or uses something of it.
- A `pc_menu` window cannot take the keys from the Esc menu by code. A click on its field still works.
- A refused `text_input` leaves the window's drawing as it was.
- Copy and cut do nothing in a password field.
- One mod's ask no longer drops another mod's waiting ask.
- The placeholder is dimmer than typed text, and a field takes the keys with the caret at the end.

Each finding with its tests, and every raw key reader with its verdict: `.scratch/mp-text-input/fix-1.txt` (not in git).

## Tests, on ce160c33c

- `tools/unity.sh check`: compile ok, exit 0.
- `tools/unity.sh test EditMode "$(cat .scratch/mp-text-input/filter-final.txt)"`: 1128 total, 1114 passed, 0 failed,
  14 skipped, exit 0. 76 of them are the lane's own (filter `ModTextInput`). One paragraph of `docs/modding.md` was
  re-wrapped after this run, before the commit.
- The skips are none of this lane's: 12 need the test relay or its TLS peer, 1 needs the game folder, 1 a graphics device.
- `tools/check-test-filter.py` with the same filter: ok.
- `tools/native.sh build linux` and `install-unity linux`, then `tools/unity.sh build linux64`: succeeded, 0 errors.
- Player on x-boss, hidden and muted: `--selftest-text-input --devsave=7 --mods --assume-focus`: PASS, 23 checks, no
  exception in its log. New check: a click on the first letter leaves the caret at the end. x-left was off limits.

## Pictures (not in git)

In `.scratch/mp-text-input/live/` of this worktree, from that run:
- `code-focused.png`: the focused field with its caret, a filled field without the keys, an empty one with its placeholder.
- `password-focused.png`: the password field focused. `left.png`: after Esc and a walk, no field focused.

## Tested by reading the source only

Room graph, Atel view, editors, save screen and room map: their tests check that the gate stands before the key reads. The
other screens are tested with real key edges.

## Owner check

Type into a mod's field on a real keyboard: plain text, dead keys, and an input method (Japanese, Chinese, Korean) if one is
set up. The live run uses virtual devices and sends typed characters to the panel as key events, so nobody has done this yet.

## Not verified

- A real pad. Clipboard copy and paste in the player. Windows and IL2CPP builds.
- `focus = true` waiting under the loading screen or a movie, in the player.

## Limits

No on-screen keyboard, and the mods' windows have no pad cursor: a player with only a pad cannot fill in a field.

## For landing

- ffxu-dev at 33340b875 is merged in and tested. Its next commit, 156367325, adds two briefs only and merges cleanly.
- The merge brings the native export `ffxu_player_gait`: a native library older than mp-field-read must be rebuilt.
- Files touched outside the lane's own: a gate or hook of a few lines each in the screens named above, `PauseView`,
  `NameEntryView`, `StateOverlay`, `FfxuKeys`, `ModKeys`, `GameInput`, `GameHost`, `ModUi`, `ModRuntime`, and a few lines in
  `ffxu.uss`.
