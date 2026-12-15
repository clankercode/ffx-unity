land with follow-ups
reviewed head f52e53aa1

# Review: lane/blitz-scorers-cheat (Opus, high)

Scope: `git diff ffxu-dev...HEAD`, which covers the outside commit 49154373d and the lead merge cfd90627d. The review
fixes and the live run were done at ff6be6316 (API 23). After B396 (API 23) and B395 (API 24) landed, the lane moved to
mod API 25 and merged ffxu-dev (see "API 25 and the ffxu-dev merge").

## Findings

1. **Game-memory writes: safe and exact (OK).**
   - Offsets match ffx-rust and the existing readers: g_SaveData 0x0112_ca90, LEAGUE_GOALS +0x1894, TOURNEY_GOALS
     +0x190c (u16[60]), GOAL_LOG +0x16a2, and post-Luca means story > 582.
   - `set_blitz_goals` writes exactly one `u16`, clamped to 0..9999. It runs as a boundary job on the game thread,
     using the same ticket flow and gate as grant_ap, learn_primers and airship. The gate covers: no game, battle,
     sphere grid, save/load, room change, and before Luca blitzball.
   - In a match, the game adds its live GOAL_LOG to the saved tally at full time. A cheat write therefore changes the
     base, and the match's own log and half-time table stay consistent. The reader shows saved plus live.
   - The scorers snapshot store sits under a mutex. The HUD reader and the post-write refresh can't tear.
2. **Name loading could read a half-loaded dictionary off the game thread (FIXED, 79f009471).**
   - `ensure_names` ran from `ffxu_blitz_name` on the caller's (Unity main) thread. MacroDic_Load sets g_MacroDic
     before its 16 section pointers, so a read during the game's load could cache an empty or partial players/techs
     table for the rest of the session.
   - Fix: `ffxu_blitz_name` now only raises a `NAMES_WANTED` flag. The observer refreshes the names on the game
     thread at the frame boundary, under catch_unwind. A dictionary whose players or techs section is still empty is
     refused, and the flag stays set so the next boundary retries.
   - Test `names_refuse_a_half_loaded_dictionary_and_read_it_once_whole` failed before the fix
     (`.scratch/blitz-scorers-cheat/names-red.log`) and passes after it (`names-green.log`).
3. **smoke.c did not cover the new exports (FIXED, 59b9245e0).**
   - smoke.c now includes `ffx_unity_blitz.h` and checks null and short buffers for `ffxu_blitz_competition_scorers`,
     `ffxu_set_blitz_goals` and `_result` (return codes 41-44 after the merge; see the merge section).
   - Without the include, smoke.c fails to build (implicit declaration), because the umbrella `ffx_unity.h` lacks
     the blitz header (see follow-up 2).
   - NativeExportsTests already reflects over every DllImport, so it needed no change.
4. **Clippy identity_op in the scorers test (FIXED, 161b7895f).**
5. **No live self-test existed (ADDED, ff6be6316).**
   - New `BlitzScorersEditorSelfTest`:
     `--selftest-blitz-scorers-editor --devsave=82 --mods --assume-focus [--scorers-editor-shots=DIR]`.
   - Documented in docs/dev-tools.md.
6. **Cheat-rule parity (OK).** The new cheat follows the same rules as the existing cheats:
   - It needs CheatGate (`cheats = true` plus the cheats switch on).
   - Every refusal toasts through RefuseCheat ("cheats are off" and the rest), and success toasts.
   - The cap of 8 pending tickets applies, and the done callback runs once.
   - Like the other cheats, it charges no Budget.
   - The bundled mod ships with `enabled = false`.
7. **API/ABI (OK).**
   - The header, `abi/blitz.rs`, `abi/cheats.rs` and the C# DllImports agree.
   - Null and short buffers return 0.
   - The API 21 `ffxu_blitz_scorers` HUD is unchanged, and B384's tests pass.
   - docs/modding.md, the manifest pin and the Mods page agree on the lane's API (25 after the move).
8. **Mod and Lua API (OK).**
   - Tables are read-only and arguments are checked.
   - `competition_scorers` returns nil, not an error, when no competition is active.
   - The mod reads only on open, Refresh, or a `scorers_version` change, so nothing is allocated per frame.
   - The buttons clamp to 0..9999, and the table refreshes after a write.
9. **Auto label (observation, low severity, not fixed).** In the live run the Mods table's Auto mode showed the
   League section, while the field-level auto read before the write had returned the tournament. Most likely the
   league became non-empty after the test's write, and the native auto order prefers an active competition, then a
   non-empty league. It was not checked at the stadium menu (follow-up 6).

## Checks (at ff6be6316)

| Check | Result |
|---|---|
| `tools/native.sh clippy` | clean |
| `tools/native.sh test linux` | 868 passed, 0 failed, 4 ignored |
| `tools/native.sh build linux` + `install-unity linux` | OK |
| `tools/unity.sh check` | OK |
| EditMode filter (`BlitzScorers\|Blitz\|Modding\|...\|UiOrderTests`) | 341/341 passed |

## Live run

