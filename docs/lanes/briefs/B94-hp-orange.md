# Lane B94 `hp-orange`: the party's HP turns orange below half (small task)

Read, in order:
- `docs/lanes/RULES.md` (follow it throughout; note "Lua first where it fits");
- `Runtime/UI/BattleHudView.cs` (the party panel: `Stat`, `Show`, `_low`, the `party-fill-low` class at 25%),
  `Runtime/UI/Resources/ffxu-battle.uss` (`.party-fill`, `.party-fill-low`, `.party-value-hp`, `.party-ko`);
- `docs/modding.md` and `Runtime/Modding/` (the Lua API; lane B91 `lua-api-2` is growing it now).

Write in English. One commit (or more).

## The task (owner, 2026-12-06)

> "in battle the party's HP number and bar should show orange when below 50%."

- In battle, a party member's **HP number and HP bar** turn orange when HP is below 50% of max HP (not at exactly
  50%). Today only the bar changes, and only at 25% or less (`party-fill-low`).
- Keep a third, stronger state for very low HP if it reads well (the game's own: HP at 25% or less shows yellow in
  the original menus): for example orange below 50% and a deeper red-orange at 25% or less. Say what you chose and
  why; the owner asked for orange below 50%, so that must hold.
- KO keeps its own colour (`.party-ko`), over the orange.
- The orange must be clearly readable on the panel in both looks and at every UI scale (check the contrast), and the
  same colour on the number and the bar.
- Only the classes change on a crossing (no per-frame allocation; `Show` already updates only on change).
- **Lua:** make the thresholds and colours readable from the battle UI's style values or a small config a Lua mod
  can set (`ffxu.ui` or whatever lane B91 adds), or say why it stays in C#/USS. Don't wait for B91: if its API isn't
  on `ffxu-dev` yet, keep it in USS and note the hook for later.

## Checks (small task: quick check only)

- `tools/unity.sh check`, `tools/unity.sh test` (an EditMode test for the thresholds: 100%, 50%, 49%, 25%, 0%, KO).
- One live picture in battle (developer save 7, `--battle=8,0,4`, or any developer battle where a member drops below
  half; say how you lowered HP), both looks. No sweep, no review round, no clip.

Lane B84 `battle-hud` (running) moves the battle HUD's layout; keep this change to the HP classes and the USS colours
so the two merge cleanly.

## When done

Write `.scratch/hp-orange/REPORT.md` in the worktree, first line `ready <sha>`: what changed, the colours and
thresholds, the picture paths, the EditMode totals. Commit it with `git add -f` as the last commit, and stop.
