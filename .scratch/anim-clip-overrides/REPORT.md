ready a1fc2b34

# B172 anim-clip-overrides (animation layer lane 7): report

## What was built

- **Clip registry** (`Runtime/Animation/ClipOverrides.cs`): game motion id (`Actor.Motion`, `character << 16 | number`)
  → a clip on the canonical person rig, with blend frames, bone mask and loop. All registrations' rotations sit in
  one `NativeArray<quaternion>` copied only after a change; each rig's bone → track table is cached per registration.
  Caps: 256 registrations, 2^20 rotation keys over all mods; 64 per mod.
- **Clip format and sampler** (`Runtime/Animation/AnimClip.cs`): JSON format 1 (below). Sampling nlerps neighbouring
  frames at small turns and slerps at large ones (B169's rule); `ClipSampling.ClipFrame` stretches the game's motion
  span `[MotionStart, MotionStart + MotionLength)` over the clip's frames (loop wraps, one-shot clamps).
- **Clip layer** (`Runtime/Animation/ClipLayer.cs`): `ClipLayerJob` (Burst, `IJobParallelFor` per character) runs
  in `PoseBatch` after `RetargetJob` (after its follower and override passes), before `ApplyBonesJob`. Per bone, parents first:
  the clip global `Q · RestGlobal`; a tracked bone takes `inv(parent clip global) · clip global` as its local; masked
  tracks shape the chain without driving the bone; untracked bones keep the retarget's local. Rotations only: Hips
  and root translation stay the game's. The retarget's globals are recomputed for the turned bones (sockets read them).
  On a c10x rig with B176 helper followers the follower pass runs again after the clip, so a helper rides its
  clip-turned follow bone (no tear); c10x models therefore take a clip override like any other mapped model.
  `ClipLayerState` (per character, on `RetargetState.Clip`) plans each drawn frame on the main thread: which
  registration, the clip frame at the drawn moment, the fade.
- **Hokan cross-fade** from the layer's last drawn pose (or the game pose for a newly taken bone): weight
  `1 − HokanLeft / max(1, Hokan)` between the previous and current update, interpolated by the drawn moment's alpha;
  1 once the done bit 0x10000 is set; a parked last loop counts as finished. A cut, a first frame, or a motion change
  the game doesn't blend (hokan ≤ 1) snaps. A pack's fixed `blend` frames fade by game frames instead (scaled by the
  update span, so ×4 fades in the same game time). A registration that comes or goes while the motion stays fades over
  4 game frames.
- **Pack loader** (in `ModHost.Api6.cs`): the asset is a relative path, `NormalizeSafeRelative`, must exist, realpath
  inside the mod's folder (`IsInsideFolder`), no reparse point anywhere between the file and the folder (`IsLink`),
  ≤ 4 MiB; then `AnimClip.Parse` checks format, rig, fps, frames, tracks, bones, lengths and finite unit rotations.
- **Lua API 6** (`ffxu.anim`, `ModHost.Api6.cs`, `ModRuntime.cs`): see below.
- **In-step check** (`Runtime/Animation/ClipStep.cs`, hooked into `--selftest-game-frames`).
- **Sample pack** `samples/mods/anim-wave` and its generator `tools/make-wave-clip.py` (an original wave from sines).
- **Classic unchanged**: the clip flag is `!LiveLook.Classic` (tests may set `ClipOverrides.AllowInClassic`); with no
  registration and no fading character the batch plans nothing (`LastClipLayered == 0 && Count == 0`).

## The pack format

A pack is a mod folder (`mod.toml` with `api = 6`, an entry script) holding `*.clip.json` files:

```json
{ "format": 1, "rig": "person", "fps": 30, "frames": 30, "loop": true,
  "tracks": [ { "bone": "RightUpperArm", "rotations": [x, y, z, w, ...one per frame] } ],
  "hips_position": [x, y, z, ...optional, kept for tools, never applied] }
```

- `format` 1, `rig` `"person"` (creature and prop rigs: later lanes), `fps` (0, 240], `frames` 1..3600, 1..64
  tracks, each a canonical person bone once, 4 numbers per frame (normalised; a non-finite or far-from-unit key is
  refused).
- A rotation is the bone's turn from its rest in the canonical frame (Unity's: y up, facing +z, right +x); drawn
  global = `Q · rest global`, so one clip fits every model mapped to the person rig whatever its bones' own axes.
- Limits: 4 MiB a file, 64 registrations a mod, 256 and 2^20 keys over all mods.

