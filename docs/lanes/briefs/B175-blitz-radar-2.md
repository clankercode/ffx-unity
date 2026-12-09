# B175 blitz-radar-2: the radar turned to the player's attack, and bigger (owner bug 2026-12-09)

The owner, watching the B170 minigames-1x lane's blitzball run: "The goal we want to score in should always be on
the left, and our own goal on the right. It should also be a bit bigger because when controlling a character with
the ball you play looking at the minimap."

Screenshot: `/data/projects/ffx-unity/.scratch/owner-2026-12-09/blitz-radar.png` (read it). The radar
(`Runtime/UI/Blitz/BlitzRadar.cs`, style `.blitz-radar*` in `Runtime/UI/Resources/ffxu.uss`, lanes B154 and B167)
draws the pool seen from above in world x/z, so the goals sit at the top and bottom.

## What to build

1. **Turn the plot so the opponents' goal is on the left and ours on the right**, always:
   - in both halves (after half time, when the teams swap ends);
   - for either team the player controls, and in the tutorial.
   Find each team's goal from the game's own data (the keepers' slots 5 and 13 at kick-off, or the game's goal
   positions if it has them; see upstream `ffx-rust` blitzball code, read-only). Don't guess from one save. Rotate
   the dots, the heading arrows, the ball and the holder ring together. Mark each goal, for example with a small bar
   in the team colour at the plot's left and right edges.
2. **Bigger.** About 1.5× now: width about 27% of the screen, max about 400 px, and the dots scaled to match. Keep
   it clear of the game's own windows (the stat boxes top right, the clock bottom right) at 16:9, 21:9 and 4:3, in
   both looks. Classic keeps its square look.
3. **Two things on the same screenshot (find out; fix only if they are FFXU's).**
   - The list window shows "Msg Missing:bltz0002 NO.31 is missing" and "NO.47". Is a message file or line missing
     in FFXU's text path, or does the game do this with this save? Compare with upstream.
   - The player names show as repeated or wrong kana ("おてたげ"). The other owner screenshot from today (the battle
     HUD, `.scratch/owner-2026-12-09/backfaces-standin-flan.png`) shows "ぅずさてつ" and "えげぜぜげ" for party
     names. Find out whether these runs used `--language=jp`, or whether FFXU decodes a Western save's names with
     the wrong table (B171 menu-leftovers looked at JP names on a Western save; read its REPORT in
     `/data/projects/ffx-unity-wt/menu-leftovers/.scratch/menu-leftovers/`). Write what you find in the REPORT,
     fix it if it is a small FFXU bug, and otherwise describe it for a follow-up.

## Checks

- EditMode tests for the turn: both halves, both teams, kick-off and a goal. The opponents' goal maps to the left
  edge and ours to the right.
- Live on x-boss (`--devsave=` a blitzball save; see B154/B167's reports in `.scratch/landed/blitz-ui` and
  `.scratch/landed/blitz-fixes` in the main tree): pictures before and after, first and second half if you can
  reach it, at 16:9 and 4:3 on x-left.
- `tools/unity.sh check`; `tools/unity.sh test EditMode "Blitz|UiText|Message"`.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` (kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, and never run
  `tools/wt.sh land`.
- **Players:**
  - Only through `tools/xleft.sh`, with your own run folder (`FFXU_XLEFT_DIR=/data/shared/ffxu-runs/blitz-radar-2`)
    and `--mute`.
  - Developer saves only (`--devsave=N`). Never use an owner save and never open `~/.config/unity3d/`.
- **Processes:** never `pgrep -f` or `pkill -f`. Stop only the PIDs you recorded.
- **Game data:** nothing derived from the game goes into git; pictures stay in `.scratch/`.
- **The machine:** one Unity job at a time; check `free -g` first. Code must be IL2CPP-safe.
- **Commits:**
  - Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
    `unity/FFXUnity/Packages/`.
  - Then git add, `python3 -I tools/check-privacy.py`, and commit, with no attribution.
  - Commit each working step.
- **Long jobs:** never sit waiting. Run them in the background and keep working.
- B170 minigames-1x (blitzball speed) runs at the same time; it doesn't touch the radar.

## When done

Write `.scratch/blitz-radar-2/REPORT.md`:
- line 1: `ready <sha>`;
- then the turn rule and where each goal comes from, the size, the pictures' paths, and the findings on the two
  text issues.

Commit it last with `git add -f`. Clean your run folders on both boxes, then stop.
