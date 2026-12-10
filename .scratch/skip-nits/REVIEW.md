review skip-nits: land with follow-ups
reviewed head 0aabfa93 (7a6e998f + REPORT a73fa1fd; ffxu-dev ec61112b and 9a9ca12f merged); fixes ae933627, 23246338

**Fix (1), ae933627: the worker read past an attribute's components.** `FoliageMeshCopy.cs` `ReadVector2`,
`ReadVector3`, `ReadColour` (FoliageMeshCopy.cs:309-329): each took the attribute's second component whatever the
attribute's dimension. The engine lays out an attribute of one to three components when its bytes are a multiple of
four (Float32 and the 32-bit integers; it refuses one of 1 or 3 bytes), so a texture coordinate, a normal or a colour
of one handed the worker the next attribute's bytes, and on the last vertex, where there are none, `Read()` threw
(ArgumentOutOfRangeException): the worker failed and the room got no foliage, with one warning in the log. A component
the attribute has not is 0 now, as `Mesh.uv`, `Mesh.vertices` and `Mesh.normals` give it. Tests
`AWorkerCopyReadsOnlyTheComponentsAnAttributeHas` (it threw before) and
`AWorkerCopyReadsAPlaceOfTwoComponentsAsTheMeshApiDoes`.

**Fix (2), 23246338: a colour without its alpha was read as opaque.** `ReadColour` gave alpha 1 to a colour attribute
of fewer than four components; `Mesh.colors` gives 0 (259 of 259 colours differ on a Float32 x3 colour), so the rules
would have read such a mesh other than they did before the lane. Test
`AWorkerCopyGivesAMissingColourOrNormalComponentWhatTheMeshApiDoes` (a colour of three and of one, a normal of two).

Neither reaches a measured room: the five rooms' 209 meshes keep every attribute at its full size (Float32 x3 places
and normals, Float32 x4 colours, Float32 x2 texture coordinates, 16-bit indices). Both are for the other layouts the
copy takes on by design, where it now gives the Mesh API's values.

**More tests in the same file (`FoliageMeshCopyReviewTests.cs`, 7 tests with the three above):** a quantized stream
(SNorm8 x4 normals, UNorm8 x4 colours, Float16 and UNorm16 coordinates in one stream, 16-bit indices); 32-bit indices
with `baseVertex` behind three vertex blocks of 6, 250 and 3 vertices; a snapshot is the mesh as it was when taken; a
snapshot outlives its mesh.

