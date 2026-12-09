review speed-fixes: land
03446d3f

Merged `ffxu-dev` (`1c448ca6`, commit `cb0056b4`) cleanly before checks. Verified `minigame.rs` reads `g_AtelEventBltzFlag` (`0x0132_7100`, written synchronously alongside `g_CurrentMapNo` in `AtelEventSetUp` and cleared on non-special maps), intersecting `g_SpdCtrlExcludedMaps` (`62, 355, 385`) + `0x118` only on blitzball maps `62` (`bltz0000`) and `355` (`bltz0005`); `385` (`open0200`), `0x118` (`azit0300`), and all B170/B177 mini-games stay at ×1. Native change is read-only, no ABI change. `DeferredAudioHold` uses unscaled wall time (`Time.realtimeSinceStartupAsDouble`), zero per-frame allocations, IL2CPP-safe (no reflection on hot paths), and stays suppressed during movies so B18 lip sync / movie speed are unaffected.

## Findings and fixes

1. **Medium — `AudioPause.cs:41-72,96-108` (`77526621`):** `AudioPauseHolds.Hold` incremented `NativePauses` even when `_setNative(true)` returned `false` (bridge unready) and missed pauses applied later by `SyncNative` or the retry branch. `DeferredAudioHold` also accepted `+Infinity` for `--load-hold-audio-delay=S`, silently disabling audio pausing. Fixed via `ApplyNativePause()` and `double.IsFinite(...)` guards, with 2 new tests in `LoadHoldTests.cs:316-399` (covering `SyncNative` accounting, non-finite/zero delays, and 4-way room + foliage + Esc + minimize overlap).
2. **Medium — `FoliageRuntime.cs:607-615` (`03446d3f`):** `FoliageRevealHold.Step` can transition directly from holding room A to `Decision.Hold` for room B without an intervening `Release`. When `host.HoldPause` was refused on room B, `RevealAudio.End()` was skipped and `_revealHost` stayed set, risking a leaked audio pause if room A had crossed 0.25 s. Fixed by calling `RevealAudio.End()` and clearing `_revealHost` in the `refused` branch, with a test in `LoadHoldTests.cs:402-426`.

## Checks (at `03446d3f`, native at `cb0056b4`)

- `tools/native.sh clippy`: clean. `tools/native.sh test`: 443 passed, 0 failed, 2 ignored (unit) + 9 integration passed, 1 ignored, 0 game-gated skipped. `build linux` + `install-unity linux`: ok.
- `tools/unity.sh check`: `FFXU compile ok`.
- `tools/unity.sh test EditMode "Minigame|GameSpeed|Speed|Audio|Music|LoadHold"`: **96/96 passed**, 0 failed, 0 skipped (93 before fixes + 3 added).
- `tools/unity.sh build linux64`: `Succeeded (0 errors)`.
- Live blitzball ×2 (x-boss, devsave 28, 60 s each): match (`62,0`, `bl/bltz0000`) `PASS (60 s with no hold, speed never below x2 (min x2))`; tutorial drill (`356,0`, `bl/bltz0006`) same `PASS`.
- Live B177 mini-game sanity check (x-boss, devsave 108, Sin icicles `324,0` -> `322,0`, reason 7): `PASS (a challenge loop ran at x1 and the speed came back to x2)`.
- Live `--selftest-results-load-flash --rlf-music-gaps` (x-left, devsave 7, `--battle=3,0,0`, 10 battles: 5× at ×2 + 5× at ×4, `--rlf-always1x=off`):
  - before (`--load-hold-audio-delay=0`): `FAIL`, `startPauses=2` (#1 ×2 1096 ms, #6 ×4 6 ms), `startUnderruns=0`, `totalShownFrames=0`;
  - after (0.25 s): `PASS`, `10/10 battles`, `startPauses=0`, `startUnderruns=0`, `totalShownFrames=0`.
- `tools/xleft.sh sweep 7 15 27`: `3/3 self-checks PASS; 3 exact map/update matches; 3/3 within 12/255; median / worst mean RGB difference: 6.897 / 9.455` (7: 9.455, 15: 6.897, 27: 6.669).
- `python3 -I tools/check-privacy.py`: `privacy: clean`.

## Owner check text

**Blitzball at your speed; no stutter in a battle's intro music** (lane B190 `speed-fixes`; next build).
- At ×2, play a blitzball match and the blitzball tutorial drills: no "Game speed ×1" toast; they run at ×2 throughout (half-time and results too).
- At ×2 and ×4, start a dozen battles (e.g. Mi'ihen Highroad): each battle's intro music plays cleanly without fading out and back in.
- Other timed mini-games still drop to ×1 with the toast and restore your speed afterwards.

Replacement for check 165's first bullet (B170):
- At ×2, play a Calm Lands chocobo course, the Remiem race, a Macalania butterfly hunt and a cactuar hide-and-seek. Each shows the toast, runs at ×1 while it's on, and goes back to ×2 about 2 s after it ends. Blitzball matches and drills stay at ×2 (B190).

## Follow-ups

None.
