land with follow-ups
reviewed head 12049743d (lane 968a832af + review fix 93e52dfd0 + ffxu-dev merges 61f7d67fd, 12049743d)

# B278 ragdoll-crash: independent review (Opus, high)

## Verdict in short
The lane's cause and fix hold up against the code and the crash logs. Both crashes (s3, o1) had the same order:
- c006 falls;
- pushers are built for c003, c007 and m125;
- c003 falls onto the bones its own kinematic pusher still holds;
- SIGSEGV in `collideStep` on the very next `Physics.Simulate`.

At the lane's base, `Fall()` made the limp rig while the fighter's pusher was still active, and only called `Reach(false)`
afterwards. `Reach(false)` only switches `detectCollisions` off, which leaves the kinematic actors in the PhysX scene.
Dropped rigs went through `Object.Destroy`, which waits for the frame's end, after the `LateUpdate` steps.

Both are now closed: `Park()` and `Destroy()` deactivate the root at once. With my two fixes below, every path that adds
or removes PhysX objects between steps is covered. The exact native reason PhysX faults is not proven: PhysX is closed
source and no bad value was ever seen. The fix is therefore supported by the crash order and the run counts, not by a
named PhysX invariant. On the reviewed head the owner's battle ran 7/7 Remastered
runs (plus one Classic, below) with no fatal signal. Four of them hit the exact old crash order (c006, then c003 onto
its own pusher), and two more had a second party KO soon after the first. The old rate was 2/7 at the lane's base;
the lane saw 0/11, and this review adds 0/7.

## Findings
1. **(fixed, 93e52dfd0) A rig broken between two steps of one frame stayed in PhysX.**
   - `Validate()` runs after every `Physics.Simulate`, but `DropBroken` only runs after all of a frame's steps.
   - At ×4 a frame takes up to 8 steps. A rig broken after step 1 stayed in the scene for the rest, at the very place
     or speed judged unfit. `Break()` only set kinematic and `detectCollisions` off, which, as the lane itself found,
     does not take an actor out of the scene.
   - `Break()` now deactivates the root.
   - Test `ARigBrokenBetweenStepsLeavesThePhysicsSceneAtOnce`: fails without the line (review/test-mut1.xml, 1/1
     failed), passes with it.
2. **(fixed, 93e52dfd0) A refused pusher was rebuilt and logged every frame.**
   - `Before()` removes a standing fighter's key from `_refused` on every update. `Pushers()` checked the same set, so
     a party member whose pusher PhysX can't take got a new rig, a refusal and a log line each frame.
   - That is an allocation per frame plus log spam, and the bad rig was briefly in the scene on each build.
   - Pusher refusals now live in their own `_refusedPushers` set, cleared at battle end. The refusal of a fall still
     lasts one KO, as the lane designed.
3. **(fixed, 93e52dfd0) Same class outside the ragdolls: `RoomColliders.Clear`.** Its room MeshColliders went through a
   deferred `Object.Destroy`. Their layer collides with nothing, so they can't meet a rig, but the broad phase still
   holds them until the frame ends. They are now deactivated first, like the rigs.
4. **Class audit (no other cases).** Only three things in `Runtime/` add PhysX objects (`AddComponent<…Collider|
   Rigidbody|Joint>`):
   - the ragdoll rigs;
   - the ragdoll floor box and terrain mesh;
   - `RoomColliders`.

   Weapon parts, cloth (our own `ClothChains`/`ClothFallback`, not Unity Cloth) and the 3D drops have no colliders or
   bodies: weapons are drawn on the ragdoll bones through overrides. The floor mesh is swapped with the collider
   disabled and `sharedMesh = null` first (lane change), and the floor box is deactivated in `Clear`.
5. **Lifecycle paths checked against the code** (each path removes or parks a rig through `Destroy`/`Park`/`Break`,
   all of which now leave the scene at once):
   - KO and revive in one update: `Rise` → `rig.Destroy`; `Reach(true)` re-activates the parked pusher only after
     `Pushers()` sees the actor standing.
   - Life mid-fall, KO'd again on the way back: `Release(keepOverrides)` → `Destroy` before the new `Fall`, which
     parks the pusher first.
   - Reserve swap and aeon summon/dismiss: the slot's actor id/model changes → `Pushers()` drops the pusher via
     `Destroy`; bodies whose actor is gone → `Release`.
   - Battle end, room change, F7 into Classic: `Before()` → `Clear()` → every rig `Destroy`ed, floor deactivated.
     Back to Remastered starts empty.
   - Many falls at ×4: covered by the stress test and the live runs below.

   One harmless edge: a body broken on the way back (`Returning`) isn't stepped, since its rig is already destroyed.
6. **RagdollGuard in a normal battle changes nothing.** In a sound rig:
   - `Pose` clamps speed to 3×Size and spin to 8, and joints cap speed at 9×Size and spin at 14;
   - the guard's limits are 1e5 units/s and 1000 rad/s, so `SafeSpeed` and `Validate` never alter or break a correct
     ragdoll;
   - the place limit (1e5) and size limit (5000) are far above any battle (largest rig seen: m125, size 96.3).

   Live: 0 refusals and 0 bad values in every verify-on run, and the self-test is still 17/17. The lane's cost
   (+≤0.024 ms, exclusive x-left A/B) is not re-measured here. My fixes add one `SetActive` per break (never in a sound
   battle) and one HashSet lookup per pusher build.
