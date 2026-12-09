review abilities-page: land with follow-ups
ac55a0b9

# Review: B152 abilities-page

## Findings and fixes

1. **High — Wrong command category offset (`+0x17` vs `+0x18`)** (`native/ffx-unity-core/src/abilities.rs:249`, `native/include/ffx_unity_abilities.h:43`, `AbilitiesState.cs:52`, `AbilitiesModel.cs:21`) — **fixed in `0db57373`**.
   `command.bin +0x17` is `sub_menu_cat2` (the submenu a command opens), whereas `+0x18` is the command's own category (`ffx_battle::ability::ms_set_ram_chr_ability`). Reading `+0x17` misclassified five Special abilities: `Use` (`0x3017`), `Spare Change` (`0x3024`), `Bribe` (`0x302a`) and `Quick Pockets` (`0x305f`) landed in a bogus `Other` tab, and `Doublecast` (`0x3029`) landed in `Blk Magic`. Fixed to read `cmd.wrapping_add(0x18)` with a native test covering `Use` and `Doublecast`.
2. **High — B29 driver & held-key gates** (`AbilitiesDriver.cs:93-270`, `AbilitiesPage.cs:260-266,472-490`) — **fixed in `3ab25a1b`**.
   - `AbilitiesPage.PlayerActedThisFrame()` used `wasPressedThisFrame` instead of `isPressed`, letting the driver send taps/Confirm while the player held Confirm or arrows. Switched to `isPressed` (matching `PartyPickerView`).
   - `AbilitiesDriver` did not enforce the post-commit hold or input readiness (`ListReady`/`TargetReady`) on clicks/wheel, and exempted `Goal.Cancel` from `s.TargetOpen != _originTarget`. A double-click or in-flight target click during `0xb -> 0xc -> 0xb` could fire a second cast; a target Cancel could spill into the list; a row whose command id changed at `_target` was not rejected. Hardened all gates, recorded origin ctrl/command/target identity, cleared the driver on `Fallback()`, and added EditMode tests (`DoubleClickOrInFlightClickOnTargetNeverCastsTwice`, `ScrollingOrStaleRowsAndTargetsNeverConfirm`).
3. **Medium — Native pointer wrapping & readiness** (`native/ffx-unity-core/src/abilities.rs:256-308`, `native/ffx-unity-core/src/abi/abilities.rs:39`) — **fixed in `146c1661`**.
   Replaced unchecked `+` on guest pointers (`cmd`, `w`, `tw`) with `wrapping_add`; tightened `FLAG_LIST_READY` to require `+0x45 == 0`, `+0x46 == 0`, and `top_line == target_top` (`+0x34`), and `FLAG_TARGET_READY` to require `tw + 0x45 == 0`. Added native tests for near-`u32::MAX` pointers, scroll/picked suppression, and ABI null/short-buffer rejection.
4. **Medium — Classic look outer panel stayed Remastered teal** (`ffxu-abilities.uss:577`) — **fixed in `185051bf`**.
   `.abilities-classic .ui-panel` was missing (present in `formation`, `equipment`, `party-picker`, and `shop`), leaving the outer frame Remastered teal glass with rounded corners in Classic look. Added `.abilities-classic .ui-panel`.
5. **Low — `ChangeKey` missed language/glyphs & narrow-cell flex shrink** (`AbilitiesModel.cs:286`, `AbilitiesPage.cs:271`, `ffxu-abilities.uss:292-328`) — **fixed in `ef3e4888`**.
   Hashed `UiText.Language` and `ButtonGlyphs.Version` in `ChangeKey` (with EditMode test `ChangeKeyReflectsLanguageAndButtonGlyphChanges`) and added `min-width: 0` on `.abilities-cell-name` with `flex-shrink: 0` on mark/field/MP labels so long names ellipsize without squeezing MP.

### Investigations (no fix needed in B152)

- **Japanese member names**: Verified live on `--devsave=12 --language=jp` (`review-shots/jp/01-list-remastered.png`). Japanese tabs (`技 1`, `白魔法 2`), ability names (`ケアル`, `エスナ`, `アビリティアタック`), and descriptions (`味方１名のＨＰを回復します`) decode cleanly with 0 unhandled text codes. The odd member names (`おてたげ`, `⑰てそて`, `ぅずさてつ`, etc.) occur identically in B150's strip and all other menus because `devsave=12` stores US-encoded `SAVE_NAMES` bytes (`g_SaveData + 0x634c`), which `UiText.Member` decodes through the active `jp` charset. Pre-existing devsave/shared behavior, not a B152 bug.
- **Native ABI & IL2CPP**: Header `ffx_unity_abilities.h` (80-byte header + 128-byte help + 128×8-byte rows = 1232 bytes, FXAB v1), `abilities.rs`, `abi/abilities.rs`, `FfxGame.Abilities.cs`, and `AbilitiesState.cs` match byte-for-byte. `nm -D` confirms `ffxu_abilities_state` and `ffxu_kernel_help` in both the Unity plugin and built player. No delegates to native, no `Reflection.Emit`, C# 9 clean.
- **Shared code & B150 cost**: Shared diff against `ffxu-dev` is minimal (`game.rs` +3, `ffx_unity.h` +1, `formation.rs` 2 `pub(crate)`, `abi/mod.rs` +1, `lib.rs` +1). B150's picker 2.43 ms mean / 3.45 ms p99 open-page cost is B150's (noted, not modified here).

