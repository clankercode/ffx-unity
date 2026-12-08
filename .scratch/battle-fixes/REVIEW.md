review battle-fixes: land with follow-ups
d669432d

# Review of lane B160 battle-fixes (Opus high)

Reviewed at ready a7517f33 (report ddf97a86). Four review fixes on top, one commit each, each with a test that fails
without it. Then ffxu-dev (169eac4a, B161 fire-fixes) was merged in d669432d. The fxevents.rs constants conflict was
resolved keeping both sides. Paths are under `unity/FFXUnity/Assets/FFXU/` unless shown.

## Findings and fixes

1. **A boss killed last lost its pyreflies and fade (regression, fixed ecd19a53).**
   - `native/ffx-unity-core/src/fxevents.rs:853` `end_forced_by_script`, used at `:883`.
   - The lane read `END_FORCED` (0x0112_c9f1) != 0 as "a script kept the body". The game's own end also writes
     it: `battle_end::end_wait` (state 0x17 → 0x18) stores the end status there, 2 or 4 on a victory.
   - Live on x-left, Sinspawn Geneaux (devsave 15 `--battle=11,0,0`, ×4) on 95f405bc:
     `fx-trace boss-ko actor=0x14 kept: the battle's end is forced (2)`. The boss's fallback death was dropped: no
     pyreflies, no fade. B109 had this working.
   - Fix: the value counts only when it is first seen while `MsBattleProcess_Status` (0x0112_a8e0) is below 0x18.
     `BtlSetEndForced` runs from a death entry while the status is 1 or 2. It then holds until the byte clears.
   - Test: `the_games_own_battle_end_does_not_keep_a_boss` (`:1489`) covers both the victory write and a scripted end.
2. **A held boss death faded from 40% gone (fixed 95f405bc).**
   - `fxevents.rs:896`.
   - The 6-update hold delivered the event with the KO's update (KO−1). `RemasterRuntime` starts `FadeActor` at
     `Update + 1` over 16 updates, so the fade began about 7 updates in the past and the body popped to about 40% gone.
   - Live: `slot 11 starts at update 6281` for a death delivered at about 6287.
   - Fix: stamp the event with the update it is released on, as a fresh event is.
   - Test: `a_held_boss_death_is_due_when_it_is_let_go` (`:1424`, ×4-style skipped updates); the existing out-of-order
     test was updated.
3. **The party picker stage could draw inside the water mirror (fixed for the whole class, 82f165d0).**
   - `Runtime/UI/PartyPicker/PartyPickerStage.cs:494` now calls `OffscreenStage.Allow(cameras)`, like the spoils,
     portraits and enemy preview stages.
   - Test: `OffscreenStageTests.EveryContextRenderingStageTakesTheRule` scans Runtime for every
     `beginContextRendering` stage that runs its own command buffer and requires the rule (4 stages today).
   - The other `beginContextRendering` users (SeeThroughFade globals, PcMenuMeasurements, MapRenderer/LoadingView via
     `Graphics.ExecuteCommandBuffer` outside the render) are not model stages.
4. **SpikeCensus allocated 4 arrays every sample (fixed c19ef780).**
   - `Runtime/SelfTests/SpikeCensus.cs:203` `Scratch(n)` keeps `_now/_axes/_probe/_det` and grows them only.
   - Test: `SpikeCensusTests.TheWorkingArraysAreReusedNotMadeEachSample`.
   - Self-test only, so there is no cost when off.

## Checked, no change

- **Death patterns vs ffx-rust.**
  - Property 79 = actor +0x3f5 (`stat.rs`). `ms_death_effect_start` maps kinds to parts:
    2→0x29, 3→0x2a, 4→0x2b, 5→0x2c, 7→0x39, 8→0x2c (no sound); `+0x701==3` → no effect.
  - `PyreSmoke.PyreflyDeath`: pyreflies for part 0x2a only, or no part with pattern 1 or 3. Everything else keeps the
    game's effect.
  - The lane's census of 120 monster rows: none 34, 1: 56, 2: 10, 4: 9, 5: 3, 0: 4, 8: 4.
