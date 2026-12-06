# Lane B119 `movie-fsr3`: a live FSR 3 frame-generation trial for the movies (30 → 60 fps in the player)

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- B89's brief `docs/lanes/briefs/B89-movie-60fps.md` and its report on branch `lane/movie-60fps`
  (`git show lane/movie-60fps:.scratch/movie-60fps/REPORT.md`), its script `tools/movie-60fps-trial.py` on that
  branch (the four excerpts and their times), and its gallery `~/served-html/ffxu/movie-60fps/` (the RIFE,
  minterpolate and doubled clips you will compare against);
- `unity/FFXUnity/Assets/FFXU/Runtime/Media/MovieView.cs` and `Media/README.md` (how a movie is decoded by
  `VideoPlayer`, kept in step with its heard sound, B18) and `Runtime/Look/Upscale/MovieUpscaler.cs` (FSR 1 on
  movies, B45/B55);
- the choice-gallery skill (`~/.llm-general/skills/choice-gallery/SKILL.md`).

Write in English. One commit per step (or more). This is a trial behind an option that is Off by default.

## The owner's decision (2026-12-07 01:05)

B89 showed RIFE interpolation offline, and the owner picked RIFE's look for all four excerpts, but asked: "this is
neat but it seems slow and I'm worried about performance. How does it go on x-boss with the integrated GPU here?"
(RIFE there took 68 ms per new 720p frame, against 33 ms needed live.) Offered (a) an offline RIFE cache, (b) a live
FSR 3 trial, or (c) both, the owner picked:

> "60 fps videos: (b) a live FSR 3 trial"

So the questions this lane answers: can AMD FSR 3's frame generation make the movies 60 fps **live** in the player,
what does it cost on x-left (RX 5700 XT) **and on x-boss's integrated GPU (Radeon 8060S)**, and how does it look next
to B89's RIFE clips.

## What to do

1. **Spike first (keep it short, about an hour).** AMD FidelityFX SDK (FSR 3.x, MIT licence) splits frame generation
   into an optical-flow pass and a frame-interpolation pass, written in HLSL with DX12 and Vulkan back ends. A movie
   has no motion vectors or depth, so its flow must come from the pictures alone. Find which way works in Unity 6.3
   URP on Linux/Vulkan and write it down with reasons:
   - (A) port FSR 3's optical-flow and frame-interpolation compute shaders to Unity compute shaders and feed them
     the movie's 1280×720 frames (zero game motion vectors, flat depth), or
   - (B) a native plug-in using the SDK's Vulkan back end through Unity's Vulkan interface.
   Prefer (A) if it works: it runs wherever compute shaders run. If FSR 3's interpolation can't give a usable
   picture without game vectors, say so with a picture, and fall back to FSR 3's optical flow plus a simple
   flow-warped blend; name what you shipped exactly.
   Keep every MIT notice in the files you port and add an entry to `THIRD-PARTY-NOTICES.md`. No GPL or LGPL code.
2. **In the player:** Settings › Graphics › Movies › "60 fps movies (experimental)", default Off, Remastered only
   (Classic plays the game's 30 fps exactly). Interpolate the 720p source frames **before** the FSR 1 upscale, so
   the cost doesn't grow with the window. Show each new frame at the midpoint between its two source frames.
   - Sound: interpolation holds the picture one source frame (33.4 ms) behind. Keep the picture in step with the
     heard sound by B18's rules (lips within B18 slice 3's −21/+19 ms on x-left exclusive); measure it.
   - Cuts: no cross-blend at a cut (B89's unguarded RIFE flashed one blended frame): detect the cut and repeat the
     frame instead.
   - Game speed above ×1, pause, Esc hold, Skip FMV, minimize and focus loss, a resize, and the first and last
     frame of a movie all keep working; above ×1 (or whenever a frame can't be made in time) fall back to the plain
     30 fps picture rather than stutter.
   - Leaks: render textures and buffers released when a movie ends, on F7, on a room change and on quit mid-movie.
   - A dev flag `--movie-fg=off|fsr3` overrides the row for tests, and `--movie-clip=DIR` keeps every shown frame
     at 60 fps (JPEGs plus a CSV of shown time, source frame and whether it was generated).
3. **Cost (the owner's main worry).** For each of B89's four excerpts, played in the player at 1920×1080 with the
   row Off and On: GPU time of the interpolation passes per generated frame, main-thread work and render thread
   (mean, p95, p99), and frame pacing (every shown interval; count repeated or dropped frames). On **x-left**
   (`--exclusive`, ≤300 s a run) **and on x-boss** (hidden; the 8060S). Report both side by side with RIFE's
   numbers from B89 (x-left 18-26 ms per frame, x-boss 68 ms). Say plainly whether it fits live on each box.
4. **The gallery:** a choice-gallery at `~/served-html/ffxu/movie-fsr3/`, captured from the player on x-left with
   `--movie-clip` (never copy the movies or their frames off this machine and x-left; never commit them). For each
   excerpt: FSR 3 live, B89's RIFE clip, and plain 30 fps, side by side at 60 fps with sound in step, plus a
   midpoint still of each. Questions: per excerpt "which looks best?" (FSR 3 live, RIFE offline, 30 fps), then
   "Ship 60 fps movies how?" (live FSR 3 as an option, the offline RIFE cache, both, or neither), with the cost
   table for both boxes at the top. Start its server on a fixed port, in the background, logging to
   `~/served-html/ffxu/.movie-fsr3-server.log`, and leave it running.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode <your filter>` with tests for the cut rule, the midpoint
  timing, the fallback above ×1 and the settings row's old-file default (Off).
- Live, x-left windowed, Remastered: all four excerpts with the row On and Off; Classic plays unchanged.
- `tools/xleft.sh sweep 7 15 27` (nothing outside movies changes).

## When done

Write `.scratch/movie-fsr3/REPORT.md` in the worktree, first line `ready <sha>`: the spike's finding (A or B, and
why), what shipped, the cost table for both boxes, lip sync, artefacts, the gallery URL
(`http://xsm:10435/ffxu/movie-fsr3/index.html`) and its server port, and test totals. Commit only code, tests,
scripts and the report (`git add -f` the report last), never media. Then stop; the lead tells the owner.
