# Lane B13 `text-vars`: expand the game's text variables (names, numbers, items) instead of dropping them

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- ffx-rust's `docs/formats/text.md`, all of it, especially "Control codes": `{VAR:n}` (code `12`), `{MACRO:…}`
  (`13`-`22`), `{KEY:n}` (`23`) and how `TODrawChangeMacro2` / `TOGetChangeMacroAddress` expand them;
- `crates/ffx-text/src/` (the decoder and its readable form);
- `native/ffx-unity-core/src/classic.rs` (`decode`) and `abi/classic.rs` (`ffxu_decode_text`);
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/MessageView.cs` (`Clean`, `Layout`) and `Ui.cs` (`UiText`).

Write in English.

## Why

The owner, 2026-12-03: "template vars in subtitles etc aren't looked up atm but are removed so there's just like
missing words and stuff".

The cause: `ffxu_decode_text` returns the game's control codes in readable form (`{VAR:0}`, `{MACRO:00:1}` for a
character's name, `{MACRO:06:2}` for dictionary text, `{KEY:3}`, colours, pen moves), and `MessageView.Clean`
deletes everything between braces (`\{[^}]*\}`). So names, numbers, item names and dictionary words vanish from
messages, choices and subtitles.

## Scope

1. **Expand group 3 as the game does.** These are the macros (`12`-`23`). Add a native call in your own ABI file
   that decodes **and** expands a message, for the window it belongs to. One option:
   `ffxu_message_text(g, window, language, buf, cap)` for a live message window. Another is
   `ffxu_expand_text(g, bytes, len, window, language, buf, cap)`.
   - **Character names** (`13`): `TOGetSaveChrName`, so the player's renamed party works.
   - **Window variables** (`12`, `g_MsgVars`): numbers (with their digit counts), item, weapon, command and ability
     names, the field pickup, dictionary entries, window strings.
   - **Item text** (`16`, `17`).
   - **Macro dictionary sections** (`19`-`22`, `g_MacroDic`, the English set when the save's config says English).
   - **Key items** (`23`).
   - Recursion, as the game does.

   Read the game's state on the game thread, or from the snapshot when it carries it. Prefer the game's own
   functions (ffx-rust has ported `TOGetChangeMacroAddress` and friends; reuse them through ffx-rust's crates, and
   never edit upstream/). If a value needs a boundary job (lane N1's `enqueue_boundary_job`), use it, but text must
   never wait a frame to appear blank: cache per window and update.
2. **Keep the group-2 codes as markup, don't delete them.** These are colour, pen position, tabs and line
   restarts. Map them to UI Toolkit rich text, or to MessageView's own layout:
   - colours become `<color=…>` in the game's palette, or FFXU's theme equivalents;
   - right-align and tabs become layout;
   - any other code becomes nothing, but only after it's understood.

   `MessageView.Clean` must not drop unknown codes silently: log each unknown code once in dev builds.
3. **Mis-decoded localisation lines.** The owner's screenshot, 2026-12-03, shows the field menu's Configuration
   screen with a garbled first row (`\��xr  P��p}vts`). The row is title id `0x1cd`, drawn by
   `FieldMenuView` from `text.Loc(row.TitleId, …)`.
   - **Cause:** `UiText.Loc` reads every localisation-kit line as UTF-8 (`ffxu_loc_text_utf8`). The kit holds both
     UTF-8 lines (the Flash pages' texts) and lines in the game's own encoding (`ffxu_loc_text` decodes those). This
     row is the second kind, shown as UTF-8.
   - **Fix it at the root:** work out each line's encoding, and return the right one from one call. The game knows
     which callers use which, so take it from the caller: Flash callers use UTF-8, Tk menu callers use the game
     encoding. A validity heuristic is only a fallback.
   - Then search for every other `Loc` use that may be the wrong kind.
   - **Correction (the lane's archive probe, 2026-12-03):** `0x1cd` is the **Music** selector, not a PC settings
     row: `0x1cd` Music / ＢＧＭ設定, `0x1ce` Original / オリジナル, `0x1d0` Arranged / アレンジ. Keep the selector and
     decode its title and values as game text (Tk). Flash callers (Change parameters) stay UTF-8.
   - Add a test that decodes id `0x1cd` and the rows' value texts, in English and Japanese, to readable text.
4. **Everywhere text is shown:** messages and choices, subtitles (the movie subtitles, if lane B6's MovieView shows
   any), the battle help line, item and command names, the field menu, saves, and the B10 battle UI's texts (lane
   B10 is redesigning that UI; give it the helper). Look for other uses of `Clean` and `Raw`.

## Checks

- **Native tests**, on real game text with the game installed and synthetic bytes without:
  - a message with `{MACRO:00:…}` (Tidus's or Wakka's name), with a renamed party in a test save;
  - a `{VAR}` number with digits;
  - an item name;
  - a dictionary entry;
  - a key item.
- **EditMode tests** for the markup mapping and the logging of unknown codes.
- **Player pictures** (`--language=en`, private Xvfb) of real messages with names and numbers, before and after, in
  `.scratch/b13/`:
  - Besaid: Wakka's first lines name Tidus;
  - a "Received X!" pickup;
  - a shop or price line, if one is reachable from the developer saves.
- **Other languages:** one other language (`--language=jp` or `de`) to check the per-language sets.
- **Builds and privacy:** Linux and Windows builds. The privacy check passes. Nothing of the game in git (test
  texts come from the player's archive at test time).

## Files

You own the new native ABI file and its header block, plus `MessageView.Clean`/`Layout` and the text helper in
`Ui.cs` (`UiText`). Lane B4 has finished. Lane B10 (battle-ui) is changing the battle views; give it the helper
rather than editing its files. Lane B7 (the PC menu) has no game text beyond Change parameters.

Commit in your worktree, `lane(text-vars): ...`. When a slice is green, ask the lead to land it. Report at most
400 words.
