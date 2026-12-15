# Lane B421: Mix Tracker — Report

## Mix event & recording
- **Native hook** (`native/ffx-unity-core/src/mix.rs`, `abi/mix.rs`, `include/ffx_unity_mix.h`): chains `MsCheckRikkuLimit` (`0x007a_fbd0`) and `MsCommandCueProcess` (`0x0079_2210`) via `ffx_host::table.chain` (since `MsParseCommand` calls `ms_set_rikku_limit` directly in Rust). Stashes `(chr, actor, cue, item_a, item_b)` when `MsCheckRikkuLimit` returns `1`; emits one `MixEvent` when `actor + 0x717` flips `0 -> 1`, reading `u16(cue + 8)` as `result`.
- **Recorded data** (`ffxu.store.seen`, `keep_store = true`): canonical pair `a <= b`, result command ID, use count, actor, and timestamps. Localized item/command names are always resolved at run time (zero game text stored in mod, tests, or git).

## Pair → result table & inventory
- Read-only load of `ffx_ps2/ffx/master/jppc/battle/kernel/prepare.bin` (fallback `inpc`) from `FFX_Data.vbf` at boot, refreshed from live `g_MixTable` (`0x0173_0870`) on Mix execution (112 items, lower triangle, 64 Mix command IDs `0x308b..0x30ca`).
- Exports `ffxu_mix_table`, `ffxu_mix_event_seq`, `ffxu_mix_events`, and change-hashed `ffxu_mix_inventory` (FNV-1a over `g_SaveItemIds`/`g_SaveItemCounts`; zero allocations on steady battle frames).

## Tier rule
- `StreamingAssets/mods/mix-tracker/tiers.lua`: pure numeric map `0x308b..0x30ca -> S|A|B|C|D|E` (zero game text). S = apex damage/multi-buff/full-revive/0-MP/9999; A = strong party buffs/high damage/revive; B/C = mid utility/elemental/single buffs; D/E = entry-level single-tier damage/heals. Edit only `tiers.lua` to retune.

## Window, drag helper & keys
- **Reusable drag helper**: `Runtime/UI/WindowDrag.cs` (`Clamp`, `Step`, `MovedPastThreshold`, `ApplyTopLeft`, `Controller`), reusable by B409 or any UI Toolkit window. Uses an explicit `_hasPointer` flag (no `-1`/`>= 0` sentinel), handles `PointerCancelEvent`, and releases held `PointerId.mousePointerId` capture in `Dispose()`.
- **Window**: default `top_right` (`x = -224, y = 8, width = 420`, left of CTB), draggable title bar with persisted `ffxu.store.pos`, short click (`< 4px`) collapses, clamped across resizes/UI scales. Keys: `K` toggle, `U`/`J` scroll, `O` collapse, `I` switch tab; mouse wheel + gamepad Right Stick Y / L2 / R2 supported.

## Cheat mode & Mod API 28
- **API 28**: merged `ffxu-dev` (`f9daf1332`, B416 on API 26; B399 holds 27), renumbered to `ModManifest.CurrentApi = 28` (`ModHost.Api28.cs`, `mod.toml`, `docs/modding.md`, tests).
- **Cheat gate**: `ffxu.mix.catalog()` and `pairs_for()` are cheat-gated. Aligned with B416's landed per-section `ffxu.menu.section(..., { cheats = true })` (`RequiresCheats`/`Locked`): when **Allow cheat mods** is off, only the cheat section in Esc › Mods and the in-window cheat section fold/grey while the tracker stays usable. When on, unlocks all 64 Mixes, top S/A **"You can make now"** callout, and tier filter pills (full 64-Mix switch measured at 16,479 steps < `FreeSteps` 20,000).

## Commits & tests
- Commits: `ae697ef35`, `0652993f4`, `1c4b43952`, `08dc45f0e` (plus this report commit).
- Native: `tools/native.sh clippy` clean; `tools/native.sh test mix` 6/6 passed.
- Unity: `tools/unity.sh check` ok; filtered EditMode (`MixTracker|Modding|ModActions|SaveEditor|NativeExports|Overdrive|BattleMenu|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`) **322/322 passed, 0 failed, 0 skipped** (including 10 `MixTrackerTests`: availability, event+store round-trip, cheat fold/catalog, drag/clamp, real `PointerId.mousePointerId` + `PointerCancelEvent` + `Dispose` capture release, API 27 gate, 64-Mix tier coverage, 0-B steady battle frames, per-section cheats lock, and 64-Mix 4 ms budget guard).

## Live run & stills
- Self-test: `--selftest-mix-tracker --devsave=58 --battle=8,0,0 --party=06010500020304ff --mods --assume-focus` on `x-boss` (all 5 matrix runs + final API 28 live run exited 0 with 0 exceptions: recorded 2 live Mixes, verified on next Mix menu, cheats off/on, dragged to `(80, 48)` and persisted across reload).
- First look: `.scratch/mix-tracker/FIRST-LOOK.txt` → `.scratch/mix-tracker/shots/16x9-100-cheats-off.png`.
- Stills (`.scratch/mix-tracker/shots/`):
  - `16x9-100-cheats-off.png`, `16x9-100-cheats-on.png`, `16x9-100-dragged.png`
  - `16x9-85-cheats-off.png`, `16x9-85-cheats-on.png`, `16x9-150-cheats-off.png`, `16x9-150-cheats-on.png`
  - `21x9-85-cheats-off.png`, `21x9-85-cheats-on.png`, `21x9-150-cheats-off.png`, `21x9-150-cheats-on.png`
- Cleanup: `x-boss:/data/shared/ffxu-runs/mix-tracker` cleaned (`320M` removed); local `.scratch/mix-tracker/` retains only `PROMPT.md`, `FIRST-LOOK.txt`, `REPORT.md`, and `shots/*.png`.
