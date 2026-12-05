# Lane B45 `upscalers`: an Upscalers section in Settings › Graphics, for movies and the game

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, player runs
only through `tools/xleft.sh`, commit messages without attribution lines). "Configurable" is defined in `GLOSSARY.md`.

## Why

The owner, 2026-12-04: "I was using FSR for upscaling on the GPU live. Can we do that too?" Again on 2026-12-05:
"FSR upscaling for FMVs", and then: "We could add other upscalers too. Under settings > graphics, let's add an
upscalers section with upscaler choice, options, and a toggle to apply just to FMVs or to everything if render scale
< 100%." (`docs/lanes/BACKLOG.md`, "Movies upscaled live on the GPU" and "An Upscalers section".)

## What FFXU does now (read it first)

- **Movies:** `Runtime/Media/MovieView.cs` plays each movie with Unity's `VideoPlayer` in `VideoRenderMode.APIOnly`
  and shows `_video.texture` in a UI image (`_image.image`), stretched to the screen with the GPU's default
  (bilinear) filter. Find the movies' sizes first (most are 1280×720 or 640×480 WebM VP8 from the player's own game
  folder; the AV1 swap in the backlog isn't done). The upscale must work on what plays now.
- **The game:** Settings › Graphics › "Render scale" (`UI/OptionsPanel.cs` about line 138; applied at about line 705
  as `urp.renderScale`), 50-100%, shown as "stretched": URP's own upscale filter runs below 100%.
- **Settings:** `UserSettings.cs` (kept between runs) and `UI/OptionsPanel.cs` (rows by section). Command-line flags
  override one run (`GameSettings`).

## What to do

One commit each; stop after any step if the next turns out large, and say so in the report.

1. **Pick the upscalers.** Check each candidate's licence before copying a line (MIT/BSD/Apache are fine; no GPL or
   LGPL; record each in `THIRD-PARTY-NOTICES.md`):
   - Bilinear (what happens now) and a sharper fixed filter (Lanczos or bicubic);
   - AMD FSR 1 (EASU + RCAS, MIT), the owner's request;
   - NVIDIA Image Scaling (NIS, MIT);
   - Anime4K (MIT): may suit the CG movies' clean edges;
   - for the game below 100%: URP's own filters (its FSR 1 and STP) where they beat a pass of our own.
   Drop any that doesn't fit Unity 6 URP on Vulkan and D3D11, and say why.
2. **The pass for movies.** A GPU pass (compute or fragment) from the movie's texture to a screen-sized texture,
   once per new movie frame (not per drawn frame), drawn instead of the stretched one. Keep the movie's aspect and
   its fades and subtitles as now.
3. **The game below 100%.** With "Movies and the game", the chosen upscaler also scales the game's picture when
   Render scale is under 100% (URP's own filter where that is the same upscaler; otherwise the same pass at the end of
   the frame). UI stays at full size.
4. **Settings › Graphics › Upscalers** (a section):
   - "Upscaler": Off (bilinear) and each kept upscaler;
   - its options, shown only when they apply (sharpness for RCAS and NIS; strength or variant for Anime4K);
   - "Apply to": "Movies only" / "Movies and the game";
   - flags for one run (`--upscaler=`, `--upscaler-sharpness=`, `--upscale-game`);
   - a sensible default after step 5 (say which and why).
5. **Compare and measure.**
   - The same movie frames (a few CG movies: one with fine detail, one with faces) through each upscaler: stills and
     a 60 fps clip each, on x-left at 1920×1080 and 2560×1440. Make a choice gallery for the owner
     (`choice-gallery` skill in `~/.llm-general/skills/`, under `~/served-html/ffxu/upscalers/`); never serve the
     game's audio in it (mute the clips).
   - Besaid beach at Render scale 50% and 75% with each upscaler that applies to the game.
   - The cost per frame of each on x-left (`--exclusive`, at most 300 s), at 1080p and 1440p.

## Checks

- The 3-save sweep (7, 15, 27) stays exact at ×1 (with the defaults, the game's picture is unchanged at 100%).
- A self-check (`--selftest-upscalers`) that plays a movie with each upscaler and fails loudly if the picture is
  missing, black or the wrong size, and stops in about 5 s when stuck.
- Gates:
  - `tools/unity.sh check`;
  - `tools/unity.sh test` (EditMode, 0 failed; tests for the settings and any pure maths);
  - native tests and clippy if native changed (it shouldn't).

## Files you own

- New: `Runtime/Look/Upscale/` (the passes, shaders, the chooser), the self-check, the gallery.
- `Runtime/Media/MovieView.cs`: only the hand-off of the movie's texture to the pass and back to `_image`.
- `UI/OptionsPanel.cs` and `UserSettings.cs`: the Upscalers section and its settings only (other lanes add rows too;
  keep the change small).
- `THIRD-PARTY-NOTICES.md`.

Other lanes now: third-person-view (`Runtime/Cameras/`), resume-control (MovieView's close path and the load
path: coordinate with the lead if you both need `MovieView.cs`), always-1x (`Runtime/Effects/`), foliage
(`Runtime/Look/Foliage/`), the first-person-turn review, the ctb-portraits review, cloister-all, the Kiro sphere-grid
job. Don't edit their files.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Write `.scratch/upscalers/REPORT.md` in the worktree: the upscalers kept and dropped (with licences), the default
and why, the gallery URL, the costs, the checks with their numbers, and anything left. Commit on `lane/upscalers`.
