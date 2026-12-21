# B588 showcase-clips: 1440p60 clips of FFXU's features for an announcement video

Owner request 2026-12-21 ~20:2x: "a collection of clips and things of various features, at least 1440p, so I can put
together a little announcement video". The owner edits the video; this lane supplies the raw material: clean,
well-framed clips and stills, each one showing one feature, at 2560×1440 or more, 60 fps.

## What is known

- Clips today: `UI/Battle/Overdrive/FrameClip.cs` (lane B28, B455 end-of-frame rule) writes each frame as JPEG
  quality 88 plus `frames.csv`, encoded later with `ffmpeg -framerate 60`. `Look/FrameGen/MovieClipRecorder.cs` does
  the same for movies. 35 files use FrameClip; self-tests pass `--clip`. Quality 88 shows blocking in dark gradients
  and on fine grass: too low for a master.
- Size: `tools/xleft.sh run --headless --size 2560x1440` grows KWin's virtual display to fit (docs/dev-tools.md
  ~line 281). Windowed x-left runs are capped at 1861×1024, so use headless runs. Headless runs are muted unless
  `--audio`.
- Feature tours already exist as self-tests and galleries. Use them for scene choice and setup, not as final
  footage: `~/served-html/ffxu/galleries.html` (fx, water, flora, macalania, pyreflies, underwater, airship map,
  boss bars...), and the README "New since" lists in `/data/progress/ffxu/*/README.md`.
- Developer saves (`--devsave=N`), `--warp`/room warp, `--battle=`, the debug launcher, the free camera (B497/B520,
  battle free cam B528) and the F7 look switch (B67/B75) are the tools to reach and frame scenes.

## Do

1. **Shot list first.** Write `.scratch/showcase-clips/SHOTS.md` with about 25-35 shots. Each shot gets the feature,
   the scene (room/save/battle), the camera, the length (6-20 s), and what makes it read in two seconds. Cover at
   least these:
   - the Remastered look against Classic, as a live F7 switch mid-shot and as matched A/B pairs;
   - water and reflections, flora/grass/wind, fire, pyreflies and sendings, underwater, shadows/SSAO;
   - HD models and cloth (hair, skirts, the wedding train once B585 lands), ragdolls;
   - 60 fps smooth motion at ×1/×2/×4 game speed, 60 fps movies (FSR 3), ultrawide 21:9 (a few shots at 3440×1440);
   - the cameras: third-person, first-person, free camera;
   - battle: boss bars, CTB, 3D drops, the battle menus by mouse;
   - menus: the Esc menu, sphere grid by mouse, the airship map, the map and minimap with fog;
   - the modding and tools side: Lua mods, the save editor, the enemy editor, the 3D room graph, helpers.

   Prefer moments that look good with no explanation. Add hero shots too: wide vistas, slow camera moves, a big
   summon, a boss kill.
2. **A showcase capture mode** (dev tooling, kept in the repo): a `--showcase-clip=DIR` path, or an option on
   FrameClip, that writes lossless PNG or JPEG ≥ 97 at the run's full size, and also the game's audio. Unity's
   `AudioRenderer` can record the mixer output offline; it writes a WAV matched to the frame count. It also needs a
   way to hold the HUD off (FPS counter, dev overlays, toasts), and a scripted camera (a short path or orbit) where a
   shot needs one. Keep it cheap and never on in a player's normal launch. Tests fail first where they can: frame
   count = seconds × 60, WAV length matches, the overlay is off.
3. **Capture every shot** on x-left at 2560×1440 (headless, `--size 2560x1440`), 60 fps. Hold the frame rate steady:
   if a scene can't make 60 live, record at a fixed timestep (each game frame captured, wall time ignored) so the
   clip still plays at 60. Encode each master as an H.264/HEVC mp4 at CRF ≤ 14 (or ProRes 422 HQ `.mov`), audio
   AAC 256k or PCM, plus a poster still (PNG).
4. **Where things go:** masters in `/data/progress/ffxu/showcase/<NN>-<slug>/` (mp4/mov + poster + a one-line
   `NOTES.txt`: the feature, the scene, the look, the speed). Game footage never goes in git or the public repo.
   Previews (CRF 23, about 20 MB or less each) go in a served gallery at `~/served-html/ffxu/showcase/`, built from a
   manifest with the `video` block (served-gallery skill). Group it by feature, with each caption naming the master's
   path. Add the gallery to `~/served-html/ffxu/galleries.html`. /home has about 14 GB free and /data about 56 GB, so
   keep the previews small and the masters on /data.
5. Fill it in as you go: publish the gallery after the first 5 shots, then add to it.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "FrameClip|<your new test classes>"` (check the filter with
  `tools/check-test-filter.py`).
- Every master: `ffprobe` shows ≥ 2560×1440, 60 fps, the expected length, and an audio stream where the shot has
  sound. List any shot that has none and say why.
- Look at a few frames of each master yourself (extract into your own `.scratch`). They must have no HUD/debug
  overlay, no black frames and no dropped-frame stutter. Check `frames.csv`: each frame's update and time are steady.
- Run players with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/showcase-clips` on x-left, developer saves only. The GPU
  lock is shared: long captures may take `--exclusive`, at most 300 s per run.

## Not this lane

- Editing the announcement video itself, or music and titles: the owner does that.
- Fixing bugs a shot shows: note each one in REPORT.md (shot, frame, what is wrong) and pick another moment.