7. **`--ragdoll-verify` allocation test is now proven.** I restored the old per-body name string in `ScanRig` and ran
   `TheVerifyScanOfASoundRigAllocatesNothing`: it **fails** ("a sound rig's scan: allocations … Expected: 0",
   review/test-mut2.xml) and passes with the lane's code.
8. **Nit (not changed):** `RagdollGuard.Append` is unused.

## Checks (all run by the reviewer)
- `tools/unity.sh check`:
  - at 968a832af: `FFXU compile ok` (review/check1.log);
  - after the fixes: ok (review/check2.log).
- `tools/unity.sh test EditMode "Ragdoll"`:
  - at 968a832af: 42/42 (review/test1.xml);
  - after the fixes: 43/43 (review/test3.xml). An intermediate run failed 1 because the old pusher test read
    `Rigidbody.position` of a now-inactive body. The test now reads the transforms (test2.xml).
- Mutations (each fails without its change):
  - `Break` without `SetActive(false)` → the new test fails (test-mut1.xml);
  - old scan naming → the `Allocations.None` test fails (test-mut2.xml).

  The lane's three mutation results (guard off, no leave-at-once, no park) are in its own XMLs; I read them, I did not
  re-run them.
- Player built at 93e52dfd0 (`tools/unity.sh build linux64`, 0 errors) and synced to x-left and x-boss
  (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ragdoll-crash-review`).
- Sweep `7 15 27`: 3/3 PASS, 3 exact map/update matches, worst mean RGB 9.333 (review/sweep-result.log).
- Owner save 284, battle 41,0,0, x-left hidden, `--frames-supercharge`, Remastered, `--ragdoll-verify` (copy only in
  the review run folder on x-left, deleted after). One line per run: falls in order; battle end; verify.
  - o1 ×4: c006 > c003 > c007 (old order); end reached; 3719 steps, 0 bad, 0 refused; exit 0, no signal.
  - o2 ×4: c006 > c003 > c007 (old order); end reached; 3815 / 0 / 0; exit 0, no signal.
  - o3 ×1: c006 only within the 250 s watch; exit 0, no signal.
  - o4 ×4: c003 > c007 > c006; end reached; 4593 / 0 / 0; exit 0, no signal.
  - o5 ×1: c006 > c003 (old order); exit 0, no signal.
  - o6 ×4: c006 > c003 > c007 (old order); end reached; 3117 / 0 / 0; exit 0, no signal.
  - o7 ×4: c003 > c007 > c006; end reached; 3370 / 0 / 0; exit 0, no signal.
  - o8 Classic ×4 (no verify rigs: Classic keeps the game's fall): 250 s of the battle, self-test PASS, log scan
    clean, exit 0, no signal.
- Merged `ffxu-dev` twice, no conflicts:
  - 61f7d67fd (ffxu-dev 6e296b5f8): `tools/unity.sh check` ok (review/check3.log), `Ragdoll` 43/43 (review/test4.xml);
  - 12049743d (ffxu-dev 9a8d44f1f, B286 test isolation): check ok (review/check4.log), `Ragdoll` 43/43
    (review/test5.xml).

  The player runs above are from 93e52dfd0. Neither merge touches a ragdoll file.
- Developer save, devsave 12 battle 34 (x-boss, hidden):
  - Remastered ×4 with verify: PASS 17/17. Five falls, three of them real KOs (c005, c001, c002); 1083+ steps
    checked, 0 bad values, 0 refused; exit 0.
  - Classic ×4: the self-test reports FAIL "no ragdoll was made for the KO". This is expected: Classic keeps the
    game's own fall, and the lane's q3/q4 show the same. The run itself exited cleanly with no fatal signal, and its
    log scan is clean.

## Follow-ups
- If a crash in `collideStep` is ever seen again with these fixes, the next step is a native PhysX debug build or PVD
  capture. The guard/verify can't see a stale shape pair.
- Optional: drop the unused `RagdollGuard.Append`.

## Owner check
Load save 284 (Seymour, Remastered, game speed ×4) and play the battle to the end, until Seymour and Anima are beaten
or the party falls. The game must not crash, above all when a second party member is KO'd shortly after the first.
KO'd fighters fall limp, lie on the floor, get pushed by monsters and other fighters, and stand up when revived, with
no freeze or snap. Once more at ×1, and once with F7 to Classic and back while someone lies KO'd.

## Clean-up
- Owner save copy: only in the review run folder on x-left; the series deleted it (`owner copy deleted on x-left`),
  then `xleft.sh --host x-left clean --all` (407 MB) and `--host x-boss clean --all` (279 MB) removed both run
  folders; checked gone on both boxes. No owner file was ever on x-boss or in this worktree.
- No process of mine is left running.
- Kept in `.scratch/ragdoll-crash/review/` (ignored): scripts, check/test logs and XMLs, run outputs and x-left
  pictures (no owner save data).
