# B374 yojimbo-pay: paying Yojimbo just dismisses him

Owner report 2026-12-15 01:18, build 183, Remastered, Sin · Sea of Sorrow battle (`/btlmap/sins/sins02_a/`), ×2:
"yojimbo pay gil thing doesn't work, using it just dismisses him". Read only the text, screenshot and log tail:
`/data/projects/ffx-unity/.scratch/owner-2026-12-15/reports/2026-12-15_0118_sins02_a/`. Never load or copy a
report's saves.

## What is known

- Yojimbo's Pay command opens the game's gil amount entry (a number-entry window), then he answers with an attack
  picked from the amount, his compatibility and the motivation. "Dismisses him" is what the game does when the
  amount is 0 or the entry is cancelled, so the likely class is: FFXU's battle menu or message view does not show
  or does not feed the game's number entry (digits, up/down, confirm), and a confirm or back press reaches the game
  as "0 / cancel". Other number entries (the in-battle Bribe amount, field gil prompts) may share the cause.
- FFXU draws battle menus (`Runtime/UI/BattleMenuView.cs`, B21/B84/B85) and message windows (`MessageView`,
  number-entry digit at B47 step 6). `CutsceneSkip`/`MessageSkip` treat mode bit `0x40` as a number entry.

## Do

1. Reproduce from a developer save with Yojimbo (Room Graph warp or `--battle=` with a party that has him; if no
   developer save has Yojimbo, make one with the dev tools and say how). Log what the game asks for and every
   input FFXU sends across one Pay.
2. Fix the class: every game number entry in battle (Pay, Bribe) and in the field shows its digits, takes keyboard,
   pad and mouse input to change them, and confirms the amount the player set; no press meant for FFXU's own menu
   reaches the game as confirm-0 or cancel. Census every number-entry use you can find (game message flags and
   commands), and say which you checked live.
3. Tests that fail first: the amount sent to the game equals the amount shown; a stray confirm does not send 0.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "BattleMenu|MessageView|NumberEntry|Bribe"` (adjust); native
  checks if you touch native.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/yojimbo-pay`, developer saves only: Pay 1, a mid amount and the
  max; Bribe once; a field gil prompt if one is reachable. Look at the pictures yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/yojimbo-pay tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Not this lane

- Yojimbo's attack odds or the game's battle rules.
