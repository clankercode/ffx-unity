ready a7517f33

# B160 battle-fixes: report

Lane `lane/battle-fixes`, from ffxu-dev 61d53020. Pictures and logs are under `.scratch/battle-fixes/` (not in git).

## 1. Deaths follow the game's death kind

**Cause.** The pyreflies (`PyreSmoke`) took every monster death (`Fx Death`, battle actor ≥ 0x14). The fade
fallback took every boss death without a native effect part (D == 0). Neither looked at how the game itself kills
that monster. So machina (Workers, Defenders, Mechs) got fiend pyreflies and the Oblitzerator faded away, while
the game keeps its body for the cutscene that follows.

**Fix (755a2715).**
- `PyreSmoke.PyreflyDeath(pattern, part)` follows the game's own death pattern (the monster AI's property 79):
  - Only the fiend fade gets pyreflies: pattern 3 / effect part 0x2a, 169 of the game's monsters.
  - A boss's own end also gets them: pattern 1 with no part.
  - Every other kind keeps the game's effect: machina 4 / 0x2b (Workers, Negator); 5 / 0x2c (Defenders, Mechs);
    8 / 0x2c (YAT/YKT); 2 / 0x29 (monks, Guado Guardians, the summoners); 7 / 0x39 (shattering); 0 (none).
- The Remastered fade fallback is now gated on the same rule.
- Native (`fxevents.rs`): a boss's fallback death is held for 6 updates. It is dropped when the game forces the
  battle's end in that window (`BTL_END_FORCED` 0x0112_c9f1, `Native_7034_BtlSetEndForced`). That covers the
  Oblitzerator, the Chocobo Eater, Sin, the Tanker and the Magus sisters: neither faded nor given pyreflies.
- The rule is general, by the game's own fields, not a list of monsters.

**Live (x-boss, devsave 7).** Machina battle `--battle=12,0,0` (lchb02, two Machina): the game sent 2 death
events, both with part 0x2b (machina kind 4); FFXU took 0 for pyreflies and showed the game's own effect. The
pyrefly self-test expects pyreflies, so it reports "timed out, 0 taken": that is the right outcome here.
Dinonix battle `--battle=10,0,1` (klyt00_a): the game's death event had part 0x2a (the fiend fade). FFXU took it:
1 burst of 64 pyreflies from body points (radius 82.3), drawn in its own pass over 224 frames. Both self-tests
end with "FAIL" only because they ran with `--shots=0` and want pictures; the event lines are the check.
Native test `a_boss_that_forces_the_battles_end_is_kept` passes; the EditMode `PyreSmokeTests` cover every death
pattern.

## 2. CTB portraits (Lulu's back of the head)

**Cause.** `BattlePortraits` aimed every portrait camera from the foes' side (`Facing(b, root)`, the middle of
the other team). A party member turned away from that middle showed the back of its head. That happens during a
cast, a run back to its place, with a fiend at its back, or in a back attack: the owner's Lulu at Luca, lchb02.

**Fix (2e3636a5).**
- Party members are now framed from their own heading: `PersonFacing(a.Yaw, …)`, the game's `Ch_SetDir`
  heading, with the same side and lift offset as before (`FromSide`).
- Monsters keep the foes'-side framing.
- A non-finite heading falls back to the old direction.
- This applies to every party member, not only Lulu.

**Pictures (x-boss, devsave 7, Luca Machina battle 12,0,0).** `pics/portraits-luca-cla-screen.png`: Tidus and Wakka
stand with their backs to the camera, and both CTB portraits show their faces. `--selftest-portraits` PASS: 4
avatars saved, 0 without a picture. The Remastered picture: `pics/portraits-luca-rem-screen.png`, PASS with the same 4 avatars.

## 3. Meshes that spike or show back faces for a frame

There are two causes.

**(a) Back faces: the same cause as case 4 (below).**
- The fire moomba in klyt00 and a fiend in the encounter editor drew inside out for some frames.
- Both rooms have water. Remastered's water mirror renders first in each frame with culling inverted, and the
  stage that drew those models used that render.
- The encounter-editor preview (`EnemyModelPreview`) had the same `beginContextRendering` hook as the spoils.
  It explains "fine on a second load": it depends on whether the mirror render runs that frame (water in view
  or not).
- Fixed by `OffscreenStage` (ea8905ce) for every stage at once.

**(b) Dinonix vertices "go nuts for a frame" (klyt00_a).** I built a census: `--selftest-pose --pose-spikes=S`
(`SpikeCensus`, 6e0ebfe7, 9bbdab74, ca62549a). It reads every monster's bones twice:
- as the game holds them, each update (element matrices: place, determinant, and a probe point along the bone's
  own axes);
- as FFXU draws them, each frame.

It flags a bone that jumps out and back, collapses or mirrors, or turns (the probe jumps) for one step.

