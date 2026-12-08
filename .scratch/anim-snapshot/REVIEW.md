review anim-snapshot: land with follow-ups
20f72be5

# Review of B157 anim-snapshot (Opus high)

I reviewed lane head c5a96a22 (REPORT 594dcce2), merged ffxu-dev (cc0a0371), and made 8 fix commits on
`lane/anim-snapshot`. Lanes 4-7 can use the fields: every offset, width and encoding matches the game. The lane got
one meaning wrong: "blend steps left == 1" is not "done". Its self-test could not have caught that. Both are fixed
below, with tests.

## Check 1: offsets and meanings against the game

Checked against `upstream/ffx-rust` (`Ch_SetMotionSeq`, `Ch_MotionSet`, `Ch_MotionSetHokan`,
`Ch_MotionLoopFrame`, `SG_UpdateMotion` / `SG_BlendToTarget` in ffx-sg `seq.rs`, the chr layout constants).

| Field | Offset / type | Verdict |
|---|---|---|
| `motion_hokan` | `+0x73a` u16 | Right. `Ch_MotionSet` sets 4 or the pending `NEXT_HOKAN` (doc said only `Ch_MotionSetHokan`). |
| `motion_next_hokan` | `+0x73c` u16 | Right. A request for 0 is stored as 1 and cleared when taken (doc added). |
| `motion_hokan_left` | `+0x752` u16 | **Offset and type right; meaning wrong** (finding 1). |
| `motion_start/end/length` | `+0x718/+0x71c/+0x720` i32 8.8 | Right and signed. `end − 1/256` is the game's own value (`Ch_SetMotionSeq` writes `end-1`). Lane 4 can use `motion_length` directly (= `end − start`, so `start + length` is the exclusive end). |
| `motion_loops_left` | `+0x724` i16 | Right: 0 = endless. **Doc wrong**: the last loop parks at 1 on the last whole frame and never reaches 0 (finding 2). |
| `motion_loop` | `+0x726` u16 | Right: `0xffff` = none, written by `Ch_MotionSet` and by `Ch_SetMotionSeq` after it takes the value. |

**Finding 1 (important): `MotionHokanLeft == 1` is not "steady".** `Ch_SetMotionSeq` loads `+0x752` with hokan.
Each applied update, `SG_BlendToTarget(n = +0x752)` moves every bone 1/n toward the new clip and only then counts down
while the count is above 1. With hokan 4 the snapshots read 3, 2, 1: at the first 1 the pose is still 1/4 short. The next
update's 1/1 step lands on the clip and sets `flags` bit 16 (`0x10000`, cleared by `Ch_SetMotionSeq` /
`Ch_MotionSetHokan`). That bit is already in `Actor.Flags`. The lane documented 1 as "100% target pose", so every lane
4-7 cross-fade would end one update early. Live x-boss trace: u57 `left=1 done=0`, then u58 `left=1 done=1`.
Fixes:
- 1e90e331: patch doc comments, write-up table, regenerated `GameStateApi.g.cs`
  (`docs/upstream/ffx-state-motion-blend.patch:25`).
- ace77b9c: spec §2.1 and §4.3 (`docs/superpowers/specs/2026-12-07-animation-layer-design.md:53`, `:364`) state the
  rule and the weight formula, and that `MotionHokanLeft <= 1` alone is not "done".

**Finding 2 (doc): the last loop parks.** `Ch_MotionLoopFrame` takes one loop off at each wrap. On the last loop (1)
it parks the frame on the clip's last whole frame instead of wrapping, so `loops_left` stays 1. Seen live: an NPC at
`loops_left=1` with the frame held at 59 of 60. Fix: b5bb1597 (patch doc `:50`, write-up, bindings).

**Finding 3 (important, self-test): the self-test checked that fields change, not their values.** It passed on any
countdown step, so it would also have passed the wrong "1 = done" reading. Fix 8d07d231 rewrote it as a pure
`BlendTracker` (`unity/FFXUnity/Assets/FFXU/Runtime/SelfTests/MotionBlendSelfTest.cs:406`). It checks:
- the first count after a change is hokan − k;
- one step per applied update, down to the done bit;
- each motion's clip span;
- loops only drop by one at a wrap and park on the last loop.
The verdict (`:126`) needs a leader blend run to the done bit.

Three timing follow-ups showed up in live runs:
- f9944085: skipped samples on a slow box.
- d7169122: one snapshot update holding two motion steps (frame 1 → 3, steps 3 → 1). Applied updates are now counted
  from the frame's advance over the speed: `StepsFromStart` `:88`, `StepsBetween` `:101`.
- 4f2cf72a: a script setting a motion between the frame step and the blend step (`FirstCountMatches` `:116`).
- 20f72be5: a restart now needs a real signal (`:485`). A steady clip passing frame 3 had matched by chance.

Tests in `unity/FFXUnity/Assets/FFXU/Tests/EditMode/SnapshotMotionBlendTests.cs`:
- `BlendStepsAndWeightFollowTheGame` :247
- `TrackerAcceptsTheGamesCountdownAndDoneBit` :264
- `TrackerFailsWhenOneIsTakenAsDone` :281 (the regression)
- `TrackerFailsOnAWrongFirstCountAndASkippedStep` :294
- `TrackerCountsAppliedUpdatesFromTheFrame` :309 (both x-left traces, the x-boss trace, the steady frame-3 case, wrong
  counts)
