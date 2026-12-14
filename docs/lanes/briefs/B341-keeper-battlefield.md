# B341 keeper-battlefield: everything in the Spectral Keeper fight visible (no trial floor over the battlefield)

Owner (2026-12-14 20:0x): "with the spectral keeper, we should be sure that everything is visible in the fight. i saw
one test run that had the cloister/trial floor surface still visible that obscured a chunk of the battlefield."

## What we know

- B334 spectral-keeper landed d740bb7db (not-a-target parts hidden, KO push). Its review pictures (copied to the main
  tree's `.scratch/b341/sk-*.png`, from `--battle=71,0,0`, both looks) show a large dark hexagonal stone block in the
  middle of the battlefield in front of the boss: it hides the Keeper's lower body and the party (only Wakka shows).
- The fight is in `dome02` with the Zanarkand trial room around it. The block is most likely field geometry left on
  during the battle (a trial floor/pillar the game hides or lowers for the fight, a room layer the battle should
  replace, or a part of the battle scene drawn at the wrong height), not the boss.
- Related classes already handled elsewhere: battle scenes replace field rooms (`Rooms3D`, room layers, B222
  battle A/B load), hidden room parts (B66/B137 guards), see-through for blockers (B104/B115, characters only).

## Do

1. Reproduce from `--battle=71,0,0` (and from the cloister: devsave at the Zanarkand trial, finish it, fight) in both
   looks; name what the block is (mesh, room/battle part, its flags) and why it draws in the battle.
2. Find the game's rule (what the original hides, lowers or never loads for this battle: battle scene vs field room,
   a map flag, a script setting a part hidden/moved) and apply it as a class: every battle fought inside or next to a
   field room draws only what the game draws. Census the battles that start in a field room with trial/cloister or
   movable floors (the other cloisters' bosses if any, Evrae Altana's lock gates, Seymour Flux on Gagazet, Yunalesca)
   before and after, in `.scratch/keeper-battlefield/`, never in git.
3. Check the whole fight renders right: boss, glyph circles, Glyph Mines, party, camera moves, both looks.
4. No per-frame allocations; cost flat.

## Tests

- EditMode: the rule that hides/omits the part (fails before).
- Live on x-left: Spectral Keeper from the warp and after the cloister, a couple of census battles; pictures before and
  after in `.scratch/` (never in git).

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Rooms3D|BattleScene|Battle|RoomLayer|SeeThrough"`.
- Native checks if you touch native code.
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/keeper-battlefield tools/xleft.sh --host x-left sweep 7 15 27` exact.

## Report

Write `.scratch/keeper-battlefield/REPORT.md`: line 1 `ready <sha>` or `blocked <sha>`; the block's identity and cause,
the rule, the census, tests, pictures, sweep; an owner-check line ("try in build NNN: …"). Commit it with
`git add -f`, last, and stop.

## Rules

- Read `docs/lanes/RULES.md` and `/data/projects/ffx-unity/.scratch/crash-continue.md` first.
- Work only in `/data/projects/ffx-unity-wt/keeper-battlefield`. Never edit the main tree, never push, never run
  `tools/wt.sh land`.
- Players only through `tools/xleft.sh` with `--host x-left` and
  `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/keeper-battlefield`; developer saves only, never `.scratch/owner-*` saves or
  `~/.config/unity3d/`; windowed; clean both boxes after (`--host x-left clean --all`, then `--host x-boss`).
- Nothing derived from the game goes into git. Never `pgrep -f`, `pkill -f` or `killall`; stop only PIDs you started.
- Long jobs run in the background; wait on their exact PID. Never end your turn to wait.
- Before each commit: restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`; then `git add`, then `python3 -I tools/check-privacy.py`, then commit, no attribution.
