review multipart-battle: land with follow-ups
9dee2abb

Reviewed head 9dee2abb (REPORT; lane code a2f94e31) by an independent Opus-high reviewer. Review commits on top:
dd9da819 (merge ffxu-dev), da676bdf (docs), cbcb202c (Phoenix Down fix), then this file.

## Findings

1. **Phoenix Down did not list every KO'd ally (owner bug 2026-12-06 18:49). Fixed: cbcb202c.**
   - Before B92, ffxu-dev `BattleMenuView.cs:316` (`if (!b.Exists || b.Dead) continue;`) dropped every KO'd
     battler, so a revive item listed no KO'd ally at all. That is the build the owner played.
   - B92's FXBV v5 path is right. The rows come from the game's own cursor lists, and those lists hold the KO'd for
     a revive command. In ffx-rust `tolib.rs`, `TOBtlMakeTargetCommandBit` (0x008983f0) sets the dead mask
     (`0x0133d168`) to all ones when the command record's `+0x1a` has flag 0x40 (Phoenix Down, Mega Phoenix, Life,
     Full-Life, Revive). Otherwise `TOBtlMakeTargetChrStatusBit` (0x00898330) sets a bit only for the living
     (`MsGetChrStatDeath` == 0). `TOBtlMakeTargetTargetBit` (0x00898640) ANDs the masks (`0x0133d154/168/16c/170`)
     into the party list (`0x0133d180`) and the monster list (`0x0133d1d4`). So the masks already decide this, and
     Cure leaves the KO'd out, as the game does.
   - B92's fallback (an older native library, FXBV < 5) still dropped them. `TargetList.Build` and `IsTargetable`
     (`BattleModel.cs`, `if (b.Dead && !targeted) continue/return false`) kept only the KO'd ally under the cursor,
     so Phoenix Down listed one KO'd ally and hid the rest.
     - Fix: new `TargetList.DeadAimed`, two signs that the game gives, both stateless:
       - A KO'd battler under the cursor. The cursor can stand on a KO'd battler only when the command takes the
         KO'd (dead mask all ones); `TOBtlSetNextAction` starts such a pick on the first KO'd party member.
       - The game's list for the cursor's side (`target.Count`, from `TOBtlMakeTargetTargetBit`) holding more entries
         than that side has living battlers. This one matters once the cursor moves onto a living ally, which a revive
         item also takes. With only the first sign, the KO'd rows vanished there, and with them the body click and
         `PickTarget`, which only take actors in the list.
     - When either holds, every KO'd battler of that side is listed and targetable. Row, mouse/body click and
       `IsTargetable` agree, since `BattleMenuView.PickTarget`/`PickBodies` and the marks all key off the same
       `TargetList.Build` ids.
     - Limits, both on the old-library path only: a library too old to carry the list's length has only the first
       sign, so there the KO'd rows still go when the cursor is on a living ally; and the second sign reads the
       cursor's side only, so under a side-swappable revive pick moved to the monsters the KO'd allies are not listed
       as the other side.
   - KO'd allies stay in the battler list. `+0xdc8` is cleared on death only on the monster path (`death.rs:551`,
     guarded by `+0x3f5`; `save_param.rs:1031/1036` sets 0x303 for monsters, 0 for the party). `+0xdd2` is set only
     at `save_param.rs:893` and by stat 0x8e, never on death, so KO'd party members keep `Exists`.
   - Test: `BattleUiTests.TargetListListsEveryKoAllyForReviveAndNoneForCure`. Party 0 alive, 1 and 4 KO'd.
     - Revive, cursor on 1, the game's list of 3: v5 rows [0,1,4] in the game's list order, all targetable; the
       fallback the same.
     - Revive, cursor moved onto 0: both paths keep all three rows, and 1 and 4 stay targetable.
     - Cure, the game's list of 1: rows [0], and 1 and 4 not targetable on both paths.
     - No list length and the cursor on 0: rows [0], as Cure (the first limit above).
   - New check `--selftest-revive-targets` (docs/dev-tools.md), live on x-left, windowed, default look:
     - Battle: developer save 12, `--battle=34,0,0 --party=01000405ff020306` (Tidus, Yuna, Lulu).
     - How they were KO'd: the check has the acting member Attack its own party (`PickTarget` aimed at an ally,
       B94's way), 4 to 6 hits, until Yuna (0/475) and Lulu (0/380) are KO'd and Tidus stands (2/520). Tidus then
       opens Item › Phoenix Down.
     - The game's list for the pick has 3 entries, with the cursor on Yuna and after a walk onto Tidus. The v5
       party masks are [0x2 Yuna, 0x20 Lulu, 0x1 Tidus].
     - The list is read twice: with the cursor where the game puts it (Yuna), then after the check walks it onto
       Tidus. The before build had only the first read.

       | run | build | cursor on Yuna (KO'd) | cursor on Tidus (living) | result |
       |---|---|---|---|---|
       | before, fallback lists | da676bdf + the check | Tidus, Yuna: Lulu missing | not read | FAIL |
       | before, FXBV v5 | da676bdf + the check | Yuna, Lulu, Tidus | not read | PASS |
       | after, fallback lists | cbcb202c | Tidus, Yuna, Lulu | Tidus, Yuna, Lulu | PASS |
       | after, FXBV v5 | cbcb202c | Yuna, Lulu, Tidus | Yuna, Lulu, Tidus | PASS |

     - An earlier try on devsave 7 Besaid (8,0,0) can't work: that party is two (Tidus, Wakka), so KO'ing two left
       no one to act. The docs now say K KO'd need a party of K + 1.
2. **FXBV collision with B85 `battle-menu-ux` (follow-up, not fixed here).**
   - B85 appends R reserve records "last" (byte 71 = R, after the gear comparison) with no version bump. B92 appends
     the v5 target masks last and bumps to v5.
   - `git merge-tree` against lane/battle-menu-ux (3c1a6ad9) conflicts in battle.rs, ffx_unity_battle.h,
     BattleModel.cs, BattlePortraits.cs, CtbBar.cs and BattleUiTests.cs.
   - B85 also keeps `CtbBar.Targetable` on `Exists && !Dead`, which drops Sinscales and the KO'd again.
   - Whichever lands second must:
     - put R after the masks, or move both under one version with explicit offsets;
     - use `TargetList.IsTargetable` in CtbBar.
3. **Overlap with B91 `lua-api-2` (follow-up).**
   - Both add `ffxu.state.battlers` / a battler record and touch ModHost, ModRuntime and ModState. `git merge-tree`
     conflicts in all three.
   - B91 moves the mod host from Update to LateUpdate. Keep one `battlers` table: B92's fields (`index`, `name`,
     `letter`, `enemy`, `dead`, `targetable`) are a subset to merge into B91's.
