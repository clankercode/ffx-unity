# B276 flame-stick: Auron's Remastered sword flame sticks to the blade and moves calmly

Owner bug report `2026-12-13_1358_kami00_a` (build 150, Remastered, battle in the Thunder Plains at ×1.5). Read-only
copy (report.md, screenshot.png, snapshot.txt, player-log-tail.txt) in
`/data/projects/ffx-unity/.scratch/owner-2026-12-13e/reports/2026-12-13_1358_kami00_a/`:

> The remastered fire on auron's sword looks a lot better, but it doesn't stick to the sword, and sometimes it seems
> to overreact to small movements from Auron. Probably requires video to observe properly.

Lane B253 `weapon-flames` (landed ca3ce3353) turned the four plumes on a long blade into one flame sheet from grip to
tip, clipped to the weapon as drawn this frame, with a trail that restarts when a frame is missed. Its evidence is in
`/data/projects/ffx-unity/.scratch/landed/weapon-flames/` (REPORT.md, REVIEW.md with follow-ups). Read those first.

## Do

1. **Film it first.** 60 fps clips of Auron's flame in battle on a developer save, both at rest (idle sway) and
   through attacks, at ×1, ×1.5 and ×2, Remastered with Classic for comparison. Measure, per frame, the distance from
   the sheet's root and tip to the blade's grip and tip as drawn, and the sheet's velocity against the blade's.
2. **Find why it lags and overreacts.** Likely suspects, to confirm or rule out from the clips and the code:
   - the sheet follows the game's effect anchor (updated at the game's 30 Hz tick) instead of the blade's drawn,
     blended pose (smooth at the frame rate; RULES "all 3D animation smooth");
   - a one-frame lag between the pose and the sheet (order of updates, or the anchor read before the pose);
   - the trail/inertia gain too high, or scaled by game speed or frame time wrongly, so small moves swing it far;
   - the restart rule firing at ×1.5/×2 when an update carries two game ticks.
3. **Fix the class:** every Remastered weapon flame (all long blades and the compact plumes, party and enemy), not only
   Auron's. The flame's root sits on the blade every drawn frame; it responds to the blade's motion with a bounded,
   frame-rate-independent lag; ×1, ×1.5, ×2 and ×4 look the same.
4. **B253 follow-ups 1 and 4:** run F7 mid-battle and leaving/re-entering a battle live; check one enemy with a
   burning weapon if a developer save reaches one.

## Checks

- `tools/unity.sh check`; `tools/unity.sh test EditMode "Fire|WeaponFlame|TorchBob"` (and any class you touch). Tests
  for the attachment and the motion response, each failing without its change.
- Before/after clips and a per-frame distance plot (root to grip, tip to tip) at ×1 and ×2; look at them yourself.
- Cost: main-thread work and GPU flat or better (mean + p95).
- `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/flame-stick tools/xleft.sh sweep 7 15 27` stays exact.

## Report

`.scratch/flame-stick/REPORT.md`:
- line 1 is `ready <sha>` or `blocked <sha>`;
- the cause, the change, the measurements before and after;
- the tests (each failing without its change), the clips, the cost, the sweep;
- an owner-check text.

Commit it with `git add -f` (`.scratch/` is ignored), last, and stop.

## Rules

- Read `docs/lanes/RULES.md` ("fix the class", "IL2CPP-safe code", "test only what you touched", "all 3D animation
  smooth") and `/data/projects/ffx-unity/.scratch/crash-continue.md` (the kill rules) first.
- **The worktree:** work only in this worktree. Never edit the main tree, never push, never run `tools/wt.sh land`.
- **Players:** only through `tools/xleft.sh`, with `FFXU_XLEFT_DIR=/data/shared/ffxu-runs/flame-stick`.
  - Developer saves only. Never use `~/.config/unity3d/` or `.scratch/owner-*` saves.
  - `--exclusive` at most 300 s, windowed only. Never touch windows on this machine's desktop.
  - Make sure the player you test is built from your head (`xleft.sh sync`).
  - Clean both boxes after: `tools/xleft.sh --host x-left clean --all`, then `--host x-boss`.
- **Processes:** never `pgrep -f`, `pkill -f` or `killall`. Stop only PIDs you started and recorded. Long jobs run in
  the background; wait on their exact PID and keep working. Never end your turn to wait.
- **Game data:** nothing derived from the game goes into git; clips and pictures stay in `.scratch/flame-stick/`.
- Before each commit, restore re-saved `Assets/FFXU/Settings/*.asset`, `ProjectSettings/*.asset` and
  `unity/FFXUnity/Packages/`. Then `git add`, `python3 -I tools/check-privacy.py`, and commit with no attribution.
- You may use one subagent (Sonnet or Opus) if useful.
