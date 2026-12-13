ready ec05f2d59

# B284 reserve-weapons

## Change
- Native (689ec3c6a): `equipped_gear_models` in party_picker.rs is now shared (the party picker's `read_gear_model`
  rule: save weapon record +0xc model, `0x4000|n`). `ReserveMember` carries `weapon_model`/`armour_model`; new export
  `ffxu_battle_reserve_gear(g, out, cap)` (u16 pairs per reserve member, header updated).
- Unity (70af012f5): new `UI/Battle/ReserveGearStage` loads each reserve member's worn weapon/armour once (per battle
  or when the worn model changes), binds them to the posed holder's attach points 0x0e/0x0f like
  `PartyPickerStage.AssignGear` (GearRoot, rigid parts, Rikku's claw follow + forearm hide), on HiddenLayer, one rule
  for every reserve member. `StateView3D.PlaceReserveGear` runs after the reserve idles; `BattlePortraits.DrawCell`
  draws `ReserveGear.PiecesOf(holder)` for reserve cells (on-field cells keep the game's held actors). The B272
  "stage the game's gear actors" path and its "not loaded by game" excuse are gone. Swaps, an in-battle weapon change
  (model id changes → old piece destroyed, new loaded), F7 (SyncDetail), leaving/entering battles (Clear) all go
  through the same wants list; Made/Destroyed counters prove no leaks.
- d01fc08ab: cost hooks (ReserveGearStage.Measure) reported by `--battle-ux-reserve-cost-seconds`.
- 11430d203: `--battle-ux-swap-reopen` (part2-swap reopens the list on a later turn: the swapped-out member must be
  listed and every reserve cell must draw its gear); docs/dev-tools.md.
- 940657366 and ec05f2d59: merged ffxu-dev (clean; the last brings only B286's test-isolation code and docs).
- 8f1df5d31: self-test only. The swap-reopen phase clicks again (up to 8 times, 2.5 s apart) when the game has not
  yet taken input, so 21:9 and 300% no longer stall.

## Pictures (all in .scratch/reserve-weapons/pics, developer saves 58 and 51, battle 34)
- `alldev-169-{remastered,classic}.png`, `alldev-219-{remastered,classic}.png`, `alldev-big-*` (UI 300%): the
  Change list; every reserve portrait holds its weapon (Wakka's ball, Kimahri's lance, Auron's sword).
- `zoom-169-both.png`, `zoom-big-both.png`, `alldev-219-both-half.png`: crops of both looks side by side.
- `before-after-169.png`: the list before (ffxu-dev, no weapons) and after.
- `reopen-*-{remastered,classic}.png`: mid-battle swap (Tidus out), list reopened a turn later; Tidus holds his
  sword in the reserve cell. `reopen-big-*`: same at UI 300%. `reopen-219-zoom.png`: 21:9 reopened list, both looks (Wakka's ball, Rikku's claws).

## Tests
- `tools/unity.sh check` OK. EditMode `Portrait|BattleMenu|ReserveIdle|PartyPicker|BattleInfo` 112/112 on ec05f2d59 (the brief's
  filter misses BattleInfoTests, where the 3 new ReserveGear tests are; the BattleInfo run is 11/11).
- `tools/native.sh clippy` OK; `tools/native.sh test` core 574 passed, 0 failed, 2 ignored. New
  `reserve_members_carry_their_equipped_gear_models`: fails without the change (the fields/export do not exist).
- Self-tests: `--selftest-battle-info=all-dev` PASS "reserve cells with held weapons 4/4" at 16:9, 21:9 and 300%,
  0 log errors. Without the change the check fails: the old code staged 0 gear actors for reserve holders (B272
  review), and the old self-test excused it as "not loaded by game"; the new check needs HeldDrawCount>0.
  `--selftest-battle-ux=part2-swap --battle-ux-swap-reopen` PASS "swapped 3 -> 1; reopened list: 4/4 reserve
  portraits hold their weapons" at 16:9 (x-left 940657366, x-boss 8f1df5d31), 21:9 (x-left 8f1df5d31) and 300%
  (x-boss 8f1df5d31), 0 log errors. 8f1df5d31 re-clicks Party while the game is not yet taking input (the 21:9
  and 300% runs stalled before it).
- The 3 EditMode ReserveGear tests fail without ReserveGearStage (the type and the PiecesOf rule are new).

## Cost (exclusive, windowed 1861x1024 on x-left, devsave 51, battle open on the Change list)
- Reserve gear placement: 0.0332 ms/frame, 0.00 B/frame over 4230 frames, 8 pieces live. Loading happens once
  per battle or worn-model change, never per frame.
- Change list held vs idle: main +0.035 ms, render thread +0.092 ms, GPU +0.005 ms.
- Leaks: Made == Destroyed after Clear (leaving battle), checked by the EditMode test and the self-test.

## Sweep
- `tools/xleft.sh sweep 7 15 27` on 940657366: 3/3 PASS, 3 exact map/update matches, worst mean 9.262/255.
  8f1df5d31 only changes the self-test.

## Owner check
B284 reserve weapons: start a battle with someone in reserve, open the Change (Party) list. Every reserve portrait
holds its weapon, in Remastered and Classic (F7 switches and they stay). Swap someone out, wait a turn, open the
list again: the one you swapped out holds their weapon too. Change a reserve member's weapon between battles: the
new weapon shows.
