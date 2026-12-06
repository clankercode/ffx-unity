review weapon-group: land with follow-ups
155c5efc

# Independent Review: Lane B108 `weapon-group`

Reviewed the lane from `b1d0315b` (code `ac0f5f89`), merged `ffxu-dev` (`0d4569b2`, then `155c5efc` bringing in B85 `battle-menu-ux` cleanly), fixed four real bugs (one commit each), and re-verified EditMode, live battles (B92 + B85 + B108), framing, and sweep.

## Findings and fixes

1. **Medium — Leaked `HiddenLayer` portrait slots & `forceMatrixRecalculationPerRender` when CTB hides or skips** (`BattleHudView.cs:378`, `BattlePortraits.cs:300,552-554,796`): When `_bar.Rows == 0` (Overdrives, Summons, battle cutscenes, victory/results screen), `BattleHudView.Place` skipped `_portraits.Request`, leaving `StateView3D._portraitSlots` and `_forcedSkins` stale; early returns in `BeforeRendering`/`Render` also skipped clearing `_forcedSkins`, and `DrawCell` keyed `force` on `culled` instead of `layer == HiddenLayer` (affecting `KeepShown` ragdolls on layer 0).
   - **Fixed** (`c0f6d441`): added `ClearForcedSkins()` / `StopOffscreen()`, cleared on `_bar.Rows == 0`, `SkipRender`, and `Render` early returns, and gated `force` on `d.Renderer.gameObject.layer == StateView3D.HiddenLayer`.
2. **Medium — `Sides`, `CollectPortraitSlots`, and `DrawCell` accepted `!InOrder` battlers under `HiddenByBattleCamera`** (`BattlePortraits.cs:245,654,702`): The B92 merge dropped both `!o.Shown` and `Drawn` in `Sides(s, v)`, letting bench party members, fled/ejected battlers, and unspawned monsters (`Hidden == 0x12`, `Dead == false`, `InOrder == false`) pull `_partyAt`/`_foesAt` and pass `CollectPortraitSlots`/`DrawCell` during the 1-pass `InUsePasses` grace window.
   - **Fixed** (`b2fc59c2`): added `PortraitVisible(BattlerInfo, Actor, int)` requiring `InOrder && !Dead` for non-drawn actors while preserving drawn battlers and B92 `+0xdd2`-clear minions (`Shown == false, InOrder == true`), with unit test coverage.
3. **Low-Medium — Separate battlers bound via `Actor.Parent` (`MsBindChrToChr`) could be swallowed as held props** (`ActorGroup.cs:32,73`, `BattlePortraits.cs`, `BattleMenuView.cs`, `StateView3D.cs`): Multi-part boss parts or grabbed party members bound to another battler via `Ch_BindToElem` would be pulled into the parent's group and lose their own held weapons.
   - **Fixed** (`953fef60`): added `BattleView.HasSlot` and battle-aware `ActorGroup.HolderOf`/`CollectHeldSlots` overloads treating every battle actor in `BattleView.Battlers` as its own root holder; added EditMode tests (bound boss part, grabbed party member + sword, lasso cycle, out-of-range parent).
4. **Medium — 1-frame held-weapon blink on battle camera cut** (`StateView3D.cs:1207`, `BattlePortraits.cs:253`): Because `StateView3D` and `Ui` share `[DefaultExecutionOrder(100)]`, a camera cut away from a drawn holder deactivated its weapon for 1 frame before `CollectPortraitSlots` added it (and cutting back could linger a thrown Blitzball for 1 frame).
   - **Fixed** (`650eddef`): added `StateView3D.IsPortraitSlot` evaluating a held actor's root holder's current-frame `Drawn` state directly in `UpdateActors`, with EditMode test coverage.
5. **B85 `battle-menu-ux` merge** (`155c5efc`): Merged `ffxu-dev` (`597020bd`), keeping both sides across all 5 conflicts (`StateView3D`, `BattleModel`, `BattlePortraits`, `BattleTargetOutline`, `BattleMenuView`), wiring `GroupRenderers` into both B85's true outline pass and quarter-res pixel-ID picking pass, and preserving B85's reserve portraits alongside B108's `HiddenLayer` posing.

## Checks

