# B364 guard-targets: the Guard special lists only Auron as a target

Owner report 2026-12-14 10:15 (build 168, `mtgz02`, a battle; text only:
`/data/projects/ffx-unity/.scratch/owner-2026-12-14-c/reports/2026-12-14_1015_mtgz02/report.md`): "The 'guard' special
move only shows Auron in the list instead of the other party members."

## What is known

- Guard (Special) lets the user take hits for another party member: in the game its target list is the other live
  party members, not the user. The report has battler #2's command window open; Auron is likely the user.
- FFXU draws its own battle menus and target choice: `Runtime/UI/Battle*` (B21 battle-menus, B85 battle-menu-ux,
  B28 team targets); the target set may come from the game's command data (target flags) read natively.
- Find whether FFXU's target list builds the wrong set (self only / self-included), or passes the game's choice
  through wrongly. Fix the class: every command whose target is "one ally other than the user" (Guard, Sentinel is
  self, Cheer/Provoke-type differences), and check the other target kinds are right too.

## Do

1. Find the cause; say in the report which flag/field decides the target set and how you confirmed it (read-only from
   the game's command data and references `upstream/ffx-rust`, ff33 notes, `/data/projects/ffx-*`).
2. Guard's list shows the other live party members (not the user, not KO'd ones), and choosing one works.
3. EditMode tests that fail first: the target set for Guard and for each other target kind you touch.
4. One live run on a developer save in a battle with a Guard user: log the target list as text, pick a member,
   log the result.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Battle|Target"`; native clippy + tests if native changed.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/guard-targets` (developer saves only).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/guard-targets tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Not this lane

- Any change to what Guard does in the game's battle rules.