**Checks, on 0aabfa93:** `tools/unity.sh check` compile ok; EditMode "CutsceneSkip|Speed|Flora|Foliage|GcPauseWatch"
168/168 passed (161/161 at 42f9c6e8 before the fixes; the first fix alone, 15/15: its 6 tests with the lane's 9 mesh
tests); `tools/unity.sh build linux64` Succeeded (0 errors); `tools/xleft.sh sweep 7 15 27` on x-left 3/3 PASS
(saves 7, 15, 27: exact map/update matches, mean RGB difference 9.263/6.891/6.681 of 255, 20.1/23.1/20.7 s). No leak
or NativeArray warning in the EditMode log (its end-of-run memory report is as before the fixes, NativeArray 548 B).
The lane's live evidence, re-read in its run logs: `mesh read check: 73/50/42/29/15 mesh(es) copied by the worker,
0 differ` in three or four runs of each of the five rooms (klyt00, bsil00, kino02, mihn00, nagi01; the one run of
each before the lane's own baseVertex fix differs, which is how it caught that fault); the main thread's read step
8.9/3.2/4.7/15.0/2.5 -> 1.5/1.6/1.5/1.7/1.6 ms (34.3 -> 7.9 over the five rooms, three interleaved rounds of one
player), the five rooms' set-up 222.0 -> 208.9 ms (one room varies 3-10 ms a run, the lane says); klyt00 steady
state with the rules off, main work 2.521 -> 2.486 ms (p95 5.075 -> 4.952), render 0.960 -> 0.950, GPU
2.950 -> 2.916 ms, so nothing per frame moved.

**Judged from code only:**
1. **Threading, sound.** The worker (`ReadMeshSnapshots`, FoliageRuntime.cs:1755-1772, then `RunWorker`) touches the
   snapshots `Take` took on the main thread (:1471: `Mesh.AcquireReadOnlyMeshData`, the submesh descriptors, the vertex
   count, the index format) and the set-up's own data; no `Mesh` call is on the worker. `MeshCache` is written only in
   ExtractParts (:1472), before the worker launches (:1406), and only enumerated after. The main thread releases a
   snapshot only once the worker has finished with it: by `ByWorker` (volatile, set as `Read()`'s last act) in
   `ReleaseReadSnapshots` (:1191-1200, each tick of WorkerCompute), or with the worker ended in `DisposeSnapshots`,
   which `ConsumeWorkerResult` calls before it reads the task (:2420), so a failed or cancelled worker's unread
   snapshots go too. A set-up cancelled with its worker still running goes to `PendingSnapshotRelease` (:1163-1165)
   and `ReleasePendingSnapshots`, first thing in every `Tick` (:700), releases it once its task has ended; every way a
   set-up ends (`CompleteEmptySetup` :2672, the complete path :2742, `CancelSetup` :1223) goes through
   `DisposeStaged`. A worker that throws leaves `ByWorker` false, so nothing is released under it; `Release()` clears
   its handle first, so it is once. A result of an old room cannot land: `CancelSetup` drops `_setup` (:1217-1225) and
   `StepSetup` works on `_setup` alone (:1341-1344); the floor readback checks the generation (:1635). F7 does not
   destroy the runtime (a running set-up continues; `show` only hides), and a room change cancels and begins anew.
   Engine rules measured in EditMode (the lane's tests and mine): `MeshDataArray.Dispose` is refused off the main
   thread; a snapshot is the mesh as it was when taken and outlives a destroyed mesh.
2. **Same output.** `CountDifferences` covers vertices, normals, uv0, uv1, colours and every submesh's triangles, so
   the index width (16 and 32) and `baseVertex` are compared with them. A submesh that is not triangles makes `Take`
   return false and the mesh is read on the main thread (:1471), as every mesh is with `--foliage-mesh-read=main`. A
   format `ReadComponent` does not know would read 0 with no fallback; all twelve of the enum are there. The worker's
   copy takes longer than the main thread's read did (klyt00: 19-41 ms a run, 32.9 against the main thread's 8.9;
   9-46 ms over the five rooms, one mesh at most 23.5 ms), but it is off the main thread and the worker's rules
   (0.16-0.77 s on its thread over the five rooms) bound the arrival.
3. **Signed-byte normals, one float step off.** `Mesh.normals` gives byte x the float nearest 1/127, the copy gives
   byte / 127: on the quantized test mesh 52 of 259 normals differ, each by one float step and never more (byte 18:
   0.141732275 against 0.141732290), 12 of its 136 byte values in all. Byte colours, half and unsigned-short
   coordinates are exact. Left as it is: the exact quotient is the truer value; the placement uses a mesh normal only
   for its side, the sign of its dot with the triangle's own normal (FoliageGrass.cs:616, FloraGroundSupport.cs:110),
   and tests its slope thresholds (.6: FoliageGrass.cs:76, FloraGroundSupport.cs:20) against the triangle's own normal,
   which the step does not touch; and no room mesh has signed bytes. SNorm16 and the integer formats were not
   measured. The test pins the engine's rounding: a count that moves means the engine changed.
4. **The skip.** A speed picked by hand stays: the three places that set a speed under a running skip
   (BuiltInRows.cs:51, ModRuntime.cs:1047, StateOverlay.cs:247) tell `NoteHandSpeed` (CutsceneSkip.cs:338) through
   `PauseView.NoteHandPickedSpeed` (PauseView.cs:155) after `SetSpeed` took, and `Cancel` (CutsceneSkip.cs:325)
   restores only when the speed is still the skip's and nothing was picked by hand. The skip's own top speed cannot
   leak: every end goes through `Cancel` (title, blitzball, battle, pause, name entry, menu, a choice, a movie with
   no skipper, the tutorial ending, the game stopping, a blocked UI such as the save screen: CutsceneSkip.cs:495-539,
   PauseView.cs:656-669), the speed hotkeys end the skip first and step from the restored speed
   (PauseView.cs:485-486), and the mini-game's x1 hold stands back while the skip runs (PauseView.cs:547). A room
   change alone does not end it; the skip runs on across the room. Unfocused: `SetFocused` (CutsceneSkip.cs:346-352)
   gives the player's speed back when the window loses focus and the skip's when it returns, `Tick` taps nothing and
   holds the stall clock while unfocused (:545, :577), and a `Cancel` while unfocused finds the player's speed and
   sets nothing. It agrees with B34 and B61: unfocused the game runs on at less power with its sound in the background
   and a tap is not stepped (`GameInput.StepPacedTap` takes `focused`), so holding the skip's speed back is right;
   minimized with "Pause while minimized" the game's own pause ends the skip.
5. **The lane's note, `CloisterView.cs:255` and `MinigameSpeed.cs:53`:** restoring by value is not a real bug there.
   `CloisterView.ReleaseSpeed` gives the saved speed back only while the speed is still the skip's, so every speed
   picked by hand during a cloister skip stays but the top one, and picking the top one changes nothing the player can
   see. `MinigameSpeed` restores only while the speed is still the x1 the hold set, and its rule says the speed comes
   back unless the player chose another; x1 is the hold's own value. Each is the case the lane fixed for the cutscene
   skip (a hand-picked speed equal to the feature's own), at a smaller size, in lanes B33 and B163's code.
6. **GcPauseWatch.** Off unless a dev build gets `--foliage-gc-watch` (FoliageRuntime.cs:150). `BeginGcWatch` and
   `EndGcWatch` run once each per set-up (:1307, :1222, :2671, :2746) and return at once when it is off; nothing of it
   runs per frame, and the log line is built only when the watch ran (:2817).
7. **Pictures:** none opened, none needed for a change that moves work to a thread and changes menu text. The lane's
   cost numbers above are its logs', not re-measured.

**Follow-ups:**
1. Quit with a worker still running: `OnDestroy` (:290-293) puts the set-up on `PendingSnapshotRelease` and nothing
   drains the list after that, so its snapshots are never disposed (the process is leaving; a leak line at quit at
   most). A later tick could release them once the task ends.
2. A cancelled set-up keeps its snapshots until its whole worker ends (0.16-0.77 s on its thread), not until the mesh
   reads end (its first 9-46 ms): memory only.
3. A worker that throws costs the room its foliage, with a warning; it could read that room's meshes on the main
   thread instead, as `Take` has a mesh it cannot copy do.
4. `mesh.GetVertexAttributes()` is taken for every mesh in every build (FoliageMeshCopy.cs:71) and used only by
   `--foliage-verify-mesh-read`'s log line.
5. The cloister skip and the mini-game hold could take `NoteHandSpeed` too (judged 5 above), from
   `PauseView.NoteHandPickedSpeed`, if the two skips should share the cutscene skip's rule.
6. Signed-byte normals (judged 3 above): match the engine's rounding if a quantized room mesh ever appears.
