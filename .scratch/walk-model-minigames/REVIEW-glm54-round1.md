fix first

Compile and EditMode XML are green (96/98 pass, 2 ignored). C# 9 / IL2CPP: clean. DecideWalk does not allocate per
frame.

1. **must-fix: the id carry brings the walker back in story scenes entered without control.** StateView3D.Walk.cs:50-52,
   WalkModel.cs:563, WalkModel.cs:730-741. Before this lane, a new room with no flagged actor gave a null leader, so
   the story's Tidus was drawn. Two paths relied on that.
   (a) A scene fades out into another room. The fade ends the walker with `_exit=90`, the map changes, `_carry` turns
   the gate back on, and `_byId` finds Tidus (id 1). Rikku is drawn in the next room's scene until a cut lands after the
   10-tick entry plus 15 confirm ticks: Tidus, Rikku, Tidus in one scene. With no cut, Rikku stays.
   (b) A battle ends in an aftermath scene. The battle level resets `_slot`, the gate stays on, and the id finds Tidus.
   Fix: carry by id only while the leader plays a field-table move (B525 table), or cap a walk-in without control at
   about 3 s. Do not carry after a battle level. Add tests for both shapes, and run `cutscene` live across a fade room
   change.

2. **must-fix: no evidence for brief items 3 and 4.** There is no REPORT.md, no rooms run and no pictures. The chocobo
   (owner item 3) is unchanged: f051 is not swappable, so Tidus still rides. The brief allows that only as a follow-up
   written up with pictures. dev-tools.md:2449 claims runs on save 110 with `204,N`/`324,N`, which are placeholders.
   Make the runs or remove the claim. Save 110 is map 327 (sins09), the owner's exit room.

3. **should-fix: reasons 1 and 3 are no longer read, and nothing live checks the change.** WalkModelTests.cs:369
   assumes the gate hands back in the Jecht Shot (swin00/02, leader c001). If that loop has no cut or lasting fade, the
   walker kicks the ball. The chase of Sin (385) and Home's escape carry the same risk. Run a swin devsave, or keep
   reason 1 as a drop while control is off.

4. **should-fix: the rooms self-test cannot catch owner bug 1.** WalkModelSelfTest.cs:1512, 1565, 1604. Entry frames are
   logged but never judged. Entries are `RequestMapJump` jumps, not walked exits. Once control returns, the leader is
   flagged, so the pre-lane code would pass. Rooms that never get control are skipped without failing. Fix: add a
   walked-exit leg (save 110, stick into the sins09 to sins04 exit), fail when EntryShown < EntryFrames, and fail
   skipped rooms or rooms with no counted frames.

5. **should-fix: false flips near battles.** WalkModelSelfTest.cs:1520. Only `World.Battle` is skipped, but
   `WalkModel.Status` is the last rendered report, and battle levels also report "battle". An encounter then counts as
   shown, battle, shown: two flips, which fails the run. Sin's icicles start battles. Fix: leave "battle" status and
   frames without control out of the flip count.

6. **nit: some tests are tautologies.** The gate halves of ABackgroundLoop… and NoFlicker… never pass the state to
   Gate, and Decide ignores the state for c001. They are fine as pins. The tests that fail first against the old code
   are the LeaderTrack checks in ARoomChangeInSin…. Add the negative cases from finding 1.

7. **nit: docs and small code points.** modding.md:2119 and main.lua:25 tie the chocobo to "minigame", but that status
   shows only while a clock runs; plain riding reports "story". `LeaderTrack.Reset` is never called at runtime, so
   `_id` survives choice-off and save loads: reset it together with `_walkGate`. The id fallback accepts hidden actors;
   skip `Hidden != 0` there.

No regression found in armed-room talks, chests or save spheres, in battle, or in blitzball.
