ready c74a92f24

# B582 cutscene-speed-hang

## Cause

Native `msg_skip.rs` had a voice-end hold, added in B294/B307/B380. Above ×1 it kept `SndGetStreamState` reading 1
("still playing") after the voice had ended. It stopped holding once the line had been up its ×1 time
(`voice_end_ticks / 30`, capped at 4 s) or Confirm was pressed. B24 had already made voices play sped up (WSOLA),
so at ×2/×3/×4 every voiced line sat on screen in silence for up to half (×2) or two thirds (×3) of its ×1 time,
up to 4 s. Scenes with many voiced lines took far longer than 1/speed of their ×1 time, and pressing Confirm
was the only way past each silent wait. That matches the owner's "stall, needs Confirm".

The 40 s "slow: update N has run" line is the upstream ffx-host watchdog (`exec.rs` `check_hang`). It fires
whenever FFXU pauses the game inside `FFXApplication_animate`, for example the bug-report HoldPause or
`Boundary::wait_at_frame`. 535 of the 549 owner reports carry it, so it comes from pausing to file the report.
It is not the cause, and this lane does not change it.

## Fix (the class: every voiced dialogue line)

Commit 45c2be2dc: the hold is removed at every speed. A voiced line now ends when its voice ends, after the same
game updates as at ×1. The voice plays at the game's speed, so at ×2 a line is up about half its ×1 time, and at
×1 nothing changes. The hook still records the voice's end, so `ffxu_message_voice_x1_ms` keeps working for the
self-tests. The fix is in the one place every voiced `{01}` line goes through (`SndGetStreamState` via the
msg_skip hook), not a per-scene patch.

Self-tests (90a5c54e3, ac3cf4dab):
- msg-pages `IsFastPage(..., speed)`: a voiced line is FAST only if it closes before (×1 voice time ÷ speed)
  minus 0.08 s jitter.
- cutscene-skip natural logs `voice-line` (how long each voiced line stayed up after its voice ended). Above ×1
  it fails if any line lingers over `--skip-voice-linger-max` (0.5 s). `--skip-natural-max` caps the scene time.
- `--skip-clip`/`--skip-wav` record the scene and the mix the game pulled, for before/after clips and a speech
  check. `GameAudio.BeginCapture` is only on under that flag, so there is no cost otherwise.

## Live results (x-left, windowed, `--exclusive`, devsave 6, Besaid arrival scene with 5 voiced lines)

Each run used `--selftest-cutscene-skip=natural --mute-pull --skip-voice-linger-max=99`, the limit lifted so the
old code would also finish. "Old" is this branch's player with only the old `msg_skip.rs` put back.

| run | scene | first→last voiced line | longest any line stayed up after its voice (per line) |
|---|---|---|---|
| new ×1 | 68.89 s | 21.50 s | 0.087 s (0.054 0.058 0.063 0.087 0.077) |
| new ×2 | 37.71 s | **10.76 s (= ×1 ÷ 2.00)** | 0.052 s (0.052 0.017 0.025 0.035 0.037) |
| new ×3 | 29.14 s | **7.25 s (= ×1 ÷ 2.97)** | 0.040 s (0.024 0.007 0.040 0.033 0.029) |
| old ×1 | 68.71 s | 21.48 s | 0.078 s |
| old ×2 | 39.46 s | 13.40 s (= ×1 ÷ 1.60) | **1.396 s** (0.479 0.323 0.636 1.396 1.120) |
| old ×3 | 32.25 s | 10.57 s (= ×1 ÷ 2.03) | **1.622 s** (0.602 0.447 0.860 1.622 1.534) |

- The voiced dialogue, which is the part this lane covers, now takes exactly 1/speed of its ×1 time. Each line
  closes 0.01-0.05 s after its voice ends. On the old code every line waited up to 1.6 s in silence after its
  voice. That silent wait was the owner's "stall, needs Confirm".
- The fix also passes the brief's "no stall over 1 s". After the room load, the longest time without a game update
  in the ×2 frame record is 0.137 s new and 0.150 s old (from `frames.csv` update/real-time columns).
