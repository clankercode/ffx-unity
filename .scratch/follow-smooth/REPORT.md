ready e03dd4cd

# B146 follow-smooth

**Cause.**
- Every battler follower was placed on per-update game data: the battle view's head point, or the actor's unblended position. Models and the camera are drawn blended at `GameStateView.Alpha`, so followers stepped at the game's rate (30 Hz, faster at ×2) and trailed the model.
- Damage numbers and hands cached their point at spawn time.
- The UI projected at order 100, sometimes before the camera moved.
- The game's head point is an offset in its bone's frame (`Ch_OptposGet`), so the offset turns with the bone. Carried rigidly, it still stepped up to 35 px in swings.

**Followers that stepped.** Lua follow windows and `ffxu.state.battlers[i].x/y` (ModRuntime.Screen2), damage numbers (BattleHudView pops), and target hands (BattleMenuView). Sensor has no 3D follower. The target outline and map markers were already smooth.

**Fix.** One shared point, `BattlerPoints.Head`:
- It takes the game's head point and moves it by its bone's move to where the bone is drawn this frame: `StateView3D.DrawnBone`, which is the posed Transform, so a ragdoll's own place counts.
- Without a drawn bone, the game bone is blended at alpha.
- The head's offset from its bone is blended between the last two updates.
- Fallback: 14 units over the drawn body (`DrawnPosition`).
- Damage numbers and hands re-place every frame from the drawn body.
- All followers project in `UiFollowers` (order 125), after the camera.
- `--follow-legacy` gives the old behaviour.
- docs/modding.md and docs/dev-tools.md updated.

**Error** (`--selftest-follow-smooth`, devsave 51, battle 34,0,4, 5 battlers, x-boss; px, held = frames the point stayed still while the head moved):

| step | before p99 / max / held | after p99 / max / held | frame-move p99 before → after |
|---|---|---|---|
| 90 fps ×1 | 15.4 / 25.0 / 479 | 0.00 / 1.3 / 0 | 11.1 → 1.2 |
| 90 fps ×2 | 15.8 / 50.9 / 272 | 0.09 / 3.1 / 0 | 15.9 → 9.2 |
| 144 fps ×1 | 14.2 / 21.5 / 511 | 0.00 / 0.8 / 0 | 8.4 → 0.8 |
| 144 fps ×2 | 10.5 / 92.8 / 827 | 0.00 / 6.3 / 0 | 9.8 → 4.2 |

- The truth point uses the same drawn bone as the fix.
- The frame-move column is independent of that: each frame's move against the drawn head bone's own move.

**Cost** (x-left, exclusive, 30 s uncapped, 6 labels; mean / p99 ms, before → after):

| measure | before | after |
|---|---|---|
| main-thread work minus waits | 2.203 / 5.803 | 2.234 / 5.817 |
| render thread | 0.815 / 1.472 | 0.814 / 1.405 |
| GPU | 2.238 / 3.149 | 2.244 / 3.186 |
| mods | 0.014 / 0.052 | 0.036 / 0.077 |

gpu-others was quiet (gnome-shell ≤1.1%).

**Clips** (x-left, 60 fps, ×2): `.scratch/follow-smooth/clip-before.mp4` and `clip-after.mp4`.

**Files.**
- New: BattlerPoints.cs, UiFollowers.cs, FollowSmoothSelfTest.cs, BattlerPointsTests.cs.
- Changed: StateView3D.cs (DrawnBone, `_posedFrame`), GameStateView.cs (FrameOf, DrawnPosition), ModRuntime.cs, BattleHudView.cs, BattleMenuView.cs, Ui.cs, docs/modding.md, docs/dev-tools.md.

**Tests.**
- `unity.sh check` ok.
- `BattlerPoints|Modding|BattleHud|BattleMenu|Sensor|StateView|GameStateView`: 105/105.
- Full EditMode after `git merge ffxu-dev`: 2075 total, 2065 passed, 0 failed, 10 skipped.
- Sweep 7 15 27: 3/3 exact.
- Both boxes cleaned.
