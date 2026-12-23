# B614 mp-encounters: hold random battles, start one, and follow the host to a room (mod API 63)

Owner request, 2026-12-23: two-stage FFX multiplayer. Stage 1. Size M. Stack on `lane/mp-battle-drive` (B606). Common rules:
`.scratch/mp-plan/COMMON.md` in the main tree.

Why: a guest who follows a host must not run into battles of their own, a host must be able to hold a random battle until
the guests are told, and "follow the host" needs a jump to the host's room.

## What is known

- The design is `.scratch/mp-plan/PLAN.md` 2.8, row 63. The game's side is `native.md` 10: the switch is setBattleEnable
  0x00782f70 with g_BattleEnable 0x00c421cc; random battles roll in MsBattleEncountExe; story battles arrive at
  MsBattleLabelExe.
- The room jump exists (B66): `core/map_jump.rs`, `RequestMapJump` and `MapJumpRefusal` in C#, with its refusals and its live
  gate. The Lua call is a wrapper and a permission rule, not a second jump.
- Zones, formations and weights are in C# already: `EncounterMapTracker.cs` and `FfxGame.Content.cs`.
- FFXU may already have its own way to switch encounters off, and a dev one ("No encounters"). Find them all first: two
  owners of one switch is the likely fault here.
- B611 `mp-battle-api` adds the `shared_battle` manifest key at the same time. Whoever is second takes the other's version;
  agree on one parser (`ModManifest.cs`), with the same refusal text.

## Do, one commit each, test first

1. `ffxu.encounters.enabled()`, read only, no gate. Then `.set(on)`, gate `shared_battle`: the old value comes back when the mod
   stops, fails or reloads, and when mods are switched off. A script that sets the switch meanwhile wins: remember what the
   GAME wants, not what was there at the start.
2. `.hold(on)` and the event `encounter_roll`: a random battle about to start is held and the mod is told. A hold has a limit
   (say which, about 8 s as on the desktop) and then the battle starts by itself. Story battles are never held or dropped.
3. `.zone(room)`: formations and weights, read only.
4. `ffxu.field.warp(room, entrance)`, gate `shared_battle`: only where the existing gate allows it, and with its reason on a
   refusal. Rooms 23, 348, 349 and 399 are refused.
5. `bs.begin(label, first_strike)` belongs to `ffxu.battle_sync`: leave the native part ready and let B611 expose it.
6. `docs/modding.md`, section "API version 63", between 62 and 65, with an example that a test runs.

## Rules that must hold

- A mod that dies can never leave the player without random battles, or stuck in a held one. One test for each way out.
- Peer data chooses the room and the label: check both natively against the game's own tables.
- A warp never happens in a battle, a scene, a menu, a load or a dialog, and never on its own: the mod must be answering its
  player's choice. Say so in the docs.

## Checks

`tools/native.sh` build, install, test, clippy; `tools/unity.sh check`; EditMode `ModEncounters|ModManifest|Modding` and the
guards. One hidden live run with a developer save: encounters off for a walk, on again after the mod is stopped, one held
battle that starts by itself, one warp and one refused warp. Keep the log lines.

## Not this lane

Plugin Lua, following a host by itself, party or story-flag changes.
