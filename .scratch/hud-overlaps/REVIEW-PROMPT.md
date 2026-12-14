# Review and fix B349 hud-overlaps (agy Gemini 4 Neon, high)

You own the independent review of lane B349 in `/data/projects/ffx-unity-wt/hud-overlaps` (branch
`lane/hud-overlaps`). The implementer reported `ready c4f21c0fe`; its report is `.scratch/hud-overlaps/REPORT.md`;
the brief is `docs/lanes/briefs/B349-hud-overlaps.md` (owner reports 2147/2157: a fiend bar jitters against the
command menu, the capture helper overlaps fiend bars, the encounter counter overlaps the minimap). The diff is
`git diff ffxu-dev...c4f21c0fe` (new `UI/HudAvoidance.cs`, `ModWindows`, `ModHudView`, `BattleHudView`, the
bundled `capture-helper` and `encounters` Lua mods, tests).

## Do

1. The keep-out rule: check the push curve really is 0 beyond the margin, monotone and continuous; that offsets
   come from un-offset base rects so two pieces cannot chase each other; and that a piece pushed by two others
   at once still ends up clear (or say plainly when it cannot). Look for a piece pushed off screen at
   1280x720, 21:9 and 2625x1347 at panel scale 0.80.
2. Shared code: `ModWindows`, `ModHudView` and `FollowPlacement` are used by every Lua mod. Check that mods which
   never asked to avoid the HUD (a user mod with a fixed anchor, a window the player dragged) still sit where
   they said, and that hidden pieces (help box hidden, minimap off, Classic look) give no keep-out.
3. Cost: zero allocations per frame and no per-frame UI Toolkit layout rebuilds while nothing moves. Say what the
   rule costs per frame in a battle with the boss-bars mod on.
4. The capture panel: rows update when names decode, it stays clear of fiend bars and party HP at 16:9 and 21:9,
   and the encounter counter stays off the minimap with the minimap on and off.
5. Fix what you find, each fix its own commit with a test that fails before it.

## Checks

- `tools/unity.sh check`; then
  `tools/unity.sh test EditMode "BossBar|HudAnim|Modding|BattleHud|Capture|Minimap|FollowPlacement"`.
- Live on x-left with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hud-overlaps-review`, developer saves only: the
  implementer's Sin run (`--devsave=109 --battle=77,0,1`, 60 fps clip, no jitter) and the Calm Lands run
  (`--devsave=82 --battle=57,0,0 --minimap=on`) in both looks. Look at the pictures and clips yourself.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/hud-overlaps-review tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Finish

Write `.scratch/hud-overlaps/REVIEW.md`: line 1 the verdict (`land`, `land with follow-ups` or `not ready`),
line 2 `reviewed head <sha>`, then findings, fixes with commits, checks and pictures, follow-ups and the owner-check
line. Commit it last (`git add -f` for REVIEW.md only) and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first. Work only in this
  worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- Long jobs run in the background; wait on their exact PID and keep working. Never end your turn to wait.
- Players only through `tools/xleft.sh`; developer saves only; never `~/.config/unity3d/`; nothing derived from the
  game in git; clean the box after (`--host x-left clean --all`).
- Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started and recorded.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
