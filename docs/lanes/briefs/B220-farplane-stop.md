# B220 farplane-stop: the Farplane entrance stops the game; the UI can't recover

Owner (2026-12-10 ~15:5x, build 121): on reaching the Farplane for the first time (map 257 `ikai01`, story 1132,
from map 175) "the cutscene ends or something and my screen just went black". Afterwards Insert, F10 and the other
UI do nothing (F12, the FPS display and `\\` still work). Save says "unported address 0x00638f50 (not in ffx.sym)
called from YnMapChain_clearBit0_0091a200 <- Script_Run <- … <- Sg_MainLoop". The pause menu, reached via
Load save › Back, can't be closed, and Load save says "saving not available yet". The Room graph says the game is
not running or has not booted.

The owner's log (read-only copy, lead only): `.scratch/owner-2026-12-10/farplane/Player.log` line 3735,
"ffx: the game thread ended: unported address 0x00638f50 …".

## What is known

- `YnMapChain_clearBit0_0091a200` / `setBit0_0091a220` (Atel natives 0x802d / 0x802c) are ported
  (`ffx_prender::m5m_b::chain_bit0`). Each clears or sets bit 0 of the map chain object, then calls
  `0x00638f50` / `0x00638f80`.
- Those two addresses are thunks, `mov ecx, [g_PhyreScene]; jmp <method>`, to
  `PhyreScene_resetMapObjects_0065f0e0` and `PhyreScene_linkMapObjects_0066f380`. Both methods are ported
  (`ffx_hook::ported::m5_render`). The thunks themselves were never registered, so the host stops on the first
  call. See ffx-rust `crates/ffx-prender/src/m5m_b.rs:95` and `glue.rs` `on_global` for the pattern.
- The game thread ending leaves FFXU's UI half alive: views that need a running game refuse quietly or get stuck.

## Do

1. **The thunks.** Register `0x00638f50` and `0x00638f80` in FFXU's native table: a `Link::Rust` in
   `native/ffx-unity-core` that calls the ported method thiscall with `ecx = [g_PhyreScene]`, and 0 when the scene
   is 0. See the `register(table)` modules, e.g. `movie_eof.rs`. Don't edit ffx-rust: it is read-only. If the fix
   belongs upstream, write it up in `docs/upstream/`.
2. **Fix the class.** Find every other address a ported function calls (`cdecl`/`thiscall`/`on_global` targets
   in ffx-prender and the other crates) that has no table entry, the same way these two were missed. Add a native
   test that walks those call targets against the built table and lists the missing ones. Register every thunk of
   the same `mov ecx,[global]; jmp` shape. List any other missing ones in REPORT.md with their callers and
   where in the game they're reached.
   - A fork kept working on ffx-rust: https://github.com/finalpantasy/ffx-rust. You may clone it read-only into
     `.scratch/` to see whether it already ports these addresses and how. Check its licence before you borrow
     anything: Apache/MIT only, never GPL/LGPL. Never put game data into it or anywhere else.
3. **Reproduce and prove it.** Get to the Farplane entrance with a developer save: a save near Guadosalam (`guad`
   maps) and a walk, or the Room graph / `--warp` to map 257 entrance 0 with story 1132 if a jump gives the same
   event. The event must play through to control with 0 "the game thread ended" lines. Run it in both looks, and
   check that the native 0x802c (set) side runs too (leaving the Farplane).
4. **Recover when the game thread stops (any cause).**
   - Show one clear screen: "The game stopped: <reason>", with Load a save, Return to title, Copy report and Quit.
     It works with keyboard, mouse and pad, in both looks.
   - Esc/pause must never get stuck. Load save must work from that screen, or say exactly why it can't.
   - Save must be refused with a plain message, not the raw stack.
   - Insert, F10, the Room graph and the other game-backed views either work against the stopped state or say
     "the game stopped" (not "has not booted").
   - Add a dev flag or test hook that stops the game thread on purpose (e.g. `--stop-game-at=SECONDS`), plus a
     self-test that walks this screen: load a save, return to title, and Esc twice.
5. Tests: native tests for the thunks (a fake scene, a null scene) and for the missing-target census; EditMode
   tests for the stopped-game screen states.

## Checks

- `tools/native.sh clippy`, `tools/native.sh build`, `tools/native.sh install-unity`, `tools/native.sh test`.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "<your filter>|PauseView|SaveLoad|RoomGraph"`.
- The Farplane run on x-left or x-boss (both looks), and the stop self-test.
- `tools/xleft.sh sweep 7 15 27` stays exact.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/farplane-stop`).
    `--exclusive` runs at most 300 s.
  - Developer saves only (`--devsave=N`). Never use an owner save, never open `~/.config/unity3d/` and never read
    the owner's log. Never touch windows on this machine's desktop.
  - While ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git. The game folder, `upstream/` and ffx-rust are
  read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. `tools/unity.sh`
  takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background, wait on their exact PID, and keep working.

## When done

1. Write `.scratch/farplane-stop/REPORT.md`:
   - line 1: `ready <sha>` (or `blocked <sha>`);
   - then each change (file:line), the census of missing call targets (before and after), the Farplane run
     (both looks), the stopped-game screen with its self-test, the checks with numbers, and the owner-check text.
2. Commit it last with `git add -f`.
3. Clean your run folders on both boxes: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
4. Stop.
