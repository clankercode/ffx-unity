land with follow-ups
reviewed head dcee4b221

# Review of B376 blitz-tech-colours (Gemini 4 Neon, high)

Implementer reported `ready 42513a3a7` on `lane/blitz-tech-colours` (report `78a613113`, review prompt `c79c0f3f3`).
`ffxu-dev` was 54 commits ahead and merged cleanly (`9da98e442`), after which the native plugin was rebuilt and
installed (`tools/native.sh build linux && tools/native.sh install-unity linux`). Two review fixes landed on top
(`3736e9b2b`, `dcee4b221`); the head to land is `dcee4b221` (plus this `REVIEW.md` commit).

## Findings

### 1. Tint table and `TOSetDrawInfo` rule — verified

Sources read (read-only):
- `FFX.exe` PE data at virtual addresses `0x00b5f890` (8 × 8-byte `(lo, hi)` `u32` `0xRRGGBBAA` face tints) and
  `0x00b5f8d0` (8 × 8-byte flagged/edge/shadow tints).
- `upstream/ffx-rust/crates/ffx-system/src/tolib.rs`: `set_draw_info` (`TOSetDrawInfo`, `0x008df8f0`), `texture_name`
  (`TOGetTextureName`, `0x008acf50`), and `to_make_pkt_font_1612_pass` (`0x008fc870`/`0x008fcad0`/`0x008fcca0`).
- `upstream/ffx-rust/crates/ffx-prender/src/h3c_font.rs`: `graphic_font_draw` (`0x00640660`, `lo` on bottom vertices
  0/1 and `hi` on top vertices 2/3, unpacked as `[a, b, g, r] = rgba.to_le_bytes()`).

Verification:
- **Tint table (`MessageView.Palette`):** All 16 entries match the `hi` (`w1`) word of `0x00b5f890[0..7]` followed by
  `0x00b5f8d0[0..7]` byte-for-byte:
  - `[0]` white (`#ffffff` / `null`, lo `#9d9d9d`), `[1]` grey `#8c8c8c` (lo `#666666`), `[2]` yellow `#ffd800`
    (lo `#ff7e00`), `[3]` red `#ff4324` (lo `#9d140d`), `[4]` white (`#ffffff` / `null`, lo `#9d9d9d`), `[5]` dark
    `#333333` (lo `#000000`), `[6]` pink `#ff8be0` (lo `#dc3db1`), `[7]` cyan `#39ecf7` (lo `#00c1d8`).
  - `[8..15]` (`0x00b5f8d0[0..7]` hi): `#1a1a1a`, `#1a1a1a`, `#cccccc`, `#f20000`, `#162b79`, `#390808`, `#21087d`,
    `#007188`.
- **Face/echo rule (`TOSetDrawInfo` `0x0a`):** `tolib::set_draw_info` updates low nibble `pen+0x1b = (c & 0xf0) | (low - 1)`
  when `low != 0`, and high nibble `pen+0x1b = (c & 0x0f) | (high - 0x40)` when `high >= 0x40`. `MessageView.Markup`
  implements the exact same two-nibble state (`_face`, `_echo`), with `_face` bounded to `0..14` (`Palette.Length == 16`).
- **Highlight (`{0a:b1}` -> `face=0, echo=7`):** In FFX.exe, the face pass draws white (`0x00b5f890[0]`) over a cyan/teal
  edge/shadow (`0x00b5f8d0[7]` `#007188`). Because FFXU draws flat rich text, `MessageView.Highlight = "#9cf6fb"` uses the
  50/50 midpoint of white `#ffffff` and face cyan `#39ecf7`, while leaving other echoes behind white plain (including B47's
  `{0a:a1}` untranslated Al Bhed).

### 2. Every screen using `MessageView` colours (step 3 audit)

Census verified read-only against `FFX_Data.vbf` (`new_uspc/event/obj_ps3/*.bin`, `new_uspc/battle/btl/*/*.bin`,
`new_uspc/menu/menumain.bin`, `new_uspc/help/{now_help,s_monitor,mon_boku}/*.sps2`) and all `MessageView` callers in
`Assets/FFXU/Runtime/UI/`:

