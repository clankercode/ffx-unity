review equipment-page: land with follow-ups
8cb64102

Independent review of lane B153 `equipment-page` (code 107b03e9, ffxu-dev merge 7f88c24d, REPORT c6b2d1c2).
Reviewer: Opus (high). Fix commits are on `lane/equipment-page`; ffxu-dev (docs only) merged in dcf7f7da and 8cb64102.

## Findings

**Important, fixed (7a7c1d66): the CELESTIAL badge used a test the game does not use.**
`native/ffx-unity-core/src/equipment.rs:348` (`read_gear_record`) marked a weapon celestial when `g_Equipment +3`
had bit `0x01` set or its formula was `0x11..=0x13`. The game's own test is `TkFindLegendWeapon` (`0x008c30e0`):
`+3 & 4`. Bits `0x1`/`0x8` mark other key weapons; `TkBtlEndCheckLegendWeapon`'s `& 0xd` lumps them in. Live
(new self-test log line): on devsaves 90 and 105 Brotherhood (slot `0x5001`) reads `flags=0x08`, and exactly the 7
weapons with `flags=0x04` are the celestials (one per character, formulas 0x11/0x12/0x13). The lane's own
`d90-4x3/03-weapon-hover-compare-remastered.png` shows **Brotherhood tagged CELESTIAL** (taken at 19:44 with the
earlier `& 0x08` test, two minutes before 107b03e9 changed it). HEAD's `0x01 || formula` test happens to give the
right answer on these saves only because every celestial also has a 0x11-0x13 formula. Now `+3 & CELESTIAL_FLAG
(0x04)` only. New test `celestial_is_flag_bit_4_only` (0x04 yes; 0x01, 0x08, formula 0x11 alone, armour no). The
fixture, header (`ffx_unity_equipment.h`), `native/README.md` and the EditMode fixture now say the same.

**Small, added (38636ae8):** `EquipmentPageSelfTest.cs:213` logs every key/celestial weapon's raw flag byte and
formula, so a run shows the game's own marks (this line found the bug). Log only; the PASS rule is unchanged.

**Nit, not fixed (`EquipmentPageSelfTest.cs:602`):** `celestials=` in the PASS line counts each sighting across
repeated audits, not distinct weapons (d105: 10 for 7 celestials). Harmless; count distinct slot ids if the number
is ever used as a gate.

Checked and sound (no change):
- **B29.** `equipment.rs` only reads through `Overlay`/`Source`; the fake memory writer lives only under
  `#[cfg(test)]`. Every change goes through DirectInput taps while `MainMask & 0x10` is up. Hover only fills the
  compare pane. Driver gates: SettleUpdates 5, a 1 s commit hold after Confirm/Cancel, wrong-way and stall aborts,
  a 5 s timeout, and `PlayerActedThisFrame`. Pump clears owned taps on menu close, block, room change or overlay.
- **Double clicks.** A second click during the game's scroll, the HP/MP dialog or a list close is refused by the
  commit gate. The game's own list confirm also sets state 0xf and bumps `+0x45`, so the input is no longer ready
  and a repeat can't equip twice.
- **Native guards.** Counts are clamped: players ≤ 8, entries ≤ 201, text ≤ 256. `ms_get_save_weapon` clamps
  0..200. While Equipment is shut the observer is one `AtomicBool` load (lock-free, zero allocation), inside
  `catch_unwind`. Wire FXEQ v1 agrees between the header, Rust and C#: 72-byte header, 40-byte records,
  length-prefixed text. The C# parser rejects short or corrupt input.
- **Drawn = game.** The stat preview is `MsSetSaveParam`-exact (Luck lo=0 at k=6, as upstream). List order is
  `MsGetSaveWeaponList` plus the armour unequip row `0x0100_0000` → 0xff (`MenuWeapon_BuildKindList` /
  `TkMn2BuildItemList(0x14)`). L1 = previous member, R1 = next, both wrapping; L2/R2 page by `+0x34`. The
  post-close `Save.Members` readback matched on devsaves 52, 90 and 105.
- **Shared code.** `MenuUp()` gaining `EquipmentOpen` only feeds `CursorPolicy.Visible` (the mouse cursor), so
  nothing pauses or hides wrongly. The page renders per decoded snapshot, not per frame, and `CopyInto` reuses
  its buffer.
