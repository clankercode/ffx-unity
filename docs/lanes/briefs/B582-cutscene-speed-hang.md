# B582 cutscene-speed-hang: sped-up cutscenes with dialogue stall (a 40 s hang in bsvr01)

Owner reports, build 270, Remastered, ×2. Read only their text, screenshots, `map.png`, `snapshot.txt` and
`player-log-tail.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-20y/reports/2026-12-20_1711_bsvr01/` (Besaid Village, cutscene): "with sped up cutscenes,
   the audio should also be sped up and should not cause the scene to hang or take longer. skip cutscene works great,
   but when watching cutscenes normally at like 2 or 3x they can get a bit weird unless you press confirm". The log
   tail: `ffx-host: slow: update 108059 has run for 10 s ... 40 s; the main thread is in FFXApplication_animate`, and
   the game ran at ~30 fps before it.
2. `.scratch/owner-2026-12-20y/reports/2026-12-20_1712_bsvr01/`: "this cutscene is fine, only happens with dialogue
   lines".

## What is known

- Speed: B18 movie-speed (WSOLA stretch), B24 audio-buses (voice stretched with game speed), N2 voice-stall, B43
  always-1x, B170/B177 mini-games ×1, B443 speed-fixes, B423 flicker-at-speed, B344 cutscene-skip-fast.
- A dialogue line waits on its voice; if the voice plays at ×1 while the scene runs at ×2, or a voice-finished event
  is lost under stretch, the script waits (needs Confirm). The host's 40 s "update has run" says the game update
  itself blocked in `animate`: possibly a wait on the voice/stream thread.

## Do

1. Reproduce at ×2 and ×3 on a developer save with voiced dialogue in a cutscene (Besaid or any voiced scene); log the
   voice queue, the stretch, and what the script waits for.
2. Fix the cause for every voiced line: at speed, voices play sped up (pitch kept, as B24) and the line ends on time;
   nothing waits for Confirm that wouldn't at ×1; no update blocks.
3. A self-test: a voiced cutscene at ×1/×2/×3 finishes in ~1/speed of the ×1 time with no stall > 1 s.

## Checks

`tools/unity.sh check`; native tests if native changes (`tools/native.sh test`); filtered EditMode
(`Voice|Audio|Speed|Cutscene`); live runs with `--audio` at ×2/×3 with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/cutscene-speed-hang`;
transcript-check any speech passage before measuring it (RULES).
