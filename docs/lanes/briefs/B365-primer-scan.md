# B365 primer-scan: Al Bhed primers from every save, have/missing list, a "grant all primers" cheat mod

Owner report 2026-12-14 13:36 (build 171, `hiku05`, a game menu; text only:
`/data/projects/ffx-unity/.scratch/owner-2026-12-14-d/reports/2026-12-14_1336_hiku05/report.md`): "al bhed
compilation spheres only go up to save slot 199. we should add an option to scan all saves and pull in all data from
any save we can (efficiently), so it's like a one click 'get all' instead of having to locate the save with the best
al bhed primer collection; and detect what the player doesn't have."

## What is known

- The game keeps the learned letters as 26 bits at `0x011307a0`, set by the primers (`docs/lanes/BACKLOG.md`, "Al
  Bhed shows as English"; ffx-rust `docs/formats/system.md`, `TOConvAlbhedWord`). Where these bits sit in a save
  file: find it read-only (ffx-rust save docs, `upstream/ffx-rust`, `/data/projects/ffx-*`), and say in the report
  how you confirmed it.
- The compilation sphere's merge runs through the save machine, states `0x15..0x1b`
  (`Runtime/UI/SaveLoadView.cs`, `MachineShowsScreen`), and its list stops at slot 199 (the game's own limit).
- FFXU already reads save lists (`Runtime/SelfTests/SaveTest.cs`, `SaveBooksTest.cs`, the Saves menu code) and
  has vetted cheat mods: B355 airship-unlocks (`ffxu.cheats.*`, `cheats = true` in `mod.toml`, Settings › Mods ›
  "Allow cheat mods"). The bundled `grant-ap` mod and B355's airship mod are the patterns to follow.

## Do

1. **Scan (read-only, no cheat):** a function that reads every save FFXU can see (all slots, not only 1..199, plus
   FFXU's own quick/auto saves), decodes the primer bits from each, and returns per save the letters known, and
   overall the union. Read only the bytes needed (no full decode of every save); off the main thread; time it on
   the developer save folder and say the number in the report.
2. **Show it:** on the compilation-sphere screen (and from Esc › Mods if that fits the B355 helper pattern better),
   an FFXU panel: primers you have now (from the snapshot's bits), the missing ones by number (Primer I-XXVI), and
   which save holds the most / which saves hold each missing one. All of them already known: say so plainly.
   Lua first: put the panel in a hot-reloadable Lua mod if the API allows; grow the API if needed.
3. **Grant (cheat-gated):** a vetted `ffxu.cheats` call that sets the union of the scanned bits (or all 26) the way
   the game's primer pickup does (the same bits, nothing else), refused with a reason when cheat mods are off, when
   no game is loaded, or outside the field/menu. A button "Learn all primers from my saves" and "Learn all 26".
   The native write must refuse when no game is loaded (see B363: native writes with no game are under suspicion).
4. Tests that fail first: the bit decode from a save buffer (none, some, all), the union across saves, the slot
   range beyond 199, the cheat refusals, and native tests for the write and its refusals.
5. One live run on a developer save (never an owner save) that has some primers: open the panel, grant, quick-save
   and reload; the letters stay learned and Al Bhed lines show the learned letters.

## Checks

- `tools/native.sh clippy`; `tools/native.sh test linux` (native changed); `tools/unity.sh check`;
  `tools/unity.sh test EditMode "Modding|Cheat|Primer|AlBhed|SaveLoad"`.
- Live with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/primer-scan` (developer saves only).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/primer-scan tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Not this lane

- Changing the game's own compilation-sphere list or its 199 limit; any other save data than the primer bits.
