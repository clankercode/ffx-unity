# Lane B57 `blob-shadows`: a cheap good shadow where real-time shadows are off

Owner steer, 2026-12-06 01:05: the game's player shadows are more detailed than a blob, and we are not limited to
copying them. The look we want is a shadow that looks good and stays cheap. The read of the game's own quads stays;
the draw is no longer "match the blob".

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test boxes through `tools/xleft.sh`, commit messages without attribution lines). An agy lane.

## Why

Lane R7 found that FFXU draws no blob shadows at all, in either look. The game's shadow quads go to
`SceneInputs.chars.dyn_geo`, which nothing in FFXU reads. Real-time shadows landed for Remastered (1458816, about
0.35 ms GPU at High). Classic, and Remastered with Shadows set to Off, still have no shadow. The owner (2026-12-06):
the game's player-character shadows are more detailed than a blob, and we should not be limited to those either.
Draw a shadow that looks good and does not cost the world.

## What to do

One commit per step.

1. **Read.** Find how the game fills `SceneInputs.chars.dyn_geo` (ffx-rust and the native snapshot) and how it draws
   those quads: the texture, the blend and the depth bias. Write it in the report.
2. **Draw a better cheap shadow.** Not a faithful copy of the blob quad. A soft shadow under the characters that
   follows the feet and reads as a real shadow, better than a grey disc. You may use the game's player-shadow shape
   or texture (`chry0shadow`, `chreasyshadow`) if that helps the look. Shown in Classic, and in Remastered only while
   Shadows is Off. Remastered with Shadows on keeps the real-time shadows and draws no extra shadow. A new file for
   the read and the draw, not `battle.rs` (lane R8 `underwater` owns that and `ffx_unity_battle.h`).
3. **Check.** On Besaid beach (devsave 7), a character standing: Classic with the new shadow, Remastered with Shadows
   Off showing the same shadow, and Shadows High showing the real-time shadows and none of the cheap one. A 60 fps
   clip of the character walking, so the shadow follows the feet.

## Checks

- The 3-save sweep (7, 15, 27) stays exact.
- Gates: `tools/unity.sh check` and `tools/unity.sh test` (EditMode, 0 failed). EditMode tests for the draw rule
  (which look and which setting shows blobs).
- Cost: one measurement on x-left with `--exclusive`, the per-frame work (RULES: main thread minus waits, render
  thread, GPU; mean and p95), Classic with and without the shadow. Stay well under the Remastered High cost (0.35 ms
  GPU). Report it; don't spend rounds cutting it.

## Files you own

New files for the read and the draw, their tests, and the one registration line each needs. Don't edit
`Runtime/Look/Shadows/` (landed) or `Runtime/Look/Foliage/` (lane R9 `flora` owns it), and don't edit `battle.rs`.
Other lanes now: underwater (R8, `battle.rs`, `ffx_unity_battle.h`), flora (R9, `Foliage/`), controls-extra (B54),
upscale-check (B55), battle-cameras (B52), menu-flash (B56), the Kiro sphere-grid job.

Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings assets during checks:
restore them before committing (RULES).

## When done

Write `.scratch/blob-shadows/REPORT.md`: how the game draws the quads, the read and the draw, the pictures and the
clip, the cost, and the checks with their numbers. Commit on `lane/blob-shadows`.
