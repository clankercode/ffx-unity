# B286 settings-guard: say who changed the real settings during an EditMode run

Lane B125 `test-isolation` points every EditMode test at a temp data folder and hashes the machine's real data
folder before and after (`Tests/EditMode/RealDataIsolation.cs`, `RealDataSnapshot`). Two post-land runs on
2026-12-13 tripped it:

- B272: `ModdingTests.NativeCapsStopPatternDos` failed in its TearDown with "a test changed the machine's real
  settings files" (the real `settings.json` hash changed mid-run). A re-run passed 185/185.
- B282 + B285: the run-level check came back Inconclusive: "the real data folder changed while a live FFXU player
  was writing it (Player.log written at 12:47:04 UTC)".

Both checks already turn a change into Inconclusive when `RealDataSnapshot.LivePlayerSince` sees a live player, so in
the B272 run either no player wrote `Player.log` in the window or something else wrote `settings.json`.

## Do

1. **Find the writers.** List every code path that writes the real data folder's settings files (`UserSettings`
   saves, the settings file's own writers, `GameSettingsIni`, keys, LiveLook, mods), and which of them can run in a
   player without a fresh `Player.log` line in the same second (for example a save on focus loss, quit or a timer).
   Read the two failing runs' result XML and Unity logs if they still exist (`.scratch/postland/battle-info*.log`,
   `.scratch/unity-EditMode.*.xml`); say what you can and can't tell from them.
2. **Tell the truth in the message.** When a real settings file changes, the failure or Inconclusive names the file,
   its old and new size and modification time, and whether a live player was seen (and its log time), so the next
   trip says who did it. A test can still never write the real folder: keep the hard failure when a test did it.
3. **Fix the class.** If a player can write settings with no log line in the window, make the live-player test catch
   it (for example: any FFXU player process running that uses the real data folder, or the settings file's own
   write time against the player's start), without reading other users' processes beyond what is needed.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "RealData|Isolation|UserSettings|Modding"`. Tests for the new
  message and for the live-player rule (a fake data folder with a fresh settings write and no log line), each failing
  without its change.
- No players or sweep needed; never start a player on the real data folder.

## Report

`.scratch/settings-guard/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; the writers found, what the two runs
show, the change, the tests (each failing without its change), and a short note for the owner if their own game
running during tests is the likely cause. Commit it with `git add -f` last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- Work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Never open, copy or change `~/.config/unity3d/` files (the real data folder); read only their names, sizes and
  times. Never touch the owner's game or windows.
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started. Long jobs in the background; never end your
  turn to wait.
- Before each commit restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, `python3 -I tools/check-privacy.py`, commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict.
