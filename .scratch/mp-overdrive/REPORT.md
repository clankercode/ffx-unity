ready 7ea5941a8c29723edc49e5441c285fb01b4bb0d4

# mp-overdrive: shared-battle Overdrive mini-games (mod API 64)

The owner plays; every other game holds the Overdrive until the owner's result is injected. Off by default.

**Not reviewed yet:** everything after review 2 (d4384cebd), that is the merge 32c0536d4 and the wiring 7ea5941a8.

## Merge and wiring

- **Merge** of `ffxu-dev` at 027a15dbe. Conflicts in `game.rs`, `ffx_unity_core.h` and `docs/modding.md`: both sides kept.
  `CurrentApi` stays 68.
- **One gate:** `OverdriveRefusal` calls `SharedBattleRefusal`, as APIs 61 and 63 do.
- **`bs.overdrive_result(body)`**, from `api = 64` on: the same code and answers as `overdrive_sync.apply_result`.
- **`bs.supported().overdrives`** is true, for a mod at API 61 to 63 too, though such a mod cannot share them.
- Docs: `modding.md` (APIs 61 and 64, the manifest key, the checks) and one line of `multiplayer-battle-tap.md`.

**What changes for a mod:** API 64 now needs `shared_battle = true` beside `net = true`. Without `net` the reason is now the
missing `shared_battle` too.

## Checks

| Command | Result |
| --- | --- |
| New and changed tests before the wiring | 9 of 130 failed, each for the missing wiring |
| `native.sh clippy` | exit 0 |
| Linux build and install, Windows build | exit 0; the same 390 `ffxu_` exports |
| `native.sh test linux --lib -- overdrive_sync battle_sync` | 101 passed |
| `native.sh test linux --test overdrive_sync` (real game) | 7 passed |
| `native.sh test linux --test battle_sync_live` (real game) | 4 passed |
| `native.sh test linux --test battle_sync_drive` (real game) | 22 passed |
| `unity.sh check` | compile ok |
| `check-test-filter.py --base 027a15dbe` | exit 0 |
| `unity.sh test EditMode` (the brief's filter) | 1029: 1028 passed, 0 failed, 0 inconclusive, 1 skipped (needs the game folder) |
| `check-privacy.py` | clean |

`MultiplayerOverdriveTests` of `mp-plugin-overdrive` (c97a8a258), run outside Unity over this branch's built API 64 with a
made-up native game: 120 of 120, through `od.apply_result` and through `bs.overdrive_result`.

## For the lead

- **`ffxu-dev` has moved** to fdb395992 (`ui-api66-wire`). It merges without a conflict, but the merged tree was not built
  or tested. Both sides change `ModHost.cs`, `ModRuntime.cs` and `docs/modding.md`.
- **`mp-plugin-integrate`:** the plugin's `mod.toml` needs `api = 64` or higher and `shared_battle = true`. With `net` alone
  100 of those 120 tests fail.
- **Ending the sharing early** (`fault`, `bs.abort`, `bs.release`) does not let go of the Overdrives: the mod has to call
  `od.disarm()`, which `lib/overdrive.lua` does in `on_battle_end()`. The docs say so.
- Battle numbers are not the battle tap's. The mod must check that the sender commands the character.

## Known limits

- The review says the desktop mod has the old symbol rule: mixed rooms need the change there too.
- Timeout and release misses are not sent, so battles may then differ.
- Fury played to the end gave 5 or 6 hits, sync on or off. Cause unknown; the test stops at 4.

## Not run

An Overdrive held inside a driven battle (APIs 61 and 64 together on the real game): the live tests cover each alone. Live:
Status and Aurochs Reels, an early result with a moved seat, underwater reels. Also `--hook-census`, an IL2CPP player, a mod
in a running player, the desktop mod.

Left in `.scratch/mp-overdrive/`: logs and scripts; this round's in `wire/`.