| Screen | Path | `{0a:xx}` codes used | Old -> New colour | Matches game? |
|---|---|---|---|---|
| Field / cutscene dialogue & subtitles | `MessageView.Render` -> `Layout` | `41`, `43`, `52`, `88`, `94`, `97`, `a1`, `b1` (`71` ×2 in DE) | `43` red->yellow `#ffd800`, `52` blue->grey `#8c8c8c`, `88` grey->cyan `#39ecf7`, `94` green->red `#ff4324`, `b1` white->cyan `#9cf6fb`; `41`/`a1` stay white; `97` stays pink `#ff8be0` | Yes (`71` ×2 in DE stays white; noted in follow-ups) |
| Al Bhed dialogue & Primers (B47) | `MessageView.Render` + native `albhed_text` | `97` (known letters/macros), `a1` (untranslated), `41` | `97` stays pink `#ff8be0`; `a1` stays white | Yes (unchanged from B47, exact match to `0x00b5f890[6]`) |
| Tutorial windows (field, Customize/Aeon/SG, battle `zzzz03_19..34`) | `MessageView.Render` -> `Layout` | `41`, `43` (headings/terms), `52`, `94` (`bjyt02_02`), `b1` (×89 in US battle tutorials) | Headings red->yellow `#ffd800`; highlighted terms white->cyan `#9cf6fb`; red warning green->red `#ff4324` | Yes |
| Blitzball menus & match (`bltz0000`..`bltz0201`) | `MessageView.Render` -> `Layout` (`BlitzCards`/`BlitzRadar` use `Clean` + own tags) | Set Mark card (`102..133`) & Team Data "Key Techniques" (`b1`); headings (`43`); closed Tournament & placed players (`52`/`42`); selected Pass/Shoot (`88`); opposing team (`94`) | Learnable techs & Key Techniques white->cyan `#9cf6fb`; known/unlearnable plain; headings red->yellow `#ffd800`; dimmed blue->grey `#8c8c8c`; selected Pass/Shoot grey->cyan `#39ecf7`; red side green->red `#ff4324`. Tech Copy, Set Techs equip rows & scouting carry no colour codes. | Yes |
| Triangle Menu -> Help & Sphere Monitor (`now_help.sps2`, `s_monitor.sps2`) | `ArenaPage` -> `ArenaModel.RichText` -> `MessageView.Rich` | `now_help`: `b1` ×86, `52` ×7, `41` ×86; `s_monitor`: `b1` ×12, `41` ×12 | Highlighted terms white->cyan `#9cf6fb`; dimmed blue->grey `#8c8c8c` | Yes (Monster Arena rows use `Clean` + USS dimming) |
| Triangle Menu (Main, Items, Abilities, Equipment, Status, Overdrive, Formation, Config, Aeons) | `UiText.Raw`/`KernelName`/`KernelHelp` (`MessageView.Clean`) + USS | Stripped | Unchanged | Yes (unaffected) |
| Shops (`ShopView` + shopkeeper prompts) | `ShopView` uses `MessageView.Clean` + USS; NPC prompts use `MessageView.Render` | Prompts: `41`, `43`, `52` | Shop UI unchanged; prompt headings red->yellow `#ffd800`, dimmed blue->grey `#8c8c8c` | Yes |
| Battle Results (`BattleEndView`) | `MessageView.Clean`, `enableRichText = false` | Stripped | Unchanged | Yes (unaffected) |
| Sphere Grid (`SphereGridView`) | `MessageView.Clean` | Stripped (in-world SG tutorial boxes use `MessageView.Render`) | Unchanged (SG tutorial headings red->yellow) | Yes |
| Help lines (`UiText.BattleHelp`, `UiText.KernelHelp`, menu/shop/battle bars) | `MessageView.Clean` | Stripped | Unchanged | Yes (unaffected) |
| Key hints (`MessageView.Window.SetKeyHint` -> `KeyHintRows.Parse`) | `KeyHintRows.Ignorable` | `09`, `0a:41` (swim hints) | Fixed in `dcee4b221` so `{0a:b1}`/`{0a:b0}` cyan highlight is no longer treated as default | Yes |

### 3. Code defects found and fixed

| ID | Finding | Fix commit | Fail-first evidence | Pass-after evidence |
|---|---|---|---|---|
| F1 | `MessagePagesTests.MessageViewHasNoLinesOver120Characters` failed on 4 comment lines in `MessageView.cs` (L788 121, L799 124, L1889 121, L1924 126) added by `42513a3a7`. | `3736e9b2b` | `review/fail-first-f1-120chars.xml` (238/239, 1 fail) | `review/pass-f1-120chars.xml` + `review/editmode-full-pass.xml` (239/239) |
| F2 | `KeyHintRows.Ignorable` only checked `low == 0 || low == 1`, treating `{0a:b1}`/`{0a:b0}` (now cyan highlight `echo == 7`) as default text and dropping the highlight. | `dcee4b221` | `review/fail-first-f2-keyhint.xml` (new assertions in `KeyHintTests` failed before fix) | `review/pass-f2-keyhint.xml` + `review/editmode-full-pass.xml` (239/239) |

### 4. Fail-first verification of the lane's tests on `ffxu-dev`'s `MessageView`

Reverted `MessageView.Palette` and `MessageView.Markup` to `ffxu-dev` in a scratch commit (discarded after testing) and
ran `tools/unity.sh test EditMode "BlitzTechColoursTests"`: **11 of 15 failed** (`review/fail-first-ffxu-dev.xml`). The
4 that passed are the cases already true on `ffxu-dev` (no-code plain tech, `{0a:41}` white, `{0a:97}` B47 pink,
`{0a:a1}` B47 untranslated white); every new highlight and palette-tint assertion failed.

### 5. Before / after pictures (developer saves only, both looks, visually inspected)

