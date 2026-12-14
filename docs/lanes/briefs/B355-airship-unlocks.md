# B355 airship-unlocks: a Lua mod that helps with the airship's Search coordinates and passwords

Owner request 2026-12-14 15:54 (build 176, `hiku21`, Airship · Bridge): "let's add a plugin that gives you one or
more buttons on the airship main menu page (with 3 options) to unlock any/all of the discoverable areas (omega
ruins, GODHAND, etc)". Restated 2026-12-14 as "the plugin idea for the coordinate/pw helper on airship". Text copy
(no saves): `/data/projects/ffx-unity/.scratch/owner-2026-12-14-e/reports/2026-12-14_1554_hiku21/`.

## What is known

- The airship screen in `hiku21` is the game's own Flash menu (three options, then the destination list); FFXU
  draws its layers (B329 `docs/lanes/briefs/B329-airship-list-language.md`, B291's capture-helper report). B320's
  notes say a mod cannot draw inside that screen; a mod window can show over the room.
- The hidden destinations come from Search (map coordinates) and passwords typed on the airship's password screen
  (FFXU's name entry, `UI/NameEntryView.cs`, `NameEntryRules.cs`, "Enter Password").
- Mods: `docs/modding.md` (API 16 now): windows with buttons (`ffxu.ui.window`, `show = ...`), Esc › Mods actions
  and sections (`ffxu.menu.action`), and vetted cheats (`ffxu.cheats.*`, gated by `cheats = true` in `mod.toml`
  and Settings › Mods › "Allow cheat mods"). The bundled `grant-ap` mod is the pattern to follow.

## Do

1. A bundled Lua mod `airship-helper` (API 17 if you add calls):
   - **Helper (no cheat):** while the airship destination screen or password screen is up (and from Esc › Mods),
     a window lists every discoverable destination: found or not, and how to find it (its Search coordinates or
     that it needs a password). Read the found state from the save through a new read-only call.
   - **Unlocks (cheat-gated):** buttons to unlock one destination or all of them, refused with a reason when cheat
     mods are off, in battle, during a room change or a save. Put them where the owner asked (beside the airship
     menu's three options) if a window can sit there cleanly at 16:9 and 21:9; else in the same window.
2. Native: a new vetted `ffxu.cheats` call that sets the game's own "destination found" state the same way the game
   does when you find it (one log line and one toast per grant, applied at the frame boundary, like `grant_item`).
   Find the flags from the game's own code or the existing projects under `/data/projects/` (read-only); say where
   each one lives. Unlocking must give the same save state as finding it in play.
3. Nothing derived from the game in git: read destination names from the game's text at run time; keep only what
   is needed (ids, flag offsets) in code, and run `python3 -I tools/check-privacy.py`.
4. Tests that fail first: native tests for the flag writes and the refusals; EditMode tests for the mod (gating,
   one toast per grant, window shown only where it should be).

## Checks

- `tools/native.sh clippy`, `tools/native.sh test linux`; `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Modding|Airship|NameEntry|Cheat"`.
- Live on x-left (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-unlocks`), developer saves only (one with the
  airship; say which): the helper window on the airship screen, unlock one, unlock all, then fly to an unlocked
  destination; cheat mods off refuses. Both looks, 16:9 and 21:9 pictures. Look at the pictures yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/airship-unlocks tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Report

`.scratch/airship-unlocks/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; what the mod shows and where, the
flags and how you know, tests (fail before / pass after), pictures, and an owner-check line. Commit it last with
`git add -f`.
