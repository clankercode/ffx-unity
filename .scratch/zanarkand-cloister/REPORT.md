ready b66eafc9c

# B321 zanarkand-cloister — Report

## Real Sequence and Boss

From direct disassembly of `dome0100.ebp`, `dome0700.ebp` (room `320`), `dome0200.ebp` (room `317`), and `dome0300.ebp` (room `318`, Chamber of the Fayth) plus `ffx battle list` (details in `.scratch/zanarkand-cloister/RESEARCH.md`):

1. `dome0100 w17 e4` writes `story = 2767`; `w26 e4` enters `dome0700` (map `320`, ent `0`).
2. Solving all 6 tile/sphere patterns increments local `v15` (`0 -> 6`) and runs `w39 e46` (or `w39 e47`): when `v15 == 6`, it enables Save Sphere `w9` (`w9 e11`) and writes **`story = 2775`**.
3. Walking through doorway `w42` runs **`w42 e4`**: when `story == 2775`, it walks Tidus and calls **`Native_MapChange(317, 0)`** (`dome0200`).
4. `dome0200 w11 e1` sees `v0 == 2775` and runs `w11 e2` (intro cutscene -> `Native_014a_SetBattleEndStatus(1281, 0, 20)` -> **`Native_7002_BtlLabelExe(0x02050000, 1)`** = battle field `517` `dome02`, formation `dome02_00`: **`m129` Spectral Keeper**, 52,000 HP + 6x `m146` Circle).
5. Winning Spectral Keeper writes **`story = 2780`** and calls `Native_MapJump(320, 1)` back to `dome0700`, where `w33 e1` (`v0 == 2780`) runs **`w33 e2`** (post-boss lift cutscene -> writes **`story = 2785`** -> `Native_MapJump(318, 0)` into `dome0300` -> `story = 2790`). Returning to `dome0700` at `story = 2780` is outside `unfinished_trial()` (`0..2775`), so the skip offer does not reappear.

**What the old skip jumped over:** `ZANARKAND_STEPS` step 1 was `w33 e2` and `tail` was `story 2785, map 318, ent 0`. When `w39 e46` stalled at `story = 2767` (`v15 < 6`), the stall fallback warped straight to `dome0300` (`318`, `story 2785`), skipping both **Spectral Keeper** (`dome0200`, `317`, `2775 -> 2780`) and the post-boss cutscene (`w33 e2`, `2780 -> 2785`).

## Fix

- `native/ffx-unity-core/src/cloister.rs`: changed `ZANARKAND_STEPS` step 1 `w33 e2 -> w42 e4` and Zanarkand `tail` `Tail { story: Some(2785), map: 318, entrance: 0, fade: None } -> Tail { story: Some(2775), map: 317, entrance: 0, fade: None }`. Destruction Sphere chest (`w32 e2`, Magistral Rod, `save+0xc5c |= 0x20`) and `"Play it myself"` are unchanged.
- `unity/FFXUnity/Assets/FFXU/Runtime/Debug/TestHelper/CloisterSites.cs` & `Tests/EditMode/TestHelperTests.cs`: updated Zanarkand `ExitRoom` `318 -> 317`.
- `unity/FFXUnity/Assets/FFXU/Runtime/UI/Cloister/CloisterSelfTest.cs`, `Tests/EditMode/CloisterSkipTests.cs`, `docs/dev-tools.md`: added `--cloister-expect-room=N`, `--cloister-max-story=N`, `--cloister-expect-battle=S` (waits for `World.Battle` + live monsters and saves `battle.png`), and `ValidatePostSkipTarget`.
- `docs/upstream/ffx-wasm-cloister-skip.md`: added section 5 documenting the Zanarkand fix relative to `ffx-wasm`.
- **Lua API:** kept in native Rust + C# self-test (no new HUD/UI surface; cloister skip execution belongs in `ffx-unity-core`).

## Six-Cloister Audit (6 checked; 1 affected before, 0 after)

