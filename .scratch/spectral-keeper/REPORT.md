ready af8d296c9

# B334 spectral-keeper: hide event-prop battlers; mines & physical KO push

Branch `lane/spectral-keeper`, merged with `ffxu-dev` at `3ca535ce3` (`af8d296c9`, clean).

## 1. Circles rule & full-game census

- **Cause:** Spectral Keeper's 7 glyph-circle actors (`#21..#27`, `m146`, 10,000 dummy HP) keep `STAT_CURSOR` (`+0xdd9 = 1`) on empty circles so Trigger Command **Move** (`0x3103`) can aim at them, so they passed B292's cursor-only rule.
- **Game rule (`+0xddd`, `STAT_EVENT_CHR`):** `m146` sets property `0x50` (`+0xddd = 1`) and `0x159` (`+0xdde = 0x3103`). In `MsGetCursorTarget` and `TOBtlMakeTargetChrStatusBit` / `TOBtlMakeTargetCommandBit`, `+0xddd != 0` marks an interactive battlefield event object excluded from all normal combat commands (`+0x1a` bit `0x800 == 0`: Attack, Scan, Skills, Specials, Items, White Magic, Overdrives, higher Black Magic) and targetable only by Trigger Commands or tier-1 elementals (`+0x1a` bit `0x800`).
- **Fix (shared battler list, native `battle.rs`):** Extended `not_a_target(index, cursor, id, event_chr)` to `cursor == 0 || (index >= 20 && (id == 0xffff || event_chr != 0))`, setting existing battle-view bit `0x80` (`BattlerInfo.NotTarget`). Every consumer of `BattlerInfo.Listed` / `NotTarget` (`ffxu.state.battlers`/`enemies`, `boss-bars`, `encounters`, `capture-helper`, `EnemyLimitRules`) hides them at once with no Mod API version bump and zero per-frame allocations (one extra byte read per battler in native). Target hands/outlines/battle-menu target rows still read `view.MonsterTargets` (`TOBtlMakeTargetTargetBit`) and `CtbBar` still reads `MsGetCTBlist`, so **Move** / **Open lock** / **Use crane** / **Thunder** targeting and Glyph Mine CTB countdowns stay intact.
- **Census (all 361 monster scripts + 2,176 formation scripts, `command.bin` `+0x1a`):** Exactly **4** monster IDs across **4** real formations (+4 debug `zzzz00_*` rooms) ever set `STAT_EVENT_CHR` (`+0xddd != 0`):
  1. `dome02_00` (Spectral Keeper): 7 × `m146` Circle (10,000 HP, `+0xdde = 0x3103` Move-only, all-immune `0x06fe`, hidden from Sensor)
  2. `cdsp02_00` (Oblitzerator): 1 × `m133` Crane (65,535 HP, `+0xdde = 0xff`, Thunder ×3 + `Use crane`)
  3. `stbv00_10` / `stbv00_11` (Evrae Altana): `m162` + `m171` Gate Lock (500 HP, `+0xdde = 0xff`, magic-immune, hidden from Sensor, `Open lock`)
  - **0** real enemies, bosses, or multi-part combat appendages (Sinscales `m115`, Gui Head/Arms, Negator, Mortibody, Mortiorchis, Genais, Yu Pagodas, Penance Arms, Mortiphasm) set `+0xddd != 0`; all stay listed.

## 2. Glyph Mines

- **Verified drawn in both looks (no fix needed):** In `--battle=71,0,0` (`dome02_00`), once Spectral Keeper reaches turn 5 (`v23 >= 4`), it casts Glyph Mine (`24653`), activating `ChrSetEffect7` on two circles (`#21`, `#25`; `running=13`, `[10:id=0x00000719,chr=25,k=7]` and `[13:id=0x00000715,chr=21,k=7]`) and putting them on the CTB bar (`f=0x81`, `not-target,ctb`). Both Remastered (`pics/sk-mines-remastered.png`) and Classic (`pics/sk-mines-classic.png`) clearly show the glowing purple/cyan mine sigils and wisps, with `E`/`A` in the CTB bar and `plates=0`, `bossBar=True`.

## 3. Physical KO ragdoll hit force