**Result: the game does this too; FFXU's blend adds nothing.** Three klyt00_a battles (devsave 7,
`--battle=10,0,1`, x-boss), about 1,740 game updates and 9,000 drawn frames each:

| run | models | updates | frames | game faults | drawn faults |
|---|---|---|---|---|---|
| 1 | m022, m077 | 1759 | 9361 | 78 | **0** |
| 2 | m022, m077 | 1742 | 9174 | 112 | **0** |
| 3 | m022, m077 | 1731 | 8983 | 112 | **0** |

Run 3 by model and kind: m022 game turn 2 (elements 65 and 66, all in motion 0x10161011, frame 2); m077 game flip
76, jump 2, turn 32 (motions 0x104d1007 and 0x104d100b).
- m022's two turns are in the game's own element matrices, in one motion's frame 2: the game's animation data.
- m077's flips are rigid parts the game hides (scale to zero) and shows again, not a drawn fault.
- FFXU draws no fault of its own in about 27,500 frames. The pose blend (`NativePose.Interpolate`) slerps between two
  game poses and draws a hidden bone at 1e-3 scale, so it can soften the game's flick but cannot add one.
- No change to the pose code. The census stays as a tool: `--selftest-pose --battle=F,G,N --pose-spikes=S`.

## 4. Results-screen equipment flips faces between Remastered and Classic

**Cause.**
- Remastered's water (`WaterRuntime`) renders its mirror in `Application.onBeforeRender` through
  `RenderPipeline.SubmitRenderRequest`, with `GL.invertCulling = true` (a mirror flips handedness).
- That fires `RenderPipelineManager.beginContextRendering` before the world camera's render.
- `SpoilsModelStage` (results-screen spoils) and `EnemyModelPreview` drew their render textures on the first
  context of the frame. Their models were therefore culled inside out: front faces culled, back faces drawn.
- Classic has no mirror, so F7 seemed to "flip" them.
- Every owner room in the reports (cdsp02, klyt00, Luca) has water. The owner's cdsp02 log shows many F7 presses
  on the results screen.

**Fix (ea8905ce).**
- `OffscreenStage.MayDraw(invertedCulling, worldCameraOn, worldCameraInRender)`: a stage never draws inside an
  inverted render. While the world camera is on, it draws only in the render that has the world camera. While the
  world camera rests (Blur/Dim backdrop), any upright render carries it.
- `SpoilsModelStage`, `EnemyModelPreview` and `BattlePortraits` all use it.
- `BattlePortraits` keeps its old wait for the world camera.

**Live (x-boss, devsave 7, Luca Machina battle 12,0,0 at lchb02, which has water and the mirror in Remastered).**
`--selftest-drops-3d --drops-3d-survey`: a real battle, then a staged equipment drop and the gear exchange on the
same results screen. PASS in both looks:
- Remastered: staged drop 3/3 tiles shown, exchange 2/2.
- Classic: the same.

`pics/spoils-exchange-luca-rem.png` and `pics/spoils-exchange-luca-cla.png` show the same two pieces (a lance and the
Crystal Shield) the same way round in both looks: the shield's lit front face, nothing inside out.
- Before pictures: the owner's own reports (`look/2026-12-08_1947_cdsp02_2.jpg`, `look/2026-12-08_1949_cdsp02.jpg`)
  show the flip. A lane "before" run did not reach the results screen (Garuda, see the follow-up).
- The plain battle drops at Luca were two items and no equipment, so the real-drop shots have no 3D model. The
  staged drop is the equipment check.

## 5. "Ice moomba won" but it looks like a fire moomba

**The game does this too.** The game's own data maps the Fire Moomba and the Ice Moomba (and her other elemental
dolls) to the same doll model, w053. FFXU shows the model the game names, and the text is the game's. Nothing
changed.

## Follow-up (not this lane): self-tests stall in Garuda's tutorial battle (8,0,4)

`--selftest-drops-3d` and `--selftest-portraits` with `--devsave=7 --battle=8,0,4` time out on x-boss.
- It happens on the lane player and on the "before" player: three spoils runs (Remastered, Classic, and one at
  6e0ebfe7 before the fix) and two portrait runs.
- Stage reached: the battle map `/btlmap/bsil/bsil05_a/` loads (5/5 characters drawing, portraits framed). Then
  nothing happens until the limit.
- Spoils fails `timed out in phase 1 (battles 0/0, endOpen=False, state=0x0)`: it taps Confirm every 0.3 s, but
  the battle never ends and the results screen never opens.
- Portraits fails `timed out in phase 1`: it waits for a command cursor ≥ 0 that never comes.
- Cause: Garuda is the game's scripted tutorial battle. Its prompts hold the command window shut. The same class is
  already in BACKLOG (B92 multipart, B100 item 6 aspects: "the battle's command menu never came").
- Not a one-liner, so not fixed here. Suggested fix, shared by every battle self-test: detect a scripted tutorial
  battle and either fail fast with that message or pick another default battle. In this lane the Luca Machina
  battle (12,0,0) worked for the pyrefly runs and is used for the after-pictures.

