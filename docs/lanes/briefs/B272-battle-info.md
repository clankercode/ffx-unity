# B272 battle-info: what the battle UI should show (buffs, enemy overdrive, switch portraits, mod HP bars)

Owner bug reports from builds 150-151 (Remastered, 3440×1440, 2026-12-13). Read-only copies (report.md,
screenshot.png, snapshot.txt, player-log-tail.txt, last-save/) are in
`/data/projects/ffx-unity/.scratch/owner-2026-12-13e/reports/<name>/`.

1. `2026-12-13_1602_mcyt06`: "When targeting both party and enemies, things like protect, shell,
   nul{blaze,tide,shock,frost}, etc, should be visible somewhere (indicating they're applied to the character)"
2. `2026-12-13_1607_mcyt06`: "if anima has an overdrive bar here, it should be shown to the player. there are a few
   fights where an overdrive bar for the opponent is shown and we need to ensure we show it."
3. `2026-12-13_1401_kami00_a`: "in the bottom left (party switch menu), weapons are not drawn for the characters'
   avatars, but they should be (just like their in-battle avatars do)"
4. `2026-12-13_1703_maca02`: "in battle, enemy health bars can be drawn on the screen even when the enemies are not
   visible, eg when the camera is focused on the party. the health bars are provided by Encounters Counter plugin."

## Do

1. **Statuses while aiming (1).** While a target is being picked (party or enemy), show the target's lasting statuses
   (Protect, Shell, Reflect, NulBlaze/NulTide/NulShock/NulFrost, Haste, Slow, Regen, poison and the rest the game
   keeps), as small icons or short tags beside the target's name or HP in FFXU's battle UI. Read them where the game
   keeps them (the battle actor's status fields; `upstream/ffx-rust/docs/formats/battle.md`), not from a guess.
   Original icons or text tags only, no game art. Also expose them to Lua (`statuses` on each battler, the next API
   version after the one B270 `ronso-hint` adds; coordinate by merging `ffxu-dev` before you start the API part).
2. **Enemy overdrive bar (2).** Find the fights where the game shows an enemy's overdrive gauge (Seymour's Anima at
   mcyt06; search the battle formats and scripts for the gauge flag) and show it in FFXU's enemy HP window when the game
   does, never otherwise. Fix the class: every such fight.
3. **Switch portraits (3).** The party-switch list (bottom left) draws the members without their weapons; the battle
   HUD portraits draw them with. Use the same portrait path (gear included) for the switch list, and check every other
   list that draws a member portrait.
4. **Encounters mod HP bars (4).** The bundled `encounters` mod draws an enemy's HP bar where its head was even when it
   isn't in view. Hide the bar while the enemy is off screen (`x`, `y` nil) or hidden by the camera, in the mod; if the
   API reports a stale position, fix the API (`ffxu.state.battlers`), so every mod gets it right.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "<the touched classes>"`; native checks if native changes.
- Live, developer saves with `--battle=` (`docs/dev-tools.md`); for Anima's gauge, the owner's read-only save in
  `2026-12-13_1607_mcyt06/last-save/` if no developer save reaches it (copy only to the test box run folder, never
  into git, delete the copies from both boxes when done). Pictures, cropped and zoomed: a buffed target while aiming;
  the enemy gauge; the switch list with weapons; a party-camera shot with no enemy bars.
- Cost: main-thread work and GC a frame in one battle before and after.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-info tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/battle-info/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- then, per item: the cause or the source read, the change, the pictures;
- the tests, each failing without its change;
- the cost and the sweep;
- an owner-check text per item.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "Lua first, grow
  the API", "frame time is work") and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/battle-info`.
  - Developer saves, plus the owner save named above (read-only source; copies only on the test boxes, deleted after).
    Never open `~/.config/unity3d/` or any other `.scratch/owner-*` save.
  - `--exclusive` runs last at most 300 s and are windowed only.
  - Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
- **Processes:** never use `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs
  run in the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git; pictures and logs stay in `.scratch/battle-info/`.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
