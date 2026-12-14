You are the independent reviewer (and fixer) for lane B326 zombie-pulse in /data/projects/ffx-unity-wt/zombie-pulse
(branch lane/zombie-pulse, ready 01cf07d2c, report 4c5662d36). Work only in this worktree. First merge ffxu-dev
(it moved: B316, B321, B327, B329 landed); keep both sides.

Read first: docs/lanes/RULES.md, /data/projects/ffx-unity/.scratch/crash-continue.md, the brief
docs/lanes/briefs/B326-zombie-pulse.md and .scratch/zombie-pulse/REPORT.md. Diff: `git diff ffxu-dev...HEAD`
(18 files, ~1,900 lines: native actor_hsv.rs + ABI + header + game.rs + tests/actor_status_tint.rs, Unity
ActorStoneLook/ClassicMaterials and the status-tint self-test).

What the lane claims: the game pulses a character's shade colour (`Ch +0x330/+0x33c/+0x348`, `+0x360`) for Zombie
(green), Berserk (red) and Curse (dark) on a 32-update wave, and spells/cutscenes write the same fields
(`Ch_SetShadeCol`); FFXU set the material colour once and lost all of it. It now reads those fields every frame.

Review hard, then fix what you find (commit each fix):
1. Correctness against the game (upstream/ffx-rust, read-only): the fields, the wave, priorities (Petrify over
   Berserk over Zombie, Curse), field vs battle, cutscene/spell writes; the shade multiplies what the game multiplies
   (diffuse only? lit? emissive?), in both looks; values blended between updates, no 30 Hz steps; ×1 to ×8.
2. The dev-only status setter (`ffxu_dev_set_battle_status`): truly unreachable in normal play (fail-closed), no
   effect on saves or the game state outside self-tests.
3. The class: HD faces, hair cards, cloth, weapons, petrify, party picker and portraits get the same tint (or say
   why not); the tint resets on status end, battle end, room change and F7.
4. Native safety: read-only, bounds on every read, no panics across FFI, ABI size/version checks, clippy clean.
5. Cost: per-frame main-thread work and GPU with it on vs off (mean + p95), no per-frame allocations (AllocCounter),
   no material instancing per frame, shader variant count.
6. Tests: fail-before/pass-after where it matters; add any that are missing.
7. Live on x-left (FFXU_XLEFT_DIR=/data/shared/ffxu-runs/zombie-pulse-review), developer saves only (the lane used
   devsave 105 + --battle=70,0,1 and its own status self-test). Look at stills of Zombie/Berserk/Curse in both
   looks yourself, and one spell or cutscene shade change if you can reach one.
8. Checks: tools/native.sh clippy / test linux / build linux / install-unity; tools/unity.sh check;
   tools/unity.sh test EditMode "StatusTint|ActorStone|ActorHsv|ClassicMaterial|Petrify|HdFace|Portrait|PartyPicker|
   SelfTestRetapGuard"; sweep 7 15 27 stays exact.

Rules: never push, never run tools/wt.sh land, never edit the main tree. Players only via tools/xleft.sh --host x-left
(windowed, --exclusive <= 300 s). Never pgrep -f/pkill -f/killall; wait on exact PIDs; never end your turn to wait.
Nothing game-derived in git. Before each commit restore re-saved Settings/*.asset, ProjectSettings/*.asset and
Packages/; git add, python3 -I tools/check-privacy.py, commit, no attribution. Clean both boxes at the end.

Finish with .scratch/zombie-pulse/REVIEW.md: line 1 `land`, `land with follow-ups` or `do not land`; line 2
`reviewed head <sha>`; findings, fixes (commits), cost numbers, pictures checked, follow-ups. Commit it with
`git add -f`, last, and stop.
