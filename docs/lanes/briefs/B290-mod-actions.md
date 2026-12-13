# B290 mod-actions: mod menu entries in the pause menu, and a "Grant AP" debug mod

Owner request (2026-12-14): "new plugin: grant AP debug/cheat. should be accessible through the pause/f10 menu.
whatever menu/ui approach is used should work when many plugins are installed."

Mods (the owner's "plugins") are Lua, `docs/modding.md` (API 1-11, `Runtime/Modding/`). Today a mod has panels,
windows, keys and toasts, and cannot change the game's memory. This lane adds two things.

## Do

1. **A menu home for mods (Mod API 12).** A mod can register actions (a label, an optional short description, and a
   handler; later maybe a toggle or a number) that appear in one place reached from both the Esc pause menu and
   Settings (F10): a "Mods" entry that lists installed mods, each opening its own list of actions. It must stay usable
   with many mods (say 30 mods with 10 actions each): grouped by mod, scrolling, keyboard/mouse/pad, and a filter box
   if the list is long. Mods with no actions don't clutter it. Follow the look of the existing pause menu and
   Settings pages (`UI/PauseView.cs`, `UI/OptionsPanel.cs`, `UI/ModsPage.cs`).
2. **Game-changing actions, safely.** Add a small set of named, vetted actions implemented in C#/native (never raw
   memory writes from Lua): first `grant_ap(member, amount)`, applied on the game thread at the frame boundary the
   way other writes are (look at how the native side already writes game state, e.g. the party picker or room warp).
   The game's own level-up rules must hold: granted AP turns into Sphere Levels exactly as AP earned in battle would.
   A mod may call these only if its `mod.toml` says `cheats = true` **and** Settings › Mods › "Allow cheat mods" is
   on (default off); otherwise the call is refused with a clear error. Every use writes one log line and a toast.
3. **The bundled "Grant AP" mod** (`StreamingAssets/mods/grant-ap/`, off by default like the other bundled mods):
   actions to grant AP to one party member or all, in amounts that make sense (e.g. 100, 1,000, enough for the next
   Sphere Level). Works in the field; refuses in battle and on menus where the game could be mid-change, with a reason.
4. Document API 12 in `docs/modding.md` like the other versions, with an example.

## Checks

- `tools/native.sh clippy` and `tools/native.sh test` (native tests for the AP write and its S.Lv arithmetic);
  `tools/unity.sh check`; `tools/unity.sh test EditMode "Mod|Pause|OptionsPanel|<your tests>"`. Each test fails
  without its change; run one mutation yourself.
- Live (developer save): open the Mods entry from Esc and from F10, grant AP with the bundled mod, check the member's
  AP and S.Lv in the Triangle status page, and that it is refused with the setting off. Pictures you looked at.
- Load 30 throwaway test mods (in the run's own mods folder) and show the menu stays usable; measure that the menu
  adds no per-frame cost while closed.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mod-actions tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/mod-actions/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; the design, each change and test, the
mutation, the pictures, the sweep, an owner-check text. Commit it with `git add -f` last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Lane B291 capture-helper adds Mod API 13 at the same time: keep API 12 to this lane's calls, and when you merge
  `ffxu-dev` keep both sides.
- Players only through `tools/xleft.sh` with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mod-actions`; developer saves
  only (never `~/.config/unity3d/` or `.scratch/owner-*`); never touch windows on this machine's desktop; player
  built from your head (`xleft.sh sync`); clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started. Long jobs in the background; never end your
  turn to wait.
- Nothing derived from the game in git. `upstream/`, ffx-rust and the game folder are read-only. No GPL/LGPL.
- Before each commit restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