- **USS.** `ffxu.uss` defines no tokens (no stylesheet in the project uses variables), so the hard-coded colours
  follow the existing pattern.
- **Lua first.** Keep this page in C# for now: it reuses B80's `GearCompareModel` and must pace B29 scan codes.
  `EquipmentState`/`EquipmentModel` are already split from the view, which is what a later Lua UI needs.

## Checks (after the fixes)

- `tools/native.sh clippy && build linux && install-unity linux && test`: clippy clean, core **347 passed / 0
  failed / 2 ignored** (346 before, +1 new test), the 3 integration binaries pass, c_smoke ok, 0 game-gated skips.
- `tools/unity.sh check`: ok. `tools/unity.sh test EditMode "FieldMenu|EquipmentPage|GearCompare"`: **55/55**.
  `tools/unity.sh build linux64`: Succeeded (0 errors).
- `--selftest-equipment-page` on the fixed player:
  - devsave 52, hidden on x-boss: PASS members=7 testedChr=4 weapon=503b->05 armour=502f->07 4ab=3 emptySlot=14
    celestials=0 singleChoice=2; Brotherhood `flags=0x08 celestial=False`.
  - devsave 90, x-left windowed 1024×768 (4:3), both looks, `--language=en`: PASS members=7 testedChr=0 weapon=5001->00
    armour=5042->2d 4ab=7 emptySlot=36 celestials=3 singleChoice=0; Brotherhood `flags=0x08 celestial=False` and no
    badge in the pictures (the lane's picture had one).
  - Before the fix: devsave 52 on x-boss PASS, devsave 105 on x-left PASS (log-scan ok).
- `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches, median/worst mean RGB 6.897 / 9.347.
- `python3 -I tools/check-privacy.py`: clean before each commit. Settings/ProjectSettings/Packages restored.
- Both boxes' run folders cleaned (`clean --all`).

## Pictures kept

`.scratch/equipment-page/review/d90-4x3-en/` (fixed player, English, both looks: slots, weapon hover-compare,
armour, HP/MP dialog; Brotherhood without the badge). `review/d90-4x3-after/` is the same set from a run without
`--language`. A fresh sandbox's GameSetting.ini defaults to `Language=jp`, so the English devsave names decode as
kana there; that is test setup, not this lane. `review/d105-before/01-slots-remastered.png` is the pre-fix run
(Nirvana correctly tagged).

## Follow-ups (for the lead)

1. **Stack merge with B151 items-page.** A trial `git merge-tree HEAD lane/items-page` conflicts in `game.rs`,
   `tests/smoke.c`, `ffx_unity.h`, `FieldMenuView.cs` and `Ui.cs`. Each side adds its own reader or page next to
   the other's: keep both. B151 makes `FieldMenuView` Render/SyncLook/Pump generic over pages (`AnyPageOpen` in
   Ui.cs); this lane special-cases Equipment on the same lines, so keep B151's generic form and give
   `EquipmentPage` the page interface's `Render(s, game, text)`/`Pump`. B150 party-picker also edits
   SyncLook/Pump.
2. Self-test `celestials=` counts sightings, not distinct weapons (nit above).
3. Self-tests and pictures should pass `--language=en` (or the lane's default), or a fresh sandbox shows Japanese.
4. The HP/MP dialog picture shows `HP 2820 / 520`. That is the game's own state (`ply_save +0x1c` HP above the
   new `+0x24` maximum, offsets as upstream `TkMenuGetHP`), which is exactly why the game asks. It is not a reader
   bug, but a player may read it as one; the page could dim or annotate the current HP while that prompt is up.
5. Worn-by-another-member badges are tested only in EditMode (vanilla gear is character-bound); check once with a
   save where that happens, if one exists.

## Owner check

In a build, open Triangle › Equip on the Airship (devsave 105) or at Mt. Gagazet (devsave 90). Switch members with
L1/R1 or the top strip and open each weapon list. **CELESTIAL** should appear only on the seven celestial weapons
(Caladbolg, Nirvana, Masamune, Onion Knight, Spirit Lance, World Champion, Godhand), never on Brotherhood. Hover a
few weapons: only the compare pane and the coloured stat deltas should change, not the game's cursor. Click one to
equip it and close the menu: the game's own equipment should match. Try a double click and a click while the list
scrolls: it equips once, the right piece. Check both looks (F7) and a 4:3 and a 21:9 window.
