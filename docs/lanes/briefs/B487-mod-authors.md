# B487 mod-authors: mods name their author in mod.toml, and the Mods page shows it

Owner request, 2026-12-17: "mods can have authors. mod.toml should support eg `author = "XertroV"` and the mods list
should show the author too."

## What is known

- `mod.toml` is read by `unity/FFXUnity/Assets/FFXU/Runtime/Modding/ModManifest.cs`:
  - `Parse` reads Lua mods: `id`, `name`, `version`, `api` (required), then `description`, `entry`, `enabled`,
    `keep_store`, `cheats`;
  - `ParseFileMod` reads file-only mods (ffx-rust / FFX Studio style, every field optional).
  - `CleanDescription` tidies the description text.
- ffx-rust's own manifest (`upstream/ffx-rust/crates/ffx-host/src/mods.rs`, `Manifest`, read-only) already has
  `authors: Vec<String>` ("Who made it"). It deserialises with serde, so an unknown key such as `author` is ignored
  there. But `authors = "text"` (a string, not an array) would fail its parse of a file mod's `mod.toml`.
- The Mods page card is `Runtime/UI/PcMenuModCard.cs`: `_nameLabel` and `_versionLabel` in the title row (~246-251),
  `_descLabel` (~273), and the refresh path (~360-364). Tests: `Tests/EditMode/ModsPageUiTests.cs`,
  `Runtime/Modding/ModsUiSelfTest.cs`.
- Docs: the `mod.toml` key table in `docs/modding.md` ("A mod on disk", ~36-47), and the API 1 table that lists
  `ffxu.id`, `ffxu.name`, `ffxu.version` (~118).
- The bundled mods are in `unity/FFXUnity/Assets/StreamingAssets/mods/*/mod.toml`. Another lane (B484) is raising
  `CurrentApi` too: merge `ffxu-dev` before you bump it, and take the next free number.

## Do

1. **`mod.toml` keys, both optional, in both `Parse` and `ParseFileMod`:**
   - `author = "XertroV"`: one name;
   - `authors = ["A", "B"]`: several (ffx-rust's form).

   Keep the result as a list of names, trimmed, with empty names dropped. Cap each name and the list to sane lengths,
   as the description is capped.
   - A Lua mod (`Parse`) with a wrong type (`author` not text, or `authors` not an array of text) gets a clear
     error, like the other keys.
   - A file mod (`ParseFileMod`) is lenient, as it is for its other fields: ignore a bad value.
   - With both keys, use `authors` and add `author` if it isn't already in it.
   - Don't accept a plain string for `authors`: ffx-rust's own parse of the same file would fail on it. Make it an
     error that names the right form.
2. **The Mods page shows it.** On each mod's card, show "by A" or "by A, B" in the title row after the version, or
   as a small line under the name if the row would be too wide. Use a muted style that matches the version label.
   - Plain text only: no rich text, so a name can't inject tags.
   - With no author, show nothing (no "by unknown").
   - Long names ellipsise and never push the on/off switch off the card. Check at the narrowest Settings width
     and at UI 75 %.
   - Also show it wherever a mod's name and version are listed together (check `ModActionsView`, the Esc › Mods
     list, for a header).
3. **Lua:** add `ffxu.authors` (a read-only array of strings, beside `ffxu.name` and `ffxu.version`) in a new API
   version. Document it in the API 1 table's style.
4. **Docs and bundled mods:**
   - add both keys to the `mod.toml` key table in `docs/modding.md`;
   - add a short "API version N" section for `ffxu.authors`;
   - give the bundled mods `author = "FFXU"`. Don't use a person's name unless their `mod.toml` already has one.
5. **Tests that fail first:**
   - manifest parsing: `author`, `authors`, both, wrong types and the string-`authors` error, in both parsers;
   - the card shows "by …" when there is an author and nothing when there isn't;
   - a long name doesn't overflow the card;
   - `ffxu.authors` from Lua.

## Checks

- `tools/unity.sh check`.
- `tools/unity.sh test EditMode "ModManifest|ModsPage|ModsUi|ModdingApi|Modding|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- One picture of Settings › Mods with a test mod in a scratch mods folder (`--mods-dir=`), using `author`, a
  two-name `authors` list and one very long name, at 1920×1080 and at a narrow window. Take it on x-boss or x-left
  via `tools/xleft.sh` with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mod-authors`, developer saves only.

## Not this lane

- Links, emails or avatars for authors.
- Sorting or filtering the Mods page by author.
