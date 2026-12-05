# Lane B33 `cloister-skip`: skip a Cloister of Trials, with or without its Destruction Sphere prize

Read `docs/lanes/RULES.md` first; its rules apply here (the hard rules, the worktree, the build lock, players only on
the test box through `tools/xleft.sh`, commit messages without attribution lines).

## Why

The owner, 2026-12-05: "the ffx-wasm project has implemented a cloister skip feature that we should port to ffx-unity.
At each cloister, we should give the user a choice: 1. complete trial + destruction sphere 2. complete trial only 3. do
it manually. You can pick better names for the options."

**Simplest working version first.** A plain panel and a skip that ends in the right place beats a pretty one.

## The choice

When the player enters an unfinished Cloister of Trials and has had control for about half a second, FFXU shows a
small panel, titled "Cloister of Trials", with three choices:

1. **Skip it + Destruction Sphere** (the owner's wording, 2026-12-05): the trial is completed for you and the hidden chest is
   opened, so you get its reward.
2. **Skip it**: the trial is completed for you; the hidden chest stays closed, and you can come back for it.
3. **Play it myself**: the panel closes for this visit and nothing changes.

The panel doesn't pause the game: the player can walk on and answer later, and Esc or the mouse's back button
dismisses it like choice 3. Mouse, keyboard and pad all work (the cursor-menus rules: arrows or D-pad move, confirm
picks, the mouse hovers and clicks). A setting in Settings › Gameplay, "Cloister of Trials", picks Ask (the default)
or Off. Where a cloister's prize can't be taken yet (see below), choice 1 is greyed with the reason, as other greyed
rows are.

## How ffx-wasm does it (port the facts, not the code)

ffx-wasm's "Perfect Skips" P4 (the lead gives you the source path in your prompt; read it, don't copy it). In short:

- **The trial rooms and their done story value** (room → the story value once the trial is done): Besaid 122 → 164,
  Kilika 108 → 344, Djose 214 → 998, Macalania 239 → 1550, Bevelle 306 → 2145, Zanarkand 320 → 2775. "In an
  unfinished trial" = the current room is one of these, the map number agrees, and the story value is below the done
  value.
- **The skip runs the trial's own completion entries**, requested the way the script's own `req` does:
  `AtelRegistSignal(from 0xffff, to worker, kind 0, level 1, entry)` (`0x0086e990`, cdecl; ffx-rust has it ported as
  `ffx_script::vm::bridge::signal::atel_regist_signal`). One step at a time: request the entry, wait until the story
  value reads the step's done value (when the step has one), then the next. Steps per trial
  `[worker, entry, story it leaves]`:
  - Besaid `[30, 5, 164]`
  - Kilika `[37, 4, none]`
  - Djose `[6, 6, 998]`, then `[66, 4, none]`
  - Macalania `[35, 4, 1550]`, then `[45, 4, none]`
  - Bevelle `[56, 4, none]`
  - Zanarkand `[39, 46, 2775]`, then `[33, 2, none]`
  The last step fades and changes the map: the skip is done when the room changes.
