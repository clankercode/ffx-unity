# Lane cactuar-autosave (B555-cactuar-autosave)

You are the implementer for B555-cactuar-autosave in the worktree /data/projects/ffx-unity-wt/cactuar-autosave (branch lane/cactuar-autosave). Read `docs/lanes/RULES.md`, then the brief `docs/lanes/briefs/B555-cactuar-autosave.md`, then do it.

This is design work with a high aesthetic bar (owner asked for xhigh work): original art only, look at your own frames often at real size and at 4x, and judge them as a picky artist would. The choice gallery is top priority and must compare: per-option flip/compare on the same background and size, option 0 = the current sprite (see the choice-gallery skill and ~/served-html/AGENTS.md; owner links use http://x-boss:10435/...). When the gallery is ready, SendMessage the lead ("ffx-unity") its URL and wait for the pick while you keep polishing the options; build the picked one. If no pick arrives within 45 min, build your best option behind the same API so it can be swapped, and say so in the REPORT.

Rules:
- Work only in this worktree. Never edit or commit in the main tree (`/data/projects/ffx-unity`). Never run
  `tools/wt.sh land`. Never push. Commit on `lane/cactuar-autosave`: git add, then `python3 -I tools/check-privacy.py`, then
  commit, with no attribution lines. One commit per step.
- Players run only through `tools/xleft.sh`, with your own run folder:
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cactuar-autosave tools/xleft.sh --host x-boss run --headless --fresh --timeout 120 --
  <args>` (hidden on this machine), or `--host x-left` (windowed GPU box: pictures and cost). Sync your player first
  (`tools/xleft.sh --host <box> sync`). Use `--mute`; the runs set `FFX_NO_STEAM=1`. Never run `FFXUnity.x86_64`
  directly, and never touch windows on this machine's desktop. `--exclusive` runs are at most 300 s each; the GPU
  lock is shared, so a queued run is slow, not stuck. While ffx-multiplayer holds x-boss, xleft.sh allows one FFXU
  player there at a time; use x-left then.
- Developer saves (`--devsave=N`) unless the brief names an owner save copy. Never open anything in
  `~/.config/unity3d/` (the owner's own data).
- `tools/unity.sh` takes one machine-wide Unity lock: never launch the Unity editor directly, and never close an
  open Unity editor. Build your player with `tools/unity.sh build linux64` in this worktree.
- Never use `pgrep -f` or `pkill -f`. Stop only your own processes, by exact PID.
- Before each commit, restore the `Assets/FFXU/Settings/*.asset` and `ProjectSettings/*.asset` files Unity re-saves,
  and `git checkout -- unity/FFXUnity/Packages/` (Unity runs add two Linux toolchain packages; never commit them).
- No GPL or LGPL code. Nothing of the game goes in the repository (no pictures, frames or files from it). `upstream/`,
  the game folder, and the ff33 and ffx-rust folders under `/data/projects/` are read-only.
- Frame time is work, not the gap: main-thread work minus waits, render thread and GPU, mean and p95/p99.
- Test only what you touched (RULES): `tools/unity.sh check` and `tools/unity.sh test EditMode <filter>`; the full
  EditMode suite once if you change shared code (`GameHost`, `StateView3D`, `Ui`, saves).
- Before that EditMode run, check the filter covers every test class you added or grew:
  `python3 -I tools/check-test-filter.py "<filter>" || { echo STEP FAIL; exit 1; }` (B492; lead's land batch refuses
  a lane whose filter misses one). Run it on a committed tree: mid-merge, the other side's test files count as
  yours.
- The EditMode test `ModdingTests.NativeCapsStopHugeAllocationsAndPatternDos` is a known timing flake under load;
  rerun once if only it fails.
- Fix the general problem, not the one case (RULES). Cost budgets are guides: a little over is fine, no long
  cost-cutting rounds.
- Never sit waiting while a run goes: poll its log yourself every 30-60 s (sleep, then tail) and carry on in the same
  turn. Don't end your turn while work remains.

This machine is short on memory: one Unity job of yours at a time, and check `free -g` first (wait while under 10 GB
available). Production builds are IL2CPP: keep code IL2CPP-safe.

Merge `ffxu-dev` before you say ready (`git merge ffxu-dev`). Clean your run folders on both boxes when done
(`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cactuar-autosave tools/xleft.sh --host x-left clean --all`, same with `--host x-boss`).

When done, write `.scratch/cactuar-autosave/REPORT.md` (see the brief's "When done"; first line `ready <sha>` or
`blocked <sha>`), commit it with `git add -f` as the last commit, and stop. Your final message: the REPORT's first
line and a five-line summary.