## Lua API 6

| Call | Does |
| --- | --- |
| `ffxu.anim.override(motion, { asset, blend, mask, loop })` | registers; id or `nil, why` (and an overlay error) |
| `ffxu.anim.clear(id)` | removes one of the mod's registrations |
| `ffxu.anim.rig(model)` | `{ model, kind, bones, sockets }` from the model's rig map |
| `ffxu.anim.socket(slot, name)` | a drawn character's socket frame this frame |

- `motion`: `"c001:0x1040"` / `"c001:4160"` or the whole `Actor.Motion`. A key another mod holds is refused.
- Party members and battlers gain `slot`, `motion`, `motion_frame`, `motion_speed`, `motion_done` (bit 0x10000);
  event `motion(slot, motion, frame)` once per change, nothing tracked while no handler exists. Each field is written
  into the mod's table only when it changes; `motion_frame` (new every update) is read on demand through `__index`,
  so a mod that never reads it costs 0 B (test `Api6MotionFrameMovesWithoutRewritingThePartyTableEachUpdate`).
- A reload clears the mod's registrations before the script runs again; stop/error/disable clear them too.
- API 1-5 mods see no `ffxu.anim`, no motion fields and no motion event (test
  `Api6AnotherModsMotionIsRefusedAndAnApi5ModHasNoAnim`); version tests moved to "api 7 is too new".

## In step

Live on the merged player (9ea64bfd), x-boss hidden, devsave 7 (Besaid beach, Tidus as the stand-in c001 with the
anim-wave pack on his field idle 0x1040 and walk 0x1093), `--selftest-game-frames`, 6 s a case. The `clip:` check
compares each drawn frame's clip step with the game's step scaled to the clip, and each tracked bone's drawn local
with the clip's own pose (managed sampler) on frames without a fade.

| Case | Drawn frames (fps) | Game updates/s | Clip frames checked | Worst step gap (clip frames) | Backward | Worst pose error |
| --- | --- | --- | --- | --- | --- | --- |
| ×1 @ 60 | 361 (60.1) | 30.0 | 361 | 0.00000 | 0 | 0.0000° |
| ×2 @ 60 | 361 (60.1) | 60.0 | 361 | 0.00000 | 0 | 0.0000° |
| ×4 @ 60 | 361 (60.1) | 119.9 | 361 | 0.00000 | 0 | 0.0000° |
| ×1 @ 144 | 862 (143.7) | 30.0 | 862 | 0.00000 | 0 | 0.0000° |
| ×2 @ 144 | 865 (144.0) | 59.8 | 865 | 0.00000 | 0 | 0.0000° |
| ×4 @ 144 | 865 (144.1) | 119.4 | 865 | 0.00000 | 0 | 0.0000° |

All PASS (limits: gap ≤ 0.01 clip frames, 0 backward, pose ≤ 0.05°); `still` 0 in every case (the clip never
stood while the game moved). Clip time follows the game frame exactly: the clip frame is the blended game frame
scaled by frames ÷ the motion's length, so ×2 and ×4 only change how many game frames pass per drawn frame. Per-frame
rows: `live/*-clip.csv` (frame, update, alpha, motion, game frame, clip frame, clip time, weight, gap, pose error).
The x-left clip runs (below) agree: ×1 346 frames, ×4 343 frames, gap 0, pose 0.0000°.

## Blend cases

Each case is an EditMode test (`ClipOverrideTests`) through the planner or the real `PoseBatch` on the stand-in:

| Case | What happens | Test |
| --- | --- | --- |
| Game blends into a clip motion (hokan 4) | weight `1 − left/hokan`, interpolated by alpha; the done bit 0x10000 ends it at 1 | `AMotionChangeFadesInWithTheGamesHokanWeightAndTheDoneBitEndsIt` |
| Game blends out of a clip motion | from the layer's last drawn pose toward the game's, never backward; no jump at the change frame (alpha 0 shows what was drawn) | `FadingOutGoesFromTheLastDrawnPoseBackToTheGameWithoutAJump` |
| Cut, first frame, or change with hokan ≤ 1 | snaps (the game snaps too) | `ACutOrAnUnblendedChangeSnapsAndAParkedLastLoopIsFinished` |
| Parked last loop | counts as finished: no fade left hanging | same |
| Pack `blend = N` frames | fades over N game frames, scaled by the update span: ×1, ×2, ×4 fade in the same game time | `APacksFixedBlendFadesOverItsFramesAtEverySpeed` |
| Registration added or cleared while the motion plays (Lua reload) | fades over 4 game frames | `Api6AReloadClearsTheModsRegistrationsFirstAndSwapsTheClip` (swap), planner tests |
| Clip loops while the game loops | clip frame follows the blended game frame through both wraps | `ThePlannedClipFrameFollowsTheBlendedGameFrameAcrossALoop` |
| c10x helper followers (B176) under a clip-turned bone | follower pass runs again after the clip: helper rides the bone (the test shows the >1 unit tear without it) | `AHelperFollowerRidesItsClipTurnedFollowBoneWithoutATear` |


