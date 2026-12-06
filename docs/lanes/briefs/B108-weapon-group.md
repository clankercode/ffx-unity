# Lane B108 `weapon-group`: a character's weapon belongs to the character in avatars and outlines

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- how a weapon is drawn: it is its own actor, bound to its holder (`Actor.Parent` is the holder's slot;
  `ShowcaseMemory.Owner` in `Runtime/Setup/LoadingModel.cs` finds a party member's weapon that way, and
  `StateView3D` binds it to the holder's element, "what a weapon is bound to");
- `StateView3D.Renderers(slot, into)` (`Runtime/StateView3D.cs`): it returns only that slot's own model parts, so a
  held weapon is never included. Its callers: `UI/Battle/BattleTargetOutline.cs` (target outlines),
  `UI/BattleMenuView.cs` (body hover and click in battle), `Field/ClickToMove/TalkHoverOutline.cs` and
  `ClickToMoveController.cs` (field hover), `Look/GroundShadows/GroundShadowView.cs`,
  `Look/LiveLook/LiveLookWarmup.cs`, and two self-tests;
- the CTB avatars: `UI/Battle/BattlePortraits.cs` (it draws the battler's `ActorModel(slot).Parts` into the
  avatar canvas), `PortraitOutlineMask.cs`, `PortraitFraming.cs`, `PortraitElement.cs` (lanes B37, B87);
- lane B99 `click-props` (`lane/click-props`, under review, likely to land first): it adds
  `ClickToMoveMath.HolderOf(actors, slot)` and outlines "holder + props" on field hover. Read its diff
  (`git diff ffxu-dev...lane/click-props`) and build on the same rule instead of writing a second one.
- lane B85 `battle-menu-ux` (agy, in flight) rewrites the battle target outline's mask pass (true outlines: cloth,
  hidden parts, depth). Your change to the outline is only **which renderers** are outlined; keep it to the
  renderer list so the two merge cleanly, and merge `ffxu-dev` when B85 lands.

Write in English. One commit per step (or more).

## The bugs (owner, 2026-12-06)

> "in the CTB avatars, weapons are not drawn. we want to include them in the avatars and outline them there like
> part of the character."
>
> "when outlining characters, their weapons are not outlined (should be outlined as a group)"

## What to do

1. **One rule for "a body and what it holds".** A shared helper that, for a slot, returns the slot's own renderers
   plus those of every actor bound to it (weapons and other held props, following `Parent` chains), skipping
   hidden or disabled ones. Reuse B99's `HolderOf` (or move it somewhere shared both can use). Allocation-free per
   frame (reused lists).
2. **Outlines as a group:** battle target outlines, battle body hover, and field hover outline the character and
   its weapon as one shape (one outline around the union, not two outlines). Clicking or hovering the weapon picks
   its holder, as B99 does in the field.
3. **CTB avatars draw the weapon** with the character, in its current pose, and the avatar's outline goes around both
   (B87's outline mask). Check the framing still centres on the head and face: a long weapon (Wakka's ball is
   small, Auron's sword and Kimahri's lance are long) must not shrink or shift the face; let the weapon be cut by
   the avatar's edge rather than reframe.
4. Check the other callers of `Renderers`: ground shadows (blob shadows should still be one per character; a weapon
   that already casts its own must not double), live-look warmup. Change only those where the group is right, and
   say which.

## Saves

Developer saves with a battle party holding weapons (devsave 7 battles `--battle=8,0,4` and `--battle=3,0,0`;
find one with Auron or Kimahri if a developer save has them, and say which). The owner's save 69 (Sin's Fin, a party
with Lulu and Kimahri) is at `/data/projects/ffx-unity/.scratch/owner-2026-12-06/sin-fin-69/ffx_069-sin-fin`
(read-only: copy it into your own run folder for `--loadpack=`, never write or commit it, delete your copies when
done).

## Checks

- EditMode tests: the group helper (a holder with one weapon, a weapon bound to a weapon, a hidden weapon, a
  monster with no weapon) and the avatar framing with a long weapon.
- Live on x-left, both looks: pictures of the CTB bar with every party member's avatar showing their weapon and the
  outline around both; a target outline and a hover outline around a character with a long weapon; the field hover
  around a character holding a weapon or prop. Before and after.
- Cost: avatar redraw and outline pass before and after (main-thread work, render thread, GPU, mean and p95/p99).
- `tools/unity.sh check`, `tools/unity.sh test EditMode <your filter>`; the full suite and the sweep only if you
  change `StateView3D` (you likely do: say).

## When done

Write `.scratch/weapon-group/REPORT.md` in the worktree, first line `ready <sha>`: the cause, the rule, the pictures,
the cost, the EditMode totals. Commit it with `git add -f` as the last commit, and stop. A review follows (RULES).