- **Privacy:** `python3 -I tools/check-privacy.py` — `privacy: clean`.
- **Native build:** `tools/native.sh build linux && tools/native.sh install-unity linux` — built and installed at `155c5efc`.
- **Compile:** `tools/unity.sh check` — `FFXU compile ok` (exit 0 at `155c5efc`).
- **Filtered EditMode** (`BattlePortrait|PortraitFraming|ActorGroup|WeaponGroup|CtbBar|TargetList|Multipart|ClickToMove|ClickProps|TalkHover|PortraitOutline|BattleUi`): **157 passed, 0 failed, 0 skipped** (at `650eddef`).
- **Full EditMode** (`tools/unity.sh test EditMode`): **1709 passed, 0 failed, 7 skipped** at `650eddef`; **1770 passed, 0 failed, 7 skipped** at `155c5efc`.
- **Linux player build:** `tools/unity.sh build linux64` — `Succeeded (0 errors)` at `650eddef` and `155c5efc`.
- **Sweep** (`tools/xleft.sh --host x-left sweep 7 12 13 52`): **4/4 PASS** (4 exact map/update matches; median/worst mean RGB diff `9.854` / `16.984`).
- **Live checks (x-boss & x-left headless, visually inspected screenshots):**
  - Ordinary battle both looks (`--devsave=7 --battle=3,0,0 --selftest-weapon-group=battle --wg-both-looks`): **PASS** at `650eddef` and `155c5efc` (Tidus `c001+w002` diff `0.0000`, Wakka `c005+w041` diff `0.0000`, union outlines in Classic & Remastered).
  - Long weapons (`--devsave=12 --battle=34,0,0 --party=020305000104ff06 --selftest-weapon-group=battle`, `155c5efc`): **PASS** (Auron `c003+w021` `groupR=6`, diff `0.0000`, Kimahri `c004+w031` diff `0.0000`; union outline includes sword + sheath + cloth).
  - B92 Sinspawn Geneaux (`--devsave=52 --battle=11,0,0 --party=020305000104ff06 --selftest-weapon-group=boss`, `650eddef` & `155c5efc`): **PASS** (Geneaux `radius 18.9 -> 31.9` with top headroom + outline; Tentacles A/B separate avatars; Auron/Kimahri/Lulu weapons shown).
  - B92 Sinspawn Echuilles (save 69, `--selftest-multipart --multipart-win-first`): **PASS** (7 CTB avatars ready including 4 Sinscales with `+0xdd2=0`, 5 target rows Echuilles + Sinscales A–D, hit Sinscale A; no weapons on boss parts).
  - B92 Phoenix Down (`--language=en --devsave=12 --battle=34,0,0 --party=01000405ff020306 --selftest-revive-targets`): **PASS** (all 2 KO'd allies Yuna & Lulu listed at cursor and when cursor walks to living Tidus).
  - Off-camera animation (`--devsave=52 --battle=11,0,0 --selftest-weapon-group=offscreen`): **PASS** (party `diff=0.035`, enemy `diff=0.167`).
  - Midpoint framing & all 7 party members: Garuda (`--devsave=7 --battle=17,0,1 --party=060401000203ff05`, `radius 12.8 -> 20.1`, full wings/head/outline kept; Rikku, Yuna, Wakka weapons verified alongside Tidus, Auron, Kimahri, Lulu); Klikk, Tros, Ammes/Sinscales, Oblitzerator checked with no regressions.
  - B85 compatibility (`155c5efc`): `part1-click` **PASS** (320×180 ID buffer, hover 0 aims, click-to-aim, click-to-confirm) and `part2-swap` **PASS** (4/4 reserve portraits ready on `HiddenLayer`, swap `6 -> 1`).
- **Allocation & cost:** Verified zero per-frame allocations across `ActorGroup`, `StateView3D.GroupRenderers`/`SetLayer`/`IsPortraitSlot`, `BattlePortraits` (`_cellDraws`, `SortDrawsByQueue`, `ListOf`, `_forcedSkins`), and `BattleMenuView.PickBodies` (matching the report's exclusive GPU A/B `0.0 B/f`, `+0.012 ms` own CPU / `+0.004 ms` GPU avatar delta, `0.00 ms` off-camera delta).

## Follow-ups

1. **Secondary hidden weapon on a camera-hidden holder:** While a holder is drawn, hidden weapons (`+0x1d == 0`, e.g. Wakka's thrown Blitzball) stay deactivated; if a holder is simultaneously camera-hidden (`0x12`), `HiddenByBattleCamera` cannot distinguish a `+0x1d == 0` weapon from a camera-hidden one without exposing `+0x1d` in the native snapshot.
2. **Multi-submesh `forceMatrixRecalculationPerRender`:** `HiddenLayer` skins with multiple submeshes recalculate skinning per `CommandBuffer.DrawRenderer` call. Negligible at current battler counts (~0.00 ms delta), worth revisiting only if a late-game fight hides many heavy multi-submesh skinned battlers at once.
3. **`WeaponGroupSelfTest` hover check under B85 pixel-ID picking:** `RunBattle`'s hover step moves the virtual mouse to a weapon AABB point without `--assume-focus` and calls `PickTarget(chosen, false)` (which sets `_ctbHovered` under B85); update the self-test to sample a drawn weapon pixel from `BattleTargetOutline`'s ID buffer if it is used for future regression checks.
