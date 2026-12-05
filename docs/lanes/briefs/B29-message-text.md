# Lane B29 `message-text`: the game's message windows, done properly

Read `docs/lanes/RULES.md` first; its rules apply here.

## Why

The owner's reports, all in `docs/lanes/BACKLOG.md`:
- 2026-12-04, build 020: "when choosing sphere grid and music type: it feels like it lags when fading them in and
  out. fps graph says smooth 60 tho" (UI polish, "The new-game choices step instead of fading").
- 2026-12-04: Al Bhed shows as English (UI polish, "Al Bhed shows as English").
- 2026-12-04: the Al Bhed compilation sphere's menu stays up, and hovering it walks Tidus (UI polish).
- 2026-12-04: key and button prompts show no key (`.scratch/owner-2026-12-04/key-prompt-missing.png` in the main
  tree: ": Go down." with nothing before the colon). The owner said "for later"; it is last here.
- From display-saves (2026-12-04): a game window above the Esc menu's box stays bright while the rest is dimmed.

## What exists

- `Runtime/UI/MessageView.cs`: draws the game's message windows. `Render` (:243) sets a window's opacity to 1 when
  open (`State` 2) and 0.65 while the game opens or closes it (:271), so the game's own animation shows as two jumps.
  The text decoder (~:150-235) skips `0x0b` (`{BTN:n}`) and the other icon codes.
- `upstream/ffx-rust/docs/formats/text.md` (~:97): the control codes; `0b n` is a button icon (`setButtonData(n, -1)`,
  drawn at 0.65 or 0.73 by the icon mode, `0e`), and the pen moves by its width.
- `upstream/ffx-rust/docs/formats/system.md` (~:510, ~:1224): `TOConvAlbhedWord` (`0x00906780`). Known letters are
  the 26 bits at `0x011307a0`, unless `0x018763e0` forces none (-1) or all (1). A window is Al Bhed when its record's
  `+0x10` has 0x4000. Japanese and Korean shift kana ids (`(id - 0x5e) % 26`, Korean through `TOShiftListedId`).
- `Runtime/UI/MenuList.cs` (~:233): a list's hover plans taps and sends them with `host.TapUpdates`, even after the
  game's own menu has gone.
- `Runtime/GameInput.cs`: FFXU's key bindings for the game's buttons; `PcMenuBackdrop` dims the 3D world under the
  Esc menu; `Ui.KeepMenuAbove` orders the menu after the game's windows.

## What to do (in this order; ask the lead to land each part when it's green)

1. **Fades.** Find the game's own open and close progress for a message window (a scale, alpha or timer in its
   record; say where, with the address and how you checked it). Fade by that progress, the same for every message
   window. If the game has none, use a short eased fade (0.15-0.2 s) in FFXU. Capture the title's new-game choices
   at 60 fps on x-left before and after, and look at them.
2. **Lists stop tapping a closed menu.** A `MenuList` sends no tap once the game's menu it drives is closed. Check
   the game's menu state, not just whether the view is shown. Find why the compilation sphere's save menu stays up
   after the game's save flow ends, and fix it. No developer save reaches a compilation sphere: build the
   check on the menu state with a test, and say what the owner should try. Never read the owner's saves unless the
   lead hands one over.
3. **Al Bhed.** Add the known-letter bits and the force flag to the snapshot (native, with a native test). Convert
   each letter where the game does: messages, subtitles and battle lines, in Al Bhed windows only. Tests: no letters
   known, some known, all known; English, Japanese and Korean. A live check on a developer save with an Al Bhed
   speaker (find one; Rikku's first scenes, Baaj's salvage ship, or Home), with pictures.
4. **The Esc menu dims the game's windows too.** Any game window outside the menu's box dims with the world while
   the menu is open, without being hidden or moved.
5. **Button icons (`{BTN:n}`).** Draw the key bound to that game button for the keyboard (from `GameInput`'s
   bindings), and the pad's glyph for a pad (Xbox or PlayStation by the pad), at the text's size, wherever the
   game's text has one: messages, battle help, the field menu. FFXU's own glyphs, nothing from the game. A picture
   of the tutorial window from the owner's report, fixed.

## Checks

- EditMode tests for each part, and native tests for any native change.
- x-left runs with clips at 60 fps for the fades, and pictures for Al Bhed, the dimmed windows and the icons, in both
  looks.
- The 3-save sweep (7, 15, 27) stays exact at ×1.
- Cost: under 0.05 ms per frame for the message view's own code, measured on the exclusive lock (at most 300 s).

## Files you own

`Runtime/UI/MessageView.cs`, `Runtime/UI/MenuList.cs`, the message parts of `Runtime/UI/Ui.cs` (`UiText`), the
backdrop dimming in `PcMenuBackdrop.cs`, the snapshot fields you add (native and `Interop/`), new files under
`Runtime/UI/Text/`, and tests. Coordinate with B28 `battle-polish` before touching `Runtime/UI/Battle/`, and with
B27 `game-frames` before touching `GameStateView.cs`.
