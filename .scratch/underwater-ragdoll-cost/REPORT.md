ready e611e0413

B488. Code 4fb3c5f20; ffxu-dev merged twice (eba430dbf, e611e0413).

**Changed** (ragdolls README, bullet B488): sleep where it floats, drawn swaying (`RagdollSway`), root turning alone as far as its joints hold it; turn share 0.28 for every rig by your decision; pushers read once; `RagdollJit.Prepare` before the cost phase; fewer solver iterations made no difference. Tests first: `RagdollStepLiteralGuardTests`, `RagdollJitGuardTests`, `TheDrawnRootTurnsAloneAndStopsWhereItsJointsHoldIt`.

**Tests**: EditMode filter 112/112 (4fb3c5f20); check, build, sync on eba430dbf; the second merge is not compiled here.

**Cost** (x-left, devsave 7, three bodies, 60 fps), ragdolls' own ms a frame, falling / lying: water 0.623 / 0.667 before, 0.379 / 0.217 and 0.360 / 0.192 after (0 bytes, PASS twice); air 0.356 / 0.206 before, 0.327 / 0.241 after. Main-thread work on against off: 3.443 ms (p95 5.251, p99 5.835) against 3.630 (p95 5.416); run 2: 3.522 (p95 5.403) against 3.624 (p95 5.400).

**Sway kept**: hips' sway against the simulated body, same run, 101 / 102 / 100 % on c001 / c002 / c005, hips within 0.17 units.

**Root turn** from the simulated root, same run: mean/most degrees per 0.25 s sample, drawn at the end. Inertia, 0.28, 0.6; simulated root at the end first:

- c001, 10.0°: 2.5/7.8 (14.5°), 6.4/9.2 (7.7°), 2.3/6.2 (12.9°)
- c002, 6.8°: 3.2/4.6 (10.3°), 5.1/8.6 (8.4°), 3.1/8.0 (11.9°)
- c005, 10.0°: 6.4/12.3 (12.2°), 6.8/11.6 (11.7°), 5.5/13.5 (14.1°)

Inertia shares: 0.77 / 0.46 / 0.16 here (closer on c001 and c002, level on c005), 0.31 / 0.46 / 1.16 the run before (means 8.0 / 3.1 / 26.4°).

**Cause**: on c001 the simulated root reaches 22.7° in 2 s, where a joint's swing sits at its 18° limit, and holds to 6 s; in 2 s the three roots turn 0.58 / 0.58 / 0.68 of a free root's turn. Drawn at 0.6: 24.3° at 2 s; at 0.28: 13.9°.

**Owner check 465**: underwater KO bodies still sway and turn, limbs keep their pose, nothing jumps when a body sleeps or is shoved; on land nothing changes.

**Follow-ups**: the fix belongs in the root's joint limit, not a constant. Cross-run `afloat` lines differ by start pose: judge by same-run `afloat shadow` lines. The sim control allocates 1936 bytes; air keeps its 2448 first-execution bytes, lying 0.241 against 0.206. Sleep out of view not measured; no EditMode game rigs. RULES filter: `RagdollStepLiteralGuardTests|RagdollJitGuardTests`.

Evidence: `.scratch/underwater-ragdoll-cost/` (`tests-rework9.xml`, `*-player.log`).
