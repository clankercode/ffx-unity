ready c289cd05a

# B292 battle-bars: HP labels only over real targets

Branch `lane/battle-bars`, merged with ffxu-dev at 22e02489c (merge c289cd05a, clean).

## The one cause (all four reports)

Every wrong label is an enemy slot the game itself never lets anyone aim at. The game's own target cursor
(`MsGetCursorTarget`, and `MsCheckTargetsGone` at battle end) skips any actor whose **cursor flag**
`+0xdd9` (STAT_CURSOR, actor property 0x52) is 0. Scripts clear that flag on props and on parts that die
with their holder: a monster's own script (`SetActorsProperty 0x7018` / `SetActorProperty 0x70ab` on
itself, `-13`) or the formation's battle script on a slot. FFXU listed every live monster slot
(`ffxu.state.battlers`/`enemies`, the `encounters` HP labels, outlines, Sensor/Scan, enemy OD gauges) and never
read that flag. A second, smaller hole: the game's battle setup (`MsSetRamChrData`) skips monster slots whose
ID is 0xffff, so an empty slot can keep `+0xdc8` (in battle) from the previous fight. That is a stale slot.

## Per report

| Report | Who clears the cursor flag | Before | After |
|---|---|---|---|
| 2026-12-13_1739_bika00_a "??? 1/1" over Tidus | formation script bika00_10 on slot #21 (m237 "???") | label "??? 1/1" | no label; Zu listed (live: `hidden=1 kept=1`) |
| 2026-12-13_1952_hiku15 Magic Urn + "Cid" | m149 Cid on itself; hiku15_00 on slot #22 (Urn) | Cid + Urn labels | Evrae only (live: `hidden=2 kept=1`) |
| 2026-12-13_2100_stbv00 Magic Urn with Evrae Altana | m120 Evrae Altana on slot #23 (Urn) | Urn label | Evrae Altana + both Gate Locks (live: `hidden=1 kept=3`) |
| 2026-12-13_1958_bvyt00_a Fire Rifles | m263 Rifle / m264 Fire Rifle on themselves | Rifle labels | 3 Warrior Monks only (live: `hidden=3 kept=3`) |

## Change (one place, the game's rule)

- **Native** (`battle.rs`): `not_a_target(index, cursor, id)` = cursor flag 0, or a monster slot (≥ 20) whose
  ID is 0xffff. It is sent as battle-view flag bit 7 (0x80, "not a target"). The bit is inverted, so an older
  library sends 0 and nothing changes (no ABI or version bump).
- **C#** (`BattleModel.cs`): `BattlerInfo.NotTarget` (bit 0x80) and `Listed` = `!NotTarget && (Monster || Shown)`.
  This is the one rule every FFXU list uses:
  - `ModRuntime.Battlers()` builds `ffxu.state.battlers`, `ffxu.state.enemies` and every Lua mod's list (HP labels,
    `encounters`) from `Listed`. Its Targetable fallback for older libraries excludes `NotTarget` too.
  - `EnemyLimitRules.ShouldShow` (HUD enemy OD gauges, SensorView, mod limit bar) refuses `NotTarget`.
  - Outlines, Attack › Target rows and click-to-aim already come from the game's own target lists (B92 TargetList),
    which honour the cursor flag.
- **Lua**: no new field and no mod-API version bump; the lists simply no longer hold non-targets
  (`docs/modding.md`).
- **Kept**: parts that clear only their exist/turn-order flags but keep the cursor flag stay listed. These are
  B92's Sinscales (m115), Gate Locks (m162/m171), and the multi-part bosses' real parts. A monster a script
  un-cursors for a while (Yu Pagoda, Seymour's Anima, Mimics, Penance's arms, …) reappears as soon as the game
  sets the flag back, because the flag is read every update.

## Class covered: census over every formation

`.scratch/battle-bars/census.py` read every battle file and every formation and monster script (disassembled,
in `.scratch/battle-bars/disasm/`, game-derived and not committed):
- 818 formations, 0 formation scripts missing, 1,354 monster slots kept.
- 156 slots can lose the cursor flag: 101 for good, 55 that a script sets back later.
- Hidden for good includes Cid, Magic Urns, Rifles/Fire Rifles, the Oasis and Gagazet "???", Belgemine, Isaaru,
  Mira, Nishida, Koma Inu, Cindy/Sandy/Mindy, Biran/Yenke, Crane, Kimahri's weapon and the nagi05/sins07 Sinscale
  placeholder.
