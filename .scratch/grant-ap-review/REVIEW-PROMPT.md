# Review and fix the grant-ap-spheres land (agy Gemini 4 Neon, high)

`lane/grant-ap-spheres` (40e26bd23, "API 16 sections/buttons, grant_item, spheres") was merged into `ffxu-dev` at
d5e7662ac outside the lead's pipeline: no brief, no report, no review. You own its independent review in this worktree
(`/data/projects/ffx-unity-wt/grant-ap-review`, branch `lane/grant-ap-review`, on current ffxu-dev). The diff is
`git diff d5e7662ac^1 d5e7662ac` (21 files, ~2,100 lines): Lua mod API 16 (`ffxu.menu.section`, `ffxu.menu.row`,
sectioned actions), `ffxu.cheats.grant_item` via native `MsSaveItemUse` (`native/ffx-unity-core/src/cheats.rs`,
`abi/cheats.rs`, `ffx_unity_cheats.h`, `FfxGame.Cheats.cs`), `ModActionsView` collapsible sections and button rows,
and the bundled `grant-ap` mod (Party AP, Spheres +99, Party Members).

## Do

1. **Native grant_item.** Read the cheats code line by line: item id and count bounds (negative, over 99, unknown or
   key items, a full inventory), what `MsSaveItemUse` writes and whether it can corrupt a save, thread and timing
   (only when the game allows it: not mid-battle-action, not during a save/load, not on the title), the ABI (header,
   Rust and C# agree; exports count), and a native test for each bound.
2. **Lua API 16.** The sandbox rules of B62/B91 still hold: budgets, read-only tables, re-entry, reload, refusing bad
   arguments; `grant_item` only for mods that declare the permission (check `ModManifest` and how other cheats are
   gated); API version bump and `docs/modding.md` agree with the code.
3. **ModActionsView.** Collapsible sections and button rows with keyboard (Left/Right), pad and mouse: focus never
   lost or stuck in a collapsed section, filter flattening right, no per-frame allocation, both looks, 16:9 and 4:3.
4. **The mod.** `grant-ap` main.lua: default state, what it grants, that nothing is granted without a press.
5. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Modding|ModActions|Cheats|PcMenu"`.
- Live on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/grant-ap-review`, developer saves only: the mod-actions
  self-test, and open the Grant AP menu (sections, a button row, a Spheres grant) with pictures in both looks.

## Finish

`.scratch/grant-ap-review/REVIEW.md`: line 1 `land`, `land with follow-ups` or `not ready` (the code is already on
ffxu-dev; `land` here means "your fixes may land"); line 2 `reviewed head <sha>`; then findings, fixes with commits,
checks, pictures, follow-ups, owner-check line. Commit it last (`git add -f` for REVIEW.md only) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree; never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
- Players only through `tools/xleft.sh`; never `.scratch/owner-*` saves or `~/.config/unity3d/`; nothing derived from
  the game in git; clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
