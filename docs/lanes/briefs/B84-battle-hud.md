# Lane B84 `battle-hud`: damage numbers on far targets, and the battle UI across the whole width

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- `Runtime/UI/BattleHudView.cs` (the damage numbers: `Pop`, `Render`, `Place`, `ActorOf`);
- `Runtime/StateView3D.cs` (`BodyPoint`, where a battler's body is drawn);
- `Runtime/UI/Battle/BattleLayout.cs` (`battle-safe`, the battle's container) and `Runtime/UI/SafeArea.cs` (lane B11:
  the UI's safe area, 4:3..21:9, landed 7819de01);
- `Runtime/UI/BattleMenuView.cs` (the command window; how it is placed);
- `Runtime/UI/Battle/CtbBar.cs` (the turn order bar) and the party panel in `BattleHudView`;
- `.scratch/landed/viewport/REVIEW.md` (B11's review: what it moved into the safe area, and its pictures).

Write in English. Two separate parts, one commit each (or more), in this order.

## 1. Damage numbers on far or large targets (owner bug, 2026-12-06)

The owner, on their save 69:

> "when attacking sin's fin (which is far away) with lulu (thunder), the damage number isn't visible"
> "it also happens with wakkas attack"

So it is not one spell: on Sin's fin, the numbers don't show for spells or physical attacks.

- **The owner's save:** `.scratch/owner-2026-12-06/sin-fin-69/ffx_069-sin-fin` (read-only; copy it into your
  `--documents`/run folder, never write to it, never commit it), with their `Player-owner.log` from the session
  beside it. Load it with `--loadpack=<your copy>`. If it is on the field before the fight, walk into the battle;
  if it is in the battle, play a turn.
- **Find the cause first, with evidence (log lines or a probe), before fixing.** Candidates, not conclusions:
  - `ActorOf(s, n.Battler)` finds no actor for the fin (its index isn't one FFXU tracks: Sin's fin is a part of a
    multi-part boss), so `Render` skips the number;
  - `BodyPoint(a)` + 14 units up lands off screen, or behind the camera (`at.z <= 0` hides it), because the fin is
    far away and huge, or its model's place isn't its drawn body;
  - the number is placed on screen but outside the safe area or under other UI;
  - `n.Age < 1` / `Life` timing differs for this battle.
- **The fix:** every damage number the game produces shows on screen, at or near the body it hit. When the hit
  point is off screen or behind the camera, clamp it to the screen's edge (keep it inside the safe area's margins)
  rather than hiding it. Very large targets: place the number on the visible part of the body (the screen box of
  its renderers, as `BattleMenuView` does for body clicks), not a fixed 14 units above its ground point.
- **Checks:** an EditMode test for the placement rule (off screen, behind camera, huge bounds). Live on the owner's
  save 69, both looks: a picture of Lulu's Thunder and of Wakka's attack on the fin with the number visible, and a
  normal battle (developer save 7, `--battle=8,0,4` or the Besaid battle) showing numbers unchanged. Quick check
  only; no sweep needed unless you touch shared code.

## 2. The battle UI uses the whole width on widescreen (owner, 2026-12-06)

The owner, after lane B11 capped every screen to a centred 21:9 box:

> "uhh I want the battle menu to go wider on widescreen."

- In battle, the battle UI's container (`BattleLayout.Container`, `battle-safe`) spans the **full window width** at
  every landscape aspect, 16:9 up to 32:9: the turn order bar at the left edge, the party panel and command window
  at the right edge, the status line and Overdrive screens centred. Keep the vertical safe margins and B11's
  portrait behaviour (portrait and below 4:3 stay as B11 made them).
- Other screens (Esc menu, field menu, saves, welcome) keep B11's centred safe area. Only the battle's container
  changes.
- Check that nothing in battle relied on the 21:9 cap: the command window's submenus, the target window, the
  Overdrive screens, the results, the CTB bar's portraits and the damage numbers (part 1).
- If at 16:9 the layout differs from today's, say so with pictures. The owner may also have meant the command
  window should be wider at 16:9; don't change its width, but put a picture of it at 16:9 and 32:9 in the report
  so the owner can say.
- **Checks:** pictures of a battle at 16:9 (1920×1080), 21:9 (2560×1080) and 32:9 (3840×1080), and 4:3, before and
  after, in both looks (`--selftest-aspects` from B11 can take them: `AspectShotsTest.cs`, scene `battle`).
  `ViewportTests` still pass; add a test that the battle container is full width while other screens stay capped.

## When done

Write `.scratch/battle-hud/REPORT.md` in the worktree, first line `ready <sha>`:
- the cause of the missing numbers (with the evidence) and the fix;
- the pictures (paths) for both parts;
- the checks with their numbers (EditMode totals, live runs).

Commit it with `git add -f` as the last commit, and stop. A review follows (RULES).