- **Before (owner 18:33 log):** `Forces()` used `log10(dmg) * 0.45 * 10` (only `14–15 u/s` for 1415–2757 dmg), skipped hits `< 1000`, pushed the victim from its own feet (near-zero/arbitrary XZ direction), and missed lethal hits whose damage number arrived 1–3 updates before `Dead` flipped (updates 11300 & 11392 got no push at all).
- **Rule (`RagdollDirector.cs`):** Pure static `HitPushSpeed(damage, maxHp, physical, directHit)` and `HitPushDirection(bodyPos, targetPos, attackerPos, directHit)`. Nearby splash keeps `6..22 u/s`. Direct hits on the struck KO'd fighter scale with `log10(dmg) * 0.55 * 10 * (1 + 0.35 * dmg/maxHp)`, with a `1.45×` kinetic boost for physical hits (`s.Effects.Magic < 0`), clamped `8..44 u/s`, directed away from `ActingActor` (fallback `AwayFromFiends`), plus catch-up for lethal numbers landing up to 4 updates before KO. Zero per-frame allocations.
- **Live numbers:**
  - Spectral Keeper physical KOs (`magic=-1`, `acting=20`): `1174` → `speed 28`, `2268` → `speed 31`, `2440` → `speed 32`, `2478` → `speed 32` (up from `14–15`; Wakka clearly knocked off his circle in `sk-mines-remastered.png`).
  - Party Attack (`cmd=0x3000`): verified `magic=-1` (physical).
  - Magic KOs (Thunder Plains `34,0,0`, `magic >= 0`): `406` → `speed 19`, `408` → `speed 19` (was `0` before `< 1000`).

## Tests & checks

- **Native fail-before / pass-after:** `battle::tests::not_a_target_is_the_cursor_flag_or_an_empty_monster_slot` failed before (`left: 0, right: 128` on `STAT_EVENT_CHR=1`) and passed after. `tools/native.sh clippy` clean; `tools/native.sh test linux` **747 passed, 0 failed, 4 ignored** (0 game-gated skipped); `build linux` + `install-unity linux` verified by matching SHA256.
- **Unity check & EditMode:** `tools/unity.sh check` ok; `tools/unity.sh test EditMode "BattleInfo|BossBar|Modding|Sensor|Encounter|Ragdoll|BattleHud"` **242 passed, 0 failed, 1 skipped** (new tests in `BattleInfoTests` and `RagdollTests`, including B292 regression tests).
- **Live runs (`x-left` windowed GPU + `x-boss` hidden):**
  - Spectral Keeper (`--battle=71,0,0`, `x-left`, `20261214-191723-1132480`, exit 0, log-scan 0 errors): `not-target hidden=7 kept=1 windows=0 plates=0 bossBar=True: #20(m129,f=0x11):target,listed,ctb #21..#27(m146,f=0x80):not-target`; `mines active mined=2 running=13 plates=0 bossBar=True` (`#21`, `#25` `f=0x81:not-target,ctb`).
  - Evrae Altana (`--battle=55,1,0`, `x-boss`, exit 0): `hidden=3 kept=1 plates=0 bossBar=True` (`m162`, `m171`, `m255` hidden).
  - Oblitzerator (`--battle=15,0,0`, `x-boss`, exit 0): `hidden=1 kept=1 plates=0 bossBar=True` (`m133` hidden).
  - Party-Attack / magic KO revive check (`--battle=34,0,0`, `x-boss`, exit 0): `speed 19` on 406/408 magic KOs.
- **Sweep (`x-left`):** `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/spectral-keeper tools/xleft.sh --host x-left sweep 7 15 27` → **3/3 PASS**, 3 exact map/update matches, median / worst mean RGB diff **6.913 / 9.059**.
- **Cleanup:** `x-left` and `x-boss` cleaned (`clean --all`). `.scratch/spectral-keeper/` keeps `pics/` (6 cited screenshots) and check logs.
- **Follow-ups:** None.

## Owner check

Try in build NNN: fight Spectral Keeper (`dome02`) with `boss-bars` and `encounters` on — only Spectral Keeper's boss bar shows (no Circle A–F bars or HP labels, even after Glyph Mines appear on the CTB bar), Glyph Mines glow clearly on the circles in both Remastered and Classic looks, and heavy physical KO hits knock party ragdolls back with noticeably more energy away from the attacker (also check Oblitzerator's Crane and Evrae Altana's Gate Locks no longer show bogus HP bars).
