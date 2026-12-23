ready 88b75869b53f82bf88d4032d8fb49814f019c2f7

# mp-text-input (B597), mod API 58

A mod window can hold text fields the player types into. All four items are done.

## What is exposed

- Window item `text_input`: `id` (required), `value`, `placeholder`, `max` (1-256, default 64), `password`, `focus`,
  `width`, `on_change(text)`, `on_submit(text)`. Only for mods at `api = 58` or above.
- `ffxu.ui.focus(window [, id])` gives a field the keys, or takes them away without an id.
- While a field has the keys, no key reaches the game, FFXU's shortcuts, a mod's bind or the window's `on_key`.
- Esc leaves the field only. Enter calls `on_submit` and keeps the focus. Tab and Shift+Tab go round the window's fields.
  A click on a field focuses it, a click elsewhere leaves it. Pad South focuses the field under the pointer, East leaves.
- Documented in `docs/modding.md`, "API version 58". New live check `--selftest-text-input` in `docs/dev-tools.md`.

## Found by the live run

`focus = true` lost the keys in the real player. The Esc menu's practice run at boot (`PauseView.DryRun`) blurred whatever
had the focus. A dry open no longer blurs; a real one still does. EditMode test red before the fix, green after.
`focus = true` also waits now while the window is hidden or FFXU has the input. That gap was found by reading the code and
is covered by EditMode tests only.

## Tests

- `tools/unity.sh check`: compile ok, exit 0.
- `tools/unity.sh test EditMode "$(cat .scratch/mp-text-input/filter-wide.txt)"`: 598 total, 597 passed, 0 failed,
  1 skipped, exit 0. 45 of them are new (`ModTextInputTests.cs`; filter `ModTextInput`).
- `tools/unity.sh build linux64`: succeeded, 0 errors.
- Player on x-boss, hidden: `--selftest-text-input --devsave=7 --mods --assume-focus`: PASS, 22 checks. Three earlier runs
  failed (two on the bug above, one on a wrong check of mine: W does not walk with the game's camera). One earlier PASS is
  not counted, because the player walked into another room during it.
- After that run only two code comments changed.

## Pictures (not in git)

In `.scratch/mp-text-input/live/` of this worktree:
- `password-focused.png`: the test window with the password field focused, its text as dots.
- `code-focused.png`: the same window with the room code field focused.
- `left.png`: the window after Esc, no field focused.

## Not verified

- Keys from the window system. The live run uses virtual keyboard, mouse and pad devices, and sends the typed characters
  to the panel as key events. Nobody has typed into a field on a real keyboard.
- A real input method (Japanese, Chinese, Korean) and a real pad.
- Clipboard copy and paste in the player, Windows and IL2CPP builds.
- `focus = true` waiting under the loading screen or a movie, in the player.

## Limits

No on-screen keyboard, and the mods' windows have no pad cursor: a player with only a pad cannot fill in a field.

## For landing

- A dry-run merge with ffxu-dev at 349045298 conflicts in `docs/modding.md`, `ModHost.cs` and `ModManifest.cs`, where
  mp-bytes (API 57) added its lines in the same places. Keep both sides in API order, and `CurrentApi = 58`. The merged
  tree has not been compiled or tested.
- Files touched outside the lane's own: a gate or hook of a few lines each in `PauseView`, `NameEntryView`, `StateOverlay`,
  `FfxuKeys`, `ModKeys`, `GameInput`, `GameHost`, `ModUi`, `ModRuntime`, and four lines in `ffxu.uss`.
