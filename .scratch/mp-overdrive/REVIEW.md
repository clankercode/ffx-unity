land
Reviewed at d49017009 (Opus 5.6, independent review 3, focused on `d4384cebd..d49017009`: merge 32c0536d4, wiring 7ea5941a8)

**0 blockers, 0 majors, 2 minors.** Neither minor has to be fixed before landing.

## Findings

| # | Severity | Where | Finding |
| --- | --- | --- | --- |
| m1 | minor | `battle_sync.rs:707`, called at `game.rs:1412` | A developer save leaves a battle without letting go of a held Overdrive |
| m2 | minor (docs) | `docs/modding.md:4171` | "Beside `ffxu.battle_sync`" does not say that a host must call `od.arm` before its battle starts |

### m1. The developer-save way out

`leave_first` came in with the merge. It ends a battle through `leave_battle` and `force_end_battle`, but does not call
`overdrive_sync::leave()` as `Job::LeaveBattle` and `ffxu_request_battle_force_end` do.

- **Effect:** with both APIs armed and an Overdrive held, the battle stays busy, so the save waits until the Overdrive times out
  (60 s by default, 600 s at most). It then goes on by itself.
- **Reach:** developer tools only. The Test Helper's cloister warp (`CloisterWarp.cs:177`) and self-tests ask for the save directly.
  Player loads and the developer panel go through `RequestBattleLeave`, which does let go.
- **Fix:** call `crate::overdrive_sync::leave()` in `leave_first`, before `leaving(...)`.
- Read from the code, not reproduced.

### m2. When a host has to arm

A host hears `starting` after its battle has started. A first `od.arm` there answers `true`, but that battle is not synced and the
number goes to the next one. My probe got `true`, then `od.status().battle` nil.

The `od.arm` row does say that a running battle is not shared. The new paragraph on using the two APIs together does not, and the
example only shows a guest ("The host's start came"). One sentence would do: a host arms the Overdrives when it arms
`battle_sync`, and gives the number at `starting`. `lib/overdrive.lua` already does this (`standby`).

## What was verified

**1. Merge**

- I compared every line count of base, both sides and result, for all 327 files `ffxu-dev` changed and all 21 the lane changed:
  nothing dropped, nothing doubled.
- Only `game.rs`, `ffx_unity_core.h` and `docs/modding.md` were resolved by hand.
- Against 027a15dbe the merge replaces one line, the interface list in `ModRuntime.cs`, which gains `IModOverdrives`.
- All seven named lanes are in the history. `ModManifest.cs` is the same as on `ffxu-dev`, with `CurrentApi` 68.
- `git merge-tree --write-tree ffxu-dev HEAD` against fdb395992 exits 0 (tree 9fd193c60).

**2. Gate**

- `OverdriveRefusal` is `SharedBattleRefusal` and then the check for the runtime, the same shape as `BattleRefusal` and
  `EncountersRefusal`. The reasons and their order are the same.
- **The brief's wording differs from the code:** `SharedBattleRefusal` does not look at Supercharge or file mods. `BattleConflict`
  does, and only API 61 asks it (`arm`, `start_message`, `apply_start`, and `begin` for a host). So `od.arm` answers `true` with
  Supercharge on while `bs.arm` refuses. API 63 does the same and the docs do not claim otherwise, so this is not a finding.

**3. `bs.overdrive_result` and `overdrives`**

- At `api = 61`, `62` and `63` the function is nil and nothing else changes. At 64 it is there, and the table is still read-only.
- It calls `OverdriveApply(m, body)` and answers `true`, or `false, why`. Something that is no string is a Lua error, as in
  `apply_result`.
- `supported().overdrives` is true from API 61 on. No multiplayer plugin branch reads it; `battle_proto.lua` never advertises it.
- The docs match the code, `od.disarm()` after a `fault`, `bs.abort` or `bs.release` included.

**4. APIs 61 and 64 together** (my probe: the built `FFXU.Modding.dll`, made-up native games, outside Unity)

| What happens | Overdrives | Battle |
| --- | --- | --- |
| script error, unload, reload, player's switch off | let go first | let go after |
| `bs.abort`, `bs.release`, Esc › leave, link lost | still held until `od.disarm()`, as documented | sharing ends |
| `od.disarm()` in the `fault` handler | let go | still acquired, armed for the next one |
| one mod holds the battle, another the Overdrives | work | work |

By reading: a driven battle goes through the same `MsBattleExe` hook that API 64 counts battles from. A battle that
`encounters.hold` keeps back is not counted. The other modules merged in hook none of the mini-game functions.

## Checks run

| Command | Result |
| --- | --- |
| `git status --short` | empty before and after |
| `python3 -I tools/check-privacy.py` | clean, exit 0 |
| `tools/native.sh clippy` | exit 0 |
| `tools/native.sh test linux --lib -- overdrive_sync battle_sync` | 101 passed, 0 failed |
| `tools/unity.sh check` | `FFXU compile ok`, exit 0 |
| `check-test-filter.py --base 027a15dbe`, without and with the filter | exit 0; both changed classes selected |
| `tools/unity.sh test EditMode` (the brief's filter) | 1029: 1028 passed, 0 failed, 1 skipped (needs the game folder) |
| `ffxu_` exports, Linux and Windows | 390 each, identical |
| Extra: probe of both APIs | 9 of 9 |
| Extra: trial-merged tree (fdb395992), C# compiled in `/tmp` | Interop, Runtime, Modding and EditMode tests: 0 errors |
| Extra: its `OverdriveSyncTests`, outside Unity | 33 of 33 |
| Extra: its `ModBattleSync*` and `SharedBattleTests`, outside Unity | all passed but one |

- That one is `NoCheatAndNoGearMarkWhileTheSaveIsAnotherPlayers`. It fails outside Unity on this branch too, on a missing Unity
  method, and passed in the Unity run above.
- `ffxu-dev` changed no native file since 027a15dbe, so the merged native code is this branch's.

## Not verified

- **Exports:** read from the lane's own builds of 32c0536d4, not rebuilt. No native file changed after that commit.
- **Live tests:** not run again. The lane's logs say 7 (`overdrive_sync`), 4 (`battle_sync_live`) and 22 (`battle_sync_drive`) passed.
- **On the real game:** an Overdrive held inside a driven battle (APIs 61 and 64 together); m1.
- **The trial-merged tree inside Unity**, and its other tests. The combined check after landing should cover it.
- An IL2CPP player, a mod in a running player, the desktop mod.

My logs and the probe are in `/tmp/r3-overdrive.8h4VCl`, with the two ignored Unity output files my runs had left in `.scratch/`.