- The full list is in `.scratch/battle-bars/census.txt`.
- None of the hidden ones is a part the game lets you aim at. Sinscales m115 (Echuilles) and Gate Locks clear only
  exist/turn order and stay.

## Tests (each fails without its change)

- Native `not_a_target_is_the_cursor_flag_or_an_empty_monster_slot`, against a fake battle memory. It checks that a
  formation monster and a party member are targets, cursor 0 on #21 sets 0x80, exist and turn order cleared with the
  cursor kept stays a target, ID 0xffff on #21 sets 0x80, and a party actor is never an empty monster slot. Mutants:
  - rule removed: fails with "cursor flag 0: not a target";
  - cursor-only rule: fails with "an empty monster slot is not a target";
  - always-hidden: fails with "a formation monster is a target".
- EditMode `BattleInfoTests`, with mutants:
  - `ANonTargetSlotIsNotListed`, `AStaleMonsterSlotIsNotListed` and `AHolderBoundPartGetsNoGaugeEvenWithTheBarFlag`
    fail with `NotTarget => false` (3/15 failed);
  - `AHiddenMultipartTargetStaysListed` fails with the naive "hide when exist/turn order clear" rule (1/15 failed).
  - Logs: `.scratch/battle-bars/logs/mut-*.log`.
- Gates on 64bb3e647:
  - `tools/native.sh clippy` clean;
  - `tools/native.sh test` 575 passed / 0 failed / 2 ignored;
  - `tools/unity.sh check` compile ok;
  - `tools/unity.sh test EditMode "BattleInfo|Modding|Encounters|BattleHud|MultipartBattle"` 134/134.
  - After the ffxu-dev merge (c289cd05a): clippy clean, native 679/0/4, compile ok, EditMode filter 134/134.
- Live self-test `--selftest-battle-info=not-target` (new, `docs/dev-tools.md`). In the battle, at the command
  window, every non-target must be absent from `ffxu.state.battlers`, the `encounters` labels and the OD gauges, and
  every living target must be listed. It checks three times and takes both looks. All runs were on x-left with
  `--devsave=58 --mods --battle-info-enable-encounters --not-target-expect`, all PASS:
  - `--battle=53,0,0` Bevelle (Rifles): hidden=3 kept=3
  - `--battle=52,0,0` airship Evrae (Cid, Urn): hidden=2 kept=1
  - `--battle=55,1,0` Evrae Altana (Urn, Gate Locks): hidden=1 kept=3
  - `--battle=45,0,1` Oasis "???": hidden=1 kept=1
  - Note: mods are off in automated runs unless `--mods` is given, which the first try lacked; the self-test now
    logs what it waits for every 5 s.

## Pictures (looked at)

`.scratch/battle-bars/pics/{bvyt,hiku,stbv,bika}-{remastered,classic}.png`:
- **Bevelle**: three "Warrior Monk A/B/C 1400/1400" labels, nothing over the rifles.
- **Airship**: only "Evrae 32000/32000"; no Cid or Urn.
- **Evrae Altana**: "Evrae Altana 16384/16384" and "Gate Lock A/B 500/500"; no Urn.
- **Oasis**: no label over Yuna (the old "??? 1/1"). The Zu has no label only because `encounters` labels revealed
  enemies.

## Cost

One byte read and one compare per battler per update, in code that already reads the actor. The C# side is two
property reads. Nothing measurable, so no benchmark was run.

## Sweep

`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-bars tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update
matches, median/worst mean RGB difference 6.886 / 9.334.

## Review

Left to the lead's independent review. A self-started read-only helper review was stopped before it finished, so it found nothing to apply.

## Owner checks

1. **Oasis (bika00)**: in the first fight with the Zu and its "???" (or any Oasis fight with a hidden "???"),
   nothing is labelled over Tidus or the party; the Zu keeps its label once revealed.
2. **Airship Evrae (hiku15)**: only Evrae has an HP label. Cid and the Magic Urn have none, and Lua
   `ffxu.state.enemies` lists only Evrae.
3. **Evrae Altana (stbv00)**: Evrae Altana and the two Gate Locks have labels, the Magic Urn has none.
4. **Bevelle (bvyt00)**: Warrior Monks/YKT/YAT have labels, the Rifles and Fire Rifles have none, and no enemy
   OD gauge shows for them.
