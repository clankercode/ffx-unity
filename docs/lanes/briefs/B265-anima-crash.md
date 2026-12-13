# B265 anima-crash: the game stops during Anima's overdrive (urgent)

Owner report, build 150 (9554d6b2), map 80 `mcyt06` (Seymour, Macalania Temple), battle, event mc/mcyt0600, during
Anima's overdrive. Read-only copy of the report and screenshots: `/data/projects/ffx-unity/.scratch/owner-2026-12-13c/`
(`anima-crash.txt`, `crash-screen-16x9.png`).

    The game stopped: unported address 0x030003fc (MSVCR110.dll!_CIcos, an import) called from
    op_rot_point_007ea9d0 (0x007ea9d0) <- op_circle_cross_007e6e50 <- op_segment_circle_cross_007e8fd0
    <- opus_camera_limit (0x00817590) <- opu_camera (0x008157a0) <- opu_main_host (0x0080cc00)
    <- magic_0154.dll+0x1110 <- MsEffectProcess (0x00787e00) <- Sg_MainLoop ...

## What is known

- `op_rot_point_007ea9d0` and `opus_camera_limit` are ported upstream (`upstream/ffx-rust/crates/ffx-hook/src/ported/
  vfx.rs` ~2044 and ~6017). The port calls cosine through `crt_trig` → `super::import_slot(0x00b0c3b4)` →
  `ffx_bridge::route::x87`, which looks the target up in the executor's `x87_imports` (`ffx-host/src/exec.rs`
  `call_x87`, ~3631; registered from `crt_math::intrinsic` ~855). The host has a bit-exact `_CIcos`.
- Yet the stop is at the slot's stub `0x030003fc`, so on this path the cosine was not found in `x87_imports` (or
  `op_segment_circle_cross` / `op_circle_cross` ran emulated and reached the import stub directly). Find out which.

## Do

1. Reproduce on a developer save without owner saves: Seymour's battle in mcyt06 (find its battle field/group
   for `--battle=F,G,N`, or a devsave/room warp that reaches it), letting Anima's overdrive play. If a live run
   is not reachable, build a native test that calls the same chain (opus_camera_limit with a host whose path
   reaches op_rot_point) and shows the stop. Also check that HEAD still stops (several native lanes landed since
   build 150).
2. Fix the cause for the whole class, not this one call: every ported function that reaches a CRT x87 intrinsic
   through an import slot or a stub address must resolve to the host's Rust intrinsic. Census the other
   `crt_trig`/`crt_tan`/`import_slot` callers and any stub address (0x0300xxxx) a slot can hold.
   - upstream/ffx-rust is read-only. If the fix belongs upstream, carry it as an FFXU patch the way the existing
     carried patches are carried (see `native/README.md` and `docs/upstream/`), and write it up in
     `docs/upstream/` for the owner to send. Prefer a fix in FFXU's own host glue if that is enough.
3. A native test that fails without the fix (the stub-address route) and passes with it.
4. Live check: the battle plays through Anima's overdrive with no stop, both looks, ×1 and ×2. Pictures of the
   overdrive (developer saves only).

## Checks

- `tools/native.sh test` + clippy; `tools/unity.sh check`; EditMode only for C# you touch.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/anima-crash tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/anima-crash/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; then the cause (which lookup missed and
why), the fix, the census of other callers, the test (failing without the fix), the live runs with pictures, the
sweep.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "test only what you touched") and
  `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
  `upstream/`, ffx-rust and the game folder are read-only. No GPL/LGPL code.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/anima-crash`. Developer
  saves only (never `~/.config/unity3d/` or `.scratch/owner-*` saves; the report text and pictures there may be
  read). `--exclusive` ≤300 s, windowed. Never touch windows on this machine's desktop. Make sure the player is
  built from your head (`xleft.sh sync`). Clean both boxes after.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID (`tail --pid=PID -f /dev/null`) and keep working.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/anima-crash/`.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