## Checks

- `tools/unity.sh check`: `FFXU compile ok` (both before and after fixes).
- `tools/native.sh clippy`: 0 warnings.
- `FFX_GAME_DIR=... tools/native.sh test`: 373 passed / 0 failed (`ffx-unity-core`: 368 unit + 5 integration; 0 game-gated skipped), plus `ffx-import::tests::describes_commands_from_the_players_archive`: 1 passed / 0 failed.
- `tools/unity.sh test EditMode "FieldMenu|AbilitiesPage|Kernel|PartyPicker|ItemsPage|EquipmentPage|Formation"`: 117 passed / 0 failed / 1 skipped (before fixes: 114 passed / 0 failed / 1 skipped; +3 new review tests).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3/3 exact map/update matches, 3/3 within 12/255, median/worst mean RGB diff 6.910 / 9.308 (`7`: 9.308, `15`: 6.910, `27`: 6.667).
- Live non-English check (`x-boss` hidden, `--devsave=12 --abilities-hurt-battle --language=jp`, 1280x720): PASS (`members 5/5 via B150 strip; targets via B150 cards (5); full-HP target refused; cast 0x302b on chr 5: HP 286->380, MP 84->80`; 0 exceptions/errors).
- Live hidden `x-boss` (`--devsave=100`, 4:3 1024x768, fixed build `ac55a0b9`): PASS (`7/7` members via B150 strip, 18-row list, `targets via B150 cards (7)`, `full-HP target refused`, 0 exceptions/errors). Verified live in `review-shots/d100-4x3/`: Classic outer panel is PS2 navy with square corners, Yuna shows 3 tabs (`技 1`, `特殊 3`, `白魔法 14`), Lulu shows 2 tabs (`特殊 3`, `黒魔法 14` — `Doublecast` in Special), Rikku shows 1 tab (`特殊 5` — `Use`/`Spare Change`/`Bribe` all in Special, no bogus `Other` tab).
- Live GPU `x-left` (`--devsave=12 --abilities-hurt-battle`, 1861x1024, both looks, fixed build `ac55a0b9`): PASS (`members 5/5 via B150 strip; targets via B150 cards (5); full-HP target refused; cast 0x302b on chr 5: HP 286->380, MP 84->80`; 0 exceptions/errors; note: an earlier `--fresh` attempt timed out inside the test's 35 s cold-import battle setup under 80% box CPU with 3 other players starting together). Verified live in `review-shots/xleft-d12/`: both Remastered and Classic PS2 navy outer panel render cleanly, Cure heals Lulu 286→380 and drops Yuna MP 84→80.

## Pictures kept under `.scratch/`

- `.scratch/abilities-page/review-shots/jp/` (Japanese 720p check, Remastered & Classic + target cast).
- `.scratch/abilities-page/review-shots/d100-4x3/` (4:3 1024x768 on fixed build `ac55a0b9`: Classic PS2 navy outer panel, `+0x18` tabs on all 7 members).
- `.scratch/abilities-page/review-shots/xleft-d12/` (`x-left` GPU 1861x1024 on fixed build `ac55a0b9`: Remastered & Classic outer panel, B150 target cards, Cure cast HP 286→380 / MP 84→80).
- `.scratch/abilities-page/live/` (lane's 4:3, 16:9, 21:9, and target-cast pictures).

## Owner check

"Triangle › Abilities: pick a member. Tabs (Skill, Special, Wht Magic, Blk Magic — including Use and Doublecast under Special), MP and greyed spells show with the game's descriptions. L1/R1 or the strip switches members. Cure a hurt member: the cards open, HP rises and MP drops; a full-HP member is refused. Try 4:3, 21:9, F7 (both Remastered and Classic PS2 navy outer panel) and Esc."

## Follow-ups

- **B150 picker open-page cost**: 2.43 ms mean / 3.45 ms p99 main-thread work while a member page embeds the strip (B150's scope, not B152's).
- **Cross-language devsave member names**: Loading a Western devsave with `--language=jp` decodes US-encoded `SAVE_NAMES` bytes through the JP charset via shared `UiText.Member` (affects all menus equally).
- **Aeon target list overflow**: If a mod or future ability enables field use on >5 aeons (`0x80` flag), `.abilities-target-list` has `overflow: hidden` without list windowing (no stock FFX command sets `0x80`).
