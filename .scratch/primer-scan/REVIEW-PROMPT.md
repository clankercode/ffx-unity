# Review and fix B365 primer-scan (Opus, high)

You own the independent review of lane B365 in `/data/projects/ffx-unity-wt/primer-scan` (branch `lane/primer-scan`).
The implementer (glm-5.4) reported `ready d378bfdfe`; its report is `.scratch/primer-scan/REPORT.md`; the brief is
`docs/lanes/briefs/B365-primer-scan.md` (owner: scan every save for Al Bhed primers, show have/missing, a cheat-gated
"learn all"). The diff is `git diff ffxu-dev...HEAD` (about 3,100 lines): a native cheat write and reader
(`native/ffx-unity-core/src/cheats.rs`, `abi/cheats.rs`, `ffx_unity_cheats.h`), `Runtime/Saves/PrimerScan.cs`, mod API 18
(`ModHost.Api18.cs`, `ModRuntime.cs`, `ModWindows.cs`), the bundled `primer-helper` Lua mod (off by default,
`cheats = true`), a `PrimerHelperSelfTest`, and EditMode tests.

## Do

1. First merge `ffxu-dev` into the lane if it is behind, and commit the merge. Expect a conflict in
   `docs/lanes/OWNER-CHECKS.md`: keep both 331 (B366) and the lane's 332, in that order, before `## Done`.
2. The field: the lane says the 26 primer bits are the u32 at save `+0x3d50` = `g_SaveData + 0x3d10` (bit n = Primer
   n+1), set by the game's `TkMsImportantSet(0xa004 + bit)`. Check this read-only (`upstream/ffx-rust`, ff33 notes,
   `/data/projects/ffx-*`). A wrong field, or bits above 25 touched, is a blocker.
3. Native safety (this matters: B363 just fixed memory corruption from tests poking statics):
   - the write sets only those 26 bits of that one word, the same way the pickup does, nothing else;
   - it refuses with no game loaded, outside field/menu, and when cheat mods are off, with a clear reason;
   - every read is bounds-checked; the save-file reader never writes; ABI sizes are asserted on both sides.
4. The scan: every slot FFXU can see (beyond 199, plus quick/auto saves), only the needed bytes, off the main thread,
   no main-thread stall, no allocation per frame once shown; corrupt or short files are skipped, not thrown. Say
   whether skipping `.bak` saves is right.
5. Mod API 18 and the Lua mod: the cheat gate can't be bypassed from Lua (a non-cheat mod calling the grant is
   refused); the read-only scan is fine for any mod; budgets and caps as in B62; callbacks run on the main thread;
   no per-frame strings in the window. Lua first was the brief's ask: say if anything here belongs in Lua.
6. Fix the class: other `ffxu.cheats` writes and their no-game refusals: say what you checked.
7. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Modding|Cheat|Primer|AlBhed|SaveLoad"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/primer-scan-review`, developer saves only (never an owner save):
  the Primer Helper on, scan, grant from saves, grant all, quick-save and reload; and with cheat mods off.
  Look at the pictures yourself (the implementer could not view images).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/primer-scan-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/primer-scan/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line
2 `reviewed head <sha>`, then findings, fixes with commits, checks, follow-ups and the owner-check line. Commit it last
(`git add -f` for REVIEW.md only, then commit it), then stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working; don't end your turn while they run.
- Players only through `tools/xleft.sh`; developer saves only; never `~/.config/unity3d/`; nothing derived from the
  game in git (no pictures, no game text); clean the boxes after (`--host x-left clean --all`,
  `--host x-boss clean --all`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
