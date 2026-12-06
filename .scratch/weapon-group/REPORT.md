ready ac0f5f89

# Lane B108 `weapon-group` Report

## Shared rule & weapon grouping

- **Rule (`ActorGroup.cs` + `StateView3D.GroupRenderers`):** Unifies B99's `Actor.Parent` chain rule (`HolderOf`, `IsHeld`, `CollectHeldSlots`, `CollectRenderers`; `ClickToMoveMath` now delegates to `ActorGroup`). `StateView3D.GroupRenderers(slot, actors, into)` returns the holder's enabled, shown renderers plus every actor bound to it (weapons/props, multi-hop up to depth 8, cycle-safe, skipping hidden/disabled actors and `HiddenLayer`), allocation-free via reused `_groupSlots`. `--no-weapon-group` (`ActorGroup.Disabled`) disables grouping for A/B checks.
- **Battle outlines & picking:** `BattleTargetOutline` uses `world.GroupRenderers` (1-line change, B85-friendly) so target + hover outlines draw holder and held weapon(s) as one union silhouette. `BattleMenuView.PickBodies` collects separate `_weaponBodies` / `_otherWeaponBodies` boxes via `BodyAtWithWeapons` so hovering/clicking a weapon picks its holder without inflating body AABBs or changing `Bodies` (preserving `AimAxesCheck`/`OverdriveSelfTest`).
- **Field hover:** `TalkHoverOutline.SetHover` uses `world.GroupRenderers`; `ClickToMoveController` also respects `ActorGroup.Disabled`.
- **CTB avatars (`BattlePortraits.cs`):** Merges active held-weapon draws (`ListOf`, cap 80 with dead-entry pruning) into reused `_cellDraws`, queue-sorted (`SortDrawsByQueue`) so opaque weapons draw before blended glass, outlined together in the supersampled MSAA canvas. Framing (`Aim`, `BodyBounds`, `PersonFrame`) reads only the holder's own model (Auron `c003+w021` and Kimahri `c004+w031` framing shift = `0.0000`).
- **`StateView3D.Renderers` caller audit:** Grouped: `BattleTargetOutline`, `TalkHoverOutline`, `BattleMenuView.PickBodies`. Kept single-slot intentionally: `GroundShadowView` (one blob shadow per character; `parent < 0`), `LiveLookWarmup` (iterates all `view.Actors()` including weapons), `BattleHudView` (damage numbers anchor to body), and self-tests.
- **Lua rule:** Work stays in C# because `ActorGroup`, `StateView3D`, `BattlePortraits`, `BattleTargetOutline`, `BattleMenuView`, and `TalkHoverOutline` operate per-frame on Unity `Renderer`/`ClassicLibrary.Instance` handles and URP `CommandBuffer`/`RenderGraph` passes.

## Addendum 1: CTB avatar fixes

