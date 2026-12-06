# Lane B89 `movie-60fps`: a trial of the movies interpolated to 60 fps, for the owner to compare

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- `Runtime/Movies/` or wherever `MovieView` and `MovieUpscaler` live (how a movie is found, decoded, upscaled with
  FSR 1, and timed against its sound; lanes B18 and B45), and where the movie cache lives
  (`~/.config/unity3d/ffx-unity/FFX Unity/classic/movies/`, VP8 1280×720 at 30000/1001 fps);
- the choice-gallery skill (`~/.llm-general/skills/choice-gallery/SKILL.md`) and the earlier upscalers gallery at
  `~/served-html/ffxu/upscalers/` (its layout and wording).

Write in English. This is a trial: the output is clips and a gallery the owner judges, not a shipped feature.

## The question (owner, 2026-12-06)

> "for the movies, we use FSR 1 for upscaling, but if these are 30fps videos, can we do interpolation to get them up
> to 60fps?" ... "Yes, let's be sure to get clips so you can show me a /served-gallery or /choice-gallery"

All the movies (the cached ones and the owner's AV1 set) are 30000/1001 fps; no 60 fps source exists. The trial
interpolates them offline to 60 fps and shows 30 and 60 side by side.

## Steps

1. **Pick 4 short excerpts (8-12 s each)** that test interpolation: fast camera motion, a character moving across
   the frame, a cut between shots, and fine detail or particles (pyreflies, water, sparks). Use the cached movies
   only; never copy them out of this machine and x-left, and never commit them or any frame of them.
2. **Interpolate each excerpt to 60 fps** with two or three methods, all offline:
   - RIFE (MIT licence; the ncnn/Vulkan build runs on x-left's GPU, or on this machine's CPU if it must). Write
     down the model version.
   - ffmpeg `minterpolate` (motion-compensated) as the cheap baseline.
   - plain frame doubling (the 30 fps picture at 60 Hz) as the reference.
   Check every licence: no GPL or LGPL code goes in the repository (ffmpeg as a tool you run is fine; don't link
   it). Report the time each method takes per minute of movie, and its artefacts (warping at cuts, smeared hands,
   UI text).
3. **The clips:** for each excerpt, a side-by-side clip (30 left, 60 right, labelled) and each version alone, H.264
   or VP9 at 60 fps, small enough to stream from served-html. Keep the sound in step.
4. **The gallery:** a choice-gallery at `~/served-html/ffxu/movie-60fps/` with one question per excerpt ("which
   looks best?": frame doubling, minterpolate, RIFE, or none), a general notes box, and a short summary at the top
   (what was done, the cost per minute, and how it could ship: interpolated files decoded at 60 fps, or frames
   made live in the player; a rough cost for each). Start its server as the skill says, on a fixed port, run in
   the background with its log at `~/served-html/ffxu/.movie-60fps-server.log`, and leave it running.
5. **No player code change is needed for the trial.** If it's simple, add a dev-only way to play an interpolated
   file in the player (e.g. a `--movie-file=` override) and say if 60 fps movies play in step with their sound;
   otherwise leave it for after the owner's pick.

## When done

Write `.scratch/movie-60fps/REPORT.md` in the worktree, first line `ready <sha>`: the excerpts, the methods and
versions, time per minute, the gallery URL (`http://xsm:10435/ffxu/movie-60fps/index.html`) and its server port,
what you would ship and its cost. Commit only scripts and the report (`git add -f` the report last), never media.
Then stop; the lead tells the owner.
