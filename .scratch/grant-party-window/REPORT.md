ready 5fb519fb2

Lane B422 grant-party-window on ffxu-dev 008ba67c7; nine commits landed there since, none touching this lane's files.

**Changed** (29 files, +2264/−72)
1. **Output box** (`ModOutputView.cs`, its own element under the page's rows, not the description's): every mod's page, smaller font, the last 8 lines whole (2,000 characters at most), newest last, Clear.
2. **Mod API 35** (34 is B436's): `show = "pc_menu"` windows over FFXU's Esc menu, `closable` (`[×]`) with `on_close`, `remember` (reopens where it was dragged; B409's `WindowDrag` moves and clamps), the `"table"` item (`ffxu.ui.set(win, id, rows)`), `ffxu.party.progress()`, `ffxu.on("party_changed")`, `ffxu.menu.toggle` checkbox rows. `ModManifest.CurrentApi` 33 → 35.
3. **grant-ap 4.0.0**: "Show party status window" checkbox: S.Lv, S.Lv total and AP now / next with a bar, read from the game's party data each time.
4. `docs/modding.md` "API version 35"; 17 tests; `--selftest-mod-actions` steps 4a, 4c, 4d.

**Tests**
- Red (`red-3.xml`, mutations on): 2311 / 2279 passed / 5 failed. `TheOutputBoxKeepsALongResultWhole` (210 expected, 120 with "…"), `Api35ARememberedWindowReopensWhereThePlayerLeftItInsideTheScreen` (5016 against 1112), `Api35APointerDragPastTheScreenKeepsTheWindowInsideIt` (8970), `Api35ATableAlignsItsColumnsPutsNumbersRightAndDrawsBars` (UpperLeft against MiddleRight). The fifth was a real bug: the box stayed hidden on a page opened again (fixed, 89b6246c9).
- Green on 5fb519fb2: `green-6.xml` 2322 / 2295 / 0 failed / 27 skipped; `tools/unity.sh check` compile ok.
- Native: `cheats::grant_ap_sphere_list_matches_the_kernel ... ok` with the game folder.

**Live** (x-left, developer save 7, 1920x1080)
`tools/xleft.sh run --headless --size 1920x1080 --timeout 300 -- --selftest-mod-actions --devsave=7 --mods --assume-focus --mod-actions-shots=shots-85 --ui-scale=85`, then `shots-150` and `--ui-scale=150`: both `ffx selftest: PASS`. The box's last line is the whole 206-character grant, where the toast row stops at 120 with "…". The window's Tidus row went from `1 | 2 | 2 / 15` to `2 | 3 | 0 / 20`; dragged to 1176, 196 (361, 196 at 150%), closed by `[×]`, reopened there.

**Stills for the lead** (glm-5.4 did not look at them; each 1920x1080, not blank): in `stills/`, `85-` and `150-` times `05-granted`, `05a-party-window`, `05f-party-window-dragged`, `05g-party-window-reopened`. In `05-granted` the window is open at the top right too.

**Follow-ups**
- `remember` lasts while the mod runs; nothing is saved across restarts.
- The first live run failed on a double press of my own in the check (dc932f951).
- The live player was built from dc932f951's tree.
- `EffectBlendMatchDoesNotResizeDictionariesForOpeningDrawCount` failed once early, then always passed.
- Your task list also gives B445 room-flags "API 34".
- x-left run folders emptied; the synced player stays there.