| Cloister | Room / Script | Window | Steps / Stall / Tail | Verdict |
|---|---|---|---|---|
| Besaid | `122` (`bsyt0100`) | `0..164` | `w30 e5 (164)`; stall `w0 e53 lv3 +0x9d8` -> tail `164, map 103 ent 0, fade [0,0]` | Clean: no battles/save spheres in `bsyt0100`; tail matches `w30 e5`; Valefor scene in `bsyt0300` intact. |
| Kilika | `108` (`klyt1000`) | `0..344` | `w37 e4`; no stall/tail | Clean: no battles/save spheres/story writes in `klyt1000`; exits to `klyt1100` (`45`, Ifrit scene). |
| Djose | `214` (`djyt0600`) | `0..998` | `w6 e6 (998)`, `w66 e4`; no stall/tail | Clean: no battles/save spheres in `djyt0600`; real solve + exit to `djyt0700` (`90`, Ixion scene). |
| Macalania | `239` (`mcyt0500`) | `1542..1557` | `w44 e4`; no stall/tail | Clean: way in (`1530`, before Seymour in `mcyt0600`) excluded; way out (`1545`/`1550`) has no battles/save spheres; `w44 e4` exits to `mcyt0200` (`106`, Great Hall escape -> Wendigo intact). |
| Bevelle | `306` (`bvyt1100`) | `0..2145` | `w56 e4`; no stall/tail | Clean: no battles/save spheres/story writes in `bvyt1100`; `w56 e4` exits to `bvyt1200` (`226`, Bahamut scene). |
| Zanarkand | `320` (`dome0700`) | `0..2775` | `w39 e46 (2775)`, `w42 e4`; stall `2767` -> tail `2775, map 317 ent 0` | **Fixed**: previously jumped over Spectral Keeper (`317`) + `w33 e2` to `318` (`2785`). Now stops at `dome0200` (`317`, `2775`). |

## Tests (Fail Before -> Pass After)

- **Native (`cloister.rs`):** `room_table_has_all_six_cloisters_and_exact_steps`, `zanarkand_stall_fallback_stops_at_boss_room_317_story_2775`, `zanarkand_steps_enter_boss_room_317_and_preserve_prize`: **3 FAILED before fix** (`w33 e2` / `Tail { story: 2785, map: 318 }`; `22 passed; 3 failed`), **PASS after fix** (all 25 `cloister::tests::*`).
- `tools/native.sh clippy`: **PASS** (`0 warnings`, 11.75s).
- `tools/native.sh test linux`: **PASS** (`0 failed`, `0 game-gated tests skipped`: `ffx-import` 75, `ffx-state-cs` 2, `ffx-unity-core` lib 626 passed / 2 ignored, 17 integration tests passed / 2 ignored).
- `tools/native.sh build linux` & `tools/native.sh install-unity linux`: **PASS** (`sha256 59aa4ef3...`).
- `tools/unity.sh check` (at `b66eafc9c`, post-merge of `ffxu-dev`): **PASS** (`FFXU compile ok`).
- `tools/unity.sh test EditMode "Cloister|DebugLauncher|StatusPage|TestHelper|SelfTestRetapGuard"` (at `b66eafc9c`): **PASS** (`37 passed, 0 failed, 0 skipped`, 6.27s; includes `PostSkipTargetRejectsChamberOfTheFaythAndAcceptsBossRoom`).
- `tools/unity.sh build linux64` & `tools/xleft.sh --host x-left sync`: **PASS** (`0 errors`, `no imported level in the build`).
- `python3 -I tools/check-privacy.py`: **`privacy: clean`**.

## Live Evidence (on `x-left`, own build, developer saves only; 0 exceptions via `log-scan.py`)

