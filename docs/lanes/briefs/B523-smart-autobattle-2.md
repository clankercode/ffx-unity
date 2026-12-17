# B523 smart-autobattle-2: no budget stop, auto-revive, smarter default profile

Owner reports, build 231/234, Remastered. Read only their text, screenshots, `map.png` and `snapshot.txt`; never load or copy a report's saves.

1. `.scratch/owner-2026-12-17e/reports/2026-12-17_2251_nagi05/` (nagi05, build 234): "smarter autobattle died". Screenshot: Mods page, Smarter
   Autobattle "Error · Last error: took too long and was stopped; see Mods › Logs (key: over its 4 ms budget)".
2. `.scratch/owner-2026-12-17e/reports/2026-12-17_2139_bika03_b/` (battle): "for autobattle plugin, we should have a parameter for whether to revive
   party members (default yes). in the Battle UI it should be a checkbox. Like in this case, i needed to disable it
   before finishing to revive auron."
3. `.scratch/owner-2026-12-17e/reports/2026-12-17_2140_bika03_b/`: "it should use phoenix downs by default, only using the Life spell after that (or
   if it costs 1 MP). that level of detail shouldn't be shown in the inbattle UI btw ... when editing the script we
   can have an autorevive routine/function type thing (... like a standard library for constructing battle routines).
   Anyway yeah in the battle UI it can just show as like an autorevive boolean parameter."
4. `.scratch/owner-2026-12-17e/reports/2026-12-17_1933_kami03/`: "improve default autobattle profile script: if fighting malboro, get someone to cast
   provoke (tidus has it for me, but we might need to swap to tidus or whichever character); if fighting Demonolith:
   use silence buster before any physical attacks to prevent pharoes curse counterattack. in general we want to
   support kinda complex an nuanced scripts like this."
5. `.scratch/owner-2026-12-17e/reports/2026-12-17_1947_kami00_a/` (battle): "make a special case for Qactuars with first rule being
   mug-before-attacking. We should have a little battle solver that tries to optimizing things, in this sort of case,
   hastaga can help if there's like 3 qactuars + switching party members; we don't want them to run away".

## What is known

- Mod `StreamingAssets/mods/smart-autobattle/` (B432, B411; `lib/rules.lua`, `lib/ui.lua`). B464 autobattle-editor
  (in flight) adds a profile manager, a rule editor and a flowchart: **merge ffxu-dev after B464 lands** and build on
  it; don't start the editor parts again.
- The 4 ms stop is `ModHost.EventBudgetMs` (`Runtime/Modding/ModHost.cs:121`). Find which call ran over (log lines in
  `player-log-tail.txt`), and make the rule pass cheap (cache per battle, no per-event table building). A rule
  evaluation must never cost more than ~1 ms; add a test that times the worst profile on a big battle state.
- Owner-named rules use the game's own names and ids (Malboro, Demonolith "Pharaoh's Curse", Qactuar; Provoke,
  Silence Buster, Mug, Hastega, Phoenix Down, Life). Swapping in a party member who has the ability is a rule action.

## Do (tests first)

1. Fix the budget stop (the class: any profile on any battle stays under budget).
2. An "Auto-revive" checkbox in the battle UI (default on). The routine lives in a small shared library
   (`lib/std.lua` or similar) that profiles call: Phoenix Down first, then Life when no Downs or when Life costs 1 MP.
3. Default-profile rules: Malboro → Provoke (swap in who has it); Demonolith → Silence Buster before any physical
   attack; Qactuar → Mug before attacking, Hastega when 3+, keep them from fleeing. Each rule a tested case.
4. Write "capture-weapon swap when a fiend still needs capturing" as a BACKLOG idea (owner: later, low priority).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "SmartAutobattle|AutoBattle|Modding|LuaApi|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live battle self-tests on developer saves (one with a KO'd member), stills of the checkbox, both looks:
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/smart-autobattle-2`.
