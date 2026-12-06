review battle-hud: land with follow-ups
24c70c1b

# Review of B84 battle-hud (Opus high), 2026-12-06

Reviewed the lane head e580bd16 after merging `ffxu-dev`, then fixed what I found. The head with every fix is 24c70c1b.
Commits: 1 merge, 4 fixes and 1 test commit. Pictures and logs are in `.scratch/battle-hud/review/`.

## Merge (3c0c1d8e)

- `UserSettings.ApplyOverrides`: both lines kept, B84's `--ui-layout`/`--ui-width` and B101's `--dev-panel-scale`.
  Every field keeps its default, its load and its save.
- `AspectShotsTest`: both kept, B84's layout field in the log line (`{8}` = `SafeArea.CurrentLayout`) and B101's
  `CheckDevPanel` block for the devpanel, devpanel-compact and overlays scenes.
- The merge also broke one test that had no text conflict: B101's `DevPanelScaleTests` expected the 21:9 cap as the
  default. Fixed in c382d435 (below).
- The merge brought B80's native ABI v4, so I rebuilt and installed the plug-in before the Unity jobs.

## Findings and fixes (one commit each)

1. **e3eb1301: Esc shots wait for a lit, steady room.** This is the report's `esc` fade race on `--devsave=7`. It is the
   test's timing, not a game bug. The menu blur takes its still when the menu opens, and devsave 7's room was still
   fading in at that moment, so the menu showed a black background. The test now waits until the screen's mean light
   is at least 6 and changes by less than 1 between two looks 0.25 s apart, before it opens the menu. If the room never
   lights up, it fails with a message that says so. Players open the menu long after the fade, so the game itself is
   fine. After the fix, all 12 Esc runs passed with lit backgrounds.
2. **c382d435: the dev panel test names the 21:9 layout it means.** This is the merge break above.
   `DevPanelScaleTests` now calls `SafeArea.Fit(..., UiLayout.Box21x9)`, and a new assertion checks that Full width
   gives the full width.
3. **8473cbbb: a damage number keeps one anchor for its life.** `PlaceNumber` chose between the point over the body and
   the body-box anchor again on every frame. When a battle camera panned (bounds change as it moves), a number near the
   switch point could jump between the two, which the brief forbids. Each `Pop` now keeps its choice (`Anchor`, -1 means
   not chosen yet) until its battler, value, word or age resets it. The old signature still works through a local
   latch. New test: `ANumberKeepsItsAnchorWhileTheCameraPansItsPointOffScreen` (exact horizontal field of view).
4. **805d9eb6: no safe-area query each frame for numbers.** `Place()` called `Ui.Safe(_root)`, a UQuery, on every frame.
   It now uses `_safe.parent`, the same element, with no query.
5. **24c70c1b (test): placing a number allocates nothing.** New test `PlacementAllocatesNothingAndIsCheap`: 40000
   calls, 0 bytes allocated, 1.302 µs a call (editor). The renderer bounds walk reuses a warm `List`. There is no
   `GetComponentsInChildren` per frame.

## Read and not changed (fine)

- **Damage numbers.** `ViewportBox` clips the renderer bounds at the near plane and projects only the visible body.
- **Placement.** `PlaceNumber` picks the box for a huge target (the fin), for a point off screen, or for a point far
  from the body. A target behind the camera falls back to the box, then clamps. `ClampToSafe` keeps every number inside
  the safe rect at each layout. Party members and multi-hit or multi-target numbers go through the same path, one
  `Pop` each.
- **Live change.** Settings › Display › UI layout → `ApplyGraphics` → `SafeArea.SetLayout` → `RefreshAll` (a list
  of WeakReferences). It applies at once in the field and in battle.
- **Old settings.** `UiLayout` defaults to 0, which is Full width.
- **The command line doesn't persist.** `--ui-layout` writes the run settings only. `_prefs` keeps the saved value,
  and `uiLayoutPinned` keeps the row from writing the command-line value back unless the player changes it.
- **Menu role.** `PauseView`, `SaveLoadView`, `AnywhereLoadView`, `NameEntryView`, Settings and Welcome use the Menu
  role, so Wide HUD puts them in a 21:9 box while the HUD stays at the corners.
- **Nothing in battle relied on the 21:9 cap.** `BattleLayout`, the target window, submenus, CTB portraits and the
  results take their size from the safe area. `GearComparePane` (B80) uses its parent's safe width.

## Cost (x-left, `--exclusive`, battle 1920x1080, devsave 7 `--battle=6,0,0`, 20 s, mean/p95/p99 ms)

| Layout     | main-thread work      | render thread         | GPU                   | between frames (gap)  |
|------------|-----------------------|-----------------------|-----------------------|-----------------------|
| Full width | 2.871 / 3.182 / 3.588 | 0.887 / 1.121 / 1.166 | 2.217 / 2.611 / 2.633 | 3.222 / 3.623 / 3.976 |
| 21:9 box   | 2.861 / 3.208 / 3.581 | 0.908 / 1.133 / 1.188 | 2.221 / 2.612 / 2.634 | 3.234 / 3.646 / 4.065 |

