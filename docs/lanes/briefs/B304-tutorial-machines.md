# B304 tutorial-machines: the tutorial helper machines' screens, drawn by FFXU

Owner request (2026-12-14): the machines and consoles around the world that teach the player (the tutorial
terminals, e.g. the ones that explain battle, the sphere grid, Overdrive, elements, status effects) should have a
proper FFXU UI, as the Monster Arena now has (B289 `arena-ui`).

## Do

1. **Survey first** (write `.scratch/tutorial-machines/SURVEY.md` and commit it before any code):
   - find every tutorial machine/console in the game (room, worker/model, which script call opens it), with a census
     table (room, map id, what it teaches, which screen it opens);
   - for each, the screen path the game takes (which menu controller and `MainMask` bit, `sa_menu` `sbin`, a
     Flash `.swf`, a message window, a tutorial battle) and what FFXU draws today (works, hidden, the game's own
     picture, a stub);
   - read how B289 found the `sa_menu` screens (`.scratch/landed/arena-ui/REPORT.md`, `native/ffx-unity-core/src/
     arena.rs`, `UI/Arena/`) and how B47 tutorial-text / B196 aeon-tutorial / the tutorial pages handle tutorial
     text; reuse them, don't build a second reader.
2. **Then build** the screens the survey shows FFXU doesn't draw well, the same way B289 did: a read-only native
   observer of the game's own screen state, a C# model and an FFXU page in the field-menu style, input only as taps
   along the game's own navigation (B85 click rules, B29 owned taps cleared on close/block/player input). Lua-first
   where a page fits (RULES "Lua first, grow the API"). If the survey finds more than about four distinct screens,
   build the most-used two and list the rest as follow-ups with their cause.
3. Both looks; keyboard, pad and mouse; Esc/F7/focus loss leave no stuck taps.

## Checks

- Native: `tools/native.sh clippy`, `test`, then `install-unity`. `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Tutorial|Arena|FieldMenuPages|HelpPage|FlashScreens"` (and classes you touch). Tests
  for each screen model and the driver, each failing without its change; one native and one C# mutation.
- Live: each built screen opened at its machine (developer saves or warps), both looks, pictures you look at
  yourself. Cost: closed = the mask check only; open and idle 0 B/frame.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/tutorial-machines tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/tutorial-machines/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; the survey summary and census;
per screen the cause, the change, pictures; tests, cost, sweep; follow-ups; an owner-check text. Commit it with
`git add -f`, last, and stop. Don't start your own independent review: the lead starts it.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/tutorial-machines`.
  Developer saves only; never `.scratch/owner-*` saves or `~/.config/unity3d/`. `--exclusive` at most 300 s,
  windowed. Never touch windows on this machine's desktop. Build the player from your head (`xleft.sh sync`); after
  any native change `tools/native.sh install-unity` first. Clean both boxes after (`--host x-left clean --all`,
  then `--host x-boss`).
- Nothing derived from the game goes into git (no game art or text; names come from the game at run time). The game
  folder, `upstream/` and ffx-rust are read-only. No GPL/LGPL.
- Processes: never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in the
  background; wait on their exact PID and keep working. Never end your turn to wait.
- Before each commit restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit with no attribution. If
  `ffxu-dev` moves, merge it, keeping both sides of a conflict.