- The whole scene is not 1/speed of ×1 (×2 is 37.7 s against 34.4 s), and two things outside this lane account
  for that. First, the room load (about 4.5 s, the same at every speed). Second, the scene ends with an in-scene
  video (`IWK_us.webm`). During it the game refuses catch-up ("the game refuses catch-up (a video without the
  movie's camera)"), so ticks are only folded, and x-left drew 5-25 fps there. Without the load, the part before
  the first voiced line scales ×1.98 at ×2 and ×3.07 at ×3. Old and new are the same in the video part (11-26 game
  updates a second in both ×2 clips), so this lane did not cause it and does not change it. I've left it as a
  follow-up for the lead: the video at speed is slow on this box.
- Old code with the normal 0.5 s limit fails at ×2 ("voiced line ... still up 0.51s after its voice ended at x2").
  So the self-test fails on the old code and passes on the new.

### Speech check (whisper, 16 kHz mono, before measuring)

The recordings are the mix the game pulled (`--skip-wav`), so they are real voices, not music:
- new ×1: "Blitzball." 38 s, ">> Hey, you okay?" 40-42 s, "Hey." 45 s
- new ×2: "Riku!" 14 s, "Blitzball!" 21 s, "Hey, you okay?" 22-24 s, "Hey!" 24 s
- new ×3, in 8 s chunks: "Hey, okay. Hey" in 16-24 s
- old ×2, in chunks: "Ricoh!" 8-16 s, "Blitzball!" 16-24 s, "Hey! Hey!" 24-32 s
- old ×3, in chunks: "What's wrong?" 8-16 s, "Hey, go again! Hey!" 16-24 s

Whisper looped on whole old-×2 and new-×3 files ("[ ]" and "[CAMERA SHUTTER]"), so I transcribed those again in
8 s chunks (`evidence/timing/chunks/transcripts.txt`). The voices are heard sped up and on time at every speed.
The side-by-side ×2 frame at 21.5 s has "Blitzball!" on screen in both. The old side is further behind.

## Checks (on the merged tree c74a92f24)

- Native: `tools/native.sh test linux msg_skip` gives 20 passed, 0 failed (`native-test2.log`). On the old
  `msg_skip.rs` 3 of them fail: `a_playing_voice_still_reads_as_playing_and_its_end_is_recorded`,
  `a_voiced_line_ends_when_its_voice_does_at_every_speed` and `an_ended_voice_reads_as_ended_on_every_later_poll`.
- Clippy: `tools/native.sh clippy` is clean, with 0 warnings (`clippy2.log`).
- `tools/unity.sh check`: "FFXU compile ok", exit 0 (`unity-check3.log`).
- `check-test-filter.py "MsgPages|CutsceneSkip|FrameClip|GameAudio|Audio|Voice|MsgSkip"` is ok. Filtered EditMode
  gives 184 passed, 0 failed, 0 skipped (`editmode2.log`).
- I did not run the full EditMode suite. `GameAudio.cs` is shared, but the change only adds a capture tap that is
  off unless `--skip-wav` is given. The audio and voice tests in the filter cover it.

## Decisions (made without asking, as the brief allows)

- The hold is removed at every speed, not shortened. Each voice already plays at the game's speed (B24 WSOLA), so
  any wait after the voice ends is silence the player has to sit through. Above ×1, the ×1 time the hold waited
  for is never the right length. At ×1 the hold never applied.
- The "before" runs use a player built from this branch with only the old `msg_skip.rs` put back
  (`player-oldnative`). That way the clip and timings differ only in the fix.
- I left the 40 s watchdog line alone (see Cause). It appears in reports because the reporter pauses the game.
- Capture (`--skip-clip`/`--skip-wav`) exists only for this self-test. With the flags off, no buffer is allocated
  and nothing is copied, so frame time does not change. That is why there is no cost bench.
- The self-test limit is 0.5 s after the voice ends. New code stays under 0.09 s (one or two updates plus voice
  tail polling). Old code goes over at ×2 on the first voiced line.

## Files (all outside the repository, nothing of the game committed)

Clips, under `.scratch/cutscene-speed-hang/evidence/`:
- `before-x2-xleft.mp4`: old native ×2 on x-left, 39.4 s, with the pulled sound.
- `after-x2.mp4`: fixed ×2 on x-left, 37.7 s, with the pulled sound.
- `side-by-side-x2.mp4`: the two together, sound mixed.
- `before-x2.mp4`: the earlier old-native ×2 run on x-boss, 36.6 s.
Pictures:
- `evidence/sbs-21s.jpg`: side-by-side frame at 21.5 s.
- Frame 1200 of `evidence/old-x2-clip/` (the "Blitzball!" subtitle), viewed flipped upright.
Sound:
- `evidence/timing/{new,old}-x{1,2,3}.wav`, plus `*-16k.wav` copies and the `*.whisper.json` transcripts.
- `evidence/old-x2.wav`, `old-x2-16k.wav` and `old-x2.whisper.json` (x-boss).
Frame records: `evidence/timing/{new,old}-x2-clip/frames.csv`.
Run logs:
- `.scratch/xleft/20261220-{195937,200215,200439,201231,201601,201853}-*.log` (new ×1/×2/×3, then old ×1/×2/×3).
- Summary in `runs/timing-summary.txt`.
