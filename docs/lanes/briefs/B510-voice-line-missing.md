# B510 voice-line-missing: a voiced line plays as subtitles only (hiku08)

Owner reports, build 229, airship. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-17d/reports/2026-12-17_1524_hiku08/` (Airship Bridge, cutscene, ×2): "lulu's mouth moves, then cid asks how we're planning
   to get in, then lulu has an audio line like 'let's go'. then tidus replies with both subtitles and audio lines.
   When cid asks how, only subtitles show, no audio. not sure if this is a bug with us, with ffx-rust, or with the
   game."

## What is known

- Voice path: N2 voice-stall, B18/B24 audio buses (voice stretched at speed), B29 message-text, B470 audio volumes.
  The report ran at ×2. Lulu's mouth moving with no line and a later "let's go" suggests a line played late or
  was dropped and the queue shifted.

## Do

1. Find the cause with numbers: log every voice cue the game asks for in this scene (id, time, the line shown) and
   what FFXU played, at ×1 and ×2, on a developer save that reaches hiku08's scene (or the closest scene with the same
   pattern). Compare with the game's own order. Say which side drops it: FFXU, ffx-rust (read-only; write up an
   upstream note if so) or the game.
2. Fix the class (every dropped/late voice cue, not this one), with a test that fails first.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<real audio/voice test classes>|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`
  and `python3 -I tools/check-test-filter.py` on it. Native tests if native changes.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/voice-line-missing`, developer saves only; transcript-check any
  speech passage before measuring it (RULES).
