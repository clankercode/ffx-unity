land
reviewed head 8630f200b

# Independent Review: B334 spectral-keeper

Reviewed `lane/spectral-keeper` from implementer head `af8d296c9` through review fixes at `8630f200b`.

## Findings

1. **Event-prop rule (`+0xddd`, `STAT_EVENT_CHR`) and consumer audit — verified sound.**
   - Checked `upstream/ffx-rust` readers (`MsGetChrEventFlag`, `MsGetCursorTarget`, `TOBtlMakeTargetChrStatusBit`, `TOBtlMakeTargetCommandBit`) and writers (`MsSetChrStatInfo` prop `0x50` via `0x7018`/`0x70ab`, and `Native_704f_SelSetFieldDdd` `0x704f`). `+0xddd != 0` excludes an actor from normal combat commands (`+0x1a` bit `0x400`) and restricts it to event-targetable commands (`+0x1a` bit `0x800`: Trigger Commands and tier-1 elementals).
   - Independent full-archive census across all 361 monster scripts, 2,176 battle scripts, formation monster lists, and `command.bin` confirmed: `0x704f` is called 0 times; prop `0x50` is set by exactly **4** monster IDs (`m133` Crane, `m146` Circle, `m162`/`m171` Gate Lock) across **4** real formations (`cdsp02_00`, `dome02_00`, `stbv00_10`, `stbv00_11`) + 4 debug `zzzz00_*` rooms, and **0** real enemies or multi-part boss appendages.
   - ABI matches between `native/include/ffx_unity_battle.h`, `native/ffx-unity-core/src/battle.rs`, and `BattleModel.cs` (battler flags bit `0x80` -> `BattlerInfo.NotTarget` -> `BattlerInfo.Listed`). Every consumer is consistent: `ModRuntime` (`ffxu.state.battlers`/`enemies` feeding `boss-bars`, `encounters`, `capture-helper`, `ronso-hint`) and `EnemyLimitRules.ShouldShow` (`BattleHudView`, `SensorView`, `ModRuntime`) hide them; `CtbBar` / `BattlePortraits` still show mined circles in CTB order; `TargetList.Build` / `IsTargetable` (`BattleMenuView` rows, target hands, outlines) still read `view.MonsterTargets` so Trigger Commands keep working.
   - Visually verified the implementer's Remastered and Classic screenshots: Spectral Keeper's Glyph Mines render clearly in both looks with no circle plates/labels and only the real boss bar shown.

2. **KO push edge cases (`RagdollDirector.cs`) — two bugs found and fixed.**
   - **`HitPushDirection` non-finite overflow:** When `bodyPos`, `targetPos`, or `attackerPos` had `Infinity` or huge coordinates (`1e20f`), `sqrMagnitude` overflowed to `+Infinity`, passed `> 1e-6f`, and `Vector3.normalized` returned `(NaN, 0, 0)` (reproduced fail-before in EditMode) or `(0, 0, 0)`.
   - **`Forces()` hit filtering, multi-hit, and catch-up ordering:** `if (n.Colour == 1 || n.Value <= 0)` let MP-loss numbers (`Word == 0x3a`, `Value > 0`, `Colour == 0`) trigger ragdoll pushes; `seen` matched `prev.Effects.Numbers` without checking `o.Age < n.Age`, dropping repeated identical damage values in multi-hit attacks (e.g. `9999` + `9999`); and `catchupLethal` could let an older non-lethal hit in a multi-hit volley steal `Pushes == 0` from the younger lethal hit. Also `Blast()` logged `directSpeed` even when only a splash push applied.

3. **Fail-before verification:**
   - Reverted `event_chr != 0` in `native/ffx-unity-core/src/battle.rs`: `battle::tests::not_a_target_is_the_cursor_flag_or_an_empty_monster_slot` failed (`left: 0, right: 128`, exit 101); restored and passed.
   - Added `RagdollTests.HitPushSpeedAndDirectionHandleEdgeCasesWithoutNaNOrAllocation` before Fix 1: failed on `Infinity` (`non-finite direction (NaN, 0.00, 0.00)`); passed after Fix 1.

## Fixes Committed

