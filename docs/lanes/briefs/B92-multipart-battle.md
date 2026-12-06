# Lane B92 `multipart-battle`: every foe in the target list, and avatars for every foe on the CTB bar

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; you work in your own worktree);
- the battle UI: `Runtime/UI/BattleMenuView.cs` (the target list `_targets`, `_targetIds`, `_targetNames`, `Aim`),
  `Runtime/UI/Battle/BattleData.cs` (`Name`, `Letter`, `Letters`, `FiendLetters`), `BattleModel.cs`, `CtbBar.cs`
  (rows, `e.Initial`, `e.Letter`, `_portraits.Assign`), `BattlePortraits.cs` (cells, `Assign`, framing, `Render`),
  `PortraitFraming.cs` (lane B37: framing by body shape, "humanoid" for Sinspawn Echuilles);
- the game's own battle view on the native side (`BattleView`, the FXBV header, the target record
  `Menus.BattleTarget`: `Open`, `Side`, `Mask`, `Switchable`), and `--aim-trace`.

Write in English. One commit per step (or more).

## The bugs (owner, 2026-12-06)

> "the fight with sinspawn echuilles: in the command window for attack > target, it only lists echuilles in the list
> even though there are other sinscale A-D there too. map 282 ... Also sinscales aren't rendered properly in the CTB
> bar. They just show as 'S' (with A,B,C,D)"

1. **The target list.** In the Echuilles fight (map 282, Sinspawn Echuilles with Sinscales A-D), Attack › target
   lists only Echuilles. Every foe the game lets you aim at must be in the list, in the game's order, each with its
   name and letter (Sinscale A, B, C, D), and choosing a row aims the game's cursor there (the game's own target
   record; FFXU never picks a target the game doesn't allow). Find the cause with evidence first (`--aim-trace`,
   the target mask, the battler indexes of the Sinscales, which list builds the rows): candidates, not
   conclusions: the Sinscales spawn mid-battle and the list is built once; their indexes fall outside a range the
   list assumes (multi-part bosses, like Sin's fin, use other slots); the mask filter drops them; the list follows
   the game's cursor group instead of the side.
2. **The CTB bar's avatars.** The Sinscales show a letter "S" (the initial fallback, `e.Initial`) plus A-D instead
   of their picture. Find why their portrait cell never becomes ready (no model or actor for that battler index yet,
   a spawn after the battle started, a framing that rejects the body, more foes than cells). Every foe on the bar gets
   its live avatar, as other fiends do; the initial stays only as the fallback while the picture loads (say how long).
3. Check the other multi-part and spawning fights you can reach the same way (Sin's fin and its Sinscales on save 69
   before the Echuilles; any developer save with a boss that adds foes, e.g. Klikk, Tros, Sinspawn Geneaux's
   tentacles if reachable): the list and the bar show every foe.

## Saves

- The owner's save 69 is at `/data/projects/ffx-unity/.scratch/owner-2026-12-06/sin-fin-69/ffx_069-sin-fin`
  (read-only; copy it into your own run folder for `--loadpack=`, never write or commit it, delete your copies when
  done). It is at Sin's fin; the Echuilles fight comes right after it. The owner: "probably just do that debug to get
  there quickly": win Sin's fin with a developer shortcut. If FFXU has none, add a small developer-only one (for
  example `--battle-win` or an F12 panel button "Win this battle" that ends the battle as a win through the game's
  own end-of-battle path, never by writing HP to 0 in a way the game can't produce), behind the developer build flag,
  documented in `docs/dev-tools.md`. Or find the Echuilles formation's `--battle=F,G,N` and start it directly from a
  save on the boat (say which you used and why).
- Developer saves for the rest.

## Lua (RULES: "Lua first where it fits")

Expose the battle's foe list to Lua if lane B91 `lua-api-2` hasn't landed it yet (`ffxu.state` battlers with name,
letter and index), or say why it stays in C#.

## Checks

- EditMode tests: the list includes battlers added mid-battle and parts of multi-part bosses; the CTB fallback rule.
- Live (x-left windowed or x-boss hidden), both looks: pictures of the Attack › target list with Echuilles and
  Sinscales A-D, and of the CTB bar with every Sinscale's avatar; aiming at each Sinscale from the list hits that
  Sinscale (log lines). Same for Sin's fin.
- `tools/unity.sh check`, `tools/unity.sh test`. The 3-save sweep only if you touch shared code outside
  `Runtime/UI/` (say).

Lanes B84 `battle-hud`, B85 `battle-menu-ux` and B87 `portrait-outline` are running and also touch the battle UI
(B85 the target outline and picking, B87 the avatar outline, B84 the HUD layout): keep changes small and local,
merge `ffxu-dev` often, keep both sides of any conflict.

## When done

Write `.scratch/multipart-battle/REPORT.md` in the worktree, first line `ready <sha>`: each cause (with evidence),
the fixes, the pictures (paths), how you reached the Echuilles fight, the EditMode totals. Commit it with `git add -f`
as the last commit, and stop. A review follows (RULES).
