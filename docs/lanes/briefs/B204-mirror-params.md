# B204 mirror-params: the water mirror pass reads the previous camera's shader globals

Found by B201 shoopuf-fps' review (2026-12-10). B201 moved the water mirror from a second camera to a RenderGraph
pass on `ClassicCamera` (`unity/FFXUnity/Assets/FFXU/Runtime/Look/Water/WaterRuntime.cs:574`, `MirrorPass` `:791`).
That pass runs before URP's camera setup, so `_ScaledScreenParams`, `_ProjectionParams`, `_Time` (and any other
per-camera global the mirror's shaders read) still hold the previous camera's values. Today it looks right only
because the cameras happen to agree; a render-scale change, a dynamic-resolution step, an upscaler, a different FOV
or a paused frame could show a wrong mirror. B201's review notes:
`/data/projects/ffx-unity/.scratch/landed/shoopuf-fps/REVIEW.md`.

## Do

1. **Prove it first:** find which globals the mirror's shaders and the shaders drawn into the mirror read
   (`_ScaledScreenParams`, `_ProjectionParams`, `_ZBufferParams`, `_ScreenParams`, `_Time`/`_SinTime`, camera
   matrices, `unity_OrthoParams`). Make a picture or test that fails today: e.g. render scale 50% + FSR1, or
   21:9 and 4:3, or paused vs running, in a mirror room (genk10 Shoopuf, devsave 7 `--water-warp=ptkl01` for
   Kilika Port; note devsave 71 loads bvyt04, not Kilika).
2. **Fix the class:** set the per-camera globals for the mirror pass the way URP does for a camera
   (`RenderingUtils`/`ScriptableRenderer.SetCameraMatrices`-style helpers or the RenderGraph equivalent), or move
   the pass to after camera setup, and restore them for the main camera afterwards. Every offscreen RenderGraph pass
   in FFXU that draws scene shaders must get the same treatment: check `OffscreenStage.cs` users too.
3. Fix `OffscreenStage.cs:8-17`'s doc comment (it still describes the old mirror camera) and the water docs'
   devsave note (B201 follow-ups 2 and 6).
4. **Nothing may cost more:** genk10 ×1.5 on x-left `--exclusive` before/after: main-thread work, render thread,
   GPU (mean + p95). B201 reached 4.00/5.50 ms main, 0.87 render, 2.98 GPU.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Water|FallingWater|Mirror|Offscreen"`.
- `--selftest-water` in 4 rooms; pictures at 16:9, 21:9, 4:3 and render scale 50% before/after (mean RGB
  difference; the failing case must change, the others must stay the same).
- `tools/xleft.sh sweep 7 15 27`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **The owner's reports** are read-only copies: read `report.md`, `snapshot.txt`, `screenshot.png`, `map.png` and
  `player-log-tail.txt`; never write into them. Their saves stay where they are: players use developer saves only.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/mirror-params`).
    Headless runs are already muted: don't pass `--mute`. `--exclusive` runs at most 300 s.
  - Developer saves only (`--devsave=N`; `--battle=...` and `--warp`/room tools reach most places). Never use an
    owner save and never open `~/.config/unity3d/`. Never touch windows on this machine's desktop.
  - While ffx-multiplayer holds x-boss, one FFXU player runs there at a time; use x-left then.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git; pictures stay in `.scratch/`. The game folder,
  `upstream/` and ffx-rust are read-only. No GPL/LGPL code.
- **The machine:** one Unity job at a time; check `free -g` first and wait while under 10 GB. Code must be
  IL2CPP-safe. `tools/unity.sh` takes one machine-wide lock: never launch or close the Unity editor directly.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step. If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
- **Long jobs:** never sit waiting. Run them in the background and keep working.

## When done

Write `.scratch/mirror-params/REPORT.md`:
- line 1: `ready <sha>`;
- then each cause and fix (file:line), the before/after pictures' paths in `.scratch/`, the checks with numbers,
  the cost (main-thread work, render thread, GPU: mean + p95) where it applies, and the owner-check text (what to try
  in the next build).

Commit it last with `git add -f`. Clean your run folders on both boxes
(`tools/xleft.sh --host x-left clean --all`, then `--host x-boss`), then stop.