- **Zanarkand `skip` (`--devsave=98 --selftest-cloister=skip --cloister-walk=320 --cloister-expect-room=317 --cloister-expect-story=2775 --cloister-max-story=2779 --cloister-expect-battle=60`)**: **PASS** — `room 320->317 story 2767->2775 bits 0x1f fallback=True result='Trial skipped' speed=1.00; battle started room=317 story=2775 level=/map/dome/dome02/ monsters=[b20:52000/52000]`.
  - Log: `.scratch/zanarkand-cloister/live/zan-skip.player.log`
  - Pictures (visually checked): `.scratch/zanarkand-cloister/shots/zan-skip/panel.png`, `.scratch/zanarkand-cloister/shots/zan-skip/end.png`, `.scratch/zanarkand-cloister/shots/zan-skip/battle.png` (Spectral Keeper rendered in 6-glyph arena with Auron/Wakka/Lulu & CTB HUD).
- **Zanarkand `prize` (`--devsave=98 --selftest-cloister=prize ...`)**: **PASS** — `room 320->317 story 2767->2775 bits 0x1f->0x3f roomFlag=True fallback=True result='Prize taken: Magistral Rod · Trial skipped' speed=1.00; battle started room=317 story=2775 level=/map/dome/dome02/ monsters=[b20:52000/52000]`.
  - Log: `.scratch/zanarkand-cloister/live/zan-prize.player.log`
  - Pictures (visually checked): `.scratch/zanarkand-cloister/shots/zan-prize/panel.png`, `.scratch/zanarkand-cloister/shots/zan-prize/end.png`, `.scratch/zanarkand-cloister/shots/zan-prize/battle.png`.
- **Bevelle `skip` (`--devsave=71 --selftest-cloister=skip --cloister-walk=306 --cloister-expect-room=226`)** (note: Besaid has no developer save in `154..163` and owner saves are not used): **PASS** — `room 306->226 story 2135->2135 bits 0x0f fallback=False result='Trial skipped' speed=1.00`.
  - Log: `.scratch/zanarkand-cloister/live/bevelle-skip.player.log`
- **Manual (`--devsave=7 --selftest-cloister-manual`)**: **PASS** — `ordinaryChoice=True, manual=True, sphere=True, start=True, hiddenFocus=0, layoutWarnings=0 (t=180.5s)`.
  - Log: `.scratch/zanarkand-cloister/live/cloister-manual.player.log`

## Sweep, Cleanup & Follow-ups

- **Sweep (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/zanarkand-cloister tools/xleft.sh --host x-left sweep 7 15 27`)**: **PASS** — `3/3 self-checks PASS; 3 compared; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.895 / 9.220 (0–255)` (save 7: `9.220`, save 15: `6.895`, save 27: `6.679`).
- **Cleanup:** `tools/xleft.sh --host x-left clean --all` (removed 624M), `tools/xleft.sh --host x-boss clean --all`, deleted `.build/player`, `.scratch/xleft`, `.scratch/sweep`, `.scratch/b8`, `.scratch/native`, `.scratch/player-builds`, script dumps, and temporary Unity logs.
- **Left in `.scratch/zanarkand-cloister/` (untracked, cited above):** `RESEARCH.md`, `STATE.md`, `live/{zan-skip,zan-prize,bevelle-skip,cloister-manual}.player.log`, and `shots/{zan-skip,zan-prize}/{panel,end,battle}.png`.
- **Follow-ups:** None blocking. Note that Zanarkand's in-room Save Sphere (`w9`) only appears after solving the puzzle manually; skipping goes straight into `dome0200` (Spectral Keeper), and players can save at `dome0100`'s Save Sphere (`w15`) right outside or via anywhere-saves before choosing Skip.
- **Owner check:** try in build NNN: enter the Zanarkand Cloister of Trials (`dome07`, from `dome01` at story 2767) and choose "Skip it" or "Skip it + Destruction Sphere" — confirm you land in `dome02` (story 2775) and fight Spectral Keeper (with Magistral Rod granted if "+ Destruction Sphere" was chosen), rather than skipping to the Chamber of the Fayth (`dome03`, story 2785/2790); after beating Spectral Keeper, confirm the lift cutscene plays into the Chamber of the Fayth without re-offering the cloister skip.