- **The Destruction Sphere prize (choice 1) comes first**: request the chest's own check entry at level 2, as a
  check press does (`AtelRegistSignal(0, worker, 0, 2, entry)`). The game then gives the reward with its own window,
  and the entry sets the chest's opened bit, as a real opening does. Wait for that bit, then go on with the steps.
  Chests and their bits (the save data at the room pair `0x0112ca90` + `0xc5c`):
  - Besaid worker 16 entry 2, bit 0 (`& 1`)
  - Bevelle worker 16 entry 8, bit 4 (`& 16`; item `0x2055`)
  - Zanarkand worker 32 entry 2, bit 5 (`& 32`)
  - Kilika, Djose, Macalania: none found yet. Choice 1 is greyed there ("this cloister's prize can't be taken by the
    skip yet; it stays for you"). Finding them is a stretch goal (step 4).
  Ask for the chest once per room visit; if it hasn't opened 20 s after the request ran, stop waiting and give the
  player control back (the request stays, it isn't sent again).
- **A stall fallback for two trials only**, each with a known stuck state: Besaid (worker 0 waits forever in entry 53,
  level 3, at pc `+0x9d8`: Tidus's ride up needs the pedestal state the puzzle builds) and Zanarkand (the story stays
  exactly 2767 and worker 39 never starts entry 46). When nothing has moved for 8 s of game time AND that exact state
  holds, finish the trial's last writes: set the story value (Besaid 164, Zanarkand 2785) and call
  `TkSetEventJump(map, entrance)` (`0x0088ea60`; Besaid → 103, 0; Zanarkand → 318, 0). Besaid also sets the fade
  bytes at room pair + `0x11`/`0x12` to 0, 0. Trials without a known stuck state never use the fallback: they wait.
- **Only act when it's safe**: the event's controller is current, no map jump pending (`0x0133084c`), no battle
  (`0x0112a8e0`, `0x0112a8e2`), no menu (`0x01340824`), not paused (`0x01340828`), no Esc menu, and the same room and
  event as when the skip started. While it runs: message boxes are confirmed as the cutscene skip does, a choice
  window or a battle stops it (the player's), leaving the room ends it, and it runs at the cutscene skip's top
  speed, with the player's speed restored after.

FFXU's own seams: `Runtime/UI/CutsceneSkip.cs` (the speed, the confirms, the stop rules: reuse its rules, don't copy
them); `ffxu_request_battle` in `native/ffx-unity-core/src/abi/core.rs` (how a request, ffx-host's
`requests::Request`, reaches the game thread); `ffxu_selfcheck_full_gauge` and `battle.rs`
`fill_gauge_for_self_check` (a game-memory write made on the game thread); and `native/ffx-unity-core/src/overdrive.rs`
(the pattern for a small native record read each update). Any game call or memory write happens on the game's thread at an update
boundary, never from Unity's thread.

## What to do

One commit each; stop after any step if the next turns out large, and say so in the report.

1. **Native.** A record read each update: in a trial room, unfinished (yes/no and which), the chest's opened bit, and
   the skip's state. A request that runs one completion step or the chest request, checked against the safe rules
   when it runs (not only when queued). The stall fallback for Besaid and Zanarkand. Tests for the room table, the
   step order and the safe rules.
2. **The panel and the setting.** The three choices as above, shown once per visit; the skip's progress as one short
   line ("Skipping the trial…", "Opening the Destruction Sphere chest…"), and what happened at the end ("Trial
   skipped", "Prize taken: <item>", or why it stopped). EditMode tests for when the panel shows and the greyed row.
3. **Live on the test box.** Besaid first: the owner's saves `.scratch/owner-2026-12-04/cloister/ffx_007-before-cloister`
   and `ffx_008-in-cloister` (main tree, read-only; copy to your lane's x-left folder, `--loadpack`, delete the copies
   after). Run each choice from a fresh load: choice 1 ends in the next room with the prize in the inventory and the
   chest's bit set; choice 2 ends there with the bit clear; choice 3 changes nothing. Then any other cloister a
   developer save reaches (look for saves in rooms 108, 214, 239, 306, 320 with `--list-devsaves` or the sweep's data).
   Pictures of the panel and of each end, and a 60 fps clip of one skip.
4. **Stretch:** the chests of Kilika, Djose and Macalania (their workers and entries, by reading the room's script with
   ffx-rust's tools). Only add one you have seen work live.

## Checks

- The 3-save sweep (7, 15, 27) stays exact at ×1: with the setting on, nothing runs outside a cloister.
- Gates before you say ready: `tools/native.sh test`, `tools/native.sh clippy`, `tools/unity.sh check`,
  `tools/unity.sh test` (EditMode, 0 failed).

## Files you own

A new `native/ffx-unity-core/src/cloister.rs` and its ABI wiring, new files under `Runtime/UI/Cloister/`, the setting
(in the settings files, one row), the panel's hook into the field UI, and your tests. `CutsceneSkip.cs`: read it and
call it; change it only to share a rule, and keep that change small. Merge `ffxu-dev` before you start and again
before you say ready. Unity re-saves settings assets during checks: restore them before committing (RULES).

## When done

Commit on `lane/cloister-skip` (one commit per step), then write `.scratch/cloister-skip/REPORT.md` in your worktree:
what you changed (files), each step's checks with their numbers, the pictures and clip paths, what each choice did
live, and anything left over. Write the report last: the lead's watcher wakes on it. The lead reviews and lands it.
