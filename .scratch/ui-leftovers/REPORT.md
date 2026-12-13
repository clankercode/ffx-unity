ready 9dd89beec

# B263 ui-leftovers

## 1. Rename rows (B259 follow-up, `d7c28f291`)
- Added `--selftest-char-rename` (`CharacterRenameSelfTest.cs`): opens Esc › Rename characters, checks `Show all` (18 slots), renames row 0 (`Tidus`→`Ace`) via modal so `Default: Tidus` sits beside the 19px name, logs bounds, captures Remastered/Classic at 16:9 (`1280x720`) and 4:3 (`1024x768`, plus devsave 109 18/18).
- Live diff vs pre-B259 `ffxu.uss` (`baa2722a2^`): identical bounds (`dyTop=6.0/6.3`, `dyBot=0.0`), cropped diff ≤2/255 (mean 0.002/0.006). Kept B259's `align-items: flex-end` (clean alignment, zero USS warnings).
- Pictures: `.scratch/ui-leftovers/pics/{b259,pre-b259}/char-rename-*.png`, cropped `pics/compare-{16x9,4x3}-row0.png`.

## 2. Glyph warm-up gaps (B250 follow-up e, `9dd89beec`)
- **Lua & C# scan:** Shipped mods (`Assets/StreamingAssets/mods/`) only draw `'·'` (warmed); C# UI (`SaveRules`, `CameraModes`, `SetupFlow`) missed `‘“”°`. Added `‘“”°` to `PauseView.WarmGlyphs`; extended `UiWarmGlyphsTests` to scan `Runtime/{Modding,Saves}`, shipped `mods/**/*.lua` (ignoring comments/`ffxu.log`), and `mod.toml` names. Red proofs: adding `local _red_test = "§"` to `encounters/main.lua` failed `EveryShippedLuaModSymbolIsWarmed` (`lua-glyph-red.log`); removing `‘“”` failed `EveryUiSymbolIsWarmedOrKnownMissingFromLato` (`saves-glyph-red.log`).
- **Decoded game text:** Added `--selftest-glyph-warmup` (`GlyphWarmupSelfTest.cs`). Western audit (party/aeons, 6 kernel tables, sphere grid, gear) found 31 unwarmed Lato glyphs (`us`:1, `de`:7, `fr`:11, `it`:9, `sp`:12). Folded `PauseView.LanguageGlyphs` into `PauseView.WarmUp`'s single `TryAddCharacters` call (CJK stays on fallback fonts): all 5 languages hit `unwarmed=0`, 1 atlas, `langWarmMs=0.000`. Fresh-font 3-run medians vs 119-char base (`8.148 ms`): `de` `-0.125`, `fr` `-1.306`, `it` `-0.820`, `sp` `-0.384`, all-Western `+0.228 ms` (<1 ms).
- **Exclusive x-left (`devsave=109 --language=de --no-picker-3d`):**
  - Before (`--no-warm-game-glyphs`, `logs/20261213-155925-1228661.log`): Items worst `28.92 ms` (`7.10`, GC `2.89 MB`, `chars=+2`); Abilities `24.64 ms` (`7.26`, `3.03 MB`, `chars=+1`). GPU during the run: others 0.7% on average, 1.2% at most (16:04:56 gnome-shell:1.2), over 6 samples; GPU busy 25% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 16% on average, 21% at most.
  - After (`logs/20261213-162131-1778285.log`): Items worst `28.42 ms` (`7.30`, GC `0.16 MB`, `chars=+0`); Abilities `21.26 ms` (`7.01`, `0.26 MB`, `chars=+0`). GPU during the run: others 0.6% on average, 1.2% at most (16:22:22 gnome-shell:1.2), over 6 samples; GPU busy 24% on average; shader clock 800-800 MHz, memory clock 100-875 MHz; box CPU busy 18% on average, 22% at most.

## Checks, Lua-first & Cleanup
- `tools/unity.sh check`: 0 errors. `tools/unity.sh test EditMode "UiWarmGlyphs|CharacterRename|UssStyleSheet|Modding"`: 123/123 pass (`PcMenuTests|FieldMenuPagesTests` 46/46, `SavesMenuTests` 48/48).
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, exact matches, mean RGB 9.303/6.921/6.683.
- **Lua-first:** Stayed in C# (TextCore `TryAddCharacters`, `Ui` boot, EditMode tests, self-tests need engine APIs).
- **Cleanup:** Cleaned `x-left`/`x-boss` (`clean --all`); deleted temp `.scratch/{xleft,sweep,unity-*}`; kept `.scratch/ui-leftovers/` (`pics/`, `logs/`, red logs, `PROMPT.md`, `STATE.md`, `REPORT.md`).