4. **The dev win gives no spoils (docs fixed: da676bdf).**
   - `ffxu_request_battle_win` sets `BtlSetEndForced(2)`. That ends the battle with the fanfare, results and
     post-battle script, but no foe dies, so `MsGetItem` in `MsDamageCheckDeath` never runs: no AP, gil or drops,
     and a boss's on-death script steps are skipped. The docs said rewards; they now say otherwise.
   - END_FORCED=2 also overrides a boss's scripted forced loss. It is dev only (`BuildFlavor.IsDev` gate on the F12
     button and `--battle-win`; `BattleWinShortcut` returns on `!BuildFlavor.IsDev`; `IsRelease` is a compile-time
     const), so this is a note, not a fix.
5. **Garuda (devsave 7 `--battle=8,0,4`) is not a B92 bug.**
   - `--selftest-multipart` fails there: "battle never reached depth-0 menu". That battle is Yuna's scripted summon
     tutorial with no free command turn (dev-tools.md:733/:757), not the lane's `!BattleActive` gate.
   - The normal battle 8,0,0 passes.
6. **Avatars.**
   - With the `Shown` gate gone, `BlockReason` waits for `GameStateView.Drawn`, an active posed model and about
     0.25 s of warm-up, so an actor before it spawns shows its letter, never an empty frame.
   - Live: every Sinscale (shown=False, +0xdd2=0) has its avatar, and M went 5→4→5→4 over respawns.
7. **ABI.**
   - v5 is a 76-byte header. P, M, mode and flags are at 72..75, and the masks are read only when bit0 is set and the
     buffer is long enough.
   - A v4 reader stops at its own sizes, and the masks come after everything it reads.
   - The native side pins `HEADER = 76` and bytes 72..76 (`battle.rs:1537`). The `battle_view` integration test
     reads the masks by `b[72] + b[73]`.
   - No reads past the buffer: `BattleView.Parse` refuses P > 20 or M > 8 and checks that the length covers
     `header + ... + 4 * (P + M)` before it reads (`BattleModel.cs:342-345`). A v4 buffer (header < 76) leaves
     `HasTargetLists` false, so the fallback path runs.
