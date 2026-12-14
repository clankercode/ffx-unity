# Review and fix B356 esc-music (agy Gemini 4 Neon, high)

You own the independent review of lane B356 in `/data/projects/ffx-unity-wt/esc-music` (branch `lane/esc-music`).
The implementer reported `ready bb500a68d`; its report is `.scratch/esc-music/REPORT.md`; the brief is
`docs/lanes/briefs/B356-esc-music.md` (owner: background music stopped playing under the Esc menu; add a setting,
default on = music keeps playing). The diff is `git diff ffxu-dev...HEAD` (21 files, about 1750 lines: native per-bus
pause in `buses.rs`/`platform.rs`, one FFI call `ffxu_audio_set_paused_buses`, `AudioPauseHolds` bus masks, Settings ›
Audio row "Music in the Esc menu" Keeps playing / Pauses, `--esc-music=play|pause`, `AudioReplacementView`
`ignoreListenerPause`, tests).

Claimed cause and rules:
- `33d4a8366` (2026-12-04) made `PauseView.Open` pause the whole native ring; B81 moved it into `AudioPauseHolds`.
- Keeps playing (default, old settings files too): mask `NonMusic = 0x1C` freezes voice, effects and movie over 240
  frames; music and ambience play on without a dip. Pauses or Pause while minimized: `All = 0x1F`. Overlap = `All`;
  un-minimizing while Esc is open restores only music and ambience.

## Do

1. First merge `ffxu-dev` into the lane if it is behind, and commit the merge.
2. Check the cause against history (`git show 33d4a8366`, `4829ce514`). Is every other pause hold (loading, minimize,
   bug report, movie ask, name entry, cutscene skip, game over, other FFXU menus that use the Esc hold) still right
   with masks? Does any hold now leave music running where it must stop, or freeze music where it must play?
3. Native: the per-bus freeze/fade with B24's split buses and B18's time stretch. A music bus that keeps playing
   while the stretched buses are frozen: does `MusicAtGameSpeed` and the heard-frame clock stay right, with no drift,
   click or lost sync after Esc closes (movie lips, voice after Esc in a cutscene)? Thread safety of the mask change.
4. Unity side: `ignoreListenerPause` on replacement music and looping ambience. Do one-shot SFX, voice and movies
   still pause? Any Unity `AudioSource` that now never pauses (minimized, Pauses setting)?
5. Settings: default for new and old settings files, the live toggle while Esc is open, the CLI flag beating the
   setting, the row's wording and its place on the Audio page (look at the two PNGs in `.scratch/esc-music/`).
6. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "AudioPause|BackgroundPower|PauseView|OptionsPanel|UserSettings|PcSettings|Buses"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/esc-music-review`, developer saves only, `--audio`: Esc in the
  field (default and `--esc-music=pause`), Esc during voice, Esc during a movie and close it again (lips still in
  sync), minimize while Esc is open and restore. Run a speech recogniser on any passage you call speech or music.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/esc-music-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/esc-music/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`), line 2
`reviewed head <sha>`, then findings, fixes with commits, checks, follow-ups and the owner-check line. Commit it last
(`git add -f` for REVIEW.md only), then stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working.
- Players only through `tools/xleft.sh`; developer saves only; never `~/.config/unity3d/`; nothing derived from the
  game in git; clean the box after (`--host x-left clean --all`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded. No subagents.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
