land
Reviewed at a68d3b818 (code 3f5362b45). Opus 5.6, independent review 3 (`wire-r1`), focused on `d8dcd4872..a68d3b818`.

**0 blockers, 0 majors, 4 minors.** None has to hold the landing. Minors 1 and 2 are small fixes in `SharedBattle.cs`.
Paths: `M/` is `unity/FFXUnity/Assets/FFXU/Runtime/Modding/`, `N/` is `native/ffx-unity-core/src/`.

## Findings

| # | Severity | Where | What |
|---|---|---|---|
| 1 | Minor | `M/SharedBattle.cs`, `Tick` and `Take` | A late refusal of `begin` can be taken for the refusal of a host's Start |
| 2 | Minor | `M/SharedBattle.cs`, `Take` | The `refused` event is lost when another battle starts first |
| 3 | Minor | `N/battle_sync/drive.rs`, `free` | FFXU's own pause is not seen at the frame boundary, though the texts say so |
| 4 | Minor | `docs/multiplayer-battle-tap.md`, `ffx_unity_core.h` | Some lines are out of date |

### 1. A late refusal of `begin` can be taken for a Start's

`Tick` calls `Ask` (which drives the Start) before `ReadTap`. A `REFUSED` event has no mark of whose it is, so one that was
already waiting is read as the answer to the Start that was driven a moment ago.

- **It takes:** a guest whose mod calls `begin` and `apply_start` within one game update, and a `begin` refused at that
  update's boundary while the borrow is granted there. A talk, a cutscene, an effect or a fade that starts just then does
  it. A menu or a room change does not, since the borrow is refused too.
- **After "no control":** the Start is dropped with the fault "the player is in a talk or a cutscene".
- **After "busy":** the driven battle starts, but its `starting` is ignored. The guest stands at the barrier for 12 s, then
  plays alone.
- **Why minor:** the window is one update, no bundled mod calls both, and the player's own save comes back.
- **Evidence:** reproduced with the lane's `SharedBattle` and its test game, outside the repository. For "busy" I made the
  test game answer later drives with "a battle runs", as the native `ready` does.
- **Fix:** call `ReadTap` before `Ask`. In a patched copy both cases then give `refused`, and the shared battle starts.

### 2. The `refused` event is lost when another battle starts first

Any `START` clears `_begun`. If a random or story battle starts between the `true` and the boundary, the native side then
says "a battle runs" and nobody is told. `docs/modding.md` promises a `refused` event.

- **A guest's mod** hears nothing at all. A host's gets `starting` with another label.
- **Evidence:** reproduced the same way, for both roles. That the game can start a battle in that gap was read, not played.
- **`lib/fiends.lua` copes:** it gives up after 10 s (`BEGIN_MS`), and it follows the battle bit.
- **Fix:** clear `_begun` only when the `START` has the label that was begun. Checked in the same patched copy.

### 3. FFXU's own pause is not seen at the boundary

`free` reads the game's own pause word, not `ffxu_set_paused`. `Boundary::wait_at_frame` runs an update for a waiting job
even while FFXU holds the game. So if the Esc menu opens right after a `true`, the battle is asked for behind it and starts
once the menu is closed, with no `refused`. The header ("not in ... a pause", "All of it is looked at again") and
`modding.md` ("If the player opened a menu") say otherwise. The Lua check does refuse an open Esc menu.
Read, not reproduced. **Fix:** ask for the held pause in `free` too, or say in both texts that only the game's own counts.

### 4. Lines that are out of date

- Refusal 8 is "another driven start waits" and event 5 "a driven start that became no battle", in the doc and the header.
  Both also apply to a battle that `begin` asked for.
- "Replaying a desktop recording ... nobody has shown" (line 491) came from `ffxu-dev`, but `mp-replay-check` is merged now.

## What was asked

| Point | Verdict | Evidence |
|---|---|---|
| 1. Merges | Correct | Each merge was made again and compared. 2db356925: 4 conflicts, d4738b008: 2, both sides kept. 392b52539: none. No file of either branch is missing, and the lines gone against `ffxu-dev` are replaced ones |
| `CurrentApi` | 68 | `ModManifest.cs:41`. API 61, 62, 63 and 67 are all registered and stopped |
| `SharedBattleRefusal` | Shared cleanly | API 61 adds only "not available here" and "does not hold it". The gate tests hold every call to its text |
| 2. ParityV2 | Correct | 2 arms as 3, 130 as 131. A Start with 2 alone is refused by the codec and natively. Unknown rules are refused. A battle that is not held leaves rule 2 out of its Start |
| 3. `begin`, refusals | Correct, but for 1 to 3 | All gates named in the brief are there. The native ones are asked at the call and at the boundary; nothing stays behind after a refusal, and the first strike is put back |
| `first_strike` | Correct | `"party"` 1, `"fiends"` 2, nil -1; anything else is an error in the mod. 1 and 2 match the game's code; type (0, 0) matches the desktop mod's call |
| Host and guest | Correct | On the real game a host's battle waited for Go and a guest's did not |
| Exports | Equal | 381 on Linux, 381 on Windows, the same names, `ffxu_battle_sync_begin` in both |
| 4. R2 minor B | Fixed | The generation is taken with the start and compared after the hold was read. A disarm after that clears the battle, and the game's hold drains |
| 5. `desktop_replay.rs` | Correct | Three added lines, no assertion touched. The borrow's job runs before the start's; a refused borrow fails the test through `REFUSED`. A real guest also waits for the answer and keeps its config and names; the test keeps nothing, so that all bytes are the recording's |

## Checks run

All in this worktree at a68d3b818.

| Check | Result |
|---|---|
| `git status --short` | empty, before and after |
| `python3 -I tools/check-privacy.py` | exit 0, clean, before and after |
| `git merge-tree --write-tree ffxu-dev HEAD` | exit 0; `ffxu-dev` is still d71fcf605 |
| `tools/native.sh clippy` | exit 0, 0 warnings |
| `test linux --lib -- battle_sync save_borrow encounter` | 130 passed, 0 failed |
| `--test battle_sync_drive` (real game, all of it) | 22 passed, 0 failed. This had not been run since the last merge |
| `--test desktop_replay`, no recording named | 10 passed; the two that need a recording do nothing |
| `--test desktop_replay` with B613's joint12 (real game) | exit 0; 9 of 9 turns equal under rules 0x83, ParityV2 among them |
| `tools/unity.sh check` | exit 0 |
| `check-test-filter.py --base d71fcf605` | exit 0, selects all 9 changed classes |
| EditMode with that filter, the vectors and a test relay | 1218 total, 1215 passed, 0 failed, 3 skipped (they need `FFX_GAME_DIR`, one an import cache too) |

The begun battles on the real game: asked for strikes 1, 2 and none, they had 1, 2 and 0. In a room that came up, `begin` was
refused for 19 updates and then taken.

## Not verified

- **No player was run**, and no battle between two games. `lib/fiends.lua` was not run against the real `begin`.
- **A talk, a cutscene and an effect** refuse `begin` in unit tests with made-up memory only.
- **The fixes for 1 and 2** ran in my probe only, not in the EditMode tests.
- **The plug-ins were not built again.** The exports and the EditMode run are of the lane's own builds at 3f5362b45; only
  `REPORT.md` changed after it.
- **Not run:** `battle_sync_ai_stream`, `--test save_borrow`, the other eight desktop replays, the whole native suite, IL2CPP.

Probe and logs: `/tmp/r3-battle-api.qS3T8n` (`probe/`, `probe-fixed/`, `probe.txt`, `probe-fixed.txt`).