Live (x-boss, merged player 9ea64bfd):

- **Hot-reload swap** (`live/reload.out`, 40 s at ×1/60): 36 s into the window (drawn frame 2174) `main.lua` was swapped for one naming
  `wave2.clip.json` (the forearm half a cycle out of phase). The log shows `anim-wave's 2 clip overrides cleared`,
  both motions registered again with `wave2.clip.json`, and `anim-wave reloaded (running)`. The new clip faded in over
  drawn frames 2174-2181 (weight 0.07, 0.20, 0.32, 0.45, 0.57, 0.70, 0.82, 0.95: 4 game frames at 60 fps) with the
  clip step unbroken (gap 0). From frame 2182 the pose error is 0.0000° on the new clip. `clip: PASS` 2401 frames,
  fading 8, backward 0.
- **c10x (high-detail field models, `--high-detail-field-models=on`)**: Tidus shown as c101 through B176's
  `BuildFromMatch` rig (`retarget c001->c101: exact=126, fingers=40, jaw=1`). The wave plays on the c10x bones by the
  rig map's canonical names: `clip: PASS` at ×1 (361 frames) and ×4 (361 frames), gap 0, pose 0.0000°
  (`SkeletonNode_58`/`_12` are c101's tracked arm bones). Helper followers ride the clip-turned bones (the follower
  pass again after the clip, EditMode `AHelperFollowerRidesItsClipTurnedFollowBoneWithoutATear`). So c10x takes a clip
  override and is not refused.

## Cost

x-left, exclusive, devsave 7, 20 s field windows, two rounds, clean player `a1fc2b34` (no probes). Frame time is
work, not the gap: `main_work_minus_present_wait`, `render_thread`, `gpu_frame`, mean / p95 / p99. Pose is
`probe/pose/actors_total`. GC is `gc_alloc_kb_per_frame` (Boehm, all threads).

| Case | Frames | fps | Main mean/p95/p99 | Render | GPU | Pose | GC KB/frame |
| --- | --- | --- | --- | --- | --- | --- | --- |
| classic 1 | 7765 | 388 | 2.367 / 3.686 / 4.013 | 0.662 / 0.875 / 0.950 | 1.457 / 1.478 / 1.489 | 0.164 | 0.541 |
| stand-in 1 | 4837 | 242 | 3.758 / 5.014 / 5.566 | 1.261 / 1.640 / 1.792 | 2.946 / 4.142 / 5.091 | 0.203 | 0.617 |
| override 1 | 4839 | 242 | 3.733 / 5.023 / 5.573 | 1.268 / 1.650 / 1.808 | 2.937 / 4.013 / 5.007 | 0.208 | 0.669 |
| classic 2 | 7715 | 386 | 2.389 / 3.682 / 4.044 | 0.657 / 0.869 / 0.946 | 1.456 / 1.479 / 1.488 | 0.166 | 0.538 |
| stand-in 2 | 4873 | 244 | 3.733 / 4.954 / 5.575 | 1.245 / 1.627 / 1.762 | 2.917 / 3.972 / 4.997 | 0.201 | 0.656 |
| override 2 | 4841 | 242 | 3.739 / 4.956 / 5.467 | 1.262 / 1.657 / 1.822 | 2.945 / 4.089 / 5.132 | 0.207 | 0.672 |

Averages: classic 2.378 / 0.659 / 1.457 ms, GC 0.539; stand-in 3.746 / 1.253 / 2.932, GC 0.636; override
3.736 / 1.265 / 2.941, GC 0.670. Override minus stand-in: main **−0.010 ms**, render +0.012, GPU +0.009, pose
+0.005 ms, GC **+0.034 KB/frame**. The +0.25 ms mean budget holds (the override is not slower on the main thread).