## Cost

`--bench=battle --devsave=7 --look=remastered` on x-left (RX 5700 XT, `--exclusive`, cdsp00_a battle window, 1861x1024).
"Before" is progress build 092 (pre-B160); "after" is the lane player. Values in ms, mean/p95/p99:

| run | main-thread work | render thread | GPU | draws |
|---|---|---|---|---|
| before 1 | 2.95 / 3.63 / 3.98 | 0.91 / 1.20 / 1.27 | 2.24 / 3.40 / 3.43 | 437 |
| before 2 | 2.93 / 3.62 / 4.03 | 0.90 / 1.19 / 1.25 | 2.23 / 3.45 / 3.48 | 435 |
| after 1 | 3.39 / 4.49 / 5.65 | 0.90 / 1.25 / 1.57 | 2.28 / 3.48 / 3.50 | 437 |
| after 2 | 2.94 / 3.64 / 4.04 | 0.89 / 1.21 / 1.33 | 2.24 / 3.42 / 3.44 | 437 |

Flat: "after 2" matches both "before" runs within 0.02 ms on every mean. "After 1" was higher on main-thread work
only (render and GPU flat); "after 2" on the same player shows no lasting cost, so that run was noise. "Before 2" was cut
off by the 23:36 desktop crash and was rerun at 00:22.

## Sweep

`tools/xleft.sh sweep 7 15 27` on x-left at c051da51 (the lane merged with ffxu-dev):
- 3/3 self-checks PASS, 3 exact map/update matches, 3/3 within 12/255.
- Mean RGB difference: 7 9.367, 15 6.905, 27 6.667.

## Files changed

| commit | files |
|---|---|
| 2e3636a5 (case 2) | `Runtime/UI/Battle/BattlePortraits.cs`, `Tests/EditMode/PortraitFramingTests.cs` |
| 755a2715 (case 1) | `native/ffx-unity-core/src/fxevents.rs`, `Runtime/Effects/Remaster/PyreSmoke.cs`, `RemasterRuntime.cs`, `Tests/EditMode/PyreSmokeTests.cs` |
| ea8905ce (cases 3a, 4) | `Runtime/OffscreenStage.cs` (new), `UI/Battle/SpoilsModelStage.cs`, `UI/Battle/BattlePortraits.cs`, `Debug/EnemyEditor/EnemyModelPreview.cs`, `Tests/EditMode/OffscreenStageTests.cs` (new) |
| 6e0ebfe7, 9bbdab74, ca62549a (case 3b) | `Runtime/SelfTests/SpikeCensus.cs` (new), `SelfTests/PoseSelfTest.cs`, `Tests/EditMode/SpikeCensusTests.cs` (new) |

Paths under `unity/FFXUnity/Assets/FFXU/` unless shown. c051da51 merges ffxu-dev.

## Tests

- `tools/unity.sh check`: compile OK.
- EditMode `PyreSmoke|ActorFader|Portrait|Spoils|Battle|OffscreenStage|SpikeCensus`: 298/298 PASS.
- Full EditMode (shared code: `BattlePortraits`, `OffscreenStage`): 2078 total, 2068 passed, 0 failed, 10 skipped.
- Native (`tools/native.sh test`): 367 passed, 0 failed, 3 ignored, including the new
  `a_boss_that_forces_the_battles_end_is_kept`. Clippy clean.
- New tests: `OffscreenStageTests` (4), `SpikeCensusTests` (4), `PortraitFramingTests` (party members framed from their own heading), and the death-pattern
  cases in `PyreSmokeTests`.
- Player build (Mono, linux64) of the merged tree: OK.
- After merging ffxu-dev again (d01a0970: MessageView, BlitzSelfTest): compile OK; EditMode
  `PyreSmoke|ActorFader|Portrait|Spoils|Battle|OffscreenStage|SpikeCensus|MessageText` 347/347 PASS.
- Merged ffxu-dev again (a7517f33, d4049534: `tools/xleft.sh` and its test only, no Unity code):
  `tools/tests/test_xleft_tmc_retry.sh` PASS.

## Owner-check text

> **B160 battle fixes.**
> 1. Kill a fiend: pyreflies. Kill a machina (the Workers at Luca, lchb02): its own sparks, no pyreflies.
>    Beat the Oblitzerator or the Chocobo Eater: the boss stays for the cutscene, it does not fade.
> 2. In battle, Lulu's (or anyone's) CTB portrait shows her face during a cast or a back attack.
> 3. In klyt00 (water nearby), the fire moomba and the Dinonix draw right side out in Remastered. A one-frame
>    flick on the Dinonix is in the game's own animation; FFXU adds none.
> 4. On the results screen (cdsp02 or Luca), the spoils look the same in Remastered and Classic. Press F7 a few
>    times: no inside-out equipment.
> 5. The "Ice Moomba" looks like the fire one: the game uses one doll model for both. No change.