Captured with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-tech-colours-review` on `x-left` and `x-boss` (`--headless`,
Vulkan GPU), comparing BEFORE (`ffxu-dev` `MessageView` palette/markup) vs AFTER (`dcee4b221`), in both Remastered and
Classic looks (`review/{before,after}-*`):

1. **Blitz Set Mark card (`--devsave=24`, `--selftest-blitz --blitz-menus`):**
   - BEFORE (`099` Remastered, `097` Classic): `mark colours: row 2 card 103 [-|-|Venom Tackle]`; `"Venom Tackle"` draws
     plain white; `"Set Mark"` heading draws red (`#ff7777`).
   - AFTER (`097` Remastered, `096` Classic): `mark colours: row 2 card 103 [-|#9cf6fb|Venom Tackle]`; `"Venom Tackle"`
     draws cyan (`#9cf6fb`); `"Set Mark"` heading draws yellow (`#ffd800`); `row 4 card 102` stays plain.
2. **Blitz Set Techs (`--devsave=24`, same tour):**
   - BEFORE (`084` Remastered, `082` Classic): `"Jecht Shot"` heading red (`#ff7777`); `"Key Techniques:"` plain white.
   - AFTER (`082` Remastered, `081` Classic): `"Jecht Shot"` heading yellow (`#ffd800`); `"Key Techniques:"` cyan
     (`#9cf6fb`), clearly distinct directly above the plain white technique names.
3. **Blitz Set Player Techniques menu (`--devsave=24`, same tour):**
   - BEFORE (`080` Remastered, `078` Classic): `"Set Player Techniques"` heading red (`#ff7777`).
   - AFTER (`078` Remastered, `077` Classic): `"Set Player Techniques"` heading yellow (`#ffd800`); `"Sphere Shot"` stays white.
4. **Customize Tutorial window (`--devsave=49`, `--selftest-tutorial=play --tutorial-map=0x87 --tutorial-worker=29`):**
   - BEFORE (`play-{remastered,classic}-05-step-04.png`): `"Customize"` draws red (`#ff7777`).
   - AFTER (`play-{remastered,classic}-05-step-04.png`): `"Customize"` draws yellow (`#ffd800`) in both looks.
5. **Al Bhed dialogue (`--devsave=68`, `--selftest-albhed --albhed-test-mask=0x00000fff --albhed-watch --selftest-camera-cutscene --camera-cutscene-talk-all`):**
   - BEFORE & AFTER (`albhed-2.png`, both Remastered and Classic): identical — known letters (`{0a:97}`) stay pink
     `#ff8be0` and untranslated letters (`{0a:a1}`) stay white.

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (exit 0).
- `tools/unity.sh test EditMode "Blitz|MessageText|MessageView|KeyHint|GameUi|Tutorial|AlBhed"`: **239/239 passed**
  (`review/editmode-full-pass.xml`).
- `tools/unity.sh test EditMode "ArenaTests"`: **12/12 passed** (`review/editmode-arena-pass.xml`).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-tech-colours-review tools/xleft.sh --host x-left sweep 7 15 27`:
  **3/3 PASS**, 3/3 exact map/update matches, median/worst mean RGB diff `6.891 / 9.260` (`7`: 9.26, `15`: 6.891,
  `27`: 6.681; all within 12/255).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- Run folders cleaned on both boxes (`x-left` and `x-boss`: `clean --all`).

## Follow-ups

1. **Minor log formatting nit (`BlitzSelfTest.Menus.cs` L106):** `card {card}{colours}` logs `card -1no` with no space
   when window 0 is hidden (`ColoursForTest` returns `"no"` without a leading space, vs `" [-|...]"` with one).
2. **Highlight contrast polish (optional):** On the teal blitzball water backdrop when a single learnable technique is
   shown alone, `#9cf6fb` is subtler than `#39ecf7` (though clearly distinct when white text sits beside it, as in
   `Key Techniques:` in `082-menu-msg33.png`). If the owner wants stronger contrast, shifting `Highlight` closer to
   `#39ecf7` is a one-constant change.
3. **German `{0a:71}` (2 occurrences in `de` events):** White face with red echo (`0x00b5f8d0[3]` `#f20000`) currently
   draws plain white since `Tint` highlights only `echo == 7`.
4. **Unrelated pre-existing self-test flake:** `--selftest-tutorial-machines=help` (`devsave=82`) intermittently fails
   in `ClickGenericAndWaitPage` (`now_help` Page 0 -> Page 3 double-click race) on fast hosts; outside B376 scope.

## Left in `.scratch/`

- `.scratch/blitz-tech-colours/review/` (~23 MB): cited before/after screenshots (both looks) and EditMode XML logs
  (`fail-first-ffxu-dev.xml`, `fail-first-f1-120chars.xml`, `pass-f1-120chars.xml`, `fail-first-f2-keyhint.xml`,
  `pass-f2-keyhint.xml`, `editmode-full-pass.xml`, `editmode-arena-pass.xml`).
