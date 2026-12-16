ready 3d2caff33

B449: marked gear is remembered; gear of a remembered kind is marked for sale as it arrives.

**Commits** (lane/auto-sale-marks on ffxu-dev 38534c4dc): 15ea3c914 (native `g_Equipment` watch, remembered list in the marks file, setting, results glyph, API 33, docs), 3d2caff33 (live check).

**Brief items**
1. In the marks file (atomic writes, version 1 loads). A kind is remembered while a piece of it is marked for sale; unmarking or favouriting the last removes it.
2. The watch reads the table, not each source: an owned, visible, unworn slot that was empty or held another kind is an arrival; favourites, equipped gear and pieces the player unmarked are never marked; over 24 changed slots, a new baseline.
3. Results list: won gear of a remembered kind shows `$` from its first frame.
4. API 33: `ffxu.equip_marks.set(slot, "sale"|"favourite"|"none")`, `remembered()`, `remember(kind)`, `forget(kind)`, `equip_mark_changed(slot, mark, reason)`. A mod at `api = 32` sees none of it.
5. Failed first: `AutoSaleMarksTests` (9), `ModdingApi33Tests` (1).
6. Cost: one stamp compare a frame, the table read only after the stamp moves, 0 B a frame (test).

**Checks**
- Native (clippy, build linux, install-unity linux, test): 944 passed, 0 failed, 4 ignored.
- `tools/unity.sh check`: compile ok. `tools/unity.sh build linux64`: 0 errors.
- `tools/unity.sh test EditMode "AutoSaleMarks|ModdingApi33|EquipmentMark|Equipment|BattleEnd|Shop|Modding|ModActions|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`: 425 passed, 0 failed, 0 skipped.
- Live (x-left, developer save 79, `--battle=17,0,1`; exit 0 twice). Run 1, PASS: results row 'Ice Brand' with no glyph; the Equip page's own toggle marks slot 93; kind remembered. Run 2, adding `--auto-sale-remember=0x5039:0:0:1:0x8022:0xffff:0xffff:0xffff`, PASS: `ffx auto-sale: 1 piece marked for sale: slot 93`; results row '$' on its first frame; Equip row 12 (slot 93) '$'.

**Stills** (`.scratch/auto-sale-marks/stills/`, 1861×1024, logs `live-*.log` there too; I cannot read images: log's words)
- `03-results-glyph.png`: run 2's results list, '$' row. `01-results-first-win.png`: that row in run 1, no glyph.
- `04-equip-auto-marked.png`: Equip page, Tidus's weapon list rows 8-12 (slots 76, 77, 89, 91, 93), only slot 93 '$' (the watch's). `02-equip-first-marked.png`: the same in run 1 after the player's mark.

**Follow-ups**
- Not run live: buying, chests, Gear exchange, Bribe/Steal (same empty-slot arrival).
- A same-kind piece swapped in by a full-inventory exchange is not marked; its results row still shows '$'.
- Landing: `ModManifest.CurrentApi = 33` meets B412's API 32 line; `AbilitiesUnlearnTests.cs` and `ModdingTests.cs` (other lanes') pin the API number.
- Dev tool: a second `RequestBattle` right after the field menu closed hung once.