The two options cost the same, within noise. Other programs used 0.7% of the GPU on average. Placing a number costs
1.3 µs a call and allocates 0 B.

## Checks

- `tools/unity.sh check`: exit 0.
- `tools/unity.sh test` (full EditMode): 1505 total, 1498 passed, 0 failed, 7 skipped (stamp
  `editmode-8f16f6313ca14fc4-5ac45ebdff94e486`). The player build had 0 errors.
- `--selftest-aspects`, battle, x-boss hidden: 8/8 PASS, every option in both looks, at 1440x1080 (4:3), 1920x1080
  (16:9), 2560x1080 (21:9), 3840x1080 (32:9) and 540x1080 (portrait), 0 sizes missed, 0 black. Safe rects:
  - Full width and Wide HUD: 32:9 → 0,0 2560x720 (corners); 21:9 → 0,0 1707x720.
  - 21:9 box: 32:9 → 440,0 1680x720; 21:9 → 13,0 1680x720.
  - 16:9 box: 32:9 → 640,0 1280x720; 21:9 → 213,0 1280x720.
  - Every option: 4:3 → 1280x960; 16:9 → 1280x720; portrait → 0,107 960x1707.
- `--selftest-aspects`, Esc menu: 12/12 PASS (8 runs: every option in both looks at the same sizes; 4 English owner runs). In Wide HUD the
  Esc panel sits in a centred 21:9 box at 32:9, and in Full width it spans the screen (build 060).
- Owner's save 69, the Sin's fin battle (copied to the x-boss run folder, deleted afterwards), Lulu's Thunder and
  Wakka's attack on the fin:
  - Remastered: PASS, `finNumbers=2 visible=2`.
  - Classic: PASS, `finNumbers=2 visible=2`.
  - In both looks, 230 (Thunder) and 108 (attack) show on the fin's body.
- Normal battle (devsave 7, `--battle=6,0,0`): PASS, `numbers=1 visible=1`.
- Sweep `tools/xleft.sh sweep 7 15 27` (x-left): 3/3 PASS, 3/3 exact map and update matches; median / worst mean RGB
  difference 6.904 / 9.466.

## Pictures for the owner (English, Remastered, 2560x1080 = 21:9 and 3840x1080 = 32:9)

In `.scratch/battle-hud/review/`, one folder per option and screen:

| Option     | Battle                                     | Esc menu                               |
|------------|--------------------------------------------|----------------------------------------|
| Full width | `owner-full-battle/battle-{2560,3840}x1080.png`     | `owner-full-esc/esc-{2560,3840}x1080.png`     |
| Wide HUD   | `owner-wide-hud-battle/battle-{2560,3840}x1080.png` | `owner-wide-hud-esc/esc-{2560,3840}x1080.png` |
| 21:9 box   | `owner-21x9-battle/battle-{2560,3840}x1080.png`     | `owner-21x9-esc/esc-{2560,3840}x1080.png`     |
| 16:9 box   | `owner-16x9-battle/battle-{2560,3840}x1080.png`     | `owner-16x9-esc/esc-{2560,3840}x1080.png`     |

More pictures:
- Save 69 fin: `sinfin-remastered/sinfin-{lulu-thunder,wakka-attack}-remastered.png` and
  `sinfin-classic/sinfin-{lulu-thunder,wakka-attack}-classic.png`.
- Normal battle: `normal-battle/normal-battle-damage-remastered.png`.
- Every option at all 5 sizes in both looks (Japanese text, round 2): `{full,wide-hud,21x9,16x9}-battle-{remastered,classic}/`
  and the `*-esc-*` folders.

## Follow-ups (not blocking)

1. **Garuda doesn't work for these self-tests.** `--battle=8,0,4` (the brief's normal battle) never reaches a command
   menu for `--selftest-aspects` or `--selftest-damage-numbers`, on x-boss and on x-left. Release 065 (no B84) does the
   same, so B84 didn't cause it. I used `--battle=6,0,0`, as `release.sh` does. Worth a look in its own lane, or
   update the briefs.
2. **Save 69 needs a long time budget.** Hidden on x-boss, the S.S. Liki movies before the fin battle take more than
   280 s. Use `--selftest-timeout=580` with a run timeout of 600.
3. **Self-tests default to Japanese** in a fresh run folder. Pass `--language=en` for pictures the owner will read.
4. **The game's "Key bindings are corrupt" tip** shows in every fresh run folder. In Full width and the 16:9 box, the
   Esc panel overlaps it. This is cosmetic, and Full width is unchanged from 060. The tip could move into the Menu box,
   or wait until the menu closes.
5. **Two hidden runs at once on x-boss:** tmc's launch lock refuses the second with exit 75. My scripts ran one at a
   time and retried. `xleft.sh` could retry on 75 itself.
6. **The black wedges on the S.S. Liki deck** in the save-69 pictures are also in the implementer's before and after
   pictures. B84 didn't cause them; they're a scene rendering issue to file separately.
7. **Build slot waits:** recorded in `.scratch/build-waits/battle-hud.md` in the main tree. Checks waited about 18 min
   behind tests and builds after the 17:45 hold, and a main-tree `sleep 60` holder held a slot.