Setup:
- Run on x-left, stamp 20261215-224712-2145092, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-scorers-cheat`.
- Developer save 82: map 223 nagi00 (Calm Lands), story 2400, 1861x1024.
- Result: PASS.

Native reads:
- auto read: tournament, 4 rows: 1. #0 Tidus team 5 at 8 goals; then #21, #31 and #32 at 1 goal each.
- league read: none (n = 0).
- tournament read: the same 4 rows.
- comp 9 and an 8-byte buffer were refused.

Write:
- `set_blitz_goals(league, #0, 7)` returned
  `{"competition":"league","goals_after":7,"goals_before":0,"ok":true,"player":0}`, and the read-back was 7.
- Out-of-range player, comp and goals requests were refused.

Mods page and toasts:
- The Mods page table showed "▾ Competition (Auto) | View | ▾ League Top Scorers (saved) | 1. Tidus (Aurochs) — 7".
- +1 with cheats off was refused with the toast "Blitz Scorers Editor: cheats are off", and the value stayed 7.
- +1 with cheats on went 7 → 8 with the toast "Tidus: 7 → 8 goals", and the row refreshed.
- The value was restored to 0 at the end.

Log:
- log-scan found 0 FFXU errors.
- The 7 allowed native lines are game-asset noise (FMOD SFX and VIRTUOS font .dds).

Stills:
- `/data/projects/ffx-unity-wt/blitz-scorers-cheat/.scratch/blitz-scorers-cheat/stills/01-mods-table.png`
- `/data/projects/ffx-unity-wt/blitz-scorers-cheat/.scratch/blitz-scorers-cheat/stills/02-refused.png`
- `/data/projects/ffx-unity-wt/blitz-scorers-cheat/.scratch/blitz-scorers-cheat/stills/03-plus-one.png`

Player log: `.scratch/blitz-scorers-cheat/live-player.log`.

## API 25 and the ffxu-dev merge

The order was lead-set: B396 = 23 and B395 = 24, so this lane is 25.

- **bde22a324, move to mod API 25** (renamed before the merge so the two ModHost.Api23.cs files don't collide):
  - ModHost.Api23.cs → ModHost.Api25.cs and BlitzScorersApi23Tests.cs → BlitzScorersApi25Tests.cs, each with a fresh
    .meta GUID.
  - `>= 25` gates in ModHost.Api7/Api12; CurrentApi 25 and its ModdingTests pin.
  - The bundled mod's `api = 25` and its header comments; the self-test's API check.
  - API-number strings only in the tests (`old24` is the isolation mod; goal values untouched).
  - The docs heading and paragraph, dev-tools.md, and the native/interop comments.
- **aaa31dd78, merge ffxu-dev at eddabc757.** All six conflicts were two additions in the same place; both sides kept:
  - `abi/blitz.rs`, `ffx_unity_blitz.h` and `FfxGame.Blitz.cs`: B389's `ffxu_blitz_tech_menu` and this lane's
    `ffxu_blitz_competition_scorers`. Each function keeps its own copy-out tail, and the C# missing-entry flags keep
    both `_noBlitzCompScorers` and `_noBlitzTechMenu`. Neither function body changed.
  - ModManifest.cs and the ModdingTests pin take 25.
  - docs/modding.md: B396's API 23 and B395's API 24 sections stay, and API 25 follows them.
- **50d56b0a2, smoke.c codes.** The merge showed that my 59b9245e0 reused 37-40, and 37 already meant
  `ffxu_fx_own_camera_applied`. A failing smoke run must name one check, so the new checks are now 41-44.
  The older duplicates on ffxu-dev (7, 10, 33, 36) are not this lane's and are left alone (follow-up 6).
- **f52e53aa1, B395's API 24 test.** After the merge, `AnOlderModPassingCollapsibleGetsTheWindowItAlwaysHad` failed
  (402/403) because it pinned `CurrentApi == 24`. Collapsible windows stay API 24, and the exact newest pin lives in
  ModdingTests (25), so the test now asserts `>= 24`. The rest of it (API 2/17/22/23 mods get no fold, API 24 folds) is
  unchanged. Failed before the fix, passes after it.

### Checks after the merge (at f52e53aa1)

| Check | Result |
|---|---|
| `tools/native.sh build linux` + `install-unity linux` | OK |
| `tools/native.sh clippy` | clean |
| `tools/native.sh test linux` | 873 passed, 0 failed, 4 ignored |
| `tools/unity.sh check` | OK |
| EditMode filter + `BattleInfo` | 403/403 passed |

- The EditMode suite reports `Failed(Child)` with 0 failed tests. That is the RealDataIsolation teardown coming back
  inconclusive because the owner's live FFXUnity player was using the real data folder at the time.
- No second live run: the merge changed no function body in native or blitz code, only placed B389's export beside
  this lane's.

## Follow-ups

1. On a first name miss, `ModRuntime.ResolveBlitzPlayerName/TeamName` falls back to
   `ReadMessage("macro:macrodic")`, an archive read on the main thread. It costs once per session. A later lane
   could rely only on the boundary refresh.
2. The umbrella `native/include/ffx_unity.h` does not include `ffx_unity_blitz.h` (nor the classic, core or
   sphere_grid headers). This was there before this lane.
3. There was no live read at the stadium menu or during a match; the save only reaches the field. Unit tests cover
   both.
4. Like the other cheats, `SetBlitzGoals` charges no mod Budget. Change that across all the cheats if wanted.
5. Auto-mode labelling (finding 9): check at the Luca stadium menu with a save in an active league.
6. smoke.c on ffxu-dev already reuses return codes 7, 10, 33 and 36, so a failure there names two checks.