1. **Off-camera enemy/party avatars freeze:**
   - **Cause:** `MsSetChrEngine` clears `F_CLIP` in battle (`ffx-battle/src/visible.rs:254`), while battle camera cuts hide out-of-shot battlers via `MsSetChrVisibleCamera` (`HIDE_BATTLE | HIDE_EFFECT = 0x12`, `Drawn = false`); field/cullable actors use `Ch_CullByDistance` (`Hidden & 0x28`). Meanwhile `Ch_CalcMain` keeps animating their bones (`HIDE_CALC` unset), but `StateView3D.UpdateActors` deactivated them and `BattlePortraits.DrawCell` skipped them.
   - **Fix:** Added `GameStateView.HiddenByBattleCamera(a, magic)` (gated to `0x12`, live bones, non-zero alpha/world, not purged/event-hidden). `BattlePortraits.Request` registers CTB-active (`Shown && !Dead`) battler slots (and held weapon slots only when the holder is not drawn, so intentionally hidden weapons like Wakka's thrown Blitzball stay hidden) with `StateView3D.SetPortraitSlots`. `StateView3D.UpdateActors` poses only those camera-hidden CTB slots on `HiddenLayer` (31 — excluded from main camera, shadows, outlines, cloth; zero-alloc `SetLayer`). `BattlePortraits` enables `forceMatrixRecalculationPerRender` only for `HiddenLayer` skins (tracked and cleared per frame and on `Clear()`/`Dispose()`), leaving drawn off-frustum skins on `updateWhenOffscreen = true` with zero extra cost. `--no-offscreen-portraits` toggles off for A/B.
2. **Sinspawn Geneaux & round bosses (`PortraitFraming.cs`):**
   - **Cause:** `PortraitMode.Midpoint` framed the middle 80% (`0.10..0.90`), cropping closed domes like Geneaux (`m102`, radius 18.9) edge-to-edge with no outline.
   - **Fix:** `MidpointCut = 0.02f`, retain 99th-percentile vertical top (`vTop`/`yTop`), and cap vertical fill at `MidpointMaxFill = 0.84f` (`--old-midpoint-framing` for A/B). Geneaux (`--devsave=52 --battle=11,0,0`) expands from radius `18.9` to `31.9` with full dome + outline + top headroom, and holds `31.9` stably when Geneaux opens. Checked Ammes/Sinscales (`86,0,0`), Klikk (`2,0,0`), Tros (`4,0,0`), Vouivre (`17,0,0`), Garuda (`17,0,1`), and Geneaux (`11,0,0`, closed & open).

## Evidence & measurements

- **Pictures (before/after, Classic & Remastered, under `.scratch/weapon-group/`):**
  - Auron (`c003+w021`) + Kimahri (`c004+w031`) + Lulu (`c006+w051`) CTB avatars & union target outline (`--devsave=12 --battle=34,0,0 --party=020305000104ff06`): `party-final/{ctb,portraits,target}-{before,after}-{remastered,classic}.png`
  - Tidus (`c001+w004`) + Yuna (`c002+w012`) + Lulu (`c006+w051`) CTB avatars: `auron/{ctb,portraits}-{before,after}-{remastered,classic}.png`
  - Field hover on Kilika Port worker + hammer (`--devsave=13`, `/map/ptkl/ptkl01/`): `field13/field-hover-{before,after}-{remastered,classic}.png` (`before OutlinedSlot=10`, `after OutlinedSlot=5`, `singleR=1 -> groupR=3`)
  - Sinspawn Geneaux closed & open (`--devsave=52 --battle=11,0,0`): `geneaux2/geneaux2-{start,open}-{before,after}.png` and `geneaux2/geneaux2-{start,open}-portraits-{before,after}.png`
  - Other bosses: `bosses/{ammes,klikk,tros,oblitzerator}-start-{before,after}.png`, `oblitzerator/oblitzerator-start-portraits-{before,after}.png`
  - Off-camera party (Kimahri `skinVisible=False`, diff `0.074`) & off-camera enemy (Tentacles A/B, diff `0.159`): `final-offscreen/offscreen-after-{t0,t1}.png`, `final-offscreen/offscreen-portraits-{t0,t1}.png`
- **Exclusive GPU cost benchmarks (`x-left`, AMD Radeon RX 5700 XT RADV NAVI10, Vulkan, 1861×1024, interleaved A/B 2×6 s each):**
  - **Avatar redraw & Target outline** (`--devsave=12 --battle=34,0,0 --party=020305000104ff06 --wg-cost=6`):
    - `GPU during the run: others 0.6% on average, 1.1% at most (20:46:38 gnome-shell:1.1), over 36 samples; GPU busy 49% on average; shader clock 800-1500 MHz, memory clock 100-875 MHz; box CPU busy 25% on average, 34% at most`
    - Avatar redraw: before `mainWork` 2.225/2.245 ms (p95 4.433/4.490, p99 5.030/4.948), `render` 1.111/1.057 ms, `gpu` 2.308/2.297 ms (p99 2.359/2.353), own 0.231 ms (`0.0 B/f`); after `mainWork` 2.131/2.258 ms (p95 4.315/4.455, p99 4.961/5.040), `render` 1.216/1.075 ms, `gpu` 2.311/2.302 ms (p99 2.357/2.354), own 0.243 ms (`0.0 B/f`) — **+0.012 ms own CPU, +0.004 ms GPU, 0 B/f**.
    - Target outline: before `mainWork` 2.057/2.046 ms (p95 4.392/4.387, p99 4.985/4.915), `render` 0.821/0.825 ms, `gpu` 2.178/2.201 ms (p99 2.621/2.619), own 0.0026 ms (`0.0 B/f`); after `mainWork` 2.099/2.076 ms (p95 4.409/4.373, p99 4.984/4.949), `render` 0.809/0.787 ms, `gpu` 2.191/2.160 ms (p99 2.618/2.612), own 0.0034 ms (`0.0 B/f`) — **+0.0008 ms own CPU, ~0 ms GPU, 0 B/f**.
  - **Off-camera pose work** (`--devsave=52 --battle=11,0,0 --selftest-weapon-group=offscreen --wg-cost=6`):
    - `GPU during the run: others 0.5% on average, 1.1% at most (20:54:27 gnome-shell:1.1), over 23 samples; GPU busy 54% on average; shader clock 800-2020 MHz, memory clock 100-875 MHz; box CPU busy 24% on average, 29% at most`
    - Before: `mainWork` 3.239/3.184 ms (p95 5.765/5.832, p99 6.288/6.328), `render` 1.334/1.340 ms, `gpu` 3.387/3.341 ms (p99 4.666/4.671), own 0.370 ms (`0.0 B/f`); after: `mainWork` 3.090/3.225 ms (p95 5.681/5.758, p99 6.254/6.314), `render` 1.429/1.364 ms, `gpu` 3.383/3.345 ms (p99 4.674/4.670), own 0.370 ms (`0.0 B/f`) — **0.00 ms CPU / 0.00 ms GPU / 0 B/f**.
- **Tests & checks:**
  - `tools/unity.sh check`: `FFXU compile ok`
  - Targeted EditMode (`WeaponGroupTests|ClickPropsTests|ClickToMoveTests|PortraitOutlineTests|PortraitFramingTests|BattleUiTests`): **139 passed, 0 failed** at `f9b613b3`
  - Full EditMode suite: **1610 passed, 0 failed, 7 skipped** at `ab23e159` (only 1-line perf tweak + self-test edit between `ab23e159` and `f9b613b3`, verified by 139/139 targeted EditMode + live runs)
  - Targeted sweep (`tools/xleft.sh sweep 7 12 13 52`): **4/4 PASS** (`7`, `12`, `13`, `52` exact map/update matches)
  - Independent code review performed (all must-fix & nice-to-have findings resolved in `ab23e159` and `f9b613b3`).
  - `python3 -I tools/check-privacy.py`: clean.

## Merge with B92 (`ac0f5f89`)

- Merged `ffxu-dev` (`92601fa9`, including B92 `multipart-battle` `e66b331e`) cleanly, resolving the single conflict in `BattlePortraits.cs`: kept B92's `BlockReason` and `+0xdd2`-clear per-part/minion avatar support (also dropping the `Shown: true` gate in `CollectPortraitSlots` and using `PortraitVisible` in `Sides` and `DrawCell` so `+0xdd2`-clear minions also keep animating off-camera) alongside our held-weapon drawing, `HiddenLayer` posing, and `Midpoint` framing.
- Rebuilt native Linux plugin (`ac0f5f89`), ran `tools/unity.sh check` (`FFXU compile ok`), combined B108+B92 EditMode tests (`WeaponGroupTests|ClickPropsTests|ClickToMoveTests|PortraitOutlineTests|PortraitFramingTests|BattleUiTests|BattlePortrait|CtbBar|TargetList|Multipart`): **152 passed, 0 failed**.
- Verified live on `x-boss` headless (`--devsave=52 --battle=11,0,0 --party=020305000104ff06`, exit 0): Sinspawn Geneaux (`radius 31.9`) + Tentacle A + Tentacle B each have their own CTB avatar while Auron (`c003+w022`), Kimahri (`c004+w031`), and Lulu (`c006+w052`) show their held weapons with `0.0000` framing shift (`merge-b92/merge-b92-start-after.png`, `merge-b92/merge-b92-start-portraits-after.png`).

## Leftovers

- Only cited before/after pictures remain under `.scratch/weapon-group/` (`auron/`, `bosses/`, `field13/`, `final-offscreen/`, `geneaux2/`, `merge-b92/`, `oblitzerator/`, `party-final/`) alongside `PROMPT.md`, `ADDENDUM-1.md`, `MERGE-B92.md`, and `REPORT.md`.
- Temporary save 69 copy on `x-left` deleted; `tools/xleft.sh clean --all` and `tools/xleft.sh --host x-boss clean --all` run.