The clip layer itself is 0 B/frame once warm. Live probes on the player (clip actually playing, `clipCount` 1):
`PlanClipLayer` 0 B, `PoseBatch.Execute` (plan, both jobs, complete) 0 B, and the character view before and after
the batch 0 B. An earlier bench, before the fix below, showed +0.20 to +0.27 KB/frame over the stand-in. That was
not the layer. The override case turns mods on and the stand-in does not, and the host was allocating every update:
`Party` re-decoded each member's name because the snapshot rebuilds the name byte array (a reference compare missed;
`DecodeText` rents a 1024-byte buffer, 1120 B/update), and `Reload` walked every file in the mods folders every 2 s
even with a live watcher (a `FileInfo` per file, about 25 KB). Both are fixed (`NameBytesSame` keeps a copy and
compares the bytes; the walk runs only when the watcher could not be started). After that, the leftover
+0.034 KB/frame is inside the stand-in's own round spread (0.617 vs 0.656). Several 600-frame windows of the mod
tick measured 0 B.

## Clips

60 fps clips from x-left (Radeon, hidden tmc run, 1280×720), devsave 7, the stand-in with the anim-wave pack.
Pictures stay in .scratch (game frames, never committed):

- `.scratch/anim-clip-overrides/clips/wave-x1-60fps.mp4`: ×1, 346 frames (frames `clips/x1/NNNN.jpg`);
- `.scratch/anim-clip-overrides/clips/wave-x4-60fps.mp4`: ×4, 343 frames (frames `clips/x4/NNNN.jpg`);
- `.scratch/anim-clip-overrides/clips/contact-x1.jpg`: four ×1 frames (0, 15, 30, 45; frame 0 is drawn before the
  room).

In both clips the right arm is raised and the forearm waves; the clip check in the same runs is PASS (gap 0,
pose 0.0000°). At ×4 the wave runs four times faster because the game's idle runs four times faster: the clip
follows the game's frame, not the wall clock.

## Checks

- `tools/unity.sh check`: compile ok on the merged code (B176, 369c089c + 9ea64bfd).
- `tools/unity.sh test EditMode "ClipOverride|Modding|Retarget|ModelDetail|PoseJob|Lua"` on the merged code:
  154 passed, 0 failed, 3 skipped (ModelDetailCensus needs the import). Per class: ModdingTests 99/99 (the whole
  `Modding` filter, after the registration-id reset fix), ClipOverrideTests 11/11 (with the c10x follower test),
  RetargetTests 21/21, ModelDetailTests 21/21, AnimReadersTests 1/1, EnemyEditorTests 1/1.
- Full EditMode suite once on the merged code: 2427 tests, 2413 passed, 0 failed, 14 skipped.
- `tools/xleft.sh sweep 7 15 27` on x-left: 3/3 PASS, 3/3 exact map/update matches, checkpoints matched, mean RGB
  difference 9.32 / 6.90 / 6.67 of 255 (worst 9.32, within 12).
- Live in-step: six cases PASS (above); 60 fps clips ×1 and ×4 PASS (x-left).
- Cost bench (above), clean player `a1fc2b34`, two rounds, all six runs exit 0.
- `tools/unity.sh test EditMode "Modding|ClipOverride"` on the GC-fix code: 112 passed, 0 failed
  (includes `ARebuiltNameArrayIsTheSameName`).

## Follow-ups for lanes 9-10

- **Lane 9 (creature and prop rigs)**: `rig` is `"person"` only. Creature/prop clips need their canonical rigs in
  `CanonicalRig` and `RigMaps`; the layer is rig-agnostic (tracks map through `RetargetRig.ByName`).
- **Lane 9**: root and Hips translation stay the game's (owner question 3). `hips_position` is parsed and kept but
  never applied. A clip that walks needs a decision on who owns ground contact.
- **Lane 10 (authoring)**: a clip is quaternions per frame. An exporter from a DCC tool (glTF/BVH → `*.clip.json` on the
  person rig, retargeted by the same `Q · RestGlobal` rule) is the next tool; `tools/make-wave-clip.py` shows the frame.
- **Lane 10**: IK/foot locking is not done; a clip that moves the legs can slide the feet against the game's root.
- Classic shows no clip (the flag is `!LiveLook.Classic`); a Classic-look clip would need the identity rig (B168) on.
- Masked tracks shape the chain but don't drive the bone: a mask leaves the game's local, so a masked parent under a
  clip-driven child is the clip's chain shape, not the game's.
- Clip blending is one clip per motion; layering two clips (upper body over lower) is a later API.
