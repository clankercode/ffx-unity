ready 748536946

# B512 battle-entry-effect: report

Branch `lane/battle-entry-effect`. Head 748536946 is the merge of `ffxu-dev` (41 files, 17 scripts; compile check ok
and the brief's EditMode filter 78/78 on the merged tree). The white stage's fix is 2801984b4. Eight lane commits,
20 files, +2504/-3.

## What changed

The story battles' entry swirl (encounter kinds 1-3: `et_ffx` 0xa00 part 1, `opu_encount` ops 12 and 13) is drawn in
Classic and Remastered on the world camera.

| Part | File | What it does |
| --- | --- | --- |
| Capture | `native/ffx-unity-core/src/entry.rs`, `abi/entry.rs`, `ffx_unity_screen.h` | Chained hooks on `opu_encount`, `op_et_encount_effect_on`, `opus_encount5_draw` (0x740 lines, read in one block) and `BlurEffect_update`. Reads only, bar the checks' `--battle-entry=KIND`. |
| Decode | `BattleEntry.cs` | The "BENL" encoding: the lines, the read hold, the blur; the lines' quads on a window. |
| Pass | `EntryPass.cs`, `FFXUBattleEntry.shader` | A zoom blur with a memory at half (Remastered) or quarter (Classic) size, stepped once a game update; the lines blended as the game's packet blends them. |
| Check | `EntrySelfTest.cs` | `--selftest-entry --battle=8,0,4 --battle-entry=1 --devsave=7`, with `--entry-trace`, `--entry-shots`, `--entry-probe`. |

Lua: nothing added. The effect has no state a mod could set or read, so it stays in C#.

## The white stage (the lead's three questions)

1. **Inset panel: ours, fixed.** The game's `opus_encount5_draw` (`ffx-glue-other`'s `l8_vfx.rs`) writes both vertices
   of a line where `opus_encount5_make` (`ffx-vfx`'s `opus.rs`) put them: the screen's middle and a point on the
   512 x 416 rectangle about it, the whole screen. The fade enters only `hi - (hi - lo) x fade`, a texture coordinate.
   FFXU moved each line's end back by its fade. Before: the white box stood 128-176 px of 930 in from the left and
   right and 72-108 of 512 from the top and bottom, the battle's blue (85,102,139) round it. After: margins 0 over
   frames 160-248 (Remastered) and 152-264 (Classic; its 20 px are the window's pillarbox at 1861 x 1024), the outer
   band 237-240.
2. **Spiky edge: the lines' own ends**, each pulled back by its own fade (steps 0.0021-0.0028, phases uncorrelated).
   Not a feedback copy: the probe reads the trail's mean 51.3 beside the live copy's 47.8 over the whole buffer.
3. **Length:** the game's own is 41 updates with `far` at 0.94 or more (updates 100-140: 0.68 s at 60 a second), 65
   with `far` at 0.5 or more, 96 with any line. The runs show 78-81 rendered frames for those 41 updates: 1.9-2.0
   frames a game update while the battle's files read (1.7 after, 7.3 in the first stall), so about 1.3 s on screen.

## Checks

- `tools/unity.sh check` ok. EditMode `BattleEntryTests|ScreenPassesTests|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests`
  78/78 (red first: 15 passed, 3 failed). `check-test-filter` ok. Privacy clean.
- Native, after its last change: clippy 0 warnings, 27/27 tests.
- x-left, devsave 7, x1: probe PASS both looks; hidden x-boss PASS both (729 and 708 frames); `--no-battle-entry`
  fails as meant; sweep `7 15 27`: 3/3 PASS, 3 exact.
- Cost, on against off: GPU +0.264 ms mean, p95 +0.348 (Remastered); +0.232, +0.355 (Classic). Main-thread work
  +0.236 and -0.078 ms, within the run-to-run spread. Render thread -0.002 and +0.045 ms.
- Pictures: `.scratch/battle-entry-effect/report/{remastered,classic,off}` (sheets, stills, 60 fps clips).

## Follow-ups

- The lines are flat coloured: whatever the game's line shader samples by those coordinates is not reproduced. The
  HD blur shaders are a model too (`PhyreBlur.fx.phyre` was not translated).
- Two load stalls inside the swirl (7.3 frames an update at its start), with black cover before and inside it.
- The trail keeps moving through a stall while the lines hold. The pace at x2 and x4 is not measured live.
- `--entry-probe` costs frame rate: never in a cost run.
