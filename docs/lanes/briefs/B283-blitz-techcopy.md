# B283 blitz-techcopy: an auto Tech Copy press, so fast blitzball doesn't miss copy chances

Owner request (2026-12-13, by message): "new feature alongside ap share (though maybe we can have a little new
section for just blitzball stuff): blitzball auto-techcopy. will basically automatically press the button for the
player (so it can still fail like it can for the player) so they can play at like 4x and not miss all the techcopy
opportunities."

In a blitzball match, when an opponent uses a technique that one of your players could learn, the game gives a short
window to press a button (Tech Copy). At ×4 the window passes in a blink, so a player who plays fast misses most of
them. Blitzball runs at the chosen speed since lane B190 (`minigame.rs` `BLITZ_HOLDS=false`); the match views are
ours (`UI/Blitz/`, `Interop/FfxGame.Blitz.cs`, native `blitz.rs`, lanes B154/B167/B175/B180).

## Do

1. **Find the window.** From the game's own code (`upstream/ffx-rust`, the blitzball script and the input it reads):
   where the Tech Copy prompt opens, how long it stays open, which button it reads and how, what decides success
   (the game's own roll, the player's stats, timing?), and what happens on a miss. Write it up in the report, with
   addresses and the rule.
2. **The auto press.** With the setting on, FFXU presses that button for the player, inside the game's window, the
   same way a player's press arrives (no write to the learned-tech flags or any other result). The game then decides
   success or failure exactly as it would for a real press, so a copy can still fail. Press at a moment a real
   player could (not before the window opens); at every speed (×1, ×2, ×4) the press lands inside the window. Off
   is exactly today, bit for bit.
3. **The setting.** Settings › Game, in a new small **Blitzball** section (a `SectionHeader`, like Graphics'
   "Upscalers"): "Auto Tech Copy: Off / On", default Off, with a one-line note ("Presses Tech Copy for you when the
   chance comes; the copy can still fail."). Saved in `UserSettings`; `--blitz-auto-techcopy=on|off` (and bare)
   overrides it for one run and greys the row, like the Sensor row (`AlwaysSensor.cs`, lane B281). If another
   blitzball row already lives elsewhere and clearly belongs in the new section, say so in the report; don't move it.
4. **Say it happened.** A small toast or line where the match shows events ("Tech Copy: <tech>" / "Tech Copy
   missed") if the game doesn't already show it; skip if the game's own message is clear.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Blitz|OptionsPanel|UserSettings"`. Tests for: the window
  rule (press only while open), Off = no press, the command-line override, and the settings row; each fails without
  its change. If you touch native: `tools/native.sh clippy` and `tools/native.sh test` (a rule test there too).
- Live on a developer save with a blitzball match (`docs/dev-tools.md`, `--blitz-match-speed`): at ×1 and ×4 with the
  setting on, count copy chances and presses (all chances pressed; record successes and failures from the game's
  result), and with it off, no presses. A clip or pictures of one copy at ×4; look at them yourself.
- Cost: no per-frame allocation; nothing runs outside a match.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-techcopy tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/blitz-techcopy/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- the window and the rule from the game's code, the change, the live counts, the tests (each failing without its
  change), the cost, the sweep;
- an owner-check text.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "Lua first" where
  it fits) and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-techcopy`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git (no game text or tech names in tests); pictures stay in
  `.scratch/blitz-techcopy/`. `upstream/`, ffx-rust and the game folder are read-only. No GPL/LGPL.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- If `ffxu-dev` moves, merge it, keeping both sides of a conflict. B282 `subtitle-scale` also adds an Interface row
  to `OptionsPanel.cs`; keep both.
