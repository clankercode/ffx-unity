# B145 reserve-pose: reserve party avatars in a battle idle, not a T-pose

Owner bug (2026-12-08 17:2x): "on the party swap screen in battle, there are avatars of the characters but they're
rendered in t-pose. They should have a proper pose at least, if not their idle battle animations or something
appropriate." In `docs/lanes/BACKLOG.md`.

## What is known

- B85 `battle-menu-ux` (597020bd) added 3D portraits for reserve members on the swap screen. Characters not in the
  battle have no game actor pose, so `StateView3D` stages them on `HiddenLayer` at y = -10000 and puts them in bind
  pose once (the reserve branch near `StateView3D.cs:1391`: `Bones.Invalidate()` then `Bones.Rest()`, tracked by
  `_reserveRestApplied`, `_portraitReserveSlots`). `BattlePortraits.AssignReserve` / `AimReserve`
  (`UI/Battle/BattlePortraits.cs`, about line 702) frame them; its comment notes the T-pose arms widen the box.
- The menu row is `ReserveRow` in `UI/BattleMenuView.cs` (about line 775) with a `PortraitElement`.
- Active party portraits show the live battle pose. Rule (memory "all 3D animation smooth"): every animated mesh is
  blended between updates, never stepped at 30 Hz.
- Character motions: B17 `character-pose` and B77 `pose-cost` (`BoneDriver`, the pose code in `StateView3D`), the
  exported motion sets per character (`chr-motions` import). B132 `anim-layer-spec` (`docs/`) describes the planned
  animation layer; don't build that layer here, use what exists.

## Do

1. Give each reserve portrait the character's own battle idle (the loop a party member plays while waiting for its
   turn), animated and blended between frames at any game speed. If a character has no battle idle in the exported
   motions, use its field idle, and only as a last resort a still idle frame; say which characters needed which.
2. Refit `AimReserve` framing for the idle pose, so reserve and active portraits sit at the same scale.
3. Cost: the idle runs only while the swap screen is open and only for shown rows; nothing per frame when closed.
4. Prove it: x-boss hidden (or x-left) battles with a full reserve (devsave with 7 members; `--battle=F,G,N`),
   pictures of the swap screen before/after in both looks and two frames apart (shows it animates), copied under
   `.scratch/reserve-pose/`; `BattleMenuUxSelfTest` and portrait self-tests PASS; cost with the swap screen open
   (main thread work, render, GPU: mean, p95/p99); `tools/unity.sh check`,
   `tools/unity.sh test EditMode "Portrait|BattleMenu"` (plus filters for code you touch; full suite once if you
   change `StateView3D`).

## When done

`.scratch/reserve-pose/REPORT.md`, first line `ready <sha>` (or `blocked <sha>`): which motion each character uses,
the fix, pictures, cost, files changed, tests run.
