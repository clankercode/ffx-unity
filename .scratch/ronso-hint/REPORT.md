ready 5fa6bfadb

# B270 ronso-hint

## API 10 fields and sources
Read-only, zero-GC C ABI `ffxu_ronso_record` (`native/ffx-unity-core/src/ronso.rs`, `FfxGame.Ronso.cs`); API 1–9 mods are unchanged.
- `ffxu.state.battlers[i].ronso_rage` / `enemies[i].ronso_rage`: Lancet command ID (`0x3068`..`0x3073`) or `nil` (party members / non-teachers / API 1–9). Read from active enemy actor (`actor[20+k] + 0xdc8 != 0`) spoils pointer `actor + 0xf88 -> +6` (`u16`), matching `ffx-battle`'s `after_damage.rs`.
- `ffxu.state.kimahri`: read-only `{ joined, in_battle, rages }` (API 10 only):
  - `joined`: `MsGetSavePlyJoin(3) != 0` (`g_PlySave[3] + 0x2c` bit 0, active or reserve).
  - `in_battle`: `g_BtlStatus != 0 && actor[3] + 0xdc8 != 0`.
  - `rages`: read-only learnt Ronso Rage IDs via shared `status_overdrive::learned_overdrives_into` (`STATUS_ROM` / `st_number.bin` + `MsGetSaveCommand(3, id)`), identical to Triangle › Overdrive.
- Events (API 10, `RonsoTracker`): `rage_learnt(command_id)` (in battle only, never on load) and `enemies_changed()` (enemy indices/dead/`ronso_rage` or `kimahri.joined` changes).
- Window option `bare = true` (API 10): draws without `.ui-panel` box/border/padding.
- Bundled mod `StreamingAssets/mods/ronso-hint` (`enabled = true`, API 10, event-driven) + original 64×64 Ronso medallion PNG (`tools/make-ronso-icon.py`, no game art). Documented in `docs/modding.md`.

## Teaching enemies verified against game data
`ronso::tests::game_data_ronso_rage_census_matches_status_rom` checked all 12 `st_number.bin` Rages (`0x3068` Jump starting + 11 learnable) across every `mNNN.bin` spoils record (29 teaching monsters, 0 invalid values, 0 underwater):

| Rage | Command | Teaching enemies |
|---|---|---|
| Fire Breath | `0x3069` | `m055` Dual Horn, `m056` Valaha, `m057` Grendel, `m228` Dual Horn |
| Seed Cannon | `0x306a` | `m039` Ragora, `m040` Grat, `m221` Sandragora, `m234` Ragora |
| Self-Destruct | `0x306b` | `m193` Bomb, `m194` Grenade, `m218` Puroboros, `m226` Bomb |
| Thrust Kick | `0x306c` | `m195` YKT-63, `m196` YKT-11 |
| Stone Breath | `0x306d` | `m185` Basilisk, `m186` Anacondaur |
| Aqua Breath | `0x306e` | `m087` Chimera, `m088` Chimera Brain, `m227` Chimera |
| Doom | `0x306f` | `m050` Ghost, `m220` Wraith |
| White Wind | `0x3070` | `m021` Dark Flan, `m219` Spirit |
| Bad Breath | `0x3071` | `m064` Malboro, `m065` Great Malboro |
| Mighty Guard | `0x3072` | `m085` Behemoth, `m086` Behemoth King |
| Nova | `0x3073` | `m100` Omega Weapon, `m276` Nemesis |

## Tests (verified failing without their change)
- Native: `tools/native.sh clippy` clean (`-D warnings`); `tools/native.sh test linux -p ffx-unity-core --lib -- ronso status_overdrive` -> **6/6 passed**, 0 skipped (`ronso` reader + `status_overdrive` + full game-data census).
- Unity: `tools/unity.sh check` ok; `tools/unity.sh test EditMode "ModdingTests"` -> **114/114 passed**, 0 skipped. Mutation check disabling API 10 gating, `bare`, `ronso-hint` rules, and `RonsoTracker` failed **4/4** new tests (`Api10ExposesKimahriAndEnemyRonsoRageReadOnly`, `Api10BareWindowOptionIsApi10Only`, `BundledRonsoHintMarksOnlyLivingUnlearntTeachingEnemiesWhenKimahriJoined`, `Api10RonsoTrackerFiresRageLearntOnlyInBattleAndEnemiesChangedOnlyOnChanges`).

## Live checks, pictures, cost and sweep
All live runs used developer saves with `--mods --assume-focus --language=en` and 0 log-scan exceptions:
- **Teaching + Lancet (`--devsave=45 --battle=30,0,4`)**: PASS. Both Basilisks (`0x306d`) show the icon (`before-lancet.png`, zoomed `before-lancet-zoom.png`); Kimahri Lancets Basilisk A -> `ffx mods: rage_learnt 0x306d` -> both icons vanish immediately mid-battle (`after-lancet.png`, zoomed `after-lancet-zoom.png`).
- **4:3 + UI scale 1.5 (`1024x768`, `--ronso-ui-scale=1.5`)**: PASS (`4x3-scale15.png`), icons crisp and well-placed.
- **No teaching enemy (`--devsave=45 --battle=34,0,0`)**: PASS (`no-teach.png`), Larva + Gold Element, 0 icons.
- **Before Kimahri joins (`--devsave=7 --battle=30,0,4`)**: PASS (`unjoined.png`), `joined=False`, 2 Basilisks, 0 icons.
- **Cost (`x-left --exclusive`, 1861×1024 Vulkan, 2 icons, 6 s A/B/A/B)**:
  - `GPU during the run: others 0.5% on average, 1.1% at most (18:38:18 gnome-shell:1.1), over 19 samples; GPU busy 51% on average; shader clock 800-1245 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 30% at most`.
  - Off (off-1 / off-2): `mods` 0.000 ms, `mods alloc` 0 B, frame GC p95/p99 2480/2480 B, `mainWork` 2.860 / 2.874 ms, `render` 1.361 / 1.339 ms, `gpu` 3.176 / 3.169 ms.
  - On (on-1 / on-2, 2 icons): `mods` **0.063 / 0.063 ms**, `mods alloc` **0 B mean / 0 p95 / 0 p99**, frame GC p95/p99 **2480/2480 B**, `mainWork` 3.429 / 3.264 ms, `render` 1.355 / 1.409 ms, `gpu` 3.486 / 3.513 ms.
- **Sweep (`tools/xleft.sh sweep 7 15 27`)**: **3/3 PASS**, 3 exact map/update matches, median/worst RGB diff 6.889 / 9.370 (7: 9.37, 15: 6.889, 27: 6.681).

## Left in `.scratch/ronso-hint/`
`PROMPT.md`, `STATE.md`, `REPORT.md`, `icon-preview.png`, `before-lancet.png`, `before-lancet-zoom.png`, `after-lancet.png`, `after-lancet-zoom.png`, `4x3-scale15.png`, `no-teach.png`, `unjoined.png`. Both `x-boss` and `x-left` run folders cleaned (`clean --all`).
