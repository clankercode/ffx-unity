# Lane B5 `dev-tools`: the developer overlay, frame statistics, bench and sweep

Read, in order: `docs/lanes/RULES.md` (follow it throughout; note rule 8 on GPU benchmarks),
`docs/superpowers/specs/2026-12-03-ffx-unity-design.md` (sections 2a, 10.1, 12, 14),
`docs/porting-godot-to-unity.md`, `docs/superpowers/plans/2026-12-03-phase-b-unity-runtime.md` (B5),
`docs/reference-oracle.md`, and `unity/FFXUnity/Assets/FFXU/Interop/README.md`. Write in English.

## Goal

The tools every later lane uses to see, measure and check the game: a developer overlay, the F9 frame-time view,
a benchmark mode that runs on the real GPU, the developer-save sweep with picture comparison against the reference
oracle, and the first numbers against the owner's targets (160 fps on the development machine with the game's
current graphics; design 2a).

## Scope

- **F9 frame view** (F1-F4 are the game's boosters; design section 10): replace the scaffold's placeholder `FpsOverlay` (you own it now) with a view over B2's
  `FFXU.Runtime.FrameStats`: fps, mean, p50, p99, worst over the window, a graph of the last 240 frame times with
  lines at 6.25 ms (160 fps) and 10 ms (100 fps). UI Toolkit; no allocations per frame.
- **Developer overlay** (F12; design 10.1), from gd-ffx's `DebugView.cs` as the reference: the game's state (map,
  entrance, story progress, battle, control), actors, a snapshot inspector, the requests (developer saves, battles by
  formation, speed), time controls (pause, step one update, speed). Absorb B1's F10 `StateOverlay` into it (you own it
  now; F10 is the options (B4's), so the compact view moves into F12's overlay as its collapsed mode).
- **Bench mode** `--bench=<scene>` (gd-ffx's `BenchTest.cs`): scenes `besaid` (devsave 7), `besaid-walk`, `luca`
  (devsave 22), `battle` (devsave 7, battle 3,0,0); a 4 s settle then a 10 s window; uncapped (`vSyncCount=0`,
  `targetFrameRate=-1`); writes JSON (fps, mean, p50, p99, max, frames over 6.25/10/16.7 ms, GC collections, main
  thread ms, draw calls if available, GPU name). `tools/bench.sh` runs the scenes on the **real GPU** through the
  isolation skill (RULES.md rule 8; the skill's folder is given below) and prints a table with the GPU name; it refuses
  to report llvmpipe numbers as results.
- **The sweep** `tools/sweep.sh [all|N...]`: for each developer save, the player with `--devsave=N --shot=... 
  --hold-shot --hold-update=<the reference's update> --hide-actors` and `tools/compare-refs.py` (B2's; use it, don't
  edit it) against `.scratch/refs/gd-ffx/classic/devsave-N-map.png` (hold updates in its `manifest.json`); a report
  (`.scratch/sweep/report.md` and JSON: per save the map, PASS/FAIL of the self-check, the mean difference, the diff
  image path). Runs under Xvfb (pictures are not timings) under `timeout` per save.
- **`SaveTest`** (`--selftest-saves`, gd-ffx's `SaveTest.cs`): save and load in the sandboxed documents folder.

## The real-GPU benchmark

The isolation skill's folder is given in your spawn prompt (never write it into a tracked file: `tools/bench.sh`
takes it from `FFXU_GUI_ISOLATION`). Try `scripts/isolated-run --wayland`
first and check the player's log names the GPU ("RADV" / "AMD") and not llvmpipe; if it does not reach the GPU, use
`scripts/kwin-desktops launch-on Agent --class '^FFXUnity'`. One benchmark at a time; kill your player by PID.

## Gate

- HEAD `check`/`test` green; EditMode tests for the stats and report code.
- `tools/sweep.sh all` runs over all 110 saves and writes the report (quote its summary: how many PASS, the mean
  difference's median and worst).
- `tools/bench.sh besaid` on the real GPU at 1920x1080: report fps mean, p99 and the GPU name. This is the first
  measurement against the 160 fps target; report it as it is (do not tune the renderer in this lane; name the top
  costs you see in the profiler or frame stats).
- Privacy clean.

Commit on `ffxu-dev`, path-scoped, `lane(dev-tools): ...`. Report at most 400 words.
