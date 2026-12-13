# B284 reserve-weapons: weapons on the battle switch portraits for reserve members

Owner bug report `2026-12-13_1401_kami00_a` (build 150, Remastered): "in the bottom left (party switch menu),
weapons are not drawn for the characters' avatars, but they should be (just like their in-battle avatars do)".
Read-only copy (report.md, screenshot.png, snapshot.txt) in
`/data/projects/ffx-unity/.scratch/owner-2026-12-13e/reports/2026-12-13_1401_kami00_a/` (leave its `last-save`
alone; developer saves only).

Lane B272 `battle-info` (landed; review `.scratch/landed/battle-info/REVIEW.md`, follow-up 1) found the cause: the
game never loads weapon actors for members who start a battle in reserve, so the switch portraits had nothing to
draw. The Triangle menu's party picker already shows reserve members with their gear: native
`party_picker.rs` `read_gear_model` (save weapon records, u16 at +0xc) and `PartyPickerStage.AssignGear`.

## Do

1. **Export reserve gear in battle.** The equipped weapon (and armour if the portrait shows it) model ids for every
   reserve member, read the same way `read_gear_model` does; share that reader, don't copy it. Read-only, on change.
2. **Draw it.** The switch portraits (bottom left) load and attach those models the way `PartyPickerStage.AssignGear`
   does (share the attach code where it fits), posed like the in-battle portraits' weapons, in both looks. Members
   swapped out mid-battle may still have live game actors: use one rule for every reserve member so a swapped-out
   member and a never-active one look the same.
3. **Live updates.** A member swapped in or out, a weapon changed in battle (if the game allows it), F7, leaving and
   entering battles: the right weapon every time, no leaked models.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Portrait|BattleMenu|ReserveIdle|PartyPicker"`; native
  `tools/native.sh clippy` and `tools/native.sh test` with a test of the reserve export.
- Pictures (developer saves with members in reserve, both looks, 16:9 and 21:9) of the switch list with every
  reserve member holding the right weapon, and one after a mid-battle swap. Look at them yourself.
- Cost: no per-frame allocation; models loaded once per battle (or on gear change), not per frame.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/reserve-weapons tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/reserve-weapons/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- the change, the pictures, the tests (each failing without its change), the cost, the sweep;
- an owner-check text.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched") and
  `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/reserve-weapons`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git; pictures stay in `.scratch/reserve-weapons/`.
  `upstream/`, ffx-rust and the game folder are read-only. No GPL/LGPL.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