- `TrackerAllowsHeldUpdatesAndChecksLoops` :367
- `VerdictNeedsACompletedBlend` :392

## Check 2: the carried patch

- `ffx-state-motion-blend.patch` applies cleanly with `git apply --check`. I tested it in order after the other four
  patches on an export of the pinned `0bdfabe`, then regenerated the patch from that tree.
- `carried-patches.txt` lists it 5th, and the README row is present.
- `tools/ffx-rust-source.sh` hashes every listed patch into the patched-tree key and applies them in order with a
  strict check.
- `wt.sh new` runs `ffx-rust-source.sh --write-config`.
- In `release.sh`, `native_dirty` covers `docs/upstream/`, so release builds rebuild native.
- f2870c1b: the write-up now has an "Offering it upstream" section (`docs/upstream/ffx-state-motion-blend.md:72`) and
  says what the self-test checks.

## Check 3: API 13 → 14

- Only `StateApi.Decode` checks the version. It throws a `FormatException` that names both versions, and
  `GameStateView` reports that as an error. FFXU never parses `state_api_version` from the library version line.
- The Lua `ffxu.state` tables read decoded `Actor`s and never see the version.
- Bug-report (B111/B140) and F12 snapshots are text dumps of decoded fields, not binary records, so old reports still
  read.
- The native encoder writes into a variable-length `Arc<Vec<u8>>`, and the decoder walks fields. Nothing assumes a
  fixed actor stride; a grep for record sizes found none.

## Check 4: self-test

- x-boss (hidden), 20f72be5: **PASS**. 105 leader samples, 3 motions, 7 blends checked, 2 run to the done bit; trace
  `u54:new h=4 s=3 … u58:1->0 … u102:1->0`; 27.7 fps.
- x-left, 20f72be5: **PASS**. 105 leader samples, 5 blends checked, 3 run to the done bit; the NPC blend also ran to
  the done bit (`u85:new h=4 s=3, u86:3->2, u88:2->0`); 26.1 fps. Two steps fell in one snapshot update (`u100:2->0`,
  `u117:2->0`) and were counted from the frame, which is the case that failed on the lane's tracker and my first
  version. Several x-left attempts were refused with "every instance number in 40-49 is in use" (the box was full).
- The run exits with code 0 on PASS (`Application.Quit`); xleft.sh reports the PASS line, and log-scan found 0
  exceptions. Every run exited on its own, and I stopped my own queued run by PID.
- About the NPC loop count: devsave 7's NPCs run endless clips, so the live run checks `loops_left` holding at 0 and
  the frame wrapping. The last-loop parking rule is checked by the EditMode tests and was seen once live in an earlier
  run.

## Check 5: cost

There is no new allocation per update. Native adds eight scalar reads into the snapshot `Vec` it already builds, and
the C# decoder fills reused `Actor` objects. No native snapshot timing counter exists. The lane's +0.01 ms mean is
within noise.

## Check 6: checks

| Check | Result |
|---|---|
| `tools/native.sh clippy` / build / install | exit 0 / ok / ok |
| `tools/native.sh test` | 351 passed, 0 failed, 3 ignored |
| patched source `cargo test -p ffx-state` + clippy | 21/21, clippy exit 0 |
| `cargo test -p ffx-state-cs` | 2/2 (bindings current) |
| `tools/unity.sh check` | compile ok |
| `unity.sh test EditMode "GameState\|Snapshot\|StateReader\|Modding"` at 20f72be5 | 110/110 |
| full EditMode suite (once, after the bindings regen) | 2076 total, 2066 passed, 0 failed, 10 skipped |
| `tools/unity.sh build linux64` (Mono) at 20f72be5 | Succeeded, 0 errors |
| `tools/xleft.sh sweep 7 15 27` (x-left, 20f72be5) | 3/3 PASS, 3 exact map/update matches, median/worst mean RGB 6.905/9.378 |

## Upstream patch: decision text for the owner

The fifth carried patch is small (one `ffx-state` file pair plus `docs/state-api.md`), additive and read-only. It
adds eight `Actor` fields with the game's own encodings and documented rules, bumps API 13 → 14, and has a unit test.
It is ready to offer upstream as a single commit on `0bdfabe`, applied after the four patches above it. Offering it
lets upstream carry API 14 and lets FFXU drop the patch. Carrying it costs nothing beyond the strict-apply check on
each rev bump. Either way works for lanes 3-7; recommendation: offer it.

## Follow-ups for lanes 3-7

1. Lanes 4-7: weight toward the new clip = `1 − MotionHokanLeft / max(1, MotionHokan)` while blending, and 1 once
   `Flags & 0x10000` is set. Do not end a cross-fade at `MotionHokanLeft == 1`. `MotionBlendSelfTest.BlendWeight`
   is the reference.
2. Lane 4: use `MotionLength` directly. The clip covers `[MotionStart, MotionStart + MotionLength)`, and `MotionEnd`
   is the game's `end − 1/256`.
3. Lanes 4-5: treat a parked last loop (`MotionLoopsLeft == 1` with the frame held at the end) as finished. It never
   reads 0.
4. Lanes 4-5: the countdown only moves on updates that apply the motion. A slow box can show two steps in one
   snapshot update, so count steps from frames, not from snapshot updates.
5. Lane 7 (Lua `ffxu.anim`): expose the done bit, or the weight, along with the fields.
6. Native: a snapshot build timing counter would let future lanes measure per-update cost directly.