- `335bc6a2e` — `lane(spectral-keeper): guard HitPushDirection against non-finite overflow`: guard `sqrMagnitude` with `RagdollGuard.Finite` and normalize by `Mathf.Sqrt(sq)`; added EditMode edge-case + 0 B `AllocCounter` tests covering tiny (`1`), huge (`int.MaxValue`), zero/negative damage, `maxHp` `0`/`1`/negative, zero vector (attacker at victim's spot), `NaN`/`Infinity`/`1e20f` positions.
- `b934f797b` — `lane(spectral-keeper): fix multi-hit, MP-damage, and catchup KO push filtering`: extracted pure 0-alloc `IsHpDamageHit` and `ClassifyHitNumber` helpers (rejecting MP loss `0x3a`, Miss `0x3b`, Immune `0x3c`, Overkill `0x3d`, heals, expired numbers; requiring `o.Age < n.Age` for `seen`; selecting the youngest HP hit for lethal catch-up), fixed `Blast()` `loggedSpeed`, and added EditMode + 0 B `AllocCounter` tests.
- `8630f200b` — `lane(spectral-keeper): add --not-target-trigger check to BattleInfoSelfTest`: added `--not-target-trigger` option (and documented in `docs/dev-tools.md`) to verify Trigger Commands target `NotTarget` event props and execute in live battles.

## Checks

- **Native:** `tools/native.sh clippy` clean; `tools/native.sh test linux` **745 passed, 0 failed, 4 ignored** (0 game-gated skipped); `tools/native.sh build linux` + `tools/native.sh install-unity linux` succeeded (matching SHA256 `1bd398cc...` across `.build/native/linux`, `Assets/FFXU/Plugins/Linux/x86_64`, and `.build/player/linux64`).
- **Unity:** `tools/unity.sh check` ok; `tools/unity.sh test EditMode "BattleInfo|BossBar|Modding|Sensor|Encounter|Ragdoll|BattleHud"` **244 passed, 0 failed, 1 skipped**; `tools/unity.sh build linux64` succeeded (0 errors).
- **Live (`x-left` windowed GPU, `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/spectral-keeper-review`, log-scan 0 errors on all 3):**
  - Spectral Keeper (`--devsave=98 --battle=71,0,0`, `20261214-195422-2097043`, exit 0): `hidden=7 kept=1 windows=0 plates=0 bossBar=True`; Trigger Command **Move** (`0x3103`, actor `#4`) targeted `[#24(not-target),#25(not-target),#26(not-target)]` (`notTarget=3`) and executed (`targets=0x01000000`).
  - Oblitzerator (`--devsave=58 --battle=15,0,0`, `20261214-195555-2142245`, exit 0): `hidden=1 kept=1 windows=0 plates=0 bossBar=True`; Trigger Command **Use crane** (`0x3102`, actor `#0`) targeted `[#21(not-target)]` (`notTarget=1`) and executed (`targets=0x00200000`).
  - Evrae Altana (`--devsave=58 --battle=55,1,0`, `20261214-195825-2206219`, exit 0): `hidden=3 kept=1 windows=0 plates=0 bossBar=True`; Trigger Command **Open lock** (`0x312f`, actor `#0`) targeted `[#21(not-target),#22(not-target)]` (`notTarget=2`) and executed (`targets=0x00200000`).
- **Sweep (`x-left`):** `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/spectral-keeper-review tools/xleft.sh --host x-left sweep 7 15 27` -> **3/3 PASS**, 3 exact map/update matches, median / worst mean RGB diff **6.891 / 9.221** (`7: 9.221`, `15: 6.891`, `27: 6.681`).
- **Privacy & Cleanup:** `python3 -I tools/check-privacy.py` clean; `x-left` and `x-boss` cleaned (`clean --all`).

## Follow-ups

None.

## Owner check

Try in build NNN: fight Spectral Keeper (`dome02`) with `boss-bars` and `encounters` on — only Spectral Keeper's boss bar shows (no Circle A–F bars or HP labels, even after Glyph Mines enter the CTB bar), **Move** still targets the glyph circles cleanly, Glyph Mines glow in both Remastered and Classic looks, and heavy physical KO hits knock party ragdolls back cleanly away from the attacker (also check Oblitzerator's **Use crane** and Evrae Altana's **Open lock** work with no bogus Crane / Gate Lock HP bars).