- **Hold timing.** The hold counts game updates per snapshot, so it is the same at ×1/×2/×4 and stops while paused.
- **Leaks.** None:
  - flee is excluded by `escaped`;
  - battle end, load-anywhere and new battle clear `!in_battle` / `top==0` / `present==0` / `ko==0`, and now
    `end_scripted` too.
- **Classic untouched.** `FadeActor` returns in Classic, and the PyreSmoke replacement is Remastered only.
  Live Classic runs PASS.
- **Portraits.**
  - Party members (`b.Index < 8`) are framed by `PersonFacing(a.Yaw, …)` (`BattlePortraits.cs:1514`).
  - Aeons and monsters keep the foes'-side framing, so they are unchanged.
  - Live: Tidus is face-on in both battles. Wakka's crouch shows his headband and chest, the same as in the lane's
    Classic picture, so this is not a regression.
- **OffscreenStage.** The Blur/Dim branch (`!worldCameraOn || worldCameraInRender`) is right: with the world camera at
  rest, any upright render carries the stage.
- **Cost.** The new per-frame paths (`OffscreenStage.Allow`, `PersonFacing`, `PyreflyDeath`, the native hold and
  status read) allocate nothing. The lane's before/after battle cost is within 0.02 ms.

## Checks (numbers)

- Native `tools/native.sh test`: 372 passed / 0 failed / 2 ignored on the merge, after 369 and 371 on the way. Clippy
  is clean every time.
- `tools/unity.sh check`: compile ok at 82f165d0, at 95f405bc and on the merge (check4).
- EditMode `PyreSmoke|OffscreenStage|PortraitFraming|SpikeCensus|Portrait|Spoils|Drops|PartyPicker`: 176/176 at
  95f405bc and 176/176 on the merge d669432d.
- `tools/xleft.sh sweep 7 15 27` (x-left): 3/3 PASS, 3 exact map/update matches, median/worst mean RGB 6.896/9.496.
- Live on x-left, devsave 7, pictures in `.scratch/battle-fixes/review/pics/`:
  - Machina `--battle=12,0,0`, Remastered: 2 deaths, both part 0x2b (machina). 0 taken for pyreflies: the game's
    sparks show. The self-test reports "timed out" only because it expects pyreflies.
  - Machina `--battle=12,0,0`, Classic: `--selftest-portraits` PASS, 4 avatars, screen picture.
  - Dinonix `--battle=10,0,1`, Remastered: PASS, part 0x2a, 1 taken / 1 shown, 64 flies, 4 pictures.
  - Dinonix `--battle=10,0,1`, Classic: `--selftest-portraits` PASS, 4 avatars.
  - Portraits Remastered: PASS, 4 avatars.
  - Spoils `--selftest-drops-3d --drops-3d-survey`: PASS, firstOpen 7.67 ms, 5 pictures.
- Geneaux ×4 (devsave 15 `--battle=11,0,0`):
  - lane head on x-boss: PASS, 3 taken.
  - 95f405bc on x-left: FAIL, the boss kept (finding 1).
  - ecd19a53 on x-left: PASS, 3 taken / 3 shown. The boss (KO at 1168) is released at 1174 and its fade starts at
    1175, from a whole body.

## Follow-ups

- The Oblitzerator (cdsp02) has not been seen live keeping its body. The lane's trace run timed out with 0 events,
  and only the native tests cover the scripted-end path.
- If a script forces the end and the game reaches `end_wait` within the same snapshot update, the boss fades as on
  ffxu-dev today. That is the same as before the lane, so it does no harm.
- `--selftest-fx-pyreflies` fails in Classic and on machina by design. A mode that expects "game effect, 0 taken"
  would make the machina check a PASS.
- The Garuda (8,0,4) scripted tutorial stalls the drops-3d and portrait self-tests (already in BACKLOG, B92/B100).
