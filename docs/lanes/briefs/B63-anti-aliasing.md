# Lane B63 `anti-aliasing`: anti-aliasing that works in Remastered

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An agy lane.

## Why

REQUIREMENTS.md: "Must modernize graphics and provide a polished visual experience." Today FFXU draws with no
anti-aliasing at all. Lane B7 hid its Anti-aliasing row because it did nothing (`Runtime/UI/README.md`, Graphics):
the classic camera sets `renderPostProcessing = false` and `allowMSAA = false` (`StateView3D.cs`, near line 122), and
URP's FXAA, SMAA and TAA all need the post path. `UserSettings.AntiAliasing` (0-3) is still saved and clamped, but
nothing reads it. BACKLOG, Remaster look: "Upscaling and anti-aliasing that work". The upscaling half is done (lane
B45, `Runtime/Look/Upscale/`, `GameUpscalePass` runs without the post path); this lane is the anti-aliasing half.

## What to build

1. **Find what works with the classic camera.** Three candidates, measured, not guessed:
   - **MSAA** (2× / 4×) on the camera's target. Cheapest in quality per ms for geometry edges. Check the camera's
     colour copy (`requiresColorOption = On`), the look passes that read `activeDepthTexture` (ground shadows,
     caustic glass, underwater, flora), and alpha-cut foliage (alpha to coverage, which `FloraBush.shader` already
     asks for when MSAA > 1).
   - **SMAA or FXAA as our own full-screen pass** on `LookPasses`, like `GameUpscalePass`: no need to turn on URP's
     post path (which would also apply the pipeline's default volume and change the Classic picture). SMAA's
     reference shaders are MIT (check the exact files and licence first; no GPL/LGPL). FXAA 3.11 is public domain
     in NVIDIA's release (check).
   - **URP's own post-path AA** (turning `renderPostProcessing` on for Remastered only): only if the default volume
     can be neutralised exactly. Say what it changes.
   Pick the default by pictures and cost; offer the others.
2. **Remastered only.** Classic stays the game's picture: no AA, unchanged pixels (the sweep proves it).
3. **The Settings row.** Settings › Graphics › "Anti-aliasing": Off / FXAA / SMAA / MSAA 2× / MSAA 4× (only those
   that work), shown in Remastered, hidden or greyed in Classic with a short reason. Command line
   `--aa=off|fxaa|smaa|msaa2|msaa4`. It takes effect at once, without a reload or a black frame.
4. **Text and UI stay sharp.** The UI Toolkit layers are drawn after the 3D picture; AA must not blur them or the
   movies.

## Checks

- Pictures (one hidden x-boss run per mode, 1920×1080): Besaid beach (developer save 7) with Tidus's hair and the
  palm fronds, the village (save 10) roofs, and a battle (save 7, `--battle=8,0,4`). A crop at 4× of the same edge
  for each mode, side by side. Put them in `.scratch/anti-aliasing/`.
- Cost on x-left with `--exclusive` (≤300 s), 1920×1080: GPU, main-thread work minus waits and the render thread
  (mean and p95) for each mode against Off, plus the GPU-others line. Frame time is work, not the gap.
- The 3-save sweep (7, 15, 27) exact (Classic untouched).
- `tools/unity.sh check`, `tools/unity.sh test` (EditMode, 0 failed; tests for the setting's parse, clamp and the
  Classic rule), `python3 -I tools/check-privacy.py`.

## Files you own

- New: `Runtime/Look/AntiAliasing/` (the pass, its shaders under `Resources/`, its README), its tests and a
  self-test `--selftest-aa`.
- `StateView3D.cs`: only the camera's MSAA switch, if MSAA is used.
- `UserSettings.cs`: the existing `AntiAliasing` field and its command-line override.
- `OptionsPanel.cs`: one row on the Graphics page, near Upscalers.
- `Runtime/UI/README.md`: the Graphics paragraph.

Other lanes now: background-power (Opus; a Display row in `OptionsPanel`, `UserSettings`), battle-cameras (Opus; a
Battle row), debug-launcher (Opus; `FfxuKeys.cs`, `Runtime/Debug/`), lua-mods (Opus; a new Mods page), intro-fire
(agy), the flora review (agy; `Runtime/Look/Flora/`, `Runtime/Look/Foliage/`). Keep your `OptionsPanel` and
`UserSettings` edits to your row and field.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Write `.scratch/anti-aliasing/REPORT.md` in the worktree: what each mode does with the classic camera, the default
and why, the pictures' paths, the cost table, the checks with their numbers, and anything left. Commit on
`lane/anti-aliasing`.
