ready 17b67aaf

# Lane B117 `formation` — Triangle-menu Formation page

## State & native reader
FFX's Formation (option id `6`) runs inside slot 1 (`g_TkMenuMainRecord` `0x00c5b2b0`, `MainMask` bit `0x2`), `TkMenuCtrlMain` states `0x0a..=0x18` (`+0x1c`), not a separate slot (removed unused bit-5 placeholder in `FieldMenuView`).
- **Native** (`formation.rs`, `abi/formation.rs`, `ffx_unity_formation.h`): `ffxu_formation_state` encodes a 192-byte `"FXFM"` v1 record per update: `ctrl_state`, `SwapFrom`/`SwapTo` (`0x0187155c`/`0x01871560`), `g_TkMenuPlayers` (`0x01841c14`), `PartyMask`/`ListMax`/`ListMax2` (`0x01841c24`/`0x01841c1c`/`0x01841c20`), per-row `ply_save + 0x2c` (`PlyJoin` bit 0, `PlyFix` bit 2, `PlyJoined` bit 4), and `g_TkMenuHelpMessage` (`0x01841c00`). Lock-free, zero allocation when closed.
- **C#**: `FfxGame.Formation.cs`, `FormationState.cs`, `FormationModel.cs`, `FormationDriver.cs`, `FormationView.cs`, `ffxu-formation.uss`, wired into `FieldMenuView.cs` and `Ui.cs`.
- **C# over Lua**: Lua mods are off on automated runs and bundled mods default off, cannot send scan-code inputs or read native sidecars, and Formation integrates inside `FieldMenuView` (`_choices.GameMenuOpen`). State/model/driver stay UI-decoupled.

## Page & inputs
- Active frontline (1–3) on top, reserve below (8-slot pool handles story splits): slot tag, name, HP/MP, S.Lv, weak-HP tint (`<50%`), pending-pick `SWAP` badge, and locked (`PlyFix`) / absent (`!PlyJoin` or `row >= ListMax`) greying. Styled for Remastered (teal glass + `FieldMenuBackdrop`) and Classic (PS2 navy); 16:9 and 21:9 safe-area centered.
- Reorders via game inputs only: keyboard/pad go to FFX directly; hover is CSS-only; mouse clicks walk FFX's wrapping cursor via shortest-path Up/Down + Confirm in `FormationDriver` (authoritative re-plan, B29 guard, commit gate, wrong-way/stall aborts); Back cancels a pending pick, then closes the page.

## Verification & cost
- **Native**: `tools/native.sh test` — 305 unit + 3 integration + C smoke PASS.
- **EditMode**: `tools/unity.sh check` ok; `FormationTests` 8/8 PASS; full EditMode 1670 passed, 0 failed, 7 skipped.
- **Live** (`--selftest-formation`, all PASS): sizes 1 (`devsave=1`), 2+3 absent (`devsave=12 --party=0004ffffffffffff`, locked clicks refused), 3 (`devsave=76`), 4 (`devsave=12 --party=00010405ffffffff`), 5 (`devsave=12`), 6 (`devsave=64`), 7 (`devsave=52`, 16:9 & 21:9 `1920x820`); kb/mouse swaps, Back cancel+close, `Save.Frontline` match, Items unaffected.
- **Sweep**: `tools/xleft.sh sweep 7 15 27` — 3/3 PASS (mean RGB 9.208 / 6.897 / 6.669).
- **Cost** (x-left `--exclusive`, `devsave=52`, 7 members; `GPU during the run: others 0.6% avg / 1.1% max, box CPU 22% avg / 29% max`):
  - Shut (1593 f): `formation-view` 0.0000 ms (p95/p99 0.0000), `main-work` 3.565/6.028/6.338, `render` 0.726/0.941/1.006, `gpu` 1.865/1.893/1.907 ms, 0 B/f GC.
  - Open (1524 f): `formation-view` 0.0007/0.0047/0.0052 ms, `main-work` 3.658/5.937/6.376, `render` 0.820/1.048/1.098, `gpu` 2.470/2.511/2.532 ms, 0 B/f GC.
- **Leftovers**: `.scratch/formation/shots/` keeps 11 cited PNGs; temp scratch and both boxes (`x-left`, `x-boss`) cleaned.
