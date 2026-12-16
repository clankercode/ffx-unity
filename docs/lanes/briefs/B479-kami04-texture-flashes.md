# B479 kami04-texture-flashes: texture flashes on entering Thunder Plains Agency Front

Owner report, build 214, Remastered. Read only its text, screenshot, `map.png` and `snapshot.txt`; never load or copy
a report's saves.

1. `.scratch/owner-2026-12-16i/reports/2026-12-16_1927_kami04/` (Thunder Plains Agency Front, map 256 `kami04`,
   field, ×1.5): "There is still texture flashes, as soon as i entered this room. a bunch". The screenshot (taken
   when the report box opened) is clean, so the flashes are brief: frames right after the room loads.

## What is known

- "Still" points at B248 thunder-plains (76d10cf34, owner check 230): colour-bar flashes in kami00 were mist sheets
  that grew mid-update while the capture held slots with stale UVs and colours. Fixes: |UV| ≥ 64 not drawn,
  `GrowthHold` (grown draws wait an update), `EffectBlend.Withhold`. Read `docs/lanes/briefs/B248-thunder-plains.md`
  and its BACKLOG entry. That census covered kami00 after battle returns (`--rlf-census`, commit 1fd288966).
- Other flash work: B423 flicker-at-speed (a91061ef5, after build 214: pulsing lights at ×3), B331 light-flicker-1x,
  B405 (sins02 cloud flashes, a separate "constant-count" class). kami04 is the Agency room (indoor-ish front; mist,
  rain and lightning effects; a room change from kami03 or the Agency interior).
- Speed ×1.5 at report time; the owner went in by a room change, not after a battle.

## Do

1. Reproduce: enter kami04 from each neighbour (developer save in the Thunder Plains; `--map-jump=256,<entry>` and a
   real walk-in) at ×1 and ×1.5, both looks; record 60 fps clips of the first ~3 s and find the flash frames.
2. Run B248's census (`--rlf-census` or its successor) on room entry, not only battle returns, and say which draw
   flashes (effect, mist sheet, texture/RT read before written, texture upload, look swap).
3. Fix the class for every room entry (not just kami04), with a test that fails first, and re-run the census over
   the Thunder Plains rooms (kami00-kami04) plus 3 other rooms with mist or rain.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<your filter>|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/kami04-texture-flashes`, developer saves only; sweep `7 15 27`
  when drawing changes.
