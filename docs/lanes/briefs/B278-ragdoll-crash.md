# B278 ragdoll-crash: a hard crash in Physics.Simulate when a party member falls (urgent)

Found by the B265 `anima-crash` review (2026-12-13), on the owner's save from that crash. In the Remastered look at
×4, the player segfaulted (exit 139, no "game stopped" screen: the window just closes) when the third party member
was KO'd by Anima's Pain in Seymour's battle (map 80 `mcyt06`). The owner can hit this in the same fight.

The player log is copied to `/data/projects/ffx-unity/.scratch/ragdoll-crash/s3-rem-player.log` (crash at line 2544):

    ffx ragdolls: c006#5 (battler 5) falls at update 970: 15 bodies, ...
    ffx ragdolls: c003: 96 bones, 14 bodies ... c007: 106 bones ... m125: 206 bones, 15 bodies, size 96.3
    ffx ragdolls: c003#4 (battler 2) falls at update 1037: 14 bodies, ... holding w022#1, w077#7
    Caught fatal signal - signo:11 code:1 errno:0 addr:0xb8000000bb
    #4 UnityEngine.Physics:Simulate_Internal_Injected ... #6 UnityEngine.Physics:Simulate (single)
    #7 FFXU.Runtime.Battle.Ragdolls.RagdollDirector:After ... #9 FFXU.Runtime.StateView3D:LateUpdate ()

So the crash is inside PhysX, during the step right after the second fall, with a monster rig (m125, size 96.3) and
two weapons with rigid parts on the falling character. A native crash in PhysX usually comes from bad input that the
managed side let through: NaN/Inf or huge positions, rotations or velocities; a degenerate collider (zero or
negative size, a mesh collider with collapsed triangles); a joint linked to a destroyed or disabled body; a body
changed or destroyed during the step; or the scene's bounds. Find which.

## Do

1. **Reproduce.** The review's repro: the owner's save `ffx_284` +
   `--frames-battle=41,0,0 --frames-supercharge`, Remastered, ×4. The read-only copy is
   `/data/projects/ffx-unity/.scratch/owner-2026-12-13c/report-1610/last-save/ffx_284`. Copy it only to the test box's
   run folder, never into git, and delete the copies from both boxes when done. Try developer saves too
   (`docs/dev-tools.md`): any battle where two party members fall, with ×4 and monster rigs in the scene.
2. **Find the cause.** Add a debug check (behind a flag or `--ragdoll-verify`) that validates every body, collider and
   joint before each `Physics.Simulate` and logs the first bad value with its owner (character, bone, weapon part).
   Read the log of the crashing run. Check the rest of the class too: the monster rig, weapon rigid parts, the floor
   mesh (484 raised triangles), pushers following the game pose at ×4 (two steps an update), and teardown on a third
   fall, battle end and room change.
3. **Fix the class**, not this fall: whatever input can crash PhysX must be refused or repaired on the managed side
   (skip or clamp that body, log once) so that no game state can crash the player. If one rig can't be made safe,
   drop that ragdoll and let the game's own fall play.
4. **A crash guard test.** EditMode tests feeding the validator the bad shapes you found (NaN pose, zero-size
   collider, a joint to a destroyed body, a huge position); each fails without its fix. Also a stress self-test: many
   falls at ×4 in one battle (the `--frames-battle` tools or a self-test that KOs party members), no crash.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Ragdoll"`.
- Live: the repro above, run until Seymour's battle ends or the party is KO'd, both looks, ×1 and ×4, and at least two
  other battles with falls on developer saves. No crash, and the ragdolls still fall right (stills).
- Cost: the validator off costs nothing; any check left on in normal play costs ≤0.05 ms main-thread work.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ragdoll-crash tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/ragdoll-crash/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- the cause (the bad value and where it came from), the class of inputs now guarded, the change;
- the repro before and after, the other battles, the tests (each failing without its change), the sweep;
- an owner-check text.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched") and
  `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/ragdoll-crash`.
  - Developer saves, plus the one owner save named above (read-only source; copies only on the test boxes, deleted
    after). Never open `~/.config/unity3d/` or any other `.scratch/owner-*` save.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git; logs and pictures stay in `.scratch/ragdoll-crash/`.
  `upstream/`, ffx-rust and the game folder are read-only. No GPL/LGPL.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- You may use one subagent (Sonnet or Opus) if useful.
