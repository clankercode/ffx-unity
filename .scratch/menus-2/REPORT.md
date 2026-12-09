ready d3873216
# B182 menus-2

Pictures: `.scratch/menus-2/pics/{before,after}/`; befores for 4-6 are the owner's reports.

**1 Abilities size.** Cause: an empty list hid the tabs and added a line, so the panel's height changed. Fix: a placeholder tab and an overlaid empty line (`FieldMenu/AbilitiesPage.cs:57,165,429`). Pictures: abil-169/219, member0/4. Test plus self-test PASS. Check: "Members with no abilities and with many abilities: one size."

**2 Wheel steps sliders.** `PcMenuAudioRow.cs:87`: wheel up raises the value by the arrow step. PcMenuTests. Check: "Wheel over a Settings slider."

**3 Settings page remembered.** `UserSettings.SettingsPage` is saved, and `OptionsPanel.cs:746,757` reopens on it from the Esc menu and the title, across restarts. Picture: settings-169. Check: "Leave on Game, reopen, restart."

**4 Results fill.** Cause:
- The bars and amounts eased to each count and then stopped, so they stepped at the update rate (×2 brings 2 updates in one frame and 0 in the next).
- The clip's width changed every frame, forcing a layout.

The view costs 0.024 ms (UI panels 0.03 ms). The longest gaps have 0 ms of main-thread work: GPU/present waits or GC. Fix:
- `Battle/CountFollow.cs` follows the count's measured speed and catches up within 0.1 s.
- Bars and clips move by translate (`BattleEndView.cs:955-1014,1053,1153`).
- `--results-legacy` keeps the old ease.

x-left exclusive, ×2, legacy vs new:
- work mean 2.54/2.44 vs 2.55/2.50 ms; p95 5.86/5.75 vs 5.57/6.17; worst 9.3/16.4 vs 18.3/11.1: unchanged (noise)
- step spread 1.13/1.29 vs 0.44/0.35 (3× more even), 0 stalls
- view allocations 58 vs 16 B/frame

25 KB/frame of GC comes from elsewhere (LateUpdate scripts, SRP); needs a BACKLOG entry. ResultsCountFollowTests 5/5. Check: "Win at ×2: bars rise smoothly."

**5 Hover card.** `spoil_gear.rs` and `Battle/WonGearCard.cs`: the card shows name, "Weapon · for <owner>", stats and abilities, and the owner's name sits beside the item. Pictures: card-169/219. Live: `アイスブランド|Weapon · for ぅずさてつ|Power 16 · Crit +3%|氷攻撃`. ResultsGearCardTests. Check: "Hover won gear."

**6 Equipment preview.** `FieldMenu/EquipmentPreview.cs` reuses the spoils stage (B107 cost +0.08 ms; not measured separately). The highlighted piece turns slowly in the lower right; the self-test passes `lowerRight=True` in both looks. Pictures: equip-169 weapon (both looks) and armour; equip-219. Check: "Browse gear; the model turns lower right."

**Checks.**
- `unity.sh check` OK
- EditMode filter 265/265
- native clippy/build/install OK, tests 424/0/3
- sweep 7/15/27 3/3 exact

**Lua-first.** C# changes to existing UI Toolkit views. No Lua surface needed.
