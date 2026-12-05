# Lane B39 `first-person-turn`: in First person, the mouse turns the leader

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test box through `tools/xleft.sh`, commit messages without attribution lines).

## Why

The owner, 2026-12-05: "moving the camera with the mouse doesn't rotate the character; we should lock the character's
rotation to the mouse/camera view." (`docs/lanes/BACKLOG.md`, Operations: "First person: the mouse turns Tidus too".)

In First person the leader should face where the view looks, standing and walking. The model is hidden in First
person, so what matters is:
- where he walks;
- what he faces when he checks or talks to something (the game uses his heading for that);
- what he faces when the view goes back to Game or Third person.

## What FFXU does now (read it first)

`Runtime/Cameras/CameraModes.cs` (lane B26 ops-cameras, then B31 and B35):
- **First person** (`First`, about line 494) puts the camera at the leader's eye bone. `Look` turns `_yaw`/`_pitch`
  from the mouse or the right stick. The leader's renderers are hidden (`Hide`).
- **Walking:** the game steers the leader by its own camera's yaw. So in Third and First person, `GameInput.Turn`
  (`CameraMath.TurnFor`) rotates the arrows, d-pad and left stick from the view's frame into the game camera's before
  the game reads them. Walking forward therefore goes where the view looks. But **standing still, nothing turns
  him**: his heading stays wherever the last walk left it.
- `CameraMath.cs` holds the turn maths and has tests. Read the B26 brief
  (`docs/lanes/briefs/B26-ops-menu-and-cameras.md`) and `.scratch/landed/ops-cameras/` for what was proven.

## What to do

One commit each; stop after any step if the next turns out large, and say so in the report.

1. **Find how to turn him.**
   - Find the leader's heading in the game's state: the actor's rotation (ffx-rust, read-only:
     `upstream/ffx-rust/crates/`; the snapshot's actor fields).
   - Find how the game itself turns him: the walk code turns him towards the stick over a few updates.
   - Pick one of:
     - **(a) Steer the game.** Ask for a turn the way the game would take it. For example, hold a tiny stick
       deflection, below the walk threshold, in the view's direction while the view turns, if the game turns the
       actor without walking at that size.
     - **(b) Set the heading.** Hand the game a heading through a small native call. That needs a write to the
       actor's rotation on the frame boundary, as the native seams do (N1). Native writes are allowed only through
       the existing safe paths.
   - Prefer (a) if it works without a visible walk step. Say which you chose and why.
   - **The game's own camera and Game mode must be untouched:** the 3-save sweep stays exact.
2. **Build it.**
   - **Standing:** in First person, the leader's heading follows the view's yaw, smoothly. No turn while a menu, a
     message, a scene or a battle holds the control (`CameraModes` already suspends there).
   - **Walking forward:** he faces the view.
   - **Strafing** (left or right with the view still): pick the behaviour that reads best, either facing the walk or
     facing the view. Say which.
   - **Back to Game or Third person:** he keeps the heading he had.
   - **A setting row** if the owner might want it off: Settings › Controls, "First person turns the leader", on by
     default.
   - Tests for the maths.
3. **Live on the test box.**
   - **Save 7 (Besaid beach), First person:**
     - turn the view 90° and 180° while standing, then check something in front (a talk or a check in front of
       the view, not behind);
     - walk, then switch back to Game and Third: he faces where the view looked.
   - A self-check that fails loudly: `--selftest-ops-cameras` gains a stage, or a new flag. It stops in about 5 s
     when stuck (RULES).
   - Pictures from Third person after a First-person turn, and a 60 fps clip of the turn seen from Third person.

## Checks

- The 3-save sweep (7, 15, 27) stays exact at ×1 (Game mode, nothing changes).
- `--selftest-ops-cameras` still passes.
- Gates:
  - `tools/unity.sh check`;
  - `tools/unity.sh test` (EditMode, 0 failed);
  - native tests and clippy if native changed, and the plug-in's export count in the report.

## Files you own

- `Runtime/Cameras/` (`CameraModes.cs`, `CameraMath.cs`) and the turn bits of `GameInput.cs`;
- one Controls setting row;
- a small native call if you choose (b);
- your tests and self-test stage.

Other lanes now:
- smooth-3d: `StateView3D.cs` blending;
- ctb-portraits: battle avatars;
- the battle-polish review: `BattleMenuView.cs`, `BattleTargetOutline.cs`;
- foliage: `Runtime/Look/Foliage/`;
- rikku-goggles: `HiddenParts.cs`;
- shadows: lights and shadow casting;
- cloister-all: the cloister code;
- the Kiro sphere-grid job.

Don't edit their files. Merge `ffxu-dev` before you start and again before you say ready. Unity re-saves settings
assets during checks: restore them before committing (RULES).

## When done

Commit on `lane/first-person-turn`, then message the lead "ready first-person-turn <sha>" with:
- the way you chose (a or b) and why;
- what standing, walking, strafing and switching modes do;
- the pictures and the clip (paths);
- the checks with their numbers.
