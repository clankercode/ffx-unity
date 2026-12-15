# B432 smart-autobattle: a Smarter Autobattle mod that replaces the game's auto battle while F4 is on

Owner request 2026-12-16 (in chat), runner agy Gemini 4 Neon (high):

> a Smarter Autobattle plugin that lets you select preferred moves (eg. Rikku should use Mug instead of attack), and
> set up simple scripts (which could be like complex macros). it should also monitor battles and observe patterns so
> it can suggest things. If a suggestion engine is too hard upfront, we should at least monitor battles so we can go
> over them later. When the smarter autobattle plugin is on + autobattle is enabled (via F4) it can show a window with
> like the active script/macro/preferences and some controls/essentials. That window should be able to be dragged
> around. When active it should take over from the game's autobattle. In its default clean-slate state, it should
> replicate the normal autobattle behavior (but obviously the point is that the player customizes it), or we could
> have the default setup/config being that rikku prefers Mug, then attack. And wakka prefers to attack flyers first.
> And Auron prefers to attack armored fiends first. [...] But if the user deleted/deactivated those rules, then it
> would replicate normal autobattle. It should be mutually exclusive with normal autobattle, so the plugin entirely
> replaces the game's routines (still toggle via f4 for consistency and intuitiveness).

## What is known

- F4 auto battle is the game's flag `i32 0x0133d6e0` (== 1 on), read as `s.Boosters.AutoBattle`
  (`Api/GameStateApi.g.cs`, `BoosterView.cs`, `PauseView.cs` row "Auto battle"). Self-tests toggle it with
  `host.Tap(0x3e)`. The game's own auto-battle routine is in ffx-rust (`upstream/ffx-rust/crates/ffx-hook/src/ported/
  battle.rs` and `wp5*.rs`, read only): find where it picks the actor's command and target, and how to stop it
  choosing while the mod is in charge (the flag stays 1 so F4, the booster chip and the hidden battle UI behave as now).
- Battle reading already exists: battle menu (B21/B85 `BattleMenuView.cs`, command lists, targets, the confirm path
  FFXU already drives for click-to-target), Sensor/Scan (`sensor.rs`: flyer/armored flags and the like come from the
  monster record), CTB order (`CtbBar.cs`), the party (`BattleModel.cs`). Mods: Lua mod API (`docs/modding.md`,
  bundled mods under `StreamingAssets/mods/`, windows with `collapsible`/drag from earlier APIs, B409 report-drag for
  a draggable window). Mod API numbers: 27 B399 (landed), 28 B421, 29 B415, 30 B431; take **31** if a new API is needed.
- B411 auto-battle-results (queued) will skip results while auto battle is on; keep the two independent.

## Do

1. **Bundled mod "Smarter Autobattle"** (on by default or off: say which and why; not a cheat mod). While the mod is
   on and F4 auto battle is on, the mod alone picks every party turn: the game's own auto choice never runs that turn
   (mutually exclusive, no double action, no fight over the menu). Mod off, or F4 off: the game exactly as now.
2. **Rules engine, data not code:** per character an ordered list of rules (`when` condition → command + target
   preference), first match wins, then the fallback. The fallback with no rules reproduces the game's auto battle
   (same command and same target choice; prove it by side-by-side runs: same picks over the same battles, or a native
   unit test against the ported routine). Conditions to start: enemy is flying / armored / has an element weakness /
   HP below x%, ally HP below x%, command available (MP, Steal not yet taken). Actions: a command by its menu entry
   (Attack, Steal, Mug, a skill, a spell), item use, Defend; target picks (first, lowest HP, flyer, armored,
   specific enemy).
3. **Default rule set** (each one can be turned off or deleted; with all off it is plain auto battle): Rikku prefers
   Mug, then Attack (Mug only once she has it); Wakka attacks flyers first; Auron attacks armored fiends first.
4. **Scripts/macros:** simple sequences (e.g. "turn 1 Steal, then Attack") and the rules above, stored as a text file
   per profile in the mod's folder, editable in-game; Lua-side hooks so other mods can add conditions (grow the Lua
   API where it fits, RULES "Lua first").
5. **Window** while the mod and F4 are on in battle: the active profile, the rule that fired for the last action
   and the next pick, pause/step (hold the next pick), and a quick on/off per rule. Draggable, position kept,
   mouse/keys/pad, both looks, never over the command menu by default.
6. **Battle log:** every battle the mod ran (and, with a setting, battles under the game's auto battle) written as
   one JSON Lines file per session in the mod's data folder: turns, actor, command, target, damage, kills, steals,
   result. Battle stats on the Mods page (last 20 battles). A suggestion engine is a stretch: if done, only simple
   ones from the log ("Rikku's Steal failed 5 times on X", "Wakka missed flyers 0 times"), shown as suggestions, never
   applied unasked; otherwise say in REPORT.md what the log allows later.
7. Tests that fail first: rule matching and order, the fallback equals the game's pick, the handover (one choice per
   turn, F4 off mid-battle hands back at once, no input left held), log rows; 0 B/frame when idle.

## Added 2026-12-16: owner notes (also in the lane's `.scratch/smart-autobattle/OWNER-NOTE.md`)

1. "we can extend the plugin API as needed to support anything the plugin requires": a Lua mod on mod API 31; the
   native/C# side only adds tested API calls, documented in docs/modding.md.
2. "treasure chests we try to steal from first and don't attack them. we can change to a party member with steal if
   someone else doesn't have it. we shouldn't kill the last fiend while we can still steal from the chest." Default
   rules (each can be turned off): chest fiends get only Steal/Mug while they have something to steal (no attack,
   spell, item or group action that would hit them); swap in a reserve member who can steal when the actor can't;
   while a chest can still be stolen from, never kill the last other fiend (say how "would kill" is judged); normal
   rules once the chest is empty. Tests that fail first for each rule.

## Checks

- `tools/native.sh clippy` and `tools/native.sh test linux` if native changes; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Autobattle|BattleMenu|Booster|Modding|ModActions|Sensor|QuitCodes|SelfTestRetapGuard|FloatSortGuard|AllocationWindowsRuleTests|UiOrderTests"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/smart-autobattle`, developer saves only: a battle with Rikku,
  Wakka and Auron against a flyer and an armored fiend (the defaults fire), a battle with all rules off (same picks
  as the game's auto battle), F4 off mid-battle; stills of the window in both looks, dragged; the log file.

## Not this lane

- Changing what the game's auto battle does while the mod is off. Battle results skipping (B411).