8. **IL2CPP.** Checked against RULES "IL2CPP-safe code" (`git diff ffxu-dev...cbcb202c`).
   - No delegate is handed to native, so no new `[AOT.MonoPInvokeCallback]` is needed.
   - No `Reflection.Emit` or other runtime code generation, and no type found only by reflection, so `link.xml`
     needs nothing.
   - The lane's one new native call is a plain P/Invoke import (`ffxu_request_battle_win`,
     `Interop/NativeMethods.cs:113`) that takes the game handle and returns an int. The self-tests are
     MonoBehaviours like the existing ones.
   - The checks here were Mono builds, as the players are.
9. **B84 `battle-hud`.** Already in ffxu-dev, and the merge dd9da819 was clean apart from ModHost.cs and
   ModdingTests.cs, where both sides were kept. No conflict left.
10. **Lua.**
    - `battlers` is built through `ReadOnly(...)`: frozen, and capped like B62's tables.
    - It is filled only when mods are on and the game update is new (`Wanted()` returns early otherwise), so it costs
      nothing per frame when unused.
    - Documented in docs/modding.md.

## Checks

- native, on the merged head (the review fixes touch no Rust):
  - `tools/native.sh test`: 291 passed / 0 failed / 2 ignored, plus 1+1+1 in the integration tests.
  - `tools/native.sh clippy`: clean.
- `tools/unity.sh check`: ok on the merged head. After the fix, the EditMode runs and the player build compiled the
  same code.
- EditMode:
  - merged head, before the fix: 1523 total / 1516 passed / 0 failed / 7 skipped;
  - after the fix (cbcb202c): 1524 total / 1517 passed / 0 failed / 7 skipped, the new test included.
  - One run in between failed 1 of 1524: my own new assertion expected Tidus on row 2, but the v5 rows keep the
    game's list order, where he is row 0. The assertion was wrong and the code right; it is fixed in cbcb202c.
- Player build (Mono, linux64): ok on the merged head and again after the fix. 178 `ffxu_` exports, including
  `ffxu_request_battle_win`.
- Sweep `tools/xleft.sh sweep 7 15 27`: 3/3 PASS, 3 exact map/update matches. Mean RGB difference 9.354 / 6.908 /
  6.667 (median 6.908, worst 9.354, limit 12/255). Run on the merged head and not repeated: the fix changes only
  the fallback branch, which a v5 library never takes.
- Live `--selftest-multipart`, all PASS except Garuda (finding 5):

  | battle | box, look | avatars | target rows | hits |
  |---|---|---|---|---|
  | save 69 → Echuilles | x-left, Remastered | 7 | 5 (4 with +0xdd2=0) | hit |
  | save 69 → Echuilles | x-left, Classic | 7 | 5 | hit |
  | Echuilles 9,1,0 | x-boss | 7 | Echuilles + Sinscale A–D | 4; M 5→4→5→4 |
  | normal Besaid 8,0,0 | x-boss | 4 | Dingo, Water Flan | hit |
  | Geneaux 11,0,0 | x-left | 5 | 3 | 3/3 |

  - Save 69 Remastered first won Sin's Fin through `--multipart-win-first`, the 4-row first battle, with
    END_FORCED=2.
  - Save 69 Classic ended the first battle cleanly with `--battle-win=1`.
- Live revive, before and after the fix: table in finding 1.

## Pictures (`.scratch/multipart-battle/review/shots/`)

- `save69-rem-{first-target,first-ctb,target-list,aimed,acting,ctb,portraits}.png`: save 69, Sin's Fin, then
  Echuilles, Remastered.
- `echuilles-rem-{target-list,aimed,acting,ctb,portraits}.png`: Echuilles 9,1,0. Every Sinscale has an avatar and
  a row.
- `besaid-normal-{target-list,aimed,acting,ctb,portraits}.png`: normal battle.
- `before-fallback-missing.png`: before the fix, fallback lists, cursor on Yuna. Rows Tidus and Yuna; KO'd Lulu
  missing.
- `before-v5-listed.png`: before the fix, v5 lists: all three rows.
- `after-fallback-listed.png`, `after-v5-listed.png`: after the fix, cursor on Yuna, all three rows on both paths.
- `after-fallback-living-listed.png`, `after-v5-living-listed.png`: after the fix, cursor walked onto Tidus; Yuna
  and Lulu are still rows.

## Follow-ups

- B85: FXBV layout clash, plus `CtbBar.Targetable` (finding 2). Land B92 first.
- B91: one `ffxu.state.battlers`, merged (finding 3).
- Any build without B92 still has `BattleMenuView.cs:316` dropping every KO'd ally. B92 landing fixes it.
- The dev win in a forced-loss boss turns it into a win (dev only). Spoils could come from a later "kill all" mode
  if wanted.
- `--selftest-multipart` could skip scripted tutorial battles (Garuda 8,0,4) with a clear message, not a timeout.
