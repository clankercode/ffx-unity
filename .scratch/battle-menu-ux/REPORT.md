ready a3d4204c

# Lane B85 `battle-menu-ux`

## Summary of Changes

### Part 4 + Owner Note 14:45: Depth-Tested Outlines with Cloth, Hidden Parts & Underwater Wobble (`f0dc1d41`, `d5f21519`)
- Added custom `FFXU_TargetMask` and `FFXU_TargetId` passes (`ClassicSurface.hlsl`, `ClassicCharacter.shader`, `ClassicCloth.shader`, `ClassicMap.shader`, `ClassicWater.shader`) so `BattleTargetOutline` renders each battler through its own material, cloth displacement (`ClothView`), `_AlphaThreshold` hidden parts, alpha clip, and scene depth (`ZTest LEqual`, including transparent water so submerged parts of Sin's fin are not outlined).
- **Underwater outlines (Echuilles, map 282 / `--battle=9,1,0`, and Besaid underwater `--devsave=7 --battle=3,0,0`):** Evidence confirmed R8's full-screen `_UwWobble` refraction pass bent the scene image after the outline mask was drawn, causing outline lag on Tidus, Wakka, Echuilles, and Sinscales. Applied the exact same `_UwWobble` UV warp in `TargetOutline.shader` and `BattleTargetOutline.SampleIdBuffer` (`0.0 px` drift).
- **Pictures (`.scratch/battle-menu-ux/{before,after}/`, both looks):** Lulu braids (`before/after-52-lulu-*`, `before/after-slik-lulu-*`), Kimahri (`before/after-{52,69}-kimahri-*`), Rikku (`before/after-52-rikku-*`), Sin's fin (`before/after-69-sin-fin-*`, `after-69-sin-fin-clean-*`, `after-slik-sin-fin-*`), Echuilles underwater (`before/body-{target,heal}-aim-*` vs `after/after-echuilles-{echuilles,sinscale,tidus,wakka}-*`), Besaid underwater (`after/after-besaid-uw-{piranha,tidus,wakka}-*`).

### Part 1 + Owner Bug 18:52: Hover Highlights Only, Pixel Picking, Click-to-Aim & Confirm Lock (`d5f21519`, `41774c7b`)
- **Hover / click rule:** Hovering a 3D body, target-list row, or CTB row highlights it in ice-white only (0 aims sent, camera stays still). Clicking a non-current target aims (first click on the other side swaps + aims); clicking the current target (or a walking target / any whole-side member) confirms.
- **Exact pixel picking:** Quarter-res `R8_UNorm` `TargetId` pass using the Part 4 vertex/cloth/hidden-part/depth path, read back via `AsyncGPUReadback` (one frame late, box fallback only before the first readback). Verified on save 69 Sin's fin (`idPick=20,21,22`, `emptyInsideSinBox=83`, hovering Sinscale C inside Sin's fin box kept cursor on 23).
- **Confirm lock & press-drift fix (`41774c7b`):** `AimWalk.ConfirmLocked` latches from the confirming click until the target pick closes or the action starts, blocking all hover/click/list/CTB aims. `BodyPressTracker` + `InputSystem.onEvent` rising-edge press capture binds press-to-release drags (including same-frame coalesced motion) to the body under the press.
- **Live confirm-lock counts (`part1-lock`, `--devsave=7 --battle=6,0,0 --party=010004ff02030506`):** **Cure on party 10/10 (0 on enemies), Attack on enemy 3/3 (0 on party), press-drift-release 4/4 ok.** *(Note: on `--devsave=7 --battle=8,0,4`, Garuda's summon tutorial locks all four commands `[Attack, Summon, Wht Magic, Item]` because Valefor is not unlocked yet on Besaid beach, so unlocked Besaid battle `6,0,0` on the same save was used.)*
- **Exclusive GPU cost (`x-left`, `1861×1024`, uncapped ~275 fps, 8 s/phase, Remastered, `part1-cost`):**
  - `off-1` (n=2213): mainWork mean `2.385` / p95 `3.729` / p99 `4.171` ms; render `0.920` / `1.220` / `1.342` ms; GPU `2.381` / `2.461` / `2.469` ms (gap `3.616` / `4.481` / `5.128` ms).
  - `on` (n=2135, 534 ID readbacks, own `5.9 µs/f`): mainWork `2.328` / `3.626` / `3.953` ms; render `1.026` / `1.379` / `1.498` ms; GPU `2.560` / `2.886` / `2.909` ms (gap `3.749` / `4.637` / `4.972` ms).
  - `off-2` (n=2248): mainWork `2.335` / `3.699` / `4.075` ms; render `0.911` / `1.231` / `1.342` ms; GPU `2.360` / `2.462` / `2.470` ms (gap `3.560` / `4.455` / `4.891` ms).
  - **Delta (`on − off`):** mainWork **`-0.032 ms`**, render **`+0.111 ms`**, GPU **`+0.190 ms`**.
  - `GPU during the run: others 0.5% on average, 0.9% at most (16:57:58 gnome-shell:0.9), over 17 samples; GPU busy 49% on average; shader clock 800-815 MHz, memory clock 100-875 MHz; box CPU busy 22% on average, 32% at most`
- **Pictures & 60 fps clip:** `.scratch/battle-menu-ux/after/part1-{hover,aimed,sinscale-hover}-{classic,remastered}.png` and `.scratch/battle-menu-ux/part1-hover-click-click-60fps.mp4` (1860×1024, 60 fps, 385 frames).

### Part 2: Party Swap Button, Live Reserve List & FXBV v6 Merge (`c44f2e9c`, `2ea7c088`, `c40e5289`)
- **Swap path & save:** Traced in `ffx-rust` (read-only): `TOBtlGetMainPad` opens Change (`0xa`) on `A` (DIK `0x1e`) at depth 0, and `TOBtlGetSidePad` opens it on `S`/L1 (DIK `0x1f`) on depth-1 side pages (`0xc`/`0xd`), gated by `0x3002` Change availability rules and ordered by `PARTY_EXTRA`. Never writes party memory. Tested live on `--devsave=52 --battle=34,0,0` (4 reserve members, 16:9 & 4:3) and `--devsave=7` (`6,0,0` no reserve, `3,0,0` underwater locked).
- **Design:** A `Party` button sits at the right of the fixed-height (`24 px`) tab row on depth-0 and `0xc`/`0xd` pages (keeping the command panel steady at `340×217` on 16:9, `340×351` on 4:3), greyed with reason (`Party · no reserve`, `Party · locked`, `Party · aeon`) when disallowed. When `0xa` opens, `BattleMenuView` shows live reserve rows with staged 3D headshots (`BattlePortraits.AssignReserve` on `HiddenLayer`), HP/MP bars (B94 `hp-orange` tiers), and decoded statuses; clicking a row confirms via the game's Confirm.
- **FXBV v6 layout (B92 merge `c40e5289`):** Bumped `ffxu_battle_view` to v6 (76-byte header). Header byte 51 carries `0x80 | swap_status`; byte 71 carries `reserve_count` (read only when `v >= 6 && header >= 76`). Tail order is `cells -> compare (B80) -> target masks (B92, v5+) -> reserve members (B85, v6+, last)`. Older v1–v5 libraries continue to parse cleanly. Dropped `CtbBar.Targetable` in favour of B92's `TargetList.IsTargetable`, and updated `MultipartBattleSelfTest.AimAllRows` (`130b5519`) to click-to-aim.
- **Pictures:** `.scratch/battle-menu-ux/after/part2-{button,list}-{16x9,4x3}-{classic,remastered}.png` and `part2-disabled-{noreserve,underwater}-{classic,remastered}.png`.

### Part 3: `‹ Back` Tab (`35274cd1`)
- Placed `‹ Back` at index 0 of `_tabs` (`height: 24px`, `flex-wrap: nowrap`) whenever Cancel steps back one level (Party `0xa`, Items, Magic, Skill, Special, Summon, depth-2 Weapon/Armor/Overdrive/Trigger, Target window; hidden at depth 0 and depth-1 `0xc`/`0xd`). Clicking sends one Cancel tap; tab row height stays steady at `24.0 px`.
- **Pictures:** `.scratch/battle-menu-ux/after/part3-back-{items,magic,target,party,weapon}-{classic,remastered}.png`.

## Lua Scope
Work stayed in C#, HLSL, and native Rust because it modifies URP `CommandBuffer` mask/ID passes, `AsyncGPUReadback`, `InputSystem.onEvent` press tracking, `BattleMenuView` / `BattlePortraits` UI/3D rendering, and the native `ffxu_battle_view` v6 wire layout; no new Lua API was needed.

## Verification (Post-B92 Merge, `a3d4204c` / player `130b5519`)
- **Native:** `tools/native.sh clippy` (0 warnings); `tools/native.sh test` (**303 passed, 0 failed, 2 ignored** + `battle_view.rs` 1/1 FXBV v6 + `battle_cameras.rs` 1/1 + `save_guard.rs` 1/1); `tools/native.sh build linux && tools/native.sh install-unity linux`.
- **Unity EditMode** (`tools/unity.sh test EditMode "BattleUiTests|GearCompareTests|PortraitOutlineTests"`): **114 passed, 0 failed, 0 skipped** (includes B85 FXBV v6, confirm-lock/drift, Party swap, Back tab, mask/ID shaders + all B92/B80/B87/B94 tests).
- **Player build:** `tools/unity.sh build linux64` — `Succeeded (0 errors)`.
- **Post-merge live runs (`x-boss`/`x-left`, `--headless --assume-focus --language=en`):**
  - `part1-lock` (`devsave 7 --battle=6,0,0 --party=010004ff02030506`): **PASS** (`Cure on party 10/10 (0 on enemies), Attack on enemy 3/3 (0 on party), press-drift-release 4 ok`).
  - `part2-swap` (`devsave 52 --battle=34,0,0 --party=050306ff00010402`): **PASS** (`0xa` 4 rows, 4/4 portraits ready, swapped `6 -> 1`).
  - `part3-back` (`devsave 52 --battle=34,0,0`): **PASS** (Items, Blk Magic, Target, Party `0xa`, Weapon depth 2; hidden at depth 0 & `0xd`; tab height `24.0 px`).
  - `OverdriveSelfTest`: `target` **PASS**, `heal` **PASS**, `tabs` **PASS**, `weapon` (`devsave 12 --battle=34,0,0`, B80 gear compare beside) **PASS**.
  - `AimAxesCheck` (`devsave 7 --battle=6,0,0 --selftest-battle-ui --battle-ui-aim-axes --battle-ui-stop-after-aim`): **PASS** (`3 hover(s) landed, 2 click(s) confirmed`).
  - B92 `--selftest-multipart` (`devsave 7 --battle=9,1,0` Echuilles): **PASS** (7/7 CTB avatars including 4 `+0xdd2==0` Sinscales, 5/5 rows aimed, Sinscale A `0x200000` hit).
- **3-save visual sweep:** not run (scoped to battle UI, battle target outline passes, and additive FXBV v6; `ClassicMap.shader` only adds custom `FFXU_TargetMask`/`FFXU_TargetId` passes unused outside battle outline draws).

## Known Issues & Leftovers
- **Known issues:** none. `docs/dev-tools.md` and `Runtime/UI/README.md` updated.
- **Cleanup:** all copies of owner save 69 deleted; `tools/xleft.sh clean` and `tools/xleft.sh --host x-boss clean` emptied both box run folders (828 MB + 668 MB); temporary local logs removed.
- **Left in `.scratch/battle-menu-ux/`:** `PROMPT.md`, `OWNER-NOTE-1445.md`, `NOTE-B92.md`, `REPORT.md`, `part1-hover-click-click-60fps.mp4`, 24 before PNGs (`before/`), and 56 after PNGs (`after/`).
