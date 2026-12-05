# Lane B55 `upscale-check`: prove each upscaler works, fix what doesn't, and a gallery that shows the difference

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An agy lane.

## Why

The owner looked at the upscalers gallery (lane B45, landed 996217b) and picked none of them, for all three
questions: "I'm not sure the shaders are properly applied for upscaling. I mostly cant see a difference. We aren't
applying it to the video after it's already been stretched or something like that are we? I would have expected more
difference between them." (Their answers: `~/served-html/ffxu/upscalers/answers-20261205-131341.json`.)

## What the lead found (verify it)

- The source is right: `MovieView.cs` line ~345 passes `_video.texture` (the decoded frame, 1280×720) to
  `MovieUpscaler.Present`, which scales it once to the display size. So it isn't upscaling an already-stretched picture.
- The movies are 1280×720: at 1080p that is only ×1.5, and the CG frames are soft and compressed.
- Measured on the gallery's own stills (edge energy, PIL `FIND_EDGES` mean; and mean |difference| from bilinear):
  - Besaid at 50% Render scale: bilinear 6.05, FSR 1 11.85, Anime4K M 9.89, **NIS 6.65**; native 100% is 15.76.
    At 75%: bilinear 9.43, FSR 1 16.63. So the game path works and FSR 1 clearly helps.
  - Luca movie 1080p: bilinear 6.00, Lanczos 6.76, FSR 1 9.16, NIS 8.17, Anime4K S/M 7.3; mean difference from
    bilinear: Lanczos 0.73, FSR 1 1.85, **NIS 4.28 (max 130)**, **Anime4K 0.97**.
- **NIS is suspect:** it changes pixels the most yet hardly sharpens (Besaid 50%: 6.65 against bilinear 6.05). That
  looks like a colour or gamma shift, a wrong coefficient table, or a scale/offset error, not sharpening.
- **Anime4K on movies is suspect:** a CNN ×2 then a resample to ×1.5 moving pixels by under 1/255 on average.
- **The gallery hides what difference there is:** its tiles are about 550-610 px wide, so a 1920×1080 still is shown
  about 3× smaller; the "2× detail crops" are 1280×720 and also shrunk to the tile.

## What to do

One commit for each code step. Evidence in `.scratch/upscale-check/`.

1. **Prove each upscaler is applied, against a reference.** On one paused movie frame (Luca, `--upscaler-shots`) and
   Besaid at 50%, save the source texture at its own size and each upscaler's output. Then:
   - Lanczos against a CPU Lanczos-2 (with the same anti-ringing clamp) of the same source: mean difference under
     2/255;
   - FSR 1 against AMD's reference behaviour (EASU edge-direction scaling, then RCAS at the setting's sharpness):
     edges sharper than bilinear, no colour shift (per-channel means within 1/255 of bilinear);
   - NIS: find why it shifts pixels without sharpening (colour space in and out, the coefficient textures and their
     upload, `kDetectRatio`/sharpness constants, the scale factors passed to `NVScaler`), and fix it. After the fix:
     per-channel means within 1/255 of bilinear and edges clearly sharper;
   - Anime4K: show that the CNN pass really runs (its ×2 intermediate has far more edge energy than a bilinear ×2),
     and that the final resample keeps it. If it is lost, fix the order (CNN ×2, then a sharp downscale, or stop
     at ×2 when the display is at least ×2).
   EditMode tests for anything you fix that can be tested without a GPU.
2. **A gallery that shows the difference** (the same page and server: `~/served-html/ffxu/upscalers/`, server
   port 42461, already running; you may write there). Keep its question ids. For each question:
   - pixel-exact crops of the same busy region (faces and hair, the stadium's text and edges, Besaid's rocks and
     Tidus): 280×158 source-display pixels each, enlarged 2× with nearest-neighbour to 560×316, so the page shows
     them at their real pixel size without shrinking;
   - the native 100% picture of the same crop beside the game ones, as the target;
   - one "difference from bilinear ×8" image per upscaler, so the change is visible at a glance;
   - the measured numbers (edge energy, mean difference, cost) in each option's text.
   Set `ready: true` with a status line that says what changed, and that the old answers were "none, can't see a
   difference". The lead tells the owner.
3. **Default.** If, after the fixes, the movies still show no visible gain at 1080p, say so plainly in the report
   and recommend whether movies should keep FSR 1 by default or go back to Off (no cost) with the upscalers kept for
   the game below 100%. Don't change the default yourself; the owner picks.

## Checks

- `--selftest-upscalers` (docs/dev-tools.md) still passes on Vulkan.
- The 3-save sweep (7, 15, 27) stays exact.
- Gates: `tools/unity.sh check` and `tools/unity.sh test` (EditMode, 0 failed). No cost rounds: re-measure cost only
  for an upscaler whose shader you changed, once, on x-left with `--exclusive`.

## Files you own

`Runtime/Look/Upscale/` (shaders, `MovieUpscaler.cs`, `GameUpscalePass.cs`, `UpscalerSelfTest.cs`), its tests, and
the gallery files under `~/served-html/ffxu/upscalers/` (not the server script). Nothing else.
Other lanes now: shadows (R7, `OptionsPanel.ApplyGraphics` merge), underwater (R8), controls-extra (B54,
`GameInput`, `OptionsPanel` Controls page), battle-cameras (B52), sensor and tutorial-text (under review), name-limit
(B53), the Kiro sphere-grid job.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Write `.scratch/upscale-check/REPORT.md` in the worktree: per upscaler, the reference check and its numbers, what was
wrong and the fix (commits), the gallery's new contents, the recommendation for the movie default, and the checks
with their numbers. Commit on `lane/upscale-check`.
